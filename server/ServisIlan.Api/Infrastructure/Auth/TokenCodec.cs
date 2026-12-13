using System.Security.Cryptography;
using System.Text;

namespace ServisIlan.Api.Infrastructure.Auth;

/// <summary>
/// Opak oturum anahtarı: 32 rastgele bayt, base64url (43 karakter). Veritabanında yalnızca SHA-256 özeti durur;
/// veritabanı sızsa bile anahtarlar kullanılamaz.
/// </summary>
public static class TokenCodec
{
    public const int TokenBytes = 32;
    public const int EncodedLength = 43;

    public static string Generate() => Base64Url(RandomNumberGenerator.GetBytes(TokenBytes));

    public static byte[] Hash(string token) => SHA256.HashData(Encoding.ASCII.GetBytes(token));

    /// <summary>Veritabanına gitmeden önce ucuz biçim denetimi (43 karakter base64url).</summary>
    public static bool LooksValid(string? token)
    {
        if (token is null || token.Length != EncodedLength)
        {
            return false;
        }

        foreach (var ch in token)
        {
            var ok = ch is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '-' or '_';
            if (!ok)
            {
                return false;
            }
        }

        return true;
    }

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
