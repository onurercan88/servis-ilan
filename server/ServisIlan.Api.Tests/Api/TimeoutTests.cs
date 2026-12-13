using System.Net;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>İstek ve veritabanı zaman aşımları (asılı kalan istek kaynak tüketmesin). Süreler testte kısaltılır.</summary>
public class TimeoutTests : IClassFixture<TimeoutTests.ShortTimeoutsFactory>
{
    public sealed class ShortTimeoutsFactory : ApiFactory
    {
        protected override void ConfigureSettings(IDictionary<string, string?> settings)
        {
            base.ConfigureSettings(settings);
            settings["Abuse:Http:RequestTimeoutSeconds"] = "1";
            settings["Abuse:Http:UploadTimeoutSeconds"] = "4";
        }
    }

    private readonly ShortTimeoutsFactory factory;

    public TimeoutTests(ShortTimeoutsFactory factory) => this.factory = factory;

    [Fact]
    public async Task A_request_that_outlives_the_default_timeout_gets_504_with_the_contract_body()
    {
        var response = await factory.CreateClient().GetAsync("/probe/sleep?ms=5000");
        Assert.Equal(HttpStatusCode.GatewayTimeout, response.StatusCode);
        Assert.Equal("timeout", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task A_request_within_the_timeout_is_unaffected()
    {
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/probe/sleep?ms=100")).StatusCode);
    }

    [Fact]
    public async Task The_upload_policy_allows_longer_requests_than_the_default()
    {
        // 1,5 sn: varsayılan (1 sn) aşılır, yükleme politikası (4 sn) aşılmaz.
        Assert.Equal(HttpStatusCode.GatewayTimeout, (await factory.CreateClient().GetAsync("/probe/sleep?ms=1500")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await factory.CreateClient().GetAsync("/probe/sleep-upload?ms=1500")).StatusCode);
    }
}

/// <summary>Veritabanı komut zaman aşımı istek zaman aşımından ÖNCE dolar (istek süresi uzun tutulur): 503.</summary>
public class DatabaseTimeoutTests(DatabaseTimeoutTests.OneSecondDbFactory factory) : IClassFixture<DatabaseTimeoutTests.OneSecondDbFactory>
{
    public sealed class OneSecondDbFactory : ApiFactory
    {
        protected override void ConfigureSettings(IDictionary<string, string?> settings)
        {
            base.ConfigureSettings(settings);
            settings["Abuse:Http:DbCommandTimeoutSeconds"] = "1";
        }
    }

    [Fact]
    public async Task Slow_database_commands_are_cut_off_and_reported_as_503_without_internal_detail()
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var response = await factory.CreateClient().GetAsync("/probe/slow-db");
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(8), $"{watch.Elapsed}");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("service_unavailable", error.Code);
        Assert.DoesNotContain("pg_sleep", error.Message);
    }

    [Fact]
    public async Task Command_timeout_comes_from_configuration()
    {
        var json = await (await factory.CreateClient().GetAsync("/probe/command-timeout")).ReadElementAsync();
        Assert.Equal(1, json.GetProperty("seconds").GetInt32());
    }
}

public class DefaultTimeoutTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Default_database_command_timeout_is_five_seconds()
    {
        var json = await (await factory.CreateClient().GetAsync("/probe/command-timeout")).ReadElementAsync();
        Assert.Equal(5, json.GetProperty("seconds").GetInt32());
    }
}
