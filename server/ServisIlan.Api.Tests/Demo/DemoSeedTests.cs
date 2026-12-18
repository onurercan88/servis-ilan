using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Demo;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Demo;

/// <summary>Demo veri açık (Seed:Demo=true) ve sabit kod 123456: Flutter sözleşme testinin ve uygulamanın karşılaştığı ortam. İlan sınırları kapalı.</summary>
public class DemoApiFactory : ListingsApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Seed:Demo"] = "true";
        settings["Auth:FixedOtpCode"] = "123456";
    }
}

internal static class DemoTestSupport
{
    /// <summary>Gerçek akış: kod iste, sabit kodla giriş yap. Yanıtın token ve account alanlarını döndürür.</summary>
    public static async Task<(string Token, JsonElement Account)> DemoLoginAsync(this ApiFactory factory, string phone, string ip)
    {
        var client = factory.ClientFrom(ip);
        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);
        using var login = await client.PostJsonAsync("/api/auth/login", new { phone, code = "123456" });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var body = await login.ReadElementAsync();
        return (body.GetProperty("token").GetString()!, body.GetProperty("account"));
    }

    public static async Task<DemoSeedResult> RunSeederAsync(this ApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
    }

    public static string RepoFile(params string[] parts)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "pubspec.yaml")))
        {
            directory = directory.Parent;
        }

        Assert.NotNull(directory);
        return Path.Combine([directory!.FullName, .. parts]);
    }
}

public class DemoSeedTests(DemoApiFactory factory) : IClassFixture<DemoApiFactory>
{
    private static readonly string[] AllPhones =
        ["5000000000", "5000000001", "5000000002", "5000000003", "5000000004", "5000000011", "5000000012", "5000000013", "5000000021", "5000000022", "5000000023", "5000000031"];

    [Theory]
    [InlineData("5000000001", "company", "none", "Yıldız Turizm Taşımacılık")]
    [InlineData("5000000002", "driver", "none", null)]
    [InlineData("5000000003", "hostess", "none", null)]
    [InlineData("5000000000", "company", "admin", "Servisçiler Burada Yönetimi")]
    [InlineData("5000000004", "hostess", "moderator", null)]
    public async Task Demo_phones_log_in_with_the_fixed_code_and_have_the_mock_roles(string phone, string role, string staffRole, string? companyName)
    {
        var (token, account) = await factory.DemoLoginAsync(phone, ip: "10.20.0." + phone[^1]);

        Assert.False(string.IsNullOrEmpty(token));
        var user = account.GetProperty("user");
        Assert.Equal(role, user.GetProperty("role").GetString());
        Assert.Equal(staffRole, user.GetProperty("staffRole").GetString());
        Assert.Equal(phone, user.GetProperty("phone").GetString());
        if (companyName is not null)
        {
            Assert.Equal(companyName, account.GetProperty("company").GetProperty("name").GetString());
        }
    }

    [Fact]
    public async Task Public_list_shows_exactly_the_active_approved_demo_listings()
    {
        var anonymous = factory.Anonymous("10.20.1.1");
        var all = await anonymous.GetOkAsync("/api/listings?limit=100");
        var titles = all.EnumerateArray().Select(l => l.GetProperty("title").GetString()!).ToList();

        // 16 onaylı temel ilan; "Anaokulu servisi için hostes" (20 gün) ve "Hafta sonu transfer" (18 gün) 14 günlük süreyi aşmıştır.
        Assert.Equal(14, titles.Count);
        Assert.DoesNotContain("Anaokulu servisi için hostes aranıyor", titles);
        Assert.DoesNotContain("Hafta sonu transfer işlerinde şoförlük", titles);
        // Onay bekleyen ve reddedilen ilanlar herkese açık listede yoktur.
        Assert.DoesNotContain("Kadıköy – Kozyatağı personel servisi için minibüs aranıyor", titles);
        Assert.DoesNotContain("16 kişilik aracımla fabrika servisi yapılır", titles);

        var featured = await anonymous.GetOkAsync("/api/listings?featured=true&limit=100");
        Assert.Equal(4, featured.GetArrayLength());

        // En yeni yayınlanan önce.
        var published = all.EnumerateArray().Select(l => l.GetProperty("publishedAt").GetDateTimeOffset()).ToList();
        Assert.Equal(published.OrderByDescending(p => p), published);
        // l-1 ve l-9 bugün yayınlandı; en yenisi bunlardan biridir.
        Assert.Contains(titles[0], new[] { "Ataşehir – Maslak personel servisi için minibüs aranıyor", "Okul servisi rehber personeli (hostes)" });
    }

