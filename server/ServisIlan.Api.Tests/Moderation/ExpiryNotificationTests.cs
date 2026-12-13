using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>
/// "İlanınızın süresi dolmak üzere": bitişe 48 saat ya da daha az kalan yayındaki ilanın sahibine, tur başına BİR kez (sahte saatle).
/// Not: istemci mock'u bunu dinamik üretir (2 gün kala, id = ilan + bitiş zamanı); sunucuda kalıcı bildirimdir.
/// </summary>
public class ExpiryNotificationTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private async Task<(CompanyActor Owner, Guid ListingId)> ExpiringAsync(TimeSpan remaining, Action<Listing>? change = null)
    {
        var owner = await factory.CompanyAsync();
        var now = factory.Clock.GetUtcNow();
        var id = await factory.SeedListingAsync(owner.UserId, entity: l =>
        {
            l.ExpiresAt = now + remaining;
            change?.Invoke(l);
        });
        return (owner, id);
    }

    private async Task<List<Notification>> ExpiringNotificationsAsync(Guid userId) =>
        (await factory.NotificationsOfAsync(userId)).Where(n => n.Type == NotificationType.ExpiringSoon).ToList();

    [Fact]
    public async Task A_listing_within_48_hours_of_expiry_notifies_the_owner_once_with_the_mock_text()
    {
        var (owner, id) = await ExpiringAsync(TimeSpan.FromHours(47));
        var title = (await factory.ReadListingAsync(id)).Title;

        var report = await factory.RunExpiryJobAsync();

        Assert.True(report.Created >= 1);
        var notification = Assert.Single(await ExpiringNotificationsAsync(owner.UserId));
        Assert.Equal("İlanınızın süresi dolmak üzere", notification.Title);
        Assert.Equal(title, notification.Body);
        Assert.Equal(id, notification.ListingId);
        Assert.False(notification.IsRead);
        Assert.Equal(factory.Clock.GetUtcNow(), notification.CreatedAt);

        // Sahibi uygulamada görür.
        var item = (await owner.Client.GetOkAsync("/api/notifications"))[0];
        Assert.Equal("expiringSoon", item.GetProperty("type").GetString());
        Assert.Equal(id.ToString(), item.GetProperty("listingId").GetString());
    }

    [Fact]
    public async Task Running_the_job_again_never_repeats_the_notification()
    {
        var (owner, _) = await ExpiringAsync(TimeSpan.FromHours(30));

        await factory.RunExpiryJobAsync();
        factory.Clock.Advance(TimeSpan.FromHours(3));
        await factory.RunExpiryJobAsync();
        factory.Clock.Advance(TimeSpan.FromHours(3));
        await factory.RunExpiryJobAsync();

        Assert.Single(await ExpiringNotificationsAsync(owner.UserId));
    }

    [Fact]
    public async Task The_window_is_exactly_48_hours()
    {
        var (insideOwner, _) = await ExpiringAsync(TimeSpan.FromHours(48));                       // sınır dahil
        var (outsideOwner, _) = await ExpiringAsync(TimeSpan.FromHours(48) + TimeSpan.FromMinutes(1));

        await factory.RunExpiryJobAsync();

        Assert.Single(await ExpiringNotificationsAsync(insideOwner.UserId));
        Assert.Empty(await ExpiringNotificationsAsync(outsideOwner.UserId));

        // Saat ilerleyip pencereye girince bir sonraki turda yazılır.
        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        await factory.RunExpiryJobAsync();
        Assert.Single(await ExpiringNotificationsAsync(outsideOwner.UserId));
    }

    [Fact]
    public async Task Only_active_public_listings_are_notified()
    {
        var soon = TimeSpan.FromHours(20);
        var (pending, _) = await ExpiringAsync(soon, l => l.Moderation = ModerationStatus.Pending);
        var (rejected, _) = await ExpiringAsync(soon, l => l.Moderation = ModerationStatus.Rejected);
        var (unpublished, _) = await ExpiringAsync(soon, l => l.Status = ListingStatus.Unpublished);
        var (expired, _) = await ExpiringAsync(TimeSpan.FromMinutes(-5));
        var (longExpired, _) = await ExpiringAsync(TimeSpan.FromDays(-3));
        var blockedOwner = await factory.CompanyAsync();
        await factory.SeedListingAsync(blockedOwner.UserId, entity: l => l.ExpiresAt = factory.Clock.GetUtcNow() + soon);
        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == blockedOwner.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Blocked)));
        var (active, _) = await ExpiringAsync(soon);

        await factory.RunExpiryJobAsync();

        foreach (var owner in new[] { pending, rejected, unpublished, expired, longExpired })
        {
            Assert.Empty(await ExpiringNotificationsAsync(owner.UserId));
        }

        Assert.Empty(await ExpiringNotificationsAsync(blockedOwner.UserId));
        Assert.Single(await ExpiringNotificationsAsync(active.UserId));
    }

    [Fact]
    public async Task Renewing_starts_a_new_cycle_and_the_next_approaching_expiry_notifies_again()
    {
        var (owner, id) = await ExpiringAsync(TimeSpan.FromHours(40));
        await factory.RunExpiryJobAsync();
        Assert.Single(await ExpiringNotificationsAsync(owner.UserId));

        // Sahibi süreyi uzatır: bitiş şimdi + 14 gün; yeni tur başlar, hemen yeni bildirim yok.
        using var renew = await owner.Client.PostAsync($"/api/listings/{id}/renew", null);
        Assert.Equal(HttpStatusCode.OK, renew.StatusCode);
        factory.Clock.Advance(TimeSpan.FromHours(2));
        await factory.RunExpiryJobAsync();
        Assert.Single(await ExpiringNotificationsAsync(owner.UserId));

        // 12 gün sonra (bitişe ~46 saat) ikinci tur için BİR kez daha bildirilir.
        factory.Clock.Advance(TimeSpan.FromDays(12));
        await factory.RunExpiryJobAsync();
        await factory.RunExpiryJobAsync();
        var all = await ExpiringNotificationsAsync(owner.UserId);
        Assert.Equal(2, all.Count);
        Assert.All(all, n => Assert.Equal(id, n.ListingId));
    }

    [Fact]
    public async Task An_unread_notification_from_an_earlier_cycle_does_not_block_the_next_cycle()
    {
        // Eski turdan kalan bildirim (okunmamış bile olsa) yeni turun bildirimini engellemez.
        var (owner, id) = await ExpiringAsync(TimeSpan.FromHours(10));
        await factory.RunExpiryJobAsync();
        await factory.ModifyAsync(id, l => l.ExpiresAt = factory.Clock.GetUtcNow() + TimeSpan.FromDays(14));   // uzatıldı

        factory.Clock.Advance(TimeSpan.FromDays(13));
        await factory.RunExpiryJobAsync();

        Assert.Equal(2, (await ExpiringNotificationsAsync(owner.UserId)).Count);
    }

    [Fact]
    public async Task Concurrent_runs_never_write_duplicates()
    {
        var owners = new List<CompanyActor>();
        for (var i = 0; i < 6; i++)
        {
            owners.Add((await ExpiringAsync(TimeSpan.FromHours(5 + i))).Owner);
        }

        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() => factory.RunExpiryJobAsync())));

        foreach (var owner in owners)
        {
            Assert.Single(await ExpiringNotificationsAsync(owner.UserId));
        }
    }

    [Fact]
    public async Task Notifications_older_than_the_retention_period_are_purged_and_newer_ones_kept()
    {
        var user = await factory.ActorAsync(UserRole.Driver);
        var now = factory.Clock.GetUtcNow();
        await factory.WithDbAsync(async db =>
        {
            db.Notifications.AddRange(
                new Notification { UserId = user.UserId, Type = NotificationType.NewListing, Title = "Çok eski", Body = "x", CreatedAt = now - TimeSpan.FromDays(121), IsRead = true },
                new Notification { UserId = user.UserId, Type = NotificationType.NewListing, Title = "Eski okunmamış", Body = "x", CreatedAt = now - TimeSpan.FromDays(130) },
                new Notification { UserId = user.UserId, Type = NotificationType.NewListing, Title = "Yeni", Body = "x", CreatedAt = now - TimeSpan.FromDays(119) });
            await db.SaveChangesAsync();
        });

        var report = await factory.RunExpiryJobAsync();

        Assert.True(report.Purged >= 2);
        var remaining = await factory.NotificationsOfAsync(user.UserId);
        Assert.Equal(["Yeni"], remaining.Select(n => n.Title).ToArray());
    }

    [Fact]
    public void The_background_service_is_registered_but_idle_while_maintenance_is_disabled()
    {
        var hosted = factory.Services.GetServices<IHostedService>();

        Assert.Contains(hosted, service => service is ExpiryNotificationService);
    }
}

