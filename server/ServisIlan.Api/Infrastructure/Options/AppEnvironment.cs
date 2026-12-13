namespace ServisIlan.Api.Infrastructure.Options;

public static class AppEnvironment
{
    public const string Testing = "Testing";

    /// <summary>
    /// Sabit OTP kodu gibi yalnızca yerel kullanım için ayarlara izin veren ortamlar:
    /// Development ve Testing. Diğer her ortam (Production, Staging...) üretim gibi sıkı denetlenir.
    /// </summary>
    public static bool IsRelaxed(this IHostEnvironment environment) =>
        environment.IsDevelopment() || string.Equals(environment.EnvironmentName, Testing, StringComparison.OrdinalIgnoreCase);
}
