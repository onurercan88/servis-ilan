using System.Net;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>
/// Yetki matrisi (README "Sunucuda zorunlu kurallar"): /api/moderation/* moderatör ve yöneticiye, /api/admin/* yalnızca yöneticiye açıktır.
/// Anonim 401, yetkisiz oturum 403 alır. Rol her istekte veritabanından okunur.
/// </summary>
public class ModerationAccessTests(ModerationApiFactory factory) : IClassFixture<ModerationApiFactory>
{
    private static readonly Guid Unknown = Guid.Parse("01950000-0000-7000-8000-000000000001");

    private sealed record Endpoint(string Name, HttpMethod Method, string Url, string? Body, bool AdminOnly, HttpStatusCode StaffStatus);

    /// <summary>Her uç ve yetkili çağırınca beklenen durum (olmayan kayıt: 404; liste/sayı: 200).</summary>
    private static readonly Endpoint[] Endpoints =
    [
        new("queue", HttpMethod.Get, "/api/moderation/listings?status=pending", null, false, HttpStatusCode.OK),
        new("count", HttpMethod.Get, "/api/moderation/count", null, false, HttpStatusCode.OK),
        new("approve", HttpMethod.Post, $"/api/moderation/listings/{Unknown}/approve", null, false, HttpStatusCode.NotFound),
        new("reject", HttpMethod.Post, $"/api/moderation/listings/{Unknown}/reject", """{"reason":"Eksik bilgi var"}""", false, HttpStatusCode.NotFound),
        new("moderators", HttpMethod.Get, "/api/admin/moderators", null, true, HttpStatusCode.OK),
        new("search", HttpMethod.Get, "/api/admin/users?query=zzzz", null, true, HttpStatusCode.OK),
        new("set-moderator", HttpMethod.Put, $"/api/admin/users/{Unknown}/moderator", """{"enabled":true}""", true, HttpStatusCode.NotFound),
        new("remove", HttpMethod.Post, $"/api/moderation/listings/{Unknown}/remove", """{"reason":"Eksik bilgi var"}""", false, HttpStatusCode.NotFound),
        new("reports", HttpMethod.Get, "/api/moderation/reports", null, false, HttpStatusCode.OK),
        new("report-count", HttpMethod.Get, "/api/moderation/reports/count", null, false, HttpStatusCode.OK),
        new("dismiss", HttpMethod.Post, $"/api/moderation/listings/{Unknown}/reports/dismiss", null, false, HttpStatusCode.NotFound),
        new("blocked", HttpMethod.Get, "/api/admin/users/blocked", null, true, HttpStatusCode.OK),
        new("set-blocked", HttpMethod.Put, $"/api/admin/users/{Unknown}/blocked", """{"enabled":true}""", true, HttpStatusCode.NotFound),
    ];

    public static TheoryData<string> Names => new(Endpoints.Select(e => e.Name).ToArray());

    private static Endpoint Find(string name) => Endpoints.Single(e => e.Name == name);

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, Endpoint endpoint)
    {
        var request = new HttpRequestMessage(endpoint.Method, endpoint.Url);
        if (endpoint.Body is not null)
        {
            request.Content = ModerationTestSupport.Json(endpoint.Body);
        }

        return await client.SendAsync(request);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task Anonymous_callers_get_401(string name)
    {
        using var response = await SendAsync(factory.Anonymous(), Find(name));
        await response.AssertErrorAsync(HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
    }

    [Theory]
    [MemberData(nameof(Names))]
    public async Task A_garbage_bearer_token_is_rejected_with_401(string name)
    {
        var client = factory.Anonymous().WithToken("bu-bir-anahtar-degil");
        using var response = await SendAsync(client, Find(name));
        await response.AssertErrorAsync(HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
    }

    [Theory]
    [InlineData(UserRole.Company)]
    [InlineData(UserRole.Driver)]
    [InlineData(UserRole.Hostess)]
    public async Task Ordinary_users_of_every_role_get_403_on_every_staff_endpoint(UserRole role)
    {
        var user = await factory.ActorAsync(role);
        foreach (var endpoint in Endpoints)
        {
            using var response = await SendAsync(user.Client, endpoint);
            await response.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
        }
    }

    [Fact]
    public async Task A_moderator_reaches_moderation_endpoints_but_not_admin_endpoints()
    {
        var moderator = await factory.ModeratorAsync();
        foreach (var endpoint in Endpoints)
        {
            using var response = await SendAsync(moderator.Client, endpoint);
            if (endpoint.AdminOnly)
            {
                await response.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
            }
            else
            {
                Assert.Equal(endpoint.StaffStatus, response.StatusCode);
            }
        }
    }

    [Fact]
    public async Task An_admin_reaches_both_groups()
    {
        var admin = await factory.AdminAsync();
        foreach (var endpoint in Endpoints)
        {
            using var response = await SendAsync(admin.Client, endpoint);
            Assert.Equal(endpoint.StaffStatus, response.StatusCode);
        }
    }

    [Theory]
    [InlineData(StaffRole.Moderator)]
    [InlineData(StaffRole.Admin)]
    public async Task A_blocked_staff_member_is_logged_out_not_just_denied(StaffRole role)
    {
        var blocked = await factory.ActorAsync(UserRole.Company, role, UserStatus.Blocked);
        foreach (var endpoint in Endpoints)
        {
            using var response = await SendAsync(blocked.Client, endpoint);
            await response.AssertErrorAsync(HttpStatusCode.Unauthorized, ErrorCodes.Unauthorized);
        }
    }

    [Fact]
    public async Task Role_fields_sent_by_the_client_never_grant_access()
    {
        // İstemcinin gövdeye ya da başlığa yazdığı yetki alanları hiçbir yerde okunmaz: yetki yalnızca veritabanındaki satırdandır.
        var user = await factory.ActorAsync(UserRole.Driver);
        user.Client.DefaultRequestHeaders.Add("X-Staff-Role", "admin");
        using var response = await user.Client.PostRawAsync(
            $"/api/moderation/listings/{Unknown}/reject",
            """{"reason":"Eksik bilgi var","staffRole":"admin"}""");
        await response.AssertErrorAsync(HttpStatusCode.Forbidden, ErrorCodes.Forbidden);
    }
}
