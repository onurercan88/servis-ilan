using System.Net;
using System.Text.Json;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>README "Veri biçimi": camelCase, enum metin, UTC "Z", yalnızca tarih, HH:mm, null açıkça yer alır.</summary>
public class JsonContractTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient client = factory.CreateClient();

    [Fact]
    public async Task Response_uses_camelCase_names_text_enums_and_explicit_nulls()
    {
        var response = await client.GetAsync("/probe/json-out");
        var body = await response.Content.ReadAsStringAsync();
        var json = await response.ReadElementAsync();

        Assert.Equal("driver", json.GetProperty("role").GetString());
        Assert.Equal("2026-12-11T09:00:00Z", json.GetProperty("at").GetString());
        Assert.Equal("2026-12-15", json.GetProperty("day").GetString());
        Assert.Equal("07:00", json.GetProperty("time").GetString());
        // null değerler yanıtta açıkça var.
        Assert.Equal(JsonValueKind.Null, json.GetProperty("nothing").ValueKind);
        Assert.Equal(JsonValueKind.Null, json.GetProperty("salary").ValueKind);
        Assert.Equal(["vehicleWanted", "hostessSeeking"], json.GetProperty("types").EnumerateArray().Select(e => e.GetString()!).ToArray());
        Assert.DoesNotContain("\\u", body);
    }

    [Fact]
    public async Task Request_round_trips_dates_in_the_wire_format()
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/json", """
            {"role":"hostess","at":"2026-12-11T12:00:00+03:00","day":"2026-01-02","time":"22:30","nothing":null,"types":["driverSeeking"],"salary":45000}
            """);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var json = await response.ReadElementAsync();
        // +03:00 ofseti UTC'ye çevrilir.
        Assert.Equal("2026-12-11T09:00:00Z", json.GetProperty("at").GetString());
        Assert.Equal("2026-01-02", json.GetProperty("day").GetString());
        Assert.Equal("22:30", json.GetProperty("time").GetString());
        Assert.Equal(45000, json.GetProperty("salary").GetInt32());
    }

    [Fact]
    public async Task Time_accepts_seconds_like_the_client_parser_but_is_always_written_as_HH_mm()
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/json", """
            {"role":"company","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"06:30:00","types":null}
            """);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("06:30", (await response.ReadElementAsync()).GetProperty("time").GetString());
    }

    [Theory]
    [InlineData("""{"role":1,"at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"07:00"}""", "role")]              // sayı enum
    [InlineData("""{"role":"Driver","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"07:00"}""", "role")]      // PascalCase
    [InlineData("""{"role":"DRIVER","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"07:00"}""", "role")]
    [InlineData("""{"role":"pilot","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"07:00"}""", "role")]       // bilinmeyen ad
    [InlineData("""{"role":"driver","at":"dün","day":"2026-01-02","time":"07:00"}""", "at")]                         // bozuk zaman
    [InlineData("""{"role":"driver","at":"2026-12-11T09:00:00Z","day":"02.01.2026","time":"07:00"}""", "day")]      // yanlış tarih biçimi
    [InlineData("""{"role":"driver","at":"2026-12-11T09:00:00Z","day":"2026-01-02T00:00:00Z","time":"07:00"}""", "day")]
    [InlineData("""{"role":"driver","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"7"}""", "time")]
    [InlineData("""{"role":"driver","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"07:00","types":["driverSeeking","x"]}""", "types")]
    [InlineData("""{"role":"driver","at":"2026-12-11T09:00:00Z","day":"2026-01-02","time":"07:00","salary":"45000"}""", "salary")] // sayı metin
    public async Task Invalid_values_are_rejected_with_400_validation_error_naming_the_field(string json, string field)
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/json", json);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.Contains($"'{field}", error.Message);
    }

    [Fact]
    public async Task Json_nested_deeper_than_the_limit_is_rejected()
    {
        var deep = string.Concat(Enumerable.Repeat("[", 40)) + string.Concat(Enumerable.Repeat("]", 40));
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/validate", deep);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public void Guids_serialize_lowercase_in_D_format()
    {
        var id = Guid.Parse("0195A4B2-1111-7222-8333-444455556666");
        Assert.Equal("\"0195a4b2-1111-7222-8333-444455556666\"", JsonSerializer.Serialize(id, JsonDefaults.Options));
    }

    [Fact]
    public void Dates_are_always_utc_even_for_non_utc_input()
    {
        var local = new DateTimeOffset(2026, 12, 11, 12, 0, 0, TimeSpan.FromHours(3));
        Assert.Equal("\"2026-12-11T09:00:00Z\"", JsonSerializer.Serialize(local, JsonDefaults.Options));
        var withMillis = new DateTimeOffset(2026, 12, 11, 9, 0, 0, 250, TimeSpan.Zero);
        Assert.Equal("\"2026-12-11T09:00:00.25Z\"", JsonSerializer.Serialize(withMillis, JsonDefaults.Options));
    }

    [Fact]
    public void Enum_names_match_the_dart_names_for_tricky_members()
    {
        Assert.Equal("d1", EnumNames<LicenseClass>.ToName(LicenseClass.D1));
        Assert.Equal("underOneYear", EnumNames<Experience>.ToName(Experience.UnderOneYear));
        Assert.Equal("vip", EnumNames<VehicleType>.ToName(VehicleType.Vip));
        Assert.Equal("savedSearchMatch", EnumNames<NotificationType>.ToName(NotificationType.SavedSearchMatch));
    }
}
