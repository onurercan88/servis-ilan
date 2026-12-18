using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Options;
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
    public async Task A_flood_of_503s_from_the_ceiling_writes_one_warning_and_no_error_with_a_stack()
    {
        using var f = Config(("Sms:HourlyLimit", "1"));
        using var first = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, first.StatusCode);
        f.Logs.Clear();

        for (var i = 0; i < 5; i++)
        {
            using var over = await NewPhoneAsync(f);
            await over.ExpectSmsUnavailableAsync();
        }

        // SmsDispatcher hizmet geneli reddi 5 dakikada bir Warning'e indirir; hata yakalama ara katmanı her istek için yığınlı bir
        // Error yazarak bu seyreltmeyi boşa çıkarmamalıdır.
        Assert.DoesNotContain(f.Logs.Entries, l => l.Level >= LogLevel.Error);
        Assert.Single(f.Logs.Entries, l => l.Level == LogLevel.Warning && l.Message.Contains("SMS gönderimi durduruldu"));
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
        var retries = new List<int?>();
        foreach (var phone in new[] { "5321110011", "5321110012", TestData.NewPhone() })
        {
            using var response = await NewPhoneAsync(f, phone);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            bodies.Add(await response.Content.ReadAsStringAsync());
            retries.Add(response.RetryAfterSeconds());
        }

        Assert.Single(bodies.Distinct());
        // Retry-After da numaraya göre değişmez (kayıtlı, engelli ve yeni numara aynı değeri görür).
        Assert.NotNull(retries[0]);
        Assert.Single(retries.Distinct());
    }

    [Fact]
    public async Task The_hourly_ceiling_503_tells_when_the_oldest_send_leaves_the_window_and_it_really_reopens_then()
    {
        using var f = Config(("Sms:HourlyLimit", "3"));
        for (var i = 0; i < 3; i++)
        {
            using var ok = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        f.Clock.Advance(TimeSpan.FromMinutes(20));
        using var over = await NewPhoneAsync(f);
        await over.ExpectSmsUnavailableAsync();
        var wait = over.RetryAfterSeconds();
        Assert.NotNull(wait);
        Assert.InRange(wait.Value, 2399, 2401);   // ilk gönderimden 60 dk - şimdiye kadar geçen 20 dk

        // Bildirilen sürenin bir saniye öncesinde hâlâ kapalı, sürenin sonunda açık.
        f.Clock.Advance(TimeSpan.FromSeconds(wait.Value - 1));
        using var almost = await NewPhoneAsync(f);
        await almost.ExpectSmsUnavailableAsync();
        f.Clock.Advance(TimeSpan.FromSeconds(1));
        using var reopened = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
    }

    [Fact]
    public async Task The_daily_ceiling_503_tells_when_a_slot_reopens_and_never_more_than_24_hours()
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
        var wait = over.RetryAfterSeconds();
        Assert.NotNull(wait);
        Assert.InRange(wait.Value, (22 * 3600) - 1, (22 * 3600) + 1);
        Assert.True(wait.Value <= 24 * 3600);

        f.Clock.Advance(TimeSpan.FromSeconds(wait.Value));
        using var reopened = await NewPhoneAsync(f);
        Assert.Equal(HttpStatusCode.NoContent, reopened.StatusCode);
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

    /// <summary>
    /// Devre kesici Retry-After'ı sabit 60 sn'lik bir İPUCUDUR, kesin açılış zamanı değil (devre bundan önce kapanabilir, sonra da kapalı
    /// kalabilir). Pencere en az 1 dakika olabildiğinden (aşağıdaki doğrulayıcı testi) ipucu pencereden uzun olamaz.
    /// </summary>
    [Fact]
    public async Task The_open_circuit_503_carries_a_fixed_60_second_retry_after_hint()
    {
        using var f = Breaker();
        for (var i = 0; i < 5; i++)
        {
            using var ok = await NewPhoneAsync(f);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var blocked = await NewPhoneAsync(f);
        await blocked.ExpectSmsUnavailableAsync();
        Assert.Equal(60, blocked.RetryAfterSeconds());

        // İzin verilen EN KÜÇÜK pencere (1 dk) de aynı sabit ipucunu alır: pencereden uzun olmaz, ayrı bir kısa dal da yoktur.
        using var tiny = Config(("Sms:CircuitBreaker:MinRequests", "2"), ("Sms:CircuitBreaker:MinSuccessRate", "0.1"), ("Sms:CircuitBreaker:WindowMinutes", "1"));
        for (var i = 0; i < 2; i++)
        {
            using var ok = await NewPhoneAsync(tiny);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        using var closed = await NewPhoneAsync(tiny);
        await closed.ExpectSmsUnavailableAsync();
        Assert.Equal(60, closed.RetryAfterSeconds());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(1441)]
    public void The_circuit_window_must_be_between_one_minute_and_a_day_so_the_retry_after_hint_never_outlasts_it(int minutes)
    {
        var validator = new SmsOptionsValidator();
        Assert.True(validator.Validate(null, new SmsOptions()).Succeeded);

        var result = validator.Validate(null, new SmsOptions { CircuitBreaker = { WindowMinutes = minutes } });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, e => e.Contains("Sms:CircuitBreaker"));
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
    public async Task A_provider_error_is_still_logged_once_per_request_as_an_error_with_the_exception()
    {
        using var f = Config();
        f.Sms.FailWith = new SmsSendException("sağlayıcı kapalı");

        for (var i = 0; i < 2; i++)
        {
            using var failed = await NewPhoneAsync(f);
            await failed.ExpectSmsUnavailableAsync();
        }

        // Sağlayıcı hatasının günlüğünü SmsDispatcher yazar (istek başına Error + yığın); ara katman ikinci bir kayıt eklemez.
        var errors = f.Logs.Entries.Where(l => l.Level >= LogLevel.Error).ToList();
        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.Contains("OTP SMS sağlayıcı hatası", e.Message));
        Assert.All(errors, e => Assert.Contains("SmsSendException", e.Message));
    }

    [Fact]
    public async Task A_provider_error_503_has_no_retry_after_and_leaves_no_unsent_code_behind()
    {
        using var f = Config();
        var phone = TestData.NewPhone();
        f.Sms.FailWith = new SmsSendException("sağlayıcı kapalı");

        using var failed = await NewPhoneAsync(f, phone);
        await failed.ExpectSmsUnavailableAsync();
        Assert.Null(failed.RetryAfterSeconds());
        Assert.Equal(0, f.Sms.Count);
        Assert.Equal(0, await f.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone)));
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
