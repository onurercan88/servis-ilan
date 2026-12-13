using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// İlan JSON'u, README "Örnek ilan yanıtı" ve istemcinin okuduğu zorunlu alanlarla (lib/models/listing.dart) uyumlu olmalı.
/// Test README'yi doğrudan okur: örnek değişirse bu test kırılır.
/// </summary>
public partial class ListingContractTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    /// <summary>Her istekte değişen alanlar: değerleri değil yalnızca JSON türü karşılaştırılır.</summary>
    private static readonly HashSet<string> Dynamic =
    [
        "id", "ownerId", "ownerName", "companyId", "createdAt", "publishedAt", "expiresAt", "submittedAt", "reviewedAt", "reviewedByName",
    ];

    private static JsonElement ReadmeExample()
    {
        var readme = File.ReadAllText(FindRepoFile("README.md"));
        var start = readme.IndexOf("Örnek ilan yanıtı:", StringComparison.Ordinal);
        Assert.True(start >= 0, "README'de 'Örnek ilan yanıtı' bulunamadı.");
        var match = JsonBlock().Match(readme, start);
        Assert.True(match.Success, "README'de örnek ilan JSON bloğu bulunamadı.");
        return JsonDocument.Parse(match.Groups[1].Value).RootElement.Clone();
    }

    [GeneratedRegex("```json\\s*(\\{.*?\\})\\s*```", RegexOptions.Singleline)]
    private static partial Regex JsonBlock();

    private static string FindRepoFile(string name)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, name);
            if (File.Exists(candidate) && Directory.Exists(Path.Combine(dir.FullName, "lib", "models")))
            {
                return candidate;
            }
        }

        throw new FileNotFoundException($"{name} bulunamadı; testler depo içinden çalıştırılmalı.");
    }

    /// <summary>README örneğiyle aynı içerikli, onaylı bir firma ilanı kurar.</summary>
    private async Task<(JsonElement Listing, CompanyActor Owner)> ReadmeShapedListingAsync()
    {
        var owner = await factory.CompanyAsync("Örnek Turizm");
        var id = await factory.SeedListingAsync(owner.UserId, ListingType.VehicleWanted, b =>
        {
            b["title"] = "Minibüs aranıyor: Ataşehir – Sarıyer";
            b["area"] = new { province = "İstanbul", districts = new[] { "Ataşehir" } };
            b["destination"] = new { province = "İstanbul", districts = new[] { "Sarıyer" } };
            b["routeNote"] = "";
            b["description"] = "";
            b["salary"] = new { min = 45000, max = (int?)null };
            b["details"] = new { type = "vehicleWanted", vehicleType = "minibus", passengerCapacity = 16, startDate = "2026-12-15" };
        });
        return (await owner.Client.GetOkAsync($"/api/listings/{id}"), owner);
    }

    [Fact]
    public async Task The_response_has_the_same_keys_in_the_same_order_as_the_readme_example()
    {
        var expected = ReadmeExample();
        var (actual, _) = await ReadmeShapedListingAsync();

        Assert.Equal(
            expected.EnumerateObject().Select(p => p.Name).ToArray(),
            actual.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task Every_static_value_equals_the_readme_example_and_dynamic_ones_have_the_same_json_type()
    {
        var expected = ReadmeExample();
        var (actual, _) = await ReadmeShapedListingAsync();

        foreach (var property in expected.EnumerateObject())
        {
            var value = actual.GetProperty(property.Name);
            if (Dynamic.Contains(property.Name))
            {
                Assert.True(property.Value.ValueKind == value.ValueKind, $"{property.Name}: {property.Value.ValueKind} bekleniyordu, {value.ValueKind} geldi.");
            }
            else
            {
                Assert.True(Canonical(property.Value) == Canonical(value), $"{property.Name}: beklenen {Canonical(property.Value)}, gelen {Canonical(value)}.");
            }
        }
    }

    private static string Canonical(JsonElement element) => JsonSerializer.Serialize(element, new JsonSerializerOptions { WriteIndented = false });

    [Fact]
    public async Task Nested_objects_have_exactly_the_readme_keys()
    {
        var expected = ReadmeExample();
        var (actual, _) = await ReadmeShapedListingAsync();

        foreach (var name in new[] { "area", "destination", "salary", "contact", "details" })
        {
            Assert.Equal(
                expected.GetProperty(name).EnumerateObject().Select(p => p.Name).ToArray(),
                actual.GetProperty(name).EnumerateObject().Select(p => p.Name).ToArray());
        }
    }

    [Fact]
    public async Task Timestamps_are_utc_iso_8601_and_the_time_of_day_fields_are_hh_mm()
    {
        var (actual, _) = await ReadmeShapedListingAsync();

        foreach (var name in new[] { "createdAt", "publishedAt", "expiresAt", "submittedAt", "reviewedAt" })
        {
            Assert.Matches(@"^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(\.\d+)?Z$", actual.GetProperty(name).GetString()!);
        }

        Assert.Matches(@"^\d{2}:\d{2}$", actual.GetProperty("startTime").GetString()!);
        Assert.Matches(@"^\d{2}:\d{2}$", actual.GetProperty("endTime").GetString()!);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2}$", actual.GetProperty("details").GetProperty("startDate").GetString()!);
        Assert.True(Guid.TryParse(actual.GetProperty("id").GetString(), out _));
    }

    [Fact]
    public async Task Fields_the_app_reads_as_required_are_never_null_even_for_a_listing_waiting_for_review()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        foreach (var name in new[] { "id", "ownerId", "ownerName", "createdAt", "publishedAt", "expiresAt", "title", "area", "details" })
        {
            Assert.NotEqual(JsonValueKind.Null, created.GetProperty(name).ValueKind);
        }

        // Her anahtar vardır (null değerler de yazılır): istemci "alan yok" ile "boş" ayrımına dayanmaz.
        var keys = created.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(ReadmeExample().EnumerateObject().Select(p => p.Name).ToArray(), keys);
    }

    [Fact]
    public async Task Enum_values_are_camel_case_strings_the_server_and_the_app_agree_on()
    {
        var (actual, _) = await ReadmeShapedListingAsync();

        Assert.Contains(actual.GetProperty("status").GetString()!, EnumNames<ListingStatus>.All);
        Assert.Contains(actual.GetProperty("moderation").GetString()!, EnumNames<ModerationStatus>.All);
        Assert.Contains(actual.GetProperty("details").GetProperty("type").GetString()!, EnumNames<ListingType>.All);
        Assert.Contains(actual.GetProperty("details").GetProperty("vehicleType").GetString()!, EnumNames<VehicleType>.All);
        Assert.All(actual.GetProperty("workDays").EnumerateArray(), d => Assert.Contains(d.GetString()!, EnumNames<WorkDay>.All));
    }

    [Fact]
    public async Task Create_and_update_return_the_full_listing_in_the_same_shape()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = ListingTestSupport.Request(ListingType.HostessWanted);
        var created = await owner.Client.CreateOkAsync(body);
        body["description"] = "Güncellendi";

        using var put = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body);
        var updated = await put.ReadElementAsync();
        using var unpublish = await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/unpublish", null);
        var unpublished = await unpublish.ReadElementAsync();

        var keys = created.EnumerateObject().Select(p => p.Name).ToArray();
        Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        Assert.Equal(keys, updated.EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal(keys, unpublished.EnumerateObject().Select(p => p.Name).ToArray());
    }

    [Fact]
    public async Task The_detail_response_equals_what_create_returned()
    {
        var owner = await factory.ActorAsync(UserRole.Driver);
        foreach (var type in new[] { ListingType.VehicleSeeking, ListingType.DriverSeeking })
        {
            var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(type));

            var detail = await owner.Client.GetOkAsync($"/api/listings/{created.IdOf()}");

            Assert.Equal(created.GetRawText(), detail.GetRawText());
        }
    }
}
