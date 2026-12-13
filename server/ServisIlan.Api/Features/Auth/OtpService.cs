using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Options;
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
    IOptions<AbuseOptions> abuseOptions)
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
        var result = suppressed
            ? await dispatcher.SimulateOtpAsync(phone, challengeId, cancellationToken)
            : await dispatcher.SendOtpAsync(phone, code, challengeId, cancellationToken);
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
                // Yeni kod YALNIZCA SMS gittikten sonra kaydedilir: sınıra takılan istek eski geçerli kodu bozamaz (F).
                // İptal belirteci verilmez: SMS gittiyse istemci bağlantısı kopsa bile kod kaydedilmeli, yoksa gelen kod "hatalı" çıkar.
                await StoreChallengeAsync(challengeId, phone, code, CancellationToken.None);
                return;

            case SmsDispatchStatus.Throttled:
                throw Throttled(result);

            default:
                // Tavan, devre kesici ya da sağlayıcı hatası: istemci için hepsi "şu an gönderilemiyor".
                throw new ApiException(
                    503,
                    ErrorCodes.SmsUnavailable,
                    "Doğrulama kodu şu anda gönderilemiyor. Lütfen biraz sonra tekrar deneyin.");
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
                await RegisterFailureAsync(phoneHash, pairHash, cancellationToken);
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

    private async Task RegisterFailureAsync(string phoneHash, string pairHash, CancellationToken cancellationToken)
    {
        // Saatte N yanlıştan sonra kilit konur: ilk N-1 yanlış serbest, N'inci kotayı aşar. Önce yanlış yapan ağ kilitlenir
        // (sahibi başka ağdan etkilenmez); çok ağdan gelen tahminler daha yüksek tavanda telefonu herkese kilitler.
        var auth = authOptions.Value;
        var duration = TimeSpan.FromMinutes(auth.VerifyLockMinutes);
        var mine = await quota.TryConsumeAsync(FailBucket, pairHash, Hour, auth.VerifyFailuresBeforeLock - 1, cancellationToken);
        if (!mine.Allowed)
        {
            await blocker.BlockAsync(AbuseBlockKeys.PhoneNetworkLock(pairHash), duration, "otp.verify.failures", cancellationToken);
        }

        var total = await quota.TryConsumeAsync(FailBucket, phoneHash, Hour, auth.VerifyFailuresBeforePhoneLock - 1, cancellationToken);
        if (!total.Allowed)
        {
            await blocker.BlockAsync(AbuseBlockKeys.PhoneLock(phoneHash), duration, "otp.verify.failures.phone", cancellationToken);
        }
    }

    private async Task StoreChallengeAsync(Guid id, string phone, string code, CancellationToken cancellationToken)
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

        // Yeni istek eskisini geçersiz kılar (doğrulama zaten en yeniye bakar; eskiler de kapatılır).
        await db.OtpChallenges
            .Where(c => c.Phone == phone && c.Id != id && c.UsedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.UsedAt, now), cancellationToken);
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
