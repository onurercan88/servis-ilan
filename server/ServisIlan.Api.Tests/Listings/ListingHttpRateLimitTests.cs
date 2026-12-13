using System.Net;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>Herkese açık okuma uçları için HTTP hız sınırı (IP başına dakikada 120; testte 3).</summary>
public class ListingBrowseRateLimitTests(BrowseLimitApiFactory factory) : IClassFixture<BrowseLimitApiFactory>
{
    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        return response.StatusCode;
    }

    [Fact]
    public async Task The_public_read_endpoints_share_one_per_address_limit_with_retry_after()
    {
        var company = await factory.CompanyAsync();
        var id = await factory.SeedListingAsync(company.UserId);
        var client = factory.ClientFrom();

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/api/listings"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/api/search/listings?q=servis"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, $"/api/companies/{company.CompanyId}"));

        using var limited = await client.GetAsync($"/api/listings/{id}");
        var (retryAfter, _) = await limited.ExpectRateLimitedAsync();
        Assert.InRange(retryAfter, 1, 60);
        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(client, "/api/search/listings"));
    }

    [Fact]
    public async Task Another_address_is_not_affected()
    {
        var blocked = factory.ClientFrom();
        for (var i = 0; i < 4; i++)
        {
            await StatusAsync(blocked, "/api/listings");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, await StatusAsync(blocked, "/api/listings"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(factory.ClientFrom(), "/api/listings"));
    }

    [Fact]
    public async Task Signed_in_endpoints_and_the_session_are_not_counted_in_the_browse_limit()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var client = factory.ClientFrom();

        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await StatusAsync(owner.Client, "/api/listings/mine"));
        }

        Assert.Equal(HttpStatusCode.OK, await StatusAsync(client, "/api/listings"));
    }

    [Fact]
    public async Task The_contact_endpoint_has_its_own_per_user_request_limit_even_for_the_same_listing()
    {
        var company = await factory.CompanyAsync();
        var id = await factory.SeedListingAsync(company.UserId);
        var viewer = await factory.ActorAsync(UserRole.Driver);

        // Contact: kullanıcı başına dakikada 2 ham istek (kapsam: yalnızca HTTP katmanı; aynı ilan olsa da sayılır).
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(viewer.Client, $"/api/listings/{id}/contact"));
        Assert.Equal(HttpStatusCode.OK, await StatusAsync(viewer.Client, $"/api/listings/{id}/contact"));
        using var limited = await viewer.Client.GetAsync($"/api/listings/{id}/contact");

        await limited.ExpectRateLimitedAsync();
    }
}

/// <summary>Yazan uçlar (POST/PUT/DELETE) kullanıcı başına "writes" sınırına tabidir (testte dakikada 3).</summary>
public class ListingWriteRateLimitTests(RateLimitApiFactory factory) : IClassFixture<RateLimitApiFactory>
{
    [Fact]
    public async Task Listing_writes_are_limited_per_user_while_reads_and_other_users_are_not()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var other = await factory.ActorAsync(UserRole.Company);

        // Geçersiz gövdeler de sayılır: hız sınırı doğrulamadan önce çalışır.
        for (var i = 0; i < 3; i++)
        {
            using var response = await owner.Client.SendRawJsonAsync(HttpMethod.Post, "/api/listings", "{}");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limited = await owner.Client.SendRawJsonAsync(HttpMethod.Post, "/api/listings", "{}");
        await limited.ExpectRateLimitedAsync();
        using var deleteLimited = await owner.Client.DeleteAsync($"/api/listings/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.TooManyRequests, deleteLimited.StatusCode);

        using var read = await owner.Client.GetAsync("/api/listings/mine");
        Assert.Equal(HttpStatusCode.OK, read.StatusCode);
        using var otherUser = await other.Client.SendRawJsonAsync(HttpMethod.Post, "/api/listings", "{}");
        Assert.Equal(HttpStatusCode.BadRequest, otherUser.StatusCode);
    }
}
