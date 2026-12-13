using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>IQuotaCounter: tek SQL ifadesiyle atomik sabit pencere sayacı (günlük kotalar).</summary>
public class QuotaCounterTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private IQuotaCounter Counter => factory.Services.GetRequiredService<IQuotaCounter>();

    private static string Subject() => Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Allows_up_to_the_limit_then_denies_with_a_retry_after_to_the_end_of_the_window()
    {
        var subject = Subject();
        for (var i = 0; i < 3; i++)
        {
            Assert.True((await Counter.TryConsumeAsync("listing.create", subject, Day, 3)).Allowed);
        }

        var denied = await Counter.TryConsumeAsync("listing.create", subject, Day, 3);
        Assert.False(denied.Allowed);
        Assert.True(denied.RetryAfter > TimeSpan.Zero && denied.RetryAfter <= Day);
    }

    [Fact]
    public async Task Subjects_and_buckets_are_independent()
    {
        var subject = Subject();
        Assert.True((await Counter.TryConsumeAsync("a", subject, Day, 1)).Allowed);
        Assert.False((await Counter.TryConsumeAsync("a", subject, Day, 1)).Allowed);
        Assert.True((await Counter.TryConsumeAsync("b", subject, Day, 1)).Allowed);
        Assert.True((await Counter.TryConsumeAsync("a", Subject(), Day, 1)).Allowed);
    }

    [Fact]
    public async Task Window_is_aligned_to_utc_and_a_new_window_starts_a_fresh_count()
    {
        var subject = Subject();
        Assert.True((await Counter.TryConsumeAsync("daily", subject, Day, 1)).Allowed);
        Assert.False((await Counter.TryConsumeAsync("daily", subject, Day, 1)).Allowed);

        // Saat sonraki UTC gününe geçer.
        var now = factory.Clock.GetUtcNow();
        factory.Clock.Set(new DateTimeOffset(now.UtcDateTime.Date.AddDays(1).AddHours(1), TimeSpan.Zero));
        Assert.True((await Counter.TryConsumeAsync("daily", subject, Day, 1)).Allowed);
    }

    [Fact]
    public async Task Denied_attempts_do_not_inflate_the_stored_count()
    {
        var subject = Subject();
        for (var i = 0; i < 10; i++)
        {
            await Counter.TryConsumeAsync("inflate", subject, Day, 2);
        }

        var row = await factory.WithDbAsync(db => db.UsageCounters.AsNoTracking().SingleAsync(c => c.Subject == subject));
        Assert.Equal(2, row.Count);
        Assert.True(row.ExpiresAt > row.WindowStart.AddDays(1));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Non_positive_limit_denies_everything(int limit) =>
        Assert.False((await Counter.TryConsumeAsync("zero", Subject(), Day, limit)).Allowed);

    [Fact]
    public async Task Twenty_concurrent_consumers_never_exceed_the_limit()
    {
        var subject = Subject();
        var results = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Counter.TryConsumeAsync("race", subject, Day, 5))));
        Assert.Equal(5, results.Count(r => r.Allowed));
        var row = await factory.WithDbAsync(db => db.UsageCounters.AsNoTracking().SingleAsync(c => c.Subject == subject));
        Assert.Equal(5, row.Count);
    }

    [Fact]
    public async Task Works_through_the_http_pipeline_and_maps_to_429_with_retry_after()
    {
        var client = factory.CreateClient();
        var subject = Subject();
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsync($"/probe/quota?subject={subject}&limit=1", null)).StatusCode);

        var denied = await client.PostAsync($"/probe/quota?subject={subject}&limit=1", null);
        Assert.Equal(HttpStatusCode.TooManyRequests, denied.StatusCode);
        Assert.Equal("rate_limited", (await denied.ReadErrorAsync()).Code);
        Assert.True(int.Parse(Assert.Single(denied.Headers.GetValues("Retry-After"))) > 0);
    }
}
