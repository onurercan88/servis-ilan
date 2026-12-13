using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Infrastructure.Options;

/// <summary>
/// Bellek içi (örnek başına) HTTP hız sınırları: ucuz ilk savunma hattı. SMS maliyetini asıl koruyan
/// PostgreSQL destekli sayaçlardır (<see cref="AbuseOptions"/>). Ortam değişkeni: RateLimit__General__IpPerMinute ...
/// </summary>
public sealed class RateLimitOptions
{
    public const string Section = "RateLimit";

    /// <summary>false ise hiçbir HTTP hız sınırı uygulanmaz (yalnızca yerel deneme için).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Tüm istekler: IP başına dakikada 300 (kimlik denetiminden ÖNCE çalışır).</summary>
    public GeneralLimits General { get; set; } = new();

    /// <summary>POST /api/auth/otp: IP başına saatte 30. Telefon başına sınır burada değil, Abuse:Sms (PostgreSQL) içindedir.</summary>
    public OtpRequestLimits OtpRequest { get; set; } = new();

    /// <summary>login / register: IP başına dakikada 20.</summary>
    public OtpVerifyLimits OtpVerify { get; set; } = new();

    /// <summary>GET /api/listings/{id}/contact: kullanıcı başına dakikada 10, saatte 60.</summary>
    public ContactLimits Contact { get; set; } = new();

    /// <summary>POST /api/files: IP başına dakikada 10.</summary>
    public UploadLimits Upload { get; set; } = new();

    /// <summary>Değiştiren tüm uçlar (POST/PUT/PATCH/DELETE): kullanıcı başına dakikada 60.</summary>
    public WriteLimits Writes { get; set; } = new();

    /// <summary>Herkese açık okuma uçları (ilan listesi/detayı, arama, firma): IP başına dakikada 120 (tarama/scraping koruması).</summary>
    public BrowseLimits Browse { get; set; } = new();

    public sealed class GeneralLimits { public int IpPerMinute { get; set; } = 300; }

    public sealed class OtpRequestLimits
    {
        public int IpPerHour { get; set; } = 30;
    }

    public sealed class OtpVerifyLimits { public int IpPerMinute { get; set; } = 20; }

    public sealed class ContactLimits
    {
        public int UserPerMinute { get; set; } = 10;
        public int UserPerHour { get; set; } = 60;
    }

    public sealed class UploadLimits { public int IpPerMinute { get; set; } = 10; }

    public sealed class WriteLimits { public int UserPerMinute { get; set; } = 60; }

    public sealed class BrowseLimits { public int IpPerMinute { get; set; } = 120; }
}

internal sealed class RateLimitOptionsValidator : IValidateOptions<RateLimitOptions>
{
    public ValidateOptionsResult Validate(string? name, RateLimitOptions o)
    {
        var values = new (string Key, int Value)[]
        {
            ("RateLimit:General:IpPerMinute", o.General.IpPerMinute),
            ("RateLimit:OtpRequest:IpPerHour", o.OtpRequest.IpPerHour),
            ("RateLimit:OtpVerify:IpPerMinute", o.OtpVerify.IpPerMinute),
            ("RateLimit:Contact:UserPerMinute", o.Contact.UserPerMinute),
            ("RateLimit:Contact:UserPerHour", o.Contact.UserPerHour),
            ("RateLimit:Upload:IpPerMinute", o.Upload.IpPerMinute),
            ("RateLimit:Writes:UserPerMinute", o.Writes.UserPerMinute),
            ("RateLimit:Browse:IpPerMinute", o.Browse.IpPerMinute),
        };
        var errors = values.Where(v => v.Value < 1).Select(v => $"{v.Key} en az 1 olmalı.").ToList();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
