using System.Text;
using Npgsql;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Audit;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// İlan onay kuyruğu, karar (onay/red) ve yayındaki ilanı kaldırma. Kurallar istemci mock'uyla (mock_moderation_repository.dart) ve README
/// "Sunucuda zorunlu kurallar" ile aynıdır. Karar, sahibine bildirim ve denetim kaydı AYNI SaveChanges'te yazılır (tek işlem).
/// Eşzamanlı çift karar: ilanın xmin sürümü (eşzamanlılık belirteci) yüzünden yalnızca biri kazanır, diğeri 409 alır.
/// </summary>
public sealed class ModerationService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    INotificationService notifications,
    Paging paging,
    ReviewSightings sightings,
    SavedSearchAlerts alerts)
{
    private const string PendingStatus = "pending";

    /// <summary>İstemci mock'uyla aynı: yayında (kullanıcının geri çekmediği) onay bekleyenler, kendi ilanları hariç. Engelli sahibin ilanı kuyruğa girmez.</summary>
    private IQueryable<Listing> Queue(Guid reviewerId) =>
        db.Listings.Where(l =>
            l.Moderation == ModerationStatus.Pending &&
            l.Status == ListingStatus.Published &&
            l.OwnerId != reviewerId &&
            l.Owner!.Status == UserStatus.Active);

    /// <summary>
    /// Varsayılan sıra en eskiden yeniye (kararlı: aynı anda gelenlerde kimlik sırası); <c>order=newest</c> tersine çevirir.
    /// Sayfa başına en çok Abuse:Http:MaxListLimit (200) satır; <c>limit</c>/<c>offset</c> ile kuyruğun devamı okunur.
    /// </summary>
    public async Task<List<ListingResponse>> PendingAsync(string? status, int? limit, int? offset, string? order, CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        if (!string.IsNullOrWhiteSpace(status) && !string.Equals(status, PendingStatus, StringComparison.Ordinal))
        {
            // Sessizce başka bir liste döndürmek yerine açıkça reddedilir (yalnızca bekleyenler listelenir).
            throw ApiException.Validation("Yalnızca onay bekleyen ilanlar (status=pending) listelenebilir.");
        }

        var page = QueuePage.From(paging, limit, offset, order);
        var queue = Queue(reviewerId).AsNoTracking();
        var ordered = page.Newest
            ? queue.OrderByDescending(l => l.SubmittedAt).ThenByDescending(l => l.Id)
            : queue.OrderBy(l => l.SubmittedAt).ThenBy(l => l.Id);
        var rows = await ordered.Skip(page.Skip).Take(page.Take).ToListAsync(cancellationToken);
        return ListingMapper.ToResponses(rows, _ => true);
    }

    public async Task<PendingCountResponse> CountAsync(CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        return new PendingCountResponse(await Queue(reviewerId).CountAsync(cancellationToken));
    }

    public async Task<ListingResponse> ApproveAsync(Guid id, ApproveRequest? request, CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        var listing = await LoadForDecisionAsync(id, reviewerId, request?.SubmittedAt, cancellationToken);
        var reviewerName = await ReviewerNameAsync(reviewerId, cancellationToken);
        var now = clock.GetUtcNow();

        ListingLifecycle.Approve(listing, now, reviewerId, reviewerName);
        notifications.Create(
            listing.OwnerId,
            NotificationType.ListingApproved,
            NotificationMessages.ApprovedTitle,
            listing.Status == ListingStatus.Published
                ? NotificationMessages.Approved(listing.Title)
                : NotificationMessages.ApprovedWhileUnpublished(listing.Title),
            listing.Id,
            now);
        db.Audit(clock, reviewerId, "listing.approve", "listing", listing.Id, new { ownerId = listing.OwnerId });

        await SaveDecisionAsync(listing.Id, ModerationStatus.Pending, cancellationToken);
        await sightings.ForgetAsync(listing.Id, cancellationToken);
        await alerts.TryNotifyAsync(listing.Id);
        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    public async Task<ListingResponse> RejectAsync(Guid id, RejectRequest? request, CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        // Önce sebep (mock sırası): geçersiz sebep, ilanın durumundan bağımsız 400'dür.
        var reason = CleanReason(request?.Reason);
        var listing = await LoadForDecisionAsync(id, reviewerId, request?.SubmittedAt, cancellationToken);
        var reviewerName = await ReviewerNameAsync(reviewerId, cancellationToken);
        var now = clock.GetUtcNow();

        // SubmittedAt, Status, PublishedAt ve ExpiresAt değişmez (onaylanmayan ilanda yer tutucudur).
        MarkRejected(listing, reason, now, reviewerId, reviewerName);
        // İçerik yayından kalktı: önceki yayından kalan açık şikâyetler de kapanır. (Onay kapatmaz: onaylayan şikâyeti görmez.)
        await ReportReviewService.ResolveOpenAsync(db, listing.Id, now, until: null, cancellationToken);
        notifications.Create(
            listing.OwnerId,
            NotificationType.ListingRejected,
            NotificationMessages.RejectedTitle,
            NotificationMessages.Rejected(listing.Title, reason),
            listing.Id,
            now);
        db.Audit(clock, reviewerId, "listing.reject", "listing", listing.Id, new { ownerId = listing.OwnerId, reason });

        await SaveDecisionAsync(listing.Id, ModerationStatus.Pending, cancellationToken);
        await sightings.ForgetAsync(listing.Id, cancellationToken);
        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    /// <summary>
    /// Onaylı ilanı yayından kaldırır. Yeni bir durum yoktur: ilan reddedilmiş olur (herkese açık listelerden kalkar), sahibi
    /// düzeltip yeniden onaya gönderebilir. Sıra: sebep 400, yok 404, kendi ilanı 403, onaylı değil 409, görülen sürüm eski 409.
    /// </summary>
    public async Task<ListingResponse> RemoveAsync(Guid id, RemoveRequest? request, CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        var reason = CleanReason(request?.Reason);
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.Id == id, cancellationToken)
            ?? throw ApiException.NotFound("İlan bulunamadı.");
        if (listing.OwnerId == reviewerId)
        {
            throw ApiException.Forbidden("Kendi ilanınızı bu yolla kaldıramazsınız.");
        }

        if (listing.Moderation != ModerationStatus.Approved)
        {
            throw ApiException.Conflict(ErrorCodes.InvalidState, "Yalnızca onaylanmış ilan yayından kaldırılabilir.");
        }

        if (request?.SubmittedAt is { } seen && !SameInstant(seen, listing.SubmittedAt))
        {
            throw ChangedWhileReviewing();
        }

        var reviewerName = await ReviewerNameAsync(reviewerId, cancellationToken);
        var now = clock.GetUtcNow();
        MarkRejected(listing, reason, now, reviewerId, reviewerName);
        await ReportReviewService.ResolveOpenAsync(db, listing.Id, now, until: null, cancellationToken);
        notifications.Create(
            listing.OwnerId,
            NotificationType.ListingRejected,
            NotificationMessages.RemovedTitle,
            NotificationMessages.Removed(listing.Title, reason),
            listing.Id,
            now);
        db.Audit(clock, reviewerId, "listing.remove", "listing", listing.Id, new { ownerId = listing.OwnerId, reason });

        await SaveDecisionAsync(listing.Id, ModerationStatus.Approved, cancellationToken);
        return ListingMapper.ToResponse(listing, includeReview: true);
    }

    // ---- Yardımcılar ---------------------------------------------------------------------------------------------------

    private static void MarkRejected(Listing listing, string reason, DateTimeOffset now, Guid reviewerId, string reviewerName)
    {
        listing.Moderation = ModerationStatus.Rejected;
        listing.RejectionReason = reason;
        listing.ReviewedAt = now;
        listing.ReviewedByName = reviewerName;
        listing.ReviewedById = reviewerId;
    }

    /// <summary>Politika zaten yalnızca yetkiliyi alır; servis de kendini korur (başka bir çağıran politikayı atlamasın).</summary>
    private Guid RequireStaff()
    {
        if (!current.IsStaff)
        {
            throw ApiException.Forbidden();
        }

        return current.RequiredUserId;
    }

    /// <summary>
    /// Red sebebi: kırp, 5-300 karakter, telefon numarası yok (README "Onay akışı"; istemci validateRejectionReason).
    /// Uzunluk NFC normalleştirmeden SONRA ölçülür (sütun 300): normalleşince uzayan metin sütunu aşmasın.
    /// </summary>
    internal static string CleanReason(string? value)
    {
        var reason = (value ?? string.Empty).Trim().Normalize(NormalizationForm.FormC);
        if (reason.Length < ListingRules.RejectionReasonMinLength)
        {
            throw ApiException.BadRequest(ErrorCodes.InvalidReason, $"Sebep en az {ListingRules.RejectionReasonMinLength} karakter olmalı.");
        }

        if (reason.Length > ListingRules.RejectionReasonMaxLength)
        {
            throw ApiException.BadRequest(ErrorCodes.InvalidReason, $"Sebep en fazla {ListingRules.RejectionReasonMaxLength} karakter olabilir.");
        }

        if (PhoneTextGuard.ContainsPhone(reason))
        {
            throw ApiException.BadRequest(ErrorCodes.InvalidReason, "Sebepte telefon numarası bulunamaz.");
        }

        return reason;
    }

    /// <summary>
    /// Karar verilecek ilanı İZLENEN kayıt olarak getirir (xmin değeri kayıtla birlikte okunur). Mock sırası: bulunamadı (404),
    /// kendi ilanı (403), onay beklemiyor (409 invalid_state); ek olarak yetkilinin gördüğü sürüm eskidiyse 409 conflict.
    /// Görülen sürüm, istemci göndermişse <c>submittedAt</c>; göndermemişse (yayındaki uygulama) ilan detayını son açtığı andaki
    /// sürümdür (<see cref="ReviewSightings"/>). İkisi de yoksa denetim yapılamaz.
    /// </summary>
    private async Task<Listing> LoadForDecisionAsync(Guid id, Guid reviewerId, DateTimeOffset? seenSubmittedAt, CancellationToken cancellationToken)
    {
        var listing = await db.Listings.FirstOrDefaultAsync(l => l.Id == id, cancellationToken)
            ?? throw ApiException.NotFound("İlan bulunamadı.");
        if (listing.OwnerId == reviewerId)
        {
            throw ApiException.Forbidden("Kendi ilanınızı onaylayamaz ya da reddedemezsiniz.");
        }

        if (listing.Moderation != ModerationStatus.Pending)
        {
            throw AlreadyDecided();
        }

        var version = seenSubmittedAt ?? await sightings.LastSeenAsync(reviewerId, id, cancellationToken);
        if (version is { } seen && !SameInstant(seen, listing.SubmittedAt))
        {
            throw ChangedWhileReviewing();
        }

        return listing;
    }

    /// <summary>JSON gidiş dönüşünde ve PostgreSQL mikrosaniye duyarlığında oluşan ufak farkları yok sayar.</summary>
    private static bool SameInstant(DateTimeOffset a, DateTimeOffset b) => (a - b).Duration() < TimeSpan.FromMilliseconds(1);

    private static ApiException AlreadyDecided() => ApiException.Conflict(ErrorCodes.InvalidState, "Bu ilan zaten değerlendirildi.");

    private static ApiException ChangedWhileReviewing() =>
        ApiException.Conflict(ErrorCodes.Conflict, "İlan siz incelerken güncellendi. Lütfen ilanı yeniden inceleyin.");

    /// <summary>Kısa ad ("Zeynep A."). Adı boş bir yetkili için sabit bir etiket: karar bilgisi hiç yazılmamış gibi görünmesin.</summary>
    private async Task<string> ReviewerNameAsync(Guid reviewerId, CancellationToken cancellationToken)
    {
        var fullName = await db.Users.AsNoTracking().Where(u => u.Id == reviewerId).Select(u => u.FullName).FirstOrDefaultAsync(cancellationToken);
        var name = NameMasker.Mask(fullName);
        return string.IsNullOrWhiteSpace(name) ? "Yetkili" : name;
    }

    /// <summary>
    /// İlan, bildirim ve denetim kaydı tek işlemde yazılır. İlan okunduktan sonra başkası değiştirdiyse (ikinci yetkili, sahibin düzenlemesi
    /// ya da silmesi) UPDATE 0 satır etkiler: işlem geri alınır, bildirim ve denetim de yazılmaz.
    /// </summary>
    private async Task SaveDecisionAsync(Guid listingId, ModerationStatus expected, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || IsMissingParent(exception))
        {
            db.ChangeTracker.Clear();
            var moderation = await db.Listings.AsNoTracking()
                .Where(l => l.Id == listingId)
                .Select(l => (ModerationStatus?)l.Moderation)
                .FirstOrDefaultAsync(cancellationToken);
            throw moderation switch
            {
                null => ApiException.NotFound("İlan bulunamadı."),
                _ when moderation == expected => ChangedWhileReviewing(),
                _ => AlreadyDecided(),
            };
        }
    }

    /// <summary>
    /// Sahibi ilanı siz yazarken sildiyse, bildirimin ilan bağlantısı (yabancı anahtar) yazılamaz: bu da "ilan artık yok" demektir.
    /// (Silme satırı kilitler; bildirimi önce yazan komut kilidi bekler ve silme tamamlanınca 23503 alır.)
    /// </summary>
    private static bool IsMissingParent(DbUpdateException exception) =>
        exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation };
}
