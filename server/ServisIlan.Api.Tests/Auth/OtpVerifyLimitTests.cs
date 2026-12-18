using System.Net;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>
/// Doğrulama (login/register) denemelerinin sınırları: ağ başına kod başına 5 deneme (kod toplam 15), (telefon, ağ) çifti saatte 10
/// yanlıştan sonra, telefon tüm ağlardan 30 yanlıştan sonra kilitlenir; çift başına saatlik kota ve IP başına dakikalık hız sınırı.
/// </summary>
public class OtpVerifyLimitTests(StrictAbuseApiFactory factory) : IClassFixture<StrictAbuseApiFactory>
{
    private static Task<HttpResponseMessage> Login(HttpClient client, string phone, string code) =>
        client.PostJsonAsync("/api/auth/login", new { phone, code });

    /// <summary>İki kod isteyip toplam 10 yanlış girer; her yanıtın durum kodunu döndürür (sonuncusu doğru kodla).</summary>
    private async Task<List<HttpStatusCode>> RunLockFlowAsync(string phone, HttpClient client)
    {
        var statuses = new List<HttpStatusCode>();
        await factory.RequestCodeAsync(client, phone);
        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, "000000");
            statuses.Add(response.StatusCode);
        }

        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var second = await factory.RequestCodeAsync(client, phone);
        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, second == "111111" ? "222222" : "111111");
            statuses.Add(response.StatusCode);
        }

        // 11. deneme DOĞRU kodla bile reddedilir (gerçek kullanıcı da kilitlenir).
        using var rightCode = await Login(client, phone, second);
        statuses.Add(rightCode.StatusCode);
        Assert.NotNull(rightCode.RetryAfterSeconds());
        return statuses;
    }

    [Fact]
    public async Task Ten_wrong_codes_in_an_hour_lock_the_phone_even_against_the_right_code_and_block_new_sms()
    {
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();

        var statuses = await RunLockFlowAsync(phone, client);

        Assert.Equal(Enumerable.Repeat(HttpStatusCode.BadRequest, 10).Append(HttpStatusCode.TooManyRequests), statuses);

        // Kilitliyken yeni kod isteği SMS göndermez (maliyet yok) ve 429 alır.
        var before = factory.Sms.Count;
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        using var request = await client.OtpAsync(phone);
        var (retry, _) = await request.ExpectRateLimitedAsync();
        Assert.InRange(retry, 3400, 3600);
        Assert.Equal(before, factory.Sms.Count);

        // 1 saat sonra kilit açılır ve giriş yapılabilir.
        factory.Clock.Advance(TimeSpan.FromMinutes(60));
        var fresh = await factory.RequestCodeAsync(client, phone);
        using var login = await Login(client, phone, fresh);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);   // kod doğrulandı; numara kayıtlı değil
    }

    private static bool IsStaffLockWarning(CapturedLog log) =>
        log.Level == Microsoft.Extensions.Logging.LogLevel.Warning && log.Message.Contains("Yönetici/moderatör numarasında", StringComparison.Ordinal);

    [Fact]
    public async Task A_lock_on_a_moderator_phone_writes_a_warning_with_the_masked_phone_only()
    {
        var phone = TestData.NewPhone();
        var (_, _) = await factory.SeedUserAsync(staffRole: StaffRole.Moderator, phone: phone);
        var before = factory.Logs.Entries.Count(IsStaffLockWarning);

        await RunLockFlowAsync(phone, factory.ClientFrom());

        var warnings = factory.Logs.Entries.Where(IsStaffLockWarning).Skip(before).ToList();
        var warning = Assert.Single(warnings);
        Assert.Contains(ServisIlan.Api.Infrastructure.Sms.PhoneMask.Mask(phone), warning.Message);
        Assert.DoesNotContain(phone, warning.Message);
    }

    [Fact]
    public async Task A_lock_on_an_ordinary_phone_writes_no_staff_warning()
    {
        var phone = TestData.NewPhone();
        var (_, _) = await factory.SeedUserAsync(phone: phone);
        var before = factory.Logs.Entries.Count(IsStaffLockWarning);

        await RunLockFlowAsync(phone, factory.ClientFrom());

        Assert.Equal(before, factory.Logs.Entries.Count(IsStaffLockWarning));
    }

    [Fact]
    public async Task A_lock_on_a_configured_admin_phone_warns_even_before_the_account_exists()
    {
        var phone = TestData.NewPhone();
        using var f = new StrictConfiguredApiFactory(s => s["Admin:Phones:1"] = phone);

        // Hesap yok (yönetici numarası henüz üye olmadı): yetki ayardan bilinir.
        var client = f.ClientFrom();
        await f.RequestCodeAsync(client, phone);
        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, "000000");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        f.Clock.Advance(TimeSpan.FromSeconds(61));
        var second = await f.RequestCodeAsync(client, phone);
        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, second == "111111" ? "222222" : "111111");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        Assert.Single(f.Logs.Entries, IsStaffLockWarning);
    }

    [Fact]
    public async Task The_lock_looks_the_same_for_registered_and_unregistered_numbers()
    {
        var (_, _) = await factory.SeedUserAsync(phone: "5321110021");
        var registered = await RunLockFlowAsync("5321110021", factory.ClientFrom());
        var unregistered = await RunLockFlowAsync(TestData.NewPhone(), factory.ClientFrom());

        Assert.Equal(registered, unregistered);
    }

    [Fact]
    public async Task A_lock_on_one_phone_does_not_affect_other_phones_or_the_network()
    {
        var locked = TestData.NewPhone();
        var ip = AuthTestHelpers.NewIp();
        await RunLockFlowAsync(locked, factory.ClientFrom(ip));

        var other = TestData.NewPhone();
        var code = await factory.RequestCodeAsync(factory.ClientFrom(ip), other);
        using var register = await factory.ClientFrom(ip).PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(other, code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }

    [Fact]
    public async Task Malformed_codes_are_not_guesses_and_use_neither_the_code_attempts_nor_the_hourly_quota()
    {
        var phone = TestData.NewPhone();
        var client = factory.ClientFrom();
        var code = await factory.RequestCodeAsync(client, phone);

        for (var i = 0; i < 40; i++)
        {
            using var response = await Login(client, phone, "abc");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var login = await Login(client, phone, code);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);   // kod doğrulandı; numara kayıtlı değil
        var attempts = await factory.WithDbAsync(db => db.OtpChallenges.Where(c => c.Phone == phone).Select(c => c.Attempts).SingleAsync());
        Assert.Equal(1, attempts);
    }

    [Fact]
    public async Task The_hourly_verification_quota_is_per_phone_and_network_and_stores_no_phone_number()
    {
        Assert.Equal(30, new AbuseOptions().Quotas.OtpVerifyPerPhonePerHour);
        using var f = new StrictConfiguredApiFactory(s => s["Abuse:Quotas:OtpVerifyPerPhonePerHour"] = "3");
        var phone = TestData.NewPhone();
        var client = f.ClientFrom();
        var code = await f.RequestCodeAsync(client, phone);
        for (var i = 0; i < 3; i++)
        {
            using var response = await Login(client, phone, code);
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var over = await Login(client, phone, code);
        var (retry, _) = await over.ExpectRateLimitedAsync();
        Assert.InRange(retry, 1, 3600);

        // Aynı ağdaki başka numara ve aynı numaraya başka ağ etkilenmez.
        var otherPhone = TestData.NewPhone();
        var otherCode = await f.RequestCodeAsync(client, otherPhone);
        using var otherNumber = await Login(client, otherPhone, otherCode);
        Assert.Equal(HttpStatusCode.NotFound, otherNumber.StatusCode);
        using var otherNetwork = await Login(f.ClientFrom(), phone, code);
        Assert.Equal(HttpStatusCode.NotFound, otherNetwork.StatusCode);

        // Sayaç satırı telefon numarasını DEĞİL özetini taşır.
        var subjects = await f.StringsAsync("SELECT subject FROM usage_counters WHERE bucket IN ('otp.verify', 'otp.try')");
        Assert.NotEmpty(subjects);
        Assert.DoesNotContain(subjects, s => s.Contains(phone));
        Assert.All(subjects, s => Assert.Equal(64, s.Length));
    }

    [Fact]
    public async Task Someone_else_guessing_from_another_network_cannot_kill_the_owners_code()
    {
        var phone = TestData.NewPhone();
        var owner = factory.ClientFrom();
        var attacker = factory.ClientFrom();
        var code = await factory.RequestCodeAsync(owner, phone);
        var wrong = code == "000000" ? "111111" : "000000";

        for (var i = 0; i < 9; i++)
        {
            using var response = await Login(attacker, phone, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        // Saldırganın ağı bu koddaki 5 hakkını bitirdi; sahibinin hakkı duruyor.
        using var login = await Login(owner, phone, code);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
    }

    [Fact]
    public async Task Ten_wrong_codes_lock_only_the_guessing_network_not_the_owner()
    {
        var phone = TestData.NewPhone();
        var owner = factory.ClientFrom();
        var attacker = factory.ClientFrom();
        var code = "";
        foreach (var wait in new[] { 0, 61 })
        {
            factory.Clock.Advance(TimeSpan.FromSeconds(wait));
            code = await factory.RequestCodeAsync(owner, phone);
            var wrong = code == "000000" ? "111111" : "000000";
            for (var i = 0; i < 5; i++)
            {
                using var response = await Login(attacker, phone, wrong);
                Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            }
        }

        using var lockedOut = await Login(attacker, phone, code);
        await lockedOut.ExpectRateLimitedAsync();
        using var noSms = await attacker.OtpAsync(phone);
        await noSms.ExpectRateLimitedAsync();

        using var login = await Login(owner, phone, code);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        factory.Clock.Advance(TimeSpan.FromSeconds(121));
        using var again = await owner.OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
    }

    [Fact]
    public async Task Guesses_spread_over_many_networks_kill_the_code_at_15_and_lock_the_phone_at_30()
    {
        var phone = TestData.NewPhone();
        var owner = factory.ClientFrom();

        async Task<string> GuessFromThreeNetworksAsync()
        {
            var code = await factory.RequestCodeAsync(owner, phone);
            var wrong = code == "000000" ? "111111" : "000000";
            for (var network = 0; network < 3; network++)
            {
                var attacker = factory.ClientFrom();
                for (var i = 0; i < 5; i++)
                {
                    using var response = await Login(attacker, phone, wrong);
                    Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
                }
            }

            return code;
        }

        var first = await GuessFromThreeNetworksAsync();
        using var dead = await Login(owner, phone, first);
        Assert.Equal(HttpStatusCode.BadRequest, dead.StatusCode);   // kodun toplam 15 hakkı bitti

        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var second = await GuessFromThreeNetworksAsync();           // 30. yanlış: telefon her ağa kilitlenir

        using var locked = await Login(owner, phone, second);
        await locked.ExpectRateLimitedAsync();
        factory.Clock.Advance(TimeSpan.FromSeconds(121));
        using var noSms = await owner.OtpAsync(phone);
        await noSms.ExpectRateLimitedAsync();
    }

    [Fact]
    public async Task Verification_requests_are_limited_to_20_per_minute_per_ip_by_default()
    {
        using var f = new ConfiguredApiFactory("Testing", s => s["RateLimit:Enabled"] = "true");
        var phone = TestData.NewPhone();
        var client = f.CreateClient();

        for (var i = 0; i < 20; i++)
        {
            using var response = await Login(client, TestData.NewPhone(), "123456");
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limited = await Login(client, phone, "123456");
        var (retry, _) = await limited.ExpectRateLimitedAsync();
        Assert.InRange(retry, 1, 60);

        // Başka IP etkilenmez.
        using var elsewhere = await Login(f.ClientFrom(), phone, "123456");
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
    }

    [Fact]
    public async Task The_rate_limit_applies_to_register_too_because_both_endpoints_share_the_verify_policy()
    {
        using var f = new RateLimitApiFactory();
        var client = f.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            using var ok = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(TestData.NewPhone(), "123456"));
            Assert.Equal(HttpStatusCode.BadRequest, ok.StatusCode);
        }

        using var limited = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(TestData.NewPhone(), "123456"));
        await limited.ExpectRateLimitedAsync();
    }
}
