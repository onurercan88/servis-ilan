using System.Net;
using System.Text.Json;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Text;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Auth;

public static class AuthTestHelpers
{
    private static int ipCounter;

    /// <summary>Her çağrıda benzersiz bir istemci adresi (ağ sayaçları testler arasında karışmasın).</summary>
    public static string NewIp()
    {
        var n = Interlocked.Increment(ref ipCounter);
        return $"100.64.{(n / 250) % 250}.{(n % 250) + 1}";
    }

    /// <summary>Güvenilen vekil (loopback) arkasından gelmiş gibi, verilen istemci adresiyle bir istemci.</summary>
    public static HttpClient ClientFrom(this ApiFactory factory, string? ip = null)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip ?? NewIp());
        return client;
    }

    /// <summary>GET isteği atar, 200 bekler ve gövdeyi JsonElement olarak döndürür.</summary>
    public static async Task<JsonElement> GetFromJsonElementAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadElementAsync();
    }

    public static Task<HttpResponseMessage> OtpAsync(this HttpClient client, string phone) =>
        client.PostJsonAsync("/api/auth/otp", new { phone });

    /// <summary>Retry-After başlığı (saniye); yoksa null.</summary>
    public static int? RetryAfterSeconds(this HttpResponseMessage response) =>
        response.Headers.RetryAfter?.Delta is { } delta ? (int)Math.Ceiling(delta.TotalSeconds) : null;

    /// <summary>429 rate_limited bekler; bekleme süresini (saniye) ve iletiyi döndürür.</summary>
    public static async Task<(int RetryAfter, string Message)> ExpectRateLimitedAsync(this HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal(ErrorCodes.RateLimited, error.Code);
        var retry = response.RetryAfterSeconds();
        Assert.NotNull(retry);
        return (retry.Value, error.Message);
    }

    /// <summary>503 sms_unavailable bekler (Türkçe ileti).</summary>
    public static async Task ExpectSmsUnavailableAsync(this HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var error = await response.ReadErrorAsync();
        Assert.Equal(ErrorCodes.SmsUnavailable, error.Code);
        Assert.Contains("gönderilemiyor", error.Message);
    }

    /// <summary>Kod ister (204 beklenir) ve FakeSmsSender'dan gönderilen son kodu döndürür.</summary>
    public static async Task<string> RequestCodeAsync(this ApiFactory factory, HttpClient client, string phone)
    {
        using var response = await client.PostJsonAsync("/api/auth/otp", new { phone });
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var normalized = PhoneNumber.Normalize(phone)!;
        return factory.Sms.LastCodeFor(normalized) ?? throw new InvalidOperationException("SMS gönderilmedi.");
    }

    public static readonly Func<string, string, object> AsCompany = (phone, code) => CompanyBody(phone, code);
    public static readonly Func<string, string, object> AsDriver = (phone, code) => DriverBody(phone, code);
    public static readonly Func<string, string, object> AsHostess = (phone, code) => HostessBody(phone, code);

    public static object CompanyBody(string phone, string code, string? imageUrl = null, string companyName = "Yılmaz Turizm", string fullName = "Ahmet Yılmaz") => new
    {
        role = UserRole.Company,
        fullName,
        phone,
        province = "İstanbul",
        district = "Kadıköy",
        companyName,
        imageUrl,
        driver = (object?)null,
        hostess = (object?)null,
        code,
    };

    public static object DriverBody(string phone, string code, bool withVehicle = true, string? imageUrl = null) => new
    {
        role = UserRole.Driver,
        fullName = "Mehmet Kaya",
        phone,
        province = "Ankara",
        district = "Çankaya",
        companyName = (string?)null,
        imageUrl,
        driver = new
        {
            vehicle = withVehicle ? new { type = VehicleType.Minibus, capacity = 16, modelYear = 2020 } : null,
            licenseClasses = new[] { LicenseClass.B, LicenseClass.D },
            hasSrc = true,
            hasPsychotechnic = false,
            experience = Experience.OneToThree,
        },
        hostess = (object?)null,
        code,
    };

    public static object HostessBody(string phone, string code, string? imageUrl = null) => new
    {
        role = UserRole.Hostess,
        fullName = "Elif Demir",
        phone,
        province = "İzmir",
        district = "Karşıyaka",
        companyName = (string?)null,
        imageUrl,
        driver = (object?)null,
        hostess = new
        {
            preferredArea = new { province = "İzmir", districts = new[] { "Karşıyaka", "Bornova" } },
            experience = Experience.UnderOneYear,
            startTime = "07:00",
            endTime = "16:30",
        },
        code,
    };

    /// <summary>Kod ister, verilen gövdeyle üye olur; (yanıt, kod) döndürür.</summary>
    public static async Task<HttpResponseMessage> RegisterAsync(this ApiFactory factory, HttpClient client, string phone, Func<string, string, object> body)
    {
        var code = await factory.RequestCodeAsync(client, phone);
        return await client.PostJsonAsync("/api/auth/register", body(phone, code));
    }

    public static async Task<(string Token, JsonElement Account)> RegisterOkAsync(this ApiFactory factory, string phone, Func<string, string, object> body, HttpClient? client = null)
    {
        client ??= factory.CreateClient();
        using var response = await factory.RegisterAsync(client, phone, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Üyelik başarısız: {(int)response.StatusCode} {text}");
        var element = JsonDocument.Parse(text).RootElement.Clone();
        return (element.GetProperty("token").GetString()!, element.GetProperty("account"));
    }

    /// <summary>multipart/form-data ile dosya yükler (alan adı: file).</summary>
    public static Task<HttpResponseMessage> UploadAsync(this HttpClient client, byte[] content, string fileName = "foto.jpg", string contentType = "image/jpeg", string field = "file")
    {
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(content);
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        form.Add(part, field, fileName);
        return client.PostAsync("/api/files", form);
    }

    public static async Task<string> UploadOkAsync(this HttpClient client, byte[] content, string fileName = "foto.jpg", string contentType = "image/jpeg")
    {
        using var response = await client.UploadAsync(content, fileName, contentType);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"Yükleme başarısız: {(int)response.StatusCode} {text}");
        return JsonDocument.Parse(text).RootElement.GetProperty("url").GetString()!;
    }

    /// <summary>"http://localhost/uploads/ad.jpg" -> "ad.jpg"</summary>
    public static string FileNameOf(string url) => url[(url.LastIndexOf('/') + 1)..];
}
