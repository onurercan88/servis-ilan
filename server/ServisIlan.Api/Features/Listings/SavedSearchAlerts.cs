using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlan yayına girince süzgeci uyan kullanıcılara bildirim yazar. İlan başına bir kez (<see cref="Listing.AlertedAt"/>):
/// düzenlenip yeniden onaylanan ilan tekrar duyurulmaz. İlanın sahibine ve sahibi engellemiş olanlara gitmez. Kullanıcının
/// okunmamış bir eşleşme bildirimi varsa yenisi eklenmez, o güncellenir.
/// </summary>
public sealed class SavedSearchAlerts(
    AppDbContext db,
    INotificationService notifications,
    TimeProvider clock,
    IOptions<ListingLimitsOptions> limits,
    ILogger<SavedSearchAlerts> logger)
{
    /// <summary>
    /// Onay kaydedildikten SONRA çağrılır: bildirim yazılamazsa onay geri alınmaz ve istek hata vermez. İstek iptal edilse
    /// de tamamlanır.
    /// </summary>
    public async Task TryNotifyAsync(Guid listingId)
    {
        try
        {
            await NotifyAsync(listingId, CancellationToken.None);
        }
        catch (Exception exception)
        {
            db.ChangeTracker.Clear();
            logger.LogError(exception, "Arama alarmı bildirimleri yazılamadı: {ListingId}", listingId);
        }
    }

    private async Task NotifyAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var listing = await db.Listings.AsNoTracking().Public(now)
            .Where(l => l.Id == listingId && l.AlertedAt == null)
            .Select(l => new { l.OwnerId, l.Type, l.Province, l.DestinationProvince, l.Title })
            .SingleOrDefaultAsync(cancellationToken);
        if (listing is null)
        {
            return; // Yayında değil ya da daha önce duyuruldu.
        }

        // Eşleştirme işlem dışında: ilan satırı sorgular boyunca kilitli kalmaz (sahibi o sırada düzenleyebilsin).
        var userIds = await MatchingUsersAsync(listingId, listing.OwnerId, listing.Type, listing.Province,
            listing.DestinationProvince, now, cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        // Aynı anda iki çağrıdan yalnızca biri devam eder.
        var claimed = await db.Listings.Public(now)
            .Where(l => l.Id == listingId && l.AlertedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.AlertedAt, now), cancellationToken);
        if (claimed == 0)
        {
            return;
        }

        if (userIds.Length > 0)
        {
            // Bildirim yazımı sıraya girer: aynı anda onaylanan iki ilan kişiye iki okunmamış bildirim açamaz.
            await db.Database.ExecuteSqlAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended('savedsearch.notify', 0))", cancellationToken);

            // Tek komutla güncelle: bu arada okunan bildirim güncellenmez (yenisi açılır).
            var title = NotificationMessages.SearchMatchesTitle;
            var body = NotificationMessages.SearchMatches(listing.Title);
            await db.Notifications
                .Where(n => userIds.Contains(n.UserId) && n.Type == NotificationType.SavedSearchMatch && !n.IsRead)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(n => n.Title, title)
                        .SetProperty(n => n.Body, body)
                        .SetProperty(n => n.ListingId, listingId)
                        .SetProperty(n => n.CreatedAt, now),
                    cancellationToken);
            var updated = await db.Notifications.AsNoTracking()
                .Where(n => userIds.Contains(n.UserId) && n.Type == NotificationType.SavedSearchMatch && n.ListingId == listingId)
                .Select(n => n.UserId)
                .ToListAsync(cancellationToken);
            foreach (var userId in userIds.Except(updated))
            {
                notifications.Create(
                    userId,
                    NotificationType.SavedSearchMatch,
                    NotificationMessages.SearchMatchTitle,
                    NotificationMessages.SearchMatch(listing.Title),
                    listingId,
                    now);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<Guid[]> MatchingUsersAsync(
        Guid listingId,
        Guid ownerId,
        ListingType type,
        string province,
        string? destinationProvince,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var candidates = await db.SavedSearches.AsNoTracking()
            .Where(s => s.UserId != ownerId &&
                s.User!.Status == UserStatus.Active &&
                (s.Type == null || s.Type == type) &&
                (s.Province == null || s.Province == province || s.Province == destinationProvince) &&
                !db.UserBlocks.Any(b => b.BlockerId == s.UserId && b.BlockedId == ownerId))
            .Select(s => new { s.UserId, s.Criteria })
            .ToListAsync(cancellationToken);

        // Aynı süzgeci kurmuş herkes için tek sorgu; süzme kuralları aramayla aynıdır.
        var matched = new HashSet<Guid>();
        foreach (var group in candidates.GroupBy(c => c.Criteria, StringComparer.Ordinal))
        {
            var criteria = JsonSerializer.Deserialize<SavedSearchCriteria>(group.Key, JsonDefaults.Options)!;
            ListingFilter filter;
            try
            {
                filter = SavedSearchService.ToFilter(criteria, limits.Value);
            }
            catch (ApiException)
            {
                continue; // Arama sınırları sonradan daraltılmışsa bu süzgeç atlanır.
            }

            var listingOnly = db.Listings.AsNoTracking().Where(l => l.Id == listingId);
            if (await ListingSearchService.Apply(listingOnly, filter, now).AnyAsync(cancellationToken))
            {
                matched.UnionWith(group.Select(c => c.UserId));
            }
        }

        return [.. matched];
    }
}
