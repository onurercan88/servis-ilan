using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Demo;

public sealed record DemoSeedResult(int NewUsers, int NewListings, int RefreshedListings, int NewNotifications);

/// <summary>
/// Demo veri yükleyici: lib/repositories/mock/mock_seed.dart ile aynı hesaplar, ilanlar, bildirimler ve favori.
/// Telefonlar 5000000000 (yönetici), ...01 (firma), ...02 (şoför), ...03 (hostes), ...04 (moderatör); kod Auth:FixedOtpCode (123456).
///
/// İDEMPOTENT: kayıtların kimlikleri anahtardan türetilir (<see cref="DemoIds"/>), olan kayıt değiştirilmez, eksik olan eklenir; ikinci çalıştırma
/// hiçbir satır eklemez. Tek istisna ilan TARİHLERİ: onaylı demo ilanın yayın tarihi beklenenden bir günden fazla gerideyse (veritabanı günlerdir
/// duruyor ve 14 günlük süre dolmuş olabilir) tarihler "şimdi"ye göre yeniden yazılır; böylece uzun süre sonra açılan geliştirme veritabanı da boş görünmez.
///
/// Kural: ilan içeriği KENDİ kodumuzla değil gerçek yoldan kurulur: <see cref="ListingValidator.Validate"/> -> <see cref="ListingContent.ApplyTo"/> ->
/// <see cref="ListingLifecycle.Approve"/>. Bildirimler <see cref="INotificationService"/> ve <see cref="NotificationMessages"/> ile yazılır.
/// Saat <see cref="TimeProvider"/>'dandır.
/// </summary>
public sealed class DemoSeeder(AppDbContext db, INotificationService notifications, TimeProvider clock)
{
    public const string AdminPhone = "5000000000";
    public const string CompanyPhone = "5000000001";
    public const string DriverPhone = "5000000002";
    public const string HostessPhone = "5000000003";
    public const string ModeratorPhone = "5000000004";

    private const string ModeratorShortName = "Zeynep A.";
    private const string RejectionReason =
        "İlandaki ücret beklentisi gerçekçi görünmüyor. Lütfen ücreti düzeltip ilanı yeniden gönderin.";

    private DateTimeOffset now;

