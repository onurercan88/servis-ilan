using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>GET/PUT/DELETE /api/users/me ve oturum kapatma.</summary>
public class AccountTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<(string Token, Guid UserId, string Phone, HttpClient Client)> NewAccount(Func<string, string, object> body)
    {
        var phone = TestData.NewPhone();
        var (token, account) = await factory.RegisterOkAsync(phone, body);
        var id = Guid.Parse(account.GetProperty("user").GetProperty("id").GetString()!);
        return (token, id, phone, factory.CreateClient().WithToken(token));
    }

    private string UploadPath(string url) => Path.Combine(factory.UploadsPath, AuthTestHelpers.FileNameOf(url));

    // ---- GET ----

    [Fact]
    public async Task Get_requires_a_valid_token()
    {
        using var none = await factory.CreateClient().GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal("unauthorized", (await none.ReadErrorAsync()).Code);

        using var junk = await factory.CreateClient().WithToken("sacma").GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, junk.StatusCode);
    }

    [Fact]
    public async Task Get_returns_the_same_account_as_login_for_each_role()
    {
        foreach (var body in new Func<string, string, object>[] { AuthTestHelpers.AsCompany, AuthTestHelpers.AsDriver, AuthTestHelpers.AsHostess })
        {
            var (token, account) = await factory.RegisterOkAsync(TestData.NewPhone(), body);
            using var response = await factory.CreateClient().WithToken(token).GetAsync("/api/users/me");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(account.GetRawText(), (await response.ReadElementAsync()).GetRawText());
        }
    }

    [Fact]
    public async Task A_blocked_user_with_a_still_valid_token_is_refused()
    {
        var (token, userId, _, client) = await NewAccount(AuthTestHelpers.AsCompany);
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Blocked)));

        using var response = await client.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.NotEmpty(token);
    }

    // ---- PUT ----

    [Fact]
    public async Task Put_returns_the_whole_updated_account_with_200_not_204()
    {
        var (_, _, phone, client) = await NewAccount(AuthTestHelpers.AsDriver);

        using var response = await client.PutJsonAsync("/api/users/me", new
        {
            user = new { fullName = "  Mehmet   Ali Kaya ", province = "İzmir", district = "Bornova", photoUrl = (string?)null },
            driver = new { vehicle = new { type = VehicleType.Bus, capacity = 45, modelYear = 2022 }, licenseClasses = new[] { LicenseClass.D, LicenseClass.E }, hasSrc = false, hasPsychotechnic = true, experience = Experience.FivePlus },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var account = await response.ReadElementAsync();
        var user = account.GetProperty("user");
        Assert.Equal("Mehmet Ali Kaya", user.GetProperty("fullName").GetString());
        Assert.Equal("İzmir", user.GetProperty("province").GetString());
        Assert.Equal("Bornova", user.GetProperty("district").GetString());
        Assert.Equal(phone, user.GetProperty("phone").GetString());
        var driver = account.GetProperty("driver");
        Assert.Equal("bus", driver.GetProperty("vehicle").GetProperty("type").GetString());
        Assert.Equal(["d", "e"], driver.GetProperty("licenseClasses").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.Equal("fivePlus", driver.GetProperty("experience").GetString());

        using var again = await client.GetAsync("/api/users/me");
        Assert.Equal(account.GetRawText(), (await again.ReadElementAsync()).GetRawText());
    }

    [Fact]
    public async Task Put_cannot_change_role_phone_id_created_date_or_staff_role()
    {
        var (_, userId, phone, client) = await NewAccount(AuthTestHelpers.AsCompany);
        var json = $$"""
            {"user":{"id":"{{Guid.NewGuid()}}","role":"driver","fullName":"Ahmet Yılmaz","phone":"5999999999","province":"İstanbul","district":"Kadıköy",
            "photoUrl":null,"createdAt":"2001-01-01T00:00:00Z","staffRole":"admin"},"company":{"id":"{{Guid.NewGuid()}}","name":"Yılmaz Turizm","contactName":"Başkası","province":"Ankara","district":"Çankaya","logoUrl":null},
            "driver":{"licenseClasses":["d"],"hasSrc":true,"hasPsychotechnic":true,"experience":"none"},"staffRole":"admin"}
            """;

        using var response = await client.SendRawJsonAsync(HttpMethod.Put, "/api/users/me", json);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var account = await response.ReadElementAsync();
        var user = account.GetProperty("user");
        Assert.Equal(userId.ToString(), user.GetProperty("id").GetString());
        Assert.Equal("company", user.GetProperty("role").GetString());
        Assert.Equal(phone, user.GetProperty("phone").GetString());
        Assert.Equal("none", user.GetProperty("staffRole").GetString());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("driver").ValueKind);
        // contactName sunucuda ad soyaddan türetilir; il/ilçe kullanıcıyla aynı kalır.
        var company = account.GetProperty("company");
        Assert.Equal("Ahmet Yılmaz", company.GetProperty("contactName").GetString());
        Assert.Equal("İstanbul", company.GetProperty("province").GetString());
        var stored = await factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == userId));
        Assert.Equal(new DateTimeOffset(2026, 12, 12, 9, 0, 0, TimeSpan.Zero), stored.CreatedAt);
    }

    [Fact]
    public async Task Company_update_rewrites_the_owner_name_on_its_own_listings_in_one_transaction_and_leaves_others_alone()
    {
        var (_, userId, _, client) = await NewAccount(AuthTestHelpers.AsCompany);
        var (otherId, _) = await factory.SeedUserAsync(UserRole.Company);
        var mine = TestData.NewListing(userId, "Yılmaz Turizm");
        var theirs = TestData.NewListing(otherId, "Yılmaz Turizm");
        await factory.WithDbAsync(async db => { db.Listings.AddRange(mine, theirs); await db.SaveChangesAsync(); });

        using var response = await client.PutJsonAsync("/api/users/me", new
        {
            user = new { fullName = "Ahmet Yılmaz", province = "İstanbul", district = "Kadıköy" },
            company = new { name = "Yeni Yılmaz Seyahat" },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var listings = await factory.WithDbAsync(db => db.Listings.AsNoTracking().Where(l => l.Id == mine.Id || l.Id == theirs.Id).ToDictionaryAsync(l => l.Id));
        Assert.Equal("Yeni Yılmaz Seyahat", listings[mine.Id].OwnerName);
        Assert.Equal("Yılmaz Turizm", listings[theirs.Id].OwnerName);
    }

    [Fact]
    public async Task Individual_update_rewrites_the_masked_owner_name()
    {
        var (_, userId, _, client) = await NewAccount(AuthTestHelpers.AsHostess);
        var listing = TestData.NewListing(userId, "Elif D.", ListingType.HostessSeeking);
        await factory.WithDbAsync(async db => { db.Listings.Add(listing); await db.SaveChangesAsync(); });

        using var response = await client.PutJsonAsync("/api/users/me", new
        {
            user = new { fullName = "Elif Yıldız", province = "İzmir", district = "Karşıyaka" },
            hostess = new { preferredArea = new { province = "İzmir", districts = new[] { "Karşıyaka" } }, experience = Experience.None, startTime = "08:00", endTime = "15:00" },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Elif Y.", await factory.WithDbAsync(db => db.Listings.Where(l => l.Id == listing.Id).Select(l => l.OwnerName).SingleAsync()));
    }

    [Fact]
    public async Task An_unchanged_photo_is_not_revalidated_after_the_public_base_address_changes()
    {
        var (_, userId, _, client) = await NewAccount((p, c) => AuthTestHelpers.DriverBody(p, c));
        var stored = $"http://eski-adres.example/uploads/{new string('a', 32)}.jpg";
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.PhotoUrl, stored)));

        using var response = await client.PutJsonAsync("/api/users/me", new
        {
            user = new { fullName = "Mehmet Yeni Kaya", province = "Ankara", district = "Çankaya", photoUrl = stored },
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(stored, (await response.ReadElementAsync()).GetProperty("user").GetProperty("photoUrl").GetString());
    }

    [Fact]
    public async Task Photo_change_rewrites_ownerImageUrl_on_listings_and_deletes_the_old_file()
    {
        var (_, userId, _, client) = await NewAccount((p, c) => AuthTestHelpers.DriverBody(p, c));
        var oldUrl = await client.UploadOkAsync(TestImages.Jpeg());
        var newUrl = await client.UploadOkAsync(TestImages.Png());
        var body = (string? photo) => new
        {
            user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = photo },
        };

        using var first = await client.PutJsonAsync("/api/users/me", body(oldUrl));
        Assert.Equal(oldUrl, (await first.ReadElementAsync()).GetProperty("user").GetProperty("photoUrl").GetString());
        var listing = TestData.NewListing(userId, "Mehmet K.", ListingType.DriverSeeking);
        listing.OwnerImageUrl = oldUrl;
        await factory.WithDbAsync(async db => { db.Listings.Add(listing); await db.SaveChangesAsync(); });
        Assert.True(File.Exists(UploadPath(oldUrl)));

        using var second = await client.PutJsonAsync("/api/users/me", body(newUrl));

        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(newUrl, await factory.WithDbAsync(db => db.Listings.Where(l => l.Id == listing.Id).Select(l => l.OwnerImageUrl).SingleAsync()));
        Assert.False(File.Exists(UploadPath(oldUrl)));
        Assert.Equal(0, await factory.WithDbAsync(db => db.UploadedFiles.CountAsync(f => f.FileName == AuthTestHelpers.FileNameOf(oldUrl))));
        Assert.True(File.Exists(UploadPath(newUrl)));
    }

    [Fact]
    public async Task Removing_the_photo_deletes_the_file_and_clears_it_everywhere()
    {
        var (_, userId, _, client) = await NewAccount(AuthTestHelpers.AsDriver);
        var url = await client.UploadOkAsync(TestImages.Jpeg());
        await (await client.PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = url } })).Content.ReadAsStringAsync();

        using var response = await client.PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = (string?)null } });

        Assert.Equal(JsonValueKind.Null, (await response.ReadElementAsync()).GetProperty("user").GetProperty("photoUrl").ValueKind);
        Assert.False(File.Exists(UploadPath(url)));
        Assert.Equal(userId, await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId).Select(u => u.Id).SingleAsync()));
    }

    [Fact]
    public async Task An_old_photo_still_used_by_a_listing_is_kept_on_disk()
    {
        var (_, userId, _, client) = await NewAccount(AuthTestHelpers.AsDriver);
        var url = await client.UploadOkAsync(TestImages.Jpeg());
        await client.PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = url } });
        // Aynı yükleme başka bir kullanıcının ilanında da görünüyor: kaldırınca dosya diskte KALMALI (başka yerde kullanım kuralı).
        var (strangerId, _) = await factory.SeedUserAsync();
        var shared = TestData.NewListing(strangerId, "Başka");
        shared.OwnerImageUrl = url;
        await factory.WithDbAsync(async db => { db.Listings.Add(shared); await db.SaveChangesAsync(); });

        await client.PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = (string?)null } });

        Assert.True(File.Exists(UploadPath(url)));
    }

    [Fact]
    public async Task Company_logo_travels_in_company_logoUrl_and_the_user_photoUrl_stays_null()
    {
        var (_, _, _, client) = await NewAccount(AuthTestHelpers.AsCompany);
        var url = await client.UploadOkAsync(TestImages.Png());

        using var response = await client.PutJsonAsync("/api/users/me", new
        {
            user = new { fullName = "Ahmet Yılmaz", province = "İstanbul", district = "Kadıköy", photoUrl = (string?)null },
            company = new { name = "Yılmaz Turizm", logoUrl = url },
        });

        var account = await response.ReadElementAsync();
        Assert.Equal(url, account.GetProperty("company").GetProperty("logoUrl").GetString());
        Assert.Equal(JsonValueKind.Null, account.GetProperty("user").GetProperty("photoUrl").ValueKind);
    }

    [Fact]
    public async Task Sections_left_out_keep_their_data_and_an_explicit_null_vehicle_removes_the_vehicle()
    {
        var (_, _, _, client) = await NewAccount(AuthTestHelpers.AsDriver);

        using var onlyUser = await client.PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya" } });
        var kept = (await onlyUser.ReadElementAsync()).GetProperty("driver");
        Assert.Equal(16, kept.GetProperty("vehicle").GetProperty("capacity").GetInt32());
        Assert.Equal(2, kept.GetProperty("licenseClasses").GetArrayLength());

        using var removed = await client.PutJsonAsync("/api/users/me", new
        {
            user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya" },
            driver = new { vehicle = (object?)null, licenseClasses = new[] { LicenseClass.B }, hasSrc = false, hasPsychotechnic = false, experience = Experience.None },
        });
        var driver = (await removed.ReadElementAsync()).GetProperty("driver");
        Assert.Equal(JsonValueKind.Null, driver.GetProperty("vehicle").ValueKind);
        Assert.Equal(1, driver.GetProperty("licenseClasses").GetArrayLength());
    }

    public static TheoryData<string, object> InvalidUpdates => new()
    {
        { "boş ad", new { user = new { fullName = "  ", province = "Ankara", district = "Çankaya" } } },
        { "telefonlu ad", new { user = new { fullName = "Mehmet 05321112233", province = "Ankara", district = "Çankaya" } } },
        { "ile ait olmayan ilçe", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Kadıköy" } } },
        { "gövde boş", new { } },
        { "kapasite 500", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya" }, driver = new { vehicle = new { type = VehicleType.Bus, capacity = 500, modelYear = 2020 }, licenseClasses = new[] { LicenseClass.D }, hasSrc = true, hasPsychotechnic = true, experience = Experience.None } } },
        { "ehliyetsiz", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya" }, driver = new { licenseClasses = Array.Empty<LicenseClass>(), hasSrc = true, hasPsychotechnic = true, experience = Experience.None } } },
        { "yabancı görsel", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = "https://baska.example/a.jpg" } } },
    };

    [Theory]
    [MemberData(nameof(InvalidUpdates))]
    public async Task Invalid_updates_are_400_and_change_nothing(string reason, object body)
    {
        var (_, userId, _, client) = await NewAccount(AuthTestHelpers.AsDriver);
        var before = await client.GetStringAsync("/api/users/me");

        using var response = await client.PutJsonAsync("/api/users/me", body);

        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, reason);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
        Assert.Equal(before, await client.GetStringAsync("/api/users/me"));
        Assert.NotEqual(Guid.Empty, userId);
    }

    [Fact]
    public async Task Put_requires_a_token()
    {
        using var response = await factory.CreateClient().PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya" } });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- DELETE (KVKK) ----

    [Fact]
    public async Task Delete_removes_all_personal_data_files_and_listings_and_frees_the_phone()
    {
        var (token, userId, phone, client) = await NewAccount(AuthTestHelpers.AsDriver);
        var (otherId, _) = await factory.SeedUserAsync(UserRole.Company, fullName: "Başka Kişi");
        var photo = await client.UploadOkAsync(TestImages.Jpeg());
        await client.PutJsonAsync("/api/users/me", new { user = new { fullName = "Mehmet Kaya", province = "Ankara", district = "Çankaya", photoUrl = photo } });
        var unattached = await client.UploadOkAsync(TestImages.Png());

        var mine = TestData.NewListing(userId, "Mehmet K.", ListingType.DriverSeeking);
        var theirs = TestData.NewListing(otherId, "Başka Firma");
        await factory.WithDbAsync(async db =>
        {
            db.Listings.AddRange(mine, theirs);
            await db.SaveChangesAsync();
            db.Favorites.Add(new Favorite { UserId = userId, ListingId = theirs.Id, CreatedAt = factory.Clock.GetUtcNow() });
            db.Favorites.Add(new Favorite { UserId = otherId, ListingId = mine.Id, CreatedAt = factory.Clock.GetUtcNow() });
            db.Notifications.Add(new Notification { UserId = userId, Type = NotificationType.NewListing, Title = "Yeni ilan", Body = "Kadıköy", CreatedAt = factory.Clock.GetUtcNow() });
            db.ListingReports.Add(new ListingReport { ListingId = theirs.Id, ReporterId = userId, Reason = ReportReason.Spam, Note = "Mehmet'in şikâyeti", CreatedAt = factory.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        });
        await factory.AddTokenAsync(userId);

        using var response = await client.DeleteAsync("/api/users/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        await factory.WithDbAsync(async db =>
        {
            Assert.Equal(0, await db.Listings.CountAsync(l => l.OwnerId == userId));
            Assert.True(await db.Listings.AnyAsync(l => l.Id == theirs.Id));
            Assert.Equal(0, await db.Favorites.CountAsync(f => f.UserId == userId || f.ListingId == mine.Id));
            Assert.Equal(0, await db.Notifications.CountAsync(n => n.UserId == userId));
            Assert.Equal(0, await db.AuthTokens.CountAsync(t => t.UserId == userId));
            Assert.Equal(0, await db.UploadedFiles.CountAsync(f => f.OwnerId == userId));
            Assert.Equal(0, await db.Vehicles.CountAsync(v => v.UserId == userId));
            Assert.Equal(0, await db.DriverProfiles.CountAsync(d => d.UserId == userId));
            Assert.Equal(0, await db.OtpChallenges.CountAsync(c => c.Phone == phone));
            // Şikâyet kaydı kalır ama şikâyetçi kimliği bağlantısızdır.
            Assert.Null((await db.ListingReports.AsNoTracking().SingleAsync(r => r.ListingId == theirs.Id)).ReporterId);

            var tombstone = await db.Users.AsNoTracking().SingleAsync(u => u.Id == userId);
            Assert.Equal(UserStatus.Deleted, tombstone.Status);
            Assert.Equal("", tombstone.Phone);
            Assert.Equal("", tombstone.FullName);
            Assert.Equal("", tombstone.Province);
            Assert.Null(tombstone.PhotoUrl);
            Assert.Null(tombstone.PrivacyConsentAt);
            Assert.NotNull(tombstone.DeletedAt);
        });
        Assert.False(File.Exists(UploadPath(photo)));
        Assert.False(File.Exists(UploadPath(unattached)));

        // Eski anahtar artık geçersiz.
        using var afterwards = await factory.CreateClient().WithToken(token).GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, afterwards.StatusCode);

        // Aynı numarayla yeniden üye olunabilir.
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsHostess);
    }

    [Fact]
    public async Task Delete_writes_an_audit_record_without_any_personal_data()
    {
        var (_, userId, phone, client) = await NewAccount(AuthTestHelpers.AsDriver);

        using var response = await client.DeleteAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var audit = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "user.delete" && a.TargetId == userId.ToString()));
        Assert.Equal(userId, audit.ActorId);
        Assert.Equal("user", audit.TargetType);
        var text = (audit.Detail ?? "") + audit.Action + audit.TargetType + audit.TargetId;
        Assert.DoesNotContain(phone, text);
        Assert.DoesNotContain("Mehmet", text);
    }

    [Fact]
    public async Task Delete_twice_is_401_the_second_time_and_a_deleted_user_cannot_log_in_again_without_registering()
    {
        var (_, _, phone, client) = await NewAccount(AuthTestHelpers.AsHostess);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/api/users/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync("/api/users/me")).StatusCode);

        var anon = factory.CreateClient();
        var code = await factory.RequestCodeAsync(anon, phone);
        using var login = await anon.PostJsonAsync("/api/auth/login", new { phone, code });
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        Assert.Equal("not_found", (await login.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Delete_requires_a_token()
    {
        using var response = await factory.CreateClient().DeleteAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Çıkış ----

    [Fact]
    public async Task Logout_revokes_only_the_current_token()
    {
        var (token, userId, _, client) = await NewAccount(AuthTestHelpers.AsCompany);
        var other = await factory.AddTokenAsync(userId);

        using var response = await client.PostAsync("/api/auth/logout", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var after = await factory.CreateClient().WithToken(token).GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, after.StatusCode);
        using var stillValid = await factory.CreateClient().WithToken(other).GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.OK, stillValid.StatusCode);
    }

    [Fact]
    public async Task Logout_needs_a_valid_token_and_a_second_logout_with_the_revoked_token_is_401()
    {
        var (_, _, _, client) = await NewAccount(AuthTestHelpers.AsCompany);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await factory.CreateClient().WithToken("sacma").PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/api/auth/logout", null)).StatusCode);
    }

    [Fact]
    public async Task Token_lifetime_follows_the_clock()
    {
        var (_, userId, _, _) = await NewAccount(AuthTestHelpers.AsCompany);
        var token = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(1));
        var client = factory.CreateClient().WithToken(token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/users/me")).StatusCode);

        factory.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/users/me")).StatusCode);
        factory.Clock.Advance(-TimeSpan.FromDays(2));
    }
}
