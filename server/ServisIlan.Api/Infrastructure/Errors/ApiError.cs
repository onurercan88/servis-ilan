namespace ServisIlan.Api.Infrastructure.Errors;

/// <summary>Tüm hata yanıtlarının gövdesi: { "code": "...", "message": "Türkçe" }.</summary>
public sealed record ApiError(string Code, string Message);

/// <summary>İstemcinin okuduğu hata kodları. Yeni kod eklerken README sözleşmesini de güncelleyin.</summary>
public static class ErrorCodes
{
    public const string ValidationError = "validation_error";
    public const string Unauthorized = "unauthorized";
    public const string Forbidden = "forbidden";
    public const string NotFound = "not_found";
    public const string MethodNotAllowed = "method_not_allowed";
    public const string Conflict = "conflict";
    public const string TooLarge = "too_large";
    public const string UnsupportedType = "unsupported_type";
    public const string RateLimited = "rate_limited";
    public const string ServerError = "server_error";
    public const string Unavailable = "service_unavailable";
    public const string Timeout = "timeout";
    public const string BadRequest = "bad_request";

    // README'de adı geçen alana özgü kodlar (özellik ajanları kullanır).
    public const string InvalidOtp = "invalid_otp";
    public const string InvalidState = "invalid_state";
    public const string InvalidReason = "invalid_reason";
    public const string PhoneTaken = "phone_taken";

    /// <summary>SMS gönderilemiyor (sağlayıcı hatası, harcama tavanı ya da devre kesici). 503.</summary>
    public const string SmsUnavailable = "sms_unavailable";

    /// <summary>Yüklenen dosya geçerli bir JPEG/PNG değil, bozuk ya da şüpheli. 400.</summary>
    public const string InvalidFile = "invalid_file";

    /// <summary>Aynı içerik (başlık + açıklama + bölge) 24 saat içinde yeniden gönderildi. 409.</summary>
    public const string DuplicateListing = "duplicate_listing";

    /// <summary>Sayı sınırına ulaşıldı (aynı anda en çok açık ilan, favori sayısı). Zamanla açılmaz; 409.</summary>
    public const string LimitReached = "limit_reached";
}

/// <summary>Durum koduna göre varsayılan kod ve Türkçe mesaj.</summary>
public static class ErrorDefaults
{
    public static ApiError For(int status) => status switch
    {
        400 => new(ErrorCodes.BadRequest, "İstek geçersiz."),
        401 => new(ErrorCodes.Unauthorized, "Bu işlem için giriş yapmalısınız."),
        403 => new(ErrorCodes.Forbidden, "Bu işlem için yetkiniz yok."),
        404 => new(ErrorCodes.NotFound, "Kayıt bulunamadı."),
        405 => new(ErrorCodes.MethodNotAllowed, "Bu işlem bu adreste desteklenmiyor."),
        408 => new(ErrorCodes.Timeout, "İstek zaman aşımına uğradı."),
        409 => new(ErrorCodes.Conflict, "İşlem şu an gerçekleştirilemedi. Lütfen tekrar deneyin."),
        413 => new(ErrorCodes.TooLarge, "Gönderilen veri çok büyük."),
        415 => new(ErrorCodes.UnsupportedType, "Bu içerik türü desteklenmiyor."),
        429 => new(ErrorCodes.RateLimited, "Çok fazla deneme yaptınız. Biraz sonra tekrar deneyin."),
        503 => new(ErrorCodes.Unavailable, "Hizmet şu anda yanıt veremiyor. Biraz sonra tekrar deneyin."),
        504 => new(ErrorCodes.Timeout, "İstek zaman aşımına uğradı. Tekrar deneyin."),
        >= 500 => new(ErrorCodes.ServerError, "Sunucuda bir sorun oluştu. Biraz sonra tekrar deneyin."),
        _ => new(ErrorCodes.BadRequest, "İstek geçersiz."),
    };
}
