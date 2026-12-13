using System.Net;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

public class HealthTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    [Fact]
    public async Task Healthz_is_200_and_anonymous_when_the_database_is_reachable()
    {
        var response = await factory.CreateClient().GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("ok", (await response.ReadElementAsync()).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Healthz_is_503_with_contract_body_when_the_database_is_down()
    {
        // Kapalı bir porta bağlanır: anında bağlantı reddi.
        using var broken = new ConfiguredApiFactory("Testing", s =>
        {
            s["ConnectionStrings:Default"] = "Host=localhost;Port=1;Username=x;Password=y;Database=z;Timeout=2";
            s["Database:MigrateOnStartup"] = "false";
        });
        var response = await broken.CreateClient().GetAsync("/healthz");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("service_unavailable", error.Code);
        Assert.DoesNotContain("Port=1", error.Message);
    }
}
