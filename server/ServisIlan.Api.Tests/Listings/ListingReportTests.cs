using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>POST /api/listings/{id}/reports.</summary>
public class ListingReportTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    private static object Report(string reason = "spam", string? note = "Şüpheli ilan") => new { reason, note };

    [Fact]
    public async Task Anonymous_report_is_401_and_nothing_is_saved()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId);

        using var response = await factory.Anonymous().PostJsonAsync($"/api/listings/{id}/reports", Report());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id)));
    }

    [Theory]
    [InlineData("misleading")]
    [InlineData("inappropriate")]
    [InlineData("spam")]
    [InlineData("fraud")]
    [InlineData("other")]
    public async Task A_report_is_204_and_stored_with_the_reporter_reason_and_note(string reason)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);

        using var response = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report(reason, "  Açıklama  "));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var saved = await factory.WithDbAsync(db => db.ListingReports.AsNoTracking().SingleAsync(r => r.ListingId == id));
        Assert.Equal(reporter.UserId, saved.ReporterId);
        Assert.Equal(reason, ServisIlan.Api.Infrastructure.Json.EnumNames<ReportReason>.ToName(saved.Reason));
        Assert.Equal("Açıklama", saved.Note);
        Assert.Equal(factory.Clock.GetUtcNow(), saved.CreatedAt);
    }

    [Fact]
    public async Task The_note_is_optional()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);

        using var response = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", new { reason = "fraud" });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task A_second_reporter_is_accepted_and_the_same_reporter_twice_is_idempotent()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var first = await factory.ActorAsync(UserRole.Driver);
        var second = await factory.ActorAsync(UserRole.Hostess);
        var id = await factory.SeedListingAsync(owner.UserId);

        Assert.Equal(HttpStatusCode.NoContent, (await first.Client.PostJsonAsync($"/api/listings/{id}/reports", Report())).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await first.Client.PostJsonAsync($"/api/listings/{id}/reports", Report("fraud", "başka"))).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await second.Client.PostJsonAsync($"/api/listings/{id}/reports", Report())).StatusCode);

        Assert.Equal(2, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id)));
        // İlk şikâyet korunur (ikincisi sessizce yok sayılır).
        var firstRow = await factory.WithDbAsync(db => db.ListingReports.AsNoTracking().SingleAsync(r => r.ReporterId == first.UserId));
        Assert.Equal(ReportReason.Spam, firstRow.Reason);
    }

    [Fact]
    public async Task Unknown_and_unapproved_listings_are_404_and_your_own_listing_is_403()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var pending = await factory.SeedListingAsync(owner.UserId, approved: false);
        var own = await factory.SeedListingAsync(owner.UserId);

        foreach (var id in new[] { Guid.NewGuid(), pending })
        {
            using var hidden = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report());
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            Assert.Equal(ErrorCodes.NotFound, (await hidden.ReadErrorAsync()).Code);
        }

        using var forbidden = await owner.Client.PostJsonAsync($"/api/listings/{own}/reports", Report());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(ErrorCodes.Forbidden, (await forbidden.ReadErrorAsync()).Code);
        Assert.Equal(0, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == pending || r.ListingId == own)));
    }

    [Fact]
    public async Task Expired_or_unpublished_approved_listings_can_still_be_reported()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId, entity: l => l.Status = ListingStatus.Unpublished);

        using var response = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report());

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Theory]
    [InlineData("""{"note":"x"}""")]
    [InlineData("""{"reason":null}""")]
    [InlineData("""{"reason":"bilinmeyen"}""")]
    [InlineData("""{"reason":"Spam"}""")]
    [InlineData("""{"reason":2}""")]
    [InlineData("""{"reason":"spam","note":"0532 123 45 67 ara"}""")]
    [InlineData("{}")]
    [InlineData("not json")]
    public async Task Invalid_reports_are_400_with_the_error_shape_and_save_nothing(string json)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);

        using var response = await reporter.Client.SendRawJsonAsync(HttpMethod.Post, $"/api/listings/{id}/reports", json);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, (await response.ReadErrorAsync()).Code);
        Assert.Equal(0, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id)));
    }

    [Fact]
    public async Task A_note_over_1000_characters_is_400_and_exactly_1000_is_fine()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);

        using var tooLong = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report("spam", new string('a', 1001)));
        using var fine = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report("spam", new string('a', 1000)));

        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, fine.StatusCode);
    }

    [Fact]
    public async Task Parallel_reports_from_one_user_for_one_listing_save_exactly_one_row_and_never_500()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);

        var statuses = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            using var response = await reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report());
            return response.StatusCode;
        }));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.NoContent, s));
        Assert.Equal(1, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id)));
    }

    [Fact]
    public async Task A_listing_deleted_between_the_existence_check_and_the_insert_is_404_costs_no_quota_and_writes_no_error_log()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);
        await using var connection = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        // Çift kilidi dışarıdan tutulur: istek ilanı görür (varlık denetimi geçer), kilidi bekler; bu arada ilan silinir.
        await using var holder = await AdvisoryLocks.HoldAsync(connection, $"report.create:{reporter.UserId:N}:{id:N}");
        factory.Logs.Clear();

        var report = reporter.Client.PostJsonAsync($"/api/listings/{id}/reports", Report());
        await AdvisoryLocks.WaitForWaitersAsync(factory, 1);
        await factory.WithDbAsync(db => db.Listings.Where(l => l.Id == id).ExecuteDeleteAsync());
        await holder.CommitAsync();
        using var response = await report;

        // Yabancı anahtar ihlali (23503) 500 değil, ilan bulunamadı olur; işlem geri alındığı için kota harcanmaz.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(ErrorCodes.NotFound, (await response.ReadErrorAsync()).Code);
        Assert.Equal(0, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id)));
        var subject = await factory.QuotaSubjectAsync(reporter.UserId);
        Assert.False(await factory.WithDbAsync(db => db.UsageCounters.AnyAsync(c => c.Bucket == "report.create" && c.Subject == subject)));
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Level >= Microsoft.Extensions.Logging.LogLevel.Error);
    }
}
