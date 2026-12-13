namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>
/// Doğrulama SMS'inin metni. KISA, bağlantısız ve YALNIZCA ASCII: Türkçe karakter ("ç", "ş"...) mesajı UCS-2'ye
/// çevirir (tek parça 70 karakter, maliyet katlanır) ve bağlantı içeren/uzun mesajlar operatör filtrelerine takılır.
/// İstenirse iOS otomatik doldurma satırı eklenir: "@alanadi #kod" (Sms:AutofillDomain boşsa eklenmez).
/// </summary>
public static class SmsMessages
{
    /// <summary>Sağlayıcıya gönderilecek şablon; "{code}" yer tutucusu sağlayıcıda gerçek kodla doldurulur.</summary>
    public const string CodePlaceholder = "{code}";

    public static string OtpTemplate(string autofillDomain)
    {
        var text = $"Servisciler Burada giris kodunuz: {CodePlaceholder}. Kimseyle paylasmayin.";
        return string.IsNullOrWhiteSpace(autofillDomain)
            ? text
            : $"{text}\n\n@{autofillDomain.Trim()} #{CodePlaceholder}";
    }

    /// <summary>Şablonun kod doldurulmuş hali (testler ve konsol göndericisi için).</summary>
    public static string Otp(string code, string autofillDomain) =>
        OtpTemplate(autofillDomain).Replace(CodePlaceholder, code, StringComparison.Ordinal);
}