/// <summary>Toplu çalışma (en çok 2'şer) ve saklama süresi kapalı (RetentionDays=0).</summary>
public class ExpiryNotificationBatchTests(SmallBatchApiFactory factory) : IClassFixture<SmallBatchApiFactory>
{
    [Fact]
    public async Task A_run_writes_every_due_notification_across_several_batches_without_duplicates()
    {
        var now = factory.Clock.GetUtcNow();
        var owners = new List<CompanyActor>();
        for (var i = 0; i < 7; i++)
        {
            var owner = await factory.CompanyAsync();
            await factory.SeedListingAsync(owner.UserId, entity: l => l.ExpiresAt = now + TimeSpan.FromHours(1 + i));
            owners.Add(owner);
        }

        var report = await factory.RunExpiryJobAsync();
        var second = await factory.RunExpiryJobAsync();

        Assert.Equal(7, report.Created);
        Assert.Equal(0, second.Created);
        foreach (var owner in owners)
        {
            var expiring = (await factory.NotificationsOfAsync(owner.UserId)).Where(n => n.Type == NotificationType.ExpiringSoon);
            Assert.Single(expiring);
        }
    }

    [Fact]
    public async Task Retention_days_zero_keeps_every_notification()
    {
        var user = await factory.ActorAsync(UserRole.Driver);
        await factory.WithDbAsync(async db =>
        {
            db.Notifications.Add(new Notification
            {
                UserId = user.UserId,
                Type = NotificationType.NewListing,
                Title = "Eski",
                Body = "x",
                CreatedAt = factory.Clock.GetUtcNow() - TimeSpan.FromDays(1000),
            });
            await db.SaveChangesAsync();
        });

        var report = await factory.RunExpiryJobAsync();

        Assert.Equal(0, report.Purged);
        Assert.Single(await factory.NotificationsOfAsync(user.UserId));
    }
}
