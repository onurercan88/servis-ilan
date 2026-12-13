using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>PUT /api/admin/users/{id}/blocked ve GET /api/admin/users/blocked.</summary>
public class AccountBlockTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private static Task<HttpResponseMessage> BlockAsync(HttpClient client, Guid id, bool enabled = true) =>
        client.PutJsonAsync($"/api/admin/users/{id}/blocked", new { enabled });

    private Task<User> UserAsync(Guid id) => factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Id == id));

    [Fact]
    public async Task Blocking_signs_the_user_out_hides_their_listings_and_removes_the_moderator_role()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ModeratorAsync("Mert Kaya", UserRole.Company);
        var id = await factory.SeedListingAsync(target.UserId);

        var response = await (await BlockAsync(admin.Client, target.UserId)).OkAsync();

        Assert.Equal("none", response.GetProperty("staffRole").GetString());
        var saved = await UserAsync(target.UserId);
        Assert.Equal(UserStatus.Blocked, saved.Status);
        Assert.Equal(StaffRole.None, saved.StaffRole);
        using var me = await target.Client.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        using var detail = await factory.Anonymous().GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        var blocked = await admin.Client.GetOkAsync("/api/admin/users/blocked");
        Assert.Contains(target.UserId.ToString(), blocked.EnumerateArray().Select(u => u.GetProperty("id").GetString()));
        var audit = Assert.Single(await factory.AuditOfAsync(target.UserId), a => a.Action == "user.blocked");
        Assert.Equal(admin.UserId, audit.ActorId);
    }

    [Fact]
    public async Task Unblocking_restores_listings_but_not_old_sessions_or_the_role()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ModeratorAsync("Ali Can", UserRole.Company);
        var id = await factory.SeedListingAsync(target.UserId);
        await (await BlockAsync(admin.Client, target.UserId)).OkAsync();

        await (await BlockAsync(admin.Client, target.UserId, enabled: false)).OkAsync();

        var saved = await UserAsync(target.UserId);
        Assert.Equal(UserStatus.Active, saved.Status);
        Assert.Equal(StaffRole.None, saved.StaffRole);
        using var detail = await factory.Anonymous().GetAsync($"/api/listings/{id}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var me = await target.Client.GetAsync("/api/users/me");
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Single(await factory.AuditOfAsync(target.UserId), a => a.Action == "user.unblocked");
    }

    [Fact]
    public async Task Repeating_the_same_state_changes_nothing()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ActorAsync(UserRole.Driver);

        await (await BlockAsync(admin.Client, target.UserId, enabled: false)).OkAsync();
        await (await BlockAsync(admin.Client, target.UserId)).OkAsync();
        await (await BlockAsync(admin.Client, target.UserId)).OkAsync();

        Assert.Single(await factory.AuditOfAsync(target.UserId));
    }

    [Fact]
    public async Task Admin_accounts_cannot_be_blocked()
    {
        var admin = await factory.AdminAsync();
        var other = await factory.AdminAsync("İkinci Yönetici");

        foreach (var id in new[] { admin.UserId, other.UserId })
        {
            using var response = await BlockAsync(admin.Client, id);
            await response.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
            Assert.Equal(UserStatus.Active, (await UserAsync(id)).Status);
        }
    }

    [Fact]
    public async Task The_enabled_field_is_required_and_deleted_accounts_are_404()
    {
        var admin = await factory.AdminAsync();
        var target = await factory.ActorAsync(UserRole.Driver);
        var deleted = await factory.ActorAsync(UserRole.Driver, status: UserStatus.Deleted);

        using var missing = await admin.Client.PutJsonAsync($"/api/admin/users/{target.UserId}/blocked", new { });
        await missing.AssertErrorAsync(HttpStatusCode.BadRequest, ErrorCodes.ValidationError);
        using var gone = await BlockAsync(admin.Client, deleted.UserId);
        await gone.AssertErrorAsync(HttpStatusCode.NotFound, ErrorCodes.NotFound);
    }
}
