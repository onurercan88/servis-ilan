using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>Devre kesicinin (dönüşüm izleme) anlık durumu.</summary>
public sealed record SmsBreakerState(
    bool Enabled,
    bool Open,
    int WindowMinutes,
    int SentInWindow,
    int VerifiedInWindow,
    double SuccessRate,
    int MinRequests,
    double MinSuccessRate);

/// <summary>
/// SMS kullanım özeti. KİŞİSEL VERİ YOKTUR: yalnızca sayılar (telefon, ağ, kod bulunmaz).
/// "Sent" sağlayıcıya iletilenler, "Failed" sağlayıcı hatası, "Rejected" sınıra takılıp ya da gönderim öncesi adım (kod kaydı) başarısız
/// olduğu için HİÇ gönderilmeyenlerdir.
/// "Consumed" harcama tavanına sayılanlardır (gönderilen + hatalı; reddedilenler sayılmaz).
/// </summary>
public sealed record SmsUsageSnapshot(
    DateTimeOffset At,
    int SentLastHour,
    int SentToday,
    int FailedLastHour,
    int FailedToday,
    int RejectedLastHour,
    int RejectedToday,
    int ConsumedLastHour,
    int ConsumedLast24Hours,
    int HourlyLimit,
    int DailyLimit,
    int RemainingThisHour,
    int RemainingToday,
    SmsBreakerState CircuitBreaker,
    int ActiveNetworkBlocks);

public interface ISmsUsageReporter
{
    Task<SmsUsageSnapshot> GetAsync(CancellationToken cancellationToken = default);
}

internal sealed class SmsUsageReporter(AppDbContext db, TimeProvider clock, IOptions<SmsOptions> options) : ISmsUsageReporter
{
    /// <summary>Türkiye UTC+3'tür (2016'dan beri yaz saati yok); saat dilimi veritabanına bağlı kalmasın diye sabit.</summary>
    private static readonly TimeSpan TurkeyOffset = TimeSpan.FromHours(3);

    public async Task<SmsUsageSnapshot> GetAsync(CancellationToken cancellationToken = default)
    {
        var sms = options.Value;
        var now = clock.GetUtcNow();
        var hourAgo = now - TimeSpan.FromHours(1);
        var dayAgo = now - TimeSpan.FromDays(1);
        var local = now.ToOffset(TurkeyOffset);
        var todayStart = new DateTimeOffset(local.Date, TurkeyOffset).ToUniversalTime();

        var logs = db.SmsSendLogs.AsNoTracking().Where(l => l.Kind == SmsKind.Otp);
        var sentHour = await logs.CountAsync(l => l.Result == SmsSendResult.Sent && l.CreatedAt > hourAgo, cancellationToken);
        var sentToday = await logs.CountAsync(l => l.Result == SmsSendResult.Sent && l.CreatedAt >= todayStart, cancellationToken);
        var failedHour = await logs.CountAsync(l => l.Result == SmsSendResult.Failed && l.CreatedAt > hourAgo, cancellationToken);
        var failedToday = await logs.CountAsync(l => l.Result == SmsSendResult.Failed && l.CreatedAt >= todayStart, cancellationToken);
        var rejectedHour = await logs.CountAsync(l => l.Result == SmsSendResult.Blocked && l.CreatedAt > hourAgo, cancellationToken);
        var rejectedToday = await logs.CountAsync(l => l.Result == SmsSendResult.Blocked && l.CreatedAt >= todayStart, cancellationToken);
        var consumedHour = await logs.CountAsync(l => l.Result != SmsSendResult.Blocked && l.Result != SmsSendResult.Suppressed && l.CreatedAt > hourAgo, cancellationToken);
        var consumedDay = await logs.CountAsync(l => l.Result != SmsSendResult.Blocked && l.Result != SmsSendResult.Suppressed && l.CreatedAt > dayAgo, cancellationToken);

        var breaker = sms.CircuitBreaker;
        var measured = await SmsConversion.MeasureAsync(db, SmsKind.Otp, now - TimeSpan.FromMinutes(breaker.WindowMinutes), cancellationToken);
        var open = breaker.Enabled && measured.Sent >= breaker.MinRequests && measured.Rate < breaker.MinSuccessRate;

        var blocks = await db.AbuseBlocks.AsNoTracking()
            .CountAsync(b => b.Key.StartsWith(AbuseBlockKeys.NetworkPrefix) && b.BlockedUntil > now, cancellationToken);

        return new SmsUsageSnapshot(
            now,
            sentHour, sentToday, failedHour, failedToday, rejectedHour, rejectedToday,
            consumedHour, consumedDay,
            sms.HourlyLimit, sms.DailyLimit,
            Math.Max(0, sms.HourlyLimit - consumedHour),
            Math.Max(0, sms.DailyLimit - consumedDay),
            new SmsBreakerState(breaker.Enabled, open, breaker.WindowMinutes, measured.Sent, measured.Verified, Math.Round(measured.Rate, 4), breaker.MinRequests, breaker.MinSuccessRate),
            blocks);
    }
}

/// <summary>
/// SMS sayaçlarını Information düzeyinde günlüğe yazar. Yalnızca sayılar yazılır; devre kesici açıksa ek olarak Warning.
/// </summary>
public sealed class SmsUsageLogger(IServiceScopeFactory scopes, ILogger<SmsUsageLogger> logger)
{
    /// <summary>Bir özet yazar ve döndürür (zamanlayıcı ve testler çağırır).</summary>
    public async Task<SmsUsageSnapshot> LogOnceAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var snapshot = await scope.ServiceProvider.GetRequiredService<ISmsUsageReporter>().GetAsync(cancellationToken);
        logger.LogInformation(
            "SMS kullanımı: son saat gönderilen={SentHour} reddedilen={RejectedHour} hatalı={FailedHour}; bugün gönderilen={SentToday} reddedilen={RejectedToday}; " +
            "kalan saatlik={RemainingHour}/{HourlyLimit} günlük={RemainingDay}/{DailyLimit}; devre kesici={Breaker}; engelli ağ={Blocks}",
            snapshot.SentLastHour, snapshot.RejectedLastHour, snapshot.FailedLastHour, snapshot.SentToday, snapshot.RejectedToday,
            snapshot.RemainingThisHour, snapshot.HourlyLimit, snapshot.RemainingToday, snapshot.DailyLimit,
            snapshot.CircuitBreaker.Open ? "AÇIK" : "kapalı", snapshot.ActiveNetworkBlocks);
        if (snapshot.CircuitBreaker.Open)
        {
            logger.LogWarning(
                "SMS devre kesici AÇIK: son {Window} dakikada {Sent} kod gönderildi, yalnızca {Verified} tanesi doğrulandı. Yeni numaralara SMS gönderilmiyor.",
                snapshot.CircuitBreaker.WindowMinutes, snapshot.CircuitBreaker.SentInWindow, snapshot.CircuitBreaker.VerifiedInWindow);
        }

        return snapshot;
    }
}

/// <summary>Özeti <c>Sms:UsageLogIntervalMinutes</c> aralığıyla yazar (0 kapatır). Hata uygulamayı düşürmez.</summary>
public sealed class SmsUsageLogService(
    SmsUsageLogger usage,
    IOptions<SmsOptions> options,
    ILogger<SmsUsageLogService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var minutes = options.Value.UsageLogIntervalMinutes;
        if (minutes <= 0)
        {
            return;
        }

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(minutes));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await usage.LogOnceAsync(stoppingToken);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "SMS kullanım özeti yazılamadı");
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Kapanış.
        }
    }
}
