using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

public class AuthenticationTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private HttpClient Client(string? token = null)
    {
        var client = factory.CreateClient();
        return token is null ? client : client.WithToken(token);
    }

    [Fact]
    public async Task Valid_token_authenticates_and_exposes_role_from_the_database()
    {
        var (userId, token) = await factory.SeedUserAsync(UserRole.Driver);
        var response = await Client(token).GetAsync("/probe/whoami");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.ReadElementAsync();
        Assert.True(json.GetProperty("authenticated").GetBoolean());
        Assert.Equal(userId, json.GetProperty("userId").GetGuid());
        Assert.Equal("driver", json.GetProperty("role").GetString());
        Assert.Equal("none", json.GetProperty("staffRole").GetString());
        Assert.False(json.GetProperty("isStaff").GetBoolean());
    }

    [Fact]
    public async Task Request_without_a_token_on_an_anonymous_endpoint_is_anonymous()
    {
        var json = await (await Client().GetAsync("/probe/whoami")).ReadElementAsync();
        Assert.False(json.GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Secured_endpoint_without_any_attribute_requires_a_session_by_default()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().GetAsync("/probe/secured")).StatusCode);
    }

    [Theory]
    [InlineData("Bearer")]
    [InlineData("Bearer kisa")]
    [InlineData("Bearer 0123456789012345678901234567890123456789012")]    // 43 hane ama kayıtlı değil
    [InlineData("Bearer 0123456789012345678901234567890123456789012!")]   // 44 karakter
    [InlineData("Bearer ../../../../../../../../../etc/passwd/xxxxxx")]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Token abc")]
    [InlineData("")]
    public async Task Garbage_credentials_are_rejected_with_401(string header)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe/secured");
        request.Headers.TryAddWithoutValidation("Authorization", header);
        var response = await factory.CreateClient().SendAsync(request);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("unauthorized", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Bad_token_on_an_anonymous_endpoint_does_not_block_the_request()
    {
        // Eski/bozuk anahtarı olan kullanıcı oturum açma ucuna yine ulaşabilmeli.
        var response = await Client("0123456789012345678901234567890123456789012").GetAsync("/probe/whoami");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False((await response.ReadElementAsync()).GetProperty("authenticated").GetBoolean());
    }

    [Fact]
    public async Task Scheme_name_is_case_insensitive()
    {
        var (_, token) = await factory.SeedUserAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/probe/secured");
        request.Headers.TryAddWithoutValidation("Authorization", $"bearer {token}");
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task Expired_token_is_rejected_with_401()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var expired = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromSeconds(-1));
        var response = await Client(expired).GetAsync("/probe/secured");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("giriş yapın", (await response.ReadErrorAsync()).Message);
    }

    [Fact]
    public async Task Revoked_token_is_rejected_but_the_users_other_tokens_still_work()
    {
        var (userId, good) = await factory.SeedUserAsync();
        var revoked = await factory.AddTokenAsync(userId, revoked: true);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(revoked).GetAsync("/probe/secured")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(good).GetAsync("/probe/secured")).StatusCode);
    }

    [Theory]
    [InlineData(UserStatus.Blocked)]
    [InlineData(UserStatus.Deleted)]
    public async Task Token_of_a_blocked_or_deleted_user_is_rejected(UserStatus status)
    {
        var (_, token) = await factory.SeedUserAsync(status: status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(token).GetAsync("/probe/secured")).StatusCode);
    }

    [Fact]
    public async Task Blocking_a_user_takes_effect_on_the_very_next_request()
    {
        var (userId, token) = await factory.SeedUserAsync();
        Assert.Equal(HttpStatusCode.OK, (await Client(token).GetAsync("/probe/secured")).StatusCode);

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, UserStatus.Blocked)));

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(token).GetAsync("/probe/secured")).StatusCode);
    }

    [Fact]
    public async Task Role_changes_in_the_database_apply_immediately_without_a_new_token()
    {
        var (userId, token) = await factory.SeedUserAsync(UserRole.Company);
        var client = Client(token);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/probe/staff")).StatusCode);

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.StaffRole, StaffRole.Moderator)));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/probe/staff")).StatusCode);

        await factory.WithDbAsync(db => db.Users.Where(u => u.Id == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.StaffRole, StaffRole.None)));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/probe/staff")).StatusCode);
    }

    [Fact]
    public async Task Client_supplied_role_claims_are_ignored()
    {
        var (_, token) = await factory.SeedUserAsync(UserRole.Driver);
        var client = Client(token);
        client.DefaultRequestHeaders.Add("staff_role", "admin");
        client.DefaultRequestHeaders.Add("X-Staff-Role", "admin");
        var response = await client.PutJsonAsync("/probe/claim-staff", new { staffRole = "admin" });
        var json = await response.ReadElementAsync();
        Assert.Equal("admin", json.GetProperty("requested").GetString());
        Assert.Equal("none", json.GetProperty("effective").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync("/probe/admin")).StatusCode);
    }

    [Fact]
    public async Task Sliding_expiry_extends_a_token_that_was_last_used_over_a_day_ago()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var token = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(10), lastUsedAgo: TimeSpan.FromDays(2));

        Assert.Equal(HttpStatusCode.OK, (await Client(token).GetAsync("/probe/secured")).StatusCode);

        var row = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking()
            .Where(t => t.TokenHash == ServisIlan.Api.Infrastructure.Auth.TokenCodec.Hash(token)).SingleAsync());
        Assert.Equal(factory.Clock.GetUtcNow(), row.LastUsedAt);
        Assert.Equal(factory.Clock.GetUtcNow() + TimeSpan.FromDays(90), row.ExpiresAt);
    }

    [Fact]
    public async Task Token_used_within_a_day_is_not_rewritten_on_every_request()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var token = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(10), lastUsedAgo: TimeSpan.FromHours(3));
        var before = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking()
            .Where(t => t.UserId == userId && t.ExpiresAt < factory.Clock.GetUtcNow() + TimeSpan.FromDays(20)).SingleAsync());

        await Client(token).GetAsync("/probe/secured");

        var after = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking().Where(t => t.Id == before.Id).SingleAsync());
        Assert.Equal(before.LastUsedAt, after.LastUsedAt);
        Assert.Equal(before.ExpiresAt, after.ExpiresAt);
    }

    // ---- Mutlak ömür (Auth:TokenMaxAgeDays = 365, oluşturulma tarihinden) ----

    [Fact]
    public async Task A_token_past_the_absolute_max_age_is_rejected_even_though_it_is_still_in_use_and_not_expired()
    {
        var (userId, _) = await factory.SeedUserAsync();
        // 366 günlük anahtar dün kullanıldı ve kayan süresi gelecekte: yine de mutlak ömrü doldu.
        var old = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(60), lastUsedAgo: TimeSpan.FromDays(1), createdAgo: TimeSpan.FromDays(366));
        var young = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(60), lastUsedAgo: TimeSpan.FromDays(1), createdAgo: TimeSpan.FromDays(364));

        using var rejected = await Client(old).GetAsync("/probe/secured");
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
        Assert.Contains("giriş yapın", (await rejected.ReadErrorAsync()).Message);
        Assert.Equal(HttpStatusCode.OK, (await Client(young).GetAsync("/probe/secured")).StatusCode);
    }

    [Fact]
    public async Task The_absolute_cap_is_exact_the_token_is_valid_just_before_and_invalid_at_the_cap()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var justBefore = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(60), createdAgo: TimeSpan.FromDays(365) - TimeSpan.FromSeconds(1));
        var atCap = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(60), createdAgo: TimeSpan.FromDays(365));

        Assert.Equal(HttpStatusCode.OK, (await Client(justBefore).GetAsync("/probe/secured")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Client(atCap).GetAsync("/probe/secured")).StatusCode);
    }

    [Fact]
    public async Task Sliding_extension_is_clamped_to_the_absolute_cap()
    {
        var (userId, _) = await factory.SeedUserAsync();
        // 300 günlük anahtar: kayan 90 gün 390. güne taşardı; mutlak sınır 365. gündür (şimdi + 65 gün).
        var token = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(10), lastUsedAgo: TimeSpan.FromDays(2), createdAgo: TimeSpan.FromDays(300));

        Assert.Equal(HttpStatusCode.OK, (await Client(token).GetAsync("/probe/secured")).StatusCode);

        var row = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking()
            .Where(t => t.TokenHash == ServisIlan.Api.Infrastructure.Auth.TokenCodec.Hash(token)).SingleAsync());
        Assert.Equal(factory.Clock.GetUtcNow(), row.LastUsedAt);
        Assert.Equal(row.CreatedAt + TimeSpan.FromDays(365), row.ExpiresAt);
        Assert.Equal(factory.Clock.GetUtcNow() + TimeSpan.FromDays(65), row.ExpiresAt);
    }

    [Fact]
    public async Task Sliding_extension_far_from_the_cap_is_still_the_full_90_days()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var token = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(10), lastUsedAgo: TimeSpan.FromDays(2), createdAgo: TimeSpan.FromDays(100));

        await Client(token).GetAsync("/probe/secured");

        var row = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking()
            .Where(t => t.TokenHash == ServisIlan.Api.Infrastructure.Auth.TokenCodec.Hash(token)).SingleAsync());
        Assert.Equal(factory.Clock.GetUtcNow() + TimeSpan.FromDays(90), row.ExpiresAt);
    }

    [Fact]
    public async Task A_token_that_is_used_regularly_still_dies_at_the_absolute_cap()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var regular = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(90), createdAgo: TimeSpan.Zero);
        var elapsed = TimeSpan.Zero;
        try
        {
            // Her 80 günde bir kullanılan anahtar kayan süreyle yaşar...
            foreach (var step in new[] { 80, 80, 80, 80, 44 })
            {
                factory.Clock.Advance(TimeSpan.FromDays(step));
                elapsed += TimeSpan.FromDays(step);
                Assert.Equal(HttpStatusCode.OK, (await Client(regular).GetAsync("/probe/secured")).StatusCode);
            }

            // ... 364. günde hâlâ geçerli, ama kayan süre hiçbir zaman 365. günü aşmadı.
            var row = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking()
                .Where(t => t.TokenHash == ServisIlan.Api.Infrastructure.Auth.TokenCodec.Hash(regular)).SingleAsync());
            Assert.Equal(row.CreatedAt + TimeSpan.FromDays(365), row.ExpiresAt);

            factory.Clock.Advance(TimeSpan.FromDays(2));
            elapsed += TimeSpan.FromDays(2);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Client(regular).GetAsync("/probe/secured")).StatusCode);
        }
        finally
        {
            factory.Clock.Advance(-elapsed);
        }
    }

    [Fact]
    public async Task A_token_that_is_not_used_still_expires_after_90_days_while_a_used_one_lives_on()
    {
        var (userId, _) = await factory.SeedUserAsync();
        var used = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(90), createdAgo: TimeSpan.Zero);
        var unused = await factory.AddTokenAsync(userId, expiresIn: TimeSpan.FromDays(90), createdAgo: TimeSpan.Zero);
        var elapsed = TimeSpan.Zero;
        try
        {
            factory.Clock.Advance(TimeSpan.FromDays(89));
            elapsed += TimeSpan.FromDays(89);
            Assert.Equal(HttpStatusCode.OK, (await Client(used).GetAsync("/probe/secured")).StatusCode);

            factory.Clock.Advance(TimeSpan.FromDays(2));
            elapsed += TimeSpan.FromDays(2);
            Assert.Equal(HttpStatusCode.Unauthorized, (await Client(unused).GetAsync("/probe/secured")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await Client(used).GetAsync("/probe/secured")).StatusCode);
        }
        finally
        {
            factory.Clock.Advance(-elapsed);
        }
    }

    [Fact]
    public async Task Token_is_stored_only_as_a_hash()
    {
        var (_, token) = await factory.SeedUserAsync();
        var hash = ServisIlan.Api.Infrastructure.Auth.TokenCodec.Hash(token);
        var stored = await factory.WithDbAsync(db => db.AuthTokens.AsNoTracking().Where(t => t.TokenHash == hash).CountAsync());
        Assert.Equal(1, stored);
        Assert.Equal(32, hash.Length);
    }

    [Fact]
    public async Task Staff_policy_admits_moderators_and_admins_only()
    {
        var (_, none) = await factory.SeedUserAsync(UserRole.Company);
        var (_, moderator) = await factory.SeedUserAsync(staffRole: StaffRole.Moderator);
        var (_, admin) = await factory.SeedUserAsync(staffRole: StaffRole.Admin);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().GetAsync("/probe/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(none).GetAsync("/probe/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(moderator).GetAsync("/probe/staff")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(admin).GetAsync("/probe/staff")).StatusCode);
    }

    [Fact]
    public async Task Admin_policy_admits_admins_only()
    {
        var (_, none) = await factory.SeedUserAsync(UserRole.Company);
        var (_, moderator) = await factory.SeedUserAsync(staffRole: StaffRole.Moderator);
        var (_, admin) = await factory.SeedUserAsync(staffRole: StaffRole.Admin);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Client().GetAsync("/probe/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(none).GetAsync("/probe/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Client(moderator).GetAsync("/probe/admin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Client(admin).GetAsync("/probe/admin")).StatusCode);

        var json = await (await Client(admin).GetAsync("/probe/whoami")).ReadElementAsync();
        Assert.True(json.GetProperty("isStaff").GetBoolean());
        Assert.True(json.GetProperty("isAdmin").GetBoolean());
    }
}
