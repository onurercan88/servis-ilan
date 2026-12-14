using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Http;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.RateLimiting;

namespace ServisIlan.Api.Infrastructure;

public static class WebApplicationExtensions
{
    private static readonly TimeSpan MigrationCommandTimeout = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Açılış: (1) yapılandırmayı doğrular (hata varsa anlaşılır mesajla açılmaz), (2) istenmişse migration uygular.
    /// Doğrulama migration'dan ÖNCE yapılır ki geçersiz ayarla veritabanına dokunulmasın.
    /// </summary>
    public static async Task InitializeServisIlanAsync(this WebApplication app)
    {
        app.Services.GetRequiredService<IStartupValidator>().Validate();

        var logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Startup");
        if (!app.Environment.IsDevelopment() &&
            string.Equals(app.Services.GetRequiredService<IOptions<SmsOptions>>().Value.Provider, SmsOptions.ProviderConsole, StringComparison.OrdinalIgnoreCase))
        {
            logger.LogWarning("Sms:Provider=console: doğrulama SMS'i gönderilmez; yalnızca Auth:ReviewAccounts girebilir.");
        }

        if (string.Equals(app.Services.GetRequiredService<IOptions<SmsOptions>>().Value.Provider.Trim(), SmsOptions.ProviderVerimor, StringComparison.OrdinalIgnoreCase) &&
            app.Services.GetRequiredService<IOptions<AuthOptions>>().Value.HasFixedOtpCode)
        {
            logger.LogWarning("Auth:FixedOtpCode dolu: kod sabittir, Sms:Provider=verimor olsa da SMS GÖNDERİLMEZ.");
        }

        if (app.Services.GetRequiredService<IOptions<DatabaseOptions>>().Value.MigrateOnStartup)
        {
            await using var scope = app.Services.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<AppDbContext>().Database;
            // İstekler için konan kısa komut zaman aşımı migration'a uygulanmaz: dolu tabloda indeks ya da veri taşıma uzun sürebilir.
            database.SetCommandTimeout(MigrationCommandTimeout);
            await database.MigrateAsync();
            logger.LogInformation("Veritabanı migration'ları uygulandı.");
        }
    }

    /// <summary>
    /// Ara katman sırası ÖNEMLİDİR: yönlendirici başlıkları (gerçek IP) -> hata yakalama -> durum sayfaları ->
    /// yönlendirme -> gövde sınırı -> CORS -> erken hız sınırı (kimlikten önce) -> 404/405 -> kimlik -> zaman aşımı ->
    /// adlandırılmış hız sınırları (kullanıcı bilinir) -> yetki. HTTPS yönlendirmesi YOKTUR: TLS Caddy'de biter.
    /// </summary>
    public static WebApplication UseServisIlanPipeline(this WebApplication app)
    {
        app.UseForwardedHeaders();
        app.UseMiddleware<ExceptionHandlingMiddleware>();
        // Gövdesiz 4xx/5xx yanıtlara (bilinmeyen rota 404, 405, 415...) { code, message } yazar.
        app.UseStatusCodePages(context => ErrorResponses.WriteAsync(context.HttpContext, context.HttpContext.Response.StatusCode));
        app.UseRouting();
        app.UseMiddleware<RequestSizeLimitMiddleware>();
        if (app.Configuration.GetSection($"{CorsSettings.Section}:AllowedOrigins").GetChildren().Any())
        {
            app.UseCors();
        }

        app.UseMiddleware<EarlyRateLimitMiddleware>();
        app.UseMiddleware<UnmatchedRequestMiddleware>();
        app.UseAuthentication();
        app.UseRequestTimeouts();
        app.UseRateLimiter();
        app.UseAuthorization();
        return app;
    }

    public static WebApplication MapServisIlanEndpoints(this WebApplication app)
    {
        app.MapControllers();
        app.MapHealth();
        return app;
    }
}
