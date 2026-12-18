using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Moderation;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>/api/saved-searches: arama alarmları ve ilan yayına girince yazılan bildirimler.</summary>
public class SavedSearchTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private const string Url = "/api/saved-searches";

    private static async Task<JsonElement> SaveAsync(HttpClient client, object criteria)
    {
        using var response = await client.PostJsonAsync(Url, criteria);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadElementAsync();
    }

    private async Task<List<Notification>> MatchesOfAsync(Guid userId) =>
        (await factory.NotificationsOfAsync(userId)).Where(n => n.Type == NotificationType.SavedSearchMatch).ToList();

    private static async Task ApproveOkAsync(Actor moderator, Guid id)
    {
        using var response = await moderator.Client.ApproveAsync(id);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>Sınıftaki testler aynı veritabanını paylaşır: her eşleşme testi kendi işaret sözcüğünü arar.</summary>
    private async Task<(Actor Watcher, string Marker)> WatcherAsync(object? extra = null)
    {
        var watcher = await factory.ActorAsync(UserRole.Driver);
        var marker = ListingTestSupport.Unique();
        await SaveAsync(watcher.Client, extra ?? new { q = marker });
        return (watcher, marker);
    }

    // İki Unique() yan yana gelirse rakamları birleşip telefon numarası sayılabilir; araya sözcük koyulur.
    private Task<Guid> PendingAsync(Guid ownerId, string marker) =>
        factory.SeedListingAsync(ownerId, tweak: body => body["title"] = $"Alarm {marker} ilanı {ListingTestSupport.Unique()}", approved: false);

    [Theory]
    [InlineData("GET", Url)]
    [InlineData("POST", Url)]
    [InlineData("DELETE", Url + "/01950000-0000-7000-8000-000000000001")]
    public async Task Anonymous_callers_get_401(string method, string url)
    {
        using var response = await factory.Anonymous().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_saved_search_is_normalised_listed_and_removed_by_its_owner_only()
    {
        var user = await factory.ActorAsync(UserRole.Driver);
        var stranger = await factory.ActorAsync(UserRole.Driver);
        var first = await SaveAsync(user.Client, new { type = "driverWanted", province = " İstanbul ", district = new[] { "Üsküdar", "Kadıköy" } });
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await SaveAsync(user.Client, new { province = "Ankara" });
        var again = await SaveAsync(user.Client, new { type = "driverWanted", province = "İstanbul", district = new[] { "Kadıköy", "Üsküdar" } });

        Assert.Equal(first.GetProperty("id").GetString(), again.GetProperty("id").GetString());
        var rows = (await user.Client.GetOkAsync(Url)).EnumerateArray().ToList();
        Assert.Equal([second.IdOf(), first.IdOf()], rows.Select(r => r.IdOf()));
        var criteria = rows[1].GetProperty("criteria");
        Assert.Equal("İstanbul", criteria.GetProperty("province").GetString());
        Assert.Equal(["Kadıköy", "Üsküdar"], criteria.GetProperty("district").EnumerateArray().Select(d => d.GetString()).Order());

        using (var foreign = await stranger.Client.DeleteAsync($"{Url}/{first.IdOf()}"))
        {
            Assert.Equal(HttpStatusCode.NoContent, foreign.StatusCode);
        }

        Assert.Equal(2, (await user.Client.GetOkAsync(Url)).GetArrayLength());
        using var removed = await user.Client.DeleteAsync($"{Url}/{first.IdOf()}");
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(1, (await user.Client.GetOkAsync(Url)).GetArrayLength());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("""{"district":["Kadıköy"]}""")]
    [InlineData("""{"q":"    "}""")]
    [InlineData("""{"type":"yok"}""")]
    [InlineData("""{"salaryMin":-1}""")]
    public async Task An_empty_or_invalid_filter_is_400(string body)
    {
        var user = await factory.ActorAsync(UserRole.Driver);

        using var response = await user.Client.PostRawAsync(Url, body);

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SavedSearches.CountAsync(s => s.UserId == user.UserId)));
    }

    [Theory]
    [InlineData('"')]
    [InlineData('\\')]
    public async Task A_filter_whose_escaped_json_would_not_fit_the_column_is_400_not_a_server_error(char heavy)
    {
        var user = await factory.ActorAsync(UserRole.Driver);
        // 50 ilçe x 58 kaçışlı karakter: her alan sınırı içinde (ilçe 60), ama JSON 4000 karakteri aşar (eskiden 22001, 500).
        var districts = Enumerable.Range(0, 50).Select(i => new string(heavy, 58) + (char)('a' + (i % 26)) + (char)('a' + (i / 26))).ToArray();

        using var response = await user.Client.PostJsonAsync(Url, new { province = "Ankara", district = districts });

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SavedSearches.CountAsync(s => s.UserId == user.UserId)));
    }

    [Theory]
    [InlineData("""{"province":"Ankara\u0000"}""")]
    [InlineData("""{"q":"a\u0000b"}""")]
    [InlineData("""{"province":"Ankara","district":["\u0000"]}""")]
    public async Task A_nul_character_in_the_filter_is_400_not_a_server_error(string body)
    {
        var user = await factory.ActorAsync(UserRole.Driver);

        using var response = await user.Client.PostRawAsync(Url, body);

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SavedSearches.CountAsync(s => s.UserId == user.UserId)));
    }

    [Fact]
    public async Task Three_alerts_are_allowed_and_an_existing_one_stays_idempotent()
    {
        var user = await factory.ActorAsync(UserRole.Driver);
        foreach (var province in new[] { "Ankara", "İzmir", "Bursa" })
        {
            await SaveAsync(user.Client, new { province });
        }

        await SaveAsync(user.Client, new { province = "Ankara" });
        using var fourth = await user.Client.PostJsonAsync(Url, new { province = "Adana" });

        await fourth.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.LimitReached);
    }

    [Fact]
    public async Task Approval_notifies_matching_users_and_nobody_else()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var marker = ListingTestSupport.Unique();
        var watcher = await factory.ActorAsync(UserRole.Driver);
        var elsewhere = await factory.ActorAsync(UserRole.Driver);
        var blocker = await factory.ActorAsync(UserRole.Driver);
        var banned = await factory.ActorAsync(UserRole.Driver);
        await SaveAsync(watcher.Client, new { q = marker, type = "driverWanted", province = "İstanbul" });
        await SaveAsync(elsewhere.Client, new { q = marker, province = "Ankara" });
        await SaveAsync(blocker.Client, new { q = marker });
        await SaveAsync(banned.Client, new { q = marker });
        await SaveAsync(owner.Client, new { q = marker });
        using (var block = await blocker.Client.PutAsync($"/api/blocks/{owner.UserId}", null))
        {
            Assert.Equal(HttpStatusCode.NoContent, block.StatusCode);
        }

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == banned.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Blocked)));
        var id = await PendingAsync(owner.UserId, marker);
        Assert.Empty(await MatchesOfAsync(watcher.UserId));

        await ApproveOkAsync(moderator, id);

        var notification = Assert.Single(await MatchesOfAsync(watcher.UserId));
        Assert.Equal(NotificationMessages.SearchMatchTitle, notification.Title);
        Assert.Equal(id, notification.ListingId);
        foreach (var other in new[] { elsewhere.UserId, blocker.UserId, banned.UserId, owner.UserId })
        {
            Assert.Empty(await MatchesOfAsync(other));
        }
    }

    [Theory]
    [InlineData("""{"salaryMax":40000}""", false)]
    [InlineData("""{"salaryMin":50000}""", true)]
    [InlineData("""{"province":"İstanbul","district":["Beşiktaş"]}""", false)]
    [InlineData("""{"province":"İstanbul","district":["Kadıköy","Beşiktaş"]}""", true)]
    [InlineData("""{"vehicleType":"minibus"}""", false)]
    [InlineData("""{"timeBand":"morning"}""", true)]
    [InlineData("""{"q":"üsküdar"}""", true)]
    public async Task Alerts_filter_exactly_like_search(string criteria, bool expected)
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var watcher = await factory.ActorAsync(UserRole.Driver);
        using (var saved = await watcher.Client.PostRawAsync(Url, criteria))
        {
            Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        }

        // Varsayılan şoför ilanı: İstanbul/Kadıköy, 07:00, 45000+, güzergâh "Kadıköy - Üsküdar".
        var id = await PendingAsync(owner.UserId, ListingTestSupport.Unique());
        await ApproveOkAsync(moderator, id);

        Assert.Equal(expected, (await MatchesOfAsync(watcher.UserId)).Any(n => n.ListingId == id));
    }

    [Fact]
    public async Task A_listing_is_announced_once_even_after_editing_and_approving_again()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var (watcher, marker) = await WatcherAsync();
        var id = await PendingAsync(owner.UserId, marker);
        await ApproveOkAsync(moderator, id);
        await factory.WithDbAsync(db => db.Notifications.Where(n => n.UserId == watcher.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true)));

        var body = ListingTestSupport.Request(ListingType.DriverWanted, $"Alarm {marker} yeni başlık");
        using (var edited = await owner.Client.PutJsonAsync($"/api/listings/{id}", body))
        {
            Assert.Equal(HttpStatusCode.OK, edited.StatusCode);
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await ApproveOkAsync(moderator, id);

        Assert.Single(await MatchesOfAsync(watcher.UserId));
    }

    [Fact]
    public async Task Unread_matches_collapse_into_one_notification()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var (watcher, marker) = await WatcherAsync();
        await ApproveOkAsync(moderator, await PendingAsync(owner.UserId, marker));
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var second = await PendingAsync(owner.UserId, marker);
        await ApproveOkAsync(moderator, second);

        var collapsed = Assert.Single(await MatchesOfAsync(watcher.UserId));
        Assert.Equal(NotificationMessages.SearchMatchesTitle, collapsed.Title);
        Assert.Equal(second, collapsed.ListingId);

        await factory.WithDbAsync(db => db.Notifications.Where(n => n.UserId == watcher.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true)));
        await ApproveOkAsync(moderator, await PendingAsync(owner.UserId, marker));

        Assert.Equal(2, (await MatchesOfAsync(watcher.UserId)).Count);
    }

    [Fact]
    public async Task Listings_approved_at_the_same_moment_still_leave_one_unread_notification()
    {
        var owner = await factory.CompanyAsync();
        var first = await factory.ModeratorAsync();
        var second = await factory.ModeratorAsync();
        var (watcher, marker) = await WatcherAsync();
        for (var round = 0; round < 5; round++)
        {
            var a = await PendingAsync(owner.UserId, marker);
            var b = await PendingAsync(owner.UserId, marker);

            await Task.WhenAll(ApproveOkAsync(first, a), ApproveOkAsync(second, b));

            Assert.Single(await MatchesOfAsync(watcher.UserId));
        }
    }

    [Fact]
    public async Task A_listing_approved_while_unpublished_is_announced_when_republished()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var (watcher, marker) = await WatcherAsync();
        var id = await PendingAsync(owner.UserId, marker);
        using (var unpublished = await owner.Client.PostAsync($"/api/listings/{id}/unpublish", content: null))
        {
            Assert.Equal(HttpStatusCode.OK, unpublished.StatusCode);
        }

        await ApproveOkAsync(moderator, id);
        Assert.Empty(await MatchesOfAsync(watcher.UserId));

        using var renewed = await owner.Client.PostAsync($"/api/listings/{id}/renew", content: null);

        Assert.Equal(HttpStatusCode.OK, renewed.StatusCode);
        Assert.Equal(id, Assert.Single(await MatchesOfAsync(watcher.UserId)).ListingId);
    }

    [Fact]
    public async Task An_admins_listing_is_announced_as_soon_as_it_is_published()
    {
        var admin = await factory.AdminAsync();
        var (watcher, marker) = await WatcherAsync();

        var created = await admin.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted, $"Alarm {marker}"));

        Assert.Equal(created.IdOf(), Assert.Single(await MatchesOfAsync(watcher.UserId)).ListingId);
    }

    [Fact]
    public async Task Deleting_an_account_removes_its_saved_searches()
    {
        var (leaver, _) = await WatcherAsync();

        using var response = await leaver.Client.DeleteAsync("/api/users/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SavedSearches.CountAsync(s => s.UserId == leaver.UserId)));
    }
}
