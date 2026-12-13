using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Files;

/// <param name="Unattached">Hiçbir kayda bağlanmadan süresi dolan ve silinen yükleme sayısı.</param>
/// <param name="Orphans">Diskte olup veritabanında kaydı bulunmayan (yarım kalmış yükleme) ve silinen dosya sayısı.</param>
/// <param name="Temporary">Silinen yarım yazma artığı sayısı.</param>
public sealed record FileCleanupReport(int Unattached, int Orphans, int Temporary);

/// <summary>
/// Sahipsiz dosya temizliği: üyelik formunda yüklenip hesaba hiç bağlanmayan (ya da başka görselle değiştirilip
/// silinmesi unutulan) dosyalar <c>Uploads:UnattachedMaxAgeHours</c> (2 saat) sonra diskten ve tablodan silinir.
/// Ayrıca diskte olup tabloda karşılığı olmayan yarım yüklemeler de silinir. Zaman TimeProvider'dandır (testlenebilir).
/// </summary>
public sealed class UnattachedFileCleanup(
    IDbContextFactory<AppDbContext> factory,
    IFileStore store,
    TimeProvider clock,
    IOptions<UploadOptions> options)
{
    private const int BatchSize = 200;

    public async Task<FileCleanupReport> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var cutoff = now - TimeSpan.FromHours(options.Value.UnattachedMaxAgeHours);
        await using var db = await factory.CreateDbContextAsync(cancellationToken);

        var unattached = 0;
        while (true)
        {
            var batch = await db.UploadedFiles
                .Where(f => f.AttachedAt == null && f.CreatedAt < cutoff)
                .OrderBy(f => f.CreatedAt)
                .Select(f => new { f.Id, f.FileName })
                .Take(BatchSize)
                .ToListAsync(cancellationToken);
            if (batch.Count == 0)
            {
                break;
            }

            foreach (var file in batch)
            {
                await store.DeleteAsync(file.FileName, cancellationToken);
            }

            var ids = batch.Select(f => f.Id).ToList();
            unattached += await db.UploadedFiles.Where(f => ids.Contains(f.Id)).ExecuteDeleteAsync(cancellationToken);
        }

        // Diskte olup kaydı olmayanlar: yalnızca yeterince eskiler (yeni yükleme henüz kaydını yazmamış olabilir).
        var orphans = 0;
        var old = store.List().Where(f => f.LastWriteUtc < cutoff).Select(f => f.Name).ToList();
        foreach (var chunk in old.Chunk(BatchSize))
        {
            var names = chunk.ToList();
            var known = await db.UploadedFiles.Where(f => names.Contains(f.FileName)).Select(f => f.FileName).ToListAsync(cancellationToken);
            foreach (var name in names.Except(known, StringComparer.Ordinal))
            {
                await store.DeleteAsync(name, cancellationToken);
                orphans++;
            }
        }

        var temporary = store.DeleteTemporaryOlderThan(now - TimeSpan.FromHours(1));
        return new FileCleanupReport(unattached, orphans, temporary);
    }
}

/// <summary>Temizliği düzenli çalıştırır; Maintenance:Enabled=false ise çalışmaz (testler kapalı tutar, temizliği elle çağırır).</summary>
public sealed class UnattachedFileCleanupService(
    IServiceScopeFactory scopes,
    IOptions<MaintenanceOptions> maintenance,
    IOptions<UploadOptions> uploads,
    ILogger<UnattachedFileCleanupService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!maintenance.Value.Enabled)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(uploads.Value.CleanupIntervalMinutes));
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(2), stoppingToken);
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var report = await scope.ServiceProvider.GetRequiredService<UnattachedFileCleanup>().RunAsync(stoppingToken);
                    if (report.Unattached + report.Orphans + report.Temporary > 0)
                    {
                        logger.LogInformation(
                            "Dosya temizliği: sahipsiz={Unattached} kayıtsız={Orphans} geçici={Temporary}",
                            report.Unattached, report.Orphans, report.Temporary);
                    }
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Dosya temizliği başarısız");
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
