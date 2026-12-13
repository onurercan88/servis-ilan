using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>POST /api/listings: rol kuralı, sunucunun belirlediği alanlar, doğrulama ve yanıt biçimi.</summary>
public class ListingCreateTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    public static TheoryData<ListingType> AllTypes => new(Enum.GetValues<ListingType>());

    [Theory]
    [MemberData(nameof(AllTypes))]
    public async Task Each_type_is_created_by_its_role_as_pending_and_published(ListingType type)
    {
        var actor = await factory.ActorAsync(ListingTestSupport.RoleFor(type));

        using var response = await actor.Client.CreateAsync(ListingTestSupport.Request(type));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var listing = await response.ReadElementAsync();
        Assert.Equal($"/api/listings/{listing.GetProperty("id").GetString()}", response.Headers.Location!.AbsolutePath);
        Assert.Equal(actor.Id, listing.GetProperty("ownerId").GetString());
        Assert.Equal("pending", listing.GetProperty("moderation").GetString());
        Assert.Equal("published", listing.GetProperty("status").GetString());
        Assert.False(listing.GetProperty("isFeatured").GetBoolean());
        Assert.Equal(ListingTestSupport.Name(type), listing.GetProperty("details").GetProperty("type").GetString());
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("rejectionReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("reviewedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("reviewedByName").ValueKind);
        Assert.Equal(listing.GetProperty("createdAt").GetString(), listing.GetProperty("submittedAt").GetString());
    }

    [Fact]
    public async Task Anonymous_request_gets_401_and_nothing_is_saved()
    {
        var before = await factory.WithDbAsync(db => db.Listings.CountAsync());

        using var response = await factory.Anonymous().CreateAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ErrorCodes.Unauthorized, (await response.ReadErrorAsync()).Code);
        Assert.Equal(before, await factory.WithDbAsync(db => db.Listings.CountAsync()));
    }

    [Theory]
    [InlineData(UserRole.Driver, ListingType.DriverWanted)]
    [InlineData(UserRole.Driver, ListingType.VehicleWanted)]
    [InlineData(UserRole.Driver, ListingType.HostessSeeking)]
    [InlineData(UserRole.Company, ListingType.DriverSeeking)]
    [InlineData(UserRole.Company, ListingType.VehicleSeeking)]
    [InlineData(UserRole.Hostess, ListingType.HostessWanted)]
    [InlineData(UserRole.Hostess, ListingType.DriverSeeking)]
    public async Task A_role_cannot_create_the_other_roles_listing_types(UserRole role, ListingType type)
    {
        var actor = await factory.ActorAsync(role);

        using var response = await actor.Client.CreateAsync(ListingTestSupport.Request(type));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(ErrorCodes.Forbidden, (await response.ReadErrorAsync()).Code);
        Assert.False(await factory.WithDbAsync(db => db.Listings.AnyAsync(l => l.OwnerId == actor.UserId)));
    }

    [Fact]
    public async Task Client_supplied_server_fields_are_ignored()
    {
        var actor = await factory.ActorAsync(UserRole.Company);
        var stranger = await factory.ActorAsync(UserRole.Company);
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        body["moderation"] = "approved";
        body["status"] = "unpublished";
        body["isFeatured"] = true;
        body["ownerId"] = stranger.Id;
        body["ownerName"] = "Sahte Firma";
        body["publishedAt"] = "2020-01-01T00:00:00Z";
        body["expiresAt"] = "2099-01-01T00:00:00Z";
        body["reviewedByName"] = "Yetkili Y.";
        body["reviewedAt"] = "2020-01-01T00:00:00Z";
        body["rejectionReason"] = "x";
        body["id"] = Guid.NewGuid();

        var listing = await actor.Client.CreateOkAsync(body);

        Assert.Equal(actor.Id, listing.GetProperty("ownerId").GetString());
        Assert.Equal("pending", listing.GetProperty("moderation").GetString());
        Assert.Equal("published", listing.GetProperty("status").GetString());
        Assert.False(listing.GetProperty("isFeatured").GetBoolean());
        Assert.NotEqual("Sahte Firma", listing.GetProperty("ownerName").GetString());
        Assert.NotEqual(body["id"]!.ToString(), listing.GetProperty("id").GetString());
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("reviewedByName").ValueKind);
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("rejectionReason").ValueKind);
        Assert.NotEqual(new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero), listing.GetProperty("expiresAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Admin_listing_is_approved_at_once_with_fourteen_days_while_moderator_listing_waits()
    {
        var admin = await factory.ActorAsync(UserRole.Company, StaffRole.Admin);
        var moderator = await factory.ActorAsync(UserRole.Company, StaffRole.Moderator);

        var adminListing = await admin.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        var moderatorListing = await moderator.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        var now = factory.Clock.GetUtcNow();
        Assert.Equal("approved", adminListing.GetProperty("moderation").GetString());
        Assert.Equal(now, adminListing.GetProperty("publishedAt").GetDateTimeOffset());
        Assert.Equal(now.AddDays(14), adminListing.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, adminListing.GetProperty("reviewedByName").ValueKind);
        Assert.Equal("pending", moderatorListing.GetProperty("moderation").GetString());
    }

    [Fact]
    public async Task Owner_name_is_the_company_name_or_the_masked_personal_name()
    {
        var company = await factory.CompanyAsync("Yıldız Turizm");
        var driver = await factory.ActorAsync(UserRole.Driver, fullName: "Elif Demir");

        var fromCompany = await company.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        var fromDriver = await driver.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverSeeking));

        Assert.Equal("Yıldız Turizm", fromCompany.GetProperty("ownerName").GetString());
        Assert.Equal(company.CompanyId.ToString(), fromCompany.GetProperty("companyId").GetString());
        Assert.Equal("Elif D.", fromDriver.GetProperty("ownerName").GetString());
        Assert.Equal(JsonValueKind.Null, fromDriver.GetProperty("companyId").ValueKind);
    }

    [Fact]
    public async Task Created_listing_never_contains_the_owners_phone_and_get_returns_the_same_body()
    {
        var actor = await factory.ActorAsync(UserRole.Company);
        var phone = await factory.PhoneOfAsync(actor.UserId);

        using var response = await actor.Client.CreateAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        var text = await response.Content.ReadAsStringAsync();
        var created = JsonDocument.Parse(text).RootElement;
        var fetched = await actor.Client.GetOkAsync($"/api/listings/{created.GetProperty("id").GetString()}");

        Assert.DoesNotContain(phone, text);
        Assert.False(created.TryGetProperty("phone", out _));
        Assert.Equal(text, fetched.GetRawText());
    }

    [Fact]
    public async Task Text_is_cleaned_and_details_round_trip_for_every_type()
    {
        var company = await factory.CompanyAsync();
        var body = ListingTestSupport.Request(ListingType.VehicleWanted, "  Minibüs   aranıyor \t Ataşehir ");
        body["description"] = "  Birinci satır  \r\n\r\n\r\n\r\n  ikinci   satır  ";

        var listing = await company.Client.CreateOkAsync(body);

        Assert.Equal("Minibüs aranıyor Ataşehir", listing.GetProperty("title").GetString());
        Assert.Equal("Birinci satır\n\nikinci satır", listing.GetProperty("description").GetString());
        var details = listing.GetProperty("details");
        Assert.Equal("vehicleWanted", details.EnumerateObject().First().Value.GetString());
        Assert.Equal("type", details.EnumerateObject().First().Name);
        Assert.Equal("minibus", details.GetProperty("vehicleType").GetString());
        Assert.Equal(16, details.GetProperty("passengerCapacity").GetInt32());
        Assert.Equal("2026-12-15", details.GetProperty("startDate").GetString());
        Assert.Equal("Sarıyer", listing.GetProperty("destination").GetProperty("districts")[0].GetString());
    }

    [Fact]
    public async Task Details_of_the_seeking_types_are_stored_with_their_own_shape()
    {
        var driver = await factory.ActorAsync(UserRole.Driver);
        var seekingVehicle = await driver.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.VehicleSeeking));
        var seekingDriver = await driver.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverSeeking));

        var vehicle = seekingVehicle.GetProperty("details");
        Assert.Equal("midibus", vehicle.GetProperty("vehicle").GetProperty("type").GetString());
        Assert.Equal(27, vehicle.GetProperty("vehicle").GetProperty("capacity").GetInt32());
        Assert.Equal(2019, vehicle.GetProperty("vehicle").GetProperty("modelYear").GetInt32());
        Assert.Equal("threeToFive", vehicle.GetProperty("experience").GetString());

        var license = seekingDriver.GetProperty("details");
        Assert.Equal(["b", "d"], license.GetProperty("licenseClasses").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.True(license.GetProperty("hasSrc").GetBoolean());
        Assert.True(license.GetProperty("hasPsychotechnic").GetBoolean());
        Assert.Equal("fivePlus", license.GetProperty("experience").GetString());
    }

    [Fact]
    public async Task Contact_permissions_default_to_closed_and_salary_may_be_missing()
    {
        var company = await factory.CompanyAsync();
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        body.Remove("contact");
        body["salary"] = null;

        var listing = await company.Client.CreateOkAsync(body);

        Assert.False(listing.GetProperty("contact").GetProperty("allowCall").GetBoolean());
        Assert.False(listing.GetProperty("contact").GetProperty("allowWhatsApp").GetBoolean());
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("salary").ValueKind);
        Assert.Equal(JsonValueKind.Null, listing.GetProperty("destination").ValueKind);
    }

    [Fact]
    public async Task A_salary_with_both_values_empty_is_stored_as_no_salary()
    {
        var company = await factory.CompanyAsync();
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        body["salary"] = new { min = (int?)null, max = (int?)null };

        var listing = await company.Client.CreateOkAsync(body);

        Assert.Equal(JsonValueKind.Null, listing.GetProperty("salary").ValueKind);
    }

    [Fact]
    public async Task Unknown_body_fields_are_ignored()
    {
        var company = await factory.CompanyAsync();
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        body["somethingElse"] = new { a = 1 };

        using var response = await company.Client.CreateAsync(body);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Driver_wanted_may_have_no_work_days_but_the_others_need_one()
    {
        var company = await factory.CompanyAsync();
        var hostess = ListingTestSupport.Request(ListingType.HostessWanted);
        hostess["workDays"] = Array.Empty<string>();
        var driver = ListingTestSupport.Request(ListingType.DriverWanted);
        driver["workDays"] = Array.Empty<string>();

        using var rejected = await company.Client.CreateAsync(hostess);
        using var accepted = await company.Client.CreateAsync(driver);

        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal(HttpStatusCode.Created, accepted.StatusCode);
    }

    [Fact]
    public async Task Overnight_hours_are_allowed()
    {
        var company = await factory.CompanyAsync();
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        body["startTime"] = "22:00";
        body["endTime"] = "06:00";

        var listing = await company.Client.CreateOkAsync(body);

        Assert.Equal("22:00", listing.GetProperty("startTime").GetString());
        Assert.Equal("06:00", listing.GetProperty("endTime").GetString());
    }

    [Fact]
    public async Task A_missing_or_malformed_body_is_400_with_the_error_shape()
    {
        var company = await factory.CompanyAsync();

        using var empty = await company.Client.SendRawJsonAsync(HttpMethod.Post, "/api/listings", "{}");
        using var broken = await company.Client.SendRawJsonAsync(HttpMethod.Post, "/api/listings", "{\"title\":");
        using var numberEnum = await company.Client.SendRawJsonAsync(HttpMethod.Post, "/api/listings",
            """{"title":"x","details":{"type":0}}""");

        foreach (var response in new[] { empty, broken, numberEnum })
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.ReadErrorAsync();
            Assert.Equal(ErrorCodes.ValidationError, error.Code);
            Assert.False(string.IsNullOrWhiteSpace(error.Message));
        }
    }

    public static TheoryData<string, Action<Dictionary<string, object?>>> InvalidBodies => new()
    {
        { "başlık yok", b => b["title"] = null },
        { "başlık boş", b => b["title"] = "   " },
        { "başlık çok uzun", b => b["title"] = new string('a', 101) },
        { "başlıkta telefon", b => b["title"] = "Şoför 0532 123 45 67" },
        { "açıklamada telefon", b => b["description"] = "beni arayın 05321234567" },
        { "güzergâh notunda telefon", b => b["routeNote"] = "532 123 45 67" },
        { "açıklama çok uzun", b => b["description"] = new string('a', 1001) },
        { "güzergâh notu çok uzun", b => b["routeNote"] = new string('a', 121) },
        { "sıfır genişlikli karakter", b => b["title"] = "Şoför​ aranıyor" },
        { "kontrol karakteri", b => b["title"] = "Şoför\u0007 aranıyor" },
        { "alan yok", b => b["area"] = null },
        { "bilinmeyen il", b => b["area"] = new { province = "Atlantis", districts = Array.Empty<string>() } },
        { "ile ait olmayan ilçe", b => b["area"] = new { province = "İstanbul", districts = new[] { "Çankaya" } } },
        { "il küçük harfle", b => b["area"] = new { province = "istanbul", districts = Array.Empty<string>() } },
        { "saat yok", b => b["startTime"] = null },
        { "başlangıç ve bitiş aynı", b => b["endTime"] = "07:00" },
        { "ücret min büyük", b => b["salary"] = new { min = 50000, max = 40000 } },
        { "ücret sıfır", b => b["salary"] = new { min = 0, max = (int?)null } },
        { "ücret negatif", b => b["salary"] = new { min = (int?)null, max = -5 } },
        { "ücret çok yüksek", b => b["salary"] = new { min = 1, max = 1000001 } },
        { "tür yok", b => b["details"] = new { licenseClass = "d" } },
        { "ayrıntı yok", b => b["details"] = null },
        { "ehliyet yok", b => b["details"] = new { type = "driverWanted" } },
        { "ehliyet bilinmeyen", b => b["details"] = new { type = "driverWanted", licenseClass = "z" } },
        { "çalışma günü bilinmeyen", b => b["workDays"] = new[] { "someday" } },
    };

    [Theory]
    [MemberData(nameof(InvalidBodies))]
    public async Task Invalid_driver_wanted_bodies_are_400_and_nothing_is_saved(string name, Action<Dictionary<string, object?>> break_)
    {
        var company = await factory.CompanyAsync();
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        break_(body);

        using var response = await company.Client.CreateAsync(body);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{name}: {response.StatusCode}");
        var error = await response.ReadErrorAsync();
        Assert.Equal(ErrorCodes.ValidationError, error.Code);
        Assert.False(await factory.WithDbAsync(db => db.Listings.AnyAsync(l => l.OwnerId == company.UserId)), name);
    }

    public static TheoryData<string, ListingType, Action<Dictionary<string, object?>>> InvalidTypeSpecificBodies => new()
    {
        { "kapasite 0", ListingType.VehicleWanted, b => b["details"] = new { type = "vehicleWanted", vehicleType = "bus", passengerCapacity = 0 } },
        { "kapasite 101", ListingType.VehicleWanted, b => b["details"] = new { type = "vehicleWanted", vehicleType = "bus", passengerCapacity = 101 } },
        { "araç tipi yok", ListingType.VehicleWanted, b => b["details"] = new { type = "vehicleWanted", passengerCapacity = 10 } },
        { "varış yok", ListingType.VehicleWanted, b => b["destination"] = null },
        { "varış ilçesiz", ListingType.VehicleWanted, b => b["destination"] = new { province = "İstanbul", districts = Array.Empty<string>() } },
        { "çıkış ilçesiz", ListingType.VehicleWanted, b => b["area"] = new { province = "İstanbul", districts = Array.Empty<string>() } },
        { "başlangıç tarihi çok eski", ListingType.VehicleWanted, b => b["details"] = new { type = "vehicleWanted", vehicleType = "bus", passengerCapacity = 10, startDate = "2001-01-01" } },
        { "başlangıç tarihi çok ileri", ListingType.VehicleWanted, b => b["details"] = new { type = "vehicleWanted", vehicleType = "bus", passengerCapacity = 10, startDate = "2040-01-01" } },
        { "yalnızca araç arayanda varış olur", ListingType.DriverWanted, b => b["destination"] = new { province = "İstanbul", districts = new[] { "Sarıyer" } } },
        { "model yılı çok eski", ListingType.VehicleSeeking, b => b["details"] = new { type = "vehicleSeeking", vehicle = new { type = "bus", capacity = 20, modelYear = 1979 }, experience = "none" } },
        { "model yılı gelecek", ListingType.VehicleSeeking, b => b["details"] = new { type = "vehicleSeeking", vehicle = new { type = "bus", capacity = 20, modelYear = 2028 }, experience = "none" } },
        { "araç kapasitesi 0", ListingType.VehicleSeeking, b => b["details"] = new { type = "vehicleSeeking", vehicle = new { type = "bus", capacity = 0, modelYear = 2020 }, experience = "none" } },
        { "araç yok", ListingType.VehicleSeeking, b => b["details"] = new { type = "vehicleSeeking", experience = "none" } },
        { "deneyim yok (araç)", ListingType.VehicleSeeking, b => b["details"] = new { type = "vehicleSeeking", vehicle = new { type = "bus", capacity = 20, modelYear = 2020 } } },
        { "ehliyet sınıfı yok", ListingType.DriverSeeking, b => b["details"] = new { type = "driverSeeking", licenseClasses = Array.Empty<string>(), experience = "none" } },
        { "deneyim yok (şoför)", ListingType.DriverSeeking, b => b["details"] = new { type = "driverSeeking", licenseClasses = new[] { "d" } } },
        { "deneyim yok (hostes)", ListingType.HostessSeeking, b => b["details"] = new { type = "hostessSeeking" } },
        { "deneyim bilinmeyen", ListingType.HostessWanted, b => b["details"] = new { type = "hostessWanted", experience = "forever" } },
    };

    [Theory]
    [MemberData(nameof(InvalidTypeSpecificBodies))]
    public async Task Invalid_type_specific_bodies_are_400(string name, ListingType type, Action<Dictionary<string, object?>> break_)
    {
        var actor = await factory.ActorAsync(ListingTestSupport.RoleFor(type));
        var body = ListingTestSupport.Request(type);
        break_(body);

        using var response = await actor.Client.CreateAsync(body);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{name}: {response.StatusCode}");
        Assert.Equal(ErrorCodes.ValidationError, (await response.ReadErrorAsync()).Code);
        Assert.False(await factory.WithDbAsync(db => db.Listings.AnyAsync(l => l.OwnerId == actor.UserId)), name);
    }

    [Fact]
    public async Task Duplicate_districts_collapse_and_the_model_year_upper_bound_is_next_year()
    {
        var driver = await factory.ActorAsync(UserRole.Driver);
        var body = ListingTestSupport.Request(ListingType.VehicleSeeking);
        body["area"] = new { province = "İstanbul", districts = new[] { "Kadıköy", "Kadıköy", "Üsküdar" } };
        body["details"] = new { type = "vehicleSeeking", vehicle = new { type = "bus", capacity = 20, modelYear = 2027 }, experience = "none" };

        var listing = await driver.Client.CreateOkAsync(body);

        Assert.Equal(["Kadıköy", "Üsküdar"], listing.GetProperty("area").GetProperty("districts").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal(2027, listing.GetProperty("details").GetProperty("vehicle").GetProperty("modelYear").GetInt32());
    }

    [Fact]
    public async Task Writes_are_blocked_for_blocked_accounts()
    {
        var blocked = await factory.ActorAsync(UserRole.Company, status: UserStatus.Blocked);

        using var response = await blocked.Client.CreateAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        Assert.True(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden, response.StatusCode.ToString());
        Assert.False(await factory.WithDbAsync(db => db.Listings.AnyAsync(l => l.OwnerId == blocked.UserId)));
    }
}
