using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

/// <summary>Hesap/numara bilgisinin sızmaması, ucuz ret kuralları, gözlemlenebilirlik ve günlüklerde kişisel veri olmaması.</summary>
public class SmsPrivacyTests
{
    private const string BlocklistedPhone = "5321110099";

    private static StrictConfiguredApiFactory Strict(params (string Key, string Value)[] extra) => new(s =>
    {
        s["Sms:CircuitBreaker:MinRequests"] = "1000000";
        foreach (var (key, value) in extra)
        {
            s[key] = value;
        }
    });

    // ---- G: hesap sızıntısı ----

    [Fact]
    public async Task Guessing_codes_does_not_reveal_that_a_number_is_blocklisted()
    {
        using var f = Strict(("Sms:BlockedPhones:0", BlocklistedPhone));

        // İki kod iste, her birine 5 yanlış gir, sonra yeniden kod iste: kilit iki numarada da aynı anda görünmeli.
        async Task<List<HttpStatusCode>> TraceAsync(string phone)
        {
            var client = f.ClientFrom();
            var trace = new List<HttpStatusCode>();
            for (var round = 0; round < 2; round++)
            {
                using var request = await client.OtpAsync(phone);
                trace.Add(request.StatusCode);
                var sent = f.Sms.Sent.LastOrDefault(s => s.Phone == phone).Code;
                var wrong = sent == "000000" ? "111111" : "000000";
                for (var i = 0; i < 5; i++)
                {
                    using var login = await client.PostJsonAsync("/api/auth/login", new { phone, code = wrong });
                    trace.Add(login.StatusCode);
                }

                f.Clock.Advance(TimeSpan.FromSeconds(121));
            }

            using var after = await client.OtpAsync(phone);
            trace.Add(after.StatusCode);
            return trace;
        }

        var ordinary = await TraceAsync(TestData.NewPhone());
        var blocked = await TraceAsync(BlocklistedPhone);

        Assert.Equal(HttpStatusCode.TooManyRequests, ordinary[^1]);
        Assert.Equal(ordinary, blocked);
        Assert.DoesNotContain(f.Sms.Sent, s => s.Phone == BlocklistedPhone);
    }

    [Fact]
    public async Task Registered_unregistered_blocked_and_blocklisted_numbers_cannot_be_told_apart_by_any_response()
    {
        using var f = Strict(("Sms:BlockedPhones:0", "0532 111 00 99"));
        var (_, _) = await f.SeedUserAsync(phone: "5321110091");
        var (_, _) = await f.SeedUserAsync(phone: "5321110092", status: UserStatus.Blocked);
        var phones = new[] { "5321110091", TestData.NewPhone(), "5321110092", BlocklistedPhone };
        var shouldSend = new[] { true, true, false, false };

        // Üç tur: ilk istek, hemen ikinci (bekleme), 61 sn sonra üçüncü (geri çekilmeli bekleme).
        var rounds = new List<List<(HttpStatusCode Status, string Body, int? Retry, string Headers)>>();
        for (var round = 0; round < 3; round++)
        {
            var results = new List<(HttpStatusCode, string, int?, string)>();
            foreach (var phone in phones)
            {
                using var response = await f.ClientFrom().OtpAsync(phone);
                var headers = string.Join(';', response.Headers.Select(h => h.Key).Concat(response.Content.Headers.Select(h => h.Key)).Where(k => k != "Date").Order());
                results.Add((response.StatusCode, await response.Content.ReadAsStringAsync(), response.RetryAfterSeconds(), headers));
            }

            rounds.Add(results);
            if (round == 0)
            {
                // Hemen ikinci istek.
                continue;
            }

            f.Clock.Advance(TimeSpan.FromSeconds(round == 1 ? 61 : 121));
        }

        // Tur 0: dördü de 204. Tur 1: dördü de aynı 429 (60 sn). Tur 2: dördü de 204 (zaman ilerledi).
        Assert.All(rounds[0], r => Assert.Equal(HttpStatusCode.NoContent, r.Status));
        Assert.Single(rounds[0].Select(r => (r.Body, r.Headers)).Distinct());
        Assert.All(rounds[1], r => Assert.Equal(HttpStatusCode.TooManyRequests, r.Status));
        Assert.Single(rounds[1].Select(r => (r.Body, r.Retry, r.Headers)).Distinct());
        Assert.Equal(60, rounds[1][0].Retry);
        Assert.All(rounds[2], r => Assert.Equal(HttpStatusCode.NoContent, r.Status));

        // SMS yalnızca gerçekten gönderilebilir numaralara gitti (2 numara x 2 tur).
        for (var i = 0; i < phones.Length; i++)
        {
            Assert.Equal(shouldSend[i] ? 2 : 0, f.Sms.Sent.Count(s => s.Phone == phones[i]));
        }
    }

