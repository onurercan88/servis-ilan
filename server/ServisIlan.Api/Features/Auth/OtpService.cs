using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Auth;

public sealed record OtpVerification(Guid ChallengeId, string Phone, string PhoneHash);

/// <summary>
/// Tek kullanımlık doğrulama kodu: (1) kod isteme (SMS gönderimi ve maliyet korumaları), (2) kod doğrulama
/// (deneme sınırları, kilit). Hesabın var olup olmadığı BURADA hiçbir yanıttan anlaşılamaz: tüm numaralar için
/// yanıt biçimi, durum kodu ve (yaklaşık) süre aynıdır.
/// </summary>
public sealed class OtpService(
    AppDbContext db,
    ISmsDispatcher dispatcher,
    SecretHasher hasher,
    IQuotaCounter quota,
    IAbuseBlocker blocker,
    IClientNetwork network,
    SmsRuntime runtime,
    TimeProvider clock,
    IOptions<AuthOptions> authOptions,
    IOptions<SmsOptions> smsOptions,
    IOptions<AbuseOptions> abuseOptions,
    IOptions<AdminOptions> adminOptions,
    ILogger<OtpService> logger)
{
    public const string PhoneError = "Geçerli bir cep telefonu girin (5XX XXX XX XX).";

    private const string VerifyBucket = "otp.verify";
    private const string FailBucket = "otp.fail";
    private const string AttemptBucket = "otp.try";
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    /// <summary>Kod ister. Başarıda hiçbir şey döndürmez (204); hesabın varlığı sızmaz.</summary>
    public async Task RequestAsync(string? phoneInput, CancellationToken cancellationToken)
    {
        var phone = PhoneNumber.Normalize(phoneInput) ?? throw ApiException.Validation(PhoneError);
        var sms = smsOptions.Value;

        // E) Ucuz ret: SMS, sağlayıcıya ve sayaçlara dokunmadan.
        if (sms.AllowedPrefixes.Count > 0 && !sms.AllowedPrefixes.Any(p => phone.StartsWith(p, StringComparison.Ordinal)))
        {
            throw ApiException.Validation("Bu telefon numarasına doğrulama kodu gönderilemiyor.");
        }

        // D) Çok yanlış denemeyle kilitlenen telefona (ya da o telefon için kilitlenen ağa) yeni SMS gönderilmez (maliyet yok).
        // Kilit her numaraya aynı uygulanır.
        var phoneHash = hasher.PhoneHash(phone);
        await EnsureNotLockedAsync(phoneHash, PairHash(phoneHash), cancellationToken);

        var challengeId = Guid.CreateVersion7();

        // İnceleme hesabı ve sabit kod (yalnızca geliştirme/test): SMS yok, gönderim sınırları yok.
        if (FixedCodeFor(phone) is { } fixedCode)
        {
            await StoreChallengeAsync(challengeId, phone, fixedCode, cancellationToken);
            return;
        }

        // Engelli numara ya da engelli kullanıcı: SMS gitmez ama AYNI sınırlar işletilir (bekleme, ağ eşikleri, tavanlar), yani
        // yanıtlar diğer numaralardan ayırt edilemez; yalnızca sağlayıcı süresi kadar bekletilir (zamanlama benzerliği).
        var suppressed = sms.NormalizedBlockedPhones.Contains(phone) ||
            await db.Users.AsNoTracking().AnyAsync(u => u.Phone == phone && u.Status == UserStatus.Blocked, cancellationToken);

        var code = OtpCode.Generate();

        // Kod, gönderim hakkı alındıktan sonra ama SMS'ten ÖNCE kaydedilir: kayıt başarısız olursa (ör. veritabanı doygun) SMS hiç gitmez,
        // kullanıcıya gelen ama doğrulanamayan boşuna bir SMS yedirilmez. Sınıra takılan istek buraya hiç gelmez, yani eski geçerli
        // kodu bozamaz (F). İptal belirteci verilmez: hak alındıysa istemci bağlantısı kopsa bile SMS ve kayıt birlikte tamamlanmalı.
        var result = suppressed
            ? await dispatcher.SimulateOtpAsync(phone, challengeId, cancellationToken)
            : await dispatcher.SendOtpAsync(phone, code, challengeId, cancellationToken, () => AddChallengeAsync(challengeId, phone, code, CancellationToken.None));
        if (suppressed && result.Status == SmsDispatchStatus.Sent)
        {
            var typical = runtime.TypicalSendDuration;
            if (typical > TimeSpan.Zero)
            {
                await Task.Delay(typical, CancellationToken.None);
            }

            // Deneme ve kilit davranışı diğer numaralarla aynı olsun diye kayıt yine yazılır, ama HİÇBİR kodla eşleşmez
            // (altı haneli olmayan rastgele bir değerin özeti). Üretilip gönderilmeyen "code" saklanmaz: tahmin edilse bile
            // engelli numara doğrulanamasın.
            await StoreChallengeAsync(challengeId, phone, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)), CancellationToken.None);
            return;
        }

        switch (result.Status)
        {
            case SmsDispatchStatus.Sent:
                // Kod SMS'ten önce kaydedildi; burada yalnızca eski kodlar kapatılır. Doğrulama zaten EN YENİ kodu seçtiğinden bu adım
                // derinlemesine savunmadır: başarısız olması kullanıcıya hata olarak yansımaz.
                await CloseOlderChallengesQuietlyAsync(challengeId, phone);
                return;

            case SmsDispatchStatus.Throttled:
                throw Throttled(result);

            default:
                // Sağlayıcı hatasında SMS gitmedi: kaydedilen kod silinir, böylece daha önceki geçerli kod yeniden en yeni olur.
                if (result.Status == SmsDispatchStatus.ProviderFailed)
                {
                    await DiscardChallengeQuietlyAsync(challengeId);
                }

                // Tavan, devre kesici, yoğunluk kapısı ya da sağlayıcı hatası: istemci için hepsi "şu an gönderilemiyor".
                // Retry-After sınırlayıcıdan gelir: tavanda pencere kayıp bir hak açılana kadar, devre kesicide kısa sabit bir ipucu
                // (60 sn; kesin açılış zamanı değil), yoğunlukta 5 sn; sağlayıcı hatasında yok. Değer tüm numaralar için aynıdır
                // (hesabın varlığını sızdırmaz).
                throw new ApiException(
                    503,
                    ErrorCodes.SmsUnavailable,
                    "Doğrulama kodu şu anda gönderilemiyor. Lütfen biraz sonra tekrar deneyin.",
                    result.RetryAfter);
        }
    }

    /// <summary>
    /// Kodu doğrular (login/register ortak). Doğruysa denemeyi sayar ve doğrulandı olarak işaretler ama kodu TÜKETMEZ:
    /// tüketme, hesap işlemiyle aynı işlemde <see cref="ConsumeAsync"/> ile yapılır (hesap bulunamadıysa kod geçerli kalır).
    /// Yanlışsa 400 invalid_otp; kilitliyse ya da kota dolduysa 429.
    ///
    /// Deneme hakkı, kota ve kilit (telefon, ağ) çiftine yazılır: numarayı bilen başka biri, sahibinin istediği kodu kendi
    /// ağından öldüremez ya da sahibini kilitleyemez. Dağıtık tahmini kod başına ve telefon başına üst tavanlar sınırlar.
    /// </summary>
    public async Task<OtpVerification> VerifyAsync(string phone, string? code, CancellationToken cancellationToken)
    {
        var phoneHash = hasher.PhoneHash(phone);
        var pairHash = PairHash(phoneHash);
        var auth = authOptions.Value;
        var now = clock.GetUtcNow();

        await EnsureNotLockedAsync(phoneHash, pairHash, cancellationToken);

        var challenge = await db.OtpChallenges.AsNoTracking()
            .Where(c => c.Phone == phone)
            .OrderByDescending(c => c.CreatedAt).ThenByDescending(c => c.Id)
            .FirstOrDefaultAsync(cancellationToken);

        // Tahmin edilecek bir kod yoksa (hiç istenmemiş, kullanılmış, süresi dolmuş ya da denemeleri bitmiş) doğru cevap bulunamaz:
        // sayaçlara ve kilide DOKUNULMAZ. Aksi halde herkes kod istemeden, SMS harcatmadan, yalnızca yanlış kod göndererek
        // BAŞKASININ numarasını kilitleyebilir ya da kotasını tüketebilirdi. Bu yoldaki gürültüyü IP sınırı tutar.
        if (challenge is null || challenge.UsedAt is not null || challenge.ExpiresAt <= now || challenge.Attempts >= auth.OtpMaxAttemptsPerCode)
        {
            throw InvalidCode();
        }

        // Altı hane değilse tahmin değildir: hiçbir hak ya da kota harcanmaz, ama aynı yanıt verilir.
        if (!IsSixDigits(code))
        {
            throw InvalidCode();
        }

        // Bu ağın bu koddaki hakkı (atomik sayaç: eşzamanlı istekler aşamaz). Dolunca kod yalnızca BU ağ için ölür.
        var mine = await quota.TryConsumeAsync(
            AttemptBucket, hasher.HashFor("otp.try", $"{challenge.Id:N}|{network.Key}"), Day, auth.OtpMaxAttempts, cancellationToken);
        if (!mine.Allowed)
        {
            throw InvalidCode();
        }

        var allowed = await quota.TryConsumeAsync(VerifyBucket, pairHash, Hour, abuseOptions.Value.Quotas.OtpVerifyPerPhonePerHour, cancellationToken);
        if (!allowed.Allowed)
        {
            throw ApiException.RateLimited(allowed.RetryAfter);
        }

        var correct = false;
        // Kodun tüm ağlardan toplam hakkı tek atomik UPDATE ile ayrılır.
        var reserved = await db.OtpChallenges
            .Where(c => c.Id == challenge.Id && c.Attempts < auth.OtpMaxAttemptsPerCode && c.UsedAt == null && c.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Attempts, c => c.Attempts + 1), cancellationToken);
        if (reserved == 1)
        {
            correct = hasher.VerifyOtp(challenge.CodeHash, challenge.Id, phone, code!);
        }

        if (!correct)
        {
            // Yalnızca gerçek bir tahmin (deneme hakkı harcayan) yanlışsa sayılır; eşzamanlı yarışta hak alamayan istek sayılmaz.
            if (reserved == 1)
            {
                await RegisterFailureAsync(phone, phoneHash, pairHash, cancellationToken);
            }

            throw InvalidCode();
        }

        await db.OtpChallenges.Where(c => c.Id == challenge.Id && c.VerifiedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.VerifiedAt, now), cancellationToken);
        return new OtpVerification(challenge.Id, phone, phoneHash);
    }

    /// <summary>Kodu tüketir (tek kullanımlık). Eşzamanlı ikinci kullanım 0 satır etkiler: geçersiz sayılır.</summary>
    public async Task ConsumeAsync(Guid challengeId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var consumed = await db.OtpChallenges
            .Where(c => c.Id == challengeId && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), cancellationToken);
        if (consumed != 1)
        {
            throw InvalidCode();
        }
    }

    /// <summary>(telefon, ağ) çiftinin anahtarlı özeti: sayaç ve kilit anahtarında ne telefon ne adres görünür.</summary>
    private string PairHash(string phoneHash) => hasher.HashFor("otp.phone-network", $"{phoneHash}|{network.Key}");

    private async Task EnsureNotLockedAsync(string phoneHash, string pairHash, CancellationToken cancellationToken)
    {
        var remaining = await blocker.RemainingAsync(AbuseBlockKeys.PhoneLock(phoneHash), cancellationToken)
            ?? await blocker.RemainingAsync(AbuseBlockKeys.PhoneNetworkLock(pairHash), cancellationToken);
        if (remaining is { } locked)
        {
            throw ApiException.RateLimited(locked);
        }
    }

    private async Task RegisterFailureAsync(string phone, string phoneHash, string pairHash, CancellationToken cancellationToken)
    {
        // Saatte N yanlıştan sonra kilit konur: ilk N-1 yanlış serbest, N'inci kotayı aşar. Önce yanlış yapan ağ kilitlenir
        // (sahibi başka ağdan etkilenmez); çok ağdan gelen tahminler daha yüksek tavanda telefonu herkese kilitler.
        var auth = authOptions.Value;
        var duration = TimeSpan.FromMinutes(auth.VerifyLockMinutes);
        var mine = await quota.TryConsumeAsync(FailBucket, pairHash, Hour, auth.VerifyFailuresBeforeLock - 1, cancellationToken);
        if (!mine.Allowed &&
            await blocker.BlockAsync(AbuseBlockKeys.PhoneNetworkLock(pairHash), duration, "otp.verify.failures", cancellationToken))
        {
            await WarnIfStaffAsync(phone, "ağ");
        }

        var total = await quota.TryConsumeAsync(FailBucket, phoneHash, Hour, auth.VerifyFailuresBeforePhoneLock - 1, cancellationToken);
        if (!total.Allowed &&
            await blocker.BlockAsync(AbuseBlockKeys.PhoneLock(phoneHash), duration, "otp.verify.failures.phone", cancellationToken))
        {
            await WarnIfStaffAsync(phone, "telefon");
        }
    }

    /// <summary>
    /// Yönetici ya da moderatör numarasında doğrulama kilidi YENİ konduysa Warning yazar: yetkili hesabı hedefleyen kaba kuvvet denemesi
    /// işletmeciye görünür olsun. Telefon yalnızca maskeli (son 4 hane) yazılır. Yalnızca günlük içindir: arama hatası doğrulama
    /// yanıtını (400 invalid_otp) bozmaz.
    /// </summary>
    private async Task WarnIfStaffAsync(string phone, string scope)
    {
        try
        {
            var staff = adminOptions.Value.IsAdminPhone(phone) ||
                await db.Users.AsNoTracking().AnyAsync(u => u.Phone == phone && u.StaffRole != StaffRole.None && u.Status != UserStatus.Deleted, CancellationToken.None);
            if (staff)
            {
                logger.LogWarning(
                    "Yönetici/moderatör numarasında çok sayıda yanlış doğrulama kodu: {Scope} kilidi devreye girdi (numara {Phone}). Kod tahmini denemesi olabilir.",
                    scope,
                    PhoneMask.Mask(phone));
            }
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Doğrulama kilidi uyarısı yazılamadı");
        }
    }

    private async Task StoreChallengeAsync(Guid id, string phone, string code, CancellationToken cancellationToken)
    {
        await AddChallengeAsync(id, phone, code, cancellationToken);

        // Yeni istek eskisini geçersiz kılar (doğrulama zaten en yeniye bakar; eskiler de kapatılır).
        await CloseOlderChallengesAsync(id, phone, cancellationToken);
    }

    private async Task AddChallengeAsync(Guid id, string phone, string code, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        db.OtpChallenges.Add(new OtpChallenge
        {
            Id = id,
            Phone = phone,
            CodeHash = hasher.OtpCodeHash(id, phone, code),
            CreatedAt = now,
            ExpiresAt = now + authOptions.Value.OtpTtl,
        });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// <paramref name="id"/> kodundan ESKİ kodları kapatır. Kod SMS'ten önce kaydedildiğinden iki istek aynı numara için üst üste binebilir
    /// (ilkinin SMS'i yavaş, ikincisi sonradan kaydedilip önce bitmiş): kapatma yalnızca bu kodun kayıt anından önce ya da aynı anda yazılmış
    /// kodlara dokunur, daha YENİ bir kodu kapatmaz (doğrulama en yeniye baktığından aksi halde hiçbir kod çalışmazdı). Kod satırı
    /// yoksa (silinmişse) alt sorgu boş döner ve hiçbir şey kapanmaz. Eşit zaman damgası eski sayılır (donuk saatli testler;
    /// gerçek saatte iki kodun aynı mikrosaniyede yazılması beklenmez).
    /// </summary>
    private Task<int> CloseOlderChallengesAsync(Guid id, string phone, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var createdAt = db.OtpChallenges.Where(n => n.Id == id).Select(n => n.CreatedAt);
        return db.OtpChallenges
            .Where(c => c.Phone == phone && c.Id != id && c.UsedAt == null && c.CreatedAt <= createdAt.First())
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), cancellationToken);
    }

    /// <summary>SMS gittikten sonra eski kodları kapatır; başarısız olursa yalnızca günlüğe yazar (kod zaten kayıtlı ve en yenidir).</summary>
    private async Task CloseOlderChallengesQuietlyAsync(Guid id, string phone)
    {
        try
        {
            await CloseOlderChallengesAsync(id, phone, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Eski doğrulama kodları kapatılamadı");
        }
    }

    /// <summary>Gönderilemeyen SMS'in önceden kaydedilmiş kodunu siler; silinemezse (süresi 5 dakikada dolar) yalnızca günlüğe yazar.</summary>
    private async Task DiscardChallengeQuietlyAsync(Guid id)
    {
        try
        {
            await db.OtpChallenges.Where(c => c.Id == id).ExecuteDeleteAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Gönderilemeyen doğrulama kodu silinemedi");
        }
    }

    private string? FixedCodeFor(string phone)
    {
        var auth = authOptions.Value;
        return auth.FindReviewCode(phone) ?? (auth.HasFixedOtpCode ? auth.FixedOtpCode : null);
    }

    private static ApiException InvalidCode() =>
        new(400, ErrorCodes.InvalidOtp, "Doğrulama kodu hatalı ya da süresi dolmuş.");

    private static bool IsSixDigits(string? value) =>
        value is { Length: 6 } && value.All(c => c is >= '0' and <= '9');

    /// <summary>Telefon sınırları "X saniye sonra tekrar deneyin."; ağ sınırı ve engeli hiçbir ayrıntı vermez.</summary>
    private static ApiException Throttled(SmsDispatchResult result)
    {
        var wait = result.RetryAfter is { } w && w > TimeSpan.Zero ? w : TimeSpan.FromMinutes(1);
        var network = result.Rule is SmsUsageRules.NetworkBlocked or SmsUsageRules.NetworkHour or SmsUsageRules.NetworkDay
            or SmsUsageRules.NetworkPhonesHour or SmsUsageRules.NetworkPhonesDay;
        return network ? ApiException.RateLimited(wait) : ApiException.RateLimited(wait, WaitMessage(wait));
    }

    internal static string WaitMessage(TimeSpan wait)
    {
        var seconds = (int)Math.Ceiling(wait.TotalSeconds);
        if (seconds <= 120)
        {
            return $"{Math.Max(1, seconds)} saniye sonra tekrar deneyin.";
        }

        var minutes = (int)Math.Ceiling(wait.TotalMinutes);
        return minutes <= 120 ? $"{minutes} dakika sonra tekrar deneyin." : $"{(int)Math.Ceiling(wait.TotalHours)} saat sonra tekrar deneyin.";
    }
}
