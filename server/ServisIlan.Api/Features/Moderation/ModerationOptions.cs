using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Yönetim uçlarının kötüye kullanım sınırları (bölüm: Abuse:Moderation). Ortam değişkeni:
/// Abuse__Moderation__AdminSearchPerHour=300. Sayılar ÖNERİDİR.
/// </summary>
public sealed class ModerationLimitsOptions
{
    public const string Section = "Abuse:Moderation";

    /// <summary>
    /// Yönetici başına saatte en çok kullanıcı araması (UTC saatine hizalı). Arama telefon numarasını MASKESİZ döndürür;
    /// ele geçirilmiş bir yönetici hesabıyla numara toplamayı yavaşlatır. Arayüz yazarken 400 ms bekletir (debounce), 300 bol yeter.
    /// </summary>
    public int AdminSearchPerHour { get; set; } = 300;

    /// <summary>Arama metni en çok bu kadar karakter; aşılırsa 400 (desen çok uzun olmasın).</summary>
    public int AdminSearchQueryMaxLength { get; set; } = 100;
}

internal sealed class ModerationLimitsOptionsValidator : IValidateOptions<ModerationLimitsOptions>
{
    public ValidateOptionsResult Validate(string? name, ModerationLimitsOptions o)
    {
        var values = new (string Key, int Value)[]
        {
            ("Abuse:Moderation:AdminSearchPerHour", o.AdminSearchPerHour),
            ("Abuse:Moderation:AdminSearchQueryMaxLength", o.AdminSearchQueryMaxLength),
        };
        var errors = values.Where(v => v.Value < 1).Select(v => $"{v.Key} en az 1 olmalı.").ToList();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>
/// Bildirimler (bölüm: Notifications): liste sınırı, "süresi dolmak üzere" bildirimi işi ve eski bildirim temizliği.
/// </summary>
public sealed class NotificationOptions
{
    public const string Section = "Notifications";

    /// <summary>GET /api/notifications en çok bu kadar bildirim döndürür (en yeniler). Tüm liste tek yanıta sığmalı.</summary>
    public int ListMax { get; set; } = 100;

    /// <summary>İlanın bitmesine bu kadar saat kalınca sahibine "süresi dolmak üzere" bildirimi gider (istemci mock'u: 2 gün).</summary>
    public int ExpiryLeadHours { get; set; } = 48;

    /// <summary>Bildirim işinin çalışma aralığı, dakika (günde birkaç kez). Maintenance:Enabled=false ise çalışmaz.</summary>
    public int ExpiryJobIntervalMinutes { get; set; } = 180;

    /// <summary>Bir turda tek işlemde yazılan en çok bildirim; kalanlar aynı turda sonraki işlemlerde yazılır (uzun işlem olmasın).</summary>
    public int ExpiryBatchSize { get; set; } = 500;

    /// <summary>Bu günden eski bildirimler silinir (okunmuş ya da okunmamış). 0 = silme. Tablonun sınırsız büyümesini önler.</summary>
    public int RetentionDays { get; set; } = 120;
}

internal sealed class NotificationOptionsValidator : IValidateOptions<NotificationOptions>
{
    public ValidateOptionsResult Validate(string? name, NotificationOptions o)
    {
        var errors = new List<string>();
        if (o.ListMax is < 1 or > 1000)
        {
            errors.Add("Notifications:ListMax 1 ile 1000 arasında olmalı.");
        }

        // İlan ömrü 14 gün (336 saat): daha uzun bir "kala" bildirimi ilk güne denk gelip anlamsızlaşır.
        if (o.ExpiryLeadHours is < 1 or > 168)
        {
            errors.Add("Notifications:ExpiryLeadHours 1 ile 168 arasında olmalı.");
        }

        if (o.ExpiryJobIntervalMinutes < 1)
        {
            errors.Add("Notifications:ExpiryJobIntervalMinutes en az 1 olmalı.");
        }

        if (o.ExpiryBatchSize is < 1 or > 5000)
        {
            errors.Add("Notifications:ExpiryBatchSize 1 ile 5000 arasında olmalı.");
        }

        // Çok kısa saklama, "kala" bildiriminin tekrar yazılmasına yol açar (aynı ilan için bir kez yazıldığının kanıtı bildirimin kendisidir).
        if (o.RetentionDays is < 0 or (> 0 and < 7))
        {
            errors.Add("Notifications:RetentionDays 0 (silme) ya da en az 7 olmalı.");
        }

        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
