using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>
/// Moderasyon kuyruklarında isteğe bağlı sayfalama (limit, offset, order): parametre verilmezse eski yanıt değişmez,
/// verilirse kuyruğun 200 satırlık tavanın ötesi de okunabilir. Sınıf içi testler sıralıdır; her test tabloları boşaltır.
/// </summary>
public class ModerationQueuePagingTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private const int QueueSize = 205;

    private static List<Guid> Ids(JsonElement array) => array.EnumerateArray().Select(ListingTestSupport.IdOf).ToList();

    private static List<string> Titles(JsonElement array) => array.EnumerateArray().Select(l => l.GetProperty("title").GetString()!).ToList();

    private async Task<Actor> SeedPendingQueueAsync()
    {
        await factory.ClearListingsAsync();
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var start = factory.Clock.GetUtcNow() - TimeSpan.FromDays(10);
        await factory.WithDbAsync(async db =>
        {
            for (var i = 0; i < QueueSize; i++)
            {
                var listing = TestData.NewListing(owner.UserId, "Test Firma");
                listing.Moderation = ModerationStatus.Pending;
                listing.CreatedAt = start;
                listing.SubmittedAt = start.AddMinutes(i);
                listing.Title = $"Toplu ilan {i:D3}";
                db.Listings.Add(listing);
            }

            await db.SaveChangesAsync();
        });
        return moderator;
    }

    // ---- Onay bekleyen ilanlar -----------------------------------------------------------------------------------------

    [Fact]
    public async Task Without_parameters_the_pending_queue_is_unchanged_200_oldest_first()
    {
        var moderator = await SeedPendingQueueAsync();

        var titles = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings"));

        Assert.Equal(200, titles.Count);
        Assert.Equal("Toplu ilan 000", titles[0]);
        Assert.Equal("Toplu ilan 199", titles[^1]);
        Assert.Equal(QueueSize, (await moderator.Client.GetOkAsync("/api/moderation/count")).GetProperty("count").GetInt32());
    }

    [Fact]
    public async Task Offset_reads_the_part_of_the_queue_beyond_the_200_row_cap_without_gaps_or_repeats()
    {
        var moderator = await SeedPendingQueueAsync();

        var first = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?limit=100&offset=0"));
        var second = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?limit=100&offset=100"));
        var rest = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?limit=100&offset=200"));

        Assert.Equal(100, first.Count);
        Assert.Equal(100, second.Count);
        Assert.Equal(5, rest.Count);
        var all = first.Concat(second).Concat(rest).ToList();
        Assert.Equal(Enumerable.Range(0, QueueSize).Select(i => $"Toplu ilan {i:D3}"), all);

        // offset yalnız verilirse limit eski tavandır (200).
        var tail = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?offset=5"));
        Assert.Equal(200, tail.Count);
        Assert.Equal("Toplu ilan 005", tail[0]);
        Assert.Empty(Titles(await moderator.Client.GetOkAsync($"/api/moderation/listings?offset={QueueSize}")));
    }

    [Fact]
    public async Task Order_newest_reverses_the_pending_queue_and_oldest_is_the_default()
    {
        var moderator = await SeedPendingQueueAsync();

        var newest = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?order=newest&limit=3"));
        Assert.Equal(["Toplu ilan 204", "Toplu ilan 203", "Toplu ilan 202"], newest);

        var oldest = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?order=oldest&limit=3"));
        Assert.Equal(["Toplu ilan 000", "Toplu ilan 001", "Toplu ilan 002"], oldest);

        // newest sıralamasında da sayfalar birbirini tamamlar.
        var nextPage = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?order=newest&limit=3&offset=3"));
        Assert.Equal(["Toplu ilan 201", "Toplu ilan 200", "Toplu ilan 199"], nextPage);
    }

    [Fact]
    public async Task A_limit_above_the_cap_is_lowered_to_200()
    {
        var moderator = await SeedPendingQueueAsync();

        var titles = Titles(await moderator.Client.GetOkAsync("/api/moderation/listings?limit=5000"));

        Assert.Equal(200, titles.Count);
    }

    [Theory]
    [InlineData("/api/moderation/listings?offset=-1")]
    [InlineData("/api/moderation/listings?limit=0")]
    [InlineData("/api/moderation/listings?limit=-5")]
    [InlineData("/api/moderation/listings?order=latest")]
    [InlineData("/api/moderation/listings?order=NEWEST")]
    [InlineData("/api/moderation/listings?limit=abc")]
    [InlineData("/api/moderation/reports?offset=-1")]
    [InlineData("/api/moderation/reports?limit=0")]
    [InlineData("/api/moderation/reports?order=latest")]
    public async Task Invalid_paging_values_are_a_400_instead_of_being_silently_ignored(string url)
    {
        var moderator = await factory.ModeratorAsync();

        using var response = await moderator.Client.GetAsync(url);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Paging_does_not_open_the_queue_to_anyone_else()
    {
        var outsider = await factory.ActorAsync(UserRole.Driver);

        using var listings = await outsider.Client.GetAsync("/api/moderation/listings?limit=1&offset=0&order=newest");
        using var reports = await outsider.Client.GetAsync("/api/moderation/reports?limit=1&offset=0&order=newest");

        Assert.Equal(HttpStatusCode.Forbidden, listings.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, reports.StatusCode);
    }

    // ---- Şikâyetli ilanlar ---------------------------------------------------------------------------------------------

    private async Task ReportAsync(Guid listingId)
    {
        var reporter = await factory.ActorAsync(UserRole.Driver);
        using var response = await reporter.Client.PostJsonAsync($"/api/listings/{listingId}/reports", new { reason = "spam", note = "" });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task The_report_queue_pages_with_limit_offset_and_order_and_the_count_stays_exact()
    {
        await factory.WithDbAsync(db => db.ListingReports.ExecuteDeleteAsync());
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var first = await factory.SeedListingAsync(owner.UserId);
        var second = await factory.SeedListingAsync(owner.UserId);
        var third = await factory.SeedListingAsync(owner.UserId);

        // En eski açık şikâyet sırası: first, second, third (first'e sonradan gelen ikinci şikâyet sırayı değiştirmez).
        await ReportAsync(first);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await ReportAsync(second);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await ReportAsync(third);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        await ReportAsync(first);

        List<Guid> Listings(JsonElement array) => array.EnumerateArray().Select(r => r.GetProperty("listing").IdOf()).ToList();

        Assert.Equal([first, second, third], Listings(await moderator.Client.GetOkAsync("/api/moderation/reports")));
        Assert.Equal([first, second], Listings(await moderator.Client.GetOkAsync("/api/moderation/reports?limit=2")));
        Assert.Equal([third], Listings(await moderator.Client.GetOkAsync("/api/moderation/reports?limit=2&offset=2")));
        Assert.Equal([third, second, first], Listings(await moderator.Client.GetOkAsync("/api/moderation/reports?order=newest")));
        Assert.Equal([second], Listings(await moderator.Client.GetOkAsync("/api/moderation/reports?order=newest&limit=1&offset=1")));
        Assert.Empty(Listings(await moderator.Client.GetOkAsync("/api/moderation/reports?offset=3")));
        Assert.Equal(3, (await moderator.Client.GetOkAsync("/api/moderation/reports/count")).GetProperty("count").GetInt32());

        // Sayfalı okumada da ilan başına sayım ve şikâyet listesi aynıdır.
        var page = (await moderator.Client.GetOkAsync("/api/moderation/reports?limit=1")).EnumerateArray().Single();
        Assert.Equal(2, page.GetProperty("reportCount").GetInt32());
        Assert.Equal(2, page.GetProperty("reports").GetArrayLength());
    }
}
