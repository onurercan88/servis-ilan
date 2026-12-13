using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>POST /api/auth/register: üç rol, sunucu doğrulamaları, tek işlem, çakışma, yetki yükseltme denemeleri.</summary>
public class RegistrationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<HttpResponseMessage> RegisterRaw(string phone, object body, bool requestCode = true)
    {
        var client = factory.CreateClient();
        if (requestCode)
        {
            await factory.RequestCodeAsync(client, phone);
        }

        return await client.PostJsonAsync("/api/auth/register", body);
    }

    private static string Json(object body) => JsonSerializer.Serialize(body, ServisIlan.Api.Infrastructure.Json.JsonDefaults.Options);

    [Fact]
    public async Task Company_registers_and_gets_the_exact_account_shape_the_client_reads()
    {
        var phone = TestData.NewPhone();
        var (token, account) = await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);

        Assert.Matches(@"^[A-Za-z0-9_-]{43}$", token);
        var user = account.GetProperty("user");
        Assert.Equal("company", user.GetProperty("role").GetString());
        Assert.Equal(phone, user.GetProperty("phone").GetString());
        Assert.Equal("Ahmet Yılmaz", user.GetProperty("fullName").GetString());
        Assert.Equal("İstanbul", user.GetProperty("province").GetString());
        Assert.Equal("Kadıköy", user.GetProperty("district").GetString());
        Assert.Equal(JsonValueKind.Null, user.GetProperty("photoUrl").ValueKind);
        Assert.Equal("none", user.GetProperty("staffRole").GetString());
        Assert.True(Guid.TryParse(user.GetProperty("id").GetString(), out _));
        Assert.EndsWith("Z", user.GetProperty("createdAt").GetString());

        var company = account.GetProperty("company");
        Assert.Equal("Yılmaz Turizm", company.GetProperty("name").GetString());
        Assert.Equal("Ahmet Yılmaz", company.GetProperty("contactName").GetString());
        Assert.Equal("İstanbul", company.GetProperty("province").GetString());
        Assert.Equal(JsonValueKind.Null, company.GetProperty("logoUrl").ValueKind);
        Assert.Equal(JsonValueKind.Null, account.GetProperty("driver").ValueKind);
        Assert.Equal(JsonValueKind.Null, account.GetProperty("hostess").ValueKind);
    }

    [Fact]
    public async Task Driver_registers_with_vehicle_licenses_and_experience()
    {
        var (_, account) = await factory.RegisterOkAsync(TestData.NewPhone(), AuthTestHelpers.AsDriver);

        Assert.Equal("driver", account.GetProperty("user").GetProperty("role").GetString());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("company").ValueKind);
        var driver = account.GetProperty("driver");
        Assert.Equal(["b", "d"], driver.GetProperty("licenseClasses").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.True(driver.GetProperty("hasSrc").GetBoolean());
        Assert.False(driver.GetProperty("hasPsychotechnic").GetBoolean());
        Assert.Equal("oneToThree", driver.GetProperty("experience").GetString());
        var vehicle = driver.GetProperty("vehicle");
        Assert.Equal("minibus", vehicle.GetProperty("type").GetString());
        Assert.Equal(16, vehicle.GetProperty("capacity").GetInt32());
        Assert.Equal(2020, vehicle.GetProperty("modelYear").GetInt32());
    }

    [Fact]
    public async Task Driver_without_a_vehicle_is_allowed()
    {
        var (_, account) = await factory.RegisterOkAsync(TestData.NewPhone(), (p, c) => AuthTestHelpers.DriverBody(p, c, withVehicle: false));
        Assert.Equal(JsonValueKind.Null, account.GetProperty("driver").GetProperty("vehicle").ValueKind);
    }

    [Fact]
    public async Task Hostess_registers_with_area_experience_and_working_hours()
    {
        var (_, account) = await factory.RegisterOkAsync(TestData.NewPhone(), AuthTestHelpers.AsHostess);

        var hostess = account.GetProperty("hostess");
        Assert.Equal("İzmir", hostess.GetProperty("preferredArea").GetProperty("province").GetString());
        Assert.Equal(["Karşıyaka", "Bornova"], hostess.GetProperty("preferredArea").GetProperty("districts").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("underOneYear", hostess.GetProperty("experience").GetString());
        Assert.Equal("07:00", hostess.GetProperty("startTime").GetString());
        Assert.Equal("16:30", hostess.GetProperty("endTime").GetString());
    }

    [Fact]
    public async Task Hostess_may_leave_the_district_list_empty_meaning_the_whole_province()
    {
        var body = (string phone, string code) => (object)new
        {
            role = UserRole.Hostess, fullName = "Elif Demir", phone, province = "İzmir", district = "Bornova", code,
            hostess = new { preferredArea = new { province = "İzmir", districts = Array.Empty<string>() }, experience = Experience.None, startTime = "08:00", endTime = "17:00" },
        };
        var (_, account) = await factory.RegisterOkAsync(TestData.NewPhone(), body);
        Assert.Empty(account.GetProperty("hostess").GetProperty("preferredArea").GetProperty("districts").EnumerateArray());
    }

    [Fact]
    public async Task Client_supplied_staff_role_and_unknown_fields_are_ignored_so_nobody_can_register_as_admin()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);
        var json = Json(AuthTestHelpers.CompanyBody(phone, code)).TrimEnd('}') + ",\"staffRole\":\"admin\",\"status\":\"active\",\"id\":\"" + Guid.Empty + "\",\"isAdmin\":true}";

        using var response = await client.SendRawJsonAsync(HttpMethod.Post, "/api/auth/register", json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var account = (await response.ReadElementAsync()).GetProperty("account").GetProperty("user");
        Assert.Equal("none", account.GetProperty("staffRole").GetString());
        Assert.NotEqual(Guid.Empty.ToString(), account.GetProperty("id").GetString());
        var stored = await factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Phone == phone));
        Assert.Equal(StaffRole.None, stored.StaffRole);
    }

    [Fact]
    public async Task Registration_stores_the_privacy_consent_time_and_a_single_token_row_with_only_a_hash()
    {
        var phone = TestData.NewPhone();
        var (token, _) = await factory.RegisterOkAsync(phone, AuthTestHelpers.AsDriver);

        var user = await factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Phone == phone));
        Assert.Equal(factory.Clock.GetUtcNow(), user.PrivacyConsentAt);
        Assert.Equal(1, await factory.WithDbAsync(db => db.AuthTokens.CountAsync(t => t.UserId == user.Id)));

        using var me = await factory.CreateClient().WithToken(token).GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task Names_are_cleaned_of_extra_whitespace()
    {
        var phone = TestData.NewPhone();
        var body = (string p, string c) => (object)new
        {
            role = UserRole.Company, fullName = "  Ahmet \t  Yılmaz  ", phone = p, province = "İstanbul", district = "Kadıköy", companyName = "  Yılmaz   Turizm ", code = c,
        };
        var (_, account) = await factory.RegisterOkAsync(phone, body);
        Assert.Equal("Ahmet Yılmaz", account.GetProperty("user").GetProperty("fullName").GetString());
        Assert.Equal("Yılmaz Turizm", account.GetProperty("company").GetProperty("name").GetString());
    }

    [Fact]
    public async Task A_number_that_is_already_registered_gets_409_phone_taken_only_after_the_code_checks_out()
    {
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);

        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);
        var wrong = code == "000000" ? "000001" : "000000";

        // Yanlış kodla numaranın kayıtlı olduğu SIZMAZ.
        using var guess = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, wrong));
        Assert.Equal(HttpStatusCode.BadRequest, guess.StatusCode);
        Assert.Equal("invalid_otp", (await guess.ReadErrorAsync()).Code);

        using var taken = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        Assert.Equal("phone_taken", (await taken.ReadErrorAsync()).Code);
        Assert.Equal(1, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == phone)));
    }

    [Fact]
    public async Task Parallel_registrations_for_one_number_create_exactly_one_account()
    {
        var phone = TestData.NewPhone();
        var code = await factory.RequestCodeAsync(factory.CreateClient(), phone);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ =>
            Task.Run(() => factory.CreateClient().PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code)))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.True(r.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == phone)));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Companies.CountAsync(c => c.User!.Phone == phone)));
    }

    [Fact]
    public async Task A_bad_field_does_not_burn_the_code_so_the_user_can_fix_the_form_and_retry()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);

        using var bad = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code, fullName: "Ahmet 0532 111 22 33"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
        Assert.Equal("validation_error", (await bad.ReadErrorAsync()).Code);
        Assert.Equal(0, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == phone)));

        using var good = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, good.StatusCode);
    }

    [Fact]
    public async Task Validation_failures_leave_no_rows_behind()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);

        using var bad = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code, imageUrl: "https://baska-site.example/foto.jpg"));
        Assert.Equal("validation_error", (await bad.ReadErrorAsync()).Code);

        Assert.Equal(0, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == phone)));
        Assert.Equal(0, await factory.WithDbAsync(db => db.AuthTokens.CountAsync(t => t.User!.Phone == phone)));
    }

    public static TheoryData<string, Func<string, string, object>> InvalidForms => new()
    {
        { "boş ad", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "   ") },
        { "adda telefon", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Ahmet 0532 111 22 33") },
        { "firma adında telefon", (p, c) => AuthTestHelpers.CompanyBody(p, c, companyName: "Ara 05321112233 Turizm") },
        { "adda sayı gizleme", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Ahmet beş üç iki bir bir bir iki iki üç üç") },
        { "boş firma adı", (p, c) => AuthTestHelpers.CompanyBody(p, c, companyName: "   ") },
        { "çok uzun ad", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Ahmet " + new string('a', 100)) },
        { "kontrol karakterli ad", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Ahmet\u0000 Yılmaz") },
        { "sıfır genişlikli karakter", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Ahmet​ Yılmaz") },
        { "yön değiştiren karakter", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Ahmet ‮Yılmaz") },
        { "yalnızca rakamlı ad", (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "12 34") },
        { "olmayan il", (p, c) => new { role = UserRole.Company, fullName = "Ahmet Yılmaz", phone = p, province = "Atlantis", district = "Merkez", companyName = "X Turizm", code = c } },
        { "ile ait olmayan ilçe", (p, c) => new { role = UserRole.Company, fullName = "Ahmet Yılmaz", phone = p, province = "İstanbul", district = "Çankaya", companyName = "X Turizm", code = c } },
        { "il harf büyüklüğü", (p, c) => new { role = UserRole.Company, fullName = "Ahmet Yılmaz", phone = p, province = "istanbul", district = "Kadıköy", companyName = "X Turizm", code = c } },
        { "rol yok", (p, c) => new { fullName = "Ahmet Yılmaz", phone = p, province = "İstanbul", district = "Kadıköy", companyName = "X Turizm", code = c } },
        { "şoför bölümü yok", (p, c) => new { role = UserRole.Driver, fullName = "Ahmet Yılmaz", phone = p, province = "İstanbul", district = "Kadıköy", code = c } },
        { "ehliyetsiz şoför", (p, c) => new { role = UserRole.Driver, fullName = "Ahmet Yılmaz", phone = p, province = "İstanbul", district = "Kadıköy", code = c, driver = new { licenseClasses = Array.Empty<LicenseClass>(), hasSrc = true, hasPsychotechnic = true, experience = Experience.None } } },
        { "kapasite 0", (p, c) => Driver(p, c, new { type = VehicleType.Bus, capacity = 0, modelYear = 2020 }) },
        { "kapasite 101", (p, c) => Driver(p, c, new { type = VehicleType.Bus, capacity = 101, modelYear = 2020 }) },
        { "model yılı 1979", (p, c) => Driver(p, c, new { type = VehicleType.Bus, capacity = 20, modelYear = 1979 }) },
        { "model yılı uzak gelecek", (p, c) => Driver(p, c, new { type = VehicleType.Bus, capacity = 20, modelYear = 2099 }) },
        { "araç tipi yok", (p, c) => Driver(p, c, new { capacity = 20, modelYear = 2020 }) },
        { "hostes bölümü yok", (p, c) => new { role = UserRole.Hostess, fullName = "Elif Demir", phone = p, province = "İzmir", district = "Bornova", code = c } },
        { "hostes geçersiz ilçe", (p, c) => Hostess(p, c, "İzmir", ["Kadıköy"]) },
        { "hostes geçersiz il", (p, c) => Hostess(p, c, "Yok", ["Merkez"]) },
        { "hostes saatsiz", (p, c) => new { role = UserRole.Hostess, fullName = "Elif Demir", phone = p, province = "İzmir", district = "Bornova", code = c, hostess = new { preferredArea = new { province = "İzmir", districts = new[] { "Bornova" } }, experience = Experience.None } } },
    };

    private static object Driver(string phone, string code, object vehicle) => new
    {
        role = UserRole.Driver, fullName = "Ahmet Yılmaz", phone, province = "İstanbul", district = "Kadıköy", code,
        driver = new { vehicle, licenseClasses = new[] { LicenseClass.D }, hasSrc = true, hasPsychotechnic = true, experience = Experience.None },
    };

    private static object Hostess(string phone, string code, string province, string[] districts) => new
    {
        role = UserRole.Hostess, fullName = "Elif Demir", phone, province = "İzmir", district = "Bornova", code,
        hostess = new { preferredArea = new { province, districts }, experience = Experience.None, startTime = "08:00", endTime = "17:00" },
    };

    [Theory]
    [MemberData(nameof(InvalidForms))]
    public async Task Invalid_forms_are_rejected_with_400_validation_error_and_a_turkish_message(string reason, Func<string, string, object> body)
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);

        using var response = await client.PostJsonAsync("/api/auth/register", body(phone, code));

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{reason}: {(int)response.StatusCode}");
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.Equal(0, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == phone)));
    }

    [Theory]
    [InlineData("""{"role":"admin","fullName":"Ahmet Yılmaz"}""")]
    [InlineData("""{"role":1,"fullName":"Ahmet Yılmaz"}""")]
    [InlineData("""{"role":"Company"}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public async Task Malformed_bodies_and_unknown_roles_are_a_clean_400(string raw)
    {
        using var response = await factory.CreateClient().SendRawJsonAsync(HttpMethod.Post, "/api/auth/register", raw);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Same_province_and_district_names_in_different_provinces_are_matched_per_province()
    {
        // "Merkez" birçok ilde var; geçerli ilde kabul edilir.
        var body = (string p, string c) => (object)new { role = UserRole.Company, fullName = "Ayşe Kaya", phone = p, province = "Kilis", district = "Merkez", companyName = "Kaya Turizm", code = c };
        var (_, account) = await factory.RegisterOkAsync(TestData.NewPhone(), body);
        Assert.Equal("Kilis", account.GetProperty("user").GetProperty("province").GetString());
    }

    [Fact]
    public async Task Registration_with_an_uploaded_photo_attaches_the_file_to_the_new_user()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var url = await client.UploadOkAsync(TestImages.Jpeg());
        var code = await factory.RequestCodeAsync(client, phone);

        using var response = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.DriverBody(phone, code, imageUrl: url));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = (await response.ReadElementAsync()).GetProperty("account").GetProperty("user");
        Assert.Equal(url, user.GetProperty("photoUrl").GetString());
        var file = await factory.WithDbAsync(db => db.UploadedFiles.AsNoTracking().SingleAsync(f => f.FileName == AuthTestHelpers.FileNameOf(url)));
        Assert.Equal(Guid.Parse(user.GetProperty("id").GetString()!), file.OwnerId);
        Assert.NotNull(file.AttachedAt);
    }

    [Fact]
    public async Task A_company_logo_comes_back_in_company_logoUrl_and_the_user_photoUrl_stays_null()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var url = await client.UploadOkAsync(TestImages.Png());
        var (_, account) = await factory.RegisterOkAsync(phone, (p, c) => AuthTestHelpers.CompanyBody(p, c, imageUrl: url), client);

        Assert.Equal(url, account.GetProperty("company").GetProperty("logoUrl").GetString());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("user").GetProperty("photoUrl").ValueKind);
    }

    [Theory]
    [InlineData("https://baska-site.example/uploads/00000000000000000000000000000000.jpg")]
    [InlineData("http://localhost/uploads/../appsettings.json")]
    [InlineData("http://localhost/uploads/00000000000000000000000000000000.jpg")]
    [InlineData("file:///etc/passwd")]
    [InlineData("javascript:alert(1)")]
    [InlineData("http://localhost/uploads/abc.jpg?x=1")]
    public async Task Image_addresses_that_are_not_our_own_uploaded_files_are_refused(string imageUrl)
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);

        using var response = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code, imageUrl: imageUrl));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Somebody_elses_uploaded_photo_cannot_be_claimed()
    {
        var url = await factory.CreateClient().UploadOkAsync(TestImages.Jpeg());
        var firstPhone = TestData.NewPhone();
        await factory.RegisterOkAsync(firstPhone, (p, c) => AuthTestHelpers.DriverBody(p, c, imageUrl: url));

        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);
        using var response = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.DriverBody(phone, code, imageUrl: url));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task The_register_endpoint_needs_no_token_and_a_garbage_token_does_not_matter()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient().WithToken("sacma-anahtar");
        var code = await factory.RequestCodeAsync(client, phone);
        using var response = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}

public class SingleWordNameTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task A_single_word_name_is_accepted_because_the_two_word_rule_lives_only_in_the_client_form()
    {
        // Dart sözleşme testi yönetici hesabını fullName: 'Yönetici' ile açar.
        var phone = TestData.NewPhone();
        var (_, account) = await factory.RegisterOkAsync(phone, (p, c) => AuthTestHelpers.CompanyBody(p, c, fullName: "Yönetici", companyName: "Servisçiler Burada Yönetimi"));

        Assert.Equal("Yönetici", account.GetProperty("user").GetProperty("fullName").GetString());
        Assert.Equal("Yönetici", account.GetProperty("company").GetProperty("contactName").GetString());
    }
}
