namespace ServisIlan.Api.Domain;

// Üye adları PascalCase'dir; tel ve veritabanı adı camelCase'e çevrilir ve lib/models/enums.dart
// içindeki Dart adlarıyla BİREBİR aynı olmak zorundadır (bir test Dart dosyasını okuyup karşılaştırır).

/// <summary>Hesap türü (rol).</summary>
public enum UserRole { Company, Driver, Hostess }

/// <summary>Yönetim yetkisi. Ayrı hesap türü değildir; normal hesaba bağlı ek yetkidir.</summary>
public enum StaffRole { None, Moderator, Admin }

/// <summary>Hesap durumu. Engellenen ve silinen hesabın anahtarları geçersizdir.</summary>
public enum UserStatus { Active, Blocked, Deleted }

public enum ListingType { VehicleWanted, DriverWanted, HostessWanted, VehicleSeeking, DriverSeeking, HostessSeeking }

public enum VehicleType { Minibus, Midibus, Bus, Vip, Car, Other }

public enum LicenseClass { B, D1, D, E }

public enum Experience { None, UnderOneYear, OneToThree, ThreeToFive, FivePlus }

public enum WorkDay { Monday, Tuesday, Wednesday, Thursday, Friday, Saturday, Sunday }

/// <summary>İlan sahibinin yayın tercihi (onay durumundan bağımsız).</summary>
public enum ListingStatus { Published, Unpublished }

/// <summary>Yetkili kararı. Yalnızca Approved ilan herkese açık listelerde görünür.</summary>
public enum ModerationStatus { Pending, Approved, Rejected }

public enum NotificationType
{
    NewListing,
    SavedSearchMatch,
    ExpiringSoon,
    ContactReceived,
    ListingApproved,
    ListingRejected,
    StaffRoleChanged,
}

public enum ReportReason { Misleading, Inappropriate, Spam, Fraud, Other }

/// <summary>Başlangıç saatine göre zaman dilimi (lib/models/search_filter.dart TimeBand).</summary>
public enum TimeBand { Morning, Day, Evening, Night }

/// <summary>Gönderilen SMS'in türü. Şimdilik yalnızca doğrulama kodu.</summary>
public enum SmsKind { Otp }

/// <summary>
/// SMS gönderim sonucu: Queued (hak alındı, gönderim sürüyor), Sent, Failed (sağlayıcı hatası),
/// Blocked (kötüye kullanım sınırına takıldı ya da gönderimden önceki adım (kod kaydı) başarısız oldu: SMS HİÇ gönderilmedi, hiçbir sayaca
/// girmez), Suppressed (sınırlardan geçti ama engelli hesap/numara
/// olduğu için SMS gönderilmedi: telefon ve ağ sayaçlarına girer ki yanıt diğer numaralardan ayırt edilemesin; genel
/// harcama ve dönüşüm sayaçlarına GİRMEZ).
/// </summary>
public enum SmsSendResult { Queued, Sent, Failed, Blocked, Suppressed }
