using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>Kod isteme ve giriş: gevşek sınırlı sunucuda (SMS sınırları ayrı testlerde, gerçek eşiklerle).</summary>
public class OtpAndLoginTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private static Task<HttpResponseMessage> Login(HttpClient client, string phone, string? code) =>
        client.PostJsonAsync("/api/auth/login", new { phone, code });

    private Task<int> ChallengeCount(string phone) =>
        factory.WithDbAsync(db => db.OtpChallenges.CountAsync(c => c.Phone == phone));

    [Fact]
    public async Task Otp_request_sends_a_six_digit_code_and_answers_204_with_no_body()
    {
        var phone = TestData.NewPhone();
        using var response = await factory.CreateClient().PostJsonAsync("/api/auth/otp", new { phone });

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("", await response.Content.ReadAsStringAsync());
        var code = Assert.Single(factory.Sms.Sent, s => s.Phone == phone).Code;
        Assert.Matches(@"^\d{6}$", code);
    }

    [Fact]
    public async Task The_code_is_stored_only_as_a_keyed_hash_never_in_plain_text()
    {
        var phone = TestData.NewPhone();
        var code = await factory.RequestCodeAsync(factory.CreateClient(), phone);

        var challenge = await factory.WithDbAsync(db => db.OtpChallenges.AsNoTracking().SingleAsync(c => c.Phone == phone));
        Assert.Equal(32, challenge.CodeHash.Length);
        Assert.DoesNotContain(code, Convert.ToHexString(challenge.CodeHash));
        Assert.Equal(challenge.CreatedAt + TimeSpan.FromMinutes(5), challenge.ExpiresAt);
        Assert.Equal(0, challenge.Attempts);
    }

    [Fact]
    public async Task Registered_and_unregistered_numbers_get_exactly_the_same_response()
    {
        await factory.SeedUserAsync(phone: "5321110001");
        var client = factory.CreateClient();

        using var known = await client.PostJsonAsync("/api/auth/otp", new { phone = "5321110001" });
        using var unknown = await client.PostJsonAsync("/api/auth/otp", new { phone = TestData.NewPhone() });

        Assert.Equal(known.StatusCode, unknown.StatusCode);
        Assert.Equal(await known.Content.ReadAsStringAsync(), await unknown.Content.ReadAsStringAsync());
        Assert.Equal(
            known.Headers.Select(h => h.Key).Concat(known.Content.Headers.Select(h => h.Key)).Order(),
            unknown.Headers.Select(h => h.Key).Concat(unknown.Content.Headers.Select(h => h.Key)).Order());
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("2125550101")]
    [InlineData("abcdefghij")]
    [InlineData("+90 212 555 01 01")]
    public async Task Invalid_phone_numbers_are_rejected_before_anything_is_sent(string phone)
    {
        var before = factory.Sms.Count;
        using var response = await factory.CreateClient().PostJsonAsync("/api/auth/otp", new { phone });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
        Assert.Equal(before, factory.Sms.Count);
    }

    [Fact]
    public async Task Missing_body_or_phone_is_a_clean_400()
    {
        var client = factory.CreateClient();
        using var empty = await client.PostJsonAsync("/api/auth/otp", new { });
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        using var none = await client.SendRawJsonAsync(HttpMethod.Post, "/api/auth/otp", "null");
        Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
    }

    [Fact]
    public async Task Different_spellings_of_one_number_hit_the_same_account()
    {
        var client = factory.CreateClient();
        var (_, account) = await factory.RegisterOkAsync("5321110002", AuthTestHelpers.AsCompany);
        Assert.Equal("5321110002", account.GetProperty("user").GetProperty("phone").GetString());

        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone = "+90 532 111 00 02" });
        Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);
        var code = factory.Sms.LastCodeFor("5321110002")!;
        using var login = await Login(client, "0532-111-00-02", code);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task A_new_request_invalidates_the_previous_code()
    {
        var client = factory.CreateClient();
        await factory.RegisterOkAsync("5321110003", AuthTestHelpers.AsCompany);
        var first = await factory.RequestCodeAsync(client, "5321110003");
        var second = await factory.RequestCodeAsync(client, "5321110003");
        if (first == second)
        {
            second = await factory.RequestCodeAsync(client, "5321110003");   // 1/10^6 şansla aynı çıkarsa
        }

        using var old = await Login(client, "5321110003", first);
        Assert.Equal(HttpStatusCode.BadRequest, old.StatusCode);
        Assert.Equal("invalid_otp", (await old.ReadErrorAsync()).Code);

        using var current = await Login(client, "5321110003", factory.Sms.LastCodeFor("5321110003"));
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
    }

    [Fact]
    public async Task Login_returns_token_and_account_and_stores_only_the_token_hash()
    {
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsDriver);
        var (token, account) = await factory.LoginAsync(phone);

        Assert.Matches(@"^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal("driver", account.GetProperty("user").GetProperty("role").GetString());
        Assert.Equal(phone, account.GetProperty("user").GetProperty("phone").GetString());
        var dump = await factory.WithDbAsync(async db => JsonSerializer.Serialize(await db.AuthTokens.AsNoTracking().Select(t => Convert.ToBase64String(t.TokenHash)).ToListAsync()));
        Assert.DoesNotContain(token, dump);

        var user = await factory.WithDbAsync(db => db.Users.AsNoTracking().SingleAsync(u => u.Phone == phone));
        Assert.NotNull(user.LastLoginAt);
    }

    [Fact]
    public async Task Wrong_malformed_and_missing_codes_all_look_the_same_400_invalid_otp()
    {
        var client = factory.CreateClient();
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        var code = await factory.RequestCodeAsync(client, phone);
        var wrong = code == "000000" ? "000001" : "000000";

        foreach (var attempt in new string?[] { wrong, "abc", "12345", "1234567", "", null, " 123456" })
        {
            using var response = await Login(client, phone, attempt);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            var error = await response.ReadErrorAsync();
            Assert.Equal("invalid_otp", error.Code);
        }
    }

    [Fact]
    public async Task A_code_with_no_request_behind_it_is_invalid_for_registered_and_unregistered_numbers_alike()
    {
        var client = factory.CreateClient();
        await factory.SeedUserAsync(phone: "5321110004");

        using var registered = await Login(client, "5321110004", "123456");
        using var unregistered = await Login(client, TestData.NewPhone(), "123456");

        Assert.Equal("invalid_otp", (await registered.ReadErrorAsync()).Code);
        Assert.Equal("invalid_otp", (await unregistered.ReadErrorAsync()).Code);
        Assert.Equal(registered.StatusCode, unregistered.StatusCode);
    }

    [Fact]
    public async Task Five_wrong_attempts_lock_the_code_even_for_the_right_answer()
    {
        var client = factory.CreateClient();
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        var code = await factory.RequestCodeAsync(client, phone);
        var wrong = code == "000000" ? "000001" : "000000";

        for (var i = 0; i < 5; i++)
        {
            using var response = await Login(client, phone, wrong);
            Assert.Equal("invalid_otp", (await response.ReadErrorAsync()).Code);
        }

        using var right = await Login(client, phone, code);
        Assert.Equal(HttpStatusCode.BadRequest, right.StatusCode);
        Assert.Equal("invalid_otp", (await right.ReadErrorAsync()).Code);

        // Yeni kod isteyince yeniden denenebilir.
        var fresh = await factory.RequestCodeAsync(client, phone);
        using var again = await Login(client, phone, fresh);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
    }

    [Fact]
    public async Task Twenty_parallel_guesses_cannot_exceed_the_attempt_limit()
    {
        var client = factory.CreateClient();
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        var code = await factory.RequestCodeAsync(client, phone);
        var wrong = code == "000000" ? "000001" : "000000";

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => Task.Run(async () =>
        {
            using var response = await Login(factory.CreateClient(), phone, wrong);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        })));

        var attempts = await factory.WithDbAsync(db => db.OtpChallenges.Where(c => c.Phone == phone && c.UsedAt == null).Select(c => c.Attempts).SingleAsync());
        Assert.Equal(5, attempts);
    }

    [Fact]
    public async Task An_expired_code_is_rejected()
    {
        var client = factory.CreateClient();
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        var code = await factory.RequestCodeAsync(client, phone);

        factory.Clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
        using var response = await Login(client, phone, code);
        Assert.Equal("invalid_otp", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task A_used_code_cannot_be_used_again()
    {
        var client = factory.CreateClient();
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        var code = await factory.RequestCodeAsync(client, phone);

        using var first = await Login(client, phone, code);
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        using var second = await Login(client, phone, code);
        Assert.Equal(HttpStatusCode.BadRequest, second.StatusCode);
        Assert.Equal("invalid_otp", (await second.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Two_simultaneous_logins_with_one_code_succeed_only_once()
    {
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        var code = await factory.RequestCodeAsync(factory.CreateClient(), phone);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(() => Login(factory.CreateClient(), phone, code))));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(5, responses.Count(r => r.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(1, await factory.WithDbAsync(db => db.AuthTokens.CountAsync(t => t.User!.Phone == phone)) - 1);   // üyelikteki anahtar + bu giriş
    }

    [Fact]
    public async Task Unregistered_number_with_a_right_code_gets_404_not_found_and_the_code_stays_usable_for_registration()
    {
        var client = factory.CreateClient();
        var phone = TestData.NewPhone();
        var code = await factory.RequestCodeAsync(client, phone);

        using var login = await Login(client, phone, code);
        Assert.Equal(HttpStatusCode.NotFound, login.StatusCode);
        Assert.Equal("not_found", (await login.ReadErrorAsync()).Code);

        // README akışı: istemci "hesap yok" sonrası üyelik formuna geçer ve AYNI kodla kaydolur.
        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, code));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
    }

    [Fact]
    public async Task Admin_phone_is_promoted_on_login_with_an_audit_record_that_holds_no_phone()
    {
        var client = factory.CreateClient();
        // Yönetici telefonu önce sıradan kullanıcı olarak yazılır (yetkisiz), girişte yetki verilir.
        var (userId, _) = await factory.SeedUserAsync(phone: "5000000000");

        var (token, account) = await factory.LoginAsync("5000000000", client);

        Assert.Equal("admin", account.GetProperty("user").GetProperty("staffRole").GetString());
        var audits = await factory.WithDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.Action == "admin.assigned" && a.TargetId == userId.ToString()).ToListAsync());
        var audit = Assert.Single(audits);
        Assert.DoesNotContain("5000000000", audit.Detail ?? "");
        Assert.NotEmpty(token);

        // İkinci girişte yeniden kayıt yazılmaz.
        await factory.LoginAsync("5000000000", client);
        Assert.Equal(1, await factory.WithDbAsync(db => db.AuditLogs.CountAsync(a => a.Action == "admin.assigned" && a.TargetId == userId.ToString())));
    }

    [Fact]
    public async Task Phone_formats_are_normalized_in_the_login_body_too()
    {
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsHostess);
        var client = factory.CreateClient();
        var code = await factory.RequestCodeAsync(client, phone);

        using var response = await Login(client, "0" + phone, code);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Fixed_code_and_review_accounts_are_off_unless_configured()
    {
        var phone = TestData.NewPhone();
        await factory.RegisterOkAsync(phone, AuthTestHelpers.AsCompany);
        using var response = await Login(factory.CreateClient(), phone, "123456");
        Assert.Equal("invalid_otp", (await response.ReadErrorAsync()).Code);
    }
}

