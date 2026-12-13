using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>İlan testlerinin varsayılan sunucusu: ilan sınırları fiilen kapalı (sınır testleri kendi fabrikalarını kullanır).</summary>
public class ListingsApiFactory : ApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Abuse:Listings:MaxOpenPerUser"] = "1000";
        settings["Abuse:Listings:UpdatePerDay"] = "100000";
        settings["Abuse:Listings:ContactPerUserPerMinute"] = "100000";
        settings["Abuse:Listings:ContactPerUserPerHour"] = "100000";
        settings["Abuse:Listings:ContactPerNetworkPerMinute"] = "100000";
        settings["Abuse:Listings:ContactPerNetworkPerHour"] = "100000";
    }
}

/// <summary>Küçük sınırlar: açık ilan 3, günlük düzenleme 3, günlük ilan 5, günlük şikâyet 2, favori 3, liste/arama üst sınırı 5.</summary>
public class TightListingsApiFactory : ListingsApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Abuse:Listings:MaxOpenPerUser"] = "3";
        settings["Abuse:Listings:UpdatePerDay"] = "3";
        settings["Abuse:Listings:MaxFavorites"] = "3";
        settings["Abuse:Listings:ListLimitMax"] = "5";
        settings["Abuse:Listings:SearchResultMax"] = "5";
        settings["Abuse:Quotas:ListingCreatePerDay"] = "5";
        settings["Abuse:Quotas:ReportPerDay"] = "2";
    }
}

/// <summary>Telefon açma sınırları küçük: kullanıcı dakikada 3, saatte 5, günde 7; ağ dakikada 4, saatte 6 farklı ilan.</summary>
public class ContactLimitsApiFactory : ListingsApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Abuse:Listings:ContactPerUserPerMinute"] = "3";
        settings["Abuse:Listings:ContactPerUserPerHour"] = "5";
        settings["Abuse:Listings:ContactPerNetworkPerMinute"] = "4";
        settings["Abuse:Listings:ContactPerNetworkPerHour"] = "6";
        settings["Abuse:Quotas:ContactRevealPerDay"] = "7";
    }
}

/// <summary>HTTP hız sınırı açık; herkese açık okuma uçları IP başına dakikada 3 (genel sınır geniş).</summary>
public class BrowseLimitApiFactory : RateLimitApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["RateLimit:General:IpPerMinute"] = "1000";
        settings["RateLimit:Browse:IpPerMinute"] = "3";
        settings["RateLimit:Writes:UserPerMinute"] = "1000";
        settings["Abuse:Listings:MaxOpenPerUser"] = "1000";
    }
}

public sealed record Actor(Guid UserId, HttpClient Client, string Token)
{
    public string Id => UserId.ToString();
}

public sealed record CompanyActor(Guid UserId, Guid CompanyId, HttpClient Client, string Token, string Name);

public static class ListingTestSupport
{
    private static int counter;

    /// <summary>Testler arasında çakışmayan kısa metin (başlıklarda kopya ilan denetimine takılmamak için).</summary>
    public static string Unique() => Interlocked.Increment(ref counter).ToString("D5") + Guid.NewGuid().ToString("N")[..4];

    public static string Name<T>(T value) where T : struct, Enum => EnumNames<T>.ToName(value);

    /// <summary>Oturumlu bir kullanıcı ve kendine ait (benzersiz IP'li) istemci.</summary>
    public static async Task<Actor> ActorAsync(
        this ApiFactory factory,
        UserRole role = UserRole.Company,
        StaffRole staff = StaffRole.None,
        UserStatus status = UserStatus.Active,
        string? fullName = null,
        string? ip = null)
    {
        var (id, token) = await factory.SeedUserAsync(role, staff, status, fullName: fullName ?? "Elif Demir");
        return new Actor(id, factory.ClientFrom(ip).WithToken(token), token);
    }

