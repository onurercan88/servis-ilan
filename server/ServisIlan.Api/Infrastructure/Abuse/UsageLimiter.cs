using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Abuse;

public enum UsageDimension
{
    /// <summary>Aynı telefon (HMAC özeti).</summary>
    Phone,

    /// <summary>Aynı istemci ağı (IPv4 /32, IPv6 /64).</summary>
    Network,

    /// <summary>Tüm uygulama.</summary>
    Global,

    /// <summary>Aynı telefona aynı istemci ağından (tek bir ağ başkasının telefon hakkının tamamını bitiremesin).</summary>
    PhoneNetwork,
}

/// <summary>Bir sınır kuralı. Kural adı SmsSendLog.Reason alanına ve günlüğe yazılır (izleme için).</summary>
public abstract record UsageRule(string Name, UsageDimension Dimension);

/// <summary>Kayan pencerede en çok <paramref name="Limit"/> gönderim.</summary>
public sealed record UsageWindowRule(string Name, UsageDimension Dimension, TimeSpan Window, int Limit) : UsageRule(Name, Dimension);

/// <summary>Pencerede en çok <paramref name="Limit"/> FARKLI telefon (Network ya da Global boyutunda).</summary>
public sealed record UsageDistinctPhonesRule(string Name, UsageDimension Dimension, TimeSpan Window, int Limit) : UsageRule(Name, Dimension);

/// <summary>
/// İki gönderim arası en az bekleme; pencere içindeki her ek gönderimde <paramref name="Factor"/> ile büyür
/// (Base, Base*Factor, Base*Factor^2 ... en çok <paramref name="Max"/>).
/// </summary>
public sealed record UsageCooldownRule(string Name, UsageDimension Dimension, TimeSpan Base, double Factor, TimeSpan Max, TimeSpan Window) : UsageRule(Name, Dimension);

/// <summary>
/// Dönüşüm izleme (devre kesici): penceredeki gönderilmiş OTP sayısı en az <paramref name="MinRequests"/> iken doğrulanan
/// kodların oranı <paramref name="MinSuccessRate"/> altındaysa (SMS pompalama belirtisi) pencerede SMS almamış YENİ
/// telefonlara gönderim reddedilir. Zaten bu pencerede SMS almış telefon (yeniden gönderme) etkilenmez.
/// </summary>
public sealed record UsageConversionRule(string Name, TimeSpan Window, int MinRequests, double MinSuccessRate) : UsageRule(Name, UsageDimension.Global);

/// <param name="NetworkBlock">
/// Doluysa: ağ boyutundaki bir kural (saatlik/günlük SMS ya da farklı telefon eşiği) reddettiğinde o ağ bu süre boyunca
/// engellenir (hiçbir SMS gitmez). Engel sürerken yeniden konulmaz, süre uzamaz.
/// </param>
/// <param name="Simulated">
/// true ise SMS GÖNDERİLMEZ ama tüm kurallar aynen işletilir ve izin çıkarsa telefon/ağ sayaçlarına Suppressed kaydı yazılır
/// (engelli hesap/numara için: bekleme ve sınır davranışı diğer numaralarla aynı kalsın, hesabın durumu sızmasın).
/// Genel harcama ve dönüşüm sayaçlarına girmez.
/// </param>
public sealed record UsageRequest(
    SmsKind Kind,
    string PhoneHash,
    string Network,
    Guid? ChallengeId,
    IReadOnlyList<UsageRule> Rules,
    TimeSpan? NetworkBlock = null,
    bool Simulated = false);

/// <param name="Allowed">true ise gönderim hakkı alındı ve SmsSendLog (Queued) yazıldı.</param>
/// <param name="LogId">Günlük kaydı (izin verilmişse CompleteAsync ile sonuçlandırılmalı).</param>
/// <param name="DeniedRule">Reddeden kuralın adı.</param>
/// <param name="RetryAfter">Ne kadar sonra yeniden denenebilir.</param>
public sealed record UsageDecision(bool Allowed, Guid LogId, string? DeniedRule, TimeSpan? RetryAfter);

/// <summary>
/// PostgreSQL destekli, kayan pencereli SMS sayacı. "Say-sonra-yaz" tek işlemde ve telefon/ağ/genel anahtarları
/// için pg_advisory_xact_lock altında yapılır: eşzamanlı 20 istek de sınırı aşamaz. Bellekte durum yoktur;
/// uygulama yeniden başlayınca ya da çok örnekte sınırlar sıfırlanmaz.
/// </summary>
public interface IUsageLimiter
{
    /// <summary>Kuralları denetler; uygunsa Queued kaydı yazıp hak verir, değilse Blocked kaydı yazıp reddeder.</summary>
    Task<UsageDecision> TryAcquireAsync(UsageRequest request, CancellationToken cancellationToken = default);

