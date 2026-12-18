using System.Net;
using System.Text;
using Microsoft.Extensions.Logging;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>
/// Anonim istemcinin 500 üretemeyeceği girdiler: JSON gövde kodlaması, U+0000 (NUL), NFC sonrası taşan ad ve hata işleyicisinin
/// günlük davranışı. <see cref="OfflineApiFactory"/> veritabanına hiç bağlanmaz: istek veritabanına inseydi bağlantı hatasıyla kırılırdı.
/// </summary>
public class InputRobustnessTests(OfflineApiFactory factory) : IClassFixture<OfflineApiFactory>
{
    private readonly HttpClient client = factory.CreateClient();

    private static HttpRequestMessage Raw(HttpMethod method, string url, byte[] body, string contentType)
    {
        var content = new ByteArrayContent(body);
        content.Headers.TryAddWithoutValidation("Content-Type", contentType);
        return new HttpRequestMessage(method, url) { Content = content };
    }

    private static readonly byte[] ValidBody = Encoding.UTF8.GetBytes("""{"name":"x","count":1}""");

    // Gövdeler: tek bayt, tek sayıda bayt, UTF-16 olarak geçersiz (yalnız yüksek/düşük vekil), geçerli JSON + tek fazla bayt.
    private static byte[] Body(int index) => index switch
    {
        0 => [0x7B],
        1 => [0x7B, 0x22, 0x61],
        2 => [0x00, 0xD8],
        3 => [0x00, 0xDC],
        _ => [.. ValidBody, 0x00],
    };

    // ---- Kodlama (INP-03) ----

    [Theory]
    [InlineData("application/json; charset=utf-16")]
    [InlineData("application/json; charset=UTF-16")]
    [InlineData("application/json; charset=\"utf-16\"")]
    [InlineData("application/json; charset=utf-16le")]
    [InlineData("application/json; charset=utf-16be")]
    [InlineData("application/json; charset=utf-32")]
    [InlineData("application/json; charset=iso-8859-1")]
    [InlineData("application/json; charset=foo")]
    [InlineData("text/json; charset=utf-16")]
    [InlineData("application/vnd.api+json; charset=utf-16")]
    public async Task A_json_body_in_another_charset_is_415_never_500(string contentType)
    {
        factory.Logs.Clear();
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            using var response = await client.SendAsync(Raw(HttpMethod.Post, "/probe/validate", Body(index), contentType));
            Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
            Assert.Equal("unsupported_type", (await response.ReadErrorAsync()).Code);
        }

