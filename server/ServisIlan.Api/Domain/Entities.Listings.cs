namespace ServisIlan.Api.Domain;

/// <summary>
/// İlan. Sık süzülen alanlar ayrı indeksli sütunlardır; tipe özgü ayrıntılar jsonb <see cref="Details"/>
/// içindedir. Telefon numarası bilerek yoktur (sahibin kullanıcı kaydındadır).
/// </summary>
public class Listing
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid OwnerId { get; set; }
    public User? Owner { get; set; }

    public Guid? CompanyId { get; set; }
    public Company? Company { get; set; }

    /// <summary>Denormalize: firmada firma adı, bireyde "Ad S.". Ad/görsel değişince <c>ListingOwnerSync</c> günceller.</summary>
    public string OwnerName { get; set; } = "";

    public string? OwnerImageUrl { get; set; }

    public ListingType Type { get; set; }
    public ListingStatus Status { get; set; } = ListingStatus.Published;
    public bool IsFeatured { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Onay beklerken ve reddedilmişken NULL olabilir (API yanıtında yer tutucu dönülür).</summary>
    public DateTimeOffset? PublishedAt { get; set; }

    /// <summary>Onay anında + 14 gün. Onay beklerken ve reddedilmişken NULL olabilir.</summary>
    public DateTimeOffset? ExpiresAt { get; set; }

    // Onay akışı
    public ModerationStatus Moderation { get; set; } = ModerationStatus.Pending;
    public string? RejectionReason { get; set; }

    /// <summary>En son onaya gönderilme zamanı (yeni ya da düzenlenip yeniden gönderilen ilan).</summary>
    public DateTimeOffset SubmittedAt { get; set; }

    /// <summary>Arama alarmları bu ilan için işlendiyse zamanı; ilan yalnızca bir kez duyurulur.</summary>
    public DateTimeOffset? AlertedAt { get; set; }

    public DateTimeOffset? ReviewedAt { get; set; }

    /// <summary>Kararı veren yetkilinin herkese açık adı ("Zeynep A.").</summary>
    public string? ReviewedByName { get; set; }

    public Guid? ReviewedById { get; set; }
    public User? ReviewedBy { get; set; }

    // İçerik
    public string Title { get; set; } = "";
    public string RouteNote { get; set; } = "";
    public string Description { get; set; } = "";

    /// <summary>Çalışma bölgesi; araç aranan ilanlarda "Nereden".</summary>
    public string Province { get; set; } = "";

    /// <summary>Boş dizi ilin tamamı demektir.</summary>
    public string[] Districts { get; set; } = [];

    /// <summary>Güzergâhlı ilanda "Nereye"; yoksa NULL.</summary>
    public string? DestinationProvince { get; set; }

    public string[] DestinationDistricts { get; set; } = [];

    public WorkDay[] WorkDays { get; set; } = [];
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }

    /// <summary>Başlangıç saatinden türetilir (<see cref="TimeBands.FromStart"/>); aramada süzülür.</summary>
    public TimeBand TimeBand { get; set; }

    public int? SalaryMin { get; set; }
    public int? SalaryMax { get; set; }

    public bool AllowCall { get; set; }
    public bool AllowWhatsApp { get; set; }

    // Aramada süzülen, tipe özgü alanlardan çıkarılan sütunlar (Details ile tutarlı yazılmalıdır).
    public VehicleType? VehicleType { get; set; }
    public int? Capacity { get; set; }
    public Experience? Experience { get; set; }

    /// <summary>Tipe özgü ayrıntılar (README "details" nesnesi), jsonb. JsonDefaults.Options ile yazılır.</summary>
    public string Details { get; set; } = "{}";

    /// <summary>
    /// Katlanmış (TurkishText.Fold) arama metni: başlık, ilan türü, bölgeler, güzergâh notu, açıklama, araç türü.
    /// İlan sahibinin adı BURADA değildir (ad değişince ListingOwnerSync tek sorguyla güncelleyebilsin diye
    /// <see cref="OwnerSearch"/> alanındadır); arama ikisini birleştirir.
    /// </summary>
    public string SearchText { get; set; } = "";

    /// <summary>Katlanmış (TurkishText.Fold) <see cref="OwnerName"/>. Ad değişince ListingOwnerSync birlikte günceller.</summary>
    public string OwnerSearch { get; set; } = "";

    /// <summary>Eşzamanlılık sürümü: PostgreSQL xmin sistem sütunu. Çakışmada 409 conflict.</summary>
    public uint Version { get; set; }
}

public class Favorite
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public Guid ListingId { get; set; }
    public Listing? Listing { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

public class Notification
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public NotificationType Type { get; set; }
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>İlana derin bağlantı; ilan silinince NULL olur.</summary>
    public Guid? ListingId { get; set; }

    public Listing? Listing { get; set; }

    public bool IsRead { get; set; }
}

/// <summary>İlan şikâyeti.</summary>
public class ListingReport
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid ListingId { get; set; }
    public Listing? Listing { get; set; }

    /// <summary>Şikâyet eden; hesabı silinirse NULL olur (şikâyet kanıt olarak kalır).</summary>
    public Guid? ReporterId { get; set; }

    public User? Reporter { get; set; }

    public ReportReason Reason { get; set; }
    public string Note { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Yetkili ilgilendiyse (kapattı ya da ilanı kaldırdı) zamanı; NULL ise şikâyet açıktır.</summary>
    public DateTimeOffset? ResolvedAt { get; set; }
}

/// <summary>Arama alarmı: bu süzgece uyan yeni ilan yayına girince sahibine bildirim yazılır.</summary>
public class SavedSearch
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }
    public User? User { get; set; }

    /// <summary>Süzgeç, kanonik JSON (SavedSearchCriteria): aynı süzgeç aynı metni üretir.</summary>
    public string Criteria { get; set; } = "";

    /// <summary>Eşleşmede ön eleme; süzgeçte yoksa null.</summary>
    public ListingType? Type { get; set; }

    public string? Province { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Kullanıcının başka bir kullanıcıyı engellemesi: engelleyen, engellenenin ilanlarını görmez. Tek yönlüdür.</summary>
public class UserBlock
{
    public Guid BlockerId { get; set; }
    public User? Blocker { get; set; }

    public Guid BlockedId { get; set; }
    public User? Blocked { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>
/// Yetkilinin onay bekleyen bir ilanı EN SON hangi sürümüyle gördüğü. İstemci onay/red isteğinde submittedAt göndermediği
/// için "gördüğünden sonra sahibi değiştirdi mi?" sorusu bununla yanıtlanır. Karar verilince silinir.
/// </summary>
public class ReviewSighting
{
    public Guid ReviewerId { get; set; }
    public Guid ListingId { get; set; }

    /// <summary>Gösterilen sürümün onaya gönderilme zamanı.</summary>
    public DateTimeOffset SubmittedAt { get; set; }
}
