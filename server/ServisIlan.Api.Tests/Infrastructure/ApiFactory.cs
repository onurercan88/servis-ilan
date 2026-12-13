using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Npgsql;
using ServisIlan.Api.Infrastructure.Sms;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>
/// Test sunucusu. Her örnek (yani her test sınıfı, IClassFixture ile) KENDİ veritabanını (test_&lt;guid&gt;)
/// oluşturur, migration'ları açılışta uygular ve bitince DROP DATABASE ... WITH (FORCE) yapar.
/// Bağlantı: TEST_DB_CONNECTION ortam değişkeni (sunucu bağlantısı; Database alanı yok sayılır) ya da
/// yerel geliştirme kapsayıcısı (localhost:54329). Ortam "Testing"; SMS FakeSmsSender; saat TestClock.
///
/// Varsayılan ayar GEVŞEKTİR (HTTP hız sınırı kapalı, SMS sınırları çok yüksek, bakım işi kapalı).
/// Sınırları sınayan testler <see cref="RateLimitApiFactory"/>, <see cref="StrictAbuseApiFactory"/> ya da
/// <see cref="ConfiguredApiFactory"/> kullanır. Giriş yardımcısı LoginAsync(phone) Kimlik özelliği
/// yazılınca eklenecek; o zamana kadar <see cref="TestData.SeedUserAsync"/> kullanın.
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    private const string LocalServer = "Host=localhost;Port=54329;Username=postgres;Password=dev_only_pw";
    private int dropped;

    public ApiFactory()
        : this(null)
    {
    }

    /// <summary>
    /// <paramref name="restartOf"/> doluysa AYNI veritabanında yeni bir sunucu açar (uygulama yeniden başlatma benzetimi:
    /// sayaçlar veritabanında olduğundan korunmalıdır). Veritabanı ilk fabrikaya aittir; bu fabrika silmez. Saat kaldığı yerden devam eder.
    /// </summary>
    protected ApiFactory(ApiFactory? restartOf)
    {
        var server = new NpgsqlConnectionStringBuilder(Environment.GetEnvironmentVariable("TEST_DB_CONNECTION") ?? LocalServer);
        DatabaseName = restartOf?.DatabaseName ?? "test_" + Guid.NewGuid().ToString("N");
        // Yoğun paralel başlatmada bağlantı kurma süresi uzayabilir: varsayılan 15 sn yerine 60 sn.
        server.Timeout = 60;
        server.Database = "postgres";
        ServerConnectionString = server.ConnectionString;
        server.Database = DatabaseName;
        server.MaxPoolSize = 60;
        ConnectionString = server.ConnectionString;

        if (restartOf is not null)
        {
            ownsDatabase = false;
            Clock.Set(restartOf.Clock.GetUtcNow());
            return;
        }

        using var connection = new NpgsqlConnection(ServerConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{DatabaseName}\"";
        command.ExecuteNonQuery();
    }

    private readonly bool ownsDatabase = true;

    public string DatabaseName { get; }

    public string ConnectionString { get; }

    private string ServerConnectionString { get; }

    /// <summary>Bu fabrikanın yükleme klasörü (Uploads:Path); Dispose'ta silinir.</summary>
    public string UploadsPath { get; } = Path.Combine(Path.GetTempPath(), "servis-ilan-test-uploads-" + Guid.NewGuid().ToString("N"));

    public TestClock Clock { get; } = new();

    public FakeSmsSender Sms { get; } = new();

    /// <summary>Sunucunun yazdığı günlükler.</summary>
    public LogCapture Logs { get; } = new();

    protected virtual string EnvironmentName => "Testing";

    /// <summary>Varsayılan (gevşek) test ayarları; alt sınıflar anahtarları değiştirir.</summary>
    protected virtual void ConfigureSettings(IDictionary<string, string?> settings)
    {
        settings["ConnectionStrings:Default"] = ConnectionString;
        settings["Database:MigrateOnStartup"] = "true";
        settings["Auth:Secret"] = "test-secret-test-secret-test-secret-0123456789";
        settings["Admin:Phones:0"] = "5000000000";
        settings["Sms:Provider"] = "console";
        settings["Maintenance:Enabled"] = "false";
        settings["RateLimit:Enabled"] = "false";

        // SMS sınırları fiilen kapalı: giriş yapan testler art arda kod isteyebilsin.
        settings["Abuse:Sms:PhonePerHour"] = "100000";
        settings["Abuse:Sms:PhonePerDay"] = "100000";
        settings["Abuse:Sms:PhonePerNetworkPerDay"] = "100000";
        settings["Abuse:Sms:ResendCooldownSeconds"] = "0";
        settings["Abuse:Sms:NetworkPerHour"] = "100000";
        settings["Abuse:Sms:NetworkPerDay"] = "100000";
        settings["Abuse:Sms:NetworkDistinctPhonesPerHour"] = "100000";
        settings["Abuse:Sms:NetworkDistinctPhonesPerDay"] = "100000";
        settings["Abuse:Sms:PhonePer5Minutes"] = "100000";
        settings["Sms:HourlyLimit"] = "1000000";
        settings["Sms:DailyLimit"] = "1000000";
        settings["Sms:CircuitBreaker:MinRequests"] = "1000000";
        settings["Sms:UsageLogIntervalMinutes"] = "0";
        settings["Abuse:Quotas:ListingCreatePerDay"] = "100000";
        settings["Abuse:Quotas:ReportPerDay"] = "100000";
        settings["Abuse:Quotas:ContactRevealPerDay"] = "100000";
        settings["Abuse:Quotas:UploadPerDay"] = "100000";
        settings["Abuse:Quotas:AnonymousUploadPerNetworkPerDay"] = "100000";
        settings["Abuse:Quotas:OtpVerifyPerPhonePerHour"] = "100000";
        settings["Abuse:Quotas:UploadPerNetworkPerDay"] = "100000";
        settings["Abuse:Quotas:UploadBytesPerNetworkPerDay"] = "2000000000";
        settings["Abuse:Quotas:UploadBytesPerUserTotal"] = "2000000000";
        settings["Abuse:Quotas:RegisterPerNetworkPerDay"] = "100000";
        // Her fabrikanın kendi yükleme klasörü: testler birbirinin dosyasını görmez, kapanışta silinir.
        settings["Uploads:Path"] = UploadsPath;
    }

    private readonly object hostLock = new();
    private Microsoft.Extensions.Hosting.IHost? host;

    /// <summary>
    /// Sunucu tembel başlar; 20 paralel görev ilk kez Services'a dokunursa her biri ayrı sunucu kurup AYNI ANDA migration
    /// uygulamaya çalışırdı ("column already exists"). Tek sunucu, kilit altında kurulur.
    /// </summary>
    protected override Microsoft.Extensions.Hosting.IHost CreateHost(Microsoft.Extensions.Hosting.IHostBuilder builder)
    {
        lock (hostLock)
        {
            return host ??= base.CreateHost(builder);
        }
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment(EnvironmentName);
        builder.ConfigureLogging(logging => logging.AddProvider(Logs));

        var settings = new Dictionary<string, string?>();
        ConfigureSettings(settings);
        foreach (var (key, value) in settings)
        {
            // Boş (null) değer "anahtar yok" anlamına gelir.
            builder.UseSetting(key, value);
        }

        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<TimeProvider>();
            services.AddSingleton<TimeProvider>(Clock);
            services.RemoveAll<ISmsSender>();
            services.AddSingleton<ISmsSender>(Sms);
            services.AddControllers().AddApplicationPart(typeof(ApiFactory).Assembly);
            services.AddTransient<Microsoft.AspNetCore.Hosting.IStartupFilter, TestRemoteIpStartupFilter>();
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            DropDatabase();
            DeleteUploads();
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        DropDatabase();
        DeleteUploads();
        GC.SuppressFinalize(this);
    }

    private void DeleteUploads()
    {
        try
        {
            if (Directory.Exists(UploadsPath))
            {
                Directory.Delete(UploadsPath, recursive: true);
            }
        }
        catch (IOException)
        {
            // Geçici klasör; silinemezse işletim sistemi temizler.
        }
    }

    private void DropDatabase()
    {
        if (!ownsDatabase || Interlocked.Exchange(ref dropped, 1) == 1)
        {
            return;
        }

        try
        {
            NpgsqlConnection.ClearAllPools();
            using var connection = new NpgsqlConnection(ServerConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"DROP DATABASE IF EXISTS \"{DatabaseName}\" WITH (FORCE)";
            command.ExecuteNonQuery();
        }
        catch (Exception exception)
        {
            // Temizlik hatası testi düşürmesin ama sessiz de kalmasın.
            Console.Error.WriteLine($"Test veritabanı silinemedi ({DatabaseName}): {exception.Message}");
        }
    }
}

/// <summary>Gerçek (varsayılan) kötüye kullanım eşikleriyle çalışır; HTTP hız sınırı kapalı. SMS/kota testleri için.</summary>
public class StrictAbuseApiFactory : ApiFactory
{
    public StrictAbuseApiFactory()
        : base(null)
    {
    }

    protected StrictAbuseApiFactory(ApiFactory? restartOf)
        : base(restartOf)
    {
    }

    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        foreach (var key in settings.Keys.Where(k => k.StartsWith("Abuse:", StringComparison.Ordinal) || k.StartsWith("Sms:HourlyLimit", StringComparison.Ordinal)
            || k.StartsWith("Sms:DailyLimit", StringComparison.Ordinal) || k.StartsWith("Sms:CircuitBreaker", StringComparison.Ordinal)).ToList())
        {
            // Anahtarı kaldır: appsettings.json'daki gerçek varsayılanlar geçerli olsun.
            settings.Remove(key);
        }
    }
}

