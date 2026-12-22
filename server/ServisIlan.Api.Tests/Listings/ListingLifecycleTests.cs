using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>PUT, DELETE, unpublish, renew: sahiplik, onay döngüsü ve süre kuralları.</summary>
public class ListingLifecycleTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    private static readonly TimeSpan Fourteen = TimeSpan.FromDays(14);

    /// <summary>İlanı API ile oluşturur ve (istenirse) yetkili kararını doğrudan veritabanına yazar.</summary>
    private async Task<(JsonElement Listing, Dictionary<string, object?> Body)> CreateApprovedAsync(HttpClient client, ListingType type = ListingType.DriverWanted)
    {
        var body = ListingTestSupport.Request(type);
        var created = await client.CreateOkAsync(body);
        await factory.ModifyAsync(created.IdOf(), l => ListingLifecycle.Approve(l, factory.Clock.GetUtcNow(), reviewerName: "Zeynep A."));
        return (created, body);
    }

    // ---- PUT -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Editing_a_pending_listing_keeps_it_pending_and_refreshes_the_submission_time()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        var created = await owner.Client.CreateOkAsync(body);
        factory.Clock.Advance(TimeSpan.FromHours(3));
        body["title"] = "Yeni başlık " + ListingTestSupport.Unique();

        using var response = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadElementAsync();
        Assert.Equal(body["title"], updated.GetProperty("title").GetString());
        Assert.Equal("pending", updated.GetProperty("moderation").GetString());
        Assert.Equal(created.GetProperty("createdAt").GetString(), updated.GetProperty("createdAt").GetString());
        Assert.Equal(factory.Clock.GetUtcNow(), updated.GetProperty("submittedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task Editing_an_approved_listing_sends_it_back_to_review_and_clears_the_decision()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, body) = await CreateApprovedAsync(owner.Client);
        var before = await factory.ReadListingAsync(created.IdOf());
        factory.Clock.Advance(TimeSpan.FromDays(2));
        await factory.ModifyAsync(created.IdOf(), l => l.Status = ListingStatus.Unpublished);
        body["description"] = "Değişen açıklama";

        var updated = await (await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body)).ReadElementAsync();

        Assert.Equal("pending", updated.GetProperty("moderation").GetString());
        Assert.Equal("published", updated.GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("rejectionReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("reviewedAt").ValueKind);
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("reviewedByName").ValueKind);
        Assert.Equal(factory.Clock.GetUtcNow(), updated.GetProperty("submittedAt").GetDateTimeOffset());
        var after = await factory.ReadListingAsync(created.IdOf());
        Assert.Equal(before.PublishedAt, after.PublishedAt);
        Assert.Equal(before.ExpiresAt, after.ExpiresAt);
        Assert.Equal("Değişen açıklama", after.Description);

        // Onay bekleyen ilan herkese kapanır.
        using var anonymous = await factory.Anonymous().GetAsync($"/api/listings/{created.IdOf()}");
        Assert.Equal(HttpStatusCode.NotFound, anonymous.StatusCode);
        Assert.DoesNotContain(created.IdOf(), await factory.Anonymous().GetIdsAsync("/api/listings"));
    }

    [Fact]
    public async Task Sending_the_same_content_changes_nothing_even_after_the_database_reordered_the_details()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, body) = await CreateApprovedAsync(owner.Client, ListingType.VehicleWanted);
        factory.Clock.Advance(TimeSpan.FromHours(5));
        // Aynı içerik, günler ve ilçeler farklı sırada: küme olarak eşittir.
        body["workDays"] = new[] { "tuesday", "monday" };

        using var response = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadElementAsync();
        Assert.Equal("approved", updated.GetProperty("moderation").GetString());
        Assert.Equal(created.GetProperty("submittedAt").GetString(), updated.GetProperty("submittedAt").GetString());
        Assert.Equal("Zeynep A.", updated.GetProperty("reviewedByName").GetString());
    }

    [Fact]
    public async Task Withdrawing_contact_consent_hides_the_phone_at_once_and_keeps_the_listing_published()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var (created, body) = await CreateApprovedAsync(owner.Client);
        var id = created.IdOf();
        var before = await factory.ReadListingAsync(id);
        factory.Clock.Advance(TimeSpan.FromHours(5));

        // Önce yalnızca WhatsApp, sonra arama izni de kapatılır.
        foreach (var allowCall in new[] { true, false })
        {
            body["contact"] = new { allowCall, allowWhatsApp = false };
            using var response = await owner.Client.PutJsonAsync($"/api/listings/{id}", body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var after = await factory.ReadListingAsync(id);
        Assert.False(after.AllowCall);
        Assert.False(after.AllowWhatsApp);
        Assert.Equal(ModerationStatus.Approved, after.Moderation);
        Assert.Equal("Zeynep A.", after.ReviewedByName);
        Assert.Equal(before.SubmittedAt, after.SubmittedAt);
        Assert.Equal(before.ExpiresAt, after.ExpiresAt);
        Assert.Contains(id, await factory.Anonymous().GetIdsAsync("/api/listings"));
        using var contact = await viewer.Client.GetAsync($"/api/listings/{id}/contact");
        Assert.Equal(HttpStatusCode.Forbidden, contact.StatusCode);

        // Yeniden açmak rızayı geri almak değildir: ilan incelemeye gider.
        body["contact"] = new { allowCall = true, allowWhatsApp = false };
        var reopened = await (await owner.Client.PutJsonAsync($"/api/listings/{id}", body)).ReadElementAsync();
        Assert.Equal("pending", reopened.GetProperty("moderation").GetString());
    }

    [Fact]
    public async Task Withdrawing_consent_together_with_another_change_still_goes_to_review()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, body) = await CreateApprovedAsync(owner.Client);
        body["contact"] = new { allowCall = false, allowWhatsApp = false };
        body["description"] = "Değişen açıklama";

        var updated = await (await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body)).ReadElementAsync();

        Assert.Equal("pending", updated.GetProperty("moderation").GetString());
    }

    [Fact]
    public async Task A_rejected_listing_is_resubmitted_even_when_the_content_is_unchanged()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        var created = await owner.Client.CreateOkAsync(body);
        await factory.ModifyAsync(created.IdOf(), l =>
        {
            l.Moderation = ModerationStatus.Rejected;
            l.RejectionReason = "Eksik bilgi";
            l.ReviewedAt = factory.Clock.GetUtcNow();
            l.ReviewedByName = "Zeynep A.";
        });
        factory.Clock.Advance(TimeSpan.FromHours(1));

        var updated = await (await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body)).ReadElementAsync();

        Assert.Equal("pending", updated.GetProperty("moderation").GetString());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("rejectionReason").ValueKind);
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("reviewedByName").ValueKind);
        Assert.Equal(factory.Clock.GetUtcNow(), updated.GetProperty("submittedAt").GetDateTimeOffset());
    }

    [Fact]
    public async Task An_admin_edit_keeps_an_approved_listing_approved_and_its_dates()
    {
        var admin = await factory.ActorAsync(UserRole.Company, StaffRole.Admin);
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        var created = await admin.Client.CreateOkAsync(body);
        factory.Clock.Advance(TimeSpan.FromDays(1));
        body["title"] = "Yönetici düzenledi " + ListingTestSupport.Unique();

        var updated = await (await admin.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body)).ReadElementAsync();

        Assert.Equal("approved", updated.GetProperty("moderation").GetString());
        Assert.Equal(body["title"], updated.GetProperty("title").GetString());
        Assert.Equal(created.GetProperty("publishedAt").GetString(), updated.GetProperty("publishedAt").GetString());
        Assert.Equal(created.GetProperty("expiresAt").GetString(), updated.GetProperty("expiresAt").GetString());
    }

    [Fact]
    public async Task An_admin_editing_an_own_unapproved_listing_publishes_it_with_fresh_dates()
    {
        var admin = await factory.ActorAsync(UserRole.Company, StaffRole.Admin);
        var body = ListingTestSupport.Request(ListingType.DriverWanted);
        var created = await admin.Client.CreateOkAsync(body);
        await factory.ModifyAsync(created.IdOf(), l =>
        {
            l.Moderation = ModerationStatus.Rejected;
            l.RejectionReason = "Eski karar";
        });
        factory.Clock.Advance(TimeSpan.FromDays(3));
        body["title"] = "Yeniden " + ListingTestSupport.Unique();

        var updated = await (await admin.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body)).ReadElementAsync();

        Assert.Equal("approved", updated.GetProperty("moderation").GetString());
        Assert.Equal(factory.Clock.GetUtcNow(), updated.GetProperty("publishedAt").GetDateTimeOffset());
        Assert.Equal(factory.Clock.GetUtcNow() + Fourteen, updated.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal(JsonValueKind.Null, updated.GetProperty("rejectionReason").ValueKind);
    }

    [Fact]
    public async Task Client_supplied_server_fields_on_update_are_ignored()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var other = await factory.ActorAsync(UserRole.Company);
        var (created, body) = await CreateApprovedAsync(owner.Client);
        var before = await factory.ReadListingAsync(created.IdOf());
        body["title"] = "Başka başlık " + ListingTestSupport.Unique();
        body["moderation"] = "approved";
        body["isFeatured"] = true;
        body["ownerId"] = other.Id;
        body["publishedAt"] = "2030-01-01T00:00:00Z";
        body["expiresAt"] = "2031-01-01T00:00:00Z";
        body["status"] = "unpublished";

        using var response = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var after = await factory.ReadListingAsync(created.IdOf());
        Assert.Equal(owner.UserId, after.OwnerId);
        Assert.Equal(ModerationStatus.Pending, after.Moderation);
        Assert.False(after.IsFeatured);
        Assert.Equal(before.PublishedAt, after.PublishedAt);
        Assert.Equal(before.ExpiresAt, after.ExpiresAt);
        Assert.Equal(ListingStatus.Published, after.Status);
    }

    [Fact]
    public async Task The_listing_type_cannot_be_changed()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        using var response = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", ListingTestSupport.Request(ListingType.HostessWanted));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal(ErrorCodes.ValidationError, error.Code);
        Assert.Equal("İlan türü değiştirilemez.", error.Message);
    }

    [Fact]
    public async Task An_invalid_update_is_400_and_leaves_the_stored_listing_unchanged()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, body) = await CreateApprovedAsync(owner.Client);
        body["description"] = "ara 0532 123 45 67";

        using var response = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", body);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var after = await factory.ReadListingAsync(created.IdOf());
        Assert.Equal(ModerationStatus.Approved, after.Moderation);
        Assert.Equal("Açıklama metni", after.Description);
    }

    [Fact]
    public async Task Only_the_owner_edits_an_approved_listing_others_get_403_and_unapproved_ones_are_404()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var stranger = await factory.ActorAsync(UserRole.Company);
        var moderator = await factory.ActorAsync(UserRole.Company, StaffRole.Moderator);
        var (approved, approvedBody) = await CreateApprovedAsync(owner.Client);
        var pendingBody = ListingTestSupport.Request(ListingType.DriverWanted);
        var pending = await owner.Client.CreateOkAsync(pendingBody);
        approvedBody["title"] = "Saldırgan başlık " + ListingTestSupport.Unique();

        foreach (var client in new[] { stranger.Client, moderator.Client })
        {
            using var forbidden = await client.PutJsonAsync($"/api/listings/{approved.IdOf()}", approvedBody);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
            Assert.Equal(ErrorCodes.Forbidden, (await forbidden.ReadErrorAsync()).Code);

            using var hidden = await client.PutJsonAsync($"/api/listings/{pending.IdOf()}", pendingBody);
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        }

        using var anonymous = await factory.Anonymous().PutJsonAsync($"/api/listings/{approved.IdOf()}", approvedBody);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var unknown = await owner.Client.PutJsonAsync($"/api/listings/{Guid.NewGuid()}", approvedBody);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.NotEqual(approvedBody["title"], (await factory.ReadListingAsync(approved.IdOf())).Title);
    }

    // ---- DELETE ----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_owner_deletes_a_listing_with_204_and_related_rows_go_with_it()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var fan = await factory.ActorAsync(UserRole.Driver);
        var (created, _) = await CreateApprovedAsync(owner.Client);
        var id = created.IdOf();
        await factory.WithDbAsync(async db =>
        {
            db.Favorites.Add(new Favorite { UserId = fan.UserId, ListingId = id, CreatedAt = factory.Clock.GetUtcNow() });
            db.ListingReports.Add(new ListingReport { ListingId = id, ReporterId = fan.UserId, Reason = ReportReason.Spam, Note = "", CreatedAt = factory.Clock.GetUtcNow() });
            db.Notifications.Add(new Notification { UserId = owner.UserId, ListingId = id, Type = NotificationType.ContactReceived, Title = "t", Body = "b", CreatedAt = factory.Clock.GetUtcNow() });
            await db.SaveChangesAsync();
        });

        using var response = await owner.Client.DeleteAsync($"/api/listings/{id}");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var gone = await factory.Anonymous().GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.NotFound, gone.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.Favorites.CountAsync(f => f.ListingId == id)));
        Assert.Equal(0, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id)));
        Assert.Equal(0, await factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.ListingId == id && n.Type == NotificationType.ContactReceived)));
    }

    [Fact]
    public async Task Deleting_someone_elses_listing_is_403_for_approved_404_for_unapproved_and_401_when_anonymous()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var stranger = await factory.ActorAsync(UserRole.Company);
        var (approved, _) = await CreateApprovedAsync(owner.Client);
        var pending = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        using var forbidden = await stranger.Client.DeleteAsync($"/api/listings/{approved.IdOf()}");
        using var hidden = await stranger.Client.DeleteAsync($"/api/listings/{pending.IdOf()}");
        using var anonymous = await factory.Anonymous().DeleteAsync($"/api/listings/{approved.IdOf()}");
        using var unknown = await owner.Client.DeleteAsync($"/api/listings/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.True(await factory.WithDbAsync(db => db.Listings.AnyAsync(l => l.Id == approved.IdOf())));
        Assert.True(await factory.WithDbAsync(db => db.Listings.AnyAsync(l => l.Id == pending.IdOf())));
    }

    [Fact]
    public async Task Deleting_twice_is_204_then_404()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        using var first = await owner.Client.DeleteAsync($"/api/listings/{created.IdOf()}");
        using var second = await owner.Client.DeleteAsync($"/api/listings/{created.IdOf()}");

        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
    }

    // ---- unpublish -------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ModerationStatus.Pending)]
    [InlineData(ModerationStatus.Approved)]
    [InlineData(ModerationStatus.Rejected)]
    public async Task Unpublish_works_in_every_moderation_state_and_keeps_the_decision(ModerationStatus moderation)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        await factory.ModifyAsync(created.IdOf(), l =>
        {
            if (moderation == ModerationStatus.Approved)
            {
                ListingLifecycle.Approve(l, factory.Clock.GetUtcNow());
            }
            else
            {
                l.Moderation = moderation;
                l.RejectionReason = moderation == ModerationStatus.Rejected ? "Eksik" : null;
            }
        });

        using var response = await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/unpublish", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var updated = await response.ReadElementAsync();
        Assert.Equal("unpublished", updated.GetProperty("status").GetString());
        Assert.Equal(ListingTestSupport.Name(moderation), updated.GetProperty("moderation").GetString());
        Assert.DoesNotContain(created.IdOf(), await factory.Anonymous().GetIdsAsync("/api/listings"));

        // İkinci çağrı hata değildir.
        using var again = await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/unpublish", null);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Unpublish_is_for_the_owner_only()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var stranger = await factory.ActorAsync(UserRole.Company);
        var (approved, _) = await CreateApprovedAsync(owner.Client);
        var pending = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));

        using var forbidden = await stranger.Client.PostAsync($"/api/listings/{approved.IdOf()}/unpublish", null);
        using var hidden = await stranger.Client.PostAsync($"/api/listings/{pending.IdOf()}/unpublish", null);
        using var anonymous = await factory.Anonymous().PostAsync($"/api/listings/{approved.IdOf()}/unpublish", null);
        using var unknown = await owner.Client.PostAsync($"/api/listings/{Guid.NewGuid()}/unpublish", null);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(ListingStatus.Published, (await factory.ReadListingAsync(approved.IdOf())).Status);
    }

    // ---- renew -----------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(ModerationStatus.Pending)]
    [InlineData(ModerationStatus.Rejected)]
    public async Task Renew_is_409_invalid_state_for_a_listing_that_is_not_approved(ModerationStatus moderation)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        await factory.ModifyAsync(created.IdOf(), l => l.Moderation = moderation);

        using var response = await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/renew", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(ErrorCodes.InvalidState, (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Renewing_an_active_listing_extends_the_expiry_but_not_the_published_date()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, _) = await CreateApprovedAsync(owner.Client);
        var publishedAt = (await factory.ReadListingAsync(created.IdOf())).PublishedAt;
        factory.Clock.Advance(TimeSpan.FromDays(5));

        var renewed = await (await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/renew", null)).ReadElementAsync();

        Assert.Equal(publishedAt, renewed.GetProperty("publishedAt").GetDateTimeOffset());
        Assert.Equal(factory.Clock.GetUtcNow() + Fourteen, renewed.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal("approved", renewed.GetProperty("moderation").GetString());
    }

    [Fact]
    public async Task Renewing_an_expired_listing_republishes_it_at_the_top_of_the_list()
    {
        await factory.ClearListingsAsync();
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, _) = await CreateApprovedAsync(owner.Client);
        var newer = await factory.SeedListingAsync(owner.UserId, entity: l => l.PublishedAt = factory.Clock.GetUtcNow().AddDays(1));
        factory.Clock.Advance(TimeSpan.FromDays(20));
        Assert.DoesNotContain(created.IdOf(), await factory.Anonymous().GetIdsAsync("/api/listings"));

        var renewed = await (await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/renew", null)).ReadElementAsync();

        Assert.Equal(factory.Clock.GetUtcNow(), renewed.GetProperty("publishedAt").GetDateTimeOffset());
        Assert.Equal(factory.Clock.GetUtcNow() + Fourteen, renewed.GetProperty("expiresAt").GetDateTimeOffset());
        Assert.Equal([created.IdOf()], await factory.Anonymous().GetIdsAsync("/api/listings"));
        _ = newer;
    }

    [Fact]
    public async Task Renewing_an_unpublished_listing_republishes_it()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, _) = await CreateApprovedAsync(owner.Client);
        await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/unpublish", null);
        factory.Clock.Advance(TimeSpan.FromDays(1));

        var renewed = await (await owner.Client.PostAsync($"/api/listings/{created.IdOf()}/renew", null)).ReadElementAsync();

        Assert.Equal("published", renewed.GetProperty("status").GetString());
        Assert.Equal(factory.Clock.GetUtcNow(), renewed.GetProperty("publishedAt").GetDateTimeOffset());
        Assert.Contains(created.IdOf(), await factory.Anonymous().GetIdsAsync("/api/listings"));
    }

    [Fact]
    public async Task Renew_is_for_the_owner_only()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var stranger = await factory.ActorAsync(UserRole.Company);
        var (approved, _) = await CreateApprovedAsync(owner.Client);

        using var forbidden = await stranger.Client.PostAsync($"/api/listings/{approved.IdOf()}/renew", null);
        using var anonymous = await factory.Anonymous().PostAsync($"/api/listings/{approved.IdOf()}/renew", null);
        using var unknown = await owner.Client.PostAsync($"/api/listings/{Guid.NewGuid()}/renew", null);

        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    // ---- Eşzamanlılık ----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Concurrent_edits_of_one_listing_never_return_500()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var (created, body) = await CreateApprovedAsync(owner.Client);

        var responses = await Task.WhenAll(Enumerable.Range(0, 8).Select(async i =>
        {
            var copy = new Dictionary<string, object?>(body) { ["title"] = $"Eşzamanlı {i} {ListingTestSupport.Unique()}" };
            using var response = await owner.Client.PutJsonAsync($"/api/listings/{created.IdOf()}", copy);
            return response.StatusCode;
        }));

        Assert.All(responses, status => Assert.True(status is HttpStatusCode.OK or HttpStatusCode.Conflict, status.ToString()));
        Assert.Contains(HttpStatusCode.OK, responses);
    }
}
