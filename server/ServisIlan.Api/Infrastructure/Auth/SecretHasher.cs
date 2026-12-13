using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Auth;

/// <summary>
/// Auth:Secret'tan HKDF ile amaca özgü anahtarlar türetir ve HMAC özetleri üretir.
/// Telefon özeti SMS günlüğünde düz telefonun yerine geçer; OTP özeti kodun düz saklanmasını önler.
/// Anahtar amaçları ayrı olduğundan biri sızsa diğeri etkilenmez.
/// </summary>
public sealed class SecretHasher
{
    private readonly byte[] phoneKey;
    private readonly byte[] otpKey;
    private readonly byte[] ikm;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> purposeKeys = new();

    public SecretHasher(IOptions<AuthOptions> options)
    {
        ikm = Encoding.UTF8.GetBytes(options.Value.Secret);
        phoneKey = Derive(ikm, "servisilan/v1/phone-hash");
        otpKey = Derive(ikm, "servisilan/v1/otp-code");
    }

    /// <summary>Telefonun HMAC-SHA256 özeti, 64 karakter onaltılık (küçük harf). Aynı telefon her zaman aynı özeti verir.</summary>
    public string PhoneHash(string normalizedPhone) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(phoneKey, Encoding.UTF8.GetBytes(normalizedPhone)));

    /// <summary>
    /// Amaca özgü anahtarlı özet (64 karakter onaltılık). Kimlik çiftleri gibi (kullanıcı + ilan) ham değeri tabloya yazmak
    /// istemediğimiz sayaç anahtarları içindir; <paramref name="purpose"/> ayrı anahtar türetir, biri sızsa diğeri etkilenmez.
    /// </summary>
    public string HashFor(string purpose, string value)
    {
        var key = purposeKeys.GetOrAdd(purpose, p => Derive(ikm, $"servisilan/v1/{p}"));
        return Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(value)));
    }

    /// <summary>OTP kodunun özeti. Kod, telefon ve istek kimliğine bağlıdır (başka telefonda/istekte kullanılamaz).</summary>
    public byte[] OtpCodeHash(Guid challengeId, string normalizedPhone, string code) =>
        HMACSHA256.HashData(otpKey, Encoding.UTF8.GetBytes($"{challengeId:N}|{normalizedPhone}|{code}"));

    /// <summary>Sabit zamanlı karşılaştırma (özet ipucu sızdırmaz).</summary>
    public bool VerifyOtp(byte[] expectedHash, Guid challengeId, string normalizedPhone, string code) =>
        CryptographicOperations.FixedTimeEquals(expectedHash, OtpCodeHash(challengeId, normalizedPhone, code));

    private static byte[] Derive(byte[] ikm, string info) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, ikm, 32, salt: null, info: Encoding.UTF8.GetBytes(info));
}

/// <summary>Güvenli rastgele 6 haneli OTP kodu.</summary>
public static class OtpCode
{
    public static string Generate() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
}