/// <summary>HTTP hız sınırı AÇIK ve küçük sınırlarla: 429 davranışını sınamak için.</summary>
public class RateLimitApiFactory : ApiFactory
{
    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        settings["RateLimit:Enabled"] = "true";
        settings["RateLimit:General:IpPerMinute"] = "40";
        settings["RateLimit:OtpRequest:IpPerHour"] = "4";
        settings["RateLimit:OtpVerify:IpPerMinute"] = "3";
        settings["RateLimit:Contact:UserPerMinute"] = "2";
        settings["RateLimit:Contact:UserPerHour"] = "3";
        settings["RateLimit:Upload:IpPerMinute"] = "2";
        settings["RateLimit:Writes:UserPerMinute"] = "3";
    }
}

/// <summary>Ortam adı ve ayarlar kurucuyla verilir (yapılandırma doğrulama testleri). IClassFixture olarak KULLANILMAZ.</summary>
public sealed class ConfiguredApiFactory(string environment, Action<IDictionary<string, string?>>? configure = null) : ApiFactory
{
    protected override string EnvironmentName => environment;

    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        configure?.Invoke(settings);
    }
}

/// <summary>
/// TestServer'da RemoteIpAddress boştur; üretimdeki gibi (Caddy -> API) davranış için varsayılan loopback yapar.
/// "X-Test-Remote-Ip" başlığı doğrudan bağlanan adresi taklit eder (güvenilmeyen istemci denemesi için).
/// </summary>
internal sealed class TestRemoteIpStartupFilter : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        app.Use(async (context, nextMiddleware) =>
        {
            context.Connection.RemoteIpAddress = context.Request.Headers.TryGetValue("X-Test-Remote-Ip", out var value)
                ? IPAddress.Parse(value.ToString())
                : IPAddress.Loopback;
            await nextMiddleware();
        });
        next(app);
    };
}

