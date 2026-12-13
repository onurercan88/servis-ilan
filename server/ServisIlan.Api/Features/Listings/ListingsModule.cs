using Microsoft.Extensions.Options;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlanlar özelliğinin DI kaydı: ilan CRUD ve yaşam döngüsü, arama, favoriler, firma profili, şikâyet ve telefon açma sınırları.
/// Seçenekler Abuse:Listings bölümündedir (ListingLimitsOptions).
/// </summary>
public static class ListingsModule
{
    public static IServiceCollection AddListingsFeature(this IServiceCollection services, IConfiguration config)
    {
        services.AddOptions<ListingLimitsOptions>().Bind(config.GetSection(ListingLimitsOptions.Section)).ValidateOnStart();
        services.AddSingleton<IValidateOptions<ListingLimitsOptions>, ListingLimitsOptionsValidator>();

        services.AddScoped<ListingService>();
        services.AddScoped<ListingSearchService>();
        services.AddScoped<CompanyService>();
        services.AddScoped<FavoritesService>();
        services.AddScoped<UserBlockService>();
        services.AddScoped<SavedSearchService>();
        services.AddScoped<SavedSearchAlerts>();
        services.AddScoped<ContactRevealGuard>();
        return services;
    }
}
