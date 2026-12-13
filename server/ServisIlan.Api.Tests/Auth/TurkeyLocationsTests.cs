using System.Text.RegularExpressions;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Sunucudaki il/ilçe listesi lib/core/data/turkey_locations.dart ile BİREBİR aynı olmalı (uygulama aynı listeyi gösterir).
/// Dart dosyası değişirse bu test kırılır: Features/Auth veri dosyasını yeniden üretin.
/// </summary>
public partial class TurkeyLocationsTests
{
    private static Dictionary<string, string[]> ReadDart()
    {
        var path = FindDartFile();
        var text = File.ReadAllText(path);
        var start = text.IndexOf("_raw = {", StringComparison.Ordinal);
        Assert.True(start > 0, "Dart dosyasında _raw bulunamadı.");
        var end = text.IndexOf("};", start, StringComparison.Ordinal);
        var body = text[start..end];

        var result = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (Match m in EntryRegex().Matches(body))
        {
            result[m.Groups[1].Value] = m.Groups[2].Value.Split(',');
        }

        return result;
    }

    [GeneratedRegex(@"'([^']+)'\s*:\s*'([^']*)'", RegexOptions.Singleline)]
    private static partial Regex EntryRegex();

    [Fact]
    public void Server_list_matches_the_dart_file_province_for_province_and_district_for_district()
    {
        var dart = ReadDart();

        Assert.Equal(81, dart.Count);
        Assert.Equal(dart.Keys, TurkeyLocations.ProvincesByPlate);
        foreach (var (province, districts) in dart)
        {
            Assert.Equal(districts, TurkeyLocations.DistrictsOf(province));
        }

        Assert.Equal(dart.Values.Sum(d => d.Length), TurkeyLocations.ProvincesByPlate.Sum(p => TurkeyLocations.DistrictsOf(p).Count));
    }

    [Fact]
    public void Plate_order_is_kept_and_a_few_well_known_entries_are_present()
    {
        Assert.Equal("Adana", TurkeyLocations.ProvincesByPlate[0]);
        Assert.Equal("İstanbul", TurkeyLocations.ProvincesByPlate[33]);
        Assert.Equal("Düzce", TurkeyLocations.ProvincesByPlate[80]);
        Assert.True(TurkeyLocations.IsDistrictOf("İstanbul", "Kadıköy"));
        Assert.True(TurkeyLocations.IsDistrictOf("Ankara", "Çankaya"));
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("istanbul", "Kadıköy")]       // büyük/küçük harf duyarlı: istemci listedeki yazımı gönderir
    [InlineData("Istanbul", "Kadıköy")]
    [InlineData("İstanbul", "Çankaya")]       // ilçe başka ile ait
    [InlineData("İstanbul", "kadıköy")]
    [InlineData("Atlantis", "Merkez")]
    [InlineData("İstanbul", null)]
    [InlineData(" İstanbul", "Kadıköy")]
    public void Unknown_or_mismatched_names_are_rejected(string? province, string? district)
    {
        Assert.False(TurkeyLocations.IsDistrictOf(province, district));
    }

    [Fact]
    public void Lookups_for_unknown_provinces_return_empty_lists_not_exceptions()
    {
        Assert.Empty(TurkeyLocations.DistrictsOf("Atlantis"));
        Assert.Empty(TurkeyLocations.DistrictsOf(null));
        Assert.False(TurkeyLocations.IsProvince(null));
    }

    private static string FindDartFile()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "lib", "core", "data", "turkey_locations.dart");
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException("lib/core/data/turkey_locations.dart bulunamadı; testler depo içinden çalıştırılmalı.");
    }
}
