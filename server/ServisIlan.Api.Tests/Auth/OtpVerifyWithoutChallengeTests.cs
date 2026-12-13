using System.Net;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Tahmin edilecek canlı bir kod yokken (hiç istenmemiş, kullanılmış, süresi dolmuş ya da 5 denemesi bitmiş) gönderilen yanlış kodlar
/// telefon sayaçlarına ve kilide GİRMEZ. Aksi halde herkes, SMS harcatmadan ve kod bile istemeden, başkasının numarasını bir saat
/// kilitleyebilir (hem giriş hem yeni kod isteği 429 olur) ya da saatlik doğrulama kotasını tüketebilirdi. Gerçek eşikler.
/// </summary>
public class OtpVerifyWithoutChallengeTests(StrictAbuseApiFactory factory) : IClassFixture<StrictAbuseApiFactory>
{
    private static Task<HttpResponseMessage> Login(HttpClient client, string phone, string code) =>
        client.PostJsonAsync("/api/auth/login", new { phone, code });

    private Task<long> CountersAsync() =>
        factory.ScalarAsync<long>("SELECT count(*) FROM usage_counters WHERE bucket IN ('otp.try', 'otp.verify', 'otp.fail')");

    private Task<long> BlocksAsync() => factory.ScalarAsync<long>("SELECT count(*) FROM abuse_blocks");

    [Fact]
    public async Task Wrong_codes_for_a_phone_that_never_asked_for_a_code_cannot_lock_it_or_use_its_quota()
    {
        var victim = TestData.NewPhone();
        var attacker = factory.ClientFrom();
        var countersBefore = await CountersAsync();
        var blocksBefore = await BlocksAsync();

        for (var i = 0; i < 40; i++)
        {
            using var response = await Login(attacker, victim, "000000");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(countersBefore, await CountersAsync());
        Assert.Equal(blocksBefore, await BlocksAsync());

        // Gerçek sahibi kod isteyip girebilir (numara kayıtlı değil: kod doğrulanır, 404).
        var code = await factory.RequestCodeAsync(factory.ClientFrom(), victim);
        using var login = await Login(factory.ClientFrom(), victim, code);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
    }

    [Fact]
    public async Task Guesses_after_the_five_attempts_of_a_code_are_used_up_do_not_count_toward_the_lock()
    {
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();
        var blocksBefore = await BlocksAsync();
        var code = await factory.RequestCodeAsync(client, phone);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        var countersAfterFive = await CountersAsync();
        for (var i = 0; i < 20; i++)
        {
            using var response = await Login(client, phone, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);   // 429 (kilit) DEĞİL
        }

        Assert.Equal(countersAfterFive, await CountersAsync());
        Assert.Equal(blocksBefore, await BlocksAsync());

        // Tükenmiş kod doğruyken bile geçmez; ama yeni kod isteyen gerçek kullanıcı kilitli değildir.
        using var exhausted = await Login(client, phone, code);
        Assert.Equal(HttpStatusCode.BadRequest, exhausted.StatusCode);
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var fresh = await factory.RequestCodeAsync(client, phone);
        using var ok = await Login(client, phone, fresh);
        Assert.Equal(HttpStatusCode.NotFound, ok.StatusCode);
    }

    [Fact]
    public async Task Guesses_after_the_code_expired_do_not_count()
    {
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();
        var blocksBefore = await BlocksAsync();
        await factory.RequestCodeAsync(client, phone);
        factory.Clock.Advance(TimeSpan.FromMinutes(6));   // 5 dakikalık ömür doldu

        for (var i = 0; i < 15; i++)
        {
            using var response = await Login(client, phone, "000000");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Equal(blocksBefore, await BlocksAsync());
        var fresh = await factory.RequestCodeAsync(client, phone);
        using var ok = await Login(client, phone, fresh);
        Assert.Equal(HttpStatusCode.NotFound, ok.StatusCode);
    }

    [Fact]
    public async Task Replaying_a_used_code_does_not_count_toward_the_lock()
    {
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();
        var blocksBefore = await BlocksAsync();
        var code = await factory.RequestCodeAsync(client, phone);
        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);

        for (var i = 0; i < 15; i++)
        {
            using var replay = await Login(client, phone, code);
            Assert.Equal(HttpStatusCode.BadRequest, replay.StatusCode);
        }

        Assert.Equal(blocksBefore, await BlocksAsync());
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var fresh = await factory.RequestCodeAsync(client, phone);
        using var ok = await Login(client, phone, fresh);
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task A_live_code_still_counts_guesses_and_locks_after_ten_wrong_ones()
    {
        // Koruma zayıflamadı: canlı kod varken yanlış tahminler sayılır (iki kodun 5'er denemesi = 10 yanlış -> kilit).
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();
        var blocksBefore = await BlocksAsync();
        await factory.RequestCodeAsync(client, phone);
        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, "000000");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var second = await factory.RequestCodeAsync(client, phone);
        var wrong = second == "000000" ? "111111" : "000000";
        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var locked = await Login(client, phone, second);
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Equal(blocksBefore + 1, await BlocksAsync());
    }
}
