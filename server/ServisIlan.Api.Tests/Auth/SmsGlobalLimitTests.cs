using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Tüm uygulama için SMS tavanları (Sms:HourlyLimit / Sms:DailyLimit), devre kesici (dönüşüm izleme) ve sağlayıcı hatasında
/// hakkın iade edilmemesi. Telefon/ağ sınırları gevşektir (ApiFactory varsayılanı): yalnızca hizmet geneli korumalar sınanır.
/// </summary>
public class SmsGlobalLimitTests
{
    private static ConfiguredApiFactory Config(params (string Key, string Value)[] settings) => new("Testing", s =>
    {
        foreach (var (key, value) in settings)
        {
            s[key] = value;
        }
    });

    private static async Task<HttpResponseMessage> NewPhoneAsync(ApiFactory f, string? phone = null) =>
        await f.ClientFrom().OtpAsync(phone ?? TestData.NewPhone());

    // ---- Saatlik / günlük tavan ----

    [Fact]
    public async Task Hourly_ceiling_stops_all_sending_with_503_sms_unavailable_logs_a_warning_and_reopens_as_the_window_slides()
    {
        using var f = Config(("Sms:HourlyLimit", "3"));
        for (var i = 0; i < 3; i++)
        {
            using var ok = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var over = await NewPhoneAsync(f);
        await over.ExpectSmsUnavailableAsync();
        Assert.Equal(3, f.Sms.Count);
        Assert.Contains(f.Logs.Entries, l => l.Level == LogLevel.Warning && l.Message.Contains("SMS gönderimi durduruldu") && l.Message.Contains("sms.global.hour"));

        // Sınıra takılanlar hesabı tüketmez ve pencere kayınca kendiliğinden açılır.
        f.Clock.Advance(TimeSpan.FromMinutes(30));
        using var stillClosed = await NewPhoneAsync(f);
        await stillClosed.ExpectSmsUnavailableAsync();
        f.Clock.Advance(TimeSpan.FromMinutes(31));
        using var reopened = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
        Assert.Equal(4, f.Sms.Count);
    }

    [Fact]
    public async Task Daily_ceiling_stops_sending_and_reopens_after_24_hours()
    {
        using var f = Config(("Sms:HourlyLimit", "3"), ("Sms:DailyLimit", "3"));
        for (var i = 0; i < 3; i++)
        {
            using var ok = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        f.Clock.Advance(TimeSpan.FromHours(2));
        using var over = await NewPhoneAsync(f);
        await over.ExpectSmsUnavailableAsync();
        Assert.Contains(f.Logs.Entries, l => l.Level == LogLevel.Warning && l.Message.Contains("sms.global.day"));

        f.Clock.Advance(TimeSpan.FromHours(23));
        using var reopened = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task The_ceiling_response_is_identical_for_every_number_so_it_leaks_nothing()
    {
        using var f = Config(("Sms:HourlyLimit", "1"));
        var (_, _) = await f.SeedUserAsync(phone: "5321110011");
        var (_, _) = await f.SeedUserAsync(phone: "5321110012", status: UserStatus.Blocked);
        using var first = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);

        var bodies = new List<string>();
        foreach (var phone in new[] { "5321110011", "5321110012", TestData.NewPhone() })
        {
            using var response = await NewPhoneAsync(f, phone);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync());
        }

        Assert.Single(bodies.Distinct());
    }

    [Fact]
    public async Task Parallel_requests_from_many_networks_cannot_exceed_the_hourly_ceiling()
    {
        using var f = Config(("Sms:HourlyLimit", "7"));
        _ = f.Services;

        var responses = await Task.WhenAll(Enumerable.Range(0, 30).Select(_ => Task.Run(() => NewPhoneAsync(f))));

        Assert.Equal(7, responses.Count(r => r.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(23, responses.Count(r => r.StatusCode == HttpStatusCode.ServiceUnavailable));
        Assert.Equal(7, f.Sms.Count);
        Assert.Equal(7, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Sent)));
    }

    [Fact]
    public async Task Review_accounts_are_outside_the_ceiling_because_they_send_no_sms()
    {
        using var f = new ConfiguredApiFactory("Testing", s =>
        {
            s["Sms:HourlyLimit"] = "1";
            s["Auth:ReviewAccounts:0:Phone"] = "5559990002";
            s["Auth:ReviewAccounts:0:Code"] = "654321";
        });
        using var normal = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, normal.StatusCode);
        using var closed = await NewPhoneAsync(f);
        await closed.ExpectSmsUnavailableAsync();

        for (var i = 0; i < 5; i++)
        {
            using var review = await NewPhoneAsync(f, "5559990002");
            Assert.Equal(HttpStatusCode.NoContent, review.StatusCode);
        }

        using var login = await f.CreateClient().PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody("5559990002", "654321"));
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(1, f.Sms.Count);
    }

    // ---- Devre kesici ----

    private static ConfiguredApiFactory Breaker(int minRequests = 5) =>
        Config(("Sms:CircuitBreaker:MinRequests", minRequests.ToString()), ("Sms:CircuitBreaker:MinSuccessRate", "0.1"), ("Sms:CircuitBreaker:WindowMinutes", "60"));

    [Fact]
    public async Task Circuit_breaker_pauses_sending_to_new_phones_when_codes_are_requested_but_never_used()
    {
        using var f = Breaker();
        var phones = Enumerable.Range(0, 5).Select(_ => TestData.NewPhone()).ToArray();
        foreach (var phone in phones)
        {
            using var ok = await NewPhoneAsync(f, phone);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        // 5 istek, 0 doğrulama: yeni numaraya SMS gitmez.
        using var blocked = await NewPhoneAsync(f);
        await blocked.ExpectSmsUnavailableAsync();
        Assert.Equal(5, f.Sms.Count);
        Assert.Contains(f.Logs.Entries, l => l.Level == LogLevel.Warning && l.Message.Contains("sms.circuit.open"));

        // Zaten kod almış gerçek bir kullanıcı yeniden gönderim isteyebilir (yalnızca YENİ numaralar durdurulur).
        using var resend = await NewPhoneAsync(f, phones[0]);
        Assert.Equal(HttpStatusCode.NoContent, resend.StatusCode);

        // Bir kullanıcı kodu doğrulayınca oran 1/6 (=%16) olur ve devre kapanır.
        var code = f.Sms.LastCodeFor(phones[0])!;
        using var register = await f.CreateClient().PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phones[0], code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        using var reopened = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task Circuit_breaker_closes_by_itself_when_the_window_slides()
    {
        using var f = Breaker();
        for (var i = 0; i < 5; i++)
        {
            using var ok = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var blocked = await NewPhoneAsync(f);
        await blocked.ExpectSmsUnavailableAsync();

        f.Clock.Advance(TimeSpan.FromMinutes(61));
        using var reopened = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task Circuit_breaker_stays_shut_while_enough_codes_are_used_and_below_the_minimum_request_count()
    {
        using var f = Breaker();
        // 4 istek (eşik 5'in altı): hiçbiri doğrulanmasa da devre açılmaz.
        for (var i = 0; i < 4; i++)
        {
            using var ok = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var fifth = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, fifth.StatusCode);

        // Sağlıklı trafik: 5 isteğin 1'i doğrulanır (>= %10): yeni numara serbest.
        var phone = f.Sms.Sent[0].Phone;
        using var register = await f.CreateClient().PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, f.Sms.LastCodeFor(phone)!));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        for (var i = 0; i < 3; i++)
        {
            using var more = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, more.StatusCode);
        }
    }

    [Fact]
    public async Task Circuit_breaker_ignores_provider_failures_so_an_sms_outage_does_not_trip_it()
    {
        using var f = Breaker();
        f.Sms.FailWith = new SmsSendException("sağlayıcı kapalı");
        for (var i = 0; i < 12; i++)
        {
            using var failed = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        }

        f.Sms.FailWith = null;
        using var recovered = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, recovered.StatusCode);
    }

    [Fact]
    public async Task Circuit_breaker_can_be_switched_off_and_its_thresholds_come_from_configuration()
    {
        using var off = Config(("Sms:CircuitBreaker:Enabled", "false"), ("Sms:CircuitBreaker:MinRequests", "2"));
        for (var i = 0; i < 6; i++)
        {
            using var ok = await NewPhoneAsync(off);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }
    }

    // ---- Sağlayıcı hatası: hak iade edilmez ----

    [Fact]
    public async Task A_provider_error_answers_503_keeps_the_valid_code_and_does_not_refund_the_limit()
    {
        using var f = new StrictConfiguredApiFactory();
        var phone = TestData.NewPhone();
        var ip = AuthTestHelpers.NewIp();
        var client = f.ClientFrom(ip);
        var code = await f.RequestCodeAsync(client, phone);

        f.Clock.Advance(TimeSpan.FromSeconds(61));
        f.Sms.FailWith = new SmsSendException("sağlayıcı zaman aşımı");
        using var failed = await client.OtpAsync(phone);
        await failed.ExpectSmsUnavailableAsync();

        // Hak kullanıldı: sağlayıcı düzelse bile bekleme sürer ve SMS çağrısı yapılmaz.
        f.Sms.FailWith = null;
        using var retry = await client.OtpAsync(phone);
        Assert.Equal(120, (await retry.ExpectRateLimitedAsync()).RetryAfter);
        Assert.Equal(1, f.Sms.Count);
        var results = await f.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().Select(l => l.Result).ToListAsync());
        Assert.Equal(1, results.Count(r => r == SmsSendResult.Sent));
        Assert.Equal(1, results.Count(r => r == SmsSendResult.Failed));
        Assert.Equal(1, results.Count(r => r == SmsSendResult.Blocked));

        // Başarısız istek yeni kod ÜRETMEDİ: önceki kod hâlâ geçerli.
        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }

    [Fact]
    public async Task Provider_errors_count_toward_the_network_limit_so_an_outage_cannot_be_used_to_probe_for_free()
    {
        using var f = Config(("Abuse:Sms:NetworkPerHour", "3"), ("Abuse:Sms:NetworkDistinctPhonesPerHour", "1000"));
        f.Sms.FailWith = new TimeoutException("zaman aşımı");
        var ip = AuthTestHelpers.NewIp();
        var client = f.ClientFrom(ip);
        for (var i = 0; i < 3; i++)
        {
            using var failed = await client.OtpAsync(TestData.NewPhone());
            await failed.ExpectSmsUnavailableAsync();
        }

        f.Sms.FailWith = null;
        using var blocked = await client.OtpAsync(TestData.NewPhone());
        await blocked.ExpectRateLimitedAsync();
        Assert.Equal(0, f.Sms.Count);
    }

    [Fact]
    public async Task Provider_errors_count_toward_the_global_ceiling_because_they_may_still_be_billed()
    {
        using var f = Config(("Sms:HourlyLimit", "2"));
        f.Sms.FailWith = new SmsSendException("hata");
        for (var i = 0; i < 2; i++)
        {
            using var failed = await NewPhoneAsync(f);
            await failed.ExpectSmsUnavailableAsync();
        }

        f.Sms.FailWith = null;
        using var closed = await NewPhoneAsync(f);
        await closed.ExpectSmsUnavailableAsync();
        Assert.Equal(0, f.Sms.Count);
        Assert.Equal(2, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Failed)));
    }

    [Fact]
    public async Task Provider_exception_text_never_reaches_the_response_or_the_phone_the_logs()
    {
        using var f = Config();
        var phone = TestData.NewPhone();
        f.Sms.FailWith = new SmsSendException("sağlayıcı: kullanıcı=gizli_kullanici şifre=gizli_sifre");
        using var failed = await NewPhoneAsync(f, phone);

        var body = await failed.Content.ReadAsStringAsync();
        Assert.DoesNotContain("gizli", body);
        Assert.DoesNotContain(phone, string.Join('\n', f.Logs.Entries.Select(l => l.Message)));
    }
}
