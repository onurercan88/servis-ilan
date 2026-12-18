using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Infrastructure.Options;

/// <summary>
/// Kötüye kullanım ve maliyet koruması eşikleri (bölüm: Abuse). Hepsi appsettings ya da ortam
/// değişkeniyle ayarlanır (ör. Abuse__Sms__PhonePerHour=5). Sayılar ÖNERİDİR; gerçek trafikle ayarlanmalı.
/// Sayaçlar PostgreSQL'dedir: uygulama yeniden başlayınca sıfırlanmaz, birden çok örnekte paylaşılır.
/// </summary>
public sealed class AbuseOptions
{
    public const string Section = "Abuse";

    /// <summary>SMS (OTP) gönderim sınırları. IUsageLimiter ve ISmsDispatcher uygular.</summary>
    public SmsAbuseOptions Sms { get; set; } = new();

    /// <summary>Sabit pencereli kotalar (IQuotaCounter). Her kota ilgili özelliği yazan ajan tarafından uygulanır.</summary>
    public QuotaOptions Quotas { get; set; } = new();

    /// <summary>HTTP katmanı koruması.</summary>
    public HttpAbuseOptions Http { get; set; } = new();
}

/// <summary>
/// SMS sınırları. Sayım yalnızca gerçekten SMS harcayan kayıtlara (Queued/Sent/Failed) bakar;
/// Blocked kayıtlar sayılmaz (saldırgan kendi engelini uzatmasın, ama kayıt tutulur).
/// </summary>
public sealed class SmsAbuseOptions
{
    /// <summary>Aynı telefona 5 dakikada en çok SMS (varsayılan 3).</summary>
    public int PhonePer5Minutes { get; set; } = 3;

    /// <summary>Aynı telefona saatte en çok SMS (varsayılan 5).</summary>
    public int PhonePerHour { get; set; } = 5;

    /// <summary>Aynı telefona günde (24 saat) en çok SMS (varsayılan 10).</summary>
    public int PhonePerDay { get; set; } = 10;

    /// <summary>
    /// Aynı telefona AYNI ağdan günde (24 saat) en çok SMS (varsayılan 5). Telefonun günlük sınırından küçük olmalı ki
    /// tek bir ağ, numarasını bildiği birinin günlük hakkının tamamını tüketip onu giriş yapamaz hale getiremesin.
    /// </summary>
    public int PhonePerNetworkPerDay { get; set; } = 5;

    /// <summary>Aynı telefona iki SMS arası en az bekleme, saniye (varsayılan 60).</summary>
    public int ResendCooldownSeconds { get; set; } = 60;

    /// <summary>Son 1 saatteki her ek gönderimde bekleme bu çarpanla büyür: 60, 120, 240, 480 sn... (varsayılan 2).</summary>
    public double ResendBackoffFactor { get; set; } = 2;

    /// <summary>Artan beklemenin tavanı, saniye (varsayılan 900 = 15 dk).</summary>
    public int ResendCooldownMaxSeconds { get; set; } = 900;

    /// <summary>Aynı ağdan (IPv4 /32, IPv6 /64) saatte en çok SMS (varsayılan 10).</summary>
    public int NetworkPerHour { get; set; } = 10;

    /// <summary>Aynı ağdan günde (24 saat) en çok SMS (varsayılan 30).</summary>
    public int NetworkPerDay { get; set; } = 30;

    /// <summary>Aynı ağdan saatte en çok FARKLI telefon (numara tarama/SMS pompalama saldırısı; varsayılan 5).</summary>
    public int NetworkDistinctPhonesPerHour { get; set; } = 5;

    /// <summary>Aynı ağdan günde en çok farklı telefon (varsayılan 10).</summary>
    public int NetworkDistinctPhonesPerDay { get; set; } = 10;

    /// <summary>
    /// Ağ eşiklerinden biri aşılınca o ağdan gelen SMS isteklerinin kaç dakika reddedileceği (varsayılan 60).
    /// 0 engeli kapatır (yalnızca eşiği aşan istek reddedilir). Tüm uygulama için tavanlar
    /// (<c>Sms:HourlyLimit</c> / <c>Sms:DailyLimit</c>) ve devre kesici <see cref="SmsOptions"/> içindedir.
    /// </summary>
    public int NetworkBlockMinutes { get; set; } = 60;

    /// <summary>SmsSendLog kayıtlarının saklanma süresi, gün (varsayılan 7). Günlük sayaçlar 1 günü aşmaz.</summary>
    public int LogRetentionDays { get; set; } = 7;

