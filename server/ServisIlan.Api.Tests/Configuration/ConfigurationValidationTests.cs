using System.Net;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Configuration;

/// <summary>
/// Hatalı yapılandırmayla uygulama AÇILMAZ ve hata mesajı neyin yanlış olduğunu söyler (üretimde sessiz
/// yanlış ayar yerine açılış hatası). Her vaka kendi sunucusunu kurar; veritabanına bağlanmadan düşer.
/// </summary>
public class ConfigurationValidationTests
{
    // Üretim için GEÇERLİ taban ayar: veritabanına bağlanmaz (Port=1), migration kapalı.
    private static void ValidProduction(IDictionary<string, string?> s)
    {
        s["ConnectionStrings:Default"] = "Host=localhost;Port=1;Username=app;Password=Zx9-gercek-parola-0451;Database=app;Timeout=2";
        s["Database:MigrateOnStartup"] = "false";
        s["Auth:Secret"] = "Q7m2Xr9Lk4Vb8Nc1Zt6Yh3Wd5Sg0Jf2Pa7Eu4Ro9Ti";
        s["PublicBaseUrl"] = "https://api.example.test";
        s["Admin:Phones:0"] = "5000000000";
        s["Sms:Provider"] = "console";
        s["RateLimit:Enabled"] = "true";   // ApiFactory varsayılanı kapalıdır; üretimde kapatılamaz
    }

    // WebApplicationFactory hatayı sarabilir; asıl doğrulama mesajı iç istisnalardadır.
    private static string AllMessages(Exception exception)
    {
        var parts = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            parts.Add(current.Message);
        }

