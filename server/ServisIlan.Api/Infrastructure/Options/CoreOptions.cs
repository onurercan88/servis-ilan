using Microsoft.Extensions.Options;
using Npgsql;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Infrastructure.Options;

/// <summary>Veritabanı. Bağlantı: ConnectionStrings:Default (ortam: ConnectionStrings__Default).</summary>
public sealed class DatabaseOptions
{
    public const string Section = "Database";

    /// <summary>
    /// Açılışta bekleyen migration'ları uygular. Development ve testlerde açık; üretimde varsayılan KAPALI
    /// (bilinçli açılır: tek örnekle ilk kurulum ya da "dotnet ef migrations bundle").
    /// </summary>
    public bool MigrateOnStartup { get; set; }

    /// <summary>ConnectionStrings:Default değerinden doldurulur.</summary>
    public string ConnectionString { get; set; } = "";

    /// <summary>
    /// Havuzdaki en çok bağlantı sayısı (varsayılan 40). Npgsql'in kendi varsayılanı 100'dür ve PostgreSQL'in varsayılan
    /// <c>max_connections</c> değeriyle (100) aynıdır: yedek, <c>psql</c> ya da ikinci bir örnek için pay kalmaz. Bu değer
    /// <c>max_connections</c> değerinin (compose: 200) belirgin altında olmalıdır. <c>ConnectionStrings:Default</c> içinde
    /// "Maximum Pool Size" AÇIKÇA yazılmışsa o geçerlidir, bu ayar yok sayılır.
    /// </summary>
    public int MaxPoolSize { get; set; } = 40;

    /// <summary>
    /// Npgsql'e verilecek bağlantı metni: "Maximum Pool Size" metinde açıkça yoksa <see cref="MaxPoolSize"/> eklenir.
    /// Metin geçersizse olduğu gibi döner (hatayı doğrulayıcı bildirir).
    /// </summary>
    public string BuildConnectionString()
    {
        if (string.IsNullOrWhiteSpace(ConnectionString))
        {
            return ConnectionString;
        }

        try
        {
            var builder = new NpgsqlConnectionStringBuilder(ConnectionString);
            if (!builder.ShouldSerialize("Maximum Pool Size"))
            {
                builder.MaxPoolSize = MaxPoolSize;
            }

            return builder.ConnectionString;
        }
        catch (ArgumentException)
        {
            return ConnectionString;
        }
    }
}

