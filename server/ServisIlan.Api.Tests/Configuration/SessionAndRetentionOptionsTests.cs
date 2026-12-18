using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Sms;

namespace ServisIlan.Api.Tests.Configuration;

/// <summary>
/// Oturum anahtarı mutlak ömrü (Auth:TokenMaxAgeDays), saklama süreleri (Retention:*), yönetici ekranı telefon maskesi ve
/// kullanıcı kilit anahtarları. Veritabanı GEREKTİRMEZ.
/// </summary>
public class SessionAndRetentionOptionsTests
{
    private static IReadOnlyList<string> AuthErrors(AuthOptions options)
    {
        options.Secret = new string('x', 40);
        var validator = new AuthOptionsValidator(new HostingEnvironment { EnvironmentName = "Testing" }, Options.Create(new AdminOptions()));
        return validator.Validate(null, options).Failures?.ToList() ?? [];
    }

    private static IReadOnlyList<string> RetentionErrors(RetentionOptions options) =>
        new RetentionOptionsValidator().Validate(null, options).Failures?.ToList() ?? [];

    // ---- Auth:TokenMaxAgeDays ----

    [Fact]
    public void The_defaults_are_90_days_sliding_with_a_365_day_absolute_cap()
    {
        var options = new AuthOptions();

        Assert.Equal(90, options.TokenDays);
        Assert.Equal(365, options.TokenMaxAgeDays);
        Assert.Equal(TimeSpan.FromDays(365), options.TokenMaxAge);
        Assert.DoesNotContain(AuthErrors(options), e => e.Contains("TokenMaxAgeDays"));
    }

    [Theory]
    [InlineData(90, 90)]
    [InlineData(90, 365)]
    [InlineData(30, 3650)]
    [InlineData(365, 365)]
    public void A_cap_between_the_sliding_days_and_ten_years_is_accepted(int tokenDays, int maxAgeDays) =>
        Assert.DoesNotContain(AuthErrors(new AuthOptions { TokenDays = tokenDays, TokenMaxAgeDays = maxAgeDays }), e => e.Contains("TokenMaxAgeDays"));

    [Theory]
    [InlineData(90, 89)]
    [InlineData(90, 0)]
    [InlineData(90, -1)]
    [InlineData(1, 0)]
    [InlineData(90, 3651)]
    public void A_cap_below_the_sliding_days_or_above_ten_years_is_refused_with_a_message_naming_the_setting(int tokenDays, int maxAgeDays) =>
        Assert.Contains(AuthErrors(new AuthOptions { TokenDays = tokenDays, TokenMaxAgeDays = maxAgeDays }), e => e.Contains("Auth:TokenMaxAgeDays"));

    // ---- Retention:* ----

    [Fact]
    public void The_retention_defaults_keep_audit_logs_for_a_year_and_blank_orphaned_report_notes_after_90_days()
    {
        var options = new RetentionOptions();

        Assert.Equal(365, options.AuditLogDays);
        Assert.Equal(90, options.ReportNoteDays);
        Assert.Empty(RetentionErrors(options));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(365)]
    [InlineData(3650)]
    public void Audit_log_retention_accepts_zero_or_thirty_to_3650_days(int days) =>
        Assert.Empty(RetentionErrors(new RetentionOptions { AuditLogDays = days }));

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    [InlineData(29)]
    [InlineData(3651)]
    public void Audit_log_retention_outside_that_range_is_refused_with_a_message_naming_the_setting(int days) =>
        Assert.Contains(RetentionErrors(new RetentionOptions { AuditLogDays = days }), e => e.Contains("Retention:AuditLogDays"));

    [Theory]
    [InlineData(0)]
    [InlineData(7)]
    [InlineData(90)]
    [InlineData(3650)]
    public void Report_note_retention_accepts_zero_or_seven_to_3650_days(int days) =>
        Assert.Empty(RetentionErrors(new RetentionOptions { ReportNoteDays = days }));

    [Theory]
    [InlineData(-1)]
    [InlineData(3)]
    [InlineData(6)]
    [InlineData(3651)]
    public void Report_note_retention_outside_that_range_is_refused_with_a_message_naming_the_setting(int days) =>
        Assert.Contains(RetentionErrors(new RetentionOptions { ReportNoteDays = days }), e => e.Contains("Retention:ReportNoteDays"));

    // ---- Yönetici ekranı telefon maskesi ----

    [Theory]
    [InlineData("5321234567", "5** *** ** 67")]
    [InlineData("5059999900", "5** *** ** 00")]
    [InlineData("5551112233", "5** *** ** 33")]
    public void The_display_mask_shows_only_the_first_digit_and_the_last_two_in_3_3_2_2_groups(string phone, string expected) =>
        Assert.Equal(expected, PhoneMask.Display(phone));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("532123456")]
    [InlineData("53212345678")]
    [InlineData("53212345a7")]
    public void The_display_mask_reveals_nothing_when_the_value_is_not_a_ten_digit_number(string? phone)
    {
        var masked = PhoneMask.Display(phone);

        Assert.Equal("*** *** ** **", masked);
        Assert.DoesNotContain(masked, d => char.IsAsciiDigit(d));
    }

    // ---- Kullanıcı kilit anahtarları ----

    [Fact]
    public void The_user_lock_keys_are_the_documented_strings_and_account_delete_takes_all_four_in_a_fixed_order()
    {
        var id = Guid.Parse("11111111-2222-3333-4444-555555555555");
        const string n = "11111111222233334444555555555555";

        Assert.Equal($"listing.write:{n}", UserWriteLocks.Listing(id));
        Assert.Equal($"favorite.write:{n}", UserWriteLocks.Favorite(id));
        Assert.Equal($"savedsearch.write:{n}", UserWriteLocks.SavedSearch(id));
        Assert.Equal($"block.write:{n}", UserWriteLocks.Block(id));
        Assert.Equal(
            [$"listing.write:{n}", $"favorite.write:{n}", $"savedsearch.write:{n}", $"block.write:{n}"],
            UserWriteLocks.DeleteOrder(id));
    }

    [Fact]
    public void Lock_keys_differ_per_user()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();

        Assert.NotEqual(UserWriteLocks.Listing(a), UserWriteLocks.Listing(b));
        Assert.Empty(UserWriteLocks.DeleteOrder(a).Intersect(UserWriteLocks.DeleteOrder(b)));
    }
}