        return string.Join(" | ", parts);
    }

    private static void AssertStartupFails(string environment, Action<IDictionary<string, string?>> configure, params string[] expectedFragments)
    {
        using var factory = new ConfiguredApiFactory(environment, configure);
        var exception = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var text = AllMessages(exception);
        foreach (var fragment in expectedFragments)
        {
            Assert.True(text.Contains(fragment, StringComparison.Ordinal), $"'{fragment}' bulunamadı. Mesaj: {text}");
        }
    }

    [Fact]
    public async Task A_valid_production_configuration_starts_and_serves_requests_without_touching_the_database()
    {
        using var factory = new ConfiguredApiFactory("Production", ValidProduction);
        var response = await factory.CreateClient().GetAsync("/api/yok");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public void Production_refuses_a_fixed_otp_code() =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["Auth:FixedOtpCode"] = "123456"; }, "Auth:FixedOtpCode");

    [Fact]
    public void Staging_is_treated_like_production_for_the_fixed_otp_code() =>
        AssertStartupFails("Staging", s => { ValidProduction(s); s["Auth:FixedOtpCode"] = "123456"; }, "Auth:FixedOtpCode");

    [Fact]
    public async Task Testing_and_Development_accept_a_fixed_otp_code()
    {
        using var testing = new ConfiguredApiFactory("Testing", s => s["Auth:FixedOtpCode"] = "123456");
        Assert.Equal(HttpStatusCode.NotFound, (await testing.CreateClient().GetAsync("/api/yok")).StatusCode);

        using var development = new ConfiguredApiFactory("Development", s => s["Auth:FixedOtpCode"] = "123456");
        Assert.Equal(HttpStatusCode.NotFound, (await development.CreateClient().GetAsync("/api/yok")).StatusCode);
    }

    [Fact]
    public void Fixed_otp_code_must_be_six_digits_even_when_allowed() =>
        AssertStartupFails("Testing", s => s["Auth:FixedOtpCode"] = "12", "6 haneli");

    [Theory]
    [InlineData("")]
    [InlineData("kisa")]
    [InlineData("0123456789012345678901234567890")]   // 31 karakter: 32'den bir eksik
    public void Production_refuses_an_empty_or_short_secret(string secret) =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["Auth:Secret"] = secret; }, "Auth:Secret");

    [Fact]
    public void Production_refuses_a_development_looking_secret() =>
        AssertStartupFails(
            "Production",
            s => { ValidProduction(s); s["Auth:Secret"] = "dev-only-secret-not-for-production-0123456789"; },
            "dev-");

    [Fact]
    public void Review_accounts_cannot_overlap_the_admin_phones() =>
        AssertStartupFails(
            "Production",
            s =>
            {
                ValidProduction(s);
                s["Auth:ReviewAccounts:0:Phone"] = "0500 000 00 00";
                s["Auth:ReviewAccounts:0:Code"] = "493817";
            },
            "ReviewAccounts");

    [Theory]
    [InlineData("Production", "000000")]
    [InlineData("Production", "123456")]
    [InlineData("Staging", "111111")]
    public void Guessable_review_codes_stop_the_startup_outside_development_and_testing(string environment, string code) =>
        AssertStartupFails(
            environment,
            s => { ValidProduction(s); s["Auth:ReviewAccounts:0:Phone"] = "5000000099"; s["Auth:ReviewAccounts:0:Code"] = code; },
            "tahmin edilmesi kolay");

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Disabled_http_rate_limits_stop_the_startup_outside_development_and_testing(string environment) =>
        AssertStartupFails(environment, s => { ValidProduction(s); s["RateLimit:Enabled"] = "false"; }, "RateLimit:Enabled");

    [Fact]
    public async Task Production_with_the_console_provider_and_no_review_account_logs_an_error_at_startup_but_still_starts()
    {
        // Kasıtlı kullanım (inceleme/prova, CI imaj denemesi) engellenmez; kimsenin giriş yapamayacağı açılışta Error ile görünür.
        using var factory = new ConfiguredApiFactory("Production", ValidProduction);
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/api/yok")).StatusCode);
        Assert.Contains(factory.Logs.Entries, l => l.Level == Microsoft.Extensions.Logging.LogLevel.Error && l.Message.Contains("KİMSE giriş yapamaz"));
    }

    [Fact]
    public async Task Production_with_review_accounts_warns_about_them_at_every_startup_without_writing_the_phone_or_code()
    {
        using var factory = new ConfiguredApiFactory("Production", s =>
        {
            ValidProduction(s);
            s["Auth:ReviewAccounts:0:Phone"] = "5000000099";
            s["Auth:ReviewAccounts:0:Code"] = "493817";
        });
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/api/yok")).StatusCode);

        Assert.Contains(factory.Logs.Entries, l => l.Level == Microsoft.Extensions.Logging.LogLevel.Warning && l.Message.Contains("Auth:ReviewAccounts dolu (1 hesap)"));
        Assert.DoesNotContain(factory.Logs.Entries, l => l.Level == Microsoft.Extensions.Logging.LogLevel.Error && l.Message.Contains("KİMSE giriş yapamaz"));
        var all = string.Join('\n', factory.Logs.Entries.Select(l => l.Message));
        Assert.DoesNotContain("5000000099", all);
        Assert.DoesNotContain("493817", all);
    }

    [Fact]
    public async Task Review_accounts_are_allowed_in_production_when_configured_explicitly()
    {
        using var factory = new ConfiguredApiFactory("Production", s =>
        {
            ValidProduction(s);
            s["Auth:ReviewAccounts:0:Phone"] = "5000000099";
            s["Auth:ReviewAccounts:0:Code"] = "493817";
        });
        Assert.Equal(HttpStatusCode.NotFound, (await factory.CreateClient().GetAsync("/api/yok")).StatusCode);
    }

    [Theory]
    [InlineData("12", "493817", "geçersiz bir telefon")]
    [InlineData("5000000099", "12", "6 haneli")]
    public void Review_account_entries_are_validated(string phone, string code, string message) =>
        AssertStartupFails(
            "Production",
            s => { ValidProduction(s); s["Auth:ReviewAccounts:0:Phone"] = phone; s["Auth:ReviewAccounts:0:Code"] = code; },
            message);

    [Theory]
    [InlineData("Sms:Verimor:Username")]
    [InlineData("Sms:Verimor:Password")]
    [InlineData("Sms:Verimor:SourceAddr")]
    public void Verimor_placeholders_from_the_example_env_file_are_rejected(string key) =>
        AssertStartupFails("Production", s =>
        {
            ValidProduction(s);
            s["Sms:Provider"] = "verimor";
            s["Sms:Verimor:Username"] = "908500000000";
            s["Sms:Verimor:Password"] = "gercek-parola";
            s["Sms:Verimor:SourceAddr"] = "SERVISCILER";
            s[key] = "DEGISTIR";
        }, "DEGISTIR");

    [Theory]
    [InlineData("Auth:OtpMaxAttemptsPerCode", "4")]
    [InlineData("Auth:VerifyFailuresBeforePhoneLock", "9")]
    public void Phone_wide_otp_ceilings_cannot_be_lower_than_the_per_network_limits(string key, string value) =>
        AssertStartupFails("Production", s => { ValidProduction(s); s[key] = value; }, key);

    [Fact]
    public void Verimor_provider_requires_credentials() =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["Sms:Provider"] = "verimor"; }, "Verimor");

    [Fact]
    public void Unknown_sms_provider_is_rejected() =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["Sms:Provider"] = "twilio"; }, "Sms:Provider");

    [Fact]
    public void Invalid_admin_phones_are_rejected_without_echoing_the_number() =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["Admin:Phones:1"] = "123"; }, "Admin:Phones");

    [Fact]
    public void Missing_connection_string_is_rejected() =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["ConnectionStrings:Default"] = ""; }, "ConnectionStrings:Default");

    [Theory]
    [InlineData("dev_only_pw")]      // geliştirme parolası
    [InlineData("kisa-parola")]      // 12 karakterden kısa
    [InlineData("devXXXXXXXXXXXXXXXX")]
    public void Production_refuses_weak_or_development_looking_database_passwords(string password) =>
        AssertStartupFails(
            "Production",
            s => { ValidProduction(s); s["ConnectionStrings:Default"] = $"Host=db;Username=app;Password={password};Database=app"; },
            "parolası zayıf");

    [Fact]
    public void Production_refuses_a_passwordless_connection() =>
        AssertStartupFails(
            "Production",
            s => { ValidProduction(s); s["ConnectionStrings:Default"] = "Host=db;Username=app;Database=app"; },
            "parola");

    [Theory]
    [InlineData("", "PublicBaseUrl")]
    [InlineData("http://api.example.test", "https")]
    [InlineData("not a url", "PublicBaseUrl")]
    public void Public_base_url_must_be_https_in_production(string url, string message) =>
        AssertStartupFails("Production", s => { ValidProduction(s); s["PublicBaseUrl"] = url; }, message);

    [Theory]
    [InlineData("Abuse:Sms:PhonePerHour", "0")]
    [InlineData("Sms:DailyLimit", "-5")]
    [InlineData("Abuse:Http:MaxListLimit", "0")]
    [InlineData("Abuse:Sms:ResendBackoffFactor", "0.5")]
    [InlineData("RateLimit:General:IpPerMinute", "0")]
    public void Nonsensical_limits_are_rejected_at_startup(string key, string value) =>
        AssertStartupFails("Testing", s => s[key] = value, key);

    [Fact]
    public void Daily_phone_limit_cannot_be_below_the_hourly_limit() =>
        AssertStartupFails("Testing", s => { s["Abuse:Sms:PhonePerHour"] = "9"; s["Abuse:Sms:PhonePerDay"] = "3"; }, "PhonePerDay");

    [Fact]
    public void Invalid_proxy_entries_are_rejected() =>
        AssertStartupFails("Testing", s => { s["Proxy:KnownProxies:0"] = "bu-bir-adres-degil"; }, "Proxy:KnownProxies");

    [Fact]
    public void Invalid_upload_size_is_rejected() =>
        AssertStartupFails("Testing", s => s["Uploads:MaxBytes"] = "50", "Uploads:MaxBytes");

    [Fact]
    public async Task Validation_happens_before_migration_so_bad_settings_never_touch_the_database()
    {
        // Geçersiz ayar + migration açık: doğrulama hatası beklenir, veritabanı oluşturulmamış kalmalı.
        using var factory = new ConfiguredApiFactory("Testing", s => { s["Abuse:Sms:PhonePerHour"] = "0"; s["Database:MigrateOnStartup"] = "true"; });
        Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        var tables = await ScalarAsync(factory, "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public'");
        Assert.Equal(0L, tables);
    }

    private static async Task<long> ScalarAsync(ApiFactory factory, string sql)
    {
        await using var connection = new Npgsql.NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
