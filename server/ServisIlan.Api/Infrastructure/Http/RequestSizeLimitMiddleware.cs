using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Infrastructure.Http;

/// <summary>
/// İstek gövdesi sınırı: JSON uçları 1 MB, [UploadEndpoint] uçları Uploads:MaxBytes + zarf payı (5 MB + 64 KB).
/// Content-Length sınırı aşıyorsa gövde okunmadan 413 döner; Kestrel'de ayrıca (Content-Length olmayan
/// parçalı gövdeler için) istek başına sınır özelliği ayarlanır.
/// </summary>
public sealed class RequestSizeLimitMiddleware(RequestDelegate next, IOptions<AbuseOptions> abuse, IOptions<UploadOptions> upload)
{
    public async Task InvokeAsync(HttpContext context)
    {
        var isUpload = context.GetEndpoint()?.Metadata.GetMetadata<UploadEndpointAttribute>() is not null;
        long limit = isUpload
            ? upload.Value.MaxBytes + abuse.Value.Http.UploadOverheadBytes
            : abuse.Value.Http.JsonMaxBytes;

        if (context.Request.ContentLength is { } length && length > limit)
        {
            await ErrorResponses.WriteAsync(context, 413);
            return;
        }

        var feature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (feature is { IsReadOnly: false })
        {
            feature.MaxRequestBodySize = limit;
        }

        await next(context);
    }
}

/// <summary>
/// Eşleşmeyen isteği kimlik denetiminden ÖNCE kesin: bilinmeyen rota 404, yanlış yöntem 405 döner.
/// (FallbackPolicy eşleşmeyen isteklere de uygulandığı için bu olmadan anonim istemci 401 görürdü;
/// ayrıca tarayıcı/tarama trafiği veritabanına hiç gitmez.)
/// </summary>
public sealed class UnmatchedRequestMiddleware(RequestDelegate next)
{
    // Yönlendirici, yöntem uyuşmazlığında bu adla bir "ret" ucu koyar (ASP.NET Core 3.0'dan beri sabit).
    private const string MethodNotAllowedEndpoint = "405 HTTP Method Not Supported";

    public async Task InvokeAsync(HttpContext context)
    {
        var endpoint = context.GetEndpoint();
        if (endpoint is null)
        {
            await ErrorResponses.WriteAsync(context, 404);
            return;
        }

        if (endpoint.DisplayName == MethodNotAllowedEndpoint)
        {
            await ErrorResponses.WriteAsync(context, 405);
            return;
        }

        await next(context);
    }
}
