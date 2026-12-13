using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>
/// IUsageLimiter: kayan pencere, bekleme (geri çekilmeli), farklı telefon sayısı, genel tavan ve en önemlisi
/// EŞZAMANLILIK (20 paralel istek sınırı aşamaz). Her test kendi telefon/ağ anahtarlarını kullanır; saat yalnızca
/// ileri alınır. Genel tavan testleri paylaşımsız (kendi sunucusunda) çalışır.
/// </summary>
public class UsageLimiterTests(StrictAbuseApiFactory factory) : IClassFixture<StrictAbuseApiFactory>
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    private static string Unique() => Guid.NewGuid().ToString("N") + Guid.NewGuid().ToString("N");

    private static string NewNetwork() => $"203.0.113.{Random.Shared.Next(1, 255)}.{Guid.NewGuid():N}/32";

    private static IUsageLimiter Limiter(ApiFactory f) => f.Services.GetRequiredService<IUsageLimiter>();

    private static Task<UsageDecision> Acquire(ApiFactory f, string phone, string network, params UsageRule[] rules) =>
        Limiter(f).TryAcquireAsync(new UsageRequest(SmsKind.Otp, phone, network, null, rules));

    [Fact]
    public async Task Window_rule_allows_up_to_the_limit_then_blocks_with_the_rule_name_and_retry_after()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.phone.hour", UsageDimension.Phone, Hour, 3);

        for (var i = 0; i < 3; i++)
        {
            Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        }

        var denied = await Acquire(factory, phone, network, rule);
        Assert.False(denied.Allowed);
        Assert.Equal("test.phone.hour", denied.DeniedRule);
        Assert.NotNull(denied.RetryAfter);
        Assert.InRange(denied.RetryAfter!.Value, TimeSpan.FromMinutes(59), Hour);

        // Başka telefon etkilenmez.
        Assert.True((await Acquire(factory, Unique(), network, rule)).Allowed);
    }

    [Fact]
    public async Task Window_slides_so_a_slot_reopens_when_the_oldest_send_leaves_the_window()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.slide", UsageDimension.Phone, Hour, 3);

        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);           // t0
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);           // t0+20
        factory.Clock.Advance(TimeSpan.FromMinutes(20));
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);           // t0+40
        factory.Clock.Advance(TimeSpan.FromMinutes(1));

        var denied = await Acquire(factory, phone, network, rule);                     // t0+41
        Assert.False(denied.Allowed);
        Assert.InRange(denied.RetryAfter!.Value, TimeSpan.FromMinutes(18), TimeSpan.FromMinutes(19) + TimeSpan.FromSeconds(1));

        factory.Clock.Advance(TimeSpan.FromMinutes(19) + TimeSpan.FromSeconds(1));      // t0+60s sonrası: ilk kayıt pencereden çıktı
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        Assert.False((await Acquire(factory, phone, network, rule)).Allowed);
    }

    [Fact]
    public async Task Cooldown_backs_off_60_120_240_480_then_caps_at_the_maximum()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageCooldownRule("test.cooldown", UsageDimension.Phone, TimeSpan.FromSeconds(60), 2, TimeSpan.FromSeconds(900), Hour * 10);

        foreach (var expectedWait in new[] { 60, 120, 240, 480, 900, 900 })
        {
            Assert.True((await Acquire(factory, phone, network, rule)).Allowed);

            factory.Clock.Advance(TimeSpan.FromSeconds(expectedWait - 5));
            var early = await Acquire(factory, phone, network, rule);
            Assert.False(early.Allowed);
            Assert.Equal("test.cooldown", early.DeniedRule);
            Assert.InRange(early.RetryAfter!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(5));

            factory.Clock.Advance(TimeSpan.FromSeconds(5));
        }
    }

    [Fact]
    public async Task Cooldown_resets_once_the_window_has_passed()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageCooldownRule("test.cooldown", UsageDimension.Phone, TimeSpan.FromSeconds(60), 2, TimeSpan.FromSeconds(900), Hour);

        // Sık gönderim: beklemeyi 240 sn'ye çıkar.
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        factory.Clock.Advance(TimeSpan.FromSeconds(121));
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        factory.Clock.Advance(TimeSpan.FromSeconds(100));
        Assert.False((await Acquire(factory, phone, network, rule)).Allowed);

        // Pencere (1 saat) geçince geçmiş unutulur: bekleme yeniden 60 sn.
        factory.Clock.Advance(Hour);
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
    }

    [Fact]
    public async Task Zero_cooldown_disables_the_rule()
    {
        var phone = Unique();
        var rule = new UsageCooldownRule("test.cooldown", UsageDimension.Phone, TimeSpan.Zero, 2, TimeSpan.FromSeconds(900), Hour);
        for (var i = 0; i < 5; i++)
        {
            Assert.True((await Acquire(factory, phone, NewNetwork(), rule)).Allowed);
        }
    }

    [Fact]
    public async Task Network_window_counts_all_phones_behind_the_same_network()
    {
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.network.hour", UsageDimension.Network, Hour, 4);
        for (var i = 0; i < 4; i++)
        {
            Assert.True((await Acquire(factory, Unique(), network, rule)).Allowed);
        }

        Assert.False((await Acquire(factory, Unique(), network, rule)).Allowed);
        Assert.True((await Acquire(factory, Unique(), NewNetwork(), rule)).Allowed);
    }

    [Fact]
    public async Task Distinct_phones_rule_stops_number_sweeping_but_lets_known_phones_retry()
    {
        var network = NewNetwork();
        var rule = new UsageDistinctPhonesRule("test.phones", UsageDimension.Network, Hour, 3);
        var phones = Enumerable.Range(0, 3).Select(_ => Unique()).ToArray();
        foreach (var phone in phones)
        {
            Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
        }

        var fourth = await Acquire(factory, Unique(), network, rule);
        Assert.False(fourth.Allowed);
        Assert.Equal("test.phones", fourth.DeniedRule);
        Assert.NotNull(fourth.RetryAfter);

        // Zaten bilinen telefon tekrar deneyebilir (bu kural onu saymaz).
        Assert.True((await Acquire(factory, phones[0], network, rule)).Allowed);
        // Başka ağ serbest.
        Assert.True((await Acquire(factory, Unique(), NewNetwork(), rule)).Allowed);

        // Pencere geçince yeni telefon kabul edilir.
        factory.Clock.Advance(Hour + TimeSpan.FromSeconds(1));
        Assert.True((await Acquire(factory, Unique(), network, rule)).Allowed);
    }

    [Fact]
    public async Task Blocked_attempts_are_logged_with_the_rule_but_are_not_counted()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.blocked", UsageDimension.Phone, Hour, 2);

        for (var i = 0; i < 6; i++)
        {
            await Acquire(factory, phone, network, rule);
        }

        var rows = await factory.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().Where(l => l.PhoneHash == phone).ToListAsync());
        Assert.Equal(2, rows.Count(r => r.Result == SmsSendResult.Queued));
        var blocked = rows.Where(r => r.Result == SmsSendResult.Blocked).ToList();
        Assert.Equal(4, blocked.Count);
        Assert.All(blocked, r => Assert.Equal("test.blocked", r.Reason));
        Assert.All(rows, r => Assert.Equal(network, r.Network));

        // Engellenen denemeler pencereyi uzatmaz: ilk iki gerçek gönderim çıkınca yer açılır.
        factory.Clock.Advance(Hour + TimeSpan.FromSeconds(1));
        Assert.True((await Acquire(factory, phone, network, rule)).Allowed);
    }

    [Fact]
    public async Task Failed_provider_sends_still_count_because_they_may_have_cost_money()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.failed", UsageDimension.Phone, Hour, 1);

        var first = await Acquire(factory, phone, network, rule);
        Assert.True(first.Allowed);
        await Limiter(factory).CompleteAsync(first.LogId, SmsSendResult.Failed, "sağlayıcı hatası");

        Assert.False((await Acquire(factory, phone, network, rule)).Allowed);
    }

    [Fact]
    public async Task CompleteAsync_records_the_result_and_truncates_long_reasons()
    {
        var decision = await Acquire(factory, Unique(), NewNetwork(), new UsageWindowRule("test.complete", UsageDimension.Phone, Hour, 5));
        await Limiter(factory).CompleteAsync(decision.LogId, SmsSendResult.Failed, new string('x', 500), "msg-1");

        var row = await factory.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().SingleAsync(l => l.Id == decision.LogId));
        Assert.Equal(SmsSendResult.Failed, row.Result);
        Assert.Equal(200, row.Reason!.Length);
        Assert.Equal("msg-1", row.ProviderMessageId);
    }

    [Fact]
    public async Task Rows_written_for_allowed_sends_start_queued_with_the_clock_time()
    {
        var phone = Unique();
        var decision = await Acquire(factory, phone, NewNetwork());
        Assert.True(decision.Allowed);
        var row = await factory.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().SingleAsync(l => l.Id == decision.LogId));
        Assert.Equal(SmsSendResult.Queued, row.Result);
        Assert.Equal(factory.Clock.GetUtcNow(), row.CreatedAt);
        Assert.Equal(SmsKind.Otp, row.Kind);
    }

    [Fact]
    public async Task Twenty_concurrent_requests_for_one_phone_never_exceed_the_phone_limit()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.race.phone", UsageDimension.Phone, Hour, 5);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Acquire(factory, phone, network, rule))));

        Assert.Equal(5, decisions.Count(d => d.Allowed));
        Assert.Equal(15, decisions.Count(d => !d.Allowed));
        var spent = await factory.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.PhoneHash == phone && l.Result != SmsSendResult.Blocked));
        Assert.Equal(5, spent);
    }

    [Fact]
    public async Task Twenty_concurrent_requests_with_a_cooldown_allow_exactly_one()
    {
        var phone = Unique();
        var network = NewNetwork();
        var rule = new UsageCooldownRule("test.race.cooldown", UsageDimension.Phone, TimeSpan.FromSeconds(60), 2, TimeSpan.FromSeconds(900), Hour);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Acquire(factory, phone, network, rule))));

        Assert.Equal(1, decisions.Count(d => d.Allowed));
    }

    [Fact]
    public async Task Twenty_concurrent_requests_from_one_network_never_exceed_the_network_limit()
    {
        var network = NewNetwork();
        var rule = new UsageWindowRule("test.race.network", UsageDimension.Network, Hour, 7);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Acquire(factory, Unique(), network, rule))));

        Assert.Equal(7, decisions.Count(d => d.Allowed));
    }

    [Fact]
    public async Task Twenty_concurrent_distinct_phones_never_exceed_the_distinct_phone_limit()
    {
        var network = NewNetwork();
        var rule = new UsageDistinctPhonesRule("test.race.phones", UsageDimension.Network, Hour, 3);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => Acquire(factory, Unique(), network, rule))));

        Assert.Equal(3, decisions.Count(d => d.Allowed));
    }

    [Fact]
    public async Task Twenty_concurrent_requests_never_exceed_the_global_ceiling()
    {
        // Genel tavan tüm kayıtları sayar: başka testlerin satırları karışmasın diye kendi sunucusunda.
        using var isolated = new StrictAbuseApiFactory();
        _ = isolated.CreateClient();
        var rule = new UsageWindowRule("test.race.global", UsageDimension.Global, Hour, 9);

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => Acquire(isolated, Unique(), NewNetwork(), rule))));

        Assert.Equal(9, decisions.Count(d => d.Allowed));
        Assert.Equal(11, decisions.Count(d => !d.Allowed));
    }

    [Fact]
    public async Task Global_ceiling_blocks_every_phone_and_network_until_the_window_passes()
    {
        using var isolated = new StrictAbuseApiFactory();
        _ = isolated.CreateClient();
        var rule = new UsageWindowRule("test.global.hour", UsageDimension.Global, Hour, 3);

        for (var i = 0; i < 3; i++)
        {
            Assert.True((await Acquire(isolated, Unique(), NewNetwork(), rule)).Allowed);
        }

        var blocked = await Acquire(isolated, Unique(), NewNetwork(), rule);
        Assert.False(blocked.Allowed);
        Assert.Equal("test.global.hour", blocked.DeniedRule);

        isolated.Clock.Advance(Hour + TimeSpan.FromSeconds(1));
        Assert.True((await Acquire(isolated, Unique(), NewNetwork(), rule)).Allowed);
    }

    [Fact]
    public async Task Rules_are_checked_in_order_and_the_first_failing_rule_is_reported()
    {
        var phone = Unique();
        var network = NewNetwork();
        UsageRule[] rules =
        [
            new UsageCooldownRule("first.cooldown", UsageDimension.Phone, TimeSpan.FromSeconds(60), 2, TimeSpan.FromSeconds(900), Hour),
            new UsageWindowRule("second.hour", UsageDimension.Phone, Hour, 1),
        ];

        Assert.True((await Acquire(factory, phone, network, rules)).Allowed);
        Assert.Equal("first.cooldown", (await Acquire(factory, phone, network, rules)).DeniedRule);
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal("second.hour", (await Acquire(factory, phone, network, rules)).DeniedRule);
    }
}
