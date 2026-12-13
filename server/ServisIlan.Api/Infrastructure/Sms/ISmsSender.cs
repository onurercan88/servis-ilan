namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>
/// SMS sağlayıcısı arkasındaki arayüz (sağlayıcı değişirse uygulama etkilenmez). DOĞRUDAN ÇAĞIRMAYIN:
/// OTP göndermenin tek yolu <see cref="Abuse.ISmsDispatcher"/>'dır; sınırları o uygular.
/// Gönderim başarısızsa <see cref="SmsSendException"/> fırlatılmalıdır.
/// </summary>
public interface ISmsSender
{
    Task SendOtpAsync(string phone, string code, CancellationToken cancellationToken);
}

/// <summary>Sağlayıcı hatası. Mesaj günlüğe/SmsSendLog.Reason'a gidebilir: telefon ve kod İÇERMEMELİ.</summary>
public sealed class SmsSendException(string message, Exception? inner = null) : Exception(message, inner);