/// <summary>
/// GERÇEK Kestrel üzerinde çalışır (TestServer'da Kestrel sınırları ve zaman aşımları işlemez): parçalı gövde sınırı,
/// başlık boyutu, sunucu başlığı gibi ağ katmanı korumalarını sınamak için. Rastgele yerel portta dinler.
/// </summary>
public sealed class KestrelApiFactory : ApiFactory
{
    public KestrelApiFactory()
    {
        UseKestrel(0);
        StartServer();
    }

    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        // Küçük sınır: testler büyük gövde üretmeden sınırı aşabilsin.
        settings["Abuse:Http:JsonMaxBytes"] = "2048";
    }
}
/// <summary>
/// Gerçek eşiklerle (StrictAbuseApiFactory) ve ek ayarlarla çalışır. <see cref="Restart"/> AYNI veritabanında yeni bir sunucu açar
/// (süreç yeniden başlatma): sayaçlar bellekte değil PostgreSQL'de olduğundan korunmalıdır. IClassFixture olarak KULLANILMAZ.
/// </summary>
public sealed class StrictConfiguredApiFactory : StrictAbuseApiFactory
{
    private readonly Action<IDictionary<string, string?>>? configure;

    public StrictConfiguredApiFactory(Action<IDictionary<string, string?>>? configure = null)
    {
        this.configure = configure;
    }

    private StrictConfiguredApiFactory(StrictConfiguredApiFactory original)
        : base(original)
    {
        configure = original.configure;
    }

    public StrictConfiguredApiFactory Restart() => new(this);

    protected override void ConfigureSettings(IDictionary<string, string?> settings)
    {
        base.ConfigureSettings(settings);
        configure?.Invoke(settings);
    }
}
