using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Tests.Configuration;

/// <summary>
/// Üretimde tahmin edilebilir inceleme (ReviewAccounts) kodu ve kapatılmış HTTP hız sınırı açılışta reddedilir; Development ve
/// Testing gevşek kalır. Veritabanı GEREKTİRMEZ (doğrulayıcılar doğrudan sınanır).
/// </summary>
public class OtpSafetyOptionsTests
{
    private static IReadOnlyList<string> AuthErrors(string environment, string code, string phone = "5000000099")
    {
        var options = new AuthOptions
        {
            Secret = new string('x', 40),
            ReviewAccounts = [new ReviewAccountOptions { Phone = phone, Code = code }],
        };
        var validator = new AuthOptionsValidator(new HostingEnvironment { EnvironmentName = environment }, Options.Create(new AdminOptions()));
        return validator.Validate(null, options).Failures?.ToList() ?? [];
    }

    private static IReadOnlyList<string> RateLimitErrors(string environment, bool enabled) =>
        new RateLimitOptionsValidator(new HostingEnvironment { EnvironmentName = environment })
            .Validate(null, new RateLimitOptions { Enabled = enabled }).Failures?.ToList() ?? [];

    // ---- Zayıf inceleme kodu ----

    [Theory]
    [InlineData("000000")]
    [InlineData("111111")]
    [InlineData("999999")]
    [InlineData("123456")]
    [InlineData("654321")]
    [InlineData("234567")]
    [InlineData("567890")]   // 9'dan 0'a sarar
    [InlineData("098765")]
    [InlineData("121212")]
    [InlineData("424242")]
    [InlineData("123123")]
    [InlineData("907907")]
    public void Guessable_review_codes_are_refused_in_production_and_staging_without_echoing_the_code(string code)
    {
        foreach (var environment in new[] { "Production", "Staging" })
        {
            var errors = AuthErrors(environment, code);
            var error = Assert.Single(errors);
            Assert.Contains("Auth:ReviewAccounts", error);
            Assert.Contains("tahmin", error);
            Assert.DoesNotContain(code, error);
        }
    }

    [Theory]
    [InlineData("493817")]
    [InlineData("207358")]
    [InlineData("135792")]
    [InlineData("100001")]
    [InlineData("812345")]   // yalnızca bir parçası ardışık
    public void Random_looking_review_codes_are_accepted_in_production(string code) =>
        Assert.Empty(AuthErrors("Production", code));

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Guessable_review_codes_stay_allowed_in_development_and_testing(string environment) =>
        Assert.Empty(AuthErrors(environment, "123456"));

    [Fact]
    public void A_code_that_is_not_six_digits_still_gets_the_existing_message_not_the_guessable_one()
    {
        var error = Assert.Single(AuthErrors("Production", "12"));
        Assert.Contains("6 haneli", error);
    }

    [Theory]
    [InlineData("000000", true)]
    [InlineData("121212", true)]
    [InlineData("123123", true)]
    [InlineData("123456", true)]
    [InlineData("987654", true)]
    [InlineData("901234", true)]
    [InlineData("493817", false)]
    [InlineData("123457", false)]
    [InlineData("123321", false)]
    [InlineData("121213", false)]
    public void The_guessable_check_flags_repeats_and_runs_only(string code, bool guessable) =>
        Assert.Equal(guessable, AuthOptionsValidator.IsGuessable(code));

    // ---- RateLimit:Enabled ----

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void Disabling_http_rate_limits_is_refused_in_production_and_staging(string environment)
    {
        var error = Assert.Single(RateLimitErrors(environment, enabled: false));
        Assert.Contains("RateLimit:Enabled", error);
        Assert.Contains("Development ve Testing", error);
    }

    [Theory]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Disabling_http_rate_limits_stays_allowed_for_local_trials_and_the_contract_test(string environment) =>
        Assert.Empty(RateLimitErrors(environment, enabled: false));

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    [InlineData("Development")]
    [InlineData("Testing")]
    public void Enabled_rate_limits_are_valid_everywhere_and_are_the_default(string environment)
    {
        Assert.True(new RateLimitOptions().Enabled);
        Assert.Empty(RateLimitErrors(environment, enabled: true));
    }
}
