using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// IP/ağ başına SMS sınırları (saatte 10 SMS ve 5 farklı telefon, günde 30 ve 10) ve bir eşik aşılınca ağın 1 saat engellenmesi.
/// Telefon sınırları ve bekleme kapatılır ki yalnızca ağ kuralları sınansın.
/// </summary>
public class SmsNetworkLimitTests
{
    private static StrictConfiguredApiFactory Network(params (string Key, string Value)[] extra) => new(s =>
    {
        s["Abuse:Sms:ResendCooldownSeconds"] = "0";
        s["Abuse:Sms:PhonePer5Minutes"] = "1000";
        s["Abuse:Sms:PhonePerHour"] = "1000";
        s["Abuse:Sms:PhonePerDay"] = "1000";
        s["Abuse:Sms:PhonePerNetworkPerDay"] = "1000";
        s["Sms:CircuitBreaker:MinRequests"] = "1000000";
        foreach (var (key, value) in extra)
        {
            s[key] = value;
        }
    });

    private static async Task AssertGenericBlock(HttpResponseMessage response, int expectedRetry)
    {
        var (retry, message) = await response.ExpectRateLimitedAsync();
        Assert.Equal(expectedRetry, retry);
        // Ağ engeli ayrıntı vermez: hangi eşiğin aşıldığı, kaç saniye/dakika kaldığı iletide yok.
        Assert.Equal("Çok fazla deneme yaptınız. Biraz sonra tekrar deneyin.", message);
    }

