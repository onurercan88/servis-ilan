using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Doğrulanmış ve temizlenmiş ilan içeriği (istemcinin ListingInput'u). Sahip, onay durumu ve tarihler burada YOKTUR:
/// onlar yalnızca sunucuda belirlenir. <see cref="ListingValidator"/> üretir; <see cref="ApplyTo"/> varlığa yazar.
/// Tohum (seed) verisi gibi başka kodlar da ilanı bu kayıtla kurmalıdır: arama metni ve türetilmiş sütunlar tutarlı kalır.
/// </summary>
public sealed record ListingContent(
    ListingType Type,
    string Title,
    string Province,
    string[] Districts,
    string? DestinationProvince,
    string[] DestinationDistricts,
    string RouteNote,
    WorkDay[] WorkDays,
    TimeOnly StartTime,
    TimeOnly EndTime,
    int? SalaryMin,
    int? SalaryMax,
    string Description,
    bool AllowCall,
    bool AllowWhatsApp,
    string DetailsJson,
    VehicleType? VehicleType,
    int? Capacity,
    Experience? Experience)
{
    /// <summary>İçeriği varlığa yazar (ilan türü, sahip, onay durumu ve tarihlere dokunmaz).</summary>
    public void ApplyTo(Listing listing)
    {
        listing.Title = Title;
        listing.Province = Province;
        listing.Districts = Districts;
        listing.DestinationProvince = DestinationProvince;
        listing.DestinationDistricts = DestinationDistricts;
        listing.RouteNote = RouteNote;
        listing.WorkDays = WorkDays;
        listing.StartTime = StartTime;
        listing.EndTime = EndTime;
        listing.TimeBand = TimeBands.FromStart(StartTime);
        listing.SalaryMin = SalaryMin;
        listing.SalaryMax = SalaryMax;
        listing.Description = Description;
        listing.AllowCall = AllowCall;
        listing.AllowWhatsApp = AllowWhatsApp;
        listing.VehicleType = VehicleType;
        listing.Capacity = Capacity;
        listing.Experience = Experience;
        listing.Details = DetailsJson;
        listing.SearchText = BuildSearchText();
    }

    /// <summary>Varlıktaki içerik bununla aynı mı? (Sıra farkı sayılmaz: ilçeler ve günler küme gibi karşılaştırılır.)</summary>
    public bool Matches(Listing l) =>
        l.Title == Title &&
        l.Province == Province &&
        SameSet(l.Districts, Districts) &&
        l.DestinationProvince == DestinationProvince &&
        SameSet(l.DestinationDistricts, DestinationDistricts) &&
        l.RouteNote == RouteNote &&
        SameSet(l.WorkDays, WorkDays) &&
        l.StartTime == StartTime &&
        l.EndTime == EndTime &&
        l.SalaryMin == SalaryMin &&
        l.SalaryMax == SalaryMax &&
        l.Description == Description &&
        l.AllowCall == AllowCall &&
        l.AllowWhatsApp == AllowWhatsApp &&
        DetailsCanonical.Canonicalize(l.Details) == DetailsJson;

    /// <summary>
    /// Aynı içerikli ilanı yakalamak için özet: tür + başlık + açıklama + güzergâh notu + bölge. İstemci boş başlığı türden ve
    /// ilçeden ürettiği için güzergâh notu ve tür olmadan farklı hatların ilanları "kopya" sayılırdı. Saat, gün ve ücret
    /// bilerek dışarıdadır (yalnızca onları değiştirmek yeni ilan sayılmaz).
    /// </summary>
    public string DuplicateKey() =>
        DuplicateKeyOf(Type, Title, Description, RouteNote, Province, Districts, DestinationProvince, DestinationDistricts);

    public static string DuplicateKeyOf(
        ListingType type,
        string title,
        string description,
        string routeNote,
        string province,
        IEnumerable<string> districts,
        string? destinationProvince,
        IEnumerable<string> destinationDistricts)
    {
        var text = string.Join(
            '\u001f',
            type.ToString(),
            TurkishText.Fold(title),
            TurkishText.Fold(description),
            TurkishText.Fold(routeNote),
            province,
            string.Join(',', districts.Order(StringComparer.Ordinal)),
            destinationProvince ?? "",
            string.Join(',', destinationDistricts.Order(StringComparer.Ordinal)));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// Katlanmış arama metni (sahip adı hariç; o <c>OwnerSearch</c>'te). İstemci mock aramasının metin havuzuyla aynı alanlar:
    /// başlık, tür etiketi, bölgeler ("İstanbul / Kadıköy"), güzergâh notu, açıklama, araç türü etiketi.
    /// </summary>
    public string BuildSearchText()
    {
        var parts = new List<string>
        {
            Title,
            ListingLabels.Of(Type),
            ListingLabels.Area(Province, Districts),
        };
        if (DestinationProvince is not null)
        {
            parts.Add(ListingLabels.Area(DestinationProvince, DestinationDistricts));
        }

        parts.Add(RouteNote);
        parts.Add(Description);
        if (VehicleType is { } vehicle)
        {
            parts.Add(ListingLabels.Of(vehicle));
        }

        return TurkishText.Fold(string.Join(' ', parts));
    }

    private static bool SameSet<T>(IEnumerable<T> a, IEnumerable<T> b) =>
        a.ToHashSet().SetEquals(b);

    /// <summary>jsonb "details" nesnesi (README örneği) kanonik biçimde: "type" ilk alandır (bkz. DetailsCanonical).</summary>
    internal static string SerializeDetails(object details) =>
        DetailsCanonical.Canonicalize(JsonSerializer.Serialize(details, details.GetType(), JsonDefaults.Options));
}

// jsonb'ye ve yanıta yazılan "details" biçimleri (lib/models/listing_details.dart toJson ile birebir).
internal sealed record VehicleWantedDetails(ListingType Type, VehicleType VehicleType, int PassengerCapacity, DateOnly? StartDate);

internal sealed record DriverWantedDetails(ListingType Type, LicenseClass LicenseClass, bool SrcRequired, bool PsychotechnicRequired);

/// <summary>hostessWanted (istenen deneyim) ve hostessSeeking (kendi deneyimi) aynı biçimdedir.</summary>
internal sealed record ExperienceDetails(ListingType Type, Experience Experience);

internal sealed record VehicleBody(VehicleType Type, int Capacity, int ModelYear);

internal sealed record VehicleSeekingDetails(ListingType Type, VehicleBody Vehicle, Experience Experience);

internal sealed record DriverSeekingDetails(ListingType Type, LicenseClass[] LicenseClasses, bool HasSrc, bool HasPsychotechnic, Experience Experience);
