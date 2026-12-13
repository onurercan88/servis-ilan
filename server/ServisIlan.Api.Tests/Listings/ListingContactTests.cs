using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>GET /api/listings/{id}/contact: telefon yalnızca burada, izinle ve yayındaki ilan için döner.</summary>
public class ListingContactTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    private Task<Guid> SeedAsync(Guid ownerId, bool allowCall = true, bool allowWhatsApp = true, Action<Listing>? entity = null, bool approved = true) =>
        factory.SeedListingAsync(
            ownerId,
            tweak: b => b["contact"] = new { allowCall, allowWhatsApp },
            entity: entity,
            approved: approved);

    [Fact]
    public async Task Anonymous_request_is_401()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await SeedAsync(owner.UserId);

        using var response = await factory.Anonymous().GetAsync($"/api/listings/{id}/contact");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(ErrorCodes.Unauthorized, (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task A_listing_that_is_not_live_is_404_for_other_users()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var blocked = await factory.ActorAsync(UserRole.Company, status: UserStatus.Blocked);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var now = factory.Clock.GetUtcNow();
        var cases = new Dictionary<string, Guid>
        {
            ["onay bekleyen"] = await SeedAsync(owner.UserId, approved: false),
            ["reddedilmiş"] = await SeedAsync(owner.UserId, approved: false, entity: l => l.Moderation = ModerationStatus.Rejected),
            ["yayından kaldırılmış"] = await SeedAsync(owner.UserId, entity: l => l.Status = ListingStatus.Unpublished),
            ["süresi dolmuş"] = await SeedAsync(owner.UserId, entity: l => l.ExpiresAt = now.AddMinutes(-1)),
            ["engelli sahibin"] = await SeedAsync(blocked.UserId),
            ["olmayan"] = Guid.NewGuid(),
        };

        foreach (var (name, id) in cases)
        {
            using var response = await viewer.Client.GetAsync($"/api/listings/{id}/contact");
            Assert.True(response.StatusCode == HttpStatusCode.NotFound, $"{name}: {response.StatusCode}");
            Assert.Equal(ErrorCodes.NotFound, (await response.ReadErrorAsync()).Code);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_phone_is_returned_with_the_owners_permissions(bool allowCall, bool allowWhatsApp)
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var id = await SeedAsync(owner.UserId, allowCall, allowWhatsApp);

        using var response = await viewer.Client.GetAsync($"/api/listings/{id}/contact");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.ReadElementAsync();
        Assert.Equal(["allowCall", "allowWhatsApp", "phone"], body.EnumerateObject().Select(p => p.Name).Order().ToArray());
        Assert.Equal(await factory.PhoneOfAsync(owner.UserId), body.GetProperty("phone").GetString());
        Assert.Matches("^5[0-9]{9}$", body.GetProperty("phone").GetString()!);
        Assert.Equal(allowCall, body.GetProperty("allowCall").GetBoolean());
        Assert.Equal(allowWhatsApp, body.GetProperty("allowWhatsApp").GetBoolean());
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString() ?? "");
    }

    [Fact]
    public async Task When_the_owner_shares_nothing_others_get_403_forbidden_but_the_owner_still_sees_the_number()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        var id = await SeedAsync(owner.UserId, allowCall: false, allowWhatsApp: false);

        using var denied = await viewer.Client.GetAsync($"/api/listings/{id}/contact");
        using var own = await owner.Client.GetAsync($"/api/listings/{id}/contact");

        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        var error = await denied.ReadErrorAsync();
        Assert.Equal(ErrorCodes.Forbidden, error.Code);
        Assert.DoesNotContain(await factory.PhoneOfAsync(owner.UserId), error.Message);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
    }

    [Fact]
    public async Task The_owner_is_notified_once_while_the_notification_is_unread_and_never_learns_who_looked()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var first = await factory.ActorAsync(UserRole.Driver, fullName: "Mehmet Kaya");
        var second = await factory.ActorAsync(UserRole.Hostess, fullName: "Ayşe Çelik");
        var id = await SeedAsync(owner.UserId);

        await first.Client.GetOkAsync($"/api/listings/{id}/contact");
        await first.Client.GetOkAsync($"/api/listings/{id}/contact");
        await second.Client.GetOkAsync($"/api/listings/{id}/contact");

        var notifications = await factory.WithDbAsync(db => db.Notifications.AsNoTracking()
            .Where(n => n.UserId == owner.UserId && n.ListingId == id).ToListAsync());
        var single = Assert.Single(notifications);
        Assert.Equal(NotificationType.ContactReceived, single.Type);
        Assert.Equal("İlanınızla ilgilenen var", single.Title);
        Assert.EndsWith("ilanının iletişim bilgisi görüntülendi.", single.Body);
        Assert.DoesNotContain("Mehmet", single.Body);
        Assert.DoesNotContain("Ayşe", single.Body);
        Assert.False(single.IsRead);

        // Okunduktan sonra yeni bir ilgilenen yeni bildirim üretir.
        await factory.WithDbAsync(db => db.Notifications.Where(n => n.Id == single.Id).ExecuteUpdateAsync(s => s.SetProperty(n => n.IsRead, true)));
        var third = await factory.ActorAsync(UserRole.Driver);
        await third.Client.GetOkAsync($"/api/listings/{id}/contact");
        Assert.Equal(2, await factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.UserId == owner.UserId && n.ListingId == id)));
    }

    [Fact]
    public async Task The_owner_viewing_their_own_listing_creates_no_notification()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await SeedAsync(owner.UserId);

        await owner.Client.GetOkAsync($"/api/listings/{id}/contact");

        Assert.Equal(0, await factory.WithDbAsync(db => db.Notifications.CountAsync(n => n.ListingId == id)));
    }

    [Fact]
    public async Task The_phone_appears_in_no_other_response()
    {
        await factory.ClearListingsAsync();
        var company = await factory.CompanyAsync();
        var fan = await factory.ActorAsync(UserRole.Driver);
        var phone = await factory.PhoneOfAsync(company.UserId);
        var id = await SeedAsync(company.UserId);
        await fan.Client.PutAsync($"/api/favorites/{id}", null);

        var urls = new[]
        {
            "/api/listings",
            $"/api/listings/{id}",
            "/api/search/listings?q=servis",
            $"/api/companies/{company.CompanyId}",
            $"/api/companies/{company.CompanyId}/listings",
        };
        foreach (var url in urls)
        {
            using var response = await fan.Client.GetAsync(url);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.DoesNotContain(phone, await response.Content.ReadAsStringAsync());
        }

        foreach (var url in new[] { "/api/favorites", "/api/favorites/ids" })
        {
            using var response = await fan.Client.GetAsync(url);
            Assert.DoesNotContain(phone, await response.Content.ReadAsStringAsync());
        }

        using var mine = await company.Client.GetAsync("/api/listings/mine");
        Assert.DoesNotContain(phone, await mine.Content.ReadAsStringAsync());
    }
}
