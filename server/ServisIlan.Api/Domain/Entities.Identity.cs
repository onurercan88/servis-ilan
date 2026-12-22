namespace ServisIlan.Api.Domain;

/// <summary>Kullanıcı hesabı. Telefon özel veridir; ilanlarda yer almaz.</summary>
public class User
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>10 hane, 5XXXXXXXXX. Silinmeyen hesaplar arasında benzersizdir (silinen hesabın numarası yeniden kullanılabilir).</summary>
    public string Phone { get; set; } = "";

    public UserRole Role { get; set; }

    /// <summary>Yetkiyi yalnızca sunucu verir; istemciden gelen değer hiçbir yerde dikkate alınmaz.</summary>
    public StaffRole StaffRole { get; set; } = StaffRole.None;

    public UserStatus Status { get; set; } = UserStatus.Active;

    /// <summary>Firmalarda yetkili adı soyadı.</summary>
    public string FullName { get; set; } = "";

    public string Province { get; set; } = "";
    public string District { get; set; } = "";
    public string? PhotoUrl { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? LastLoginAt { get; set; }

    /// <summary>Kullanım koşullarının kabul zamanı (üyelikte alınır). Aydınlatma metni için onay istenmez; sütun adı eskiden kalmadır.</summary>
    public DateTimeOffset? PrivacyConsentAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public Company? Company { get; set; }
    public Vehicle? Vehicle { get; set; }
    public DriverProfile? Driver { get; set; }
    public HostessProfile? Hostess { get; set; }
}

/// <summary>Firma profili (kullanıcıyla 1-1). Herkese açık alanlar; telefon içermez.</summary>
public class Company
{
    /// <summary>İlanlarda görünen firma kimliği (kullanıcı kimliğinden ayrıdır).</summary>
    public Guid Id { get; set; } = Guid.CreateVersion7();

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public string Name { get; set; } = "";

    /// <summary>Yetkili adı soyadı. Yalnızca firma sahibinin kendi profilinde gösterilir.</summary>
    public string ContactName { get; set; } = "";

    public string Province { get; set; } = "";
    public string District { get; set; } = "";
    public string? LogoUrl { get; set; }
}

/// <summary>Şoför/araç sahibinin aracı (kullanıcıyla 1-1; yoksa kayıt yoktur).</summary>
public class Vehicle
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public VehicleType Type { get; set; }
    public int Capacity { get; set; }
    public int ModelYear { get; set; }
}

/// <summary>Şoför profili (kullanıcıyla 1-1). Aracı varsa <see cref="User.Vehicle"/> ayrı satırdır.</summary>
public class DriverProfile
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public LicenseClass[] LicenseClasses { get; set; } = [];
    public bool HasSrc { get; set; }
    public bool HasPsychotechnic { get; set; }
    public Experience Experience { get; set; }
}

/// <summary>Hostes profili (kullanıcıyla 1-1).</summary>
public class HostessProfile
{
    public Guid UserId { get; set; }
    public User? User { get; set; }

    public string PreferredProvince { get; set; } = "";

    /// <summary>Boş dizi "ilin tamamı" demektir.</summary>
    public string[] PreferredDistricts { get; set; } = [];

    public Experience Experience { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
}

/// <summary>Oturum anahtarı. Anahtarın kendisi saklanmaz, yalnızca SHA-256 özeti.</summary>
public class AuthToken
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>SHA-256 (32 bayt). Benzersiz.</summary>
    public byte[] TokenHash { get; set; } = [];

    public Guid UserId { get; set; }
    public User? User { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset LastUsedAt { get; set; }

    /// <summary>Kayan süre: her gün kullanımda ileri alınır.</summary>
    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset? RevokedAt { get; set; }
}

/// <summary>SMS doğrulama kodu isteği. Kod düz saklanmaz, anahtarlı HMAC özeti saklanır.</summary>
public class OtpChallenge
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>10 hane normalleştirilmiş telefon. Kısa ömürlüdür; bakım işi süresi dolanları siler.</summary>
    public string Phone { get; set; } = "";

    /// <summary>HMAC-SHA256 (32 bayt).</summary>
    public byte[] CodeHash { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }

    /// <summary>Yanlış deneme sayısı.</summary>
    public int Attempts { get; set; }

    /// <summary>
    /// Kod doğru girildiyse ilk doğrulama zamanı (hesap bulunmasa bile). SMS dönüşüm oranını (devre kesici)
    /// ölçmek içindir; kodun tüketilmesi <see cref="UsedAt"/> ile ayrıdır.
    /// </summary>
    public DateTimeOffset? VerifiedAt { get; set; }

    /// <summary>Kullanıldıysa zamanı (tek kullanımlık).</summary>
    public DateTimeOffset? UsedAt { get; set; }
}