internal sealed class DatabaseOptionsValidator(IHostEnvironment environment) : IValidateOptions<DatabaseOptions>
{
    public ValidateOptionsResult Validate(string? name, DatabaseOptions options)
    {
        var errors = new List<string>();
        if (options.MaxPoolSize is < 5 or > 500)
        {
            errors.Add("Database:MaxPoolSize 5 ile 500 arasında olmalı (PostgreSQL max_connections değerinin belirgin altında).");
        }

        if (string.IsNullOrWhiteSpace(options.ConnectionString))
        {
            errors.Add("ConnectionStrings:Default boş. PostgreSQL bağlantı metnini verin (ortam değişkeni: ConnectionStrings__Default).");
        }
        else
        {
            try
            {
                var builder = new NpgsqlConnectionStringBuilder(options.ConnectionString);
                if (!environment.IsRelaxed())
                {
                    if (string.IsNullOrEmpty(builder.Password))
                    {
                        errors.Add("ConnectionStrings:Default içinde parola yok; üretimde parolasız bağlantı kabul edilmez.");
                    }
                    // Geliştirme parolası "dev" ile başlar ve kısadır; adı kodda geçmesin diye kural genel yazıldı.
                    else if (builder.Password.Length < 12 || builder.Password.StartsWith("dev", StringComparison.OrdinalIgnoreCase))
                    {
                        errors.Add("ConnectionStrings:Default parolası zayıf ya da geliştirme parolasına benziyor (12 karakterden kısa ya da 'dev' ile başlıyor); üretimde gerçek parola kullanın.");
                    }
                }
            }
            catch (ArgumentException)
            {
                errors.Add("ConnectionStrings:Default geçerli bir PostgreSQL bağlantı metni değil.");
            }
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Yönetici telefonları. Listedeki numara giriş/kayıtta admin yapılır ve denetim kaydına yazılır.</summary>
public sealed class AdminOptions
{
    public const string Section = "Admin";

    /// <summary>Ortam değişkeni: Admin__Phones__0=5XXXXXXXXX (0500..., +90... yazımları da kabul edilir).</summary>
    public List<string> Phones { get; set; } = [];

    private HashSet<string>? normalized;

    /// <summary>Normalleştirilmiş (10 hane) yönetici telefonları; geçersiz girdiler doğrulamada reddedilir.</summary>
    public IReadOnlySet<string> NormalizedPhones => normalized ??= Phones
        .Select(PhoneNumber.Normalize)
        .Where(p => p is not null)
        .Select(p => p!)
        .ToHashSet(StringComparer.Ordinal);

    public bool IsAdminPhone(string normalizedPhone) => NormalizedPhones.Contains(normalizedPhone);
}

internal sealed class AdminOptionsValidator : IValidateOptions<AdminOptions>
{
    public ValidateOptionsResult Validate(string? name, AdminOptions options)
    {
        var errors = new List<string>();
        if (options.Phones.Any(p => PhoneNumber.Normalize(p) is null))
        {
            // Numaralar günlüğe/hata metnine yazılmaz.
            errors.Add("Admin:Phones içinde geçersiz bir telefon var (cep telefonu 5XXXXXXXXX olmalı).");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Dosya yükleme. Ayrıntıyı Dosya ucunu yazan ajan kullanır.</summary>
public sealed class UploadOptions
{
    public const string Section = "Uploads";

    /// <summary>Dosyaların yazılacağı klasör (üretimde bağlanmış kalıcı bir birim olmalı).</summary>
    public string Path { get; set; } = "uploads";

    /// <summary>Tek dosyanın en büyük boyutu (bayt). Varsayılan 5 MB.</summary>
    public long MaxBytes { get; set; } = 5 * 1024 * 1024;

    /// <summary>
    /// Görselin en büyük genişlik ve yüksekliği (piksel). Varsayılan 2048: uygulama 512 px'e küçültür; küçük bir dosyadaki dev bir
    /// görsel, onu gösteren diğer kullanıcıların telefonunda yüzlerce MB bellek tüketirdi.
    /// </summary>
    public int MaxDimension { get; set; } = 2048;

    /// <summary>Hiçbir kayda (profil görseli) bağlanmayan dosyaların silinmeden önce bekleme süresi, saat (varsayılan 2).</summary>
    public int UnattachedMaxAgeHours { get; set; } = 2;

    /// <summary>
    /// Oturumsuz yüklenip henüz bağlanmamış dosyaların sunucu çapında toplam üst sınırı, bayt (varsayılan 1 GB). Aşılırsa oturumsuz
    /// yükleme 503 alır: ağ başına kotalar çok adresten gelen bir doldurmayı durduramaz.
    /// </summary>
    public long MaxAnonymousPendingBytes { get; set; } = 1024L * 1024 * 1024;

    /// <summary>Yükleme diskinde boş alan bu değerin altındaysa her yükleme 503 alır, bayt (varsayılan 1 GB; 0 = denetim yok).</summary>
    public long MinFreeDiskBytes { get; set; } = 1024L * 1024 * 1024;

    /// <summary>Sahipsiz dosya temizliğinin çalışma aralığı, dakika (varsayılan 30). Maintenance:Enabled=false ise çalışmaz.</summary>
    public int CleanupIntervalMinutes { get; set; } = 30;
}

internal sealed class UploadOptionsValidator : IValidateOptions<UploadOptions>
{
    public ValidateOptionsResult Validate(string? name, UploadOptions options)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(options.Path))
        {
            errors.Add("Uploads:Path boş olamaz.");
        }

        if (options.MaxBytes is < 1024 or > 20 * 1024 * 1024)
        {
            errors.Add("Uploads:MaxBytes 1 KB ile 20 MB arasında olmalı.");
        }

        if (options.MaxDimension is < 16 or > 20000)
        {
            errors.Add("Uploads:MaxDimension 16 ile 20000 arasında olmalı.");
        }

        if (options.MaxAnonymousPendingBytes < 1024)
        {
            errors.Add("Uploads:MaxAnonymousPendingBytes en az 1024 olmalı.");
        }

        if (options.MinFreeDiskBytes < 0)
        {
            errors.Add("Uploads:MinFreeDiskBytes negatif olamaz.");
        }

        if (options.UnattachedMaxAgeHours is < 1 or > 24 * 30)
        {
            errors.Add("Uploads:UnattachedMaxAgeHours 1 ile 720 arasında olmalı.");
        }

        if (options.CleanupIntervalMinutes is < 1 or > 1440)
        {
            errors.Add("Uploads:CleanupIntervalMinutes 1 ile 1440 arasında olmalı.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Kök anahtar PublicBaseUrl: yüklenen dosyaların herkese açık adresi (https://api.serviscilerburada.com).</summary>
public sealed class PublicUrlOptions
{
    public string PublicBaseUrl { get; set; } = "";

    /// <summary>Sonunda eğik çizgi olmadan taban adres; tanımsızsa boş metin.</summary>
    public string BaseUrl => PublicBaseUrl.TrimEnd('/');
}

internal sealed class PublicUrlOptionsValidator(IHostEnvironment environment) : IValidateOptions<PublicUrlOptions>
{
    public ValidateOptionsResult Validate(string? name, PublicUrlOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.PublicBaseUrl))
        {
            return environment.IsRelaxed()
                ? ValidateOptionsResult.Success
                : ValidateOptionsResult.Fail("PublicBaseUrl boş. Yüklenen dosya adresleri için https://... taban adresi verin (ortam değişkeni: PublicBaseUrl).");
        }

        if (!Uri.TryCreate(options.PublicBaseUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
        {
            return ValidateOptionsResult.Fail("PublicBaseUrl geçerli bir http(s) adresi olmalı.");
        }

        return !environment.IsRelaxed() && uri.Scheme != Uri.UriSchemeHttps
            ? ValidateOptionsResult.Fail("PublicBaseUrl üretimde https olmalı.")
            : ValidateOptionsResult.Success;
    }
}

/// <summary>CORS: mobil uygulama için gerekmez. Web denemesi için izin verilen kökenler; varsayılan KAPALI.</summary>
public sealed class CorsSettings
{
    public const string Section = "Cors";

    public List<string> AllowedOrigins { get; set; } = [];
}

/// <summary>
/// Ters vekil (Caddy) arkasında gerçek IP için. Yalnızca buradaki vekillerden gelen X-Forwarded-*
/// başlıkları kabul edilir; başka kaynaktan gelen başlık yok sayılır (sahteciliğe karşı).
/// Varsayılan (ikisi de boşsa): loopback + Docker özel ağı 172.16.0.0/12.
/// </summary>
public sealed class ProxyOptions
{
    public const string Section = "Proxy";

    public static readonly string[] DefaultNetworks = ["127.0.0.0/8", "::1/128", "172.16.0.0/12"];

    /// <summary>Tek tek güvenilen vekil adresleri (ör. 10.0.0.5).</summary>
    public List<string> KnownProxies { get; set; } = [];

    /// <summary>Güvenilen ağlar, CIDR (ör. 10.0.0.0/8).</summary>
    public List<string> KnownNetworks { get; set; } = [];
}

internal sealed class ProxyOptionsValidator : IValidateOptions<ProxyOptions>
{
    public ValidateOptionsResult Validate(string? name, ProxyOptions options)
    {
        var errors = new List<string>();
        foreach (var proxy in options.KnownProxies.Where(p => !System.Net.IPAddress.TryParse(p, out _)))
        {
            errors.Add($"Proxy:KnownProxies içinde geçersiz adres: '{proxy}'.");
        }

        foreach (var network in options.KnownNetworks.Where(n => !System.Net.IPNetwork.TryParse(n, out _)))
        {
            errors.Add($"Proxy:KnownNetworks içinde geçersiz CIDR: '{network}'.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Arka plan bakım işi (eski kayıtların temizliği). Testlerde kapalıdır.</summary>
public sealed class MaintenanceOptions
{
    public const string Section = "Maintenance";

    public bool Enabled { get; set; } = true;

    /// <summary>Çalışma aralığı (dakika).</summary>
    public int IntervalMinutes { get; set; } = 60;
}

/// <summary>
/// Saklama süreleri (bölüm: Retention): kişisel veri içerebilen kayıtlar sonsuza dek kalmasın (KVKK). Süre gün cinsindendir;
/// 0 = silme/temizleme yok. Diğer saklama ayarları kendi bölümlerindedir (SMS günlüğü, bildirimler).
/// </summary>
public sealed class RetentionOptions
{
    public const string Section = "Retention";

    /// <summary>
    /// Denetim kayıtları (<c>audit_logs</c>) bu günden sonra silinir. Kayıtlar kimlik ve eylem tutar; moderatörün yazdığı serbest
    /// metin sebep de içerebilir. 0 = hiç silme. Varsayılan 365.
    /// </summary>
    public int AuditLogDays { get; set; } = 365;

    /// <summary>
    /// Şikâyet eden hesabını sildiyse şikâyetin serbest metni (<c>listing_reports.note</c>) çözümlendiği günden (çözümlenmediyse
    /// açıldığı günden) bu kadar gün sonra boşaltılır; şikâyetin kendisi ve sebebi kalır. 0 = hiç boşaltma. Varsayılan 90.
    /// </summary>
    public int ReportNoteDays { get; set; } = 90;
}

internal sealed class RetentionOptionsValidator : IValidateOptions<RetentionOptions>
{
    public ValidateOptionsResult Validate(string? name, RetentionOptions options)
    {
        var errors = new List<string>();

        // Çok kısa saklama, olay incelemesine zaman bırakmaz: 0 (kapalı) ya da en az 30 gün.
        if (options.AuditLogDays is < 0 or (> 0 and < 30) or > 3650)
        {
            errors.Add("Retention:AuditLogDays 0 (silme) ya da 30 ile 3650 arasında olmalı.");
        }

        if (options.ReportNoteDays is < 0 or (> 0 and < 7) or > 3650)
        {
            errors.Add("Retention:ReportNoteDays 0 (boşaltma) ya da 7 ile 3650 arasında olmalı.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
