using System.Net.Http.Json;
using System.Text.Json;
using ServisIlan.Api.Infrastructure.Json;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>
/// GERÇEK giriş akışı (README sözleşmesi): POST /api/auth/otp, sonra POST /api/auth/login. Kod SMS yerine
/// <see cref="FakeSmsSender"/>'dan okunur. Uçlar Kimlik özelliğiyle yazılır; o zamana kadar bu yardımcı çalışmaz
/// (404 alır) ve Kimlik ajanı ilk testlerinde doğrulayıp gerekirse alan adlarını düzeltir.
/// Yalnızca KAYITLI kullanıcı için uygundur; yeni kayıt için register gövdesi Kimlik ajanının işidir.
/// Hızlı yol (OTP akışı gerekmeyen testler): <see cref="TestData.SeedUserAsync"/>.
/// </summary>
public static class AuthFlowHelpers
{
    /// <returns>Oturum anahtarı ve yanıttaki "account" nesnesi.</returns>
    public static async Task<(string Token, JsonElement Account)> LoginAsync(this ApiFactory factory, string phone, HttpClient? client = null)
    {
        client ??= factory.CreateClient();
        var normalized = PhoneNumber.Normalize(phone) ?? throw new ArgumentException("Geçerli telefon verin.", nameof(phone));

        using var otp = await client.PostAsJsonAsync("/api/auth/otp", new { phone }, JsonDefaults.Options);
        otp.EnsureSuccessStatusCode();
        var code = factory.Sms.LastCodeFor(normalized)
            ?? throw new InvalidOperationException("SMS gönderici kod almadı (sınıra takılmış ya da sabit kod açık olabilir).");

        using var login = await client.PostAsJsonAsync("/api/auth/login", new { phone, code }, JsonDefaults.Options);
        login.EnsureSuccessStatusCode();
        var body = await login.ReadElementAsync();
        return (body.GetProperty("token").GetString()!, body.GetProperty("account"));
    }
}
