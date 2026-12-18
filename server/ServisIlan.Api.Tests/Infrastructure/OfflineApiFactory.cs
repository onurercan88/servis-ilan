using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>
/// Veritabanına HİÇ bağlanmayan test sunucusu: gerçek ara katman hattı, MVC ve JSON ayarlarıyla açılır, ama bağlantı dizesi
/// kapalı bir porta bakar ve migration yoktur. Yalnızca veritabanına inmeden biten istekleri (400, 415, 404, ProbeController'ın
/// kendi uçları) sınamak içindir; bir istek yanlışlıkla veritabanına inerse bağlantı hatasıyla (500/503) hemen kırılır.
/// </summary>
public sealed class OfflineApiFactory : WebApplicationFactory<Program>
{
    /// <summary>Sunucunun yazdığı günlükler.</summary>
    public LogCapture Logs { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        builder.UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=offline;Username=offline;Password=offline;Timeout=1;Command Timeout=1");
        builder.UseSetting("Database:MigrateOnStartup", "false");
        builder.UseSetting("Auth:Secret", "test-secret-test-secret-test-secret-0123456789");
        builder.UseSetting("Admin:Phones:0", "5000000000");
        builder.UseSetting("Sms:Provider", "console");
        builder.UseSetting("Sms:UsageLogIntervalMinutes", "0");
        builder.UseSetting("Maintenance:Enabled", "false");
        builder.UseSetting("RateLimit:Enabled", "false");
        builder.UseSetting("Uploads:Path", Path.Combine(Path.GetTempPath(), "servis-ilan-offline-uploads-" + Guid.NewGuid().ToString("N")));

        builder.ConfigureTestServices(services =>
        {
            services.AddControllers().AddApplicationPart(typeof(ApiFactory).Assembly);
            services.AddTransient<IStartupFilter, TestRemoteIpStartupFilter>();
        });
    }
}
