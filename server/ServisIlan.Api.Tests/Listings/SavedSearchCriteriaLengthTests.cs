using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// Kayıtlı aramanın kaçışlı JSON'u saved_searches.criteria sütununa (4000) sığmalıdır. Alan sınırları tek tek makuldür (q 100, ilçe 50 x 60),
/// ama tırnak, ters eğik çizgi ve kontrol karakteri JSON'da 2-6 karakter tutar: toplam aşarsa 500 değil 400. Veritabanı gerektirmez.
/// </summary>
public class SavedSearchCriteriaLengthTests
{
    private static readonly ListingLimitsOptions Limits = new();

    private static string Json(SavedSearchCriteria criteria) =>
        SavedSearchService.Serialize(SavedSearchService.Canonical(SavedSearchService.ToFilter(criteria, Limits)));

    private static SavedSearchCriteria WithDistricts(IEnumerable<string> districts, string? q = null) =>
        new(q, null, "Ankara", districts.ToArray(), null, null, null, null, null, null, null);

    [Fact]
    public void The_largest_plain_search_fits_the_column()
    {
        var districts = Enumerable.Range(0, Limits.SearchMaxDistricts).Select(i => i.ToString("D2") + new string('a', 58));
        var json = Json(WithDistricts(districts, new string('b', Limits.SearchQueryMaxLength)));
        Assert.InRange(json.Length, 1, SavedSearchService.MaxCriteriaLength);
    }

    [Theory]
    [InlineData('"')]
    [InlineData('\\')]
    [InlineData('\u0001')]
    public void Escape_heavy_values_that_outgrow_the_column_are_a_400_not_a_500(char heavy)
    {
        var districts = Enumerable.Range(0, Limits.SearchMaxDistricts).Select(i => new string(heavy, 58) + (char)('a' + (i % 26)) + (char)('a' + (i / 26)));
        var error = Assert.Throws<ApiException>(() => Json(WithDistricts(districts)));
        Assert.Equal(400, error.Status);
        Assert.Equal(ErrorCodes.ValidationError, error.Code);
        Assert.Contains("çok uzun", error.Message);
    }

    [Fact]
    public void A_typical_search_is_unaffected()
    {
        var json = Json(WithDistricts(["Çankaya", "Keçiören"], "şoför"));
        Assert.Equal("""{"q":"şoför","type":null,"province":"Ankara","district":["Keçiören","Çankaya"],"vehicleType":null,"capacityMin":null,"capacityMax":null,"timeBand":null,"experience":null,"salaryMin":null,"salaryMax":null}""", json);
    }
}
