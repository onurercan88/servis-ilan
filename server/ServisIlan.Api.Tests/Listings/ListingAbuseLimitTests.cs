using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// İlan verme ve düzenlemedeki sınırlar. Fabrika: aynı anda en çok 3 açık ilan, günde 5 ilan, günde 3 düzenleme, günde 2 şikâyet,
/// 3 favori, liste ve arama üst sınırı 5. Her test ertesi günün 09:00'unda başlar (UTC gün sınırı deterministik olsun diye).
/// </summary>
public class ListingAbuseLimitTests(TightListingsApiFactory factory) : IClassFixture<TightListingsApiFactory>
{
    private static Dictionary<string, object?> Body(string? title = null, string? description = null, string district = "Kadıköy")
    {
        var body = ListingTestSupport.Request(ListingType.DriverWanted, title);
        body["area"] = new { province = "İstanbul", districts = new[] { district } };
        if (description is not null)
        {
            body["description"] = description;
        }

        return body;
    }

    private async Task<int> CounterAsync(string bucket, Guid userId)
    {
        var subject = await factory.QuotaSubjectAsync(userId);
        return await factory.WithDbAsync(db => db.UsageCounters.AsNoTracking()
            .Where(c => c.Bucket == bucket && c.Subject == subject)
            .SumAsync(c => c.Count));
    }

    // ---- Aynı anda en çok N açık ilan ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_fourth_open_listing_is_409_limit_reached_and_other_users_are_unaffected()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var other = await factory.ActorAsync(UserRole.Company);
        for (var i = 0; i < 3; i++)
        {
            await owner.Client.CreateOkAsync(Body());
        }

