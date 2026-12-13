using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>
/// Verimor OTP SMS göndericisi. Belge: https://docs.verimor.com.tr/developer/sms/otp
/// POST {BaseUrl}/v2/otp, JSON gövde: username, password, header, dest (90 + 10 hane), msg ("{code}" yer tutuculu) ve code.
/// Başarı: HTTP 200 + düz metin kampanya numarası. Hata: 400 + düz metin hata kodu (INSUFFICIENT_CREDITS, ...),
/// 401 kimlik bilgisi, 403 IP izinli değil, 429 hız sınırı. Hepsi <see cref="SmsSendException"/> olur; çağıran
/// (ISmsDispatcher) bunu 503 sms_unavailable'a çevirir. Zaman aşımı <c>Sms:Verimor:TimeoutSeconds</c> (8 sn).
/// Kimlik bilgileri YALNIZCA ortam değişkeninden gelir; günlüğe/hata mesajına ASLA yazılmaz; telefon maskelidir.
/// </summary>
public sealed partial class VerimorSmsSender(
    IHttpClientFactory httpClients,
    IOptions<SmsOptions> options,
    ILogger<VerimorSmsSender> logger) : ISmsSender
{
    public const string ClientName = "verimor";

    public async Task SendOtpAsync(string phone, string code, CancellationToken cancellationToken)
    {
        var sms = options.Value;
        var verimor = sms.Verimor;

        var payload = new Dictionary<string, string>
        {
            ["username"] = verimor.Username,
            ["password"] = verimor.Password,
            ["header"] = verimor.SourceAddr,
            ["dest"] = "90" + phone,
            // "{code}" yer tutucusu varsa belgeye göre code da gönderilmelidir; sağlayıcı yerine koyar.
            ["msg"] = SmsMessages.OtpTemplate(sms.AutofillDomain),
            ["code"] = code,
            ["lang"] = "tr",
        };
        if (verimor.DataCoding.Length > 0)
        {
            payload["datacoding"] = verimor.DataCoding;
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(verimor.TimeoutSeconds));

        HttpResponseMessage response;
        try
        {
            using var client = httpClients.CreateClient(ClientName);
            response = await client.PostAsJsonAsync(new Uri($"{verimor.EffectiveBaseUrl}/v2/otp"), payload, timeout.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new SmsSendException("Verimor yanıt vermedi (zaman aşımı).");
        }
        catch (HttpRequestException exception)
        {
            // İç hata bağlantı ayrıntısı taşır (adres, DNS); gövdede sır yoktur, kimlik bilgisi iç hataya girmez.
            throw new SmsSendException("Verimor'a bağlanılamadı.", exception);
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
            {
                logger.LogDebug("Verimor OTP SMS kabul edildi: {Phone}", PhoneMask.Mask(phone));
                return;
            }

            var detail = await ReadErrorCodeAsync(response, cancellationToken);
            throw new SmsSendException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Verimor kimlik bilgileri reddedildi (401).",
                HttpStatusCode.Forbidden => "Verimor bu sunucunun IP adresine izin vermiyor (403).",
                HttpStatusCode.TooManyRequests => "Verimor hız sınırı aşıldı (429).",
                _ => $"Verimor hata verdi ({(int)response.StatusCode}){(detail is null ? "" : ": " + detail)}.",
            });
        }
    }

    /// <summary>400 gövdesi düz metin hata kodudur (ör. INSUFFICIENT_CREDITS). Yalnızca büyük harf/alt çizgi biçimi kabul edilir.</summary>
    private static async Task<string?> ReadErrorCodeAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var text = (await response.Content.ReadAsStringAsync(cancellationToken)).Trim();
            return text.Length <= 64 && ErrorCode().IsMatch(text) ? text : null;
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return null;
        }
    }

    [GeneratedRegex("^[A-Z0-9_]+$", RegexOptions.CultureInvariant)]
    private static partial Regex ErrorCode();
}
