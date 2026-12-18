using Microsoft.Extensions.Logging;
using ServisIlan.Api.Infrastructure.Http;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>
/// /healthz önbelleği: sonuç 5 sn saklanır, eşzamanlı çağrılar tek yoklamada birleşir, kesintide günlük şişmez.
/// Veritabanı GEREKTİRMEZ (yoklama sahte bir işlevdir).
/// </summary>
public class DatabaseHealthTests
{
    /// <summary>Elle ilerletilen zaman sayacı: gerçek bekleme olmadan 5 sn'lik önbelleği sınar.</summary>
    private sealed class ManualClock : TimeProvider
    {
        private long ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => Interlocked.Read(ref ticks);

        public void Advance(TimeSpan by) => Interlocked.Add(ref ticks, by.Ticks);
    }

    private sealed class Harness
    {
        public ManualClock Clock { get; } = new();

        public LogCapture Logs { get; } = new();

        public int Probes;

        public Func<CancellationToken, Task<bool>> Behavior { get; set; } = _ => Task.FromResult(true);

        public DatabaseHealth Create(TimeSpan? probeTimeout = null)
        {
            var factory = LoggerFactory.Create(builder => builder.SetMinimumLevel(LogLevel.Trace).AddProvider(Logs));
            return new DatabaseHealth(
                token =>
                {
                    Interlocked.Increment(ref Probes);
                    return Behavior(token);
                },
                Clock,
                factory.CreateLogger<DatabaseHealth>(),
                probeTimeout);
        }
    }

    [Fact]
    public async Task Many_concurrent_callers_share_one_probe()
    {
        var harness = new Harness();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        harness.Behavior = _ => gate.Task;
        var health = harness.Create();

        var calls = Enumerable.Range(0, 100).Select(_ => health.IsHealthyAsync(CancellationToken.None)).ToList();
        Assert.Equal(1, harness.Probes);

        gate.SetResult(true);
        Assert.All(await Task.WhenAll(calls), Assert.True);
        Assert.Equal(1, harness.Probes);
    }

    [Fact]
    public async Task The_result_is_cached_for_five_seconds_and_probed_again_afterwards()
    {
        var harness = new Harness();
        var health = harness.Create();

        Assert.True(await health.IsHealthyAsync(CancellationToken.None));
        harness.Clock.Advance(TimeSpan.FromSeconds(4.9));
        Assert.True(await health.IsHealthyAsync(CancellationToken.None));
        Assert.Equal(1, harness.Probes);

        harness.Clock.Advance(TimeSpan.FromSeconds(0.2));
        Assert.True(await health.IsHealthyAsync(CancellationToken.None));
        Assert.Equal(2, harness.Probes);
    }

    [Fact]
    public async Task A_failure_is_cached_too_so_an_outage_does_not_open_a_connection_per_request()
    {
        var harness = new Harness { Behavior = _ => Task.FromResult(false) };
        var health = harness.Create();

        for (var i = 0; i < 50; i++)
        {
            Assert.False(await health.IsHealthyAsync(CancellationToken.None));
        }

        Assert.Equal(1, harness.Probes);
    }

    [Fact]
    public async Task A_throwing_probe_is_reported_as_unhealthy_never_as_an_exception()
    {
        var harness = new Harness { Behavior = _ => throw new InvalidOperationException("sahte bağlantı hatası") };
        var health = harness.Create();

        Assert.False(await health.IsHealthyAsync(CancellationToken.None));
        var entry = Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Error);
        Assert.Contains("sahte bağlantı hatası", entry.Message);
    }

    [Fact]
    public async Task Consecutive_failures_write_one_error_then_debug_and_recovery_writes_one_information()
    {
        var harness = new Harness { Behavior = _ => Task.FromResult(false) };
        var health = harness.Create();

        for (var round = 0; round < 5; round++)
        {
            Assert.False(await health.IsHealthyAsync(CancellationToken.None));
            harness.Clock.Advance(DatabaseHealth.CacheFor + TimeSpan.FromSeconds(1));
        }

        Assert.Equal(5, harness.Probes);
        Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Error);
        Assert.Equal(4, harness.Logs.Entries.Count(e => e.Level == LogLevel.Debug));
        Assert.DoesNotContain(harness.Logs.Entries, e => e.Level is LogLevel.Warning or LogLevel.Information);

        harness.Behavior = _ => Task.FromResult(true);
        Assert.True(await health.IsHealthyAsync(CancellationToken.None));
        Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Information);

        // Yeni bir kesinti yine tek Error ile başlar.
        harness.Clock.Advance(DatabaseHealth.CacheFor + TimeSpan.FromSeconds(1));
        harness.Behavior = _ => Task.FromResult(false);
        Assert.False(await health.IsHealthyAsync(CancellationToken.None));
        Assert.Equal(2, harness.Logs.Entries.Count(e => e.Level == LogLevel.Error));
    }

    [Fact]
    public async Task A_caller_that_gives_up_does_not_cancel_the_shared_probe()
    {
        var harness = new Harness();
        var gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        CancellationToken probeToken = default;
        harness.Behavior = token =>
        {
            probeToken = token;
            return gate.Task;
        };
        var health = harness.Create();

        using var cancel = new CancellationTokenSource();
        var impatient = health.IsHealthyAsync(cancel.Token);
        var patient = health.IsHealthyAsync(CancellationToken.None);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => impatient);

        Assert.False(probeToken.IsCancellationRequested);
        gate.SetResult(true);
        Assert.True(await patient);
        Assert.Equal(1, harness.Probes);
    }

    [Fact]
    public async Task A_probe_that_ignores_cancellation_is_still_cut_off_at_the_timeout_and_frees_the_waiters()
    {
        var harness = new Harness { Behavior = _ => new TaskCompletionSource<bool>().Task };
        var health = harness.Create(probeTimeout: TimeSpan.FromMilliseconds(150));

        Assert.False(await health.IsHealthyAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Single(harness.Logs.Entries, e => e.Level == LogLevel.Error);

        // Sonuç (başarısız) önbellekte: ikinci istek yeni yoklama açmaz.
        Assert.False(await health.IsHealthyAsync(CancellationToken.None));
        Assert.Equal(1, harness.Probes);
    }

    [Fact]
    public async Task The_probe_receives_a_token_that_fires_at_the_timeout()
    {
        var harness = new Harness
        {
            Behavior = async token =>
            {
                await Task.Delay(Timeout.Infinite, token);
                return true;
            },
        };
        var health = harness.Create(probeTimeout: TimeSpan.FromMilliseconds(150));

        Assert.False(await health.IsHealthyAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(10)));
    }
}
