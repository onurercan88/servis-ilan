using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>GET /api/moderation/reports(/count) ve POST .../reports/dismiss. Sınıf içi testler sıralıdır; her test tabloyu boşaltır.</summary>
public class ReportReviewTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private Task ClearReportsAsync() => factory.WithDbAsync(db => db.ListingReports.ExecuteDeleteAsync());

    private async Task ReportAsync(Guid listingId, string reason = "spam", string note = "")
    {
        var reporter = await factory.ActorAsync(UserRole.Driver);
        using var response = await reporter.Client.PostJsonAsync($"/api/listings/{listingId}/reports", new { reason, note });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<List<JsonElement>> ReportsAsync(HttpClient client) =>
        (await client.GetOkAsync("/api/moderation/reports")).EnumerateArray().ToList();

    private static async Task<int> CountAsync(HttpClient client) =>
        (await client.GetOkAsync("/api/moderation/reports/count")).GetProperty("count").GetInt32();

    private static Task<HttpResponseMessage> DismissAsync(HttpClient client, Guid listingId, string? until = null) =>
        client.PostJsonAsync($"/api/moderation/listings/{listingId}/reports/dismiss", new { until });

    [Fact]
    public async Task Reports_are_grouped_by_listing_oldest_first_without_reporter_identity()
    {
        await ClearReportsAsync();
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var first = await factory.SeedListingAsync(owner.UserId);
        var second = await factory.SeedListingAsync(owner.UserId);

        await ReportAsync(first, "fraud", "Ön ödeme istiyor");
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await ReportAsync(second);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await ReportAsync(first, "misleading");

        var rows = await ReportsAsync(moderator.Client);

        Assert.Equal([first, second], rows.Select(r => r.GetProperty("listing").IdOf()));
        Assert.Equal(2, rows[0].GetProperty("reportCount").GetInt32());
        var reports = rows[0].GetProperty("reports").EnumerateArray().ToList();
        Assert.Equal(["misleading", "fraud"], reports.Select(r => r.GetProperty("reason").GetString()));
        Assert.Equal("Ön ödeme istiyor", reports[1].GetProperty("note").GetString());
        // Şikâyet edenin kimliği hiçbir alanda yoktur.
        Assert.All(reports, r => Assert.Equal(["createdAt", "note", "reason"], r.EnumerateObject().Select(p => p.Name).Order()));
        Assert.Equal(2, await CountAsync(moderator.Client));
    }

    [Fact]
    public async Task A_dismissed_report_leaves_the_list_and_is_audited_but_stays_as_evidence()
    {
        await ClearReportsAsync();
        var owner = await factory.ActorAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.SeedListingAsync(owner.UserId);
        await ReportAsync(id);
        await ReportAsync(id);

        using var response = await moderator.Client.PostAsync($"/api/moderation/listings/{id}/reports/dismiss", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(await ReportsAsync(moderator.Client));
        Assert.Equal(0, await CountAsync(moderator.Client));
        Assert.Equal(2, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id && r.ResolvedAt != null)));
        var audit = Assert.Single(await factory.AuditOfAsync(id), a => a.Action == "report.dismiss");
        Assert.Equal(moderator.UserId, audit.ActorId);

        // Tekrar kapatma sessizce başarılıdır ve yeni denetim kaydı yazmaz.
        using var again = await DismissAsync(moderator.Client, id);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        Assert.Single(await factory.AuditOfAsync(id), a => a.Action == "report.dismiss");

        await ReportAsync(id);
        Assert.Equal(1, await CountAsync(moderator.Client));
    }

    [Fact]
    public async Task Dismiss_until_keeps_reports_the_moderator_has_not_seen()
    {
        await ClearReportsAsync();
        var owner = await factory.ActorAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.SeedListingAsync(owner.UserId);
        await ReportAsync(id);
        var seen = (await ReportsAsync(moderator.Client)).Single().GetProperty("reports")[0].GetProperty("createdAt").GetString();
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await ReportAsync(id, "fraud");

        using var response = await DismissAsync(moderator.Client, id, seen);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var left = (await ReportsAsync(moderator.Client)).Single();
        Assert.Equal(1, left.GetProperty("reportCount").GetInt32());
        Assert.Equal("fraud", left.GetProperty("reports")[0].GetProperty("reason").GetString());
    }

    [Fact]
    public async Task Removing_or_rejecting_the_listing_closes_its_reports_but_approving_does_not()
    {
        await ClearReportsAsync();
        var owner = await factory.ActorAsync();
        var moderator = await factory.ModeratorAsync();
        var removed = await factory.SeedListingAsync(owner.UserId);
        var edited = await factory.SeedListingAsync(owner.UserId);
        var refused = await factory.SeedListingAsync(owner.UserId);
        await ReportAsync(removed);
        await ReportAsync(edited);
        await ReportAsync(refused);
        // İkisi de yeniden onaya döner (sahibi içeriği değiştirdi).
        await factory.WithDbAsync(db => db.Listings.Where(l => l.Id == edited || l.Id == refused)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.Moderation, ModerationStatus.Pending)));
        Assert.Equal(1, await CountAsync(moderator.Client));

        await (await moderator.Client.PostJsonAsync($"/api/moderation/listings/{removed}/remove", new { reason = "Sahte ilan bilgisi" })).OkAsync();
        await (await moderator.Client.ApproveAsync(edited)).OkAsync();
        await (await moderator.Client.RejectAsync(refused, "Sahte ilan bilgisi")).OkAsync();

        var row = Assert.Single(await ReportsAsync(moderator.Client));
        Assert.Equal(edited, row.GetProperty("listing").IdOf());
        var open = await factory.WithDbAsync(db => db.ListingReports.Where(r => r.ResolvedAt == null).Select(r => r.ListingId).ToListAsync());
        Assert.Equal([edited], open);
    }

    [Fact]
    public async Task Staff_never_see_or_close_reports_about_their_own_listing()
    {
        await ClearReportsAsync();
        var moderator = await factory.ModeratorAsync();
        var other = await factory.ModeratorAsync();
        var id = await factory.SeedListingAsync(moderator.UserId, ListingType.DriverSeeking);
        await ReportAsync(id);

        Assert.Empty(await ReportsAsync(moderator.Client));
        Assert.Equal(0, await CountAsync(moderator.Client));
        using var response = await DismissAsync(moderator.Client, id);
        await response.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        Assert.Single(await ReportsAsync(other.Client));
    }

    [Fact]
    public async Task Listings_of_blocked_owners_are_not_listed()
    {
        await ClearReportsAsync();
        var owner = await factory.ActorAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.SeedListingAsync(owner.UserId);
        await ReportAsync(id);

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == owner.UserId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Blocked)));

        Assert.Empty(await ReportsAsync(moderator.Client));
        Assert.Equal(0, await CountAsync(moderator.Client));
    }
}
