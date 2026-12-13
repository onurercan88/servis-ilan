using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Moderation;

/// <param name="Created">Yazılan "süresi dolmak üzere" bildirimi sayısı.</param>
/// <param name="Purged">Saklama süresi dolduğu için silinen eski bildirim sayısı.</param>
public sealed record ExpiryNotificationReport(int Created, int Purged);

/// <summary>
/// Yayındaki (onaylı, kaldırılmamış, süresi dolmamış, sahibi etkin) ilanın bitmesine <c>Notifications:ExpiryLeadHours</c> (48 saat)
/// ya da daha az kaldıysa sahibine BİR kez "İlanınızın süresi dolmak üzere" bildirimi yazar. İstemci mock'u bu bildirimi dinamik üretir
/// (id: ilan + bitiş zamanı); sunucuda kalıcıdır. "Bir kez" TUR başınadır: süre uzatılınca (renew) yeni tur başlar ve yeniden bildirilir.
/// Tur başlangıcı = bitiş - 14 gün (onay ve uzatma süreyi hep şimdi + 14 gün yapar); o turun başlangıcından SONRA yazılmış bir bildirim varsa atlanır (aynı anda yazılan önceki turundur).
/// Kullanıcı tercihi sunucuda tutulmaz: hepsine gider, kapatılmışsa istemci listede gizler.
/// Aynı anda iki örnek çalışsa da (çok örnekli dağıtım, üst üste binen tur) advisory kilit işlemleri sıraya sokar; çift bildirim olmaz.
/// Ayrıca <c>Notifications:RetentionDays</c>'ten eski bildirimleri siler. Zaman TimeProvider'dandır (testlenebilir).
/// </summary>
public sealed class ExpiryNotificationJob(
    AppDbContext db,
    INotificationService notifications,
    TimeProvider clock,
    IOptions<NotificationOptions> options)
{
    public async Task<ExpiryNotificationReport> RunAsync(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        var now = clock.GetUtcNow();
        var horizon = now + TimeSpan.FromHours(settings.ExpiryLeadHours);

        var created = 0;
        while (true)
        {
            var written = await NotifyBatchAsync(now, horizon, settings.ExpiryBatchSize, cancellationToken);
            created += written;
            if (written < settings.ExpiryBatchSize)
            {
                break;
            }
        }

        var purged = 0;
        if (settings.RetentionDays > 0)
        {
            var cutoff = now - TimeSpan.FromDays(settings.RetentionDays);
            purged = await db.Notifications.Where(n => n.CreatedAt < cutoff).ExecuteDeleteAsync(cancellationToken);
        }

        return new ExpiryNotificationReport(created, purged);
    }

    /// <summary>Bir işlem: kilidi al, bildirimi henüz yazılmamış en erken biten ilanlardan en çok <paramref name="size"/> tanesini yaz.</summary>
    private async Task<int> NotifyBatchAsync(DateTimeOffset now, DateTimeOffset horizon, int size, CancellationToken cancellationToken)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended('notification.expiry', 0))", cancellationToken);

        var lifetime = ListingRules.Lifetime;
        var rows = await db.Listings.AsNoTracking()
            .Public(now)
            .Where(l => l.ExpiresAt <= horizon)
            .Where(l => !db.Notifications.Any(n =>
                n.ListingId == l.Id &&
                n.Type == NotificationType.ExpiringSoon &&
                n.CreatedAt > l.ExpiresAt!.Value - lifetime))
            .OrderBy(l => l.ExpiresAt).ThenBy(l => l.Id)
            .Select(l => new { l.Id, l.OwnerId, l.Title })
            .Take(size)
            .ToListAsync(cancellationToken);

        foreach (var row in rows)
        {
            notifications.Create(row.OwnerId, NotificationType.ExpiringSoon, NotificationMessages.ExpiringTitle, NotificationMessages.Expiring(row.Title), row.Id, now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        db.ChangeTracker.Clear();
        return rows.Count;
    }
}

/// <summary>İşi düzenli çalıştırır; Maintenance:Enabled=false ise çalışmaz (testler kapalı tutar, işi elle çağırır). Hata uygulamayı düşürmez.</summary>
public sealed class ExpiryNotificationService(
    IServiceScopeFactory scopes,
    IOptions<MaintenanceOptions> maintenance,
    IOptions<NotificationOptions> options,
    ILogger<ExpiryNotificationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!maintenance.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(options.Value.ExpiryJobIntervalMinutes));
        try
        {
            // Açılışta hemen değil: uygulama ısınsın.
            await Task.Delay(TimeSpan.FromMinutes(Math.Min(3, options.Value.ExpiryJobIntervalMinutes)), stoppingToken);
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var report = await scope.ServiceProvider.GetRequiredService<ExpiryNotificationJob>().RunAsync(stoppingToken);
                    if (report.Created + report.Purged > 0)
                    {
                        logger.LogInformation("Bildirim işi: süresi dolmak üzere={Created} silinen eski bildirim={Purged}", report.Created, report.Purged);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Bildirim işi başarısız");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Kapanış.
        }
    }
}