    /// <summary>Firma hesabı: kullanıcı + Company satırı.</summary>
    public static async Task<CompanyActor> CompanyAsync(this ApiFactory factory, string? name = null, string contactName = "Ayşe Yıldız")
    {
        var companyName = name ?? $"Test Turizm {Unique()}";
        var (id, token) = await factory.SeedUserAsync(UserRole.Company, fullName: contactName);
        var companyId = await factory.WithDbAsync(async db =>
        {
            var company = new Company { UserId = id, Name = companyName, ContactName = contactName, Province = "İstanbul", District = "Kadıköy" };
            db.Companies.Add(company);
            await db.SaveChangesAsync();
            return company.Id;
        });
        return new CompanyActor(id, companyId, factory.ClientFrom().WithToken(token), token, companyName);
    }

    public static HttpClient Anonymous(this ApiFactory factory, string? ip = null) => factory.ClientFrom(ip);

    // ---- İstek gövdeleri (lib/models/listing.dart ListingInput.toJson ile aynı biçim) --------------------------------------

    public static Dictionary<string, object?> Request(ListingType type, string? title = null)
    {
        var request = new Dictionary<string, object?>
        {
            ["title"] = title ?? $"{DefaultTitle(type)} {Unique()}",
            ["area"] = new { province = "İstanbul", districts = new[] { "Kadıköy" } },
            ["destination"] = null,
            ["routeNote"] = "",
            ["workDays"] = new[] { "monday", "tuesday" },
            ["startTime"] = "07:00",
            ["endTime"] = "09:00",
            ["salary"] = new { min = 45000, max = (int?)null },
            ["description"] = "Açıklama metni",
            ["contact"] = new { allowCall = true, allowWhatsApp = true },
        };

        switch (type)
        {
            case ListingType.VehicleWanted:
                request["area"] = new { province = "İstanbul", districts = new[] { "Ataşehir" } };
                request["destination"] = new { province = "İstanbul", districts = new[] { "Sarıyer" } };
                request["details"] = new { type = Name(type), vehicleType = "minibus", passengerCapacity = 16, startDate = "2026-12-15" };
                break;
            case ListingType.DriverWanted:
                request["routeNote"] = "Kadıköy - Üsküdar";
                request["details"] = new { type = Name(type), licenseClass = "d", srcRequired = true, psychotechnicRequired = false };
                break;
            case ListingType.HostessWanted:
                request["routeNote"] = "Okul hattı";
                request["details"] = new { type = Name(type), experience = "oneToThree" };
                break;
            case ListingType.VehicleSeeking:
                request["details"] = new { type = Name(type), vehicle = new { type = "midibus", capacity = 27, modelYear = 2019 }, experience = "threeToFive" };
                break;
            case ListingType.DriverSeeking:
                request["details"] = new { type = Name(type), licenseClasses = new[] { "b", "d" }, hasSrc = true, hasPsychotechnic = true, experience = "fivePlus" };
                break;
            case ListingType.HostessSeeking:
                request["details"] = new { type = Name(type), experience = "underOneYear" };
                break;
        }

        return request;
    }

    /// <summary>Bu ilan türünü açabilen rol (ListingTypeExtensions.AllowedFor ile aynı).</summary>
    public static UserRole RoleFor(ListingType type) => type switch
    {
        ListingType.VehicleWanted or ListingType.DriverWanted or ListingType.HostessWanted => UserRole.Company,
        ListingType.VehicleSeeking or ListingType.DriverSeeking => UserRole.Driver,
        _ => UserRole.Hostess,
    };

    private static string DefaultTitle(ListingType type) => type switch
    {
        ListingType.VehicleWanted => "Minibüs aranıyor",
        ListingType.DriverWanted => "Servis şoförü aranıyor",
        ListingType.HostessWanted => "Servis hostesi aranıyor",
        ListingType.VehicleSeeking => "Aracımla iş arıyorum",
        ListingType.DriverSeeking => "Şoförüm iş arıyorum",
        _ => "Hostesim iş arıyorum",
    };

    public static Task<HttpResponseMessage> CreateAsync(this HttpClient client, Dictionary<string, object?> body) =>
        client.PostJsonAsync("/api/listings", body);

    /// <summary>201 bekler; ilanı JsonElement olarak döndürür.</summary>
    public static async Task<JsonElement> CreateOkAsync(this HttpClient client, Dictionary<string, object?> body)
    {
        using var response = await client.CreateAsync(body);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await response.ReadElementAsync();
    }

