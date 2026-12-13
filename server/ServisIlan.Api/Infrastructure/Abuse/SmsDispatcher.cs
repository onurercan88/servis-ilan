using System.Diagnostics;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Infrastructure.Abuse;

public enum SmsDispatchStatus
{
    /// <summary>Sağlayıcıya iletildi.</summary>
    Sent,

    /// <summary>
    /// Telefon ya da ağ sınırına takıldı; SMS HİÇ gönderilmedi (RetryAfter dolu). İstemci 429 rate_limited alır.
    /// </summary>
    Throttled,

    /// <summary>
    /// HİZMET GENELİ koruma: saatlik/günlük harcama tavanı ya da devre kesici. SMS HİÇ gönderilmedi.
    /// İstemci 503 sms_unavailable alır (RetryAfter bazen dolu).
    /// </summary>
    Unavailable,

    /// <summary>Hak alındı ama sağlayıcı hata verdi. Hak İADE EDİLMEZ. İstemci 503 sms_unavailable alır.</summary>
    ProviderFailed,
}

public sealed record SmsDispatchResult(SmsDispatchStatus Status, TimeSpan? RetryAfter = null, string? Rule = null);

/// <summary>
/// OTP SMS'inin TEK gönderim yolu: kötüye kullanım sınırlarını (IUsageLimiter) uygular, gönderir, sonucu
/// SmsSendLog'a yazar. Sınıra takılan istek sağlayıcıya ASLA ulaşmaz. ISmsSender'ı doğrudan çağırmayın.
/// </summary>
public interface ISmsDispatcher
{
    /// <param name="normalizedPhone">10 hane 5XXXXXXXXX (PhoneNumber.Normalize çıktısı); başka biçim ArgumentException verir.</param>
    /// <param name="challengeId">İlgili OtpChallenge kimliği (günlük bağlantısı ve dönüşüm ölçümü için).</param>
    Task<SmsDispatchResult> SendOtpAsync(string normalizedPhone, string code, Guid? challengeId, CancellationToken cancellationToken);

    /// <summary>
    /// SMS GÖNDERMEDEN aynı sınırları işletir (engelli hesap/numara için): sınıra takılırsa Send ile aynı sonucu verir; takılmazsa
    /// telefon ve ağ sayaçlarına işlenir ve <see cref="SmsDispatchStatus.Sent"/> döner. Böylece engelli numaranın yanıtı ve bekleme
    /// süreleri diğer numaralardan ayırt edilemez.
    /// </summary>
    Task<SmsDispatchResult> SimulateOtpAsync(string normalizedPhone, Guid? challengeId, CancellationToken cancellationToken);
}

internal sealed class SmsDispatcher(
    IUsageLimiter limiter,
    ISmsSender sender,
    IClientNetwork network,
    SecretHasher hasher,
    SmsRuntime runtime,
    IOptions<AbuseOptions> abuse,
    IOptions<SmsOptions> smsOptions,
    ILogger<SmsDispatcher> logger) : ISmsDispatcher
{
    private static readonly TimeSpan AlertEvery = TimeSpan.FromMinutes(5);

    public Task<SmsDispatchResult> SimulateOtpAsync(string normalizedPhone, Guid? challengeId, CancellationToken cancellationToken) =>
        DispatchAsync(normalizedPhone, null, challengeId, cancellationToken);

    public Task<SmsDispatchResult> SendOtpAsync(string normalizedPhone, string code, Guid? challengeId, CancellationToken cancellationToken) =>
        DispatchAsync(normalizedPhone, code, challengeId, cancellationToken);

    /// <param name="code">null ise SMS gönderilmez (benzetim).</param>
    private async Task<SmsDispatchResult> DispatchAsync(string normalizedPhone, string? code, Guid? challengeId, CancellationToken cancellationToken)
    {
        // Premium/uluslararası aralıklara asla SMS gitmez: yalnızca 5XXXXXXXXX.
        if (!PhoneNumber.IsValid(normalizedPhone))
        {
            throw new ArgumentException("Telefon normalleştirilmiş 10 haneli cep numarası olmalı.", nameof(normalizedPhone));
        }

        var sms = abuse.Value.Sms;
        var request = new UsageRequest(
            SmsKind.Otp,
            hasher.PhoneHash(normalizedPhone),
            network.Key,
            challengeId,
            SmsUsageRules.ForOtp(sms, smsOptions.Value),
            sms.NetworkBlockMinutes > 0 ? TimeSpan.FromMinutes(sms.NetworkBlockMinutes) : null,
            Simulated: code is null);

        var decision = await limiter.TryAcquireAsync(request, cancellationToken);
        if (!decision.Allowed)
        {
            return Denied(decision, request.Network);
        }

        if (code is null)
        {
            return new SmsDispatchResult(SmsDispatchStatus.Sent);
        }

        // Hak alındı: bundan sonrası isteğin iptaline bağlanmaz. İstemci bağlantısı koparsa sağlayıcı SMS'i yine gönderebilir;
        // kayıt "Sent" olmazsa devre kesici onu görmez ve kod saklanmaz. Sağlayıcının kendi zaman aşımı vardır.
        var stopwatch = Stopwatch.StartNew();
        try
        {
            await sender.SendOtpAsync(normalizedPhone, code, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // Sağlayıcı mesajı sır içerebilir: günlüğe tam hata yazılır (telefon İÇERMEZ), tabloya yalnızca tür adı.
            logger.LogError(exception, "OTP SMS sağlayıcı hatası");
            var reason = exception is SmsSendException ? exception.Message : exception.GetType().Name;
            await limiter.CompleteAsync(decision.LogId, SmsSendResult.Failed, reason, null, CancellationToken.None);
            return new SmsDispatchResult(SmsDispatchStatus.ProviderFailed);
        }

        runtime.RecordSendDuration(stopwatch.Elapsed);
        await limiter.CompleteAsync(decision.LogId, SmsSendResult.Sent, null, null, CancellationToken.None);
        return new SmsDispatchResult(SmsDispatchStatus.Sent);
    }

    private SmsDispatchResult Denied(UsageDecision decision, string networkKey)
    {
        // Telefon günlüğe yazılmaz. Hizmet geneli koruma (tavan/devre kesici) olası saldırı ya da maliyet sinyalidir:
        // Warning, ama saldırı sırasında günlük şişmesin diye 5 dakikada bir.
        if (SmsUsageRules.IsServiceWide(decision.DeniedRule))
        {
            if (runtime.ShouldAlert($"deny:{decision.DeniedRule}", AlertEvery))
            {
                logger.LogWarning(
                    "SMS gönderimi durduruldu: kural {Rule}. Hizmet geneli koruma devrede; yeni SMS gitmiyor (pencere kayınca ya da koşul düzelince kendiliğinden açılır).",
                    decision.DeniedRule);
            }

            return new SmsDispatchResult(SmsDispatchStatus.Unavailable, decision.RetryAfter, decision.DeniedRule);
        }

        if (decision.DeniedRule is SmsUsageRules.NetworkHour or SmsUsageRules.NetworkDay
            or SmsUsageRules.NetworkPhonesHour or SmsUsageRules.NetworkPhonesDay)
        {
            logger.LogWarning("Ağ SMS eşiğini aştı ve engellendi: kural {Rule}, ağ {Network}", decision.DeniedRule, networkKey);
        }
        else
        {
            logger.LogInformation("OTP SMS engellendi: kural {Rule}", decision.DeniedRule);
        }

        return new SmsDispatchResult(SmsDispatchStatus.Throttled, decision.RetryAfter, decision.DeniedRule);
    }
}