/// <summary>Sabit kod (yalnızca geliştirme/test) ve inceleme hesapları: SMS yok, gönderim sınırı yok, deneme sınırları var.</summary>
public sealed class FixedCodeApiFactory : ApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["Auth:FixedOtpCode"] = "123456";
        settings["Auth:ReviewAccounts:0:Phone"] = "5559990001";
        settings["Auth:ReviewAccounts:0:Code"] = "654321";
    }
}

public class FixedCodeTests(FixedCodeApiFactory factory) : IClassFixture<FixedCodeApiFactory>
{
    [Fact]
    public async Task Fixed_code_works_for_any_phone_and_no_sms_is_sent()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);
        Assert.DoesNotContain(factory.Sms.Sent, s => s.Phone == phone);

        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, "123456"));
        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SmsSendLogs.CountAsync()));
    }

    [Fact]
    public async Task Review_account_uses_its_own_code_instead_of_the_fixed_one()
    {
        var client = factory.CreateClient();
        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone = "5559990001" });
        Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);

        using var wrong = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody("5559990001", "123456"));
        Assert.Equal("invalid_otp", (await wrong.ReadErrorAsync()).Code);

        using var right = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody("5559990001", "654321"));
        Assert.Equal(HttpStatusCode.OK, right.StatusCode);
        Assert.DoesNotContain(factory.Sms.Sent, s => s.Phone == "5559990001");
    }

    [Fact]
    public async Task A_blocked_account_is_refused_with_403_even_with_the_right_code()
    {
        var phone = TestData.NewPhone();
        await factory.SeedUserAsync(phone: phone, status: UserStatus.Blocked);
        var client = factory.CreateClient();
        var tokensBefore = await factory.WithDbAsync(db => db.AuthTokens.CountAsync(t => t.User!.Phone == phone));
        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);

        using var login = await client.PostJsonAsync("/api/auth/login", new { phone, code = "123456" });
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal("forbidden", (await login.ReadErrorAsync()).Code);
        Assert.Equal(tokensBefore, await factory.WithDbAsync(db => db.AuthTokens.CountAsync(t => t.User!.Phone == phone)));
    }

    [Fact]
    public async Task Fixed_code_does_not_bypass_the_attempt_limit()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        using var firstOtp = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.NoContent, firstOtp.StatusCode);
        using var reg = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody(phone, "123456"));
        Assert.Equal(HttpStatusCode.OK, reg.StatusCode);

        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone });
        for (var i = 0; i < 5; i++)
        {
            using var response = await client.PostJsonAsync("/api/auth/login", new { phone, code = "111111" });
            Assert.Equal("invalid_otp", (await response.ReadErrorAsync()).Code);
        }

        using var right = await client.PostJsonAsync("/api/auth/login", new { phone, code = "123456" });
        Assert.Equal("invalid_otp", (await right.ReadErrorAsync()).Code);
    }
}

