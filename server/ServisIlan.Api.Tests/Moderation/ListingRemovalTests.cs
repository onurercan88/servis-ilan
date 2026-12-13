using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Moderation;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>POST /api/moderation/listings/{id}/remove: yayındaki ilanı yayından kaldırma.</summary>
public class ListingRemovalTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private const string Reason = "Yanıltıcı ücret bilgisi içeriyor";

    private static Task<HttpResponseMessage> RemoveAsync(HttpClient client, Guid id, string? reason = Reason) =>
        client.PostJsonAsync($"/api/moderation/listings/{id}/remove", new { reason });

    private Task<Listing> ListingAsync(Guid id) => factory.WithDbAsync(db => db.Listings.AsNoTracking().SingleAsync(l => l.Id == id));

    [Fact]
    public async Task A_removed_listing_leaves_every_public_surface_and_the_owner_is_told_why()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);
        using (var added = await fan.Client.PutAsync($"/api/favorites/{id}", null))
        {
            Assert.Equal(HttpStatusCode.NoContent, added.StatusCode);
        }

        var removed = await (await RemoveAsync(moderator.Client, id, $"  {Reason}  ")).OkAsync();

        Assert.Equal("rejected", removed.GetProperty("moderation").GetString());
        Assert.Equal(Reason, removed.GetProperty("rejectionReason").GetString());
        Assert.Equal("Zeynep A.", removed.GetProperty("reviewedByName").GetString());

        var company = await factory.Anonymous().GetOkAsync($"/api/companies/{owner.CompanyId}/listings");
        Assert.Equal(0, company.GetArrayLength());
        using var detail = await factory.Anonymous().GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        using var contact = await fan.Client.GetAsync($"/api/listings/{id}/contact");
        Assert.Equal(HttpStatusCode.NotFound, contact.StatusCode);
        Assert.Equal(0, (await fan.Client.GetOkAsync("/api/favorites")).GetArrayLength());

        var notification = Assert.Single(await factory.NotificationsOfAsync(owner.UserId), n => n.Type == NotificationType.ListingRejected);
        Assert.Equal(NotificationMessages.RemovedTitle, notification.Title);
        Assert.Contains(Reason, notification.Body);
        Assert.Equal(id, notification.ListingId);
        var audit = Assert.Single(await factory.AuditOfAsync(id), a => a.Action == "listing.remove");
        Assert.Equal(moderator.UserId, audit.ActorId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("    ")]
    [InlineData("abc")]
    [InlineData("Beni arayın 0532 111 22 33")]
    public async Task An_invalid_reason_is_400_and_the_listing_stays(string? reason)
    {
        var owner = await factory.ActorAsync();
        var moderator = await factory.ModeratorAsync();
        var id = await factory.SeedListingAsync(owner.UserId);

        using var response = await RemoveAsync(moderator.Client, id, reason);

        await response.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.InvalidReason);
        Assert.Equal(ModerationStatus.Approved, (await ListingAsync(id)).Moderation);
    }

    [Fact]
    public async Task Staff_cannot_remove_their_own_listing()
    {
        var moderator = await factory.ModeratorAsync();
        var id = await factory.SeedListingAsync(moderator.UserId, ListingType.DriverSeeking);

        using var response = await RemoveAsync(moderator.Client, id);

        await response.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        Assert.Equal(ModerationStatus.Approved, (await ListingAsync(id)).Moderation);
    }

    [Fact]
    public async Task Only_approved_listings_can_be_removed_and_only_once()
    {
        var owner = await factory.ActorAsync();
        var moderator = await factory.ModeratorAsync();
        var pending = await factory.PendingListingAsync(owner.UserId);
        var approved = await factory.SeedListingAsync(owner.UserId);

        using var onPending = await RemoveAsync(moderator.Client, pending);
        await onPending.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);

        await (await RemoveAsync(moderator.Client, approved)).OkAsync();
        using var again = await RemoveAsync(moderator.Client, approved);
        await again.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        Assert.Single(await factory.NotificationsOfAsync(owner.UserId), n => n.Type == NotificationType.ListingRejected);
    }

    [Fact]
    public async Task A_stale_version_cannot_remove_the_corrected_listing()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        var id = created.IdOf();
        var seen = created.GetProperty("submittedAt").GetDateTimeOffset();
        await (await moderator.Client.ApproveAsync(id)).OkAsync();
        var url = $"/api/moderation/listings/{id}/remove";

        // Yetkilinin ekranındaki sürümden sonra ilan yeniden gönderilip onaylanmış gibi.
        using var stale = await moderator.Client.PostJsonAsync(url, new { reason = Reason, submittedAt = seen.AddMinutes(-5) });
        await stale.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.Conflict);
        Assert.Equal(ModerationStatus.Approved, (await ListingAsync(id)).Moderation);

        await (await moderator.Client.PostJsonAsync(url, new { reason = Reason, submittedAt = seen })).OkAsync();
    }

    [Fact]
    public async Task The_owner_can_fix_and_resubmit_a_removed_listing()
    {
        var owner = await factory.CompanyAsync();
        var moderator = await factory.ModeratorAsync();
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        var id = created.IdOf();
        await (await moderator.Client.ApproveAsync(id)).OkAsync();
        await (await RemoveAsync(moderator.Client, id)).OkAsync();

        using var renew = await owner.Client.PostAsync($"/api/listings/{id}/renew", null);
        await renew.AssertErrorAsync(HttpStatusCode.Conflict, ErrorCodes.InvalidState);
        using var update = await owner.Client.PutJsonAsync($"/api/listings/{id}", ListingTestSupport.Request(ListingType.DriverWanted));
        var updated = await update.OkAsync();

        Assert.Equal("pending", updated.GetProperty("moderation").GetString());
    }
}
