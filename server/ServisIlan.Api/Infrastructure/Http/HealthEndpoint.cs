using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Infrastructure.Http;

public static class HealthEndpoint
{
    /// <summary>GET /healthz: veritabanına erişimi denetler. 200 { status: "ok" } ya da 503 (iç ayrıntı verilmez).</summary>
    public static IEndpointRouteBuilder MapHealth(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/healthz", async (AppDbContext db, ILogger<AppDbContext> logger, CancellationToken cancellationToken) =>
            {
                try
                {
                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(TimeSpan.FromSeconds(3));
                    return await db.Database.CanConnectAsync(timeout.Token)
                        ? Results.Ok(new { status = "ok" })
                        : Unhealthy();
                }
                catch (Exception exception) when (exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
                {
                    logger.LogError(exception, "Sağlık denetimi veritabanına ulaşamadı");
                    return Unhealthy();
                }
            })
            .AllowAnonymous()
            .DisableRateLimiting();
        return endpoints;
    }

    private static IResult Unhealthy() =>
        Results.Json(new ApiError(ErrorCodes.Unavailable, ErrorDefaults.For(503).Message), JsonDefaults.Options, statusCode: StatusCodes.Status503ServiceUnavailable);
}
