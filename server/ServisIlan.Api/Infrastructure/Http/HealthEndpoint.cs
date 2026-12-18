using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Infrastructure.Http;

public static class HealthEndpoint
{
    /// <summary>
    /// GET /healthz: veritabanına erişimi denetler. 200 { status: "ok" } ya da 503 (iç ayrıntı verilmez). Sonuç kısa süre
    /// önbelleklenir (<see cref="DatabaseHealth"/>): uç hız sınırı dışındadır, her istekte bağlantı açılsaydı bir sel havuzu doldururdu.
    /// Kimlik başlığı okunmaz (<see cref="IgnoreBearerAttribute"/>): uç kimlikten fayda sağlamaz.
    /// </summary>
    public static IEndpointRouteBuilder MapHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/healthz", async (DatabaseHealth health, CancellationToken cancellationToken) =>
                await health.IsHealthyAsync(cancellationToken) ? Results.Ok(new { status = "ok" }) : Unhealthy())
            .AllowAnonymous()
            .DisableRateLimiting()
            .WithMetadata(new IgnoreBearerAttribute());
        return endpoints;
    }

    private static IResult Unhealthy() =>
        Results.Json(new ApiError(ErrorCodes.Unavailable, ErrorDefaults.For(503).Message), JsonDefaults.Options, statusCode: StatusCodes.Status503ServiceUnavailable);
}

/// <summary>
/// Veritabanı sağlık yoklamasının sonucunu <see cref="CacheFor"/> süre saklar ve eşzamanlı çağrıları TEK yoklamada birleştirir
/// (single-flight): saniyede binlerce /healthz isteği bile en çok 5 sn'de bir bağlantı açar. Yoklamanın kendi süre sınırı
/// vardır (<see cref="DefaultProbeTimeout"/>; iptal belirtecine uymayan bir yoklama da bu sürede başarısız sayılır); tek bir
/// çağıranın vazgeçmesi ortak yoklamayı iptal etmez. Günlük: ilk hata Error
/// (ayrıntılı), art arda gelen hatalar Debug, toparlanma Information; kesinti sırasında günlük şişmez.
/// </summary>
internal sealed class DatabaseHealth(
    Func<CancellationToken, Task<bool>> probe,
    TimeProvider clock,
    ILogger<DatabaseHealth> logger,
    TimeSpan? probeTimeout = null)
{
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan DefaultProbeTimeout = TimeSpan.FromSeconds(3);

    private readonly TimeSpan timeoutAfter = probeTimeout ?? DefaultProbeTimeout;

    private readonly object gate = new();
    private Task<bool>? current;
    private long completedAt;
    private bool failing;

    public static Func<CancellationToken, Task<bool>> ProbeOf(IDbContextFactory<AppDbContext> factory) => async cancellationToken =>
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await db.Database.CanConnectAsync(cancellationToken);
    };

    /// <exception cref="OperationCanceledException">Yalnızca çağıranın kendi iptal belirteci tetiklenirse.</exception>
    public Task<bool> IsHealthyAsync(CancellationToken cancellationToken)
    {
        Task<bool> task;
        TaskCompletionSource<bool>? owner = null;
        lock (gate)
        {
            if (current is { } existing && (!existing.IsCompleted || clock.GetElapsedTime(completedAt) < CacheFor))
            {
                task = existing;
            }
            else
            {
                owner = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                current = task = owner.Task;
            }
        }

        if (owner is not null)
        {
            // Yoklamayı bu çağıran başlatır ama onun iptaline bağlı değildir; sonucu bekleyen herkese dağıtılır.
            _ = RunAsync(owner);
        }

        return task.WaitAsync(cancellationToken);
    }

    private async Task RunAsync(TaskCompletionSource<bool> owner)
    {
        var healthy = false;
        try
        {
            using var timeout = new CancellationTokenSource(timeoutAfter);
            healthy = await probe(timeout.Token).WaitAsync(timeoutAfter);
            if (!healthy)
            {
                Report(null);
            }
            else if (failing)
            {
                logger.LogInformation("Sağlık denetimi: veritabanına yeniden ulaşıldı");
            }
        }
        catch (Exception exception)
        {
            Report(exception);
        }
        finally
        {
            // Ne olursa olsun bekleyenler serbest kalır ve sonuç saklanır (asılı kalan ortak görev tüm yoklamaları kilitlerdi).
            lock (gate)
            {
                failing = !healthy;
                completedAt = clock.GetTimestamp();
            }

            owner.TrySetResult(healthy);
        }
    }

    private void Report(Exception? exception)
    {
        bool repeated;
        lock (gate)
        {
            repeated = failing;
        }

        if (repeated)
        {
            logger.LogDebug(exception, "Sağlık denetimi: veritabanına hâlâ ulaşılamıyor");
        }
        else
        {
            logger.LogError(exception, "Sağlık denetimi veritabanına ulaşamadı (art arda hatalar ayrıca yazılmaz)");
        }
    }
}
