using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Tests.Infrastructure;

public static class HttpExtensions
{
    /// <summary>İstemciye oturum anahtarını (Authorization: Bearer) koyar; aynı istemciyi döndürür.</summary>
    public static HttpClient WithToken(this HttpClient client, string token)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    public static Task<HttpResponseMessage> PostJsonAsync(this HttpClient client, string url, object? body) =>
        client.PostAsJsonAsync(url, body, JsonDefaults.Options);

    public static Task<HttpResponseMessage> PutJsonAsync(this HttpClient client, string url, object? body) =>
        client.PutAsJsonAsync(url, body, JsonDefaults.Options);

    /// <summary>İstemcinin gönderdiği haliyle HAM JSON metni yollar (sayı enum, PascalCase gibi hatalı gövdeler için).</summary>
    public static Task<HttpResponseMessage> SendRawJsonAsync(this HttpClient client, HttpMethod method, string url, string json) =>
        client.SendAsync(new HttpRequestMessage(method, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") });

    public static async Task<T> GetJsonAsync<T>(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<T>(JsonDefaults.Options))!;
    }

    public static async Task<T> ReadJsonAsync<T>(this HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<T>(JsonDefaults.Options))!;

    /// <summary>Yanıt gövdesini JsonElement olarak okur (alan adlarını/null'ları denetlemek için).</summary>
    public static async Task<JsonElement> ReadElementAsync(this HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    /// <summary>Hata gövdesini okur ve biçimini doğrular: yalnızca "code" ve "message" alanları.</summary>
    public static async Task<ApiError> ReadErrorAsync(this HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(text);
        var names = document.RootElement.EnumerateObject().Select(p => p.Name).Order().ToArray();
        Assert.Equal(["code", "message"], names);
        Assert.StartsWith("application/json", response.Content.Headers.ContentType?.MediaType ?? "");
        return new ApiError(
            document.RootElement.GetProperty("code").GetString()!,
            document.RootElement.GetProperty("message").GetString()!);
    }
}
