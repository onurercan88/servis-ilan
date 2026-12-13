using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlanlar özelliğinin kötüye kullanım ve maliyet sınırları (bölüm: Abuse:Listings). Ortam değişkeni:
/// Abuse__Listings__MaxOpenPerUser=20. Günlük ilan/şikâyet/telefon açma kotaları ortak <c>Abuse:Quotas</c> bölümündedir;
/// buradakiler yalnızca bu özelliğe özgü olanlardır. Sayılar ÖNERİDİR, gerçek trafikle ayarlanmalıdır.
/// </summary>
public sealed class ListingLimitsOptions
{
    public const string Section = "Abuse:Listings";

    /// <summary>Kullanıcı başına aynı anda en çok açık ilan (onay bekleyen + yayındaki). Dolunca 409 limit_reached.</summary>
    public int MaxOpenPerUser { get; set; } = 20;

    /// <summary>Kullanıcı başına günde (UTC) en çok ilan düzenlemesi (içeriği değiştiren PUT). Aşılınca 429.</summary>
    public int UpdatePerDay { get; set; } = 30;

    /// <summary>
    /// Aynı içeriğin (tür + başlık + açıklama + güzergâh notu + bölge) yeniden gönderilemeyeceği süre, saat. Aşılınca 409 duplicate_listing.
    /// </summary>
    public int DuplicateWindowHours { get; set; } = 24;

    /// <summary>Yeniden yayınlanan bir ilanın günde en çok kaç kez listenin başına döneceği (yayınlama sayısı sınırlanmaz).</summary>
    public int BumpsPerListingPerDay { get; set; } = 1;

    /// <summary>Kullanıcı başına en çok favori ilan. Dolunca 409 limit_reached.</summary>
    public int MaxFavorites { get; set; } = 500;

    /// <summary>Kullanıcı başına en çok engellenen kullanıcı. Dolunca 409 limit_reached.</summary>
    public int MaxBlockedUsers { get; set; } = 500;

    /// <summary>Kullanıcı başına en çok arama alarmı. Dolunca 409 limit_reached.</summary>
    public int MaxSavedSearches { get; set; } = 3;

    /// <summary>Telefon açma: kullanıcı başına dakikada en çok FARKLI ilan (aynı ilan tekrar sayılmaz).</summary>
    public int ContactPerUserPerMinute { get; set; } = 10;

    /// <summary>Telefon açma: kullanıcı başına saatte en çok farklı ilan. Günlük sınır <c>Abuse:Quotas:ContactRevealPerDay</c>.</summary>
    public int ContactPerUserPerHour { get; set; } = 60;

    /// <summary>Telefon açma: ağ (IP) başına dakikada en çok farklı ilan (çok hesaplı numara toplama).</summary>
    public int ContactPerNetworkPerMinute { get; set; } = 20;

    /// <summary>Telefon açma: ağ (IP) başına saatte en çok farklı ilan.</summary>
    public int ContactPerNetworkPerHour { get; set; } = 120;

    /// <summary>Arama metni (q) en çok bu kadar karakter; aşılırsa 400.</summary>
    public int SearchQueryMaxLength { get; set; } = 100;

    /// <summary>
    /// Aramada en çok bu kadar ilçe (district) değeri; aşılırsa 400. İstemcinin ilçe seçicisi sayı sınırlamadığı için en çok
    /// ilçeli ilden (İstanbul, 39) büyük olmalı.
    /// </summary>
    public int SearchMaxDistricts { get; set; } = 50;

    /// <summary>GET /api/listings için istenebilecek en büyük limit.</summary>
    public int ListLimitMax { get; set; } = 100;

    /// <summary>Arama sonuç sayısı üst sınırı.</summary>
    public int SearchResultMax { get; set; } = 200;
}

internal sealed class ListingLimitsOptionsValidator : IValidateOptions<ListingLimitsOptions>
{
    public ValidateOptionsResult Validate(string? name, ListingLimitsOptions o)
    {
        var values = new (string Key, int Value)[]
        {
            ("Abuse:Listings:MaxOpenPerUser", o.MaxOpenPerUser),
            ("Abuse:Listings:UpdatePerDay", o.UpdatePerDay),
            ("Abuse:Listings:DuplicateWindowHours", o.DuplicateWindowHours),
            ("Abuse:Listings:BumpsPerListingPerDay", o.BumpsPerListingPerDay),
            ("Abuse:Listings:MaxFavorites", o.MaxFavorites),
            ("Abuse:Listings:MaxBlockedUsers", o.MaxBlockedUsers),
            ("Abuse:Listings:MaxSavedSearches", o.MaxSavedSearches),
            ("Abuse:Listings:ContactPerUserPerMinute", o.ContactPerUserPerMinute),
            ("Abuse:Listings:ContactPerUserPerHour", o.ContactPerUserPerHour),
            ("Abuse:Listings:ContactPerNetworkPerMinute", o.ContactPerNetworkPerMinute),
            ("Abuse:Listings:ContactPerNetworkPerHour", o.ContactPerNetworkPerHour),
            ("Abuse:Listings:SearchQueryMaxLength", o.SearchQueryMaxLength),
            ("Abuse:Listings:SearchMaxDistricts", o.SearchMaxDistricts),
            ("Abuse:Listings:ListLimitMax", o.ListLimitMax),
            ("Abuse:Listings:SearchResultMax", o.SearchResultMax),
        };
        var errors = values.Where(v => v.Value < 1).Select(v => $"{v.Key} en az 1 olmalı.").ToList();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}
