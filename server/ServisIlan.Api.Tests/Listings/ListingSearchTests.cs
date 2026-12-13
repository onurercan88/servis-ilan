using System.Net;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// GET /api/search/listings. Kurallar istemci mock'unun SearchFilter.matches davranışıyla aynıdır (lib/models/search_filter.dart).
/// Testler aynı veritabanını paylaşır; her test başta ilan tablosunu temizler (sınıf içi testler sırayla çalışır).
/// </summary>
public class ListingSearchTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    private static string Q(string text) => Uri.EscapeDataString(text);

    private async Task<Guid> OwnerAsync(UserRole role = UserRole.Company, string? fullName = null) =>
        (await factory.ActorAsync(role, fullName: fullName)).UserId;

    private async Task<List<Guid>> SearchAsync(string query) =>
        await factory.Anonymous().GetIdsAsync("/api/search/listings" + (query.Length == 0 ? "" : "?" + query));

    // ---- Süzgeçler -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Search_is_public_and_returns_only_active_approved_listings_newest_first()
    {
        await factory.ClearListingsAsync();
        var owner = await OwnerAsync();
        var now = factory.Clock.GetUtcNow();
        var older = await factory.SeedListingAsync(owner, entity: l => l.PublishedAt = now.AddDays(-2));
        var newer = await factory.SeedListingAsync(owner, entity: l => l.PublishedAt = now.AddDays(-1));
        await factory.SeedListingAsync(owner, approved: false);
        await factory.SeedListingAsync(owner, entity: l => l.Status = ListingStatus.Unpublished);
        await factory.SeedListingAsync(owner, entity: l => l.ExpiresAt = now.AddSeconds(-1));
        var blocked = await factory.ActorAsync(UserRole.Company, status: UserStatus.Blocked);
        await factory.SeedListingAsync(blocked.UserId);

        Assert.Equal([newer, older], await SearchAsync(""));
    }

    [Fact]
    public async Task Type_filter()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var driver = await OwnerAsync(UserRole.Driver);
        var wanted = await factory.SeedListingAsync(company, ListingType.DriverWanted);
        var seeking = await factory.SeedListingAsync(driver, ListingType.DriverSeeking);

        Assert.Equal([wanted], await SearchAsync("type=driverWanted"));
        Assert.Equal([seeking], await SearchAsync("type=driverSeeking"));
        Assert.Empty(await SearchAsync("type=hostessWanted"));
    }

    [Fact]
    public async Task Province_filter_matches_the_area_or_the_destination_province()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var istanbul = await factory.SeedListingAsync(company);
        var ankara = await factory.SeedListingAsync(company, tweak: b => b["area"] = new { province = "Ankara", districts = new[] { "Çankaya" } });
        var toIzmir = await factory.SeedListingAsync(company, ListingType.VehicleWanted, b =>
            b["destination"] = new { province = "İzmir", districts = new[] { "Konak" } });

        Assert.Equal([ankara], await SearchAsync("province=Ankara"));
        Assert.Equal([toIzmir], await SearchAsync($"province={Q("İzmir")}"));
        Assert.Equal(
            new[] { istanbul, toIzmir }.Order().ToArray(),
            (await SearchAsync($"province={Q("İstanbul")}")).Order().ToArray());
    }

    [Fact]
    public async Task District_filter_matches_overlap_or_an_empty_district_list_meaning_the_whole_province()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var kadikoy = await factory.SeedListingAsync(company, tweak: b => b["area"] = new { province = "İstanbul", districts = new[] { "Kadıköy" } });
        var uskudar = await factory.SeedListingAsync(company, tweak: b => b["area"] = new { province = "İstanbul", districts = new[] { "Üsküdar", "Ataşehir" } });
        var wholeProvince = await factory.SeedListingAsync(company, tweak: b => b["area"] = new { province = "İstanbul", districts = Array.Empty<string>() });
        var otherProvince = await factory.SeedListingAsync(company, tweak: b => b["area"] = new { province = "Ankara", districts = new[] { "Çankaya" } });
        var province = $"province={Q("İstanbul")}";

        Assert.Equal(
            new[] { kadikoy, wholeProvince }.Order().ToArray(),
            (await SearchAsync($"{province}&district={Q("Kadıköy")}")).Order().ToArray());
        Assert.Equal(
            new[] { kadikoy, uskudar, wholeProvince }.Order().ToArray(),
            (await SearchAsync($"{province}&district={Q("Kadıköy")}&district={Q("Ataşehir")}")).Order().ToArray());
        Assert.Equal(
            new[] { wholeProvince }.ToArray(),
            (await SearchAsync($"{province}&district={Q("Sarıyer")}")).ToArray());
        Assert.DoesNotContain(otherProvince, await SearchAsync($"{province}&district={Q("Kadıköy")}"));
    }

    [Fact]
    public async Task Vehicle_type_and_capacity_filters_exclude_listings_without_a_vehicle()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var driver = await OwnerAsync(UserRole.Driver);
        var minibus16 = await factory.SeedListingAsync(company, ListingType.VehicleWanted, b =>
            b["details"] = new { type = "vehicleWanted", vehicleType = "minibus", passengerCapacity = 16 });
        var bus50 = await factory.SeedListingAsync(company, ListingType.VehicleWanted, b =>
            b["details"] = new { type = "vehicleWanted", vehicleType = "bus", passengerCapacity = 50 });
        var midibus27 = await factory.SeedListingAsync(driver, ListingType.VehicleSeeking);
        var noVehicle = await factory.SeedListingAsync(company, ListingType.DriverWanted);

        Assert.Equal([minibus16], await SearchAsync("vehicleType=minibus"));
        Assert.Equal([midibus27], await SearchAsync("vehicleType=midibus"));
        Assert.Equal(new[] { midibus27, bus50, minibus16 }.Order().ToArray(), (await SearchAsync("capacityMin=10")).Order().ToArray());
        Assert.Equal([minibus16], await SearchAsync("capacityMin=10&capacityMax=20"));
        Assert.Equal([minibus16], await SearchAsync("capacityMax=16"));
        Assert.Equal([bus50], await SearchAsync("capacityMin=50&capacityMax=50"));
        Assert.DoesNotContain(noVehicle, await SearchAsync("capacityMin=1"));
        Assert.Empty(await SearchAsync("capacityMin=100"));
    }

    [Fact]
    public async Task Time_band_filter_uses_the_start_time()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var morning = await factory.SeedListingAsync(company, tweak: b => b["startTime"] = "06:00");
        var day = await factory.SeedListingAsync(company, tweak: b => b["startTime"] = "13:00");
        var evening = await factory.SeedListingAsync(company, tweak: b => b["startTime"] = "18:30");
        var night = await factory.SeedListingAsync(company, tweak: b =>
        {
            b["startTime"] = "23:00";
            b["endTime"] = "05:00";
        });

        Assert.Equal([morning], await SearchAsync("timeBand=morning"));
        Assert.Equal([day], await SearchAsync("timeBand=day"));
        Assert.Equal([evening], await SearchAsync("timeBand=evening"));
        Assert.Equal([night], await SearchAsync("timeBand=night"));
    }

    [Fact]
    public async Task Experience_filter_is_a_maximum_for_wanted_listings_and_a_minimum_for_seeking_ones()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var hostess = await OwnerAsync(UserRole.Hostess);
        var driver = await OwnerAsync(UserRole.Driver);
        // İstenen deneyim: none, oneToThree, fivePlus. Şoför: none ilanda deneyim şartı yok sayılır (null) -> driverWanted'da deneyim alanı yok.
        var wantedNone = await factory.SeedListingAsync(company, ListingType.HostessWanted, b => b["details"] = new { type = "hostessWanted", experience = "none" });
        var wantedMid = await factory.SeedListingAsync(company, ListingType.HostessWanted, b => b["details"] = new { type = "hostessWanted", experience = "oneToThree" });
        var wantedHigh = await factory.SeedListingAsync(company, ListingType.HostessWanted, b => b["details"] = new { type = "hostessWanted", experience = "fivePlus" });
        var noRequirement = await factory.SeedListingAsync(company, ListingType.DriverWanted);
        var seekingLow = await factory.SeedListingAsync(hostess, ListingType.HostessSeeking, b => b["details"] = new { type = "hostessSeeking", experience = "underOneYear" });
        var seekingHigh = await factory.SeedListingAsync(driver, ListingType.DriverSeeking);

        // Aranan en çok 1-3 yıl istiyorsa: 5+ yıl isteyen elenir; deneyim şartı olmayan geçer. İş arayanda aday en az 1-3 yıl olmalı.
        var atMid = await SearchAsync("experience=oneToThree");
        Assert.Contains(wantedNone, atMid);
        Assert.Contains(wantedMid, atMid);
        Assert.DoesNotContain(wantedHigh, atMid);
        Assert.Contains(noRequirement, atMid);
        Assert.DoesNotContain(seekingLow, atMid);
        Assert.Contains(seekingHigh, atMid);

        var atNone = await SearchAsync("experience=none");
        Assert.Equal(
            new[] { wantedNone, noRequirement, seekingLow, seekingHigh }.Order().ToArray(),
            atNone.Order().ToArray());
    }

    [Fact]
    public async Task Only_new_keeps_listings_published_within_the_last_three_days_inclusive()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var now = factory.Clock.GetUtcNow();
        var fresh = await factory.SeedListingAsync(company, entity: l => l.PublishedAt = now.AddDays(-1));
        var edge = await factory.SeedListingAsync(company, entity: l => l.PublishedAt = now.AddDays(-3));
        await factory.SeedListingAsync(company, entity: l => l.PublishedAt = now.AddDays(-3).AddSeconds(-1));

        Assert.Equal([fresh, edge], await SearchAsync("onlyNew=true"));
        Assert.Equal(3, (await SearchAsync("onlyNew=false")).Count);
    }

    [Fact]
    public async Task Salary_filter_keeps_overlapping_ranges_and_drops_listings_without_a_salary()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var low = await factory.SeedListingAsync(company, tweak: b => b["salary"] = new { min = 20000, max = 30000 });
        var high = await factory.SeedListingAsync(company, tweak: b => b["salary"] = new { min = 50000, max = 70000 });
        var openEnded = await factory.SeedListingAsync(company, tweak: b => b["salary"] = new { min = 45000, max = (int?)null });
        var onlyMax = await factory.SeedListingAsync(company, tweak: b => b["salary"] = new { min = (int?)null, max = 25000 });
        var none = await factory.SeedListingAsync(company, tweak: b => b["salary"] = null);

        Assert.Equal(new[] { high, low, onlyMax, openEnded }.Order().ToArray(), (await SearchAsync("salaryMin=1")).Order().ToArray());
        Assert.Equal(new[] { high, openEnded }.Order().ToArray(), (await SearchAsync("salaryMin=40000&salaryMax=60000")).Order().ToArray());
        Assert.Equal(new[] { low, onlyMax }.Order().ToArray(), (await SearchAsync("salaryMax=25000")).Order().ToArray());
        // Sınırlar dahildir: 30000'e eşit üst sınır kesişir, 30001 ile başlayan sorgu low'u dışarıda bırakır.
        Assert.Contains(low, await SearchAsync("salaryMin=30000"));
        Assert.DoesNotContain(low, await SearchAsync("salaryMin=30001"));
        // Açık uçlu ilan (yalnızca alt sınır) üst sınırı olmayan her isteği karşılar.
        Assert.Contains(openEnded, await SearchAsync("salaryMin=90000"));
        Assert.DoesNotContain(none, await SearchAsync("salaryMin=1"));
    }

    [Fact]
    public async Task All_filters_combine_with_and()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var match = await factory.SeedListingAsync(company, ListingType.VehicleWanted, b =>
        {
            b["title"] = "Minibüs aranıyor Ataşehir";
            b["startTime"] = "07:00";
            b["salary"] = new { min = 50000, max = 60000 };
        });
        await factory.SeedListingAsync(company, ListingType.VehicleWanted, b =>
        {
            b["title"] = "Minibüs aranıyor Ataşehir";
            b["startTime"] = "15:00";
        });

        var ids = await SearchAsync($"q={Q("minibüs")}&type=vehicleWanted&province={Q("İstanbul")}&district={Q("Ataşehir")}&vehicleType=minibus&capacityMin=10&timeBand=morning&salaryMin=55000");

        Assert.Equal([match], ids);
    }

    // ---- Metin araması ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Text_search_ignores_case_and_turkish_diacritics_in_both_directions()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var id = await factory.SeedListingAsync(company, tweak: b => b["title"] = "Şişli Işıklar ÖĞRENCİ servisi şoförü");

        foreach (var q in new[] { "sisli", "SISLI", "şişli", "ŞİŞLİ", "isiklar", "IŞIKLAR", "ogrenci", "ÖĞRENCİ", "sofor", "ŞOFÖR" })
        {
            Assert.Equal([id], await SearchAsync($"q={Q(q)}"));
        }

        Assert.Empty(await SearchAsync($"q={Q("hostes")}"));
    }

    [Fact]
    public async Task Every_word_must_match_in_any_order_and_words_may_come_from_different_fields()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync("Yıldız Turizm");
        var id = await factory.SeedListingAsync(company.UserId, tweak: b =>
        {
            b["title"] = "Okul servisi";
            b["description"] = "Sabah akşam öğrenci taşıma";
        });

        Assert.Equal([id], await SearchAsync($"q={Q("servisi okul")}"));
        Assert.Equal([id], await SearchAsync($"q={Q("okul   taşıma")}"));
        Assert.Equal([id], await SearchAsync($"q={Q("yıldız servis")}"));
        Assert.Empty(await SearchAsync($"q={Q("okul hostes")}"));
    }

    [Fact]
    public async Task Text_search_covers_the_owner_name_area_route_note_type_label_and_vehicle_label()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync("Yıldız Turizm");
        var id = await factory.SeedListingAsync(company.UserId, ListingType.VehicleWanted, b =>
        {
            b["routeNote"] = "Boğaz köprüsü üzerinden";
            b["details"] = new { type = "vehicleWanted", vehicleType = "midibus", passengerCapacity = 20 };
        });

        foreach (var q in new[] { "yıldız", "ataşehir", "sarıyer", "boğaz", "araç aranıyor", "midibüs" })
        {
            Assert.Equal([id], await SearchAsync($"q={Q(q)}"));
        }
    }

    [Fact]
    public async Task Renaming_the_owner_updates_what_search_finds()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync("Eski Ünvan Turizm");
        var id = await factory.SeedListingAsync(company.UserId);
        Assert.Equal([id], await SearchAsync($"q={Q("eski ünvan")}"));

        await factory.WithDbAsync(async db =>
        {
            var row = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.FirstAsync(db.Companies, c => c.Id == company.CompanyId);
            row.Name = "Yeni Marka Turizm";
            await db.SaveChangesAsync();
            await ServisIlan.Api.Features.Listings.ListingOwnerSync.RefreshAsync(db, company.UserId);
        });

        Assert.Empty(await SearchAsync($"q={Q("eski ünvan")}"));
        Assert.Equal([id], await SearchAsync($"q={Q("yeni marka")}"));
    }

    [Theory]
    [InlineData("%")]
    [InlineData("_")]
    [InlineData("\\")]
    [InlineData("%%")]
    [InlineData("a%")]
    [InlineData("o_u")]
    [InlineData("\\%")]
    public async Task Like_wildcards_are_matched_literally(string q)
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        await factory.SeedListingAsync(company, tweak: b => b["title"] = "Okul servisi");

        Assert.Empty(await SearchAsync($"q={Q(q)}"));
    }

    [Fact]
    public async Task A_wildcard_character_that_really_is_in_the_text_is_found()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        var id = await factory.SeedListingAsync(company, tweak: b => b["title"] = "Yüzde %50 indirimli_servis");

        Assert.Equal([id], await SearchAsync($"q={Q("%50")}"));
        Assert.Equal([id], await SearchAsync($"q={Q("indirimli_servis")}"));
        Assert.Empty(await SearchAsync($"q={Q("indirimli?servis")}"));
    }

    [Theory]
    [InlineData("'; DROP TABLE listings; --")]
    [InlineData("\" OR 1=1 --")]
    [InlineData("' OR '1'='1")]
    [InlineData("<script>alert(1)</script>")]
    public async Task Hostile_text_is_harmless(string q)
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        await factory.SeedListingAsync(company);

        Assert.Empty(await SearchAsync($"q={Q(q)}"));
        Assert.Single(await SearchAsync(""));
    }

    [Fact]
    public async Task A_blank_query_returns_everything()
    {
        await factory.ClearListingsAsync();
        var company = await OwnerAsync();
        await factory.SeedListingAsync(company);

        Assert.Single(await SearchAsync($"q={Q("   ")}"));
        Assert.Single(await SearchAsync("q="));
    }

    // ---- Girdi sınırları -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_query_text_is_limited_to_100_characters()
    {
        using var ok = await factory.Anonymous().GetAsync($"/api/search/listings?q={new string('a', 100)}");
        using var tooLong = await factory.Anonymous().GetAsync($"/api/search/listings?q={new string('a', 101)}");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, (await tooLong.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task At_most_fifty_districts_are_accepted_so_every_district_of_the_largest_province_can_be_selected()
    {
        // İstemcinin ilçe seçicisi sayı sınırlamaz; İstanbul'un 39 ilçesi tek aramada seçilebilmeli.
        var fifty = string.Join("&", Enumerable.Range(0, 50).Select(i => $"district=ilce{i}"));
        var fiftyOne = fifty + "&district=ilce50";

        using var ok = await factory.Anonymous().GetAsync($"/api/search/listings?province=Ankara&{fifty}");
        using var tooMany = await factory.Anonymous().GetAsync($"/api/search/listings?province=Ankara&{fiftyOne}");

        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, tooMany.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, (await tooMany.ReadErrorAsync()).Code);
    }

    [Theory]
    [InlineData("type=driver")]
    [InlineData("type=DriverWanted")]
    [InlineData("type=0")]
    [InlineData("vehicleType=tank")]
    [InlineData("timeBand=noon")]
    [InlineData("experience=expert")]
    [InlineData("capacityMin=-1")]
    [InlineData("capacityMax=-1")]
    [InlineData("salaryMin=-5")]
    [InlineData("salaryMax=-5")]
    [InlineData("capacityMin=abc")]
    [InlineData("onlyNew=maybe")]
    [InlineData("limit=abc")]
    public async Task Malformed_parameters_are_400_with_the_error_shape(string query)
    {
        using var response = await factory.Anonymous().GetAsync($"/api/search/listings?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Search_results_carry_no_phone_and_hide_the_reviewer()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        var phone = await factory.PhoneOfAsync(company.UserId);
        await factory.SeedListingAsync(company.UserId);

        using var response = await factory.Anonymous().GetAsync("/api/search/listings");
        var text = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(phone, text);
        Assert.DoesNotContain("Zeynep", text);
    }
}
