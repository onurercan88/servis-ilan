using System.Net;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.RateLimiting;

/// <summary>
/// HTTP hız sınırları (sınırlar RateLimitApiFactory'de küçültülmüştür). Sayaçlar bellektedir ve ağ anahtarına
/// göre ayrılır; her test KENDİ sahte istemci adresini (X-Forwarded-For, güvenilen yerel vekil üzerinden) kullanır.
/// </summary>
public class HttpRateLimitTests(RateLimitApiFactory factory) : IClassFixture<RateLimitApiFactory>
{
    private static int ipCounter;

    private static string NewIp() => $"198.51.100.{Interlocked.Increment(ref ipCounter) % 250 + 1}";

    private HttpClient ClientFrom(string ip, string? token = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip);
        return token is null ? client : client.WithToken(token);
    }

    private static async Task AssertRateLimitedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("rate_limited", error.Code);
        Assert.Equal("Çok fazla deneme yaptınız. Biraz sonra tekrar deneyin.", error.Message);
        var retry = Assert.Single(response.Headers.GetValues("Retry-After"));
        Assert.InRange(int.Parse(retry), 1, 3600);
    }

    private static Task<HttpResponseMessage> RequestOtp(HttpClient client, string phone) =>
        client.PostJsonAsync("/probe/otp", new { phone });

    [Fact]
    public async Task General_per_ip_limit_returns_429_with_retry_after_and_other_ips_are_unaffected()
    {
        var ip = NewIp();
        var client = ClientFrom(ip);
        for (var i = 0; i < 40; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/probe/anonymous")).StatusCode);
        }

        await AssertRateLimitedAsync(await client.GetAsync("/probe/anonymous"));
        Assert.Equal(HttpStatusCode.OK, (await ClientFrom(NewIp()).GetAsync("/probe/anonymous")).StatusCode);
    }

    [Fact]
    public async Task Healthz_is_exempt_from_every_rate_limit()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 40; i++)
        {
            await client.GetAsync("/probe/anonymous");
        }

        Assert.Equal(HttpStatusCode.TooManyRequests, (await client.GetAsync("/probe/anonymous")).StatusCode);
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/healthz")).StatusCode);
        }
    }

    [Fact]
    public async Task Rate_limited_requests_do_not_reach_the_database_pipeline_for_unknown_tokens()
    {
        // Genel sınır kimlik denetiminden ÖNCE çalışır: sınırı aşan istek 429 alır, 401 değil.
        var client = ClientFrom(NewIp(), "0123456789012345678901234567890123456789012");
        for (var i = 0; i < 40; i++)
        {
            await client.GetAsync("/probe/secured");
        }

        await AssertRateLimitedAsync(await client.GetAsync("/probe/secured"));
    }

    [Fact]
    public async Task Otp_request_ip_limit_applies_across_different_phones()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 4; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await RequestOtp(client, TestData.NewPhone())).StatusCode);
        }

        await AssertRateLimitedAsync(await RequestOtp(client, TestData.NewPhone()));
    }

    [Fact]
    public async Task Requests_that_send_no_sms_never_use_up_a_phones_allowance_from_other_networks()
    {
        // Gerçek uç, gerçek SMS eşikleri. Saldırgan yalnızca kurbanın numarasını biliyor: bozuk gövdeyle (yinelenen "phone")
        // ya da IP hakkı bittikten sonra istek atarak SMS harcamadan kurbanın hakkını bitirememeli.
        using var app = new StrictConfiguredApiFactory(s =>
        {
            s["RateLimit:Enabled"] = "true";
            s["RateLimit:OtpRequest:IpPerHour"] = "4";
        });
        var victim = TestData.NewPhone();
        var attacker = app.ClientFrom(NewIp());

        for (var i = 0; i < 4; i++)
        {
            using var malformed = await attacker.SendRawJsonAsync(HttpMethod.Post, "/api/auth/otp", $"{{\"phone\":\"{victim}\",\"phone\":\"x\"}}");
            Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        }

        for (var i = 0; i < 12; i++)
        {
            using var overIpLimit = await attacker.PostJsonAsync("/api/auth/otp", new { phone = victim });
            await AssertRateLimitedAsync(overIpLimit);
        }

        Assert.Empty(app.Sms.Sent);
        using var own = await app.ClientFrom(NewIp()).PostJsonAsync("/api/auth/otp", new { phone = victim });
        Assert.Equal(HttpStatusCode.NoContent, own.StatusCode);
        Assert.Single(app.Sms.Sent);
    }

    [Fact]
    public async Task The_phone_limit_still_applies_across_ips_and_phone_spellings_on_the_real_endpoint()
    {
        using var app = new StrictConfiguredApiFactory(s =>
        {
            s["RateLimit:Enabled"] = "true";
            s["Abuse:Sms:ResendCooldownSeconds"] = "0";
            s["Abuse:Sms:PhonePer5Minutes"] = "2";
        });
        var phone = TestData.NewPhone();
        Task<HttpResponseMessage> Request(string spelling) => app.ClientFrom(NewIp()).PostJsonAsync("/api/auth/otp", new { phone = spelling });

        Assert.Equal(HttpStatusCode.NoContent, (await Request(phone)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Request("0" + phone)).StatusCode);

        // Aynı numara, üçüncü kez, başka adres ve başka yazımla: telefon başına 5 dakikada 2.
        using var third = await Request($"+90 {phone[..3]} {phone[3..6]} {phone[6..8]} {phone[8..]}");
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);
        Assert.Equal(2, app.Sms.Sent.Count);

        // Başka bir numara etkilenmez.
        Assert.Equal(HttpStatusCode.NoContent, (await Request(TestData.NewPhone())).StatusCode);
    }

    [Fact]
    public async Task Otp_request_without_a_readable_phone_still_gets_the_ip_limit_only()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 4; i++)
        {
            var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/otp", "{\"phone\":\"abc\"}");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await AssertRateLimitedAsync(await client.SendRawJsonAsync(HttpMethod.Post, "/probe/otp", "{\"phone\":\"abc\"}"));
    }

    [Fact]
    public async Task Otp_verify_has_its_own_per_ip_limit()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/probe/verify", new { })).StatusCode);
        }

        await AssertRateLimitedAsync(await client.PostJsonAsync("/probe/verify", new { }));
    }

    [Fact]
    public async Task Contact_limit_is_per_user_not_per_ip()
    {
        var (_, tokenA) = await factory.SeedUserAsync(UserRole.Driver);
        var (_, tokenB) = await factory.SeedUserAsync(UserRole.Driver);
        var sharedIp = NewIp();

        Assert.Equal(HttpStatusCode.OK, (await ClientFrom(sharedIp, tokenA).GetAsync("/probe/contact")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await ClientFrom(sharedIp, tokenA).GetAsync("/probe/contact")).StatusCode);
        await AssertRateLimitedAsync(await ClientFrom(sharedIp, tokenA).GetAsync("/probe/contact"));

        // Aynı kullanıcı başka adresten de sınırlıdır; aynı adresteki başka kullanıcı serbesttir.
        await AssertRateLimitedAsync(await ClientFrom(NewIp(), tokenA).GetAsync("/probe/contact"));
        Assert.Equal(HttpStatusCode.OK, (await ClientFrom(sharedIp, tokenB).GetAsync("/probe/contact")).StatusCode);
    }

    [Fact]
    public async Task Upload_has_a_per_ip_limit()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 2; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostAsync("/probe/upload", new ByteArrayContent(new byte[10]))).StatusCode);
        }

        await AssertRateLimitedAsync(await client.PostAsync("/probe/upload", new ByteArrayContent(new byte[10])));
    }

    [Fact]
    public async Task Mutating_endpoints_without_their_own_policy_get_the_writes_limit_automatically()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/probe/write", new { })).StatusCode);
        }

        await AssertRateLimitedAsync(await client.PostJsonAsync("/probe/write", new { }));

        // Okuma uçları "writes" kapsamında değildir.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/probe/anonymous")).StatusCode);
    }

    [Fact]
    public async Task Writes_limit_is_per_user_for_signed_in_requests()
    {
        var (_, tokenA) = await factory.SeedUserAsync(UserRole.Company);
        var (_, tokenB) = await factory.SeedUserAsync(UserRole.Company);
        var ip = NewIp();

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await ClientFrom(ip, tokenA).PutJsonAsync("/probe/claim-staff", new { staffRole = "none" })).StatusCode);
        }

        await AssertRateLimitedAsync(await ClientFrom(ip, tokenA).PutJsonAsync("/probe/claim-staff", new { staffRole = "none" }));
        Assert.Equal(HttpStatusCode.OK, (await ClientFrom(ip, tokenB).PutJsonAsync("/probe/claim-staff", new { staffRole = "none" })).StatusCode);
    }

    [Fact]
    public async Task Rate_limit_responses_use_the_contract_body_not_an_empty_429()
    {
        var client = ClientFrom(NewIp());
        for (var i = 0; i < 3; i++)
        {
            await client.PostJsonAsync("/probe/write", new { });
        }

        var response = await client.PostJsonAsync("/probe/write", new { });
        Assert.StartsWith("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.NotEmpty(await response.Content.ReadAsStringAsync());
    }
}

/// <summary>Sınırlar kapalıyken (varsayılan test ayarı) hiçbir istek 429 almaz; testler art arda istek atabilir.</summary>
public class RateLimitDisabledTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task No_request_is_limited_when_RateLimit_Enabled_is_false()
    {
        var client = factory.CreateClient();
        for (var i = 0; i < 120; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync("/probe/write", new { })).StatusCode);
        }
    }
}
