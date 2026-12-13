namespace ServisIlan.Api.Domain;

/// <summary>Yetkili işlemlerinin denetim kaydı (karar, yetki değişikliği, admin ataması...).</summary>
public class AuditLog
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>İşlemi yapan; hesabı silinirse NULL olur. Sistem işlemlerinde de NULL'dır.</summary>
    public Guid? ActorId { get; set; }

    public User? Actor { get; set; }

    /// <summary>Noktalı eylem adı: "listing.approve", "user.staff_role_changed"...</summary>
    public string Action { get; set; } = "";

    /// <summary>Hedef türü: "listing", "user"...</summary>
    public string TargetType { get; set; } = "";

    public string? TargetId { get; set; }
    public DateTimeOffset At { get; set; }

    /// <summary>Ek ayrıntı, jsonb (telefon, kod, anahtar gibi sır YAZILMAZ).</summary>
    public string? Detail { get; set; }
}

/// <summary>Yüklenen dosyanın kaydı. Hiçbir kayda bağlanmayan dosyalar bakım işiyle temizlenir.</summary>
public class UploadedFile
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>Diskteki ad (üretilmiş; kullanıcı adı DEĞİL), ör. "0195...c1.jpg".</summary>
    public string FileName { get; set; } = "";

    /// <summary>Yükleyen; üyelik sırasında oturum yoksa NULL (anonim yükleme).</summary>
    public Guid? OwnerId { get; set; }

    public User? Owner { get; set; }

    public long SizeBytes { get; set; }
    public string ContentType { get; set; } = "";

    /// <summary>Anonim yüklemede ağ başına kota için (IClientNetwork.Key).</summary>
    public string? Network { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>Bir kayda (profil görseli, logo) bağlandıysa zamanı; NULL ise sahipsiz sayılır.</summary>
    public DateTimeOffset? AttachedAt { get; set; }
}

/// <summary>
/// SMS gönderim kaydı. DÜZ TELEFON YOKTUR: yalnızca Auth:Secret'tan türetilen anahtarla HMAC özeti
/// saklanır. Hem kötüye kullanım sayaçlarının (IUsageLimiter) hem denetimin kaynağıdır.
/// </summary>
public class SmsSendLog
{
    public Guid Id { get; set; } = Guid.CreateVersion7();

    /// <summary>HMAC-SHA256(telefon) onaltılık (64 karakter).</summary>
    public string PhoneHash { get; set; } = "";

    /// <summary>İstemci ağı: IPv4 için "a.b.c.d/32", IPv6 için "xxxx:xxxx:xxxx:xxxx::/64".</summary>
    public string Network { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
    public SmsKind Kind { get; set; } = SmsKind.Otp;
    public SmsSendResult Result { get; set; }

    /// <summary>Engellendiyse hangi kural; başarısızsa kısa neden (sır içermez).</summary>
    public string? Reason { get; set; }

    /// <summary>Sağlayıcının mesaj kimliği (teslim raporu eşlemesi için).</summary>
    public string? ProviderMessageId { get; set; }

    public Guid? ChallengeId { get; set; }
}

/// <summary>Sabit pencereli kota sayacı (IQuotaCounter). Bakım işi süresi dolan satırları siler.</summary>
public class UsageCounter
{
    public string Bucket { get; set; } = "";
    public string Subject { get; set; } = "";
    public DateTimeOffset WindowStart { get; set; }
    public int Count { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
}

/// <summary>
/// Süreli engel: bir ağın SMS isteklerinin ya da bir telefonun kod doğrulamasının belirli süre reddedilmesi.
/// Anahtar türleri: "sms.net:&lt;ağ&gt;" (ağ eşiği aşıldı), "otp.lock:&lt;telefon özeti&gt;" (çok yanlış deneme).
/// Telefon ya da ağ düz yazılmaz: telefon HMAC özetidir, ağ zaten /32 ya da /64 öneki anahtarıdır.
/// </summary>
public class AbuseBlock
{
    public string Key { get; set; } = "";

    public DateTimeOffset BlockedUntil { get; set; }

    /// <summary>Hangi kural engelledi (örn. "sms.network.hour"); sır içermez.</summary>
    public string Reason { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }
}
