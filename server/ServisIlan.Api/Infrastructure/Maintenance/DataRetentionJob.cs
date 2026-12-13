using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Maintenance;

public sealed record RetentionReport(int SmsLogs, int OtpChallenges, int AuthTokens, int UsageCounters, int AbuseBlocks = 0);

/// <summary>
/// Eski kayıtların temizliği: SmsSendLog (7 gün), süresi dolan OTP istekleri (1 gün sonra), süresi dolan/iptal
/// edilmiş oturum anahtarları (30 gün sonra), süresi dolan kota sayaçları. Zaman TimeProvider'dan gelir.
/// </summary>
public sealed class DataRetentionJob(AppDbContext db, TimeProvider clock, IOptions<AbuseOptions> abuse)
{
    public async Task<RetentionReport> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var smsCutoff = now - TimeSpan.FromDays(abuse.Value.Sms.LogRetentionDays);
        var otpCutoff = now - TimeSpan.FromDays(1);
        var tokenCutoff = now - TimeSpan.FromDays(30);

        var sms = await db.SmsSendLogs.Where(l => l.CreatedAt < smsCutoff).ExecuteDeleteAsync(cancellationToken);
        var otp = await db.OtpChallenges.Where(c => c.ExpiresAt < otpCutoff).ExecuteDeleteAsync(cancellationToken);
        var tokens = await db.AuthTokens
            .Where(t => t.ExpiresAt < tokenCutoff || (t.RevokedAt != null && t.RevokedAt < tokenCutoff))
            .ExecuteDeleteAsync(cancellationToken);
        var counters = await db.UsageCounters.Where(c => c.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken);
        // Süresi dolmuş engeller (ağ SMS engeli, doğrulama kilidi) bir gün sonra silinir.
        var blocks = await db.AbuseBlocks.Where(b => b.BlockedUntil < otpCutoff).ExecuteDeleteAsync(cancellationToken);
        return new RetentionReport(sms, otp, tokens, counters, blocks);
    }
}

/// <summary>Bakım işini düzenli çalıştırır. Hata uygulamayı düşürmez, günlüğe yazılır.</summary>
public sealed class DataRetentionService(
    IServiceScopeFactory scopes,
    IOptions<MaintenanceOptions> options,
    ILogger<DataRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        // Açılışta hemen değil: uygulama ısınsın.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.Value.IntervalMinutes)));
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var report = await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(stoppingToken);
                    logger.LogInformation(
                        "Bakım tamamlandı: sms={Sms} otp={Otp} anahtar={Tokens} sayaç={Counters} engel={Blocks}",
                        report.SmsLogs, report.OtpChallenges, report.AuthTokens, report.UsageCounters, report.AbuseBlocks);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Bakım işi başarısız");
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