    public static Guid IdOf(this JsonElement listing) => Guid.Parse(listing.GetProperty("id").GetString()!);

    public static async Task<JsonElement> GetOkAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadElementAsync();
    }

    public static async Task<List<Guid>> GetIdsAsync(this HttpClient client, string url)
    {
        var body = await client.GetOkAsync(url);
        return body.EnumerateArray().Select(IdOf).ToList();
    }

    // ---- Doğrudan veritabanına tohumlama ---------------------------------------------------------------------------------

    /// <summary>
    /// İlanı GERÇEK doğrulayıcı ve içerik kaydıyla kurar (arama metni ve türetilmiş sütunlar üretimdekiyle aynı); onay sunucu
    /// yaşam döngüsü yardımcısıyla yapılır. <paramref name="entity"/> ile alanlar sonradan değiştirilir (tarih, öne çıkarma...).
    /// </summary>
    public static async Task<Guid> SeedListingAsync(
        this ApiFactory factory,
        Guid ownerId,
        ListingType type = ListingType.DriverWanted,
        Action<Dictionary<string, object?>>? tweak = null,
        Action<Listing>? entity = null,
        bool approved = true)
    {
        var body = Request(type);
        tweak?.Invoke(body);
        var json = JsonSerializer.Serialize(body, JsonDefaults.Options);
        var request = JsonSerializer.Deserialize<ListingRequest>(json, JsonDefaults.Options)!;
        var now = factory.Clock.GetUtcNow();
        var content = ListingValidator.Validate(request, DateOnly.FromDateTime(now.UtcDateTime));

        return await factory.WithDbAsync(async db =>
        {
            var owner = await db.Users.Include(u => u.Company).SingleAsync(u => u.Id == ownerId);
            var ownerName = owner.Company?.Name ?? NameMasker.Mask(owner.FullName);
            var listing = new Listing
            {
                OwnerId = ownerId,
                CompanyId = owner.Company?.Id,
                OwnerName = ownerName,
                OwnerSearch = TurkishText.Fold(ownerName),
                OwnerImageUrl = owner.Company?.LogoUrl ?? owner.PhotoUrl,
                Type = content.Type,
                Status = ListingStatus.Published,
                Moderation = ModerationStatus.Pending,
                CreatedAt = now,
                SubmittedAt = now,
            };
            content.ApplyTo(listing);
            if (approved)
            {
                ListingLifecycle.Approve(listing, now, reviewerName: "Zeynep A.");
            }

            entity?.Invoke(listing);
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            return listing.Id;
        });
    }

    public static Task ModifyAsync(this ApiFactory factory, Guid listingId, Action<Listing> change) =>
        factory.WithDbAsync(async db =>
        {
            var listing = await db.Listings.SingleAsync(l => l.Id == listingId);
            change(listing);
            await db.SaveChangesAsync();
        });

    public static Task<Listing> ReadListingAsync(this ApiFactory factory, Guid listingId) =>
        factory.WithDbAsync(db => db.Listings.AsNoTracking().SingleAsync(l => l.Id == listingId));

    /// <summary>Sınıf içi testler aynı veritabanını paylaşır; liste/arama testleri sonuçları karıştırmasın diye başta temizler.</summary>
    public static Task ClearListingsAsync(this ApiFactory factory) =>
        factory.WithDbAsync(async db =>
        {
            await db.Listings.ExecuteDeleteAsync();
        });

    public static async Task<string> PhoneOfAsync(this ApiFactory factory, Guid userId) =>
        await factory.WithDbAsync(db => db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Phone).SingleAsync());
}

public static class ListingClockSupport
{
    /// <summary>
    /// Saati ertesi UTC gününün 09:00'una alır (yalnızca ileri). Pencere hizalı sınırların (dakika/saat/gün) deterministik
    /// sınanması için: önceki testlerin saati ilerletmesi bir pencerenin kenarına denk gelmesin.
    /// </summary>
    public static void StartFreshDay(this ApiFactory factory)
    {
        var now = factory.Clock.GetUtcNow();
        factory.Clock.Set(new DateTimeOffset(now.Year, now.Month, now.Day, 9, 0, 0, TimeSpan.Zero).AddDays(1));
    }
}
