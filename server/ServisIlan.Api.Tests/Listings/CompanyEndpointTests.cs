using System.Net;
using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>GET /api/companies/{id} ve /api/companies/{id}/listings (herkese açık; firma kimliği kullanıcı kimliği değildir).</summary>
public class CompanyEndpointTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    [Fact]
    public async Task The_public_profile_hides_the_contact_name_from_everyone_but_the_owner()
    {
        var company = await factory.CompanyAsync("Yıldız Turizm", contactName: "Ayşe Yıldız");
        var stranger = await factory.ActorAsync(UserRole.Driver);

        var forAnonymous = await factory.Anonymous().GetOkAsync($"/api/companies/{company.CompanyId}");
        var forStranger = await stranger.Client.GetOkAsync($"/api/companies/{company.CompanyId}");
        var forOwner = await company.Client.GetOkAsync($"/api/companies/{company.CompanyId}");

        foreach (var view in new[] { forAnonymous, forStranger, forOwner })
        {
            Assert.Equal(["contactName", "district", "id", "logoUrl", "name", "province"], view.EnumerateObject().Select(p => p.Name).Order().ToArray());
            Assert.Equal(company.CompanyId.ToString(), view.GetProperty("id").GetString());
            Assert.Equal("Yıldız Turizm", view.GetProperty("name").GetString());
            Assert.Equal("İstanbul", view.GetProperty("province").GetString());
            Assert.Equal("Kadıköy", view.GetProperty("district").GetString());
        }

        Assert.Equal("", forAnonymous.GetProperty("contactName").GetString());
        Assert.Equal("", forStranger.GetProperty("contactName").GetString());
        Assert.Equal("Ayşe Yıldız", forOwner.GetProperty("contactName").GetString());
    }

    [Fact]
    public async Task The_profile_never_contains_the_phone()
    {
        var company = await factory.CompanyAsync();
        var phone = await factory.PhoneOfAsync(company.UserId);

        using var response = await factory.Anonymous().GetAsync($"/api/companies/{company.CompanyId}");

        Assert.DoesNotContain(phone, await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Unknown_ids_the_user_id_and_blocked_companies_are_404_not_found()
    {
        var company = await factory.CompanyAsync();
        var blocked = await factory.CompanyAsync();
        await factory.WithDbAsync(async db =>
        {
            var user = await db.Users.FindAsync(blocked.UserId);
            user!.Status = UserStatus.Blocked;
            await db.SaveChangesAsync();
        });

        foreach (var id in new[] { Guid.NewGuid(), company.UserId, blocked.CompanyId })
        {
            foreach (var url in new[] { $"/api/companies/{id}", $"/api/companies/{id}/listings" })
            {
                using var response = await factory.Anonymous().GetAsync(url);
                Assert.True(response.StatusCode == HttpStatusCode.NotFound, url);
                Assert.Equal(ErrorCodes.NotFound, (await response.ReadErrorAsync()).Code);
            }
        }

        using var malformed = await factory.Anonymous().GetAsync("/api/companies/c-u-company");
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
    }

    [Fact]
    public async Task Company_listings_are_only_the_active_approved_ones_of_that_company_newest_first()
    {
        var company = await factory.CompanyAsync();
        var other = await factory.CompanyAsync();
        var now = factory.Clock.GetUtcNow();
        var older = await factory.SeedListingAsync(company.UserId, entity: l => l.PublishedAt = now.AddDays(-2));
        var newer = await factory.SeedListingAsync(company.UserId, entity: l => l.PublishedAt = now.AddDays(-1));
        await factory.SeedListingAsync(company.UserId, approved: false);
        await factory.SeedListingAsync(company.UserId, entity: l => l.Status = ListingStatus.Unpublished);
        await factory.SeedListingAsync(company.UserId, entity: l => l.ExpiresAt = now.AddDays(-1));
        await factory.SeedListingAsync(other.UserId);

        var ids = await factory.Anonymous().GetIdsAsync($"/api/companies/{company.CompanyId}/listings");

        Assert.Equal([newer, older], ids);
        var body = await factory.Anonymous().GetOkAsync($"/api/companies/{company.CompanyId}/listings");
        Assert.All(body.EnumerateArray(), l => Assert.Equal(company.CompanyId.ToString(), l.GetProperty("companyId").GetString()));
        Assert.All(body.EnumerateArray(), l => Assert.Equal(JsonValueKind.Null, l.GetProperty("reviewedByName").ValueKind));
    }

    [Fact]
    public async Task A_company_without_listings_returns_an_empty_list_and_limit_is_applied()
    {
        var empty = await factory.CompanyAsync();
        var busy = await factory.CompanyAsync();
        for (var i = 0; i < 4; i++)
        {
            await factory.SeedListingAsync(busy.UserId);
        }

        Assert.Empty(await factory.Anonymous().GetIdsAsync($"/api/companies/{empty.CompanyId}/listings"));
        Assert.Equal(2, (await factory.Anonymous().GetIdsAsync($"/api/companies/{busy.CompanyId}/listings?limit=2")).Count);
        using var bad = await factory.Anonymous().GetAsync($"/api/companies/{busy.CompanyId}/listings?limit=abc");
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }
}
