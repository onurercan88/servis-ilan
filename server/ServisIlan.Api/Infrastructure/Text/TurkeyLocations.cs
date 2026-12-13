using System.Collections.Frozen;

namespace ServisIlan.Api.Infrastructure.Text;

/// <summary>
/// Türkiye'nin 81 ili ve ilçeleri (plaka sırasıyla). Veri lib/core/data/turkey_locations.dart ile BİREBİR aynıdır
/// (uygulama aynı listeyi gösterir; sunucu da yalnızca bu değerleri kabul eder). Karşılaştırma harf duyarlıdır:
/// uygulama listedeki yazımı gönderir ("İstanbul", "Kadıköy"). Kayıt ve profil güncellemesi ile (İlanlar özelliği için de)
/// il/ilçe doğrulamasında kullanın.
/// </summary>
public static partial class TurkeyLocations
{
    // Parçalı sınıfta alan başlatıcıların dosyalar arası sırası belirsizdir: ham veri YÖNTEMLE alınır, tüm başlatıcılar bu dosyada sırayla durur.
    private static readonly (string Province, string Districts)[] Raw = LoadRaw();

    private static readonly FrozenDictionary<string, string[]> DistrictsByProvince = Raw
        .ToFrozenDictionary(r => r.Province, r => r.Districts.Split(','), StringComparer.Ordinal);

    private static readonly FrozenDictionary<string, FrozenSet<string>> DistrictSets = Raw
        .ToFrozenDictionary(r => r.Province, r => r.Districts.Split(',').ToFrozenSet(StringComparer.Ordinal), StringComparer.Ordinal);

    /// <summary>Plaka sırasıyla il adları.</summary>
    public static IReadOnlyList<string> ProvincesByPlate { get; } = Raw.Select(r => r.Province).ToArray();

    public static bool IsProvince(string? province) => province is not null && DistrictsByProvince.ContainsKey(province);

    /// <summary>İlin ilçeleri; il bilinmiyorsa boş liste.</summary>
    public static IReadOnlyList<string> DistrictsOf(string? province) =>
        province is not null && DistrictsByProvince.TryGetValue(province, out var districts) ? districts : [];

    /// <summary>İl geçerli ve ilçe o ile ait mi?</summary>
    public static bool IsDistrictOf(string? province, string? district) =>
        province is not null && district is not null &&
        DistrictSets.TryGetValue(province, out var set) && set.Contains(district);
}