    [Fact]
    public async Task Owner_names_follow_the_public_name_rule()
    {
        var anonymous = factory.Anonymous("10.20.1.2");
        var all = await anonymous.GetOkAsync("/api/listings?limit=100");
        var owners = all.EnumerateArray().Select(l => l.GetProperty("ownerName").GetString()!).ToHashSet();

        Assert.Contains("Yıldız Turizm Taşımacılık", owners);   // firma adı
        Assert.Contains("Ahmet K.", owners);                    // bireysel: soyadı kısaltılır
        Assert.Contains("Elif D.", owners);
        Assert.DoesNotContain("Ahmet Kaya", owners);
    }

    [Fact]
    public async Task Admin_queue_has_the_three_pending_listings_oldest_first()
    {
        var (token, _) = await factory.DemoLoginAsync("5000000000", ip: "10.20.2.1");
        var client = factory.ClientFrom("10.20.2.1").WithToken(token);

        var pending = await client.GetOkAsync("/api/moderation/listings?status=pending");
        var titles = pending.EnumerateArray().Select(l => l.GetProperty("title").GetString()!).ToArray();
        Assert.Equal(
            [
                "Kadıköy – Kozyatağı personel servisi için minibüs aranıyor",
                "Çankaya bölgesinde okul servisi hostesliği yaparım",
                "27 kişilik midibüsle öğrenci servisi yapılır",
            ],
            titles);
        Assert.All(pending.EnumerateArray(), l => Assert.Equal("pending", l.GetProperty("moderation").GetString()));

        var count = await client.GetOkAsync("/api/moderation/count");
        Assert.Equal(3, count.GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Driver_sees_the_rejected_listing_with_its_reason_and_the_rejection_notification()
    {
        var (token, _) = await factory.DemoLoginAsync("5000000002", ip: "10.20.3.1");
        var client = factory.ClientFrom("10.20.3.1").WithToken(token);

        var mine = await client.GetOkAsync("/api/listings/mine");
        var rejected = mine.EnumerateArray().Single(l => l.GetProperty("moderation").GetString() == "rejected");
        Assert.Equal("16 kişilik aracımla fabrika servisi yapılır", rejected.GetProperty("title").GetString());
        Assert.Contains("ücret beklentisi", rejected.GetProperty("rejectionReason").GetString());
        Assert.Equal("Zeynep A.", rejected.GetProperty("reviewedByName").GetString());

        var notifications = await client.GetOkAsync("/api/notifications");
        var types = notifications.EnumerateArray().Select(n => n.GetProperty("type").GetString()).ToList();
        Assert.Contains("listingRejected", types);
        Assert.Contains("newListing", types);
        Assert.Contains("savedSearchMatch", types);
        var rejection = notifications.EnumerateArray().Single(n => n.GetProperty("type").GetString() == "listingRejected");
        Assert.Equal("İlanınız onaylanmadı", rejection.GetProperty("title").GetString());
        Assert.Contains("16 kişilik aracımla fabrika servisi yapılır", rejection.GetProperty("body").GetString());
        Assert.Equal(rejected.GetProperty("id").GetString(), rejection.GetProperty("listingId").GetString());

        var favorites = await client.GetOkAsync("/api/favorites/ids");
        Assert.Single(favorites.EnumerateArray());
    }

    [Fact]
    public async Task Admin_lists_the_demo_moderator()
    {
        var (token, _) = await factory.DemoLoginAsync("5000000000", ip: "10.20.4.1");
        var client = factory.ClientFrom("10.20.4.1").WithToken(token);

        var moderators = await client.GetOkAsync("/api/admin/moderators");
        var names = moderators.EnumerateArray().Select(m => m.GetProperty("fullName").GetString()).ToList();
        Assert.Contains("Zeynep Aksoy", names);
        var zeynep = moderators.EnumerateArray().Single(m => m.GetProperty("fullName").GetString() == "Zeynep Aksoy");
        Assert.Equal("moderator", zeynep.GetProperty("staffRole").GetString());
        Assert.Equal("5000000004", zeynep.GetProperty("phone").GetString());
    }

    [Fact]
    public async Task Moderator_sees_the_three_pending_demo_listings()
    {
        var (token, _) = await factory.DemoLoginAsync("5000000004", ip: "10.20.4.2");
        var client = factory.ClientFrom("10.20.4.2").WithToken(token);

        var pending = await client.GetOkAsync("/api/moderation/listings?status=pending");
        Assert.Equal(3, pending.GetArrayLength());
    }

    [Fact]
    public async Task Approved_demo_listing_hands_out_its_contact_like_a_real_one()
    {
        var (token, _) = await factory.DemoLoginAsync("5000000003", ip: "10.20.5.1");
        var client = factory.ClientFrom("10.20.5.1").WithToken(token);

        var list = await client.GetOkAsync("/api/listings?limit=100");
        var id = list.EnumerateArray().First(l => l.GetProperty("title").GetString()!.StartsWith("Ataşehir", StringComparison.Ordinal)).GetProperty("id").GetString();
        var contact = await client.GetOkAsync($"/api/listings/{id}/contact");
        Assert.Equal("5000000001", contact.GetProperty("phone").GetString());
        Assert.True(contact.GetProperty("allowCall").GetBoolean());
    }

    [Fact]
    public async Task Seeding_again_adds_and_changes_nothing()
    {
        Task<string> Snapshot() => factory.WithDbAsync(async db =>
        {
            var users = await db.Users.CountAsync();
            var companies = await db.Companies.CountAsync();
            var vehicles = await db.Vehicles.CountAsync();
            var listings = await db.Listings.CountAsync();
            var notifications = await db.Notifications.CountAsync();
            var favorites = await db.Favorites.CountAsync();
            var ids = string.Join(',', (await db.Listings.Select(l => l.Id).ToListAsync()).Order());
            return $"{users}/{companies}/{vehicles}/{listings}/{notifications}/{favorites}/{ids}";
        });

        await factory.CreateClient().GetAsync("/healthz");   // sunucu (ve ilk tohumlama) ayakta
        var before = await Snapshot();
        var result = await factory.RunSeederAsync();
        var again = await factory.RunSeederAsync();

        Assert.Equal(new DemoSeedResult(0, 0, 0, 0), result);
        Assert.Equal(new DemoSeedResult(0, 0, 0, 0), again);
        Assert.Equal(before, await Snapshot());
        Assert.StartsWith("12/5/", before);   // 12 hesap, 5 firma
        Assert.Contains("/20/", before);      // 20 ilan
    }

    [Fact]
    public async Task Seeded_content_matches_the_dart_mock_seed()
    {
        var dart = await File.ReadAllTextAsync(DemoTestSupport.RepoFile("lib", "repositories", "mock", "mock_seed.dart"));

        // Her ilan başlığı Dart dosyasında olduğu gibi geçer ve Dart'taki her başlık sunucuda vardır (iki yönlü).
        // Bildirim başlıkları da "title:" ile yazıldığından ayıklanır.
        string[] notificationTitles = ["Yeni ilan yayınlandı", "Aramanıza uygun ilan", "Moderatör yetkisi verildi", "İlanınız onaylanmadı"];
        var dartTitles = Regex.Matches(dart, @"title:\s*'([^']+)'").Select(m => m.Groups[1].Value)
            .Where(t => !notificationTitles.Contains(t)).ToHashSet();
        var titles = await factory.WithDbAsync(db => db.Listings.Select(l => l.Title).ToListAsync());
        Assert.Equal(dartTitles.Order().ToArray(), titles.Order().ToArray());

        // Bütün demo telefonları Dart dosyasında tanımlıdır.
        var dartPhones = Regex.Matches(dart, @"'(5000000\d{3})'").Select(m => m.Groups[1].Value).ToHashSet();
        Assert.Equal(AllPhones.Order().ToArray(), dartPhones.Order().ToArray());

        // Firma ve kişi adları.
        var names = await factory.WithDbAsync(async db =>
            (await db.Users.Select(u => u.FullName).ToListAsync())
            .Concat(await db.Companies.Select(c => c.Name).ToListAsync()).ToList());
        foreach (var name in names)
        {
            Assert.True(dart.Contains($"'{name}'", StringComparison.Ordinal), $"'{name}' mock_seed.dart içinde yok.");
        }
    }

    [Fact]
    public async Task Demo_details_json_keeps_the_client_key_order_and_type()
    {
        var (token, _) = await factory.DemoLoginAsync("5000000003", ip: "10.20.6.1");
        var client = factory.ClientFrom("10.20.6.1").WithToken(token);

        var list = await client.GetOkAsync("/api/listings?limit=100");
        var first = list.EnumerateArray().First(l => l.GetProperty("title").GetString()!.StartsWith("Ataşehir", StringComparison.Ordinal));
        var details = first.GetProperty("details");
        Assert.Equal("vehicleWanted", details.GetProperty("type").GetString());
        Assert.Equal("minibus", details.GetProperty("vehicleType").GetString());
        Assert.Equal(16, details.GetProperty("passengerCapacity").GetInt32());
        Assert.Equal(55000, first.GetProperty("salary").GetProperty("min").GetInt32());
        Assert.Equal("approved", first.GetProperty("moderation").GetString());
        Assert.True(first.GetProperty("isFeatured").GetBoolean());
        Assert.False(first.TryGetProperty("phone", out _));
    }
}

/// <summary>Saati ilerletir; bu yüzden kendi sunucusu vardır (diğer demo testleri saati sabit bekler).</summary>
public class DemoRollForwardTests(DemoApiFactory factory) : IClassFixture<DemoApiFactory>
{
    [Fact]
    public async Task Old_demo_data_rolls_forward_so_a_long_forgotten_database_is_not_empty()
    {
        await factory.CreateClient().GetAsync("/healthz");
        var pendingBefore = await factory.WithDbAsync(db => db.Listings
            .Where(l => l.Moderation == ModerationStatus.Pending).OrderBy(l => l.Title).Select(l => new { l.Id, l.SubmittedAt }).ToListAsync());

        // 20 gün sonra: 14 günlük süre dolmuştur, hiçbir demo ilan herkese açık değildir.
        factory.Clock.Advance(TimeSpan.FromDays(20));
        var anonymous = factory.Anonymous("10.21.0.1");
        Assert.Equal(0, (await anonymous.GetOkAsync("/api/listings?limit=100")).GetArrayLength());

        var result = await factory.RunSeederAsync();
        Assert.Equal(new DemoSeedResult(0, 0, 16, 0), result);
        Assert.Equal(14, (await anonymous.GetOkAsync("/api/listings?limit=100")).GetArrayLength());

        // Bekleyen ve reddedilen ilanlar, hesap ve bildirimler olduğu gibi kalır.
        var pendingAfter = await factory.WithDbAsync(db => db.Listings
            .Where(l => l.Moderation == ModerationStatus.Pending).OrderBy(l => l.Title).Select(l => new { l.Id, l.SubmittedAt }).ToListAsync());
        Assert.Equal(pendingBefore, pendingAfter);
        Assert.Equal(20, await factory.WithDbAsync(db => db.Listings.CountAsync()));

        // Aynı gün ikinci çalıştırma yine hiçbir şey değiştirmez.
        Assert.Equal(new DemoSeedResult(0, 0, 0, 0), await factory.RunSeederAsync());
    }
}

public class DemoDeletedAccountTests(DemoApiFactory factory) : IClassFixture<DemoApiFactory>
{
    [Fact]
    public async Task Seeding_after_a_demo_account_was_deleted_recreates_it_instead_of_crashing_on_startup()
    {
        const string Phone = "5000000002";
        var (token, _) = await factory.DemoLoginAsync(Phone, "198.51.100.201");
        using var deleted = await factory.ClientFrom("198.51.100.201").WithToken(token).DeleteAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        var result = await factory.RunSeederAsync();   // sunucunun sonraki açılışı

        Assert.Equal(1, result.NewUsers);
        Assert.Equal(1, await factory.WithDbAsync(db => db.Users.CountAsync(u => u.Phone == Phone && u.Status == UserStatus.Active)));
        Assert.Equal(new DemoSeedResult(0, 0, 0, 0), await factory.RunSeederAsync());
    }
}

public class DemoSeedSwitchTests
{
    private static void ValidProduction(IDictionary<string, string?> s)
    {
        s["ConnectionStrings:Default"] = "Host=localhost;Port=1;Username=app;Password=Zx9-gercek-parola-0451;Database=app;Timeout=2";
        s["Database:MigrateOnStartup"] = "false";
        s["Auth:Secret"] = "Q7m2Xr9Lk4Vb8Nc1Zt6Yh3Wd5Sg0Jf2Pa7Eu4Ro9Ti";
        s["PublicBaseUrl"] = "https://api.example.test";
        s["Admin:Phones:0"] = "5000000000";
        s["Sms:Provider"] = "console";
        s["RateLimit:Enabled"] = "true";
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Demo_data_is_refused_outside_development_and_testing(string environment)
    {
        using var factory = new ConfiguredApiFactory(environment, s => { ValidProduction(s); s["Seed:Demo"] = "true"; });
        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        var messages = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            messages.Add(current.Message);
        }

        Assert.Contains("Seed:Demo", string.Join(" | ", messages), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Demo_data_is_off_by_default_and_creates_nothing()
    {
        using var factory = new ApiFactory();
        await factory.CreateClient().GetAsync("/healthz");

        Assert.Equal(0, await factory.WithDbAsync(db => db.Users.CountAsync()));
        Assert.Equal(0, await factory.WithDbAsync(db => db.Listings.CountAsync()));
    }

    [Fact]
    public async Task Development_accepts_demo_data()
    {
        // Gerçek geliştirme ortamı: Seed:Demo=true ve sabit kodla açılır (veritabanı test_<guid>, Development'ın kendi veritabanına dokunmaz).
        using var factory = new ConfiguredApiFactory("Development", s => { s["Seed:Demo"] = "true"; s["Auth:FixedOtpCode"] = "123456"; });
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/healthz")).StatusCode);
        Assert.Equal(12, await factory.WithDbAsync(db => db.Users.CountAsync()));
    }
}
