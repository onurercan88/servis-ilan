using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// Telefon numarası toplamaya (scraping) karşı sınırlar. Fabrika: kullanıcı dakikada 3 / saatte 5 / günde 7, ağ dakikada 4 /
/// saatte 6 FARKLI ilan. Saat TestClock ile ilerletilir; her test ertesi günün 09:00'unda başlar (pencere kenarı belirsizliği yok).
/// </summary>
public class ContactLimitTests : IClassFixture<ContactLimitsApiFactory>
{
    private readonly ContactLimitsApiFactory factory;

    public ContactLimitTests(ContactLimitsApiFactory factory)
    {
        this.factory = factory;
    }

    private async Task<List<Guid>> ListingsAsync(int count)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var ids = new List<Guid>();
        for (var i = 0; i < count; i++)
        {
            ids.Add(await factory.SeedListingAsync(owner.UserId));
        }

        return ids;
    }

    private static async Task<HttpStatusCode> RevealAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/listings/{id}/contact");
        return response.StatusCode;
    }

    private static async Task<(int RetryAfter, string Message)> ExpectLimitedAsync(HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/listings/{id}/contact");
        return await response.ExpectRateLimitedAsync();
    }

    [Fact]
    public async Task The_same_listing_opened_again_and_again_is_not_counted_against_the_limits()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(5);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[0]));
        }

        // Dakikalık hak 3: bir tane harcandı, iki farklı ilan daha açılabilir.
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[1]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[2]));
        await ExpectLimitedAsync(viewer.Client, ids[3]);
        // Daha önce açılan ilan, sınır dolu olsa da yine açılır.
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[0]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[2]));
    }

    [Fact]
    public async Task Per_user_per_minute_limit_counts_distinct_listings_and_resets_with_the_window()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(6);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        foreach (var id in ids.Take(3))
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, id));
        }

        var (retryAfter, message) = await ExpectLimitedAsync(viewer.Client, ids[3]);
        Assert.InRange(retryAfter, 1, 60);
        Assert.False(string.IsNullOrWhiteSpace(message));

        factory.Clock.Advance(TimeSpan.FromSeconds(retryAfter));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[3]));
    }

    [Fact]
    public async Task A_denied_request_consumes_nothing_and_leaves_no_trace_so_it_cannot_be_used_to_skip_the_limit()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(8);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        foreach (var id in ids.Take(3))
        {
            await RevealAsync(viewer.Client, id);
        }

        // Dakikalık sınır doluyken defalarca denenir: saatlik/günlük hak ve "görüldü" işareti değişmez.
        for (var i = 0; i < 10; i++)
        {
            await ExpectLimitedAsync(viewer.Client, ids[3]);
        }

        Assert.Equal(3, await HourCountAsync(viewer.UserId));
        Assert.Equal(3, await DayCountAsync(viewer.UserId));
        // Reddedilen ilan hâlâ "yeni"dir: sınır dolu iken açılamaz...
        await ExpectLimitedAsync(viewer.Client, ids[3]);
        // ...pencere geçince açılır ve bir kez sayılır.
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[3]));
        Assert.Equal(4, await DayCountAsync(viewer.UserId));
    }

    private Task<int> HourCountAsync(Guid userId) => CountAsync("contact.user.hour", userId);

    private Task<int> DayCountAsync(Guid userId) => CountAsync("contact.user.day", userId);

    private async Task<int> CountAsync(string bucket, Guid userId)
    {
        var subject = await factory.QuotaSubjectAsync(userId);
        return await factory.WithDbAsync(db => db.UsageCounters.AsNoTracking()
            .Where(c => c.Bucket == bucket && c.Subject == subject)
            .SumAsync(c => c.Count));
    }

    [Fact]
    public async Task Per_user_per_hour_limit_holds_even_when_every_minute_window_is_fresh()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(8);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        foreach (var id in ids.Take(3))
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, id));
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[3]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[4]));

        // Saatte 5 doldu; dakika penceresi taze olsa da altıncı ilan reddedilir ve bekleme süresi saati bulur.
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var (retryAfter, _) = await ExpectLimitedAsync(viewer.Client, ids[5]);
        Assert.InRange(retryAfter, 60, 3600);

        factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[5]));
    }

    [Fact]
    public async Task Per_user_daily_limit_applies_across_hours_and_resets_at_midnight_utc()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(10);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        // Saat 1: 5 ilan (3 + 2); saat 2: 2 ilan -> gün toplamı 7.
        foreach (var id in ids.Take(3))
        {
            await RevealAsync(viewer.Client, id);
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await RevealAsync(viewer.Client, ids[3]);
        await RevealAsync(viewer.Client, ids[4]);
        factory.Clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[5]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[6]));

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var (retryAfter, message) = await ExpectLimitedAsync(viewer.Client, ids[7]);
        Assert.Contains("7", message);
        Assert.InRange(retryAfter, 3600, 86400);

        factory.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, ids[7]));
    }

    [Fact]
    public async Task Users_have_independent_limits()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(4);
        var first = await factory.ActorAsync(UserRole.Driver);
        var second = await factory.ActorAsync(UserRole.Driver);
        foreach (var id in ids.Take(3))
        {
            await RevealAsync(first.Client, id);
        }

        await ExpectLimitedAsync(first.Client, ids[3]);

        Assert.Equal(HttpStatusCode.OK, await RevealAsync(second.Client, ids[3]));
    }

    [Fact]
    public async Task Many_accounts_behind_one_address_share_the_network_limit_but_other_addresses_are_unaffected()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(8);
        var sharedIp = AuthTestHelpers.NewIp();
        var a = await factory.ActorAsync(UserRole.Driver, ip: sharedIp);
        var b = await factory.ActorAsync(UserRole.Driver, ip: sharedIp);
        var c = await factory.ActorAsync(UserRole.Driver, ip: sharedIp);
        var elsewhere = await factory.ActorAsync(UserRole.Driver);

        // Ağ dakikada 4: iki hesap ikişer ilan açar.
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(a.Client, ids[0]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(a.Client, ids[1]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(b.Client, ids[2]));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(b.Client, ids[3]));

        // Üçüncü hesap kendi hakkı dolmamış olsa da aynı ağdan reddedilir.
        await ExpectLimitedAsync(c.Client, ids[4]);
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(elsewhere.Client, ids[4]));
        // Ağ sınırı doluyken bile daha önce açılan ilan yeniden açılır.
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(a.Client, ids[0]));
        // Reddedilen hesabın kendi sayaçları harcanmadı.
        Assert.Equal(0, await CountAsync("contact.user.minute", c.UserId));

        // Pencere geçince devam edilir.
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, await RevealAsync(c.Client, ids[4]));
    }

    [Fact]
    public async Task The_network_hourly_limit_holds_across_minute_windows()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(8);
        var ip = AuthTestHelpers.NewIp();
        var users = new List<Actor>();
        for (var i = 0; i < 4; i++)
        {
            users.Add(await factory.ActorAsync(UserRole.Driver, ip: ip));
        }

        // Saatte 6: her dakika 3 ilan (dakikalık 4'ün altında), iki dakikada 6.
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(users[0].Client, ids[i]));
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        for (var i = 3; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(users[1].Client, ids[i]));
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        var (retryAfter, _) = await ExpectLimitedAsync(users[2].Client, ids[6]);
        Assert.InRange(retryAfter, 60, 3600);
    }

    [Fact]
    public async Task The_owner_viewing_their_own_listing_and_listings_that_share_nothing_do_not_consume_the_limit()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var own = await factory.SeedListingAsync(owner.UserId);
        var closed = await factory.SeedListingAsync(owner.UserId, tweak: b => b["contact"] = new { allowCall = false, allowWhatsApp = false });
        var pending = await factory.SeedListingAsync(owner.UserId, approved: false);
        var ids = await ListingsAsync(3);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(owner.Client, own));
            Assert.Equal(HttpStatusCode.Forbidden, await RevealAsync(viewer.Client, closed));
            Assert.Equal(HttpStatusCode.NotFound, await RevealAsync(viewer.Client, pending));
            Assert.Equal(HttpStatusCode.NotFound, await RevealAsync(viewer.Client, Guid.NewGuid()));
        }

        Assert.Equal(0, await CountAsync("contact.user.minute", viewer.UserId));
        Assert.Equal(0, await CountAsync("contact.user.minute", owner.UserId));
        foreach (var id in ids)
        {
            Assert.Equal(HttpStatusCode.OK, await RevealAsync(viewer.Client, id));
        }
    }

    [Fact]
    public async Task Concurrent_requests_cannot_exceed_the_limit()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(12);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        var statuses = await Task.WhenAll(ids.Select(id => RevealAsync(viewer.Client, id)));

        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.OK));
        Assert.Equal(9, statuses.Count(s => s == HttpStatusCode.TooManyRequests));
        Assert.DoesNotContain(statuses, s => (int)s >= 500);
        Assert.Equal(3, await CountAsync("contact.user.minute", viewer.UserId));
    }

    [Fact]
    public async Task Concurrent_requests_for_the_same_listing_count_once_and_notify_once()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        var statuses = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => RevealAsync(viewer.Client, id)));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.OK, s));
        // Aynı (kullanıcı, ilan) çifti kilitle sıraya girer: ilki sayar, kalanı işareti görüp sayılmadan geçer.
        Assert.Equal(1, await CountAsync("contact.user.minute", viewer.UserId));
        Assert.Equal(1, await CountAsync("contact.user.day", viewer.UserId));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.ListingId == id)));
    }

    [Fact]
    public async Task The_seen_marker_does_not_store_the_user_and_listing_ids()
    {
        factory.StartFreshDay();
        var ids = await ListingsAsync(1);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        await RevealAsync(viewer.Client, ids[0]);

        var subjects = await factory.StringsAsync("SELECT subject FROM usage_counters WHERE bucket = 'contact.seen'");

        Assert.NotEmpty(subjects);
        Assert.All(subjects, subject =>
        {
            Assert.DoesNotContain(viewer.UserId.ToString("N"), subject);
            Assert.DoesNotContain(ids[0].ToString("N"), subject);
        });
    }
}
