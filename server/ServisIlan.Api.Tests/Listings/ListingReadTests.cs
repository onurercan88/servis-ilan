using System.Net;
using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>GET /api/listings, /api/listings/{id}, /api/listings/mine.</summary>
public class ListingReadTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    // ---- Detay -----------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Anyone_reads_an_approved_listing_including_expired_and_unpublished_ones()
    {
        var company = await factory.CompanyAsync();
        var active = await factory.SeedListingAsync(company.UserId);
        var unpublished = await factory.SeedListingAsync(company.UserId, entity: l => l.Status = ListingStatus.Unpublished);
        var expired = await factory.SeedListingAsync(company.UserId, entity: l => l.ExpiresAt = factory.Clock.GetUtcNow().AddDays(-1));
        var anonymous = factory.Anonymous();
        var other = await factory.ActorAsync(UserRole.Driver);

        foreach (var id in new[] { active, unpublished, expired })
        {
            foreach (var client in new[] { anonymous, other.Client })
            {
                var listing = await client.GetOkAsync($"/api/listings/{id}");
                Assert.Equal(id, listing.IdOf());
            }
        }

        var expiredBody = await anonymous.GetOkAsync($"/api/listings/{expired}");
        Assert.Equal("published", expiredBody.GetProperty("status").GetString());
        Assert.True(expiredBody.GetProperty("expiresAt").GetDateTimeOffset() < factory.Clock.GetUtcNow());
        var unpublishedBody = await anonymous.GetOkAsync($"/api/listings/{unpublished}");
        Assert.Equal("unpublished", unpublishedBody.GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(ModerationStatus.Pending)]
    [InlineData(ModerationStatus.Rejected)]
    public async Task An_unapproved_listing_is_visible_only_to_its_owner_and_staff(ModerationStatus moderation)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId, approved: false, entity: l =>
        {
            l.Moderation = moderation;
            l.RejectionReason = moderation == ModerationStatus.Rejected ? "Eksik bilgi" : null;
        });
        var stranger = await factory.ActorAsync(UserRole.Company);
        var moderator = await factory.ActorAsync(UserRole.Company, StaffRole.Moderator);
        var admin = await factory.ActorAsync(UserRole.Company, StaffRole.Admin);

        foreach (var hidden in new[] { factory.Anonymous(), stranger.Client })
        {
            using var response = await hidden.GetAsync($"/api/listings/{id}");
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(ErrorCodes.NotFound, (await response.ReadErrorAsync()).Code);
        }

        foreach (var visible in new[] { owner.Client, moderator.Client, admin.Client })
        {
            var listing = await visible.GetOkAsync($"/api/listings/{id}");
            Assert.Equal(EnumLower(moderation), listing.GetProperty("moderation").GetString());
        }
    }

    private static string EnumLower(ModerationStatus value) => ListingTestSupport.Name(value);

    [Fact]
    public async Task Unknown_id_is_404_not_found_and_a_malformed_id_is_404_too()
    {
        using var unknown = await factory.Anonymous().GetAsync($"/api/listings/{Guid.NewGuid()}");
        using var malformed = await factory.Anonymous().GetAsync("/api/listings/l-1");

        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.Equal(ErrorCodes.NotFound, (await unknown.ReadErrorAsync()).Code);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Fact]
    public async Task A_listing_of_a_blocked_owner_is_hidden_from_the_public_but_not_from_staff()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId);
        await factory.WithDbAsync(async db =>
        {
            var user = await db.Users.FindAsync(owner.UserId);
            user!.Status = UserStatus.Blocked;
            await db.SaveChangesAsync();
        });
        var admin = await factory.ActorAsync(UserRole.Company, StaffRole.Admin);

        using var anonymous = await factory.Anonymous().GetAsync($"/api/listings/{id}");

        Assert.Equal(HttpStatusCode.NotFound, anonymous.StatusCode);
        Assert.Equal(id, (await admin.Client.GetOkAsync($"/api/listings/{id}")).IdOf());
    }

    [Fact]
    public async Task Review_details_are_shown_to_the_owner_and_staff_but_not_to_others()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId);
        var moderator = await factory.ActorAsync(UserRole.Company, StaffRole.Moderator);
        var stranger = await factory.ActorAsync(UserRole.Driver);

        foreach (var client in new[] { owner.Client, moderator.Client })
        {
            var listing = await client.GetOkAsync($"/api/listings/{id}");
            Assert.Equal("Zeynep A.", listing.GetProperty("reviewedByName").GetString());
            Assert.NotEqual(JsonValueKind.Null, listing.GetProperty("reviewedAt").ValueKind);
        }

        foreach (var client in new[] { stranger.Client, factory.Anonymous() })
        {
            var listing = await client.GetOkAsync($"/api/listings/{id}");
            Assert.Equal(JsonValueKind.Null, listing.GetProperty("reviewedByName").ValueKind);
            Assert.Equal(JsonValueKind.Null, listing.GetProperty("reviewedAt").ValueKind);
        }
    }

    [Fact]
    public async Task An_invalid_token_on_the_public_detail_is_treated_as_anonymous()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId);
        var client = factory.Anonymous().WithToken("gecersiz-anahtar");

        using var response = await client.GetAsync($"/api/listings/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- Genel liste -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Public_list_has_only_active_approved_listings_newest_first()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        var now = factory.Clock.GetUtcNow();
        var oldest = await factory.SeedListingAsync(company.UserId, entity: l => l.PublishedAt = now.AddDays(-3));
        var newest = await factory.SeedListingAsync(company.UserId, entity: l => l.PublishedAt = now.AddHours(-1));
        var middle = await factory.SeedListingAsync(company.UserId, entity: l => l.PublishedAt = now.AddDays(-1));
        await factory.SeedListingAsync(company.UserId, approved: false);
        await factory.SeedListingAsync(company.UserId, approved: false, entity: l => l.Moderation = ModerationStatus.Rejected);
        await factory.SeedListingAsync(company.UserId, entity: l => l.Status = ListingStatus.Unpublished);
        await factory.SeedListingAsync(company.UserId, entity: l => l.ExpiresAt = now.AddMinutes(-1));
        var blocked = await factory.ActorAsync(UserRole.Company, status: UserStatus.Blocked);
        await factory.SeedListingAsync(blocked.UserId);

        var ids = await factory.Anonymous().GetIdsAsync("/api/listings");

        Assert.Equal([newest, middle, oldest], ids);
    }

    [Fact]
    public async Task Featured_does_not_change_the_order_but_filters_when_true()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        var now = factory.Clock.GetUtcNow();
        var featuredOld = await factory.SeedListingAsync(company.UserId, entity: l => { l.IsFeatured = true; l.PublishedAt = now.AddDays(-2); });
        var plainNew = await factory.SeedListingAsync(company.UserId, entity: l => l.PublishedAt = now.AddDays(-1));
        var client = factory.Anonymous();

        Assert.Equal([plainNew, featuredOld], await client.GetIdsAsync("/api/listings"));
        Assert.Equal([featuredOld], await client.GetIdsAsync("/api/listings?featured=true"));
        Assert.Equal([plainNew, featuredOld], await client.GetIdsAsync("/api/listings?featured=false"));
    }

    [Fact]
    public async Task Province_filter_matches_the_work_area_or_the_destination()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        var inIstanbul = await factory.SeedListingAsync(company.UserId, ListingType.DriverWanted);
        var inAnkara = await factory.SeedListingAsync(company.UserId, ListingType.DriverWanted, b =>
            b["area"] = new { province = "Ankara", districts = new[] { "Çankaya" } });
        var toIzmir = await factory.SeedListingAsync(company.UserId, ListingType.VehicleWanted, b =>
            b["destination"] = new { province = "İzmir", districts = new[] { "Konak" } });
        var client = factory.Anonymous();

        Assert.Equal([inAnkara], await client.GetIdsAsync("/api/listings?province=Ankara"));
        Assert.Equal([toIzmir], await client.GetIdsAsync($"/api/listings?province={Uri.EscapeDataString("İzmir")}"));
        Assert.Equal(
            new[] { inIstanbul, toIzmir }.Order().ToArray(),
            (await client.GetIdsAsync($"/api/listings?province={Uri.EscapeDataString("İstanbul")}")).Order().ToArray());
        Assert.Empty(await client.GetIdsAsync("/api/listings?province=Atlantis"));
    }

    [Fact]
    public async Task Limit_is_respected_and_a_non_positive_or_missing_limit_uses_the_default()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        for (var i = 0; i < 4; i++)
        {
            await factory.SeedListingAsync(company.UserId);
        }

        var client = factory.Anonymous();

        Assert.Equal(2, (await client.GetIdsAsync("/api/listings?limit=2")).Count);
        Assert.Equal(4, (await client.GetIdsAsync("/api/listings")).Count);
        Assert.Equal(4, (await client.GetIdsAsync("/api/listings?limit=0")).Count);
        Assert.Equal(4, (await client.GetIdsAsync("/api/listings?limit=-3")).Count);
        Assert.Equal(4, (await client.GetIdsAsync("/api/listings?limit=100000")).Count);
    }

    [Fact]
    public async Task A_malformed_query_value_is_a_400_with_the_error_shape()
    {
        using var response = await factory.Anonymous().GetAsync("/api/listings?limit=abc");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ErrorCodes.ValidationError, (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Public_lists_never_leak_the_phone_or_the_reviewer()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        var phone = await factory.PhoneOfAsync(company.UserId);
        await factory.SeedListingAsync(company.UserId);

        using var response = await factory.Anonymous().GetAsync("/api/listings");
        var text = await response.Content.ReadAsStringAsync();

        Assert.DoesNotContain(phone, text);
        Assert.DoesNotContain("Zeynep", text);
        Assert.DoesNotContain("\"phone\"", text);
    }

    // ---- Benim ilanlarım -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Mine_requires_a_session()
    {
        using var response = await factory.Anonymous().GetAsync("/api/listings/mine");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ErrorCodes.Unauthorized, (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Mine_returns_all_of_my_listings_in_every_state_newest_first_and_nobody_elses()
    {
        var me = await factory.ActorAsync(UserRole.Company);
        var other = await factory.ActorAsync(UserRole.Company);
        var now = factory.Clock.GetUtcNow();
        var approved = await factory.SeedListingAsync(me.UserId, entity: l => l.PublishedAt = now.AddDays(-1));
        var expired = await factory.SeedListingAsync(me.UserId, entity: l =>
        {
            l.PublishedAt = now.AddDays(-20);
            l.ExpiresAt = now.AddDays(-6);
        });
        var unpublished = await factory.SeedListingAsync(me.UserId, entity: l =>
        {
            l.Status = ListingStatus.Unpublished;
            l.PublishedAt = now.AddDays(-2);
        });
        var rejected = await factory.SeedListingAsync(me.UserId, approved: false, entity: l =>
        {
            l.Moderation = ModerationStatus.Rejected;
            l.RejectionReason = "Eksik bilgi";
            l.CreatedAt = now.AddDays(-3);
        });
        var pending = await factory.SeedListingAsync(me.UserId, approved: false, entity: l => l.CreatedAt = now.AddHours(-2));
        await factory.SeedListingAsync(other.UserId);

        var body = await me.Client.GetOkAsync("/api/listings/mine");

        var ids = body.EnumerateArray().Select(ListingTestSupport.IdOf).ToList();
        Assert.Equal([pending, approved, unpublished, rejected, expired], ids);
        Assert.All(body.EnumerateArray(), l => Assert.Equal(me.Id, l.GetProperty("ownerId").GetString()));
        Assert.Equal("Zeynep A.", body[1].GetProperty("reviewedByName").GetString());
    }

    [Fact]
    public async Task Mine_is_empty_for_a_user_without_listings()
    {
        var me = await factory.ActorAsync(UserRole.Driver);

        var body = await me.Client.GetOkAsync("/api/listings/mine");

        Assert.Equal(0, body.GetArrayLength());
    }
}
