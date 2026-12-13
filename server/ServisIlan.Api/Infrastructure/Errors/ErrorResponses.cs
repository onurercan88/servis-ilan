using Microsoft.AspNetCore.Http;
using ServisIlan.Api.Infrastructure.Json;

namespace ServisIlan.Api.Infrastructure.Errors;

/// <summary>Ara katmanların ortak hata yazıcısı.</summary>
public static class ErrorResponses
{
    public static async Task WriteAsync(HttpContext context, int status, ApiError error, TimeSpan? retryAfter = null, Action<IHeaderDictionary>? configureHeaders = null)
    {
        var response = context.Response;
        if (response.HasStarted)
        {
            return;
        }

        response.Clear();
        response.StatusCode = status;
        if (retryAfter is { } wait)
        {
            response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(wait.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        configureHeaders?.Invoke(response.Headers);
        await response.WriteAsJsonAsync(error, JsonDefaults.Options, context.RequestAborted);
    }

    public static Task WriteAsync(HttpContext context, int status) => WriteAsync(context, status, ErrorDefaults.For(status));
}
