using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// Görsel yükleme ve sunma. Yükleme oturumsuz da kabul edilir (üyelik formu fotoğrafı henüz oturum yokken yükler);
/// kötüye kullanım IP başına dakikalık hız sınırı ve günlük kotalarla sınırlanır, hiçbir kayda bağlanmayan dosyalar
/// 24 saat sonra silinir. Sunma: sabit içerik türü, nosniff, uzun önbellek, dizin listeleme YOK.
/// </summary>
[ApiController]
public sealed class FilesController(FileUploadService uploads, IFileStore store) : ControllerBase
{
    private static readonly Microsoft.Net.Http.Headers.EntityTagHeaderValue NoTag = new("\"-\"");

    [HttpPost("api/files")]
    [AllowAnonymous]
    [UploadEndpoint]
    [EnableRateLimiting(RateLimitPolicies.Upload)]
    [RequestTimeout("upload")]
    public async Task<ActionResult<UploadResponse>> Upload(CancellationToken cancellationToken)
    {
        if (!Request.HasFormContentType ||
            !(Request.ContentType?.StartsWith("multipart/form-data", StringComparison.OrdinalIgnoreCase) ?? false))
        {
            return StatusCode(415, new ApiError(ErrorCodes.UnsupportedType, "Dosya multipart/form-data olarak gönderilmeli (alan adı: file)."));
        }

        IFormCollection form;
        try
        {
            form = await Request.ReadFormAsync(cancellationToken);
        }
        catch (InvalidDataException)
        {
            return BadRequest(new ApiError(ErrorCodes.ValidationError, "Yükleme isteği geçersiz."));
        }

        return await uploads.UploadAsync(form.Files.GetFile("file"), cancellationToken);
    }

    /// <summary>
    /// Yüklenen dosyayı sunar. Ad yalnızca sunucunun ürettiği biçime uymalıdır (32 onaltılık hane + .jpg/.png): yol
    /// gezintisi, dizin listeleme ve başka dosyaya erişim mümkün değildir. İçerik türü uzantıdan gelir; tarayıcı tahmin
    /// etmesin diye nosniff, içerik komut dosyası çalıştırmasın diye kısıtlayıcı CSP. Ad rastgele olduğundan içerik
    /// değişmez: uzun süreli önbellek güvenlidir. Oturum gerektirmez (uygulama görseli doğrudan adresten çeker); bu yüzden
    /// Authorization başlığı okunmaz. Sınırsız değildir: IP başına geniş bir sınır vardır (<c>RateLimit:Media</c>).
    /// </summary>
    [HttpGet("uploads/{name}")]
    [HttpHead("uploads/{name}")]
    [AllowAnonymous]
    [IgnoreBearer]
    [EnableRateLimiting(RateLimitPolicies.Media)]
    public IActionResult Get(string name)
    {
        var stream = UploadFileNames.IsValid(name) ? store.OpenRead(name) : null;
        if (stream is null)
        {
            return NotFound(new ApiError(ErrorCodes.NotFound, "Dosya bulunamadı."));
        }

        Response.Headers["X-Content-Type-Options"] = "nosniff";
        Response.Headers["Content-Security-Policy"] = "default-src 'none'; sandbox";
        Response.Headers["Cross-Origin-Resource-Policy"] = "cross-origin";
        Response.Headers.CacheControl = "public, max-age=31536000, immutable";
        Response.Headers.ContentDisposition = "inline";
        return File(
            stream,
            UploadFileNames.ContentTypeOf(name),
            lastModified: null,
            entityTag: new Microsoft.Net.Http.Headers.EntityTagHeaderValue($"\"{name}\""),
            enableRangeProcessing: true);
    }
}