    public async Task<DemoSeedResult> SeedAsync(CancellationToken cancellationToken = default)
    {
        now = clock.GetUtcNow();

        var users = new Dictionary<string, User>();
        var newUsers = await EnsureUsersAsync(users, cancellationToken);

        var listings = await db.Listings.Where(l => DemoListingIds.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
        var (newListings, refreshed) = EnsureListings(users, listings);

        var newNotifications = await EnsureNotificationsAsync(users, listings, cancellationToken);
        await EnsureFavoriteAsync(users["u-driver"], listings, cancellationToken);

        await db.SaveChangesAsync(cancellationToken);
        return new DemoSeedResult(newUsers, newListings, refreshed, newNotifications);
    }

    // ---- Hesaplar -------------------------------------------------------------------------------------------------------

    private async Task<int> EnsureUsersAsync(Dictionary<string, User> users, CancellationToken cancellationToken)
    {
        var phones = Accounts.Select(a => a.Phone).ToArray();
        var existing = await db.Users.Include(u => u.Company)
            .Where(u => phones.Contains(u.Phone) && u.Status != UserStatus.Deleted)
            .ToDictionaryAsync(u => u.Phone, cancellationToken);

        // Silinen demo hesabının satırı aynı kimlikle durur (kimliksizleştirilmiş): yerine yeni kimlikle açılır, yoksa açılış çöker.
        var ids = Accounts.Select(a => DemoIds.For("user:" + a.Key)).ToArray();
        var taken = await db.Users.Where(u => ids.Contains(u.Id)).Select(u => u.Id).ToListAsync(cancellationToken);

        var created = 0;
        foreach (var account in Accounts)
        {
            if (existing.TryGetValue(account.Phone, out var found))
            {
                users[account.Key] = found;
                continue;
            }

            var id = DemoIds.For("user:" + account.Key);
            var user = BuildUser(account, taken.Contains(id) ? Guid.NewGuid() : id);
            db.Users.Add(user);
            users[account.Key] = user;
            created++;
        }

        return created;
    }

    private User BuildUser(AccountDef a, Guid id)
    {
        var createdAt = Ago(a.CreatedDaysAgo);
        var user = new User
        {
            Id = id,
            Phone = a.Phone,
            Role = a.Role,
            StaffRole = a.Staff,
            Status = UserStatus.Active,
            FullName = a.FullName,
            Province = a.Province,
            District = a.District,
            CreatedAt = createdAt,
            PrivacyConsentAt = createdAt,
        };

        switch (a.Role)
        {
            case UserRole.Company:
                user.Company = new Company
                {
                    Id = DemoIds.For("company:" + a.Key),
                    UserId = id,
                    Name = a.CompanyName!,
                    ContactName = a.FullName,
                    Province = a.Province,
                    District = a.District,
                };
                break;

            case UserRole.Driver:
                user.Driver = new DriverProfile
                {
                    UserId = id,
                    LicenseClasses = a.Licenses,
                    HasSrc = true,
                    HasPsychotechnic = true,
                    Experience = a.Experience,
                };
                if (a.Vehicle is { } vehicle)
                {
                    user.Vehicle = new Vehicle { UserId = id, Type = vehicle.Type, Capacity = vehicle.Capacity, ModelYear = vehicle.ModelYear };
                }

                break;

            case UserRole.Hostess:
                user.Hostess = new HostessProfile
                {
                    UserId = id,
                    PreferredProvince = a.Province,
                    PreferredDistricts = [a.District],
                    Experience = a.Experience,
                    StartTime = new TimeOnly(6, 30),
                    EndTime = new TimeOnly(17, 30),
                };
                break;
        }

        return user;
    }

    // ---- İlanlar --------------------------------------------------------------------------------------------------------

    private (int Created, int Refreshed) EnsureListings(Dictionary<string, User> users, Dictionary<Guid, Listing> listings)
    {
        var today = DateOnly.FromDateTime(now.UtcDateTime);
        var created = 0;
        var refreshed = 0;

        foreach (var def in Listings)
        {
            var id = DemoIds.For("listing:" + def.Key);
            var published = Ago(def.DaysAgo, def.HoursAgo);

            if (listings.TryGetValue(id, out var existing))
            {
                // Yalnızca onaylı temel ilanların tarihi ilerletilir; bekleyen/reddedilen demo ilan olduğu gibi kalır.
                if (def.Kind == DemoKind.Approved && existing.Moderation == ModerationStatus.Approved && existing.PublishedAt < published - TimeSpan.FromDays(1))
                {
                    existing.CreatedAt = published;
                    existing.SubmittedAt = published;
                    existing.PublishedAt = published;
                    existing.ExpiresAt = published + ListingRules.Lifetime;
                    refreshed++;
                }

                continue;
            }

            var owner = users[def.Owner];
            var content = Validate(def, today);
            var ownerName = owner.Company?.Name ?? NameMasker.Mask(owner.FullName);
            var submitted = def.Kind == DemoKind.Approved ? published : now - def.SubmittedAgo;
            var listing = new Listing
            {
                Id = id,
                OwnerId = owner.Id,
                CompanyId = owner.Company?.Id,
                OwnerName = ownerName,
                OwnerSearch = TurkishText.Fold(ownerName),
                OwnerImageUrl = owner.Company?.LogoUrl ?? owner.PhotoUrl,
                Type = content.Type,
                Status = ListingStatus.Published,
                IsFeatured = def.Featured,
                Moderation = ModerationStatus.Pending,
                CreatedAt = submitted,
                SubmittedAt = submitted,
            };
            content.ApplyTo(listing);

            // Onay bekleyen ilanda yayın tarihi ve süre onayda yazılır (gerçek oluşturma yolunda da boştur).
            if (def.Kind == DemoKind.Approved)
            {
                // Karar bilgisi yok: mock'taki temel ilanlar da onay akışından önce yayındaydı.
                ListingLifecycle.Approve(listing, published);
            }
            else if (def.Kind == DemoKind.Rejected)
            {
                listing.Moderation = ModerationStatus.Rejected;
                listing.RejectionReason = RejectionReason;
                listing.ReviewedAt = now - TimeSpan.FromDays(1);
                listing.ReviewedByName = ModeratorShortName;
                listing.ReviewedById = users["u-moderator"].Id;
            }

            db.Listings.Add(listing);
            listings[id] = listing;
            created++;
        }

        return (created, refreshed);
    }

    private static ListingContent Validate(ListingDef def, DateOnly today)
    {
        try
        {
            return ListingValidator.Validate(def.Request(today), today);
        }
        catch (Infrastructure.Errors.ApiException exception)
        {
            // Demo verisinin kendisi bozuksa açılışta anlaşılır bir hata ver (hangi ilan, hangi kural).
            throw new InvalidOperationException($"Demo ilan '{def.Key}' doğrulamadan geçmedi: {exception.Message}", exception);
        }
    }

    // ---- Bildirimler ve favori ------------------------------------------------------------------------------------------

    private async Task<int> EnsureNotificationsAsync(
        Dictionary<string, User> users,
        Dictionary<Guid, Listing> listings,
        CancellationToken cancellationToken)
    {
        var wanted = new List<(Guid Id, Func<Notification> Create)>();

        // Mock'taki seedNotifications: yeni ilan ve arama eşleşmesi. Örnek ilan, kullanıcının rolüne uygun ilk ve son etkin ilandır.
        foreach (var key in new[] { "u-company", "u-driver", "u-hostess" })
        {
            var user = users[key];
            var sample = Listings
                .Where(def => def.Kind == DemoKind.Approved)
                .Select(def => listings[DemoIds.For("listing:" + def.Key)])
                .Where(l => l.OwnerId != user.Id &&
                    ListingLifecycle.StateAt(l, now) == ListingState.Active &&
                    l.Type.IsWanted() == (user.Role != UserRole.Company))
                .ToList();
            if (sample.Count == 0)
            {
                continue;
            }

            var first = sample[0];
            var last = sample[^1];
            wanted.Add((DemoIds.For($"notification:{key}:new"), () => notifications.Create(
                user.Id, NotificationType.NewListing, "Yeni ilan yayınlandı", first.Title, first.Id, now - TimeSpan.FromHours(3))));
            wanted.Add((DemoIds.For($"notification:{key}:match"), () => notifications.Create(
                user.Id, NotificationType.SavedSearchMatch, "Aramanıza uygun ilan", last.Title, last.Id, now - TimeSpan.FromDays(1))));
        }

        var moderator = users["u-moderator"];
        wanted.Add((DemoIds.For("notification:u-moderator:role"), () => notifications.Create(
            moderator.Id,
            NotificationType.StaffRoleChanged,
            NotificationMessages.ModeratorGrantedTitle,
            NotificationMessages.ModeratorGrantedBody,
            createdAt: now - TimeSpan.FromDays(10))));

        // Reddedilen ilanın sahibine sebebiyle bildirim (gerçek reddetme yolundaki metinle aynı).
        var rejectedId = DemoIds.For("listing:l-20");
        if (listings.TryGetValue(rejectedId, out var rejected) && rejected.Moderation == ModerationStatus.Rejected)
        {
            wanted.Add((DemoIds.For("notification:l-20:rejected"), () => notifications.Create(
                rejected.OwnerId,
                NotificationType.ListingRejected,
                NotificationMessages.RejectedTitle,
                NotificationMessages.Rejected(rejected.Title, RejectionReason),
                rejected.Id,
                now - TimeSpan.FromDays(1))));
        }

        var ids = wanted.Select(w => w.Id).ToArray();
        var present = (await db.Notifications.AsNoTracking().Where(n => ids.Contains(n.Id)).Select(n => n.Id).ToListAsync(cancellationToken)).ToHashSet();

        var created = 0;
        foreach (var (id, create) in wanted.Where(w => !present.Contains(w.Id)))
        {
            // Kimlik anahtardan türetilir ki tekrar çalıştırma aynı bildirimi bir daha yazmasın (Added durumunda anahtar değiştirilebilir).
            create().Id = id;
            created++;
        }

        return created;
    }

    private async Task EnsureFavoriteAsync(User driver, Dictionary<Guid, Listing> listings, CancellationToken cancellationToken)
    {
        var listingId = DemoIds.For("listing:l-1");
        if (!listings.ContainsKey(listingId) ||
            await db.Favorites.AnyAsync(f => f.UserId == driver.Id && f.ListingId == listingId, cancellationToken))
        {
            return;
        }

        db.Favorites.Add(new Favorite { UserId = driver.Id, ListingId = listingId, CreatedAt = now });
    }

    private DateTimeOffset Ago(int days, int hours = 2) => now - TimeSpan.FromDays(days) - TimeSpan.FromHours(hours);

    // ---- Veri tanımları (lib/repositories/mock/mock_seed.dart) ----------------------------------------------------------

    private enum DemoKind { Approved, Pending, Rejected }

    private sealed record VehicleDef(VehicleType Type, int Capacity, int ModelYear);

    private sealed record AccountDef(
        string Key,
        string Phone,
        UserRole Role,
        string FullName,
        string Province,
        string District,
        int CreatedDaysAgo,
        string? CompanyName = null,
        StaffRole Staff = StaffRole.None,
        VehicleDef? Vehicle = null,
        LicenseClass[]? LicensesOrNull = null,
        Experience Experience = Experience.None)
    {
        public LicenseClass[] Licenses => LicensesOrNull ?? [LicenseClass.D1];
    }

    private sealed record ListingDef(
        string Key,
        string Owner,
        DemoKind Kind,
        int DaysAgo,
        int HoursAgo,
        Func<DateOnly, ListingRequest> Request,
        bool Featured = false,
        TimeSpan SubmittedAgo = default);

    private static readonly AccountDef[] Accounts =
    [
        // Yönetici firma türündedir (mock'ta da öyle); yetkisi yapılandırmadan (Admin:Phones) değil burada da yazılır.
        new("u-admin", AdminPhone, UserRole.Company, "Yönetici", "İstanbul", "Şişli", 120,
            CompanyName: "Servisciler Burada Yönetimi", Staff: StaffRole.Admin),
        new("u-company", CompanyPhone, UserRole.Company, "Mehmet Yıldız", "İstanbul", "Ümraniye", 90, CompanyName: "Yıldız Turizm Taşımacılık"),
        new("u-bogaz", "5000000011", UserRole.Company, "Selin Acar", "İstanbul", "Şişli", 90, CompanyName: "Boğaz Servis"),
        new("u-ege", "5000000012", UserRole.Company, "Burak Öz", "İzmir", "Bornova", 90, CompanyName: "Ege Personel Taşımacılığı"),
        new("u-baskent", "5000000013", UserRole.Company, "Derya Kurt", "Ankara", "Yenimahalle", 90, CompanyName: "Başkent Ulaşım"),

        new("u-driver", DriverPhone, UserRole.Driver, "Ahmet Kaya", "İstanbul", "Pendik", 60,
            Vehicle: new(VehicleType.Minibus, 16, 2020), Experience: Experience.FivePlus),
        new("u-murat", "5000000021", UserRole.Driver, "Murat Şahin", "İstanbul", "Esenyurt", 60,
            Vehicle: new(VehicleType.Midibus, 27, 2023), LicensesOrNull: [LicenseClass.D], Experience: Experience.ThreeToFive),
        new("u-hasan", "5000000022", UserRole.Driver, "Hasan Çelik", "İstanbul", "Bağcılar", 60, Experience: Experience.OneToThree),
        new("u-ibrahim", "5000000023", UserRole.Driver, "İbrahim Aydın", "Kocaeli", "Gebze", 60,
            Vehicle: new(VehicleType.Bus, 46, 2018), LicensesOrNull: [LicenseClass.D], Experience: Experience.FivePlus),

        new("u-hostess", HostessPhone, UserRole.Hostess, "Elif Demir", "İstanbul", "Kadıköy", 45, Experience: Experience.OneToThree),
        new("u-ayse", "5000000031", UserRole.Hostess, "Ayşe Arslan", "Ankara", "Çankaya", 45, Experience: Experience.ThreeToFive),
        new("u-moderator", ModeratorPhone, UserRole.Hostess, "Zeynep Aksoy", "İstanbul", "Üsküdar", 75,
            Staff: StaffRole.Moderator, Experience: Experience.ThreeToFive),
    ];

    private static readonly WorkDay[] Weekdays = [WorkDay.Monday, WorkDay.Tuesday, WorkDay.Wednesday, WorkDay.Thursday, WorkDay.Friday];

    private static ServiceAreaInput Area(string province, params string[] districts) => new(province, [.. districts]);

    private static TimeOnly At(int hour, int minute = 0) => new(hour % 24, minute);

    private static ListingDetailsInput Details(
        ListingType type,
        VehicleType? vehicleType = null,
        int? passengerCapacity = null,
        DateOnly? startDate = null,
        LicenseClass? licenseClass = null,
        bool? srcRequired = null,
        bool? psychotechnicRequired = null,
        VehicleInput? vehicle = null,
        List<LicenseClass>? licenseClasses = null,
        bool? hasSrc = null,
        bool? hasPsychotechnic = null,
        Experience? experience = null) =>
        new(type, vehicleType, passengerCapacity, startDate, licenseClass, srcRequired, psychotechnicRequired, vehicle, licenseClasses, hasSrc, hasPsychotechnic, experience);

    private static Func<DateOnly, ListingRequest> Request(
        string title,
        ServiceAreaInput area,
        Func<DateOnly, ListingDetailsInput> details,
        TimeOnly start,
        TimeOnly end,
        ServiceAreaInput? destination = null,
        string route = "",
        WorkDay[]? days = null,
        int? salaryMin = null,
        int? salaryMax = null,
        string description = "",
        bool allowWhatsApp = true) =>
        today => new ListingRequest(
            title,
            area,
            destination,
            route,
            [.. days ?? Weekdays],
            start,
            end,
            salaryMin is null && salaryMax is null ? null : new SalaryDto(salaryMin, salaryMax),
            description,
            new ListingContactDto(true, allowWhatsApp),
            details(today));

    /// <summary>
    /// l-1..l-16 onaylı temel ilanlar (saat farkı mock'taki gibi 1 + sıra % 5), l-17..l-19 onay bekleyen, l-20 reddedilmiş.
    /// Kimlikler anahtardan (listing:l-N) türetilir.
    /// </summary>
    private static readonly ListingDef[] Listings =
    [
        // Araç aranıyor
        new("l-1", "u-company", DemoKind.Approved, 0, 1, Request(
            "Ataşehir – Maslak personel servisi için minibüs aranıyor", Area("İstanbul", "Ataşehir"),
            today => Details(ListingType.VehicleWanted, vehicleType: VehicleType.Minibus, passengerCapacity: 16, startDate: today.AddDays(10)),
            At(6), At(19), destination: Area("İstanbul", "Sarıyer"), salaryMin: 55000, salaryMax: 65000,
            description: "Sabah toplama, akşam dağıtım. Aracın 2018 model ve üzeri olması gerekmektedir."), Featured: true),
        new("l-2", "u-bogaz", DemoKind.Approved, 1, 2, Request(
            "Beylikdüzü öğrenci servisi için midibüs aranıyor", Area("İstanbul", "Beylikdüzü", "Avcılar"),
            _ => Details(ListingType.VehicleWanted, vehicleType: VehicleType.Midibus, passengerCapacity: 27),
            At(7), At(17, 30), destination: Area("İstanbul", "Bakırköy"), salaryMin: 70000)),
        new("l-3", "u-ege", DemoKind.Approved, 2, 3, Request(
            "Bornova – Kemalpaşa OSB vardiya servisi", Area("İzmir", "Bornova"),
            _ => Details(ListingType.VehicleWanted, vehicleType: VehicleType.Bus, passengerCapacity: 46),
            At(15), At(0, 30), destination: Area("İzmir", "Kemalpaşa"), days: [.. Weekdays, WorkDay.Saturday]), Featured: true),
        new("l-4", "u-baskent", DemoKind.Approved, 5, 4, Request(
            "Çankaya yönetici transferi için VIP araç", Area("Ankara", "Çankaya"),
            _ => Details(ListingType.VehicleWanted, vehicleType: VehicleType.Vip, passengerCapacity: 8),
            At(8), At(18), destination: Area("Ankara", "Akyurt"), salaryMin: 60000, salaryMax: 75000)),

        // Şoför aranıyor
        new("l-5", "u-company", DemoKind.Approved, 12, 5, Request(
            "D1 ehliyetli servis şoförü aranıyor", Area("İstanbul", "Ümraniye", "Ataşehir"),
            _ => Details(ListingType.DriverWanted, licenseClass: LicenseClass.D1, srcRequired: true, psychotechnicRequired: true),
            At(6, 30), At(18), route: "Ümraniye – Ayazağa", salaryMin: 38000, salaryMax: 42000,
            description: "Sigortalı, yemek dahil. Hafta içi çalışma.")),
        new("l-6", "u-bogaz", DemoKind.Approved, 3, 1, Request(
            "Okul servisi için D sınıfı şoför", Area("İstanbul", "Şişli", "Kağıthane"),
            _ => Details(ListingType.DriverWanted, licenseClass: LicenseClass.D, srcRequired: true, psychotechnicRequired: true),
            At(7), At(16), route: "Kağıthane – Mecidiyeköy", salaryMin: 40000)),
        new("l-7", "u-baskent", DemoKind.Approved, 1, 2, Request(
            "Sincan vardiya servisine gece şoförü", Area("Ankara", "Sincan"),
            _ => Details(ListingType.DriverWanted, licenseClass: LicenseClass.D1, srcRequired: true, psychotechnicRequired: false),
            At(22), At(7), route: "Sincan – Ostim")),

        // Hostes aranıyor
        new("l-8", "u-company", DemoKind.Approved, 20, 3, Request(
            "Anaokulu servisi için hostes aranıyor", Area("İstanbul", "Kadıköy"),
            _ => Details(ListingType.HostessWanted, experience: Experience.UnderOneYear),
            At(7), At(16, 30), route: "Göztepe – Fenerbahçe", salaryMax: 22000)),
        new("l-9", "u-bogaz", DemoKind.Approved, 0, 4, Request(
            "Okul servisi rehber personeli (hostes)", Area("İstanbul", "Beşiktaş", "Sarıyer"),
            _ => Details(ListingType.HostessWanted, experience: Experience.None),
            At(7), At(17), route: "Etiler – İstinye", salaryMin: 23000, salaryMax: 26000,
            description: "Çocuklarla iletişimi güçlü ekip arkadaşı arıyoruz."), Featured: true),

        // Aracımla iş arıyorum
        new("l-10", "u-driver", DemoKind.Approved, 1, 5, Request(
            "Pendik çıkışlı 16 kişilik aracımla iş arıyorum", Area("İstanbul", "Pendik", "Kartal", "Tuzla"),
            _ => Details(ListingType.VehicleSeeking, vehicle: new(VehicleType.Minibus, 16, 2020), experience: Experience.FivePlus),
            At(8, 30), At(18, 30), description: "Boş saatlerim 08:30 sonrası. Araç bakımlı ve klimalı.")),
        new("l-11", "u-murat", DemoKind.Approved, 4, 1, Request(
            "2023 model midibüs ile personel servisi yapılır", Area("İstanbul", "Esenyurt", "Büyükçekmece"),
            _ => Details(ListingType.VehicleSeeking, vehicle: new(VehicleType.Midibus, 27, 2023), experience: Experience.ThreeToFive),
            At(6), At(23), salaryMin: 75000), Featured: true),
        new("l-12", "u-ibrahim", DemoKind.Approved, 6, 2, Request(
            "46 kişilik otobüsümle Gebze bölgesinde iş arıyorum", Area("Kocaeli", "Gebze", "Darıca", "Çayırova"),
            _ => Details(ListingType.VehicleSeeking, vehicle: new(VehicleType.Bus, 46, 2018), experience: Experience.FivePlus),
            At(9), At(16))),

        // Şoförüm, iş arıyorum
        new("l-13", "u-hasan", DemoKind.Approved, 2, 3, Request(
            "D1 ehliyetli şoförüm, tam gün çalışabilirim", Area("İstanbul", "Bağcılar", "Bahçelievler"),
            _ => Details(ListingType.DriverSeeking, licenseClasses: [LicenseClass.B, LicenseClass.D1], hasSrc: true, hasPsychotechnic: true, experience: Experience.OneToThree),
            At(6), At(19), salaryMin: 40000)),
        new("l-14", "u-driver", DemoKind.Approved, 18, 4, Request(
            "Hafta sonu transfer işlerinde şoförlük", Area("İstanbul", "Pendik"),
            _ => Details(ListingType.DriverSeeking, licenseClasses: [LicenseClass.D1], hasSrc: true, hasPsychotechnic: true, experience: Experience.FivePlus),
            At(9), At(20), days: [WorkDay.Saturday, WorkDay.Sunday])),

        // Hostesim, iş arıyorum
        new("l-15", "u-hostess", DemoKind.Approved, 3, 5, Request(
            "Anadolu yakasında okul servisi hostesliği", Area("İstanbul", "Kadıköy", "Ataşehir", "Üsküdar"),
            _ => Details(ListingType.HostessSeeking, experience: Experience.OneToThree),
            At(6, 30), At(17, 30), salaryMin: 22000)),
        new("l-16", "u-ayse", DemoKind.Approved, 7, 1, Request(
            "Deneyimli servis hostesiyim", Area("Ankara", "Çankaya", "Yenimahalle"),
            _ => Details(ListingType.HostessSeeking, experience: Experience.ThreeToFive),
            At(7), At(16), allowWhatsApp: false)),

        // Onay bekleyenler (en eskisi ilk sırada). Gönderim zamanı mock'taki gibi: 1 gün 3 saat, 5 saat, 1 saat önce.
        new("l-17", "u-company", DemoKind.Pending, 0, 0, Request(
            "Kadıköy – Kozyatağı personel servisi için minibüs aranıyor", Area("İstanbul", "Kadıköy"),
            _ => Details(ListingType.VehicleWanted, vehicleType: VehicleType.Minibus, passengerCapacity: 16),
            At(7), At(18), destination: Area("İstanbul", "Ataşehir"), salaryMin: 50000, salaryMax: 60000,
            description: "Sabah toplama, akşam dağıtım. Klimalı araç tercih edilir."),
            SubmittedAgo: TimeSpan.FromHours(27)),
        new("l-18", "u-ayse", DemoKind.Pending, 0, 0, Request(
            "Çankaya bölgesinde okul servisi hostesliği yaparım", Area("Ankara", "Çankaya"),
            _ => Details(ListingType.HostessSeeking, experience: Experience.ThreeToFive),
            At(6, 30), At(16, 30)),
            SubmittedAgo: TimeSpan.FromHours(5)),
        new("l-19", "u-murat", DemoKind.Pending, 0, 0, Request(
            "27 kişilik midibüsle öğrenci servisi yapılır", Area("İstanbul", "Esenyurt", "Avcılar"),
            _ => Details(ListingType.VehicleSeeking, vehicle: new(VehicleType.Midibus, 27, 2023), experience: Experience.ThreeToFive),
            At(6, 30), At(17)),
            SubmittedAgo: TimeSpan.FromHours(1)),

        // Reddedilmiş: sahibine sebebiyle bildirilmiş (Şoför demo).
        new("l-20", "u-driver", DemoKind.Rejected, 0, 0, Request(
            "16 kişilik aracımla fabrika servisi yapılır", Area("İstanbul", "Tuzla"),
            _ => Details(ListingType.VehicleSeeking, vehicle: new(VehicleType.Minibus, 16, 2020), experience: Experience.FivePlus),
            At(7), At(19), salaryMin: 250000),
            SubmittedAgo: TimeSpan.FromDays(2)),
    ];

    private static readonly HashSet<Guid> DemoListingIds = Listings.Select(l => DemoIds.For("listing:" + l.Key)).ToHashSet();
}

/// <summary>Anahtardan türetilen sabit kimlik (RFC 9562 sürüm 8: özel). Aynı anahtar her veritabanında aynı Guid'i verir; tohumlama bu yüzden idempotenttir.</summary>
internal static class DemoIds
{
    public static Guid For(string key)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes("servis-ilan-demo:" + key))[..16];
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x80);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes, bigEndian: true);
    }
}
