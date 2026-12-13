using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Telefon başına SMS sınırları, GERÇEK varsayılan eşiklerle (appsettings.json) ve POST /api/auth/otp üzerinden:
/// bekleme süresi, 5 dakika / 1 saat / 24 saat pencereleri, biçim varyantları, yeniden başlatma.
/// </summary>
public class SmsPhoneLimitTests(StrictAbuseApiFactory factory) : IClassFixture<StrictAbuseApiFactory>
{
    private static string Wait(int seconds) => $"{seconds} saniye sonra tekrar deneyin.";

    [Fact]
    public async Task Resend_cooldown_is_60_seconds_then_doubles_and_throttled_requests_send_nothing()
    {
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();

        // 1. gönderim serbest.
        using var first = await client.OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        Assert.Equal(1, factory.Sms.Sent.Count(s => s.Phone == phone));

        // Hemen yeniden: 60 sn bekleme, SMS gitmez.
        using var early = await client.OtpAsync(phone);
        var (retry, message) = await early.ExpectRateLimitedAsync();
        Assert.Equal(60, retry);
        Assert.Equal(Wait(60), message);
        Assert.Equal(1, factory.Sms.Sent.Count(s => s.Phone == phone));

        factory.Clock.Advance(TimeSpan.FromSeconds(59));
        using var almost = await client.OtpAsync(phone);
        Assert.Equal(1, (await almost.ExpectRateLimitedAsync()).RetryAfter);

        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        using var second = await client.OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, second.StatusCode);
        Assert.Equal(2, factory.Sms.Sent.Count(s => s.Phone == phone));

