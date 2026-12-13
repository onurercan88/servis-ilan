using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Bildirim yazma yolu (tek kapı). Kayıt bağlama EKLENİR, kaydedilmez: bildirim, onu doğuran iş değişikliğiyle AYNI
/// SaveChanges'te yazılsın (karar verildi ama bildirim yok ya da tersi olmasın). Metinler <see cref="NotificationMessages"/>'tadır.
/// </summary>
public interface INotificationService
{
    /// <param name="listingId">Dokununca gidilecek ilan; yoksa null.</param>
    /// <param name="createdAt">Verilmezse şimdi (TimeProvider).</param>
    Notification Create(Guid userId, NotificationType type, string title, string body, Guid? listingId = null, DateTimeOffset? createdAt = null);
}

public sealed class NotificationService(AppDbContext db, TimeProvider clock) : INotificationService
{
    private const int MaxTitle = 200;
    private const int MaxBody = 1000;

    public Notification Create(Guid userId, NotificationType type, string title, string body, Guid? listingId = null, DateTimeOffset? createdAt = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(title);
        ArgumentException.ThrowIfNullOrWhiteSpace(body);

        var notification = new Notification
        {
            UserId = userId,
            Type = type,
            // Sütun sınırını aşan metin kaydı düşürmesin (ilan başlığı 200, sebep 300 karakterdir; yine de güvenlik payı).
            Title = Truncate(title, MaxTitle),
            Body = Truncate(body, MaxBody),
            ListingId = listingId,
            CreatedAt = createdAt ?? clock.GetUtcNow(),
        };
        db.Notifications.Add(notification);
        return notification;
    }

    private static string Truncate(string value, int max) => value.Length <= max ? value : value[..(max - 1)] + "…";
}

/// <summary>
/// Bildirim metinleri (README "Onay akışı" tablosu ve istemci mock'uyla BİREBİR: lib/repositories/mock/mock_moderation_repository.dart,
/// mock_listing_repositories.dart). Tırnaklar tipografiktir (“ ”).
/// </summary>
public static class NotificationMessages
{
    public const string ApprovedTitle = "İlanınız onaylandı";
    public const string RejectedTitle = "İlanınız onaylanmadı";
    public const string RemovedTitle = "İlanınız yayından kaldırıldı";
    public const string ExpiringTitle = "İlanınızın süresi dolmak üzere";
    public const string ModeratorGrantedTitle = "Moderatör yetkisi verildi";
    public const string ModeratorRevokedTitle = "Moderatör yetkiniz kaldırıldı";
    public const string SearchMatchTitle = "Aramanıza uygun yeni ilan";
    public const string SearchMatchesTitle = "Aramanıza uygun yeni ilanlar";

    public static string SearchMatch(string listingTitle) => $"“{listingTitle}” ilanı yayında.";

    /// <summary>Önceki eşleşme bildirimi henüz okunmadıysa yenisi eklenmez, o güncellenir.</summary>
    public static string SearchMatches(string listingTitle) =>
        $"Birden fazla yeni ilan aramanıza uyuyor. Sonuncusu: “{listingTitle}”";

    /// <summary>İlan yayında: "“…” ilanınız yayına alındı. 14 gün görünecek."</summary>
    public static string Approved(string listingTitle) =>
        $"“{listingTitle}” ilanınız yayına alındı. {ListingRules.Lifetime.Days} gün görünecek.";

    /// <summary>
    /// Sahibi ilanı onay beklerken yayından kaldırmışsa "yayına alındı" demek doğru olmaz (mock bu durumu hiç üretmez,
    /// çünkü kuyrukta yalnızca yayındaki ilanlar vardır; kimlikle doğrudan karar verilirse buraya düşer).
    /// </summary>
    public static string ApprovedWhileUnpublished(string listingTitle) =>
        $"“{listingTitle}” ilanınız onaylandı ancak şu an yayından kaldırılmış durumda. Yayınladığınızda {ListingRules.Lifetime.Days} gün görünecek.";

    public static string Rejected(string listingTitle, string reason) =>
        $"“{listingTitle}” ilanınız onaylanmadı. Sebep: {reason}";

    public static string Removed(string listingTitle, string reason) =>
        $"“{listingTitle}” ilanınız yayından kaldırıldı. Sebep: {reason}";

    public const string ModeratorGrantedBody =
        "Artık bekleyen ilanları onaylayabilir ya da reddedebilirsiniz. Hesabım ekranında Yönetim bölümü açıldı.";

    public const string ModeratorRevokedBody = "Hesabınızdaki moderatör yetkisi bir yönetici tarafından kaldırıldı.";

    /// <summary>İstemci mock'u gövdeye yalnızca ilan başlığını yazar.</summary>
    public static string Expiring(string listingTitle) => listingTitle;
}
