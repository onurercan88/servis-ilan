using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ServisIlan.Api.Infrastructure.Errors;

/// <summary>
/// En dıştaki hata yakalayıcı. Beklenen hatalar { code, message } olur; yakalanmamış hata 500'dür
/// ve iç ayrıntı (mesaj, yığın) istemciye ASLA gitmez, yalnızca günlüğe yazılır.
/// Günlük: istek başına tek kayıt. Gerçek sunucu hatası (5xx) Error + yığın (503 sms_unavailable hariç: onu SmsDispatcher seyreltilmiş
/// yazar); istemcinin gönderdiği veriden doğan hata (4xx)
/// Warning ve yığınsızdır; veritabanının geri aldığı geçici çakışma (kilitlenme, serileştirme) 503 + kısa <c>Retry-After</c> ile
/// Warning'dir. EF Core'un aynı hata için yazdığı yinelenen kayıtlar kapalıdır (AddDatabase).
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
                // 503 sms_unavailable (tavan, devre kesici, yoğunluk kapısı, sağlayıcı hatası) burada YAZILMAZ: günlüğünü SmsDispatcher
                // yazar (hizmet geneli ret 5 dakikada bir Warning, sağlayıcı hatası istek başına Error + yığın). Burada da yazılsaydı bir
                // OTP seli her reddedilen istek için yığınlı Error üretir, dispatcher'ın seyreltmesi boşa çıkardı.
                if (api.Status >= 500 && api.Code != ErrorCodes.SmsUnavailable)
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

            case DecoderFallbackException:
                // Gövde bildirilen kodlamayla çözülemedi (geçersiz bayt dizisi): istemci hatası.
                logger.LogWarning("İstek gövdesi çözülemedi: {Method} {Path}", context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 400, new ApiError(ErrorCodes.ValidationError, ValidationResponses.UnreadableBody));
                return;

            case var _ when ClientDataError(exception) is { } data:
                // İstemcinin gönderdiği değer sütuna sığmadı ya da metne çevrilemedi (NUL, uzun metin): sunucu hatası değil.
                // Yalnızca durum kodu yazılır: PostgreSQL'in iletisi (geçersiz bayt dizisinin onaltılık baytlarını içerebilir) ve yığın
                // yazılmaz; istemcinin gönderdiği değerin hiçbir parçası günlüğe girmez.
                logger.LogWarning(
                    "Veritabanı istemci verisini reddetti {SqlState}: {Method} {Path}",
                    data.SqlState, context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 400, new ApiError(ErrorCodes.ValidationError, ValidationResponses.InvalidInput));
                return;

            case DbUpdateConcurrencyException:
                // Aynı kaydı iki istek aynı anda değiştirdi (xmin sürümü uyuşmadı).
                await ErrorResponses.WriteAsync(context, 409);
                return;

            case DbUpdateException { InnerException: PostgresException { SqlState: PostgresErrorCodes.UniqueViolation } }:
                // Yarışta kaybeden ikinci kayıt (ör. aynı telefonla eşzamanlı üyelik).
                await ErrorResponses.WriteAsync(context, 409);
                return;

            case var _ when RetryableConflict(exception) is { } conflict:
                // İki işlem birbirinin satır kilidini beklerken PostgreSQL birini geri aldı (40P01) ya da işlem serileştirilemedi (40001):
                // kod hatası değil, geçici çakışma. Geri alınan işlem hiçbir şey yazmadı; istemci kısa bir beklemeden sonra yeniden dener
                // (500 yeniden denenmezdi). Yığın yazılmaz: bu bir hata değil, beklenen bir olay.
                logger.LogWarning(
                    "Veritabanı çakışması (yeniden denenebilir) {SqlState}: {Method} {Path}",
                    conflict.SqlState, context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 503, ErrorDefaults.For(503), DatabaseConflictRetryAfter);
                return;

            case var _ when IsDatabaseBusy(exception):
                // Havuz tükendi, bağlantı/komut zaman aşımı ya da sunucunun bağlantı sınırı: sunucu hatası değil yoğunluk. İstemci
                // kısa bir beklemeden sonra yeniden dener (500 yeniden denenmez).
                logger.LogError(exception, "Veritabanı zaman aşımı: {Method} {Path}", context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 503, ErrorDefaults.For(503), DatabaseBusyRetryAfter);
                return;

            default:
                logger.LogError(exception, "Yakalanmamış hata: {Method} {Path}", context.Request.Method, context.Request.Path);
                await ErrorResponses.WriteAsync(context, 500);
                return;
        }
    }

    private static readonly TimeSpan DatabaseBusyRetryAfter = TimeSpan.FromSeconds(5);

    /// <summary>Çakışmada geri alınan işlem hemen yeniden denenebilir (yoğunluk değil); kısa bekleme yeter.</summary>
    private static readonly TimeSpan DatabaseConflictRetryAfter = TimeSpan.FromSeconds(1);

    /// <summary>
    /// PostgreSQL'in işlemi geri aldığı yeniden denenebilir çakışmalar: 40P01 (kilitlenme) ve 40001 (serileştirme hatası). Kayıt yazımında
    /// <see cref="DbUpdateException"/> içinde, ExecuteUpdate/ExecuteDelete/ham SQL'de doğrudan fırlatılır; EF Core sarmalarsa diye iç
    /// istisna zinciri de taranır. <see cref="IsDatabaseBusy"/> bundan ayrıdır (havuz/zaman aşımı).
    /// </summary>
    internal static PostgresException? RetryableConflict(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.SerializationFailure } conflict)
            {
                return conflict;
            }
        }

        return null;
    }

    /// <summary>
    /// Veritabanı yoğunluğu: Npgsql'in havuz/komut zaman aşımı (<see cref="NpgsqlException"/> + iç <see cref="TimeoutException"/>) ya da
    /// PostgreSQL'in 53300 "too many clients" hatası. EF Core sorgu yolunda geçici hataları <see cref="InvalidOperationException"/> ile
    /// sarar; bu yüzden iç istisna zinciri de taranır (sarılı olsun olmasın aynı yanıt).
    /// </summary>
    internal static bool IsDatabaseBusy(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException)
        {
            if (current is PostgresException { SqlState: PostgresErrorCodes.TooManyConnections } or NpgsqlException { InnerException: TimeoutException })
            {
                return true;
            }
        }

        return exception is TimeoutException;
    }

    /// <summary>
    /// Sunucu kodundan değil, istemcinin gönderdiği değerden doğan PostgreSQL hataları: 22021 (NUL ya da geçersiz bayt),
    /// 22001 (sütundan uzun metin), 22P05 (çevrilemeyen karakter). Sorgu doğrudan, kayıt yazımı DbUpdateException içinde fırlatır.
    /// </summary>
    private static PostgresException? ClientDataError(Exception exception) =>
        (exception as PostgresException ?? (exception as DbUpdateException)?.InnerException as PostgresException) is
        { SqlState: PostgresErrorCodes.CharacterNotInRepertoire or PostgresErrorCodes.StringDataRightTruncation or PostgresErrorCodes.UntranslatableCharacter } data
            ? data
            : null;
}
