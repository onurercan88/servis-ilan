using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ServisIlan.Api.Infrastructure.Errors;

/// <summary>
/// En dıştaki hata yakalayıcı. Beklenen hatalar { code, message } olur; yakalanmamış hata 500'dür
/// ve iç ayrıntı (mesaj, yığın) istemciye ASLA gitmez, yalnızca günlüğe yazılır.
/// </summary>
public sealed class ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (Exception exception)
        {
            await HandleAsync(context, exception);
        }
    }

    private async Task HandleAsync(HttpContext context, Exception exception)
    {
        if (context.Response.HasStarted)
        {
            logger.LogError(exception, "Yanıt başladıktan sonra hata: {Method} {Path}", context.Request.Method, context.Request.Path);
            context.Abort();
            return;
        }

        switch (exception)
        {
            case ApiException api:
                if (api.Status >= 500)
                {
                    logger.LogError(exception, "API hatası {Status} {Code}", api.Status, api.Code);
                }

                await ErrorResponses.WriteAsync(context, api.Status, new ApiError(api.Code, api.Message), api.RetryAfter);
                return;

            case OperationCanceledException when context.RequestAborted.IsCancellationRequested:
                // İstemci vazgeçti; yazılacak kimse yok.
                context.Response.StatusCode = 499;
                return;

            case BadHttpRequestException bad:
                await ErrorResponses.WriteAsync(context, bad.StatusCode);
                return;

            case DbUpdateConcurrencyException:
                // Aynı kaydı iki istek aynı anda değiştirdi (xmin sürümü uyuşmadı).
                await ErrorResponses.WriteAsync(context, 409);
                return;

            case DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }:
                // Yarışta kaybeden ikinci kayıt (ör. aynı telefonla eşzamanlı üyelik).
                await ErrorResponses.WriteAsync(context, 409);
                return;

            case NpgsqlException { InnerException: TimeoutException } or TimeoutException:
                logger.LogError(exception, "Veritabanı zaman aşımı: {Method} {Path}", context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 503);
                return;

            default:
                logger.LogError(exception, "Yakalanmamış hata: {Method} {Path}", context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 500);
                return;
        }
    }
}
