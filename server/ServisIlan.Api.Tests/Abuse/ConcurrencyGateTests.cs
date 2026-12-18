using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>
/// ConcurrencyGate: OTP sınır denetiminin (tek genel advisory kilit) havuzdan bağlantı tutarak bekleyen istek sayısını sınırlar.
/// Veritabanı GEREKTİRMEZ (saf mantık).
/// </summary>
public class ConcurrencyGateTests
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact]
    public async Task Entries_up_to_the_capacity_pass_immediately_and_the_next_one_waits()
    {
        var gate = new ConcurrencyGate(capacity: 3, maxWaiting: 10);
        for (var i = 0; i < 3; i++)
        {
            Assert.True(await gate.TryEnterAsync(Long, CancellationToken.None));
        }

        Assert.Equal(3, gate.Running);

        var fourth = gate.TryEnterAsync(Long, CancellationToken.None);
        Assert.False(fourth.IsCompleted);
        Assert.Equal(1, gate.Waiting);

        gate.Exit();
        Assert.True(await fourth.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.Equal(0, gate.Waiting);
        Assert.Equal(3, gate.Running);
    }

    [Fact]
    public async Task A_full_queue_rejects_immediately_without_waiting()
    {
        var gate = new ConcurrencyGate(capacity: 1, maxWaiting: 2);
        Assert.True(await gate.TryEnterAsync(Long, CancellationToken.None));
        var first = gate.TryEnterAsync(Long, CancellationToken.None);
        var second = gate.TryEnterAsync(Long, CancellationToken.None);
        Assert.Equal(2, gate.Waiting);

        // Üçüncü bekleyen sığmaz: uzun bir bekleme süresi verilse bile BEKLEMEDEN false döner.
        var third = gate.TryEnterAsync(Long, CancellationToken.None);
        Assert.True(third.IsCompleted);
        Assert.False(await third);
        Assert.Equal(2, gate.Waiting);

        gate.Exit();
        Assert.True(await first.WaitAsync(TimeSpan.FromSeconds(5)));
        gate.Exit();
        Assert.True(await second.WaitAsync(TimeSpan.FromSeconds(5)));
        gate.Exit();
        Assert.Equal(0, gate.Running);
        Assert.Equal(0, gate.Waiting);
    }

    [Fact]
    public async Task A_waiter_gives_up_after_the_wait_time_and_does_not_leak_a_slot()
    {
        var gate = new ConcurrencyGate(capacity: 1, maxWaiting: 4);
        Assert.True(await gate.TryEnterAsync(Long, CancellationToken.None));

        Assert.False(await gate.TryEnterAsync(TimeSpan.FromMilliseconds(100), CancellationToken.None));
        Assert.Equal(0, gate.Waiting);
        Assert.Equal(1, gate.Running);

        gate.Exit();
        Assert.Equal(0, gate.Running);
        Assert.True(await gate.TryEnterAsync(Long, CancellationToken.None));
    }

    [Fact]
    public async Task A_cancelled_waiter_throws_and_leaves_the_queue_and_the_slots_intact()
    {
        var gate = new ConcurrencyGate(capacity: 1, maxWaiting: 4);
        Assert.True(await gate.TryEnterAsync(Long, CancellationToken.None));

        using var cancel = new CancellationTokenSource();
        var waiter = gate.TryEnterAsync(Long, cancel.Token);
        Assert.Equal(1, gate.Waiting);
        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter);

        Assert.Equal(0, gate.Waiting);
        Assert.Equal(1, gate.Running);
        gate.Exit();
        Assert.True(await gate.TryEnterAsync(Long, CancellationToken.None));
    }

    [Fact]
    public async Task Under_a_flood_never_more_than_the_capacity_run_at_once_and_everything_is_released_at_the_end()
    {
        const int capacity = 4;
        var gate = new ConcurrencyGate(capacity, maxWaiting: 1000);
        var inside = 0;
        var peak = 0;
        var passed = 0;

        await Task.WhenAll(Enumerable.Range(0, 300).Select(async _ =>
        {
            if (!await gate.TryEnterAsync(Long, CancellationToken.None))
            {
                return;
            }

            try
            {
                var now = Interlocked.Increment(ref inside);
                int seen;
                while (now > (seen = Volatile.Read(ref peak)) && Interlocked.CompareExchange(ref peak, now, seen) != seen)
                {
                }

                await Task.Delay(2);
                Interlocked.Increment(ref passed);
            }
            finally
            {
                Interlocked.Decrement(ref inside);
                gate.Exit();
            }
        }));

        Assert.Equal(300, passed);
        Assert.InRange(peak, 1, capacity);
        Assert.Equal(0, gate.Running);
        Assert.Equal(0, gate.Waiting);
    }
}