    /// <summary>
    /// Gönderim bitince sonucu yazar: Sent, Failed (sağlayıcı hatası; iletilmiş olabileceğinden sayılır) ya da Blocked (SMS hiç gitmedi,
    /// ör. kod kaydı başarısız; sayılmaz).
    /// </summary>
    Task CompleteAsync(Guid logId, SmsSendResult result, string? reason = null, string? providerMessageId = null, CancellationToken cancellationToken = default);
}

internal sealed class UsageLimiter(IDbContextFactory<AppDbContext> factory, TimeProvider clock, IOptions<AbuseOptions> options) : IUsageLimiter
{
    /// <summary>Kapı doluyken istemciye bildirilen bekleme (Retry-After).</summary>
    private static readonly TimeSpan BusyRetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Devre kesici açıkken bildirilen bekleme (Retry-After): açılış zamanı önceden hesaplanamaz (oran, doğrulanan kodlara da bağlıdır),
    /// bu yüzden sabit ve KISA bir İPUCU verilir, kesin açılış zamanı değil: devre bundan önce kapanabilir (penceredeki en eski gönderimler
    /// pencereden çıkarsa ya da bir kod doğrulanıp oran yükselirse) ya da sonra da kapalı kalabilir; istemci o zaman yeniden dener ve
    /// gerekirse yine aynı ipucunu alır. Pencere en az 1 dakikadır (<c>Sms:CircuitBreaker:WindowMinutes</c> 1-1440), yani ipucu hiçbir
    /// zaman pencereden uzun olmaz.
    /// </summary>
    private static readonly TimeSpan CircuitRetryAfter = TimeSpan.FromSeconds(60);

    // Her denetim tek bir genel advisory kilitte sıralanır ve kilidi bekleyen her istek havuzdan bir bağlantı tutar. Kapı, bu işe
    // aynı anda en çok MaxConcurrentChecks bağlantı verir; fazlası bağlantısız bekler, kuyruk (8 katı) ya da süre dolunca reddedilir.
    private readonly ConcurrencyGate gate = new(
        options.Value.Sms.MaxConcurrentChecks,
        options.Value.Sms.MaxConcurrentChecks * 8);

    public async Task<UsageDecision> TryAcquireAsync(UsageRequest request, CancellationToken cancellationToken = default)
    {
        var wait = TimeSpan.FromSeconds(options.Value.Http.DbCommandTimeoutSeconds);
        if (!await gate.TryEnterAsync(wait, cancellationToken))
        {
            // Veritabanına hiç dokunulmadı (günlük satırı da yazılmaz): SMS gönderilmez, istemci kısa bir bekleme ile 503 alır.
            return new UsageDecision(false, Guid.Empty, SmsUsageRules.Busy, BusyRetryAfter);
        }

        try
        {
            return await AcquireAsync(request, cancellationToken);
        }
        finally
        {
            gate.Exit();
        }
    }

    private async Task<UsageDecision> AcquireAsync(UsageRequest request, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Üç anahtarın hepsini HER ZAMAN, sabit sırayla kilitle. Yazdığımız satır üç boyutu da etkiler; hepsini
        // kilitlemezsek başka boyutu sayan eşzamanlı işlem satırı görmeyebilir. Sabit sıra kilitlenmeyi önler.
        var keys = new[] { "sms:global", $"sms:net:{request.Network}", $"sms:phone:{request.PhoneHash}" }
            .Order(StringComparer.Ordinal);
        foreach (var key in keys)
        {
            await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);
        }

        var now = clock.GetUtcNow();
        string? deniedRule = null;
        TimeSpan? retryAfter = null;

        // Süren ağ engeli her şeyden önce: engelli ağdan hiçbir SMS gitmez (hangi telefon olduğuna bakılmaz).
        if (request.NetworkBlock is not null &&
            await AbuseBlockStore.RemainingAsync(db, AbuseBlockKeys.Network(request.Network), now, cancellationToken) is { } remaining)
        {
            deniedRule = SmsUsageRules.NetworkBlocked;
            retryAfter = Positive(remaining);
        }
        else
        {
            (deniedRule, retryAfter) = await EvaluateAsync(db, request, now, cancellationToken);

            // Ağ boyutundaki bir eşik aşıldı: o ağı engelle (süre uzamaz) ve engelin süresini bildir.
            if (deniedRule is not null && request.NetworkBlock is { } block && block > TimeSpan.Zero &&
                request.Rules.FirstOrDefault(r => r.Name == deniedRule) is UsageWindowRule { Dimension: UsageDimension.Network } or UsageDistinctPhonesRule { Dimension: UsageDimension.Network })
            {
                await AbuseBlockStore.BlockAsync(db, AbuseBlockKeys.Network(request.Network), now, block, deniedRule, cancellationToken);
                retryAfter = block;
            }
        }

