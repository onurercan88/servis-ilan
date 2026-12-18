using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Infrastructure.Options;

/// <summary>Kimlik doğrulama ayarları (bölüm: Auth; ortam değişkeni: Auth__Secret ...).</summary>
public sealed class AuthOptions
{
    public const string Section = "Auth";

    /// <summary>
    /// OTP ve telefon özetleri için HMAC anahtar malzemesi. Üretimde en az 32 karakter, ortam
    /// değişkeninden gelmeli (kodda ya da depoda durmaz). Değişirse bekleyen kodlar ve SMS sayaçları sıfırlanır.
    /// </summary>
    public string Secret { get; set; } = "";

    public int OtpTtlMinutes { get; set; } = 5;

    /// <summary>Bir kodun AYNI ağdan en çok kaç kez denenebileceği (varsayılan 5).</summary>
    public int OtpMaxAttempts { get; set; } = 5;

    /// <summary>Bir kodun tüm ağlardan toplam deneme tavanı (varsayılan 15): dağıtık tahmini sınırlar.</summary>
    public int OtpMaxAttemptsPerCode { get; set; } = 15;

    /// <summary>Oturum anahtarının kayan süresi (gün): kullanılmadıkça bu kadar sonra dolar, kullanıldıkça günde bir uzar.</summary>
    public int TokenDays { get; set; } = 90;

    /// <summary>
    /// Oturum anahtarının MUTLAK ömrü (gün), oluşturulduğu andan başlar: kayan süre bu sınırı aşamaz, sınır dolunca anahtar
    /// ne kadar sık kullanılmış olursa olsun geçersiz olur (çalınan anahtar sonsuza dek yaşamasın). <see cref="TokenDays"/> değerinden küçük olamaz.
    /// </summary>
    public int TokenMaxAgeDays { get; set; } = 365;

    /// <summary>Bir telefon için AYNI ağdan 1 saatte bu kadar yanlış koddan sonra o (telefon, ağ) çifti kilitlenir (varsayılan 10).</summary>
    public int VerifyFailuresBeforeLock { get; set; } = 10;

    /// <summary>Tüm ağlardan toplam: 1 saatte bu kadar yanlıştan sonra telefon her ağa kilitlenir (varsayılan 30).</summary>
    public int VerifyFailuresBeforePhoneLock { get; set; } = 30;

    /// <summary>Doğrulama kilidinin süresi, dakika (varsayılan 60). Kilit gerçek kullanıcıya da uygulanır (429).</summary>
    public int VerifyLockMinutes { get; set; } = 60;

    /// <summary>YALNIZCA Development/Testing: her telefon için geçerli sabit kod. Başka ortamda DOLUYSA uygulama açılmaz.</summary>
    public string? FixedOtpCode { get; set; }

    /// <summary>
    /// App Store inceleme hesapları (telefon + sabit kod). Açıkça yapılandırılırsa üretimde de çalışır;
    /// varsayılan boş. Ortam: Auth__ReviewAccounts__0__Phone / Auth__ReviewAccounts__0__Code.
    /// </summary>
    public List<ReviewAccountOptions> ReviewAccounts { get; set; } = [];

    public TimeSpan OtpTtl => TimeSpan.FromMinutes(OtpTtlMinutes);
    public TimeSpan TokenLifetime => TimeSpan.FromDays(TokenDays);
    public TimeSpan TokenMaxAge => TimeSpan.FromDays(TokenMaxAgeDays);

    public bool HasFixedOtpCode => !string.IsNullOrWhiteSpace(FixedOtpCode);

    /// <summary>Normalleştirilmiş telefona karşılık gelen inceleme hesabı kodu; yoksa null.</summary>
    public string? FindReviewCode(string normalizedPhone) => ReviewAccounts
        .FirstOrDefault(a => PhoneNumber.Normalize(a.Phone) == normalizedPhone)?.Code;
}

public sealed class ReviewAccountOptions
{
    public string Phone { get; set; } = "";
    public string Code { get; set; } = "";
}