        // 2. gönderimden sonra bekleme 120 sn (geri çekilme).
        using var secondWait = await client.OtpAsync(phone);
        Assert.Equal((120, Wait(120)), await secondWait.ExpectRateLimitedAsync());
        factory.Clock.Advance(TimeSpan.FromSeconds(119));
        using var stillWaiting = await client.OtpAsync(phone);
        Assert.Equal(1, (await stillWaiting.ExpectRateLimitedAsync()).RetryAfter);
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        using var third = await client.OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, third.StatusCode);

        // 3. sonrası 240 sn.
        using var thirdWait = await client.OtpAsync(phone);
        Assert.Equal(240, (await thirdWait.ExpectRateLimitedAsync()).RetryAfter);
        Assert.Equal(3, factory.Sms.Sent.Count(s => s.Phone == phone));
    }

    [Fact]
    public async Task Five_sends_per_hour_then_the_sixth_waits_for_the_oldest_to_age_out()
    {
        var phone = TestData.NewPhone();

        // Her istek başka ağdan: sınanan TELEFON penceresidir ((telefon, ağ) günlük payı araya girmesin).
        // Bekleme süreleri 60, 120, 240, 480 sn: gönderimler t=0, 60, 180, 420, 900.
        foreach (var gap in new[] { 0, 60, 120, 240, 480 })
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(gap));
            using var response = await factory.ClientFrom().OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        Assert.Equal(5, factory.Sms.Sent.Count(s => s.Phone == phone));

        // t=1800: bekleme dolmuş ama saatte 5 sınırı dolu; ilk gönderim t=0 saat sonra (t=3600) düşer.
        factory.Clock.Advance(TimeSpan.FromSeconds(900));
        using var sixth = await factory.ClientFrom().OtpAsync(phone);
        var (retry, message) = await sixth.ExpectRateLimitedAsync();
        Assert.Equal(1800, retry);
        Assert.Equal("30 dakika sonra tekrar deneyin.", message);
        Assert.Equal(5, factory.Sms.Sent.Count(s => s.Phone == phone));

        factory.Clock.Advance(TimeSpan.FromSeconds(1800));
        using var reopened = await factory.ClientFrom().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task One_network_cannot_use_up_a_phones_daily_allowance()
    {
        var phone = TestData.NewPhone();
        var attacker = factory.ClientFrom();
        for (var i = 0; i < 5; i++)
        {
            using var sent = await attacker.OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);
            factory.Clock.Advance(TimeSpan.FromMinutes(31));
        }

        // Ağın bu numara için günlük payı (5) doldu; telefonun günlük sınırı (10) dolmadı.
        using var sixth = await attacker.OtpAsync(phone);
        await sixth.ExpectRateLimitedAsync();
        Assert.Equal(5, factory.Sms.Sent.Count(s => s.Phone == phone));

        // Numaranın sahibi kendi ağından kod isteyebilir; saldırganın başka numaraları da etkilenmez.
        using var victim = await factory.ClientFrom().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, victim.StatusCode);
        using var otherPhone = await attacker.OtpAsync(TestData.NewPhone());
        Assert.Equal(HttpStatusCode.NoContent, otherPhone.StatusCode);
    }

    [Fact]
    public async Task A_throttled_request_cannot_invalidate_the_victims_valid_code()
    {
        var phone = TestData.NewPhone();
        var victim = factory.ClientFrom();
        var code = await factory.RequestCodeAsync(victim, phone);

        // Saldırgan başka ağdan aynı numaraya kod ister: bekleme nedeniyle reddedilir, yeni kod ÜRETİLMEZ.
        using var attack = await factory.ClientFrom().OtpAsync(phone);
        await attack.ExpectRateLimitedAsync();
        Assert.Equal(code, factory.Sms.LastCodeFor(phone));
        Assert.Equal(1, await factory.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone && c.UsedAt == null)));

        using var register = await victim.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }

    [Theory]
    [InlineData("05321110077")]
    [InlineData("+905321110077")]
    [InlineData("0532 111 00 77")]
    [InlineData("532-111-00-77")]
    [InlineData("90 532 111 00 77")]
    [InlineData("(0532) 111 00 77")]
    public async Task Every_spelling_of_a_number_shares_one_counter(string variant)
    {
        // Her varyant kendi (benzersiz) numarasına dönüştürülsün diye numarayı testten üretiriz.
        var digits = TestData.NewPhone();
        string Spell(string template) => template.Replace("5321110077", digits).Replace("532 111 00 77", $"{digits[..3]} {digits[3..6]} {digits[6..8]} {digits[8..]}")
            .Replace("532-111-00-77", $"{digits[..3]}-{digits[3..6]}-{digits[6..8]}-{digits[8..]}")
            .Replace("0532 111 00 77", $"0{digits[..3]} {digits[3..6]} {digits[6..8]} {digits[8..]}")
            .Replace("(0532) 111 00 77", $"(0{digits[..3]}) {digits[3..6]} {digits[6..8]} {digits[8..]}")
            .Replace("90 532 111 00 77", $"90 {digits[..3]} {digits[3..6]} {digits[6..8]} {digits[8..]}");

        var client = factory.ClientFrom();
        using var plain = await client.OtpAsync(digits);
        Assert.Equal(HttpStatusCode.NoContent, plain.StatusCode);

        using var variantResponse = await client.OtpAsync(Spell(variant));

        await variantResponse.ExpectRateLimitedAsync();
        Assert.Equal(1, factory.Sms.Sent.Count(s => s.Phone == digits));
    }

    [Fact]
    public async Task The_phone_limits_follow_the_phone_not_the_network()
    {
        var phone = TestData.NewPhone();
        using var first = await factory.ClientFrom().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        // Başka ağdan aynı numara da beklemeye takılır; başka numara serbesttir.
        using var otherNetworkSamePhone = await factory.ClientFrom().OtpAsync(phone);
        await otherNetworkSamePhone.ExpectRateLimitedAsync();
        using var otherPhone = await factory.ClientFrom().OtpAsync(TestData.NewPhone());
        Assert.Equal(HttpStatusCode.NoContent, otherPhone.StatusCode);
    }

    [Fact]
    public async Task Twenty_concurrent_requests_for_one_number_send_exactly_one_sms()
    {
        var phone = TestData.NewPhone();
        _ = factory.Services;

        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(() => factory.ClientFrom().OtpAsync(phone))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(19, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Equal(1, factory.Sms.Sent.Count(s => s.Phone == phone));
        Assert.Equal(1, await factory.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone)));
    }

    // ---- Pencere testleri: geri çekilme kapalı (çarpan 1) ki yalnızca incelenen pencere devreye girsin ----

    private static StrictConfiguredApiFactory Isolated(params (string Key, string Value)[] settings) => new(s =>
    {
        s["Abuse:Sms:ResendBackoffFactor"] = "1";
        s["Abuse:Sms:NetworkPerHour"] = "100000";
        s["Abuse:Sms:NetworkPerDay"] = "100000";
        s["Abuse:Sms:NetworkDistinctPhonesPerHour"] = "100000";
        s["Abuse:Sms:NetworkDistinctPhonesPerDay"] = "100000";
        s["Sms:CircuitBreaker:MinRequests"] = "1000000";
        foreach (var (key, value) in settings)
        {
            s[key] = value;
        }
    });

    [Fact]
    public async Task Three_sends_in_five_minutes_then_the_fourth_waits_until_the_first_ages_out()
    {
        using var f = Isolated(("Abuse:Sms:PhonePerHour", "1000"), ("Abuse:Sms:PhonePerDay", "1000"));
        var phone = TestData.NewPhone();
        var client = f.ClientFrom();

        foreach (var gap in new[] { 0, 60, 60 })
        {
            f.Clock.Advance(TimeSpan.FromSeconds(gap));
            using var response = await client.OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        }

        // t=180: bekleme dolu, ama 5 dakikada 3 sınırı dolu. İlk gönderim t=0, t=300'de düşer.
        f.Clock.Advance(TimeSpan.FromSeconds(60));
        using var fourth = await client.OtpAsync(phone);
        Assert.Equal((120, Wait(120)), await fourth.ExpectRateLimitedAsync());
        Assert.Equal(3, f.Sms.Sent.Count(s => s.Phone == phone));

        f.Clock.Advance(TimeSpan.FromSeconds(119));
        using var still = await client.OtpAsync(phone);
        Assert.Equal(1, (await still.ExpectRateLimitedAsync()).RetryAfter);

        f.Clock.Advance(TimeSpan.FromSeconds(1));
        using var open = await client.OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, open.StatusCode);
    }

    [Fact]
    public async Task Five_sends_in_an_hour_then_the_sixth_is_refused_until_the_first_ages_out()
    {
        using var f = Isolated(("Abuse:Sms:PhonePer5Minutes", "5"), ("Abuse:Sms:PhonePerDay", "1000"));
        var phone = TestData.NewPhone();

        for (var i = 0; i < 5; i++)
        {
            using var response = await f.ClientFrom().OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            f.Clock.Advance(TimeSpan.FromSeconds(61));
        }

        using var sixth = await f.ClientFrom().OtpAsync(phone);
        var (retry, message) = await sixth.ExpectRateLimitedAsync();
        Assert.Equal(3600 - (5 * 61), retry);
        Assert.Equal("55 dakika sonra tekrar deneyin.", message);
        Assert.Equal(5, f.Sms.Sent.Count(s => s.Phone == phone));

        f.Clock.Advance(TimeSpan.FromSeconds(retry));
        using var reopened = await f.ClientFrom().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task Ten_sends_in_24_hours_then_the_eleventh_is_refused_until_the_first_ages_out()
    {
        // Saat sınırına takılmasın diye gönderimler yarım saat arayla yapılır (saatte en çok 2).
        using var f = Isolated(("Abuse:Sms:PhonePer5Minutes", "10"), ("Abuse:Sms:PhonePerHour", "10"));
        var phone = TestData.NewPhone();

        for (var i = 0; i < 10; i++)
        {
            using var response = await f.ClientFrom().OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
            f.Clock.Advance(TimeSpan.FromMinutes(30));
        }

        using var eleventh = await f.ClientFrom().OtpAsync(phone);
        var (retry, message) = await eleventh.ExpectRateLimitedAsync();
        Assert.Equal((24 * 3600) - (10 * 1800), retry);
        Assert.Equal("19 saat sonra tekrar deneyin.", message);
        Assert.Equal(10, f.Sms.Sent.Count(s => s.Phone == phone));

        f.Clock.Advance(TimeSpan.FromSeconds(retry));
        using var reopened = await f.ClientFrom().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    // ---- Yeniden başlatma ----

    [Fact]
    public async Task Counters_survive_an_application_restart_because_they_live_in_the_database()
    {
        using var first = new StrictConfiguredApiFactory();
        var phone = TestData.NewPhone();
        var ip = AuthTestHelpers.NewIp();
        using var sent = await first.ClientFrom(ip).OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, sent.StatusCode);

        using var restarted = first.Restart();
        using var again = await restarted.ClientFrom(ip).OtpAsync(phone);

        Assert.Equal(60, (await again.ExpectRateLimitedAsync()).RetryAfter);
        Assert.Empty(restarted.Sms.Sent);
    }

    [Fact]
    public async Task Network_blocks_and_phone_locks_also_survive_a_restart()
    {
        using var first = new StrictConfiguredApiFactory(s => s["Abuse:Sms:ResendCooldownSeconds"] = "0");
        var ip = AuthTestHelpers.NewIp();
        var client = first.ClientFrom(ip);
        for (var i = 0; i < 5; i++)
        {
            using var ok = await client.OtpAsync(TestData.NewPhone());
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var sixth = await client.OtpAsync(TestData.NewPhone());
        await sixth.ExpectRateLimitedAsync();

        using var restarted = first.Restart();
        using var afterRestart = await restarted.ClientFrom(ip).OtpAsync(TestData.NewPhone());
        Assert.Equal(3600, (await afterRestart.ExpectRateLimitedAsync()).RetryAfter);
        Assert.Empty(restarted.Sms.Sent);
    }
}