    /// <summary>
    /// Aynı anda sınır denetimi yapan OTP isteği sayısı (varsayılan 8). Denetim tüm uygulamada tek bir advisory kilitte sıralanır
    /// ve kilidi bekleyen her istek havuzdan bir bağlantı tutar; kapı bunu sınırlar, böylece bir OTP seli havuzu (ve onunla tüm
    /// API'yi) doldurmaz. Fazlası bağlantı almadan bekler (en çok bu sayının 8 katı kadar istek, en çok
    /// <c>Abuse:Http:DbCommandTimeoutSeconds</c> sn); kuyruk ya da süre dolunca istek hemen 503 sms_unavailable + Retry-After alır.
    /// 1 ile <see cref="MaxConcurrentChecksCeiling"/> (64) arasında olmalıdır. Havuz boyutunun (<c>Database:MaxPoolSize</c>) çok altında
    /// tutun: varsayılan 8, varsayılan havuz (40) için uygundur; havuzu 32'nin altına indirirseniz bunu da havuzun dörtte birinin altına
    /// indirin (ör. havuz 10 ise 2). Doğrulayıcı havuzla çapraz denetim YAPMAZ, yalnızca üst sınırı uygular.
    /// </summary>
    public int MaxConcurrentChecks { get; set; } = 8;

    /// <summary>
    /// <see cref="MaxConcurrentChecks"/> için üst sınır: kapı havuzu korumak içindir, bundan büyük değer onu fiilen kaldırır (havuz en çok
    /// 500). Kuyruk uzunluğu (bu sayının 8 katı) <c>int</c> taşmasına da hiç yaklaşmaz.
    /// </summary>
    public const int MaxConcurrentChecksCeiling = 64;
}

/// <summary>Sabit pencereli (gün/saat) kotalar. 0 değil, en az 1 olmalıdır.</summary>
public sealed class QuotaOptions
{
    /// <summary>Kullanıcı başına günde en çok yeni ilan (İlanlar ajanı uygular; varsayılan 10).</summary>
    public int ListingCreatePerDay { get; set; } = 10;

    /// <summary>Kullanıcı başına günde en çok şikâyet (varsayılan 20).</summary>
    public int ReportPerDay { get; set; } = 20;

    /// <summary>Kullanıcı başına günde en çok telefon açma /contact (numara toplama koruması; varsayılan 200).</summary>
    public int ContactRevealPerDay { get; set; } = 200;

    /// <summary>Kullanıcı başına günde en çok dosya yükleme (varsayılan 40).</summary>
    public int UploadPerDay { get; set; } = 40;

    /// <summary>Oturumsuz (üyelik sırasında) yüklemede ağ başına günde en çok dosya (varsayılan 20).</summary>
    public int AnonymousUploadPerNetworkPerDay { get; set; } = 20;

    /// <summary>(Telefon, ağ) çifti başına saatte en çok kod doğrulama denemesi (login/register; varsayılan 30).</summary>
    public int OtpVerifyPerPhonePerHour { get; set; } = 30;

    /// <summary>Ağ (IP) başına günde en çok dosya yükleme, oturumlu ya da oturumsuz (varsayılan 50).</summary>
    public int UploadPerNetworkPerDay { get; set; } = 50;

    /// <summary>Ağ (IP) başına günde en çok yüklenen bayt (varsayılan 100 MB).</summary>
    public int UploadBytesPerNetworkPerDay { get; set; } = 100 * 1024 * 1024;

    /// <summary>Kullanıcı başına saklanan görsellerin toplam üst sınırı, bayt (varsayılan 50 MB).</summary>
    public long UploadBytesPerUserTotal { get; set; } = 50L * 1024 * 1024;

    /// <summary>Ağ (IP) başına günde en çok yeni hesap (POST /api/auth/register; varsayılan 10).</summary>
    public int RegisterPerNetworkPerDay { get; set; } = 10;
}

public sealed class HttpAbuseOptions
{
    /// <summary>JSON gövdesi en çok bayt (varsayılan 1 MB).</summary>
    public int JsonMaxBytes { get; set; } = 1024 * 1024;

    /// <summary>Dosya ucunda, Uploads:MaxBytes üstüne eklenen çok parçalı zarf payı (varsayılan 64 KB).</summary>
    public int UploadOverheadBytes { get; set; } = 64 * 1024;

    /// <summary>Sıradan istek zaman aşımı, saniye (varsayılan 30).</summary>
    public int RequestTimeoutSeconds { get; set; } = 30;

    /// <summary>Dosya yükleme isteği zaman aşımı, saniye (varsayılan 60).</summary>
    public int UploadTimeoutSeconds { get; set; } = 60;

    /// <summary>İstek başlıklarının tamamen gelmesi için süre, saniye (yavaş istemci saldırısı; varsayılan 10).</summary>
    public int HeadersTimeoutSeconds { get; set; } = 10;

    /// <summary>Gövde için en düşük veri hızı, bayt/sn (varsayılan 240; 5 sn tolerans).</summary>
    public int MinBodyBytesPerSecond { get; set; } = 240;

    /// <summary>Veritabanı komut zaman aşımı, saniye (varsayılan 5).</summary>
    public int DbCommandTimeoutSeconds { get; set; } = 5;

