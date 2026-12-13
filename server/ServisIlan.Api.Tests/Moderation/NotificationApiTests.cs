using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>GET /api/notifications, POST .../{id}/read, POST .../read-all: yalnızca kendi bildirimi, en yeni önce, en çok 100.</summary>
public class NotificationApiTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private static string Prop(JsonElement element, string name) => element.GetProperty(name).GetString()!;

    private async Task<List<Guid>> SeedAsync(Guid userId, int count, TimeSpan? step = null, NotificationType type = NotificationType.NewListing, bool read = false, Guid? listingId = null)
    {
        var start = factory.Clock.GetUtcNow();
        return await factory.WithDbAsync(async db =>
        {
            var ids = new List<Guid>();
            for (var i = 0; i < count; i++)
            {
                var notification = new Notification
                {
                    UserId = userId,
                    Type = type,
                    Title = $"Başlık {i}",
                    Body = $"Gövde {i}",
                    CreatedAt = start - (step ?? TimeSpan.FromMinutes(1)) * (count - 1 - i),   // i büyüdükçe daha yeni
                    IsRead = read,
                    ListingId = listingId,
                };
                db.Notifications.Add(notification);
                ids.Add(notification.Id);
            }

            await db.SaveChangesAsync();
            return ids;
        });
    }

    [Fact]
    public async Task Anonymous_callers_get_401_on_all_three_endpoints()
    {
        var anonymous = factory.Anonymous();
        var id = Guid.CreateVersion7();

        using var list = await anonymous.GetAsync("/api/notifications");
        await list.AssertErrorAsync(HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
        using var read = await anonymous.PostAsync($"/api/notifications/{id}/read", null);
        await read.AssertErrorAsync(HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
        using var all = await anonymous.PostAsync("/api/notifications/read-all", null);
        await all.AssertErrorAsync(HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
    }

    [Fact]
    public async Task The_list_has_only_my_notifications_newest_first_in_the_documented_shape()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        var someoneElse = await factory.ActorAsync(UserRole.Driver);
        var listingId = await factory.SeedListingAsync((await factory.CompanyAsync()).UserId);
        var mine = await SeedAsync(me.UserId, 3, listingId: listingId, type: NotificationType.ListingApproved);
        await SeedAsync(someoneElse.UserId, 2);

        var list = await me.Client.GetOkAsync("/api/notifications");

        var items = list.EnumerateArray().ToList();
        Assert.Equal(3, items.Count);
        Assert.Equal(mine.AsEnumerable().Reverse().Select(i => i.ToString()), items.Select(i => Prop(i, "id")));
        Assert.Equal(["id", "type", "title", "body", "createdAt", "listingId", "isRead"], items[0].EnumerateObject().Select(p => p.Name).ToArray());
        Assert.Equal("listingApproved", Prop(items[0], "type"));
        Assert.Equal("Başlık 2", Prop(items[0], "title"));
        Assert.Equal(listingId.ToString(), Prop(items[0], "listingId"));
        Assert.False(items[0].GetProperty("isRead").GetBoolean());
        Assert.EndsWith("Z", Prop(items[0], "createdAt"));
    }

    [Fact]
    public async Task A_notification_without_a_listing_has_a_null_listing_id_and_an_empty_list_is_an_empty_array()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        Assert.Empty((await me.Client.GetOkAsync("/api/notifications")).EnumerateArray());

        await SeedAsync(me.UserId, 1, type: NotificationType.StaffRoleChanged);

        var item = (await me.Client.GetOkAsync("/api/notifications"))[0];
        Assert.Equal(JsonValueKind.Null, item.GetProperty("listingId").ValueKind);
    }

    [Fact]
    public async Task At_most_100_of_the_newest_are_returned_and_limit_can_only_shrink_the_list()
    {
        var me = await factory.ActorAsync(UserRole.Hostess);
        var ids = await SeedAsync(me.UserId, 130);

        var list = (await me.Client.GetOkAsync("/api/notifications")).EnumerateArray().Select(i => Prop(i, "id")).ToList();
        Assert.Equal(100, list.Count);
        Assert.Equal(ids.AsEnumerable().Reverse().Take(100).Select(i => i.ToString()), list);

        Assert.Equal(10, (await me.Client.GetOkAsync("/api/notifications?limit=10")).GetArrayLength());
        Assert.Equal(100, (await me.Client.GetOkAsync("/api/notifications?limit=5000")).GetArrayLength());
        Assert.Equal(100, (await me.Client.GetOkAsync("/api/notifications?limit=0")).GetArrayLength());
        Assert.Equal(100, (await me.Client.GetOkAsync("/api/notifications?limit=-3")).GetArrayLength());
    }

    [Fact]
    public async Task Equal_timestamps_keep_a_stable_order()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        await SeedAsync(me.UserId, 6, step: TimeSpan.Zero);

        var first = (await me.Client.GetOkAsync("/api/notifications")).EnumerateArray().Select(i => Prop(i, "id")).ToList();
        var second = (await me.Client.GetOkAsync("/api/notifications")).EnumerateArray().Select(i => Prop(i, "id")).ToList();

        Assert.Equal(first, second);
    }

    [Fact]
    public async Task Marking_one_notification_read_changes_only_that_one_and_is_idempotent()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        var ids = await SeedAsync(me.UserId, 3);

        using var first = await me.Client.PostAsync($"/api/notifications/{ids[1]}/read", null);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        using var again = await me.Client.PostAsync($"/api/notifications/{ids[1]}/read", null);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);

        var flags = (await me.Client.GetOkAsync("/api/notifications")).EnumerateArray().ToDictionary(i => Guid.Parse(Prop(i, "id")), i => i.GetProperty("isRead").GetBoolean());
        Assert.False(flags[ids[0]]);
        Assert.True(flags[ids[1]]);
        Assert.False(flags[ids[2]]);
    }

    [Fact]
    public async Task Someone_elses_notification_is_404_and_stays_unread()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        var victim = await factory.ActorAsync(UserRole.Driver);
        var ids = await SeedAsync(victim.UserId, 1);

        using var response = await me.Client.PostAsync($"/api/notifications/{ids[0]}/read", null);
        await response.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);

        using var unknown = await me.Client.PostAsync($"/api/notifications/{Guid.CreateVersion7()}/read", null);
        await unknown.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
        var stored = Assert.Single(await factory.NotificationsOfAsync(victim.UserId));
        Assert.False(stored.IsRead);
    }

    [Fact]
    public async Task Read_all_marks_every_unread_notification_of_mine_even_beyond_the_listed_hundred_and_nobody_elses()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        var other = await factory.ActorAsync(UserRole.Driver);
        await SeedAsync(me.UserId, 130);
        await SeedAsync(other.UserId, 4);

        using var response = await me.Client.PostAsync("/api/notifications/read-all", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        Assert.All(await factory.NotificationsOfAsync(me.UserId), n => Assert.True(n.IsRead));
        Assert.All(await factory.NotificationsOfAsync(other.UserId), n => Assert.False(n.IsRead));
        Assert.All((await me.Client.GetOkAsync("/api/notifications")).EnumerateArray(), i => Assert.True(i.GetProperty("isRead").GetBoolean()));

        // Hiç bildirimi olmayan için de başarılıdır.
        var empty = await factory.ActorAsync(UserRole.Hostess);
        using var none = await empty.Client.PostAsync("/api/notifications/read-all", null);
        Assert.Equal(HttpStatusCode.NoContent, none.StatusCode);
    }

    [Fact]
    public async Task Deleting_the_listing_keeps_the_notification_without_a_link()
    {
        var owner = await factory.CompanyAsync();
        var listingId = await factory.SeedListingAsync(owner.UserId);
        await SeedAsync(owner.UserId, 1, type: NotificationType.ContactReceived, listingId: listingId);

        using var delete = await owner.Client.DeleteAsync($"/api/listings/{listingId}");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        var item = (await owner.Client.GetOkAsync("/api/notifications"))[0];
        Assert.Equal(JsonValueKind.Null, item.GetProperty("listingId").ValueKind);
    }

    [Fact]
    public async Task A_non_guid_notification_id_is_not_found()
    {
        var me = await factory.ActorAsync(UserRole.Driver);

        using var response = await me.Client.PostAsync("/api/notifications/expiring-l-1-2026/read", null);

        await response.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }

    [Fact]
    public async Task Deleting_the_account_removes_its_notifications()
    {
        var me = await factory.ActorAsync(UserRole.Driver);
        await SeedAsync(me.UserId, 3);

        using var delete = await me.Client.DeleteAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);

        Assert.Empty(await factory.NotificationsOfAsync(me.UserId));
    }
}
