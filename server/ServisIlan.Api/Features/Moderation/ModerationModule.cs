using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Onay akışının DI kaydı: onay kuyruğu ve karar, yönetici uçları (yetkili listesi, kullanıcı arama, moderatör yetkisi), bildirimler
/// (yazma yolu <see cref="INotificationService"/>, okuma yolu <see cref="NotificationFeedService"/>) ve "süresi dolmak üzere" bildirim işi.
/// Seçenekler: Abuse:Moderation (<see cref="ModerationLimitsOptions"/>) ve Notifications (<see cref="NotificationOptions"/>).
/// </summary>
public static class ModerationModule
{
    public static IServiceCollection AddModerationFeature(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<ModerationLimitsOptions>().Bind(config.GetSection(ModerationLimitsOptions.Section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ModerationLimitsOptions>, ModerationLimitsOptionsValidator>();
        services.AddOptions<NotificationOptions>().Bind(config.GetSection(NotificationOptions.Section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<NotificationOptions>, NotificationOptionsValidator>();

        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<NotificationFeedService>();
        services.AddScoped<ModerationService>();
        services.AddScoped<ReportReviewService>();
        services.AddScoped<ReviewSightings>();
        services.AddScoped<StaffAdminService>();

        services.AddScoped<ExpiryNotificationJob>();
        services.AddHostedService<ExpiryNotificationService>();
        return services;
    }
}
