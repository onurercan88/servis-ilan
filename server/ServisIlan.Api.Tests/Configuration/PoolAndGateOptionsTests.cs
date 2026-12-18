using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Configuration;

/// <summary>
/// Havuz boyutu (Database:MaxPoolSize), OTP kapısı (Abuse:Sms:MaxConcurrentChecks) ve görsel sunma sınırı (RateLimit:Media)
/// ayarlarının doğrulaması ve bağlantı metnine uygulanışı. Veritabanı GEREKTİRMEZ.
/// </summary>
public class PoolAndGateOptionsTests
{
    private const string Plain = "Host=db;Database=servis;Username=app;Password=Zx9-gercek-parola-0451";

    private static DatabaseOptions Database(string connection, int? maxPoolSize = null)
    {
        var options = new DatabaseOptions { ConnectionString = connection };
        if (maxPoolSize is { } size)
        {
            options.MaxPoolSize = size;
        }

        return options;
    }

    private static int PoolOf(string connectionString) => new NpgsqlConnectionStringBuilder(connectionString).MaxPoolSize;

    // ---- Bağlantı metni ----

    [Fact]
    public void The_default_pool_is_40_not_the_npgsql_default_of_100()
    {
        Assert.Equal(40, new DatabaseOptions().MaxPoolSize);
        Assert.Equal(40, PoolOf(Database(Plain).BuildConnectionString()));
    }

    [Fact]
    public void The_setting_is_applied_when_the_connection_string_does_not_name_a_pool_size() =>
        Assert.Equal(25, PoolOf(Database(Plain, 25).BuildConnectionString()));

    [Theory]
    [InlineData("Maximum Pool Size=7", 7)]
    [InlineData("MaxPoolSize=12", 12)]
    [InlineData("maximum pool size=100", 100)]   // açıkça 100 yazılmışsa varsayılanla çakışsa bile korunur
    [InlineData("Maximum Pool Size=5", 5)]
    public void An_explicit_pool_size_in_the_connection_string_wins_over_the_setting(string fragment, int expected) =>
        Assert.Equal(expected, PoolOf(Database($"{Plain};{fragment}", 33).BuildConnectionString()));

    [Fact]
    public void The_rest_of_the_connection_string_is_untouched()
    {
        var built = new NpgsqlConnectionStringBuilder(Database($"{Plain};Timeout=3;Command Timeout=9;Port=5433").BuildConnectionString());
        Assert.Equal("db", built.Host);
        Assert.Equal(5433, built.Port);
        Assert.Equal("servis", built.Database);
        Assert.Equal("app", built.Username);
        Assert.Equal("Zx9-gercek-parola-0451", built.Password);
        Assert.Equal(3, built.Timeout);
        Assert.Equal(9, built.CommandTimeout);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("bu bir bağlantı metni değil")]
    public void An_empty_or_unparsable_connection_string_is_returned_as_is_and_left_to_the_validator(string connection) =>
        Assert.Equal(connection, Database(connection).BuildConnectionString());

    [Fact]
    public async Task The_running_application_opens_its_connections_with_the_configured_pool_size()
    {
        // Gerçek açılış hattı: ConnectionStrings:Default'ta havuz yok, Database:MaxPoolSize 17. Bağlantı kurulmaz (adres kapalı port).
        using var root = new OfflineApiFactory();
        using var offline = root.WithWebHostBuilder(builder => builder.UseSetting("Database:MaxPoolSize", "17"));
        await using var db = await offline.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

        Assert.Equal(17, PoolOf(db.Database.GetConnectionString()!));
    }

    [Fact]
    public async Task The_running_application_defaults_to_40_when_nothing_is_configured()
    {
        using var offline = new OfflineApiFactory();
        await using var db = await offline.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContextAsync();

        Assert.Equal(40, PoolOf(db.Database.GetConnectionString()!));
    }

    // ---- Doğrulama ----

    private static IReadOnlyList<string> DatabaseErrors(DatabaseOptions options, string environment = "Testing")
    {
        var result = new DatabaseOptionsValidator(new HostingEnvironment { EnvironmentName = environment }).Validate(null, options);
        return result.Failures?.ToList() ?? [];
    }

    [Theory]
    [InlineData(5)]
    [InlineData(40)]
    [InlineData(500)]
    public void A_pool_size_in_range_is_accepted(int size) =>
        Assert.DoesNotContain(DatabaseErrors(Database(Plain, size)), e => e.Contains("Database:MaxPoolSize"));

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(501)]
    [InlineData(int.MaxValue)]
    public void A_pool_size_out_of_range_is_refused_with_a_message_naming_the_setting(int size) =>
        Assert.Contains(DatabaseErrors(Database(Plain, size)), e => e.Contains("Database:MaxPoolSize"));

    [Fact]
    public void The_OTP_gate_needs_at_least_one_slot()
    {
        var validator = new AbuseOptionsValidator();
        Assert.True(validator.Validate(null, new AbuseOptions()).Succeeded);

        foreach (var bad in new[] { 0, -3 })
        {
            var options = new AbuseOptions { Sms = { MaxConcurrentChecks = bad } };
            var result = validator.Validate(null, options);
            Assert.True(result.Failed);
            Assert.Contains(result.Failures!, e => e.Contains("Abuse:Sms:MaxConcurrentChecks"));
        }

        Assert.Equal(8, new AbuseOptions().Sms.MaxConcurrentChecks);
    }

    [Theory]
    [InlineData(65)]
    [InlineData(500)]
    [InlineData(268_435_456)]   // x 8 (kuyruk uzunluğu) int'i taşırdı
    [InlineData(int.MaxValue)]
    public void The_OTP_gate_is_capped_so_a_huge_value_cannot_switch_the_pool_protection_off(int tooMany)
    {
        var result = new AbuseOptionsValidator().Validate(null, new AbuseOptions { Sms = { MaxConcurrentChecks = tooMany } });

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, e => e.Contains("Abuse:Sms:MaxConcurrentChecks") && e.Contains("64"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(8)]
    [InlineData(64)]
    public void The_OTP_gate_accepts_every_value_from_one_up_to_the_cap(int slots) =>
        Assert.True(new AbuseOptionsValidator().Validate(null, new AbuseOptions { Sms = { MaxConcurrentChecks = slots } }).Succeeded);

    [Fact]
    public void The_media_limit_defaults_to_600_a_minute_and_must_be_positive()
    {
        var validator = new RateLimitOptionsValidator(new HostingEnvironment { EnvironmentName = "Testing" });
        Assert.Equal(600, new RateLimitOptions().Media.IpPerMinute);
        Assert.True(validator.Validate(null, new RateLimitOptions()).Succeeded);

        var result = validator.Validate(null, new RateLimitOptions { Media = { IpPerMinute = 0 } });
        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, e => e.Contains("RateLimit:Media:IpPerMinute"));
    }

    [Fact]
    public void The_media_limit_is_more_generous_than_the_general_and_browse_limits()
    {
        var defaults = new RateLimitOptions();
        Assert.True(defaults.Media.IpPerMinute > defaults.General.IpPerMinute);
        Assert.True(defaults.Media.IpPerMinute > defaults.Browse.IpPerMinute);
    }
}
