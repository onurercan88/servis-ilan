using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>/api/blocks: kullanıcının kullanıcıyı engellemesi ve ilan listelerindeki etkisi.</summary>
public class UserBlockTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    private static async Task BlockAsync(HttpClient client, Guid id)
    {
        using var response = await client.PutAsync($"/api/blocks/{id}", null);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<List<Guid>> IdsAsync(HttpClient client, string url) =>
        (await client.GetOkAsync(url)).EnumerateArray().Select(l => l.IdOf()).ToList();

    private static async Task<List<string?>> StringsAsync(HttpClient client, string url) =>
        (await client.GetOkAsync(url)).EnumerateArray().Select(e => e.GetString()).ToList();

    [Theory]
    [InlineData("GET", "/api/blocks")]
    [InlineData("PUT", "/api/blocks/01950000-0000-7000-8000-000000000001")]
    [InlineData("DELETE", "/api/blocks/01950000-0000-7000-8000-000000000001")]
    public async Task Anonymous_callers_get_401(string method, string url)
    {
        using var response = await factory.Anonymous().SendAsync(new HttpRequestMessage(new HttpMethod(method), url));
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task A_blocked_users_listings_disappear_for_the_blocker_only()
    {
        var blocked = await factory.CompanyAsync();
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var bystander = await factory.ActorAsync(UserRole.Driver);
        var marker = ListingTestSupport.Unique();
        var id = await factory.SeedListingAsync(blocked.UserId, tweak: body => body["title"] = $"Engel testi {marker}");
        using (var favorite = await viewer.Client.PutAsync($"/api/favorites/{id}", null))
        {
            Assert.Equal(HttpStatusCode.NoContent, favorite.StatusCode);
        }

        string[] lists = ["/api/listings", $"/api/search/listings?q={marker}", $"/api/companies/{blocked.CompanyId}/listings", "/api/favorites"];

        await BlockAsync(viewer.Client, blocked.UserId);

        foreach (var url in lists)
        {
            Assert.DoesNotContain(id, await IdsAsync(viewer.Client, url));
        }

        Assert.DoesNotContain(id.ToString(), await StringsAsync(viewer.Client, "/api/favorites/ids"));
        foreach (var url in lists[..3])
        {
            Assert.Contains(id, await IdsAsync(bystander.Client, url));
            Assert.Contains(id, await IdsAsync(factory.Anonymous(), url));
        }

        // Ayrıntı açık kalır: engel oradan kaldırılabilir.
        using var detail = await viewer.Client.GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);

        using var unblock = await viewer.Client.DeleteAsync($"/api/blocks/{blocked.UserId}");
        Assert.Equal(HttpStatusCode.NoContent, unblock.StatusCode);
        foreach (var url in lists)
        {
            Assert.Contains(id, await IdsAsync(viewer.Client, url));
        }
    }

    [Fact]
    public async Task Blocking_is_one_way()
    {
        var first = await factory.ActorAsync(UserRole.Company);
        var second = await factory.CompanyAsync();
        var mine = await factory.SeedListingAsync(first.UserId);

        await BlockAsync(first.Client, second.UserId);

        Assert.Contains(mine, await IdsAsync(second.Client, "/api/listings"));
    }

    [Fact]
    public async Task The_list_shows_public_names_only_and_blocking_twice_keeps_one_entry()
    {
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var company = await factory.CompanyAsync("Deneme Turizm A.Ş.");
        var person = await factory.ActorAsync(UserRole.Driver, fullName: "Mehmet Yılmaz");
        await BlockAsync(viewer.Client, company.UserId);
        factory.Clock.Advance(TimeSpan.FromMinutes(1));
        await BlockAsync(viewer.Client, person.UserId);
        await BlockAsync(viewer.Client, person.UserId);

        var rows = (await viewer.Client.GetOkAsync("/api/blocks")).EnumerateArray().ToList();

        Assert.Equal(["Mehmet Y.", "Deneme Turizm A.Ş."], rows.Select(r => r.GetProperty("name").GetString()));
        Assert.Equal(person.UserId.ToString(), rows[0].GetProperty("userId").GetString());
        Assert.All(rows, r => Assert.Equal(["blockedAt", "name", "userId"], r.EnumerateObject().Select(p => p.Name).Order()));
    }

    [Fact]
    public async Task Blocking_yourself_or_an_unknown_user_is_refused()
    {
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var deleted = await factory.ActorAsync(UserRole.Driver, status: UserStatus.Deleted);

        using var self = await viewer.Client.PutAsync($"/api/blocks/{viewer.UserId}", null);
        Assert.Equal(HttpStatusCode.BadRequest, self.StatusCode);
        foreach (var id in new[] { Guid.CreateVersion7(), deleted.UserId })
        {
            using var unknown = await viewer.Client.PutAsync($"/api/blocks/{id}", null);
            Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        }

        Assert.Equal(0, await factory.WithDbAsync(db => db.UserBlocks.CountAsync(b => b.BlockerId == viewer.UserId)));
    }

    [Fact]
    public async Task Deleting_an_account_removes_its_blocks_in_both_directions()
    {
        var leaver = await factory.ActorAsync(UserRole.Driver);
        var other = await factory.ActorAsync(UserRole.Driver);
        await BlockAsync(leaver.Client, other.UserId);
        await BlockAsync(other.Client, leaver.UserId);

        using var response = await leaver.Client.DeleteAsync("/api/users/me");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.UserBlocks.CountAsync(
            b => b.BlockerId == leaver.UserId || b.BlockedId == leaver.UserId)));
    }
}

/// <summary>Engellenen kullanıcı sınırı 2.</summary>
public sealed class TightBlockApiFactory : ListingsApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Abuse:Listings:MaxBlockedUsers"] = "2";
    }
}

public class UserBlockLimitTests(TightBlockApiFactory factory) : IClassFixture<TightBlockApiFactory>
{
    [Fact]
    public async Task The_limit_is_enforced_but_an_existing_block_stays_idempotent()
    {
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var targets = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            targets.Add((await factory.ActorAsync(UserRole.Driver)).UserId);
        }

        foreach (var id in targets[..2])
        {
            using var ok = await viewer.Client.PutAsync($"/api/blocks/{id}", null);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var again = await viewer.Client.PutAsync($"/api/blocks/{targets[0]}", null);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        using var third = await viewer.Client.PutAsync($"/api/blocks/{targets[2]}", null);
        Assert.Equal(HttpStatusCode.Conflict, third.StatusCode);
        Assert.Equal(ErrorCodes.LimitReached, (await third.ReadErrorAsync()).Code);
    }
}
