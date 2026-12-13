using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Features.Demo;

/// <summary>
/// Demo verinin DI kaydı ve açılış adımı. Tohumlama migration'dan SONRA ve sunucu istek almaya başlamadan ÖNCE çalışır
/// (Program.cs: InitializeServisIlanAsync'ten sonra); böylece sağlık denetimi geçtiğinde demo hesaplar hazırdır.
/// </summary>
public static class DemoModule
{
    public static IServiceCollection AddDemoFeature(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<DemoOptions>().Bind(config.GetSection(DemoOptions.Section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<DemoOptions>, DemoOptionsValidator>();
        services.AddScoped<DemoSeeder>();
        return services;
    }

    /// <summary>Seed:Demo kapalıysa hiçbir şey yapmaz. Açıksa demo veriyi eksik olduğu kadarıyla yükler (tekrar çalıştırmak zararsızdır).</summary>
    public static async Task SeedDemoDataAsync(this WebApplication app)
    {
        if (!app.Services.GetRequiredService<IOptions<DemoOptions>>().Value.Demo)
        {
            return;
        }

        await using var scope = app.Services.CreateAsyncScope();
        var result = await scope.ServiceProvider.GetRequiredService<DemoSeeder>().SeedAsync();
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Demo").LogInformation(
            "Demo veri hazır: {Users} yeni hesap, {Listings} yeni ilan, {Refreshed} ilanın tarihi yenilendi, {Notifications} yeni bildirim.",
            result.NewUsers, result.NewListings, result.RefreshedListings, result.NewNotifications);
    }
}