internal sealed class AuthOptionsValidator(IHostEnvironment environment, IOptions<AdminOptions> admin) : IValidateOptions<AuthOptions>
{
    public ValidateOptionsResult Validate(string? name, AuthOptions options)
    {
        var errors = new List<string>();
        var relaxed = environment.IsRelaxed();

        if (string.IsNullOrWhiteSpace(options.Secret))
        {
            errors.Add("Auth:Secret boş. En az 32 karakterlik rastgele bir değer verin (ortam değişkeni: Auth__Secret).");
        }
        else if (options.Secret.Length < (relaxed ? 16 : 32))
        {
            errors.Add($"Auth:Secret çok kısa: en az {(relaxed ? 16 : 32)} karakter olmalı.");
        }
        else if (!relaxed && options.Secret.StartsWith("dev-", StringComparison.OrdinalIgnoreCase))
        {
            errors.Add("Auth:Secret geliştirme değerine benziyor (dev- ile başlıyor); üretimde ortam değişkeniyle gerçek bir sır verin.");
        }

        if (options.OtpTtlMinutes is < 1 or > 15)
        {
            errors.Add("Auth:OtpTtlMinutes 1 ile 15 arasında olmalı.");
        }

        if (options.OtpMaxAttempts is < 1 or > 10)
        {
            errors.Add("Auth:OtpMaxAttempts 1 ile 10 arasında olmalı.");
        }

        if (options.TokenDays is < 1 or > 365)
        {
            errors.Add("Auth:TokenDays 1 ile 365 arasında olmalı.");
        }

        if (options.TokenMaxAgeDays < options.TokenDays || options.TokenMaxAgeDays > 3650)
        {
            errors.Add("Auth:TokenMaxAgeDays, Auth:TokenDays ile 3650 arasında olmalı.");
        }

        if (options.VerifyFailuresBeforeLock is < 2 or > 100)
        {
            errors.Add("Auth:VerifyFailuresBeforeLock 2 ile 100 arasında olmalı.");
        }

        if (options.OtpMaxAttemptsPerCode < options.OtpMaxAttempts || options.OtpMaxAttemptsPerCode > 50)
        {
            errors.Add("Auth:OtpMaxAttemptsPerCode, Auth:OtpMaxAttempts ile 50 arasında olmalı.");
        }

        if (options.VerifyFailuresBeforePhoneLock < options.VerifyFailuresBeforeLock || options.VerifyFailuresBeforePhoneLock > 1000)
        {
            errors.Add("Auth:VerifyFailuresBeforePhoneLock, Auth:VerifyFailuresBeforeLock ile 1000 arasında olmalı.");
        }

        if (options.VerifyLockMinutes is < 1 or > 1440)
        {
            errors.Add("Auth:VerifyLockMinutes 1 ile 1440 arasında olmalı.");
        }

        if (options.HasFixedOtpCode)
        {
            if (!relaxed)
            {
                errors.Add("Auth:FixedOtpCode yalnızca Development ve Testing ortamında kullanılabilir. " +
                           $"Bu ortamda ('{environment.EnvironmentName}') boş bırakın (ortam değişkeni: Auth__FixedOtpCode). " +
                           "İnceleme hesabı için Auth:ReviewAccounts kullanın.");
            }
            else if (!IsSixDigits(options.FixedOtpCode!))
            {
                errors.Add("Auth:FixedOtpCode 6 haneli rakam olmalı.");
            }
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var account in options.ReviewAccounts)
        {
            var phone = PhoneNumber.Normalize(account.Phone);
            if (phone is null)
            {
                errors.Add("Auth:ReviewAccounts içinde geçersiz bir telefon var (5XXXXXXXXX olmalı).");
                continue;
            }

            if (!IsSixDigits(account.Code))
            {
                errors.Add("Auth:ReviewAccounts içindeki kod 6 haneli rakam olmalı.");
            }
            else if (!relaxed && IsGuessable(account.Code))
            {
                // Sabit kodlu hesap SMS'siz girer: kod tahmin edilebilirse hesap herkese açıktır. Kodun kendisi hata metnine yazılmaz.
                errors.Add("Auth:ReviewAccounts içindeki kod tahmin edilmesi kolay (aynı rakam, tekrarlayan 2-3 haneli blok ya da ardışık rakamlar). " +
                           "Üretimde rastgele seçilmiş 6 hane kullanın.");
            }

            if (!seen.Add(phone))
            {
                errors.Add("Auth:ReviewAccounts içinde aynı telefon birden fazla kez var.");
            }

            // Sabit kodlu bir hesabın yönetici olması, kodu bilen herkese yönetici yetkisi verir.
            if (admin.Value.IsAdminPhone(phone))
            {
                errors.Add("Auth:ReviewAccounts içindeki bir telefon Admin:Phones listesinde de var; sabit kodlu hesap yönetici olamaz.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static bool IsSixDigits(string value) => value.Length == 6 && value.All(c => c is >= '0' and <= '9');

    /// <summary>
    /// Akla ilk gelen 6 haneliler: tek rakam (000000), 2-3 haneli bloğun tekrarı (121212, 123123) ve +1/-1 artan ya da azalan dizi
    /// (123456, 654321, 567890). Altı rakam olduğu önceden doğrulanmış olmalıdır.
    /// </summary>
    internal static bool IsGuessable(string code)
    {
        foreach (var block in new[] { 1, 2, 3 })
        {
            if (Enumerable.Range(block, code.Length - block).All(i => code[i] == code[i - block]))
            {
                return true;
            }
        }

        foreach (var step in new[] { 1, 9 })
        {
            if (Enumerable.Range(1, code.Length - 1).All(i => (code[i] - code[i - 1] + 10) % 10 == step))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>
/// SMS ayarları (bölüm: Sms; ortam değişkeni: Sms__Provider, Sms__Verimor__Username ...).
/// Gönderim sınırları (telefon/ağ) <see cref="AbuseOptions"/> içindedir; burada tüm uygulamayı ilgilendiren
/// harcama tavanları, devre kesici, engelli numaralar ve sağlayıcı ayarı vardır.
/// </summary>
public sealed class SmsOptions
{
    public const string Section = "Sms";
    public const string ProviderConsole = "console";
    public const string ProviderVerimor = "verimor";

    public string Provider { get; set; } = ProviderConsole;

    /// <summary>
    /// Tüm uygulama için SAATTE en çok SMS (kayan 1 saat). Aşılırsa yeni SMS gönderilmez, istemci
    /// 503 sms_unavailable alır; pencere kayınca kendiliğinden açılır. Varsayılan 300.
    /// </summary>
    public int HourlyLimit { get; set; } = 300;

    /// <summary>Tüm uygulama için günde (kayan 24 saat) en çok SMS (günlük harcama sigortası). Varsayılan 2000.</summary>
    public int DailyLimit { get; set; } = 2000;

    /// <summary>Hiçbir zaman SMS gönderilmeyecek telefonlar (5XXXXXXXXX; +90/0 yazımları da kabul edilir). Yanıt değişmez.</summary>
    public List<string> BlockedPhones { get; set; } = [];

    private HashSet<string>? blockedNormalized;

    public IReadOnlySet<string> NormalizedBlockedPhones => blockedNormalized ??= BlockedPhones
        .Select(PhoneNumber.Normalize)
        .Where(p => p is not null)
        .Select(p => p!)
        .ToHashSet(StringComparer.Ordinal);

    /// <summary>
    /// İsteğe bağlı katı mod: doluysa yalnızca bu öneklerle başlayan numaralara SMS gider (ör. "50","53","54","55").
    /// Varsayılan boş: hepsi.
    /// </summary>
    public List<string> AllowedPrefixes { get; set; } = [];

    /// <summary>
    /// iOS otomatik doldurma için alan adı: doluysa mesaja "@alanadi #kod" satırı eklenir (ör. "serviscilerburada.com").
    /// Boşsa eklenmez. Bazı sağlayıcılar/operatörler bu biçimi filtreleyebilir; gerçek cihazda denenmelidir.
    /// </summary>
    public string AutofillDomain { get; set; } = "";

    /// <summary>Günlüğe SMS kullanım özeti yazma aralığı, dakika (varsayılan 15; 0 kapatır).</summary>
    public int UsageLogIntervalMinutes { get; set; } = 15;

    /// <summary>"Dönüşüm izleme" devre kesicisi: SMS pompalama (doğrulanmayan çok sayıda kod) belirtisinde yeni telefonlara gönderimi durdurur.</summary>
    public SmsCircuitBreakerOptions CircuitBreaker { get; set; } = new();

    public VerimorOptions Verimor { get; set; } = new();
}

public sealed class SmsCircuitBreakerOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Gözlem penceresi, dakika (varsayılan 60).</summary>
    public int WindowMinutes { get; set; } = 60;

    /// <summary>Devre kesicinin değerlendirmeye başlaması için penceredeki en az gönderilmiş OTP sayısı (varsayılan 50).</summary>
    public int MinRequests { get; set; } = 50;

    /// <summary>Doğrulanan kodların oranı bunun ALTINA düşerse devre açılır (0..1; varsayılan 0,10).</summary>
    public double MinSuccessRate { get; set; } = 0.10;
}

/// <summary>
/// Verimor ayarları. Resmî belge: https://docs.verimor.com.tr/developer/sms/otp (POST {BaseUrl}/v2/otp;
/// kullanıcı adı ve parola gövdede; gönderici adı "header" alanında). Sırlar yalnızca ortam değişkeniyle verilir.
/// </summary>
public sealed class VerimorOptions
{
    public const string DefaultBaseUrl = "https://sms.verimor.com.tr";

    public string Username { get; set; } = "";
    public string Password { get; set; } = "";

    /// <summary>Başlık (gönderici adı); Verimor'un "header" alanına yazılır. Onaylı bir başlık olmalıdır.</summary>
    public string SourceAddr { get; set; } = "";

    /// <summary>Boşsa <see cref="DefaultBaseUrl"/>. https olmalıdır (kimlik bilgisi gövdede gider).</summary>
    public string BaseUrl { get; set; } = "";

    /// <summary>İsteğe bağlı "datacoding" değeri ("0", "1" ya da "2"); boşsa sağlayıcı metinden çıkarır.</summary>
    public string DataCoding { get; set; } = "";

    /// <summary>Sağlayıcı çağrısı zaman aşımı, saniye (varsayılan 8). Aşılırsa istemci 503 sms_unavailable alır.</summary>
    public int TimeoutSeconds { get; set; } = 8;

    public string EffectiveBaseUrl => string.IsNullOrWhiteSpace(BaseUrl) ? DefaultBaseUrl : BaseUrl.TrimEnd('/');
}

internal sealed class SmsOptionsValidator : IValidateOptions<SmsOptions>
{
    public ValidateOptionsResult Validate(string? name, SmsOptions options)
    {
        var errors = new List<string>();
        var provider = options.Provider?.Trim().ToLowerInvariant();
        switch (provider)
        {
            case SmsOptions.ProviderConsole:
                break;

            case SmsOptions.ProviderVerimor:
                var v = options.Verimor;
                if (string.IsNullOrWhiteSpace(v.Username) || string.IsNullOrWhiteSpace(v.Password) || string.IsNullOrWhiteSpace(v.SourceAddr))
                {
                    errors.Add("Sms:Provider=verimor için Sms:Verimor:Username, Password ve SourceAddr dolu olmalı (ortam değişkenleriyle verin).");
                }

                // .env.example yer tutucusu unutulursa uygulama açılıp her SMS'te 503 vermesin.
                if (new[] { v.Username, v.Password, v.SourceAddr }.Any(x => x.TrimStart().StartsWith("DEGISTIR", StringComparison.OrdinalIgnoreCase)))
                {
                    errors.Add("Sms:Verimor:Username, Password ve SourceAddr içinde .env.example yer tutucusu (DEGISTIR) kalmış; gerçek değerleri yazın.");
                }

                if (!string.IsNullOrWhiteSpace(v.BaseUrl) &&
                    !(Uri.TryCreate(v.BaseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps))
                {
                    errors.Add("Sms:Verimor:BaseUrl https ile başlayan geçerli bir adres olmalı.");
                }

                if (v.DataCoding is not ("" or "0" or "1" or "2"))
                {
                    errors.Add("Sms:Verimor:DataCoding boş, 0, 1 ya da 2 olmalı.");
                }

                if (v.TimeoutSeconds is < 1 or > 60)
                {
                    errors.Add("Sms:Verimor:TimeoutSeconds 1 ile 60 arasında olmalı.");
                }

                break;

            default:
                errors.Add($"Sms:Provider '{options.Provider}' geçersiz. Değerler: console, verimor.");
                break;
        }

        if (options.HourlyLimit < 1)
        {
            errors.Add("Sms:HourlyLimit en az 1 olmalı.");
        }

        if (options.DailyLimit < 1)
        {
            errors.Add("Sms:DailyLimit en az 1 olmalı.");
        }

        if (options.DailyLimit < options.HourlyLimit)
        {
            errors.Add("Sms:DailyLimit, Sms:HourlyLimit değerinden küçük olamaz.");
        }

        if (options.BlockedPhones.Any(p => PhoneNumber.Normalize(p) is null))
        {
            // Numaralar hata metnine yazılmaz.
            errors.Add("Sms:BlockedPhones içinde geçersiz bir telefon var (5XXXXXXXXX olmalı).");
        }

        if (options.AllowedPrefixes.Any(p => string.IsNullOrEmpty(p) || p.Length > 9 || !p.All(char.IsAsciiDigit) || p[0] != '5'))
        {
            errors.Add("Sms:AllowedPrefixes içindeki her önek 5 ile başlayan rakamlardan oluşmalı (ör. 50, 53).");
        }

        if (options.AutofillDomain.Length > 0 && !IsDomain(options.AutofillDomain))
        {
            errors.Add("Sms:AutofillDomain geçerli bir alan adı olmalı (ör. serviscilerburada.com).");
        }

        if (options.UsageLogIntervalMinutes is < 0 or > 1440)
        {
            errors.Add("Sms:UsageLogIntervalMinutes 0 ile 1440 arasında olmalı.");
        }

        var breaker = options.CircuitBreaker;
        if (breaker.WindowMinutes is < 1 or > 1440 || breaker.MinRequests < 1 || breaker.MinSuccessRate is < 0 or > 1)
        {
            errors.Add("Sms:CircuitBreaker ayarları geçersiz (WindowMinutes 1-1440, MinRequests >= 1, MinSuccessRate 0-1).");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }

    private static bool IsDomain(string value) =>
        value.Length <= 253 && value.Contains('.') &&
        value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-') &&
        !value.StartsWith('.') && !value.EndsWith('.') && !value.StartsWith('-');
}
