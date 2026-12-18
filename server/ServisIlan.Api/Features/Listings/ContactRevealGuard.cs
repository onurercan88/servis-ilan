using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Telefon açma (GET /api/listings/{id}/contact) için numara toplama (scraping) koruması. Sınırlar FARKLI ilanları sayar:
/// kullanıcı başına dakikada 10, saatte 60, günde 200; ağ (IP) başına dakikada 20, saatte 120. Aynı kullanıcı aynı
/// ilanı aynı gün içinde tekrar açarsa (arama sonra WhatsApp gibi) hiçbir sayaca yazılmaz: işlem eşgüçlüdür.
///
/// İki aşamalıdır: önce BÜTÜN sayaçlar okunur (hiçbir şey tüketmeden); biri doluysa 429 verilir ve reddedilen istek hiçbir
/// kota tüketmez (dakikalık reddin saatlik/günlük hakkı eritmesi önlenir). Hepsi uygunsa sayaçlar artırılır ve son olarak
/// "bu ilan bugün açıldı" işareti konur. İşaret, (kullanıcı, ilan) çiftinin HMAC özetidir (ham çift tabloya yazılmaz: kimin hangi
/// numaraya baktığının günlüğü tutulmaz) ve yalnızca sınırlardan geçildikten sonra konur; reddedilen istek işaret bırakıp
/// sonraki denemenin sınırı atlamasına yol açmaz. Sayaçlar PostgreSQL'dedir (yeniden başlatmada sıfırlanmaz, çok örnekte paylaşılır).
/// Eşzamanlı iki istek aynı sınıra aynı anda yaklaşırsa tüketme aşamasında atomik sayaç fazlasını reddeder (sınır aşılmaz).
///
/// Çağıran bir işlem açmışsa tüm sayaç işlemleri o işlemin bağlamında (isteğin kendi AppDbContext'i), yani AYNI bağlantıda çalışır: işlem
/// bağlantıyı tutarken havuzdan ikinci bağlantı istenirse, havuz dolunca istekler birbirini beklerdi.
/// </summary>
public sealed class ContactRevealGuard(
    AppDbContext db,
    IQuotaCounter quota,
    IClientNetwork network,
    SecretHasher hasher,
    UserQuotaSubject quotaSubject,
    TimeProvider clock,
    IOptions<AbuseOptions> abuse,
    IOptions<ListingLimitsOptions> limits)
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private sealed record Rule(string Bucket, string Subject, TimeSpan Window, int Limit, string Message);

    /// <returns>Bu açma yeni mi (ilk kez, sayaçlara yazıldı)? false: bugün zaten açılmıştı, sayaçlara dokunulmadı.</returns>
    /// <exception cref="ApiException">429 rate_limited (Retry-After ile): bir sınır aşıldı; hiçbir kota tüketilmedi.</exception>
    public async Task<bool> TryRevealAsync(Guid userId, Guid listingId, CancellationToken cancellationToken)
    {
        var pair = hasher.HashFor("contact-seen", $"{userId:N}:{listingId:N}");
        if (await quota.PeekAsync(db, "contact.seen", pair, Day, cancellationToken) > 0)
        {
            return false;
        }

        var rules = Rules(await quotaSubject.ForAsync(userId, cancellationToken), network.Key);

        // 1. aşama: yalnızca oku. Birden çok sınır doluysa en geç açılanın süresi ve iletisi döner.
        Rule? blocking = null;
        var blockingWait = TimeSpan.Zero;
        foreach (var rule in rules)
        {
            if (await quota.PeekAsync(db, rule.Bucket, rule.Subject, rule.Window, cancellationToken) < rule.Limit)
            {
                continue;
            }

            var wait = RemainingIn(rule.Window);
            if (wait >= blockingWait)
            {
                blocking = rule;
                blockingWait = wait;
            }
        }

        if (blocking is not null)
        {
            throw ApiException.RateLimited(blockingWait, blocking.Message);
        }

        // 2. aşama: tüket. Sayaç atomiktir; eşzamanlı istek sınırı aşarsa burada reddedilir.
        foreach (var rule in rules)
        {
            var result = await quota.TryConsumeAsync(db, rule.Bucket, rule.Subject, rule.Window, rule.Limit, cancellationToken);
            if (!result.Allowed)
            {
                throw ApiException.RateLimited(result.RetryAfter, rule.Message);
            }
        }

        await quota.TryConsumeAsync(db, "contact.seen", pair, Day, 1, cancellationToken);
        return true;
    }

    private Rule[] Rules(string user, string net)
    {
        var perDay = abuse.Value.Quotas.ContactRevealPerDay;
        var o = limits.Value;
        return
        [
            new("contact.user.minute", user, Minute, o.ContactPerUserPerMinute, "Çok hızlı davranıyorsunuz. Biraz bekleyip tekrar deneyin."),
            new("contact.user.hour", user, Hour, o.ContactPerUserPerHour, "Kısa sürede çok fazla ilanın iletişim bilgisine baktınız. Biraz sonra tekrar deneyin."),
            new("contact.user.day", user, Day, perDay, $"Bugün en fazla {perDay} farklı ilanın iletişim bilgisine bakabilirsiniz."),
            new("contact.net.minute", net, Minute, o.ContactPerNetworkPerMinute, "Bu bağlantıdan çok hızlı istek geliyor. Biraz bekleyip tekrar deneyin."),
            new("contact.net.hour", net, Hour, o.ContactPerNetworkPerHour, "Bu bağlantıdan kısa sürede çok fazla ilanın iletişim bilgisine bakıldı. Biraz sonra tekrar deneyin."),
        ];
    }

    /// <summary>Şu anki UTC-hizalı pencerenin bitimine kalan süre (kota sayacıyla aynı pencere tanımı).</summary>
    private TimeSpan RemainingIn(TimeSpan window)
    {
        var elapsed = clock.GetUtcNow().UtcTicks % window.Ticks;
        return TimeSpan.FromTicks(window.Ticks - elapsed);
    }
}
