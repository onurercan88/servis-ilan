using System.Net;
using System.Text;
using System.Text.Json;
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
            // Gövde hazır metin olarak verilir: istek Content-Length ile gider (belgedeki örnekler gibi), parçalı değil.
            using var content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
            response = await client.PostAsync(new Uri($"{verimor.EffectiveBaseUrl}/v2/otp"), content, timeout.Token);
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

            // 401 ve 403'ün birkaç sebebi vardır; Verimor'un düz metin açıklaması sebebi (403'te isteğin geldiği IP'yi) söyler.
            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                var reply = await ReadReplyAsync(response, [verimor.Username, verimor.Password, phone, code], cancellationToken);
                var reason = response.StatusCode == HttpStatusCode.Unauthorized
                    ? "Verimor isteği reddetti (401): kullanıcı adı/API şifresi yanlış, izinli IP tanımlı değil ya da API kullanımı kapalı."
                    : "Verimor bu sunucunun IP adresine izin vermiyor (403).";
                throw new SmsSendException(reply is null ? reason : $"{reason} Yanıt: {reply}");
            }

            var detail = await ReadErrorCodeAsync(response, cancellationToken);
            throw new SmsSendException(response.StatusCode switch
            {
                HttpStatusCode.TooManyRequests => "Verimor hız sınırı aşıldı (429).",
                _ => $"Verimor hata verdi ({(int)response.StatusCode}){(detail is null ? "" : ": " + detail)}.",
            });
        }
    }

    /// <summary>401/403 açıklaması tek satıra indirilip kısaltılır; içinde kimlik bilgisi, telefon ya da kod geçiyorsa hiç alınmaz.</summary>
    private static async Task<string?> ReadReplyAsync(HttpResponseMessage response, string[] secrets, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var text = string.Join(' ', body.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (text.Length == 0 || secrets.Any(secret => secret.Length > 0 && text.Contains(secret, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            return text.Length <= 150 ? text : text[..150];
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            return null;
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
