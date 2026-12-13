using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>/api/favorites: oturum sahibine özel, eşgüçlü ekleme/çıkarma, durum bilgisiyle liste.</summary>
public class FavoritesTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    [Theory]
    [InlineData("GET", "/api/favorites")]
    [InlineData("GET", "/api/favorites/ids")]
    [InlineData("PUT", "/api/favorites/6f1d2f0e-8f55-4a63-9d0a-1d2b3c4d5e6f")]
    [InlineData("DELETE", "/api/favorites/6f1d2f0e-8f55-4a63-9d0a-1d2b3c4d5e6f")]
    public async Task Every_favorites_route_needs_a_session(string method, string url)
    {
        using var response = await factory.Anonymous().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ErrorCodes.Unauthorized, (await response.ReadErrorAsync()).Code);
    }

    [Theory]
    [InlineData(UserStatus.Blocked)]
    [InlineData(UserStatus.Deleted)]
    public async Task A_favorite_whose_owner_is_no_longer_active_is_hidden_like_its_detail_page(UserStatus status)
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(company.UserId);
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{id}", null)).StatusCode);

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == company.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, status)));

        Assert.Equal(HttpStatusCode.NotFound, (await fan.Client.GetAsync($"/api/listings/{id}")).StatusCode);
        Assert.Empty(await fan.Client.GetIdsAsync("/api/favorites"));
        Assert.Equal("[]", await fan.Client.GetStringAsync("/api/favorites/ids"));
    }

    [Fact]
    public async Task Adding_is_204_and_idempotent_and_the_list_is_newest_favorite_first()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var first = await factory.SeedListingAsync(company.UserId);
        var second = await factory.SeedListingAsync(company.UserId);

        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{first}", null)).StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{second}", null)).StatusCode);
        factory.Clock.Advance(TimeSpan.FromMinutes(5));
        // Tekrar ekleme hata değildir ve sırayı değiştirmez.
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.PutAsync($"/api/favorites/{first}", null)).StatusCode);

        Assert.Equal([second, first], await fan.Client.GetIdsAsync("/api/favorites"));
        var ids = (await fan.Client.GetOkAsync("/api/favorites/ids")).EnumerateArray().Select(e => Guid.Parse(e.GetString()!)).ToList();
        Assert.Equal([second, first], ids);
        Assert.Equal(2, await factory.WithDbAsync(db => db.Favorites.CountAsync(f => f.UserId == fan.UserId)));
    }

    [Fact]
    public async Task Removing_is_204_whether_or_not_it_was_a_favorite()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(company.UserId);
        await fan.Client.PutAsync($"/api/favorites/{id}", null);

        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.DeleteAsync($"/api/favorites/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.DeleteAsync($"/api/favorites/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await fan.Client.DeleteAsync($"/api/favorites/{Guid.NewGuid()}")).StatusCode);
        Assert.Empty(await fan.Client.GetIdsAsync("/api/favorites"));
    }

    [Fact]
    public async Task Expired_and_unpublished_listings_stay_in_the_list_with_their_real_state()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var expired = await factory.SeedListingAsync(company.UserId);
        var unpublished = await factory.SeedListingAsync(company.UserId);
        await fan.Client.PutAsync($"/api/favorites/{expired}", null);
        await fan.Client.PutAsync($"/api/favorites/{unpublished}", null);
        await factory.ModifyAsync(expired, l => l.ExpiresAt = factory.Clock.GetUtcNow().AddDays(-2));
        await factory.ModifyAsync(unpublished, l => l.Status = ListingStatus.Unpublished);

        var body = await fan.Client.GetOkAsync("/api/favorites");

        var byId = body.EnumerateArray().ToDictionary(ListingTestSupport.IdOf);
        Assert.Equal(2, byId.Count);
        Assert.True(byId[expired].GetProperty("expiresAt").GetDateTimeOffset() < factory.Clock.GetUtcNow());
        Assert.Equal("published", byId[expired].GetProperty("status").GetString());
        Assert.Equal("unpublished", byId[unpublished].GetProperty("status").GetString());
    }

    [Fact]
    public async Task Unapproved_and_deleted_listings_drop_out_of_the_list_and_return_when_approved_again()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(company.UserId);
        await fan.Client.PutAsync($"/api/favorites/{id}", null);

        await factory.ModifyAsync(id, l => l.Moderation = ModerationStatus.Pending);
        Assert.Empty(await fan.Client.GetIdsAsync("/api/favorites"));
        Assert.Empty((await fan.Client.GetOkAsync("/api/favorites/ids")).EnumerateArray());

        await factory.ModifyAsync(id, l => l.Moderation = ModerationStatus.Approved);
        Assert.Equal([id], await fan.Client.GetIdsAsync("/api/favorites"));

        await company.Client.DeleteAsync($"/api/listings/{id}");
        Assert.Empty(await fan.Client.GetIdsAsync("/api/favorites"));
    }

    [Fact]
    public async Task Only_approved_existing_listings_can_be_added()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var pending = await factory.SeedListingAsync(company.UserId, approved: false);
        var rejected = await factory.SeedListingAsync(company.UserId, approved: false, entity: l => l.Moderation = ModerationStatus.Rejected);

        foreach (var id in new[] { pending, rejected, Guid.NewGuid() })
        {
            using var response = await fan.Client.PutAsync($"/api/favorites/{id}", null);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
            Assert.Equal(ErrorCodes.NotFound, (await response.ReadErrorAsync()).Code);
        }

        using var malformed = await fan.Client.PutAsync("/api/favorites/l-1", null);
        Assert.Equal(HttpStatusCode.NotFound, malformed.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.Favorites.CountAsync(f => f.UserId == fan.UserId)));
    }

    [Fact]
    public async Task An_expired_or_unpublished_approved_listing_can_still_be_favorited()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var unpublished = await factory.SeedListingAsync(company.UserId, entity: l => l.Status = ListingStatus.Unpublished);

        using var response = await fan.Client.PutAsync($"/api/favorites/{unpublished}", null);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task Favorites_are_private_to_each_user()
    {
        var company = await factory.CompanyAsync();
        var first = await factory.ActorAsync(UserRole.Driver);
        var second = await factory.ActorAsync(UserRole.Hostess);
        var id = await factory.SeedListingAsync(company.UserId);
        await first.Client.PutAsync($"/api/favorites/{id}", null);

        Assert.Empty(await second.Client.GetIdsAsync("/api/favorites"));
        await second.Client.DeleteAsync($"/api/favorites/{id}");
        Assert.Equal([id], await first.Client.GetIdsAsync("/api/favorites"));
    }

    [Fact]
    public async Task Parallel_adds_of_the_same_listing_all_succeed_and_save_one_row()
    {
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(company.UserId);

        var statuses = await Task.WhenAll(Enumerable.Range(0, 10).Select(async _ =>
        {
            using var response = await fan.Client.PutAsync($"/api/favorites/{id}", null);
            return response.StatusCode;
        }));

        Assert.All(statuses, s => Assert.Equal(HttpStatusCode.NoContent, s));
        Assert.Equal(1, await factory.WithDbAsync(db => db.Favorites.CountAsync(f => f.UserId == fan.UserId)));
    }
}
