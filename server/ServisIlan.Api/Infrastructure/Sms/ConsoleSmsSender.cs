using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Sms;

/// <summary>
/// Geliştirme göndericisi: SMS göndermez. Kodu YALNIZCA Development ortamında günlüğe yazar (telefon maskeli);
/// başka ortamlarda hiçbir şey (telefon ya da kod) günlüğe yazılmaz.
/// </summary>
public sealed class ConsoleSmsSender(ILogger<ConsoleSmsSender> logger, IHostEnvironment environment) : ISmsSender
{
    public Task SendOtpAsync(string phone, string code, CancellationToken cancellationToken)
    {
        if (environment.IsDevelopment())
        {
            logger.LogInformation("[GELİŞTİRME SMS] {Phone} için doğrulama kodu: {Code}", PhoneMask.Mask(phone), code);
        }
        else
        {
            logger.LogWarning("Sms:Provider=console: SMS gönderilmedi (gerçek sağlayıcı yapılandırılmamış).");
        }

        return Task.CompletedTask;
    }
}

public static class SmsProviderSelection
{
    /// <summary>Sms:Provider değerine göre göndericiyi seçer (kayıt anında değil, ilk kullanımda; yapılandırma geç okunur).</summary>
    public static ISmsSender Create(IServiceProvider services)
    {
        var provider = services.GetRequiredService<IOptions<SmsOptions>>().Value.Provider.Trim().ToLowerInvariant();
        return provider switch
        {
            SmsOptions.ProviderVerimor => ActivatorUtilities.CreateInstance<VerimorSmsSender>(services),
            _ => ActivatorUtilities.CreateInstance<ConsoleSmsSender>(services),
        };
    }
}
