using System.Net;
using System.Text;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>Her hata, durum koduna bakılmaksızın { code, message } biçimindedir ve mesaj Türkçedir.</summary>
public class ErrorContractTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private readonly HttpClient client = factory.CreateClient();

    [Fact]
    public async Task Unknown_route_is_404_not_found()
    {
        var response = await client.GetAsync("/api/yok-boyle-bir-uc");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("not_found", error.Code);
        Assert.Equal("Kayıt bulunamadı.", error.Message);
    }

    [Fact]
    public async Task Empty_body_404_from_a_controller_still_gets_the_contract_body()
    {
        var response = await client.GetAsync("/probe/empty-404");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Missing_token_is_401_unauthorized()
    {
        var response = await client.GetAsync("/probe/secured");
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Bearer", response.Headers.WwwAuthenticate.ToString());
        var error = await response.ReadErrorAsync();
        Assert.Equal("unauthorized", error.Code);
        Assert.Equal("Bu işlem için giriş yapmalısınız.", error.Message);
    }

    [Fact]
    public async Task Insufficient_role_is_403_forbidden()
    {
        var (_, token) = await factory.SeedUserAsync();
        var response = await factory.CreateClient().WithToken(token).GetAsync("/probe/staff");
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("forbidden", error.Code);
        Assert.Equal("Bu işlem için yetkiniz yok.", error.Message);
    }

    [Fact]
    public async Task Validation_failure_is_400_with_first_turkish_message()
    {
        var response = await client.PostJsonAsync("/probe/validate", new { count = 5 });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.Equal("'name' alanı zorunludur.", error.Message);
    }

    [Fact]
    public async Task Validation_messages_for_length_and_range_are_turkish()
    {
        var tooLong = await client.PostJsonAsync("/probe/validate", new { name = "x", @short = "altı-uzun", count = 5 });
        Assert.Equal("'short' alanı en fazla 5 karakter olabilir.", (await tooLong.ReadErrorAsync()).Message);

        var range = await client.PostJsonAsync("/probe/validate", new { name = "x", count = 50 });
        Assert.Equal("'count' alanı 1 ile 10 arasında olmalıdır.", (await range.ReadErrorAsync()).Message);
    }

    [Fact]
    public async Task Malformed_json_is_400_validation_error_without_framework_english()
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/validate", "{ bozuk json");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("validation_error", error.Code);
        Assert.DoesNotContain("JSON", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("could not", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Empty_body_is_400_validation_error()
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/validate", "");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_error", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task ApiException_passes_status_code_and_message_through()
    {
        var response = await client.GetAsync("/probe/api-exception");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal("invalid_state", error.Code);
        Assert.Equal("İlan bu işlem için uygun durumda değil.", error.Message);
    }

    [Fact]
    public async Task Concurrency_conflict_is_409_conflict()
    {
        var response = await client.GetAsync("/probe/concurrency");
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("conflict", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Unhandled_exception_is_500_with_generic_message_and_no_internal_detail()
    {
        var response = await client.GetAsync("/probe/crash");
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("gizli", body);
        Assert.DoesNotContain("postgres", body);
        Assert.DoesNotContain("InvalidOperationException", body);
        Assert.DoesNotContain("   at ", body);
        var error = await response.ReadErrorAsync();
        Assert.Equal("server_error", error.Code);
        Assert.Equal("Sunucuda bir sorun oluştu. Biraz sonra tekrar deneyin.", error.Message);
    }

    [Fact]
    public async Task Wrong_method_is_405_with_contract_body()
    {
        var response = await client.DeleteAsync("/probe/anonymous");
        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
        Assert.Equal("method_not_allowed", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Unsupported_media_type_is_415_with_contract_body()
    {
        var content = new StringContent("name=x", Encoding.UTF8, "application/x-www-form-urlencoded");
        var response = await client.PostAsync("/probe/validate", content);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, response.StatusCode);
        Assert.Equal("unsupported_type", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Oversized_json_body_is_413_too_large()
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/size", "\"" + new string('a', 1024 * 1024) + "\"");
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
        Assert.Equal("too_large", (await response.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Body_just_under_the_json_limit_is_accepted()
    {
        var response = await client.SendRawJsonAsync(HttpMethod.Post, "/probe/size", "\"" + new string('a', 1024 * 1024 - 100) + "\"");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Upload_endpoint_accepts_up_to_the_upload_limit_but_not_more()
    {
        var ok = await client.PostAsync("/probe/upload", new ByteArrayContent(new byte[5 * 1024 * 1024]));
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);

        var tooBig = await client.PostAsync("/probe/upload", new ByteArrayContent(new byte[5 * 1024 * 1024 + 70 * 1024]));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, tooBig.StatusCode);
        Assert.Equal("too_large", (await tooBig.ReadErrorAsync()).Code);
    }

    [Fact]
    public void Default_messages_cover_every_error_status_in_turkish()
    {
        foreach (var status in new[] { 400, 401, 403, 404, 405, 408, 409, 413, 415, 429, 500, 503, 504 })
        {
            var error = ErrorDefaults.For(status);
            Assert.False(string.IsNullOrWhiteSpace(error.Code));
            Assert.Matches("[ığüşöçİ.]", error.Message);
        }
    }
}
