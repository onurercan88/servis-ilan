using Microsoft.Extensions.Options;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Features.Demo;

/// <summary>
/// Demo veri. Seed:Demo=true iken açılışta, istemcideki mock veriyle (lib/repositories/mock/mock_seed.dart) aynı hesaplar ve
/// ilanlar yüklenir; Flutter uygulaması --dart-define=USE_API=true ile yerel sunucuya karşı demo verisiyle çalışır.
/// YALNIZCA Development ve Testing: sabit telefonlar (5000000001...) ve herkesin bildiği kodla girilebilen hesaplar üretimde olmamalı.
/// </summary>
public sealed class DemoOptions
{
    public const string Section = "Seed";

    /// <summary>Ortam değişkeni: Seed__Demo=true.</summary>
    public bool Demo { get; set; }
}

internal sealed class DemoOptionsValidator(IHostEnvironment environment) : IValidateOptions<DemoOptions>
{
    public ValidateOptionsResult Validate(string? name, DemoOptions options) =>
        options.Demo && !environment.IsRelaxed()
            ? ValidateOptionsResult.Fail("Seed:Demo yalnızca Development ve Testing ortamında açılabilir (üretimde sabit telefonlu demo hesaplar olmamalı).")
            : ValidateOptionsResult.Success;
}
