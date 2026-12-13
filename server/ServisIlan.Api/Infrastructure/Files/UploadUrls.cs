using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Files;

/// <summary>
/// Yüklenen dosyaların adresleri: üretme ve DOĞRULAMA. İlan ve profil görseli adresleri istemciden gelir; yalnızca
/// BİZİM /uploads/{ad} adreslerimiz kabul edilmelidir (başka sitedeki görsel, izleme pikseli, javascript: gibi
/// adresler reddedilir). Taban adres PublicBaseUrl'dür; tanımsızsa (yalnızca geliştirme) isteğin kendi adresi.
/// </summary>
public interface IUploadUrls
{
    /// <summary>Dosya adından tam adres (https://alan/uploads/ad.jpg).</summary>
    string Build(string fileName);

    /// <summary>
    /// <paramref name="url"/> bizim /uploads/{ad} adresimizse true ve dosya adını verir. Başka sunucu, sorgu/parça,
    /// kimlik bilgisi, ek yol parçası, bozuk ad ya da http(s) dışı şema false döner. Dosyanın VAR olduğunu denetlemez.
    /// </summary>
    bool TryGetFileName(string? url, out string fileName);
}

internal sealed class UploadUrls(IOptions<PublicUrlOptions> publicUrl, IHttpContextAccessor accessor) : IUploadUrls
{
    public const string PathPrefix = "/uploads/";

    public string Build(string fileName)
    {
        if (!UploadFileNames.IsValid(fileName))
        {
            throw new ArgumentException("Geçersiz dosya adı.", nameof(fileName));
        }

        return Origin() + PathPrefix + fileName;
    }

    public bool TryGetFileName(string? url, out string fileName)
    {
        fileName = "";
        if (string.IsNullOrWhiteSpace(url) || url.Length > 2048 ||
            !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        {
            return false;
        }

        if (TryOrigin() is not { } originText ||
            !Uri.TryCreate(originText, UriKind.Absolute, out var origin) ||
            !string.Equals(uri.Scheme, origin.Scheme, StringComparison.OrdinalIgnoreCase) ||
            !string.Equals(uri.Host, origin.Host, StringComparison.OrdinalIgnoreCase) ||
            uri.Port != origin.Port)
        {
            return false;
        }

        // Taban adreste yol öneki varsa (https://alan/api) ona da uyulur.
        var expectedPrefix = origin.AbsolutePath.TrimEnd('/') + PathPrefix;
        var path = uri.AbsolutePath;
        if (!path.StartsWith(expectedPrefix, StringComparison.Ordinal))
        {
            return false;
        }

        var name = path[expectedPrefix.Length..];
        if (!UploadFileNames.IsValid(name))
        {
            return false;
        }

        fileName = name;
        return true;
    }

    private string Origin() =>
        TryOrigin() ?? throw new InvalidOperationException("PublicBaseUrl tanımsız ve istek bağlamı yok; dosya adresi üretilemez.");

    private string? TryOrigin()
    {
        var configured = publicUrl.Value.BaseUrl;
        if (configured.Length > 0)
        {
            return configured;
        }

        return accessor.HttpContext?.Request is { } request
            ? $"{request.Scheme}://{request.Host}{request.PathBase}".TrimEnd('/')
            : null;
    }
}