        using var response = await owner.Client.CreateAsync(Body());

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal(ErrorCodes.LimitReached, error.Code);
        Assert.Contains("3", error.Message);
        Assert.Equal(3, await factory.WithDbAsync(db => db.Listings.CountAsync(l => l.OwnerId == owner.UserId)));
        await other.Client.CreateOkAsync(Body());
    }

    [Fact]
    public async Task Approved_active_listings_count_too_and_expired_rejected_and_unpublished_ones_do_not()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var active = await factory.SeedListingAsync(owner.UserId);
        var expired = await factory.SeedListingAsync(owner.UserId, entity: l => l.ExpiresAt = factory.Clock.GetUtcNow().AddDays(-1));
        var unpublished = await factory.SeedListingAsync(owner.UserId, entity: l => l.Status = ListingStatus.Unpublished);
        var rejected = await factory.SeedListingAsync(owner.UserId, approved: false, entity: l => l.Moderation = ModerationStatus.Rejected);
        var unpublishedPending = await factory.SeedListingAsync(owner.UserId, approved: false, entity: l => l.Status = ListingStatus.Unpublished);
        _ = (active, expired, unpublished, rejected, unpublishedPending);

        // Yalnızca "active" sayar: iki yenisi daha açılır, üçüncüsü reddedilir.
        await owner.Client.CreateOkAsync(Body());
        await owner.Client.CreateOkAsync(Body());
        using var blocked = await owner.Client.CreateAsync(Body());

        Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
        Assert.Equal(ErrorCodes.LimitReached, (await blocked.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Unpublishing_deleting_and_expiring_each_free_a_slot()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var first = await owner.Client.CreateOkAsync(Body());
        var second = await owner.Client.CreateOkAsync(Body());
        var third = await owner.Client.CreateOkAsync(Body());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Client.CreateAsync(Body())).StatusCode);

        await owner.Client.PostAsync($"/api/listings/{first.IdOf()}/unpublish", null);
        await owner.Client.CreateOkAsync(Body());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Client.CreateAsync(Body())).StatusCode);

        await owner.Client.DeleteAsync($"/api/listings/{second.IdOf()}");
        await owner.Client.CreateOkAsync(Body());
        Assert.Equal(HttpStatusCode.Conflict, (await owner.Client.CreateAsync(Body())).StatusCode);

        // Onaylanıp süresi dolan ilan da yer açar.
        await factory.ModifyAsync(third.IdOf(), l => ListingLifecycle.Approve(l, factory.Clock.GetUtcNow()));
        factory.Clock.Advance(TimeSpan.FromDays(15));
        Assert.Equal(HttpStatusCode.Created, (await owner.Client.CreateAsync(Body())).StatusCode);
    }

    [Fact]
    public async Task Reopening_a_listing_through_renew_or_edit_respects_the_limit()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var parked = await owner.Client.CreateOkAsync(Body(title: "Park " + ListingTestSupport.Unique()));
        await factory.ModifyAsync(parked.IdOf(), l => ListingLifecycle.Approve(l, factory.Clock.GetUtcNow()));
        await owner.Client.PostAsync($"/api/listings/{parked.IdOf()}/unpublish", null);
        for (var i = 0; i < 3; i++)
        {
            await owner.Client.CreateOkAsync(Body());
        }

        using var renew = await owner.Client.PostAsync($"/api/listings/{parked.IdOf()}/renew", null);
        var edited = Body(title: "Park " + ListingTestSupport.Unique(), description: "Başka bir açıklama");
        using var edit = await owner.Client.PutJsonAsync($"/api/listings/{parked.IdOf()}", edited);

        Assert.Equal(HttpStatusCode.Conflict, renew.StatusCode);
        Assert.Equal(ErrorCodes.LimitReached, (await renew.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
        Assert.Equal(ErrorCodes.LimitReached, (await edit.ReadErrorAsync()).Code);
        Assert.Equal(ListingStatus.Unpublished, (await factory.ReadListingAsync(parked.IdOf())).Status);
    }

    [Fact]
    public async Task Parallel_creates_cannot_slip_past_the_open_listing_limit()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);

        var statuses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async _ =>
        {
            using var response = await owner.Client.CreateAsync(Body());
            return response.StatusCode;
        }));

        Assert.Equal(3, statuses.Count(s => s == HttpStatusCode.Created));
        Assert.Equal(5, statuses.Count(s => s == HttpStatusCode.Conflict));
        Assert.Equal(3, await factory.WithDbAsync(db => db.Listings.CountAsync(l => l.OwnerId == owner.UserId)));
    }

    // ---- Kopya içerik ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_same_content_within_24_hours_is_409_duplicate_listing_even_when_spelled_differently()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        await owner.Client.CreateOkAsync(Body(title: "Servis ŞOFÖRÜ aranıyor", description: "Sabah akşam servis"));
        var variant = Body(title: "  servis şoförü   ARANIYOR ", description: "SABAH akşam   servis");
        variant["salary"] = new { min = 99000, max = (int?)null };
        variant["startTime"] = "06:00";

        using var response = await owner.Client.CreateAsync(variant);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal(ErrorCodes.DuplicateListing, error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Listings.CountAsync(l => l.OwnerId == owner.UserId)));
    }

    [Fact]
    public async Task A_different_region_or_another_user_or_a_day_later_is_not_a_duplicate()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var other = await factory.ActorAsync(UserRole.Company);
        var title = "Aynı başlık " + ListingTestSupport.Unique();
        await owner.Client.CreateOkAsync(Body(title, "Aynı açıklama"));

        await owner.Client.CreateOkAsync(Body(title, "Aynı açıklama", district: "Üsküdar"));
        await other.Client.CreateOkAsync(Body(title, "Aynı açıklama"));

        factory.Clock.Advance(TimeSpan.FromHours(25));
        await owner.Client.PostAsync($"/api/listings/{(await factory.WithDbAsync(db => db.Listings.Where(l => l.OwnerId == owner.UserId).Select(l => l.Id).FirstAsync()))}/unpublish", null);
        using var later = await owner.Client.CreateAsync(Body(title, "Aynı açıklama"));
        Assert.Equal(HttpStatusCode.Created, later.StatusCode);
    }

    [Fact]
    public async Task Editing_into_the_content_of_another_own_listing_is_a_duplicate_but_editing_other_fields_is_not()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var firstBody = Body(description: "Birinci açıklama");
        var secondBody = Body(description: "İkinci açıklama");
        var first = await owner.Client.CreateOkAsync(firstBody);
        var second = await owner.Client.CreateOkAsync(secondBody);

        var intoFirst = new Dictionary<string, object?>(secondBody) { ["title"] = firstBody["title"], ["description"] = "Birinci açıklama" };
        using var duplicate = await owner.Client.PutJsonAsync($"/api/listings/{second.IdOf()}", intoFirst);
        var salaryOnly = new Dictionary<string, object?>(firstBody) { ["salary"] = new { min = 60000, max = (int?)null } };
        using var fine = await owner.Client.PutJsonAsync($"/api/listings/{first.IdOf()}", salaryOnly);

        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        Assert.Equal(ErrorCodes.DuplicateListing, (await duplicate.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.OK, fine.StatusCode);
    }

    [Fact]
    public async Task Parallel_identical_creates_save_exactly_one_listing()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = Body();

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(async _ =>
        {
            using var response = await owner.Client.CreateAsync(body);
            return (response.StatusCode, Code: response.StatusCode == HttpStatusCode.Conflict ? (await response.ReadErrorAsync()).Code : "");
        }));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(5, responses.Count(r => r.Code == ErrorCodes.DuplicateListing));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Listings.CountAsync(l => l.OwnerId == owner.UserId)));
    }

    // ---- Günlük ilan kotası ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_daily_creation_quota_is_429_with_retry_after_and_resets_the_next_day()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var other = await factory.ActorAsync(UserRole.Company);
        for (var i = 0; i < 5; i++)
        {
            var created = await owner.Client.CreateOkAsync(Body());
            // Açık ilan sınırına takılmamak için silinir; silmek kotayı geri vermez.
            await owner.Client.DeleteAsync($"/api/listings/{created.IdOf()}");
        }

        using var limited = await owner.Client.CreateAsync(Body());
        var (retryAfter, message) = await limited.ExpectRateLimitedAsync();

        Assert.InRange(retryAfter, 3600, 86400);
        Assert.Contains("5", message);
        Assert.Equal(HttpStatusCode.Created, (await other.Client.CreateAsync(Body())).StatusCode);

        factory.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.Created, (await owner.Client.CreateAsync(Body())).StatusCode);
    }

    [Fact]
    public async Task Requests_that_fail_validation_or_hit_other_limits_do_not_consume_the_daily_quota()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var invalid = Body();
        invalid["title"] = "";
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.CreateAsync(invalid)).StatusCode);
        }

        var body = Body();
        await owner.Client.CreateOkAsync(body);
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.Conflict, (await owner.Client.CreateAsync(body)).StatusCode);
        }

        Assert.Equal(1, await CounterAsync("listing.create", owner.UserId));
    }

    // ---- Günlük düzenleme kotası -----------------------------------------------------------------------------------------

    [Fact]
    public async Task The_daily_edit_quota_counts_real_changes_only()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = Body();
        var created = await owner.Client.CreateOkAsync(body);
        var url = $"/api/listings/{created.IdOf()}";

        // Değişmeyen içerikli çağrılar kotaya yazılmaz.
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutJsonAsync(url, body)).StatusCode);
        }

        for (var i = 1; i <= 3; i++)
        {
            body["description"] = $"Değişiklik {i}";
            Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutJsonAsync(url, body)).StatusCode);
        }

        // Hak bitse de iletişim rızası geri alınabilir.
        body["contact"] = new { allowCall = false, allowWhatsApp = false };
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutJsonAsync(url, body)).StatusCode);

        body["description"] = "Değişiklik 4";
        using var limited = await owner.Client.PutJsonAsync(url, body);
        await limited.ExpectRateLimitedAsync();
        Assert.Equal("Değişiklik 3", (await factory.ReadListingAsync(created.IdOf())).Description);

        factory.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.OK, (await owner.Client.PutJsonAsync(url, body)).StatusCode);
    }

    [Fact]
    public async Task Invalid_edits_do_not_consume_the_edit_quota()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = Body();
        var created = await owner.Client.CreateOkAsync(body);
        var broken = new Dictionary<string, object?>(body) { ["description"] = "ara 0532 123 45 67" };
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", broken)).StatusCode);
        }

        Assert.Equal(0, await CounterAsync("listing.update", owner.UserId));
    }

    // ---- Liste ve arama üst sınırları ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_list_and_search_never_return_more_than_their_caps_whatever_limit_is_asked()
    {
        factory.StartFreshDay();
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        for (var i = 0; i < 8; i++)
        {
            await factory.SeedListingAsync(company.UserId);
        }

        var client = factory.Anonymous();

        Assert.Equal(5, (await client.GetIdsAsync("/api/listings?limit=1000")).Count);
        Assert.Equal(5, (await client.GetIdsAsync("/api/listings")).Count);
        Assert.Equal(3, (await client.GetIdsAsync("/api/listings?limit=3")).Count);
        Assert.Equal(5, (await client.GetIdsAsync("/api/search/listings?limit=1000")).Count);
        Assert.Equal(5, (await client.GetIdsAsync("/api/search/listings")).Count);
        Assert.Equal(2, (await client.GetIdsAsync("/api/search/listings?limit=2")).Count);
    }

    // ---- Favori sınırı ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_favorites_cap_is_409_limit_reached_but_existing_favorites_and_removals_still_work()
    {
        factory.StartFreshDay();
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var ids = new List<Guid>();
        for (var i = 0; i < 4; i++)
        {
            ids.Add(await factory.SeedListingAsync(company.UserId));
        }

        foreach (var id in ids.Take(3))
        {
            Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{id}", null)).StatusCode);
        }

        using var over = await fan.Client.PutAsync($"/api/favorites/{ids[3]}", null);
        Assert.Equal(HttpStatusCode.Conflict, over.StatusCode);
        Assert.Equal(ErrorCodes.LimitReached, (await over.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{ids[0]}", null)).StatusCode);

        await fan.Client.DeleteAsync($"/api/favorites/{ids[0]}");
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{ids[3]}", null)).StatusCode);
    }

    [Fact]
    public async Task Parallel_favorite_adds_cannot_exceed_the_cap()
    {
        factory.StartFreshDay();
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var ids = new List<Guid>();
        for (var i = 0; i < 8; i++)
        {
            ids.Add(await factory.SeedListingAsync(company.UserId));
        }

        var statuses = await Task.WhenAll(ids.Select(async id =>
        {
            using var response = await fan.Client.PutAsync($"/api/favorites/{id}", null);
            return response.StatusCode;
        }));

        Assert.DoesNotContain(statuses, s => (int)s >= 500);
        Assert.Equal(3, await factory.WithDbAsync(db => db.Favorites.CountAsync(f => f.UserId == fan.UserId)));
    }

    // ---- Şikâyet kotası --------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_daily_report_quota_counts_distinct_listings_and_repeating_a_report_costs_nothing()
    {
        factory.StartFreshDay();
        var company = await factory.CompanyAsync();
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var ids = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            ids.Add(await factory.SeedListingAsync(company.UserId));
        }

        var body = new { reason = "spam", note = "" };
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.NoContent, (await reporter.Client.PostJsonAsync($"/api/listings/{ids[0]}/reports", body)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.NoContent, (await reporter.Client.PostJsonAsync($"/api/listings/{ids[1]}/reports", body)).StatusCode);
        using var limited = await reporter.Client.PostJsonAsync($"/api/listings/{ids[2]}/reports", body);
        await limited.ExpectRateLimitedAsync();
        // Kota dolu olsa da daha önce şikâyet edilen ilan hata vermez.
        Assert.Equal(HttpStatusCode.NoContent, (await reporter.Client.PostJsonAsync($"/api/listings/{ids[0]}/reports", body)).StatusCode);
        Assert.Equal(2, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ReporterId == reporter.UserId)));

        factory.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(HttpStatusCode.NoContent, (await reporter.Client.PostJsonAsync($"/api/listings/{ids[2]}/reports", body)).StatusCode);
    }

    [Fact]
    public async Task Parallel_reports_of_one_listing_consume_the_daily_quota_once_and_write_no_error_log()
    {
        factory.StartFreshDay();
        var company = await factory.CompanyAsync();
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var first = await factory.SeedListingAsync(company.UserId);
        var second = await factory.SeedListingAsync(company.UserId);
        var third = await factory.SeedListingAsync(company.UserId);
        var body = new { reason = "spam", note = "" };
        factory.Logs.Clear();

        var statuses = await Task.WhenAll(Enumerable.Range(0, 12).Select(async _ =>
        {
            using var response = await reporter.Client.PostJsonAsync($"/api/listings/{first}/reports", body);
            return response.StatusCode;
        }));

        // Yarışı kaybedenler de sessizce başarılıdır; tek satır, tek kota birimi, hata günlüğü yok.
        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.NoContent, s));
        Assert.Equal(1, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == first && r.ReporterId == reporter.UserId)));
        Assert.Equal(1, await CounterAsync("report.create", reporter.UserId));
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Level >= LogLevel.Error);

        // Günlük hak 2: ilk ilan bir birim harcadı; ikincisi kabul, üçüncüsü sınırda.
        Assert.Equal(HttpStatusCode.NoContent, (await reporter.Client.PostJsonAsync($"/api/listings/{second}/reports", body)).StatusCode);
        using var limited = await reporter.Client.PostJsonAsync($"/api/listings/{third}/reports", body);
        await limited.ExpectRateLimitedAsync();
    }
}
