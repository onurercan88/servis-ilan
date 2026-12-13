using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Sms;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// Kimlik özelliğinin DI kaydı: OTP isteği/doğrulama, giriş, üyelik, kullanıcı hesabı, dosya yükleme ve SMS göndericisi.
/// Ortak altyapı (token işleyici, ICurrentUser, ISmsDispatcher, IUsageLimiter...) Infrastructure'dadır.
/// </summary>
public static class AuthModule
{
    public static IServiceCollection AddAuthFeature(this IServiceCollection services, IConfiguration config)
    {
        services.AddScoped<OtpService>();
        services.AddScoped<AuthService>();
        services.AddScoped<AccountService>();
        services.AddScoped<FileUploadService>();

        // Dosya depolama (şimdilik yerel disk) ve adres/görsel doğrulama (diğer özellikler de IUploadedImages kullanır).
        services.AddSingleton<IFileStore, LocalFileStore>();
        services.AddScoped<IUploadUrls, UploadUrls>();
        services.AddScoped<IUploadedImages, UploadedImages>();
        services.AddScoped<UnattachedFileCleanup>();
        services.AddHostedService<UnattachedFileCleanupService>();

        // SMS: gerçek sağlayıcının HTTP istemcisi (adres ve zaman aşımı gönderici içindedir) ve kullanım raporu.
        services.AddHttpClient(VerimorSmsSender.ClientName);
        services.AddScoped<ISmsUsageReporter, SmsUsageReporter>();
        services.AddSingleton<SmsUsageLogger>();
        services.AddHostedService<SmsUsageLogService>();
        return services;
    }
}
