using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Audit;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Yetkilinin ilan şikâyetlerini görüp kapatması. Liste yalnızca yayınlanmış (onaylı, sahibi etkin) ilanları taşır:
/// kaldırılan ya da engellenen içerik için yapılacak iş yoktur. Kendi ilanına gelen şikâyet yetkiliye gösterilmez.
/// </summary>
public sealed class ReportReviewService(AppDbContext db, ICurrentUser current, TimeProvider clock, Paging paging)
{
    /// <summary>Yanıtta ilan başına en çok bu kadar (en yeni) şikâyet taşınır; sayı hepsini sayar.</summary>
    public const int ReportsPerListing = 20;

    private IQueryable<ListingReport> Open(Guid reviewerId) =>
        db.ListingReports.Where(r =>
            r.ResolvedAt == null &&
            r.Listing!.Moderation == ModerationStatus.Approved &&
            r.Listing!.Owner!.Status == UserStatus.Active &&
            r.Listing!.OwnerId != reviewerId);

    /// <summary>
    /// Varsayılan sıra: en uzun süredir bekleyen şikâyeti olan ilan önce. <c>order=newest</c> aynı anahtarı (ilanın en eski açık
    /// şikâyetinin tarihi, eşitlikte ilan kimliği) ters çevirir; sayfalar <c>oldest</c> sıralamasının aynasıdır. Sayfa başına en çok
    /// Abuse:Http:MaxListLimit ilan; <c>limit</c>/<c>offset</c> ile kuyruğun devamı okunur.
    /// </summary>
    public async Task<List<ReportedListingResponse>> OpenAsync(int? limit, int? offset, string? order, CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        var page = QueuePage.From(paging, limit, offset, order);
        var summaries = Open(reviewerId)
            .GroupBy(r => r.ListingId)
            .Select(g => new { ListingId = g.Key, Oldest = g.Min(r => r.CreatedAt), Count = g.Count() });
        var ordered = page.Newest
            ? summaries.OrderByDescending(g => g.Oldest).ThenByDescending(g => g.ListingId)
            : summaries.OrderBy(g => g.Oldest).ThenBy(g => g.ListingId);
        var groups = await ordered.Skip(page.Skip).Take(page.Take).ToListAsync(cancellationToken);
        if (groups.Count == 0)
        {
            return [];
        }

        var ids = groups.Select(g => g.ListingId).ToList();
        var listings = await db.Listings.AsNoTracking().Where(l => ids.Contains(l.Id)).ToDictionaryAsync(l => l.Id, cancellationToken);
        var reports = (await Open(reviewerId).AsNoTracking()
                .Where(r => ids.Contains(r.ListingId))
                .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.Id)
                .ToListAsync(cancellationToken))
            .ToLookup(r => r.ListingId);

        // Sayımla okuma arasında silinen ilan listeden düşer.
        return groups
            .Where(g => listings.ContainsKey(g.ListingId))
            .Select(g => new ReportedListingResponse(
                ListingMapper.ToResponse(listings[g.ListingId], includeReview: true),
                g.Count,
                reports[g.ListingId].Take(ReportsPerListing).Select(r => new ReportItemResponse(r.Reason, r.Note, r.CreatedAt)).ToList()))
            .ToList();
    }

    public async Task<PendingCountResponse> CountAsync(CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        return new PendingCountResponse(await Open(reviewerId).Select(r => r.ListingId).Distinct().CountAsync(cancellationToken));
    }

    /// <summary>İlanın açık şikâyetlerini "işlem gerekmiyor" diye kapatır. Kapatılacak şikâyet yoksa hiçbir şey yapılmaz.</summary>
    public async Task DismissAsync(Guid listingId, DismissReportsRequest? request, CancellationToken cancellationToken)
    {
        var reviewerId = RequireStaff();
        var ownerId = await db.Listings.AsNoTracking().Where(l => l.Id == listingId).Select(l => (Guid?)l.OwnerId)
            .FirstOrDefaultAsync(cancellationToken) ?? throw ApiException.NotFound("İlan bulunamadı.");
        if (ownerId == reviewerId)
        {
            throw ApiException.Forbidden("Kendi ilanınıza gelen şikâyeti kapatamazsınız.");
        }

        var count = await ResolveOpenAsync(db, listingId, clock.GetUtcNow(), request?.Until, cancellationToken);
        if (count == 0)
        {
            return;
        }

        db.Audit(clock, reviewerId, "report.dismiss", "listing", listingId, new { count });
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Açık şikâyetleri İZLENEN kayıt olarak kapatır (çağıranın SaveChanges'i ile, kararla aynı işlemde yazılır).
    /// <paramref name="until"/> doluysa ondan sonra gelen şikâyet açık kalır (yetkili onu görmedi).
    /// </summary>
    internal static async Task<int> ResolveOpenAsync(
        AppDbContext db, Guid listingId, DateTimeOffset now, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        var query = db.ListingReports.Where(r => r.ListingId == listingId && r.ResolvedAt == null);
        if (until is { } seen)
        {
            // JSON gidiş dönüşünde ve PostgreSQL mikrosaniye duyarlığında oluşan ufak farklar için 1 ms pay.
            var limit = seen.ToUniversalTime().AddMilliseconds(1);
            query = query.Where(r => r.CreatedAt < limit);
        }

        var open = await query.ToListAsync(cancellationToken);
        foreach (var report in open)
        {
            report.ResolvedAt = now;
        }

        return open.Count;
    }

    private Guid RequireStaff()
    {
        if (!current.IsStaff)
        {
            throw ApiException.Forbidden();
        }

        return current.RequiredUserId;
    }
}
