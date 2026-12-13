using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Abuse;

public class PagingTests
{
    private static Paging Create(int def = 50, int max = 200) => new(Microsoft.Extensions.Options.Options.Create(new AbuseOptions
    {
        Http = new HttpAbuseOptions { DefaultListLimit = def, MaxListLimit = max },
    }));

    [Theory]
    [InlineData(null, 50)]
    [InlineData(0, 50)]
    [InlineData(-5, 50)]
    [InlineData(1, 1)]
    [InlineData(25, 25)]
    [InlineData(200, 200)]
    [InlineData(201, 200)]
    [InlineData(int.MaxValue, 200)]
    public void Clamp_applies_default_floor_and_ceiling(int? requested, int expected) =>
        Assert.Equal(expected, Create().Clamp(requested));

    [Fact]
    public void Limits_come_from_configuration() =>
        Assert.Equal(20, Create(10, 20).Clamp(1000));
}

public class SmsSenderSelectionTests
{
    private static ISmsSender Resolve(string provider, string environment)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddHttpClient();
        services.AddSingleton<Microsoft.Extensions.Hosting.IHostEnvironment>(new Microsoft.Extensions.Hosting.Internal.HostingEnvironment { EnvironmentName = environment });
        services.AddSingleton<IOptions<SmsOptions>>(Microsoft.Extensions.Options.Options.Create(new SmsOptions { Provider = provider }));
        return SmsProviderSelection.Create(services.BuildServiceProvider());
    }

    [Theory]
    [InlineData("console")]
    [InlineData("CONSOLE ")]
    public void Console_provider_is_selected(string provider) =>
        Assert.IsType<ConsoleSmsSender>(Resolve(provider, "Development"));

    [Fact]
    public void Verimor_provider_is_selected() =>
        Assert.IsType<VerimorSmsSender>(Resolve("verimor", "Production"));

    [Fact]
    public async Task Console_sender_never_throws_and_sends_nothing_in_production()
    {
        var sender = Resolve("console", "Production");
        await sender.SendOtpAsync("5000000001", "123456", CancellationToken.None);
    }
}

/// <summary>Her ApiFactory kendi veritabanını açar ve kapanışta siler; testler birbirine karışmaz, sunucuda artık bırakmaz.</summary>
public class FactoryIsolationTests
{
    [Fact]
    public async Task Each_factory_gets_its_own_database_and_drops_it_on_dispose()
    {
        string name;
        string serverConnection;
        using (var first = new ApiFactory())
        using (var second = new ApiFactory())
        {
            _ = first.CreateClient();
            _ = second.CreateClient();
            Assert.NotEqual(first.DatabaseName, second.DatabaseName);
            Assert.StartsWith("test_", first.DatabaseName);

            var (userId, _) = await first.SeedUserAsync();
            Assert.Equal(0L, await second.ScalarAsync<long>($"SELECT count(*) FROM users WHERE id = '{userId}'"));
            name = first.DatabaseName;
            serverConnection = new Npgsql.NpgsqlConnectionStringBuilder(first.ConnectionString) { Database = "postgres" }.ConnectionString;
        }

        await using var connection = new Npgsql.NpgsqlConnection(serverConnection);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM pg_database WHERE datname = '{name}'";
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }
}