        Assert.DoesNotContain(factory.Logs.Entries, e => e.Level >= LogLevel.Error);
    }

    [Theory]
    [InlineData("application/json; charset=")]
    [InlineData("application/json;charset=")]
    [InlineData("application/json; charset")]
    [InlineData("text/json; charset=")]
    [InlineData("application/vnd.api+json; charset=")]
    public async Task An_empty_or_malformed_charset_is_a_client_error_never_500(string contentType)
    {
        factory.Logs.Clear();
        foreach (var index in new[] { 0, 1, 2, 3, 4 })
        {
            using var response = await client.SendAsync(Raw(HttpMethod.Post, "/probe/validate", Body(index), contentType));
            Assert.True(
                response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnsupportedMediaType,
                $"{contentType} / gövde {index}: {(int)response.StatusCode}");
            Assert.False(string.IsNullOrEmpty((await response.ReadErrorAsync()).Code));
        }

        Assert.DoesNotContain(factory.Logs.Entries, e => e.Level >= LogLevel.Error);
    }

    [Theory]
    [InlineData("application/json")]
    [InlineData("application/json; charset=utf-8")]
    [InlineData("application/json; charset=UTF-8")]
    [InlineData("application/json; charset=\"utf-8\"")]
    [InlineData("text/json; charset=utf-8")]
    [InlineData("application/vnd.api+json; charset=utf-8")]
    public async Task A_utf8_json_body_is_still_read(string contentType)
    {
        using var response = await client.SendAsync(Raw(HttpMethod.Post, "/probe/validate", ValidBody, contentType));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Invalid_utf8_bytes_in_a_json_body_are_400()
    {
        using var response = await client.SendAsync(Raw(HttpMethod.Post, "/probe/validate", [0x7B, 0x22, 0xFF, 0xFE, 0x22, 0x7D], "application/json; charset=utf-8"));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
    }

    // ---- NUL (INP-05) ----

    [Theory]
    [InlineData("""{"name":"a\u0000b","count":1}""")]
    [InlineData("""{"name":"x","short":"\u0000","count":1}""")]
    [InlineData("""{"name":"\u0000","count":1}""")]
    public async Task A_nul_character_in_a_json_string_is_400(string json)
    {
        using var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/validate", json);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.Contains(NoNulStringConverter.Message, error.Message);
    }

    [Theory]
    [InlineData("/api/search/listings?q=%00x")]
    [InlineData("/api/search/listings?q=x%00")]
    [InlineData("/api/search/listings?q=%00")]
    [InlineData("/api/search/listings?province=%00")]
    [InlineData("/api/search/listings?province=Ankara%00")]
    [InlineData("/api/search/listings?province=Ankara&district=%00")]
    [InlineData("/api/search/listings?province=Ankara&district=%C3%87ankaya&district=a%00")]
    [InlineData("/api/listings?province=%00")]
    [InlineData("/api/listings?province=Istanbul%00")]
    [InlineData("/api/admin/users?query=a%00")]
    [InlineData("/api/admin/users?query=a%00b")]
    [InlineData("/api/search/listings?%00=1")]
    [InlineData("/probe/anonymous?x=%00")]
    public async Task A_nul_character_in_the_query_string_is_400_before_anything_else_runs(string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.Equal(ValidationResponses.InvalidCharacters, error.Message);
    }

    [Theory]
    [InlineData("/probe/anonymous?x=abc")]
    [InlineData("/probe/anonymous?x=%2500")]       // "%00" METNİ (NUL değil)
    [InlineData("/probe/anonymous?x=%C3%87%C5%9F")]
    [InlineData("/probe/anonymous")]
    public async Task Other_query_strings_are_untouched(string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    // ---- NFC sonrası uzunluk (INP-06) ----

    [Fact]
    public async Task Registration_with_a_name_that_outgrows_the_column_when_normalised_is_400_before_any_code_is_checked()
    {
        using var response = await client.PostJsonAsync("/api/auth/register", new
        {
            role = "driver",
            fullName = new string('\u0958', 80),
            phone = "5321234567",
            province = "Ankara",
            district = "Çankaya",
            code = "123456",
        });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.Equal("Ad soyad en fazla 80 karakter olabilir.", error.Message);
    }

    // ---- Hata işleyicisi: durum kodu ve günlük (INP-05 c, günlük hacmi) ----

    private IReadOnlyList<CapturedLog> LoggedProblems() => factory.Logs.Entries.Where(e => e.Level >= LogLevel.Warning).ToList();

    [Theory]
    [InlineData("pg-error", "22021")]
    [InlineData("pg-error", "22001")]
    [InlineData("pg-error", "22P05")]
    [InlineData("db-update-error", "22021")]
    [InlineData("db-update-error", "22001")]
    [InlineData("db-update-error", "22P05")]
    public async Task A_postgres_error_caused_by_the_clients_value_is_400_with_one_short_warning_and_no_stack(string path, string state)
    {
        factory.Logs.Clear();
        using var response = await client.GetAsync($"/probe/{path}?state={state}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.Equal(ValidationResponses.InvalidInput, error.Message);

        var problem = Assert.Single(LoggedProblems());
        Assert.Equal(LogLevel.Warning, problem.Level);
        Assert.EndsWith(nameof(ExceptionHandlingMiddleware), problem.Category);
        Assert.Contains(state, problem.Message);
        Assert.DoesNotContain("   at ", problem.Message);
        Assert.DoesNotContain("Exception", problem.Message);
        // PostgreSQL'in iletisi (geçersiz bayt dizisinde onaltılık baytlar içerebilir) günlüğe YAZILMAZ; yalnızca SqlState ve yol.
        Assert.DoesNotContain("hatalı değer", problem.Message);
        Assert.True(problem.Message.Length < 300, problem.Message);
    }

    [Fact]
    public async Task A_decoder_failure_is_400_with_one_short_warning_and_no_stack()
    {
        factory.Logs.Clear();
        using var response = await client.GetAsync("/probe/decoder-error");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ValidationResponses.UnreadableBody, (await response.ReadErrorAsync()).Message);
        var problem = Assert.Single(LoggedProblems());
        Assert.Equal(LogLevel.Warning, problem.Level);
        Assert.DoesNotContain("   at ", problem.Message);
    }

    [Theory]
    [InlineData("pg-error", "42P01")]          // tablo yok: sunucu hatası
    [InlineData("pg-error", "23514")]          // denetim kısıtı ihlali: sunucunun kendi hatası (40001/40P01 artık 503: PoolPressureOfflineTests)
    [InlineData("db-update-error", "23502")]   // boş olamaz: sunucunun kendi hatası
    public async Task Any_other_database_error_is_still_a_500_with_one_error_record_that_keeps_the_stack(string path, string state)
    {
        factory.Logs.Clear();
        using var response = await client.GetAsync($"/probe/{path}?state={state}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("server_error", (await response.ReadErrorAsync()).Code);

        var problem = Assert.Single(LoggedProblems());
        Assert.Equal(LogLevel.Error, problem.Level);
        Assert.Contains("Exception", problem.Message);
        Assert.Contains(state, problem.Message);
    }

    [Fact]
    public async Task An_unhandled_exception_writes_a_single_error_record_with_the_stack()
    {
        factory.Logs.Clear();
        using var response = await client.GetAsync("/probe/crash");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var problem = Assert.Single(LoggedProblems());
        Assert.Equal(LogLevel.Error, problem.Level);
        Assert.Contains("InvalidOperationException", problem.Message);
        Assert.Contains("   at ", problem.Message);
    }

    [Fact]
    public async Task A_database_failure_is_one_error_record_not_three_because_ef_core_does_not_log_it_again()
    {
        // Bağlantı kapalı porta gider (OfflineApiFactory): EF Core'un ConnectionError kaydı Error ile yazılırsa ikinci bir kayıt görünürdü.
        factory.Logs.Clear();
        using var response = await client.GetAsync("/probe/db-broken-sql");

        // Kapalı porta bağlanma bu ortamda zaman aşımı (503) ya da bağlantı reddi (500) olabilir: ikisi de sunucu hatasıdır.
        Assert.True(response.StatusCode is HttpStatusCode.InternalServerError or HttpStatusCode.ServiceUnavailable, response.StatusCode.ToString());
        var problem = Assert.Single(LoggedProblems());
        Assert.Equal(LogLevel.Error, problem.Level);
        Assert.EndsWith(nameof(ExceptionHandlingMiddleware), problem.Category);
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Category.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) && e.Level >= LogLevel.Warning);
    }

    [Fact]
    public async Task The_existing_conflict_mappings_are_unchanged_and_write_no_log()
    {
        factory.Logs.Clear();
        using var unique = await client.GetAsync("/probe/db-update-error?state=23505");
        Assert.Equal(HttpStatusCode.Conflict, unique.StatusCode);
        using var concurrency = await client.GetAsync("/probe/concurrency");
        Assert.Equal(HttpStatusCode.Conflict, concurrency.StatusCode);
        Assert.Empty(LoggedProblems());
    }
}