/// <summary>
/// UsageLimiter kapısı: dolu kapı veritabanına HİÇ dokunmadan, günlük satırı yazmadan, kısa bir Retry-After ile reddeder.
/// Sahte bir bağlam fabrikasıyla sınanır (veritabanı gerektirmez).
/// </summary>
public class UsageLimiterGateTests
{
    private sealed class BlockingFactory : IDbContextFactory<AppDbContext>
    {
        private readonly TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int calls;

        public int Calls => Volatile.Read(ref calls);

        public void Release() => release.TrySetResult();

        public AppDbContext CreateDbContext() => throw new NotSupportedException();

        public async Task<AppDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref calls);
            await release.Task.WaitAsync(cancellationToken);
            throw new InvalidOperationException("sahte fabrika: bağlam üretilmez");
        }
    }

    private static UsageLimiter Create(BlockingFactory factory, int maxConcurrent, int waitSeconds)
    {
        var options = new AbuseOptions
        {
            Sms = { MaxConcurrentChecks = maxConcurrent },
            Http = { DbCommandTimeoutSeconds = waitSeconds },
        };
        return new UsageLimiter(factory, TimeProvider.System, Options.Create(options));
    }

    private static UsageRequest Request() => new(SmsKind.Otp, "hash", "net", null, []);

    [Fact]
    public async Task A_flood_beyond_the_capacity_and_queue_is_rejected_as_busy_without_touching_the_database()
    {
        var factory = new BlockingFactory();
        var limiter = Create(factory, maxConcurrent: 2, waitSeconds: 30);

        // 2 kapıdan geçer (fabrikada takılır), 16 kuyrukta bekler, kalan 4'ü anında reddedilir.
        var all = Enumerable.Range(0, 22).Select(_ => limiter.TryAcquireAsync(Request())).ToList();
        await Task.Delay(300);

        var rejected = all.Where(t => t.IsCompletedSuccessfully).Select(t => t.Result).ToList();
        Assert.Equal(4, rejected.Count);
        Assert.All(rejected, decision =>
        {
            Assert.False(decision.Allowed);
            Assert.Equal(SmsUsageRules.Busy, decision.DeniedRule);
            Assert.Equal(Guid.Empty, decision.LogId);
            Assert.Equal(TimeSpan.FromSeconds(5), decision.RetryAfter);
        });
        Assert.Equal(2, factory.Calls);

        // Takılanlar ve bekleyenler bırakılınca hepsi (sahte fabrikanın hatasıyla) biter; kapı bir yuva SIZDIRMAZ.
        factory.Release();
        var outcomes = await Task.WhenAll(all.Select(async t =>
        {
            try
            {
                await t;
                return null;
            }
            catch (InvalidOperationException exception)
            {
                return exception;
            }
        }));
        Assert.Equal(18, outcomes.Count(e => e is not null));
        Assert.Equal(18, factory.Calls);

        var again = limiter.TryAcquireAsync(Request());
        await Assert.ThrowsAsync<InvalidOperationException>(() => again);
        Assert.Equal(19, factory.Calls);
    }

    [Fact]
    public async Task A_waiter_that_outlasts_the_wait_time_is_rejected_as_busy()
    {
        var factory = new BlockingFactory();
        var limiter = Create(factory, maxConcurrent: 1, waitSeconds: 1);

        var holder = limiter.TryAcquireAsync(Request());
        await Task.Delay(100);
        Assert.Equal(1, factory.Calls);

        var decision = await limiter.TryAcquireAsync(Request()).WaitAsync(TimeSpan.FromSeconds(10));
        Assert.False(decision.Allowed);
        Assert.Equal(SmsUsageRules.Busy, decision.DeniedRule);
        Assert.Equal(1, factory.Calls);

        factory.Release();
        await Assert.ThrowsAsync<InvalidOperationException>(() => holder);
    }

    [Fact]
    public void The_busy_rule_counts_as_service_wide_so_the_client_sees_503_not_a_per_phone_429()
    {
        Assert.True(SmsUsageRules.IsServiceWide(SmsUsageRules.Busy));
    }
}
