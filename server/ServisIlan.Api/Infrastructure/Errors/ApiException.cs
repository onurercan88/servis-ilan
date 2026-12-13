namespace ServisIlan.Api.Infrastructure.Errors;

/// <summary>
/// Beklenen iş kuralı hatası. Servis katmanı fırlatır, <see cref="ExceptionHandlingMiddleware"/>
/// <c>{ code, message }</c> gövdesine çevirir. <see cref="Message"/> kullanıcıya gösterilir: Türkçe olmalı,
/// iç ayrıntı içermemelidir.
/// </summary>
public class ApiException(int status, string code, string message, TimeSpan? retryAfter = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;

    /// <summary>429 yanıtında Retry-After başlığı olarak yazılır.</summary>
    public TimeSpan? RetryAfter { get; } = retryAfter;

    public static ApiException BadRequest(string code, string message) => new(400, code, message);

    public static ApiException Validation(string message) => new(400, ErrorCodes.ValidationError, message);

    public static ApiException Unauthorized(string? message = null) =>
        new(401, ErrorCodes.Unauthorized, message ?? ErrorDefaults.For(401).Message);

    public static ApiException Forbidden(string? message = null) =>
        new(403, ErrorCodes.Forbidden, message ?? ErrorDefaults.For(403).Message);

    public static ApiException NotFound(string? message = null) =>
        new(404, ErrorCodes.NotFound, message ?? ErrorDefaults.For(404).Message);

    public static ApiException Conflict(string code = ErrorCodes.Conflict, string? message = null) =>
        new(409, code, message ?? ErrorDefaults.For(409).Message);

    public static ApiException RateLimited(TimeSpan? retryAfter = null, string? message = null) =>
        new(429, ErrorCodes.RateLimited, message ?? ErrorDefaults.For(429).Message, retryAfter);
}