    [Fact]
    public async Task Ten_sms_per_hour_from_one_network_then_the_eleventh_blocks_the_network_for_an_hour()
    {
        using var f = Network(("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"), ("Abuse:Sms:NetworkDistinctPhonesPerDay", "1000"));
        var ip = AuthTestHelpers.NewIp();
        var client = f.ClientFrom(ip);
        var phones = new[] { TestData.NewPhone(), TestData.NewPhone() };

        for (var i = 0; i < 10; i++)
        {
            using var ok = await client.OtpAsync(phones[i % 2]);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var eleventh = await client.OtpAsync(phones[0]);
        await AssertGenericBlock(eleventh, 3600);
        Assert.Equal(10, f.Sms.Count);

        // Engel sürerken HİÇ SMS gitmez: hiç kullanılmamış yeni bir numara için bile.
        f.Clock.Advance(TimeSpan.FromMinutes(30));
        using var fresh = await client.OtpAsync(TestData.NewPhone());
        await AssertGenericBlock(fresh, 1800);

        // Başka ağ etkilenmez.
        using var elsewhere = await f.ClientFrom().OtpAsync(TestData.NewPhone());
        Assert.Equal(HttpStatusCode.NoContent, elsewhere.StatusCode);

        // Engel UZATILMAZ: ısrarlı denemeler süreyi büyütmez; 60. dakikada ağ yeniden açılır.
        f.Clock.Advance(TimeSpan.FromMinutes(29));
        using var nearlyOpen = await client.OtpAsync(phones[1]);
        await AssertGenericBlock(nearlyOpen, 60);
        f.Clock.Advance(TimeSpan.FromMinutes(1));
        using var reopened = await client.OtpAsync(phones[1]);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task The_sixth_distinct_phone_in_an_hour_blocks_the_network_even_for_phones_it_already_used()
    {
        using var f = Network();
        var client = f.ClientFrom();
        var phones = Enumerable.Range(0, 5).Select(_ => TestData.NewPhone()).ToArray();
        foreach (var phone in phones)
        {
            using var ok = await client.OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        // Aynı 5 numaraya yeniden istek (yeni numara değil) hâlâ serbesttir.
        using var repeat = await client.OtpAsync(phones[0]);
        Assert.Equal(HttpStatusCode.NoContent, repeat.StatusCode);

        using var sixth = await client.OtpAsync(TestData.NewPhone());
        await AssertGenericBlock(sixth, 3600);

        // Engel konduktan sonra eski numaralar da engelli ağdan SMS alamaz.
        using var known = await client.OtpAsync(phones[1]);
        await AssertGenericBlock(known, 3600);
        Assert.Equal(6, f.Sms.Count);

        f.Clock.Advance(TimeSpan.FromMinutes(61));
        using var reopened = await client.OtpAsync(TestData.NewPhone());
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task Ten_distinct_phones_per_day_and_thirty_sms_per_day_are_enforced_across_hours()
    {
        using var f = Network();
        var client = f.ClientFrom();

        // Günlük farklı telefon sınırı 10: saatte 5 sınırına takılmamak için iki parti, aralarında 61 dakika.
        for (var batch = 0; batch < 2; batch++)
        {
            for (var i = 0; i < 5; i++)
            {
                using var ok = await client.OtpAsync(TestData.NewPhone());
                Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
            }

            f.Clock.Advance(TimeSpan.FromMinutes(61));
        }

        using var eleventhPhone = await client.OtpAsync(TestData.NewPhone());
        var (retry, _) = await eleventhPhone.ExpectRateLimitedAsync();
        Assert.Equal(3600, retry);

        // Engel bitince günlük pencere hâlâ dolu: yine engellenir (kalıcı koruma), 24 saat sonra açılır.
        f.Clock.Advance(TimeSpan.FromMinutes(61));
        using var stillFull = await client.OtpAsync(TestData.NewPhone());
        Assert.Equal(3600, (await stillFull.ExpectRateLimitedAsync()).RetryAfter);

        f.Clock.Advance(TimeSpan.FromHours(24));
        using var open = await client.OtpAsync(TestData.NewPhone());
        Assert.Equal(HttpStatusCode.NoContent, open.StatusCode);
    }

    [Fact]
    public async Task Thirty_sms_per_day_from_one_network_then_blocked()
    {
        using var f = Network(
            ("Abuse:Sms:NetworkPerHour", "10"),
            ("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"),
            ("Abuse:Sms:NetworkDistinctPhonesPerDay", "1000"));
        var client = f.ClientFrom();
        var phones = new[] { TestData.NewPhone(), TestData.NewPhone() };

        // 3 parti x 10 SMS, partiler arası 61 dakika (saatlik sınıra takılmaz).
        for (var batch = 0; batch < 3; batch++)
        {
            for (var i = 0; i < 10; i++)
            {
                using var ok = await client.OtpAsync(phones[i % 2]);
                Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
            }

            f.Clock.Advance(TimeSpan.FromMinutes(61));
        }

        using var thirtyFirst = await client.OtpAsync(phones[0]);
        await AssertGenericBlock(thirtyFirst, 3600);
        Assert.Equal(30, f.Sms.Count);
        Assert.Equal(1, await f.WithDbAsync(db => db.AbuseBlocks.CountAsync(b => b.Key.StartsWith("sms.net:"))));
    }

    [Fact]
    public async Task A_forged_forwarded_header_from_an_untrusted_peer_cannot_dodge_the_network_limit()
    {
        using var f = Network(("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"), ("Abuse:Sms:NetworkDistinctPhonesPerDay", "1000"));
        var phones = new[] { TestData.NewPhone(), TestData.NewPhone() };

        // Doğrudan bağlanan (güvenilmeyen) adres sabit; saldırgan her istekte farklı X-Forwarded-For uydurur.
        for (var i = 0; i < 10; i++)
        {
            var attacker = f.CreateClient();
            attacker.DefaultRequestHeaders.Add("X-Test-Remote-Ip", "198.51.100.77");
            attacker.DefaultRequestHeaders.Add("X-Forwarded-For", $"203.0.113.{i + 1}");
            using var ok = await attacker.OtpAsync(phones[i % 2]);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        var eleventh = f.CreateClient();
        eleventh.DefaultRequestHeaders.Add("X-Test-Remote-Ip", "198.51.100.77");
        eleventh.DefaultRequestHeaders.Add("X-Forwarded-For", "203.0.113.200");
        using var blocked = await eleventh.OtpAsync(phones[0]);
        await AssertGenericBlock(blocked, 3600);
        Assert.Equal(10, f.Sms.Count);
    }

    [Fact]
    public async Task Ipv6_addresses_in_one_64_prefix_share_a_counter()
    {
        using var f = Network(("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"), ("Abuse:Sms:NetworkDistinctPhonesPerDay", "1000"));
        var phone = TestData.NewPhone();
        for (var i = 0; i < 10; i++)
        {
            using var ok = await f.ClientFrom($"2001:db8:1:2::{i + 1:x}").OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var blocked = await f.ClientFrom("2001:db8:1:2:ffff:ffff:ffff:ffff").OtpAsync(phone);
        await AssertGenericBlock(blocked, 3600);

        // Başka /64 serbest.
        using var other = await f.ClientFrom("2001:db8:1:3::1").OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, other.StatusCode);
    }

    [Fact]
    public async Task Twenty_concurrent_requests_from_one_network_with_new_phones_send_at_most_the_distinct_limit()
    {
        using var f = Network();
        _ = f.Services;
        var ip = AuthTestHelpers.NewIp();

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => f.ClientFrom(ip).OtpAsync(TestData.NewPhone()))));

        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(15, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Equal(5, f.Sms.Count);
        Assert.Equal(5, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Sent)));
    }

    [Fact]
    public async Task Twenty_concurrent_requests_from_one_network_for_two_phones_send_at_most_ten()
    {
        using var f = Network(("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"), ("Abuse:Sms:NetworkDistinctPhonesPerDay", "1000"));
        _ = f.Services;
        var ip = AuthTestHelpers.NewIp();
        var phones = new[] { TestData.NewPhone(), TestData.NewPhone() };

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => f.ClientFrom(ip).OtpAsync(phones[i % 2]))));

        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(10, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Equal(10, f.Sms.Count);
    }

    [Fact]
    public async Task Blocked_and_throttled_attempts_are_recorded_but_never_counted_against_the_network()
    {
        using var f = Network(("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"), ("Abuse:Sms:NetworkDistinctPhonesPerDay", "1000"));
        var ip = AuthTestHelpers.NewIp();
        var client = f.ClientFrom(ip);
        var phone = TestData.NewPhone();
        for (var i = 0; i < 10; i++)
        {
            await client.OtpAsync(phone);
        }

        for (var i = 0; i < 25; i++)
        {
            using var denied = await client.OtpAsync(phone);
            Assert.Equal(HttpStatusCode.TooManyRequests, denied.StatusCode);
        }

        // 25 reddedilen deneme günlükte kalır (izleme) ama ağın 24 saatlik SMS sayacını şişirmez.
        Assert.Equal(25, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Blocked)));
        Assert.Equal(10, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Sent)));
        f.Clock.Advance(TimeSpan.FromMinutes(61));
        using var open = await client.OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, open.StatusCode);
    }
}