    /// <summary>Liste uçlarında limit verilmezse dönen sayı (varsayılan 50).</summary>
    public int DefaultListLimit { get; set; } = 50;

    /// <summary>Liste uçlarında istenebilecek en büyük limit (varsayılan 200).</summary>
    public int MaxListLimit { get; set; } = 200;
}

internal sealed class AbuseOptionsValidator : IValidateOptions<AbuseOptions>
{
    public ValidateOptionsResult Validate(string? name, AbuseOptions o)
    {
        var s = o.Sms;
        var q = o.Quotas;
        var h = o.Http;
        var positives = new (string Key, double Value)[]
        {
            ("Abuse:Sms:PhonePer5Minutes", s.PhonePer5Minutes),
            ("Abuse:Sms:PhonePerHour", s.PhonePerHour), ("Abuse:Sms:PhonePerDay", s.PhonePerDay),
            ("Abuse:Sms:PhonePerNetworkPerDay", s.PhonePerNetworkPerDay),
            ("Abuse:Sms:ResendCooldownMaxSeconds", s.ResendCooldownMaxSeconds),
            ("Abuse:Sms:NetworkPerHour", s.NetworkPerHour), ("Abuse:Sms:NetworkPerDay", s.NetworkPerDay),
            ("Abuse:Sms:NetworkDistinctPhonesPerHour", s.NetworkDistinctPhonesPerHour),
            ("Abuse:Sms:NetworkDistinctPhonesPerDay", s.NetworkDistinctPhonesPerDay),
            ("Abuse:Sms:LogRetentionDays", s.LogRetentionDays),
            ("Abuse:Sms:MaxConcurrentChecks", s.MaxConcurrentChecks),
            ("Abuse:Quotas:ListingCreatePerDay", q.ListingCreatePerDay), ("Abuse:Quotas:ReportPerDay", q.ReportPerDay),
            ("Abuse:Quotas:ContactRevealPerDay", q.ContactRevealPerDay), ("Abuse:Quotas:UploadPerDay", q.UploadPerDay),
            ("Abuse:Quotas:AnonymousUploadPerNetworkPerDay", q.AnonymousUploadPerNetworkPerDay),
            ("Abuse:Quotas:OtpVerifyPerPhonePerHour", q.OtpVerifyPerPhonePerHour),
            ("Abuse:Quotas:UploadPerNetworkPerDay", q.UploadPerNetworkPerDay),
            ("Abuse:Quotas:UploadBytesPerNetworkPerDay", q.UploadBytesPerNetworkPerDay),
            ("Abuse:Quotas:UploadBytesPerUserTotal", q.UploadBytesPerUserTotal),
            ("Abuse:Quotas:RegisterPerNetworkPerDay", q.RegisterPerNetworkPerDay),
            ("Abuse:Http:JsonMaxBytes", h.JsonMaxBytes), ("Abuse:Http:RequestTimeoutSeconds", h.RequestTimeoutSeconds),
            ("Abuse:Http:UploadTimeoutSeconds", h.UploadTimeoutSeconds), ("Abuse:Http:HeadersTimeoutSeconds", h.HeadersTimeoutSeconds),
            ("Abuse:Http:DbCommandTimeoutSeconds", h.DbCommandTimeoutSeconds),
            ("Abuse:Http:DefaultListLimit", h.DefaultListLimit), ("Abuse:Http:MaxListLimit", h.MaxListLimit),
        };
        var errors = positives.Where(p => p.Value < 1).Select(p => $"{p.Key} en az 1 olmalı.").ToList();

        if (s.NetworkBlockMinutes < 0)
        {
            errors.Add("Abuse:Sms:NetworkBlockMinutes negatif olamaz.");
        }

        if (s.PhonePerHour < s.PhonePer5Minutes)
        {
            errors.Add("Abuse:Sms:PhonePerHour, PhonePer5Minutes değerinden küçük olamaz.");
        }

        if (s.ResendCooldownSeconds < 0)
        {
            errors.Add("Abuse:Sms:ResendCooldownSeconds negatif olamaz.");
        }

        if (s.ResendBackoffFactor < 1)
        {
            errors.Add("Abuse:Sms:ResendBackoffFactor en az 1 olmalı.");
        }

        if (s.MaxConcurrentChecks > SmsAbuseOptions.MaxConcurrentChecksCeiling)
        {
            errors.Add($"Abuse:Sms:MaxConcurrentChecks en çok {SmsAbuseOptions.MaxConcurrentChecksCeiling} olmalı (Database:MaxPoolSize değerinin çok altında).");
        }

        if (s.PhonePerDay < s.PhonePerHour)
        {
            errors.Add("Abuse:Sms:PhonePerDay, PhonePerHour değerinden küçük olamaz.");
        }

        if (h.DefaultListLimit > h.MaxListLimit)
        {
            errors.Add("Abuse:Http:DefaultListLimit, MaxListLimit değerinden büyük olamaz.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