public class FixedCodeLockTests(FixedCodeApiFactory factory) : IClassFixture<FixedCodeApiFactory>
{
    [Fact]
    public async Task Ten_wrong_codes_lock_even_a_fixed_code_phone_so_the_shared_code_cannot_be_brute_forced_for_free()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        for (var round = 0; round < 2; round++)
        {
            using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone });
            Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);
            for (var i = 0; i < 5; i++)
            {
                using var wrong = await client.PostJsonAsync("/api/auth/login", new { phone, code = "111111" });
                Assert.Equal(HttpStatusCode.BadRequest, wrong.StatusCode);
            }
        }

        using var locked = await client.PostJsonAsync("/api/auth/login", new { phone, code = "123456" });
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        using var otpWhileLocked = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.TooManyRequests, otpWhileLocked.StatusCode);

        factory.Clock.Advance(TimeSpan.FromMinutes(61));
        using var again = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode);
        using var ok = await client.PostJsonAsync("/api/auth/login", new { phone, code = "123456" });
        Assert.Equal(HttpStatusCode.NotFound, ok.StatusCode);
    }

    [Fact]
    public async Task Fixed_code_requests_are_not_subject_to_sms_send_limits_but_leave_no_sms_trace()
    {
        var phone = TestData.NewPhone();
        var client = factory.CreateClient();
        for (var i = 0; i < 25; i++)
        {
            using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone });
            Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);
        }

        Assert.Equal(0, factory.Sms.Count);
        Assert.Equal(0, await factory.WithDbAsync(db => db.SmsSendLogs.CountAsync()));
    }

    [Fact]
    public async Task Admin_phone_registering_fresh_is_promoted_in_the_registration_response_too()
    {
        var client = factory.CreateClient();
        using var otp = await client.PostJsonAsync("/api/auth/otp", new { phone = "5000000000" });
        Assert.Equal(HttpStatusCode.NoContent, otp.StatusCode);

        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.CompanyBody("5000000000", "123456"));

        Assert.Equal(HttpStatusCode.OK, register.StatusCode);
        var body = await register.ReadElementAsync();
        Assert.Equal("admin", body.GetProperty("account").GetProperty("user").GetProperty("staffRole").GetString());
        using var admin = await factory.CreateClient().WithToken(body.GetProperty("token").GetString()!).GetAsync("/api/admin/sms-usage");
        Assert.Equal(HttpStatusCode.OK, admin.StatusCode);
    }
}
