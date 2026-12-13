using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>lib/models/app_notification.dart AppNotification.fromJson ile birebir.</summary>
public sealed record NotificationResponse(
    Guid Id,
    NotificationType Type,
    string Title,
    string Body,
    DateTimeOffset CreatedAt,
    Guid? ListingId,
    bool IsRead);

/// <summary>
/// Oturum sahibinin bildirimleri: liste, okundu, hepsi okundu. Her sorgu kullanıcı kimliğiyle süzülür: başkasının bildirimi
/// "yok" gibidir (404), varlığı sızmaz. Bildirim YAZMA yolu <see cref="INotificationService"/>'tir.
/// </summary>
public sealed class NotificationFeedService(
    AppDbContext db,
    ICurrentUser current,
    IOptions<NotificationOptions> options)
{
    /// <summary>En yeni önce, en çok <c>Notifications:ListMax</c> (100). İstemci sayfalamaz; limit yalnızca küçültmek içindir.</summary>
    public async Task<List<NotificationResponse>> ListAsync(int? limit, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var max = options.Value.ListMax;
        var take = limit is > 0 && limit < max ? limit.Value : max;

        return await db.Notifications.AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id)
            .Take(take)
            .Select(n => new NotificationResponse(n.Id, n.Type, n.Title, n.Body, n.CreatedAt, n.ListingId, n.IsRead))
            .ToListAsync(cancellationToken);
    }

    /// <summary>Yalnızca kendi bildirimi; zaten okunmuşsa sessizce başarılı (yazma yapılmaz).</summary>
    public async Task MarkReadAsync(Guid id, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var unread = await db.Notifications.AsNoTracking()
            .Where(n => n.Id == id && n.UserId == userId)
            .Select(n => (bool?)!n.IsRead)
            .FirstOrDefaultAsync(cancellationToken) ?? throw ApiException.NotFound("Bildirim bulunamadı.");
        if (unread)
        {
            await db.Notifications.Where(n => n.Id == id && n.UserId == userId && !n.IsRead)
                .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), cancellationToken);
        }
    }

    /// <summary>Listede görünenlerle sınırlı değil: kullanıcının TÜM okunmamış bildirimlerini okur.</summary>
    public async Task MarkAllReadAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        await db.Notifications.Where(n => n.UserId == userId && !n.IsRead)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true), cancellationToken);
    }
}