    [Fact]
    public async Task Blocked_numbers_still_use_up_the_network_distinct_phone_quota_just_like_any_other_number()
    {
        using var f = Strict();
        var blocked = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var phone = TestData.NewPhone();
            await f.SeedUserAsync(phone: phone, status: UserStatus.Blocked);
            blocked.Add(phone);
        }

        var client = f.ClientFrom();
        foreach (var phone in blocked)
        {
            using var ok = await client.OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            using var ok = await client.OtpAsync(TestData.NewPhone());
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }

        // Beşinci farklı telefondan sonra altıncı (hangi türden olursa olsun) engellenir.
        using var sixth = await client.OtpAsync(TestData.NewPhone());
        await sixth.ExpectRateLimitedAsync();
        Assert.Equal(2, f.Sms.Count);
        Assert.Equal(3, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync(l => l.Result == SmsSendResult.Suppressed)));
    }

    [Fact]
    public async Task Suppressed_requests_do_not_spend_the_global_budget_or_the_conversion_statistics()
    {
        using var f = Strict();
        var phone = TestData.NewPhone();
        await f.SeedUserAsync(phone: phone, status: UserStatus.Blocked);
        var admin = await f.SeedUserAsync(staffRole: StaffRole.Admin);

        using var response = await f.ClientFrom().OtpAsync(phone);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);

        var usage = await f.CreateClient().WithToken(admin.Token).GetFromJsonElementAsync("/api/admin/sms-usage");
        Assert.Equal(0, usage.GetProperty("consumedLastHour").GetInt32());
        Assert.Equal(0, usage.GetProperty("sentLastHour").GetInt32());
        Assert.Equal(300, usage.GetProperty("remainingThisHour").GetInt32());
        Assert.Equal(0, usage.GetProperty("circuitBreaker").GetProperty("sentInWindow").GetInt32());
    }

    [Fact]
    public async Task A_blocked_user_cannot_log_in_but_the_otp_request_for_that_number_looks_normal()
    {
        using var f = Strict();
        var phone = TestData.NewPhone();
        await f.SeedUserAsync(phone: phone, status: UserStatus.Blocked);
        var client = f.ClientFrom();

        using var response = await client.OtpAsync(phone);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Empty(f.Sms.Sent);
        // Kod hiç gönderilmediği için giriş denemesi diğer numaralarla aynı "geçersiz kod" yanıtını alır.
        using var login = await client.PostJsonAsync("/api/auth/login", new { phone, code = "123456" });
        Assert.Equal("invalid_otp", (await login.ReadErrorAsync()).Code);
    }

    // ---- E: ucuz ret ----

    [Fact]
    public async Task Invalid_formats_are_rejected_before_any_counter_or_provider_is_touched()
    {
        using var f = Strict();
        foreach (var phone in new[] { "", "123", "2125550101", "05321110", "abcdefghij", "+1 202 555 0101", "5321110077999" })
        {
            using var response = await f.ClientFrom().OtpAsync(phone);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
        }

        Assert.Empty(f.Sms.Sent);
        Assert.Equal(0, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync()));
        Assert.Equal(0, await f.WithDbAsync(db => db.UsageCounters.CountAsync()));
    }

    [Fact]
    public async Task Allowed_prefixes_strict_mode_refuses_other_ranges_without_spending_anything()
    {
        using var f = Strict(("Sms:AllowedPrefixes:0", "530"), ("Sms:AllowedPrefixes:1", "531"));
        using var refused = await f.ClientFrom().OtpAsync("5321234567");
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal("validation_error", (await refused.ReadErrorAsync()).Code);
        Assert.Equal(0, await f.WithDbAsync(db => db.SmsSendLogs.CountAsync()));

        using var ok1 = await f.ClientFrom().OtpAsync("5301234567");
        using var ok2 = await f.ClientFrom().OtpAsync("+90 531 123 45 67");
        Assert.Equal(HttpStatusCode.NoContent, ok1.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ok2.StatusCode);
        Assert.Equal(2, f.Sms.Count);
    }

    [Fact]
    public async Task All_prefixes_are_allowed_by_default()
    {
        using var f = Strict();
        foreach (var phone in new[] { "5001234567", "5321234567", "5551234567", "5991234567" })
        {
            using var ok = await f.ClientFrom().OtpAsync(phone);
            Assert.Equal(HttpStatusCode.NoContent, ok.StatusCode);
        }
    }

    // ---- H: gözlemlenebilirlik ----

    [Fact]
    public async Task Sms_usage_endpoint_is_admin_only()
    {
        using var f = Strict();
        using var anonymous = await f.CreateClient().GetAsync("/api/admin/sms-usage");
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        foreach (var role in new[] { StaffRole.None, StaffRole.Moderator })
        {
            var (_, token) = await f.SeedUserAsync(staffRole: role);
            using var response = await f.CreateClient().WithToken(token).GetAsync("/api/admin/sms-usage");
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("forbidden", (await response.ReadErrorAsync()).Code);
        }

        var admin = await f.SeedUserAsync(staffRole: StaffRole.Admin);
        using var ok = await f.CreateClient().WithToken(admin.Token).GetAsync("/api/admin/sms-usage");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
    }

    [Fact]
    public async Task Sms_usage_reports_counts_and_remaining_quota_and_contains_no_personal_data()
    {
        using var f = Strict(("Sms:HourlyLimit", "50"), ("Sms:DailyLimit", "400"));
        var ip = AuthTestHelpers.NewIp();
        var phone = TestData.NewPhone();
        var client = f.ClientFrom(ip);
        using var ok1 = await client.OtpAsync(phone);
        using var ok2 = await client.OtpAsync(TestData.NewPhone());
        using var denied = await client.OtpAsync(phone);            // bekleme -> reddedildi
        f.Sms.FailWith = new SmsSendException("hata");
        using var failed = await client.OtpAsync(TestData.NewPhone());
        f.Sms.FailWith = null;
        var admin = await f.SeedUserAsync(staffRole: StaffRole.Admin);

        using var response = await f.CreateClient().WithToken(admin.Token).GetAsync("/api/admin/sms-usage");
        var text = await response.Content.ReadAsStringAsync();
        var usage = JsonDocument.Parse(text).RootElement;

        Assert.Equal(2, usage.GetProperty("sentLastHour").GetInt32());
        Assert.Equal(2, usage.GetProperty("sentToday").GetInt32());
        Assert.Equal(1, usage.GetProperty("failedLastHour").GetInt32());
        Assert.Equal(1, usage.GetProperty("rejectedLastHour").GetInt32());
        Assert.Equal(3, usage.GetProperty("consumedLastHour").GetInt32());
        Assert.Equal(50, usage.GetProperty("hourlyLimit").GetInt32());
        Assert.Equal(47, usage.GetProperty("remainingThisHour").GetInt32());
        Assert.Equal(397, usage.GetProperty("remainingToday").GetInt32());
        var breaker = usage.GetProperty("circuitBreaker");
        Assert.True(breaker.GetProperty("enabled").GetBoolean());
        Assert.False(breaker.GetProperty("open").GetBoolean());
        Assert.Equal(2, breaker.GetProperty("sentInWindow").GetInt32());
        Assert.Equal(0, usage.GetProperty("activeNetworkBlocks").GetInt32());

        // Kişisel veri yok: telefon, özet (hash), ağ adresi, kod.
        Assert.DoesNotMatch(@"5\d{9}", text);
        Assert.DoesNotMatch(@"[0-9a-f]{32,}", text);
        Assert.DoesNotContain(ip, text);
        // Yalnızca sayılar, bayraklar ve zaman damgası: hiçbir metin değeri yok.
        foreach (var property in EnumerateLeaves(usage))
        {
            Assert.True(
                property.Value.ValueKind is JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False || property.Name == "at",
                $"Beklenmeyen değer: {property.Name}");
        }
        foreach (var (sentPhone, code) in f.Sms.Sent)
        {
            Assert.DoesNotContain(sentPhone, text);
            Assert.DoesNotContain(code, text);
        }
    }

    [Fact]
    public async Task Sms_usage_counts_active_network_blocks()
    {
        using var f = Strict();
        var client = f.ClientFrom();
        for (var i = 0; i < 5; i++)
        {
            await client.OtpAsync(TestData.NewPhone());     // 5 farklı telefon; altıncısı ağı engeller
        }

        using var blocked = await client.OtpAsync(TestData.NewPhone());
        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        var admin = await f.SeedUserAsync(staffRole: StaffRole.Admin);

        var usage = await f.CreateClient().WithToken(admin.Token).GetFromJsonElementAsync("/api/admin/sms-usage");

        Assert.Equal(1, usage.GetProperty("activeNetworkBlocks").GetInt32());
        Assert.Equal(1, usage.GetProperty("rejectedLastHour").GetInt32());
        Assert.False(usage.GetProperty("circuitBreaker").GetProperty("open").GetBoolean());
    }

    [Fact]
    public async Task Sms_usage_reflects_an_open_circuit_breaker()
    {
        using var f = Strict(("Sms:CircuitBreaker:MinRequests", "3"));
        for (var i = 0; i < 3; i++)
        {
            await f.ClientFrom().OtpAsync(TestData.NewPhone());
        }

        var admin = await f.SeedUserAsync(staffRole: StaffRole.Admin);
        var usage = await f.CreateClient().WithToken(admin.Token).GetFromJsonElementAsync("/api/admin/sms-usage");

        var breaker = usage.GetProperty("circuitBreaker");
        Assert.True(breaker.GetProperty("open").GetBoolean());
        Assert.Equal(3, breaker.GetProperty("sentInWindow").GetInt32());
        Assert.Equal(0, breaker.GetProperty("verifiedInWindow").GetInt32());
        Assert.Equal(0.0, breaker.GetProperty("successRate").GetDouble());
    }

    [Fact]
    public async Task Usage_summary_is_logged_as_information_with_numbers_only_and_a_warning_when_the_breaker_is_open()
    {
        using var f = Strict(("Sms:CircuitBreaker:MinRequests", "2"));
        var phones = new[] { TestData.NewPhone(), TestData.NewPhone() };
        foreach (var phone in phones)
        {
            await f.ClientFrom().OtpAsync(phone);
        }

        var snapshot = await f.Services.GetRequiredService<SmsUsageLogger>().LogOnceAsync(CancellationToken.None);

        Assert.Equal(2, snapshot.SentLastHour);
        var info = Assert.Single(f.Logs.Entries, l => l.Category.EndsWith(nameof(SmsUsageLogger)) && l.Level == LogLevel.Information);
        Assert.Contains("gönderilen=2", info.Message);
        Assert.Contains("kalan saatlik=298/300", info.Message);
        Assert.Contains(f.Logs.Entries, l => l.Category.EndsWith(nameof(SmsUsageLogger)) && l.Level == LogLevel.Warning && l.Message.Contains("devre kesici AÇIK"));
        foreach (var phone in phones)
        {
            Assert.DoesNotContain(phone, info.Message);
        }
    }

    [Fact]
    public void The_usage_log_interval_is_configurable_and_defaults_to_fifteen_minutes()
    {
        using var f = new StrictAbuseApiFactory();
        var options = f.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServisIlan.Api.Infrastructure.Options.SmsOptions>>().Value;
        Assert.Equal(300, options.HourlyLimit);
        Assert.Equal(2000, options.DailyLimit);
        Assert.Equal(15, new ServisIlan.Api.Infrastructure.Options.SmsOptions().UsageLogIntervalMinutes);
        Assert.Equal(50, options.CircuitBreaker.MinRequests);
        Assert.Equal(0.10, options.CircuitBreaker.MinSuccessRate);
    }

    // ---- Günlüklerde kişisel veri yok ----

    [Fact]
    public async Task Logs_never_contain_full_phone_numbers_codes_or_tokens_across_the_whole_flow()
    {
        using var f = Strict();
        var phone = TestData.NewPhone();
        var client = f.ClientFrom();
        var code = await f.RequestCodeAsync(client, phone);
        using var throttled = await client.OtpAsync(phone);
        using var wrong = await client.PostJsonAsync("/api/auth/login", new { phone, code = code == "000000" ? "000001" : "000000" });
        using var register = await client.PostJsonAsync("/api/auth/register", AuthTestHelpers.DriverBody(phone, code));
        var token = (await register.ReadElementAsync()).GetProperty("token").GetString()!;
        f.Clock.Advance(TimeSpan.FromSeconds(61));
        f.Sms.FailWith = new SmsSendException("sağlayıcı hatası");
        using var failed = await client.OtpAsync(phone);
        f.Sms.FailWith = null;
        using var upload = await client.WithToken(token).UploadAsync(TestImages.Jpeg());
        using var me = await client.GetAsync("/api/users/me");
        using var delete = await client.DeleteAsync("/api/users/me");

        var text = string.Join('\n', f.Logs.Entries.Select(l => l.Message));
        Assert.DoesNotContain(phone, text);
        Assert.DoesNotContain(code, text);
        Assert.DoesNotContain(token, text);
        Assert.DoesNotContain("Mehmet Kaya", text);
        Assert.DoesNotMatch(@"(?<!\*)5\d{9}", text.Replace(phone, ""));
    }

    [Fact]
    public async Task Console_sender_masks_the_phone_and_writes_the_code_only_in_development()
    {
        var sink = new LogCapture();
        var factory = LoggerFactory.Create(b => b.AddProvider(sink));
        var logger = factory.CreateLogger<ConsoleSmsSender>();

        var development = new ConsoleSmsSender(logger, new FakeEnvironment("Development"));
        await development.SendOtpAsync("5321234567", "482913", CancellationToken.None);
        var devLine = Assert.Single(sink.Entries).Message;
        Assert.Contains("******4567", devLine);
        Assert.DoesNotContain("5321234567", devLine);

        sink.Clear();
        var production = new ConsoleSmsSender(logger, new FakeEnvironment("Production"));
        await production.SendOtpAsync("5321234567", "482913", CancellationToken.None);
        var prodLine = Assert.Single(sink.Entries).Message;
        Assert.DoesNotContain("482913", prodLine);
        Assert.DoesNotContain("4567", prodLine);
        Assert.Equal(LogLevel.Warning, sink.Entries[0].Level);
    }

    [Theory]
    [InlineData("5321234567", "******4567")]
    [InlineData("", "****")]
    [InlineData(null, "****")]
    [InlineData("123", "******123")]
    public void Phone_mask_shows_only_the_last_four_digits(string? phone, string expected) =>
        Assert.Equal(expected, PhoneMask.Mask(phone));

    private static IEnumerable<JsonProperty> EnumerateLeaves(JsonElement element)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (property.Value.ValueKind == JsonValueKind.Object)
            {
                foreach (var inner in EnumerateLeaves(property.Value))
                {
                    yield return inner;
                }
            }
            else
            {
                yield return property;
            }
        }
    }

    private sealed class FakeEnvironment(string name) : Microsoft.Extensions.Hosting.IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;

        public string ApplicationName { get; set; } = "test";

        public string ContentRootPath { get; set; } = "";

        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}