        var log = new SmsSendLog
        {
            PhoneHash = request.PhoneHash,
            Network = request.Network,
            CreatedAt = now,
            Kind = request.Kind,
            Result = deniedRule is not null ? SmsSendResult.Blocked : request.Simulated ? SmsSendResult.Suppressed : SmsSendResult.Queued,
            Reason = deniedRule,
            ChallengeId = request.ChallengeId,
        };
        db.SmsSendLogs.Add(log);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new UsageDecision(deniedRule is null, log.Id, deniedRule, retryAfter);
    }

    public async Task CompleteAsync(Guid logId, SmsSendResult result, string? reason = null, string? providerMessageId = null, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var trimmed = reason is { Length: > 200 } ? reason[..200] : reason;
        await db.SmsSendLogs.Where(l => l.Id == logId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(l => l.Result, result)
                    .SetProperty(l => l.Reason, trimmed)
                    .SetProperty(l => l.ProviderMessageId, providerMessageId),
                cancellationToken);
    }

    private static async Task<(string? Rule, TimeSpan? RetryAfter)> EvaluateAsync(
        AppDbContext db, UsageRequest request, DateTimeOffset now, CancellationToken ct)
    {
        // Yalnızca gerçekten SMS harcayanlar sayılır; Blocked kayıtlar sayılmaz. Suppressed (gönderilmeyen) kayıtlar telefon ve
        // ağ sayaçlarına girer ama genel harcamaya girmez.
        IQueryable<SmsSendLog> Scope(UsageDimension dimension, TimeSpan window)
        {
            var since = now - window;
            var query = db.SmsSendLogs.AsNoTracking()
                .Where(l => l.Kind == request.Kind && l.Result != SmsSendResult.Blocked && l.CreatedAt > since);
            return dimension switch
            {
                UsageDimension.Phone => query.Where(l => l.PhoneHash == request.PhoneHash),
                UsageDimension.Network => query.Where(l => l.Network == request.Network),
                UsageDimension.PhoneNetwork => query.Where(l => l.PhoneHash == request.PhoneHash && l.Network == request.Network),
                _ => query.Where(l => l.Result != SmsSendResult.Suppressed),
            };
        }

        foreach (var rule in request.Rules)
        {
            switch (rule)
            {
                case UsageWindowRule window:
                {
                    var query = Scope(window.Dimension, window.Window);
                    if (await query.CountAsync(ct) >= window.Limit)
                    {
                        // Sınırı dolduran en eski kayıt pencereden çıkınca bir hak açılır.
                        var edge = await query.OrderByDescending(l => l.CreatedAt).Skip(window.Limit - 1)
                            .Select(l => l.CreatedAt).FirstAsync(ct);
                        return (window.Name, Positive(edge + window.Window - now));
                    }

                    break;
                }

                case UsageCooldownRule cooldown when cooldown.Base > TimeSpan.Zero:
                {
                    var query = Scope(cooldown.Dimension, cooldown.Window);
                    var count = await query.CountAsync(ct);
                    if (count > 0)
                    {
                        var last = await query.MaxAsync(l => l.CreatedAt, ct);
                        var wait = TimeSpan.FromSeconds(Math.Min(
                            cooldown.Max.TotalSeconds,
                            cooldown.Base.TotalSeconds * Math.Pow(cooldown.Factor, count - 1)));
                        var remaining = last + wait - now;
                        if (remaining > TimeSpan.Zero)
                        {
                            return (cooldown.Name, Positive(remaining));
                        }
                    }

                    break;
                }

                case UsageConversionRule conversion:
                {
                    // Bu pencerede zaten SMS almış telefon (yeniden gönderme) etkilenmez: kural "yeni" telefonlar içindir.
                    var since = now - conversion.Window;
                    var known = await db.SmsSendLogs.AsNoTracking().AnyAsync(
                        l => l.Kind == request.Kind && l.Result != SmsSendResult.Blocked && l.PhoneHash == request.PhoneHash && l.CreatedAt > since, ct);
                    if (known)
                    {
                        break;
                    }

                    var measured = await SmsConversion.MeasureAsync(db, request.Kind, since, ct);
                    if (measured.Sent >= conversion.MinRequests && measured.Rate < conversion.MinSuccessRate)
                    {
                        return (conversion.Name, CircuitRetryAfter);
                    }

                    break;
                }

                case UsageDistinctPhonesRule distinct:
                {
                    var query = Scope(distinct.Dimension, distinct.Window);
                    var known = await query.AnyAsync(l => l.PhoneHash == request.PhoneHash, ct);
                    if (!known)
                    {
                        var phones = await query.Select(l => l.PhoneHash).Distinct().CountAsync(ct);
                        if (phones >= distinct.Limit)
                        {
                            // Bir telefonun penceredeki SON kaydı çıkınca sayı düşer: en erken biten.
                            var soonest = await query.GroupBy(l => l.PhoneHash)
                                .Select(g => g.Max(l => l.CreatedAt)).OrderBy(t => t).FirstAsync(ct);
                            return (distinct.Name, Positive(soonest + distinct.Window - now));
                        }
                    }

                    break;
                }
            }
        }

        return (null, null);
    }

    private static TimeSpan Positive(TimeSpan value) => value < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : value;
}
