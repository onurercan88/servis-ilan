using System.Net;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;
using ServisIlan.Api.Tests.Listings;

namespace ServisIlan.Api.Tests.Moderation;

/// <summary>
/// Yönetici araması telefon numarasını maskesiz döndürür: ele geçirilmiş bir yönetici hesabıyla numara toplamayı yavaşlatmak için
/// saatlik kota vardır (Abuse:Moderation:AdminSearchPerHour, bu fabrikada 3). Kota yöneticiye özeldir, yalnızca gerçek aramaları sayar.
/// </summary>
public class AdminSearchLimitTests(AdminSearchLimitApiFactory factory) : IClassFixture<AdminSearchLimitApiFactory>
{
    [Fact]
    public async Task The_fourth_search_in_an_hour_is_429_with_retry_after_and_the_quota_reopens_with_the_hour()
    {
        factory.StartFreshDay();
        var admin = await factory.AdminAsync();

        for (var i = 0; i < 3; i++)
        {
            using var ok = await admin.Client.GetAsync($"/api/admin/users?query=arama{i}");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using var limited = await admin.Client.GetAsync("/api/admin/users?query=arama9");
        await limited.AssertErrorAsync(HttpStatusCode.TooManyRequests, ErrorCodes.RateLimited);
        Assert.True(limited.Headers.RetryAfter?.Delta is { } wait && wait > TimeSpan.Zero && wait <= TimeSpan.FromHours(1));

        factory.Clock.Advance(TimeSpan.FromHours(1));
        using var reopened = await admin.Client.GetAsync("/api/admin/users?query=arama9");
        Assert.Equal(HttpStatusCode.OK, reopened.StatusCode);
    }

    [Fact]
    public async Task Another_admin_has_their_own_quota()
    {
        factory.StartFreshDay();
        var first = await factory.AdminAsync();
        var second = await factory.AdminAsync();
        for (var i = 0; i < 3; i++)
        {
            (await first.Client.GetAsync($"/api/admin/users?query=bir{i}")).Dispose();
        }

        using var blocked = await first.Client.GetAsync("/api/admin/users?query=bir9");
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        using var other = await second.Client.GetAsync("/api/admin/users?query=bir9");
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task Empty_symbol_only_and_too_long_queries_do_not_consume_the_quota_and_the_moderator_list_is_not_limited()
    {
        factory.StartFreshDay();
        var admin = await factory.AdminAsync();

        for (var i = 0; i < 6; i++)
        {
            (await admin.Client.GetAsync("/api/admin/users?query=")).Dispose();
            (await admin.Client.GetAsync("/api/admin/users?query=%25%25")).Dispose();
            (await admin.Client.GetAsync("/api/admin/users?query=" + new string('a', 150))).Dispose();
            using var moderators = await admin.Client.GetAsync("/api/admin/moderators");
            Assert.Equal(HttpStatusCode.OK, moderators.StatusCode);
        }

        for (var i = 0; i < 3; i++)
        {
            using var ok = await admin.Client.GetAsync($"/api/admin/users?query=gercek{i}");
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }
    }
}
