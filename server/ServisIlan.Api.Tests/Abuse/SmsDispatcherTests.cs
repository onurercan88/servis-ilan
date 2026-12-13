using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

/// <summary>
/// OTP SMS'inin GERÇEK varsayılan eşiklerle uçtan uca davranışı (HTTP -> ISmsDispatcher -> sınırlayıcı -> sağlayıcı).
/// Temel güvence: sınıra takılan istek sağlayıcıya (parasal maliyete) HİÇ ulaşmaz.
/// </summary>
public class SmsDispatcherTests(StrictAbuseApiFactory factory) : IClassFixture<StrictAbuseApiFactory>
{
    private static int ipCounter;

    private static string NewIp() => $"192.0.2.{Interlocked.Increment(ref ipCounter) % 250 + 1}";

    private HttpClient ClientFrom(string ip)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip);
        return client;
    }

    private static Task<HttpResponseMessage> SendSms(HttpClient client, string phone) =>
        client.PostJsonAsync("/probe/sms", new { phone });

    private static int RetryAfterSeconds(HttpResponseMessage response) =>
        int.Parse(Assert.Single(response.Headers.GetValues("Retry-After")));

    private int SentTo(string phone) => factory.Sms.Sent.Count(s => s.Phone == phone);

    private Task<List<SmsSendLog>> LogsFor(string phone) => factory.WithDbAsync(async db =>
    {
        var hash = factory.Services.GetRequiredService<SecretHasher>().PhoneHash(phone);
        return await db.SmsSendLogs.AsNoTracking().Where(l => l.PhoneHash == hash).OrderBy(l => l.CreatedAt).ToListAsync();
    });

    [Fact]
    public async Task First_request_sends_one_sms_and_logs_it_as_sent_with_hashed_phone_and_network()
    {
        var phone = TestData.NewPhone();
        var ip = NewIp();
        var response = await SendSms(ClientFrom(ip), phone);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, SentTo(phone));
        var log = Assert.Single(await LogsFor(phone));
        Assert.Equal(SmsSendResult.Sent, log.Result);
        Assert.Equal($"{ip}/32", log.Network);
        Assert.Equal(64, log.PhoneHash.Length);
        Assert.Equal(SmsKind.Otp, log.Kind);
    }

    [Fact]
    public async Task Plain_phone_numbers_never_appear_in_the_sms_log_table()
    {
        var phone = TestData.NewPhone();
        await SendSms(ClientFrom(NewIp()), phone);
        await SendSms(ClientFrom(NewIp()), phone);   // engellenen kayıt da yazılır

        var dump = await factory.WithDbAsync(async db =>
            JsonSerializer.Serialize(await db.SmsSendLogs.AsNoTracking().ToListAsync()));
        Assert.DoesNotContain(phone, dump);
        Assert.DoesNotContain(phone[1..], dump);
    }

    [Fact]
    public async Task A_second_request_right_away_is_throttled_and_never_reaches_the_provider()
    {
        var phone = TestData.NewPhone();
        var client = ClientFrom(NewIp());
        Assert.Equal(HttpStatusCode.OK, (await SendSms(client, phone)).StatusCode);

        var second = await SendSms(client, phone);
        Assert.Equal(HttpStatusCode.TooManyRequests, second.StatusCode);
        Assert.Equal("rate_limited", (await second.ReadErrorAsync()).Code);
        Assert.InRange(RetryAfterSeconds(second), 55, 60);
        Assert.Equal(1, SentTo(phone));

        var logs = await LogsFor(phone);
        Assert.Equal([SmsSendResult.Sent, SmsSendResult.Blocked], logs.Select(l => l.Result).ToArray());
        Assert.Equal(SmsUsageRules.PhoneCooldown, logs[1].Reason);
    }

    [Fact]
    public async Task Different_spellings_of_one_number_share_the_same_limits_and_changing_ip_does_not_help()
    {
        var phone = TestData.NewPhone();
        Assert.Equal(HttpStatusCode.OK, (await SendSms(ClientFrom(NewIp()), phone)).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendSms(ClientFrom(NewIp()), "0" + phone)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendSms(ClientFrom(NewIp()), "+90" + phone)).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendSms(ClientFrom(NewIp()), $"{phone[..3]} {phone[3..6]} {phone[6..]}")).StatusCode);
        Assert.Equal(1, SentTo(phone));
    }

    [Fact]
    public async Task Resend_wait_grows_with_each_send_and_after_it_passes_sending_works_again()
    {
        var phone = TestData.NewPhone();
        var client = ClientFrom(NewIp());
        foreach (var wait in new[] { 0, 61, 121, 241 })
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(wait));
            Assert.Equal(HttpStatusCode.OK, (await SendSms(client, phone)).StatusCode);
        }

        Assert.Equal(4, SentTo(phone));
        // 4 gönderim oldu: sıradaki bekleme 480 sn. 400 sn sonra hâlâ yasak.
        factory.Clock.Advance(TimeSpan.FromSeconds(400));
        var early = await SendSms(client, phone);
        Assert.Equal(HttpStatusCode.TooManyRequests, early.StatusCode);
        Assert.InRange(RetryAfterSeconds(early), 70, 90);
    }

    [Fact]
    public async Task Phone_hourly_limit_of_five_stops_the_sixth_sms_even_after_the_cooldown_passes()
    {
        // Her gönderim başka ağdan: sınanan TELEFON penceresidir ((telefon, ağ) günlük payı araya girmesin).
        var phone = TestData.NewPhone();
        foreach (var wait in new[] { 0, 61, 121, 241, 481 })
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(wait));
            Assert.Equal(HttpStatusCode.OK, (await SendSms(ClientFrom(NewIp()), phone)).StatusCode);
        }

        factory.Clock.Advance(TimeSpan.FromSeconds(901));      // bekleme tavanı (900 sn) da geçti
        var sixth = await SendSms(ClientFrom(NewIp()), phone);
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal(5, SentTo(phone));
        Assert.Equal(SmsUsageRules.PhoneHour, (await LogsFor(phone)).Last().Reason);
        Assert.True(RetryAfterSeconds(sixth) > 0);
    }

    [Fact]
    public async Task Phone_daily_limit_of_ten_stops_the_eleventh_sms_across_the_day()
    {
        var phone = TestData.NewPhone();
        for (var i = 0; i < 10; i++)
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(61));    // saatlik pencere ve bekleme hiç tetiklenmez
            Assert.Equal(HttpStatusCode.OK, (await SendSms(ClientFrom(NewIp()), phone)).StatusCode);
        }

        factory.Clock.Advance(TimeSpan.FromMinutes(61));
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendSms(ClientFrom(NewIp()), phone)).StatusCode);
        Assert.Equal(SmsUsageRules.PhoneDay, (await LogsFor(phone)).Last().Reason);
        Assert.Equal(10, SentTo(phone));
    }

    [Fact]
    public async Task One_network_cannot_sweep_many_numbers_the_sixth_distinct_phone_is_refused()
    {
        var client = ClientFrom(NewIp());
        var phones = Enumerable.Range(0, 6).Select(_ => TestData.NewPhone()).ToArray();
        foreach (var phone in phones.Take(5))
        {
            Assert.Equal(HttpStatusCode.OK, (await SendSms(client, phone)).StatusCode);
        }

        var sixth = await SendSms(client, phones[5]);
        Assert.Equal(HttpStatusCode.TooManyRequests, sixth.StatusCode);
        Assert.Equal(0, SentTo(phones[5]));
        Assert.Equal(SmsUsageRules.NetworkPhonesHour, (await LogsFor(phones[5])).Single().Reason);

        // Aynı numara başka ağdan gelirse (kendi limitleri içinde) gönderilir.
        Assert.Equal(HttpStatusCode.OK, (await SendSms(ClientFrom(NewIp()), phones[5])).StatusCode);
    }

    [Fact]
    public async Task Network_hourly_volume_limit_of_ten_applies_even_with_few_distinct_numbers()
    {
        var client = ClientFrom(NewIp());
        var phones = Enumerable.Range(0, 2).Select(_ => TestData.NewPhone()).ToArray();
        foreach (var wait in new[] { 0, 61, 121, 241, 481 })
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(wait));
            foreach (var phone in phones)
            {
                Assert.Equal(HttpStatusCode.OK, (await SendSms(client, phone)).StatusCode);
            }
        }

        var fresh = TestData.NewPhone();
        var denied = await SendSms(client, fresh);
        Assert.Equal(HttpStatusCode.TooManyRequests, denied.StatusCode);
        Assert.Equal(SmsUsageRules.NetworkHour, (await LogsFor(fresh)).Single().Reason);
        Assert.Equal(0, SentTo(fresh));
    }

    [Fact]
    public async Task Requests_without_a_valid_phone_never_reach_the_limiter_or_the_provider()
    {
        var before = factory.Sms.Count;
        var response = await SendSms(ClientFrom(NewIp()), "212 000 00 00");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(before, factory.Sms.Count);
    }

    [Fact]
    public async Task Provider_failure_is_reported_as_503_logged_as_failed_and_still_counts_against_the_limits()
    {
        var phone = TestData.NewPhone();
        var client = ClientFrom(NewIp());
        factory.Sms.FailWith = new SmsSendException("sağlayıcı kapalı");
        try
        {
            var response = await SendSms(client, phone);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("sms_unavailable", (await response.ReadErrorAsync()).Code);
        }
        finally
        {
            factory.Sms.FailWith = null;
        }

        var log = Assert.Single(await LogsFor(phone));
        Assert.Equal(SmsSendResult.Failed, log.Result);
        Assert.Equal("sağlayıcı kapalı", log.Reason);

        // Başarısız deneme de bekleme süresi doğurur (sağlayıcı ücretlendirmiş olabilir).
        Assert.Equal(HttpStatusCode.TooManyRequests, (await SendSms(client, phone)).StatusCode);
    }

    [Fact]
    public async Task Unexpected_provider_errors_are_not_leaked_to_the_client_or_the_table()
    {
        var phone = TestData.NewPhone();
        factory.Sms.FailWith = new HttpRequestException("https://api.example.test/send?apikey=GIZLI-ANAHTAR-123");
        HttpResponseMessage response;
        try
        {
            response = await SendSms(ClientFrom(NewIp()), phone);
        }
        finally
        {
            factory.Sms.FailWith = null;
        }

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.DoesNotContain("GIZLI", await response.Content.ReadAsStringAsync());
        var log = Assert.Single(await LogsFor(phone));
        Assert.Equal("HttpRequestException", log.Reason);
    }

    [Fact]
    public async Task Dispatcher_refuses_anything_but_a_normalized_mobile_number()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var dispatcher = scope.ServiceProvider.GetRequiredService<ISmsDispatcher>();
        var before = factory.Sms.Count;

        foreach (var bad in new[] { "05000000001", "+905000000001", "2120000000", "900123456789", "", "abcdefghij" })
        {
            await Assert.ThrowsAsync<ArgumentException>(() => dispatcher.SendOtpAsync(bad, "123456", null, CancellationToken.None));
        }

        Assert.Equal(before, factory.Sms.Count);
    }

    [Fact]
    public async Task Global_hourly_ceiling_stops_every_sms_regardless_of_phone_or_network()
    {
        using var isolated = new ConfiguredApiFactory("Testing", s => s["Sms:HourlyLimit"] = "20");

        async Task<HttpResponseMessage> Send(string ip)
        {
            var client = isolated.CreateClient();
            client.DefaultRequestHeaders.Add("X-Forwarded-For", ip);
            return await client.PostJsonAsync("/probe/sms", new { phone = TestData.NewPhone() });
        }

        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await Send($"198.18.0.{i + 1}")).StatusCode);
        }

        var denied = await Send("198.18.1.1");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, denied.StatusCode);
        Assert.Equal("sms_unavailable", (await denied.ReadErrorAsync()).Code);
        Assert.Equal(20, isolated.Sms.Count);
        var blocked = await isolated.WithDbAsync(db => db.SmsSendLogs.AsNoTracking().SingleAsync(l => l.Result == SmsSendResult.Blocked));
        Assert.Equal(SmsUsageRules.GlobalHour, blocked.Reason);

        isolated.Clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.OK, (await Send("198.18.1.2")).StatusCode);
    }

    [Fact]
    public async Task Twenty_concurrent_requests_for_one_phone_send_exactly_one_sms()
    {
        var phone = TestData.NewPhone();
        var responses = await Task.WhenAll(Enumerable.Range(0, 20).Select(i => Task.Run(() => SendSms(ClientFrom(NewIp()), phone))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(19, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        Assert.Equal(1, SentTo(phone));
    }
}
