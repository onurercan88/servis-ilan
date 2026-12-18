using System.Net;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging;
using Npgsql;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Api;

/// <summary>
/// /healthz önbelleği, kimlik başlığının okunmadığı uçlar ve havuz tükenmesinin 503 olarak bildirilmesi. Veritabanına HİÇ bağlanmayan
/// sunucuyla çalışır (<see cref="OfflineApiFactory"/>): bağlantı kapalı porta gider, istek veritabanına inerse hata verirdi.
/// </summary>
public class PoolPressureOfflineTests(OfflineApiFactory factory) : IClassFixture<OfflineApiFactory>
{
    // 43 karakterlik base64url: BearerTokenHandler'ın biçim denetimini geçer, yani veritabanına sorgu giderdi.
    private const string WellFormedToken = "0123456789012345678901234567890123456789012";

    private static string RandomFileName() => Guid.NewGuid().ToString("N") + ".jpg";

    private static IEnumerable<CapturedLog> HealthLogs(OfflineApiFactory f) =>
        f.Logs.Entries.Where(e => e.Category.EndsWith("DatabaseHealth", StringComparison.Ordinal));

    // ---- /healthz ----

    [Fact]
    public async Task A_burst_of_healthz_requests_during_an_outage_probes_once_and_logs_once()
    {
        // Önbellek 5 sn: başka bir sınıfın ısınmış sonucu karışmasın diye bu sınıfın kendi sunucusu temiz başlar.
        using var own = new OfflineApiFactory();
        var client = own.CreateClient();

        var responses = await Task.WhenAll(Enumerable.Range(0, 60).Select(_ => client.GetAsync("/healthz")));
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("service_unavailable", (await response.ReadErrorAsync()).Code);
        }

        // İkinci dalga (önbellek süresi içinde): yeni yoklama ve yeni günlük satırı yok.
        for (var i = 0; i < 20; i++)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/healthz")).StatusCode);
        }

        var logs = HealthLogs(own).ToList();
        Assert.Single(logs, e => e.Level == LogLevel.Error);
        Assert.DoesNotContain(logs, e => e.Level is LogLevel.Warning or LogLevel.Critical);
    }

    [Fact]
    public async Task Healthz_does_not_read_the_bearer_header_so_a_well_formed_fake_token_costs_no_query()
    {
        factory.Logs.Clear();
        var client = factory.CreateClient().WithToken(WellFormedToken);

        var response = await client.GetAsync("/healthz");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("service_unavailable", (await response.ReadErrorAsync()).Code);

        // Durum kodu tek başına ayırt etmez: /healthz kapalı veritabanında kendisi de 503 verir. Kimlik denetimi çalışsaydı sahte
        // anahtar için kapalı veritabanına SORGU giderdi ve hata ara katmana ulaşırdı (Windows'ta bağlantı reddi ~2 sn sürüp
        // zaman aşımı olarak 503 "Veritabanı zaman aşımı", Linux'ta anında 500 "Yakalanmamış hata"): iki işletim sisteminde de
        // hata ara katmanda günlüğe yazılırdı. Sağlık yoklamasının kendi hatası ise kendi günlüğüne (DatabaseHealth) yazılır.
        Assert.DoesNotContain(factory.Logs.Entries, e => e.Category.EndsWith(nameof(ExceptionHandlingMiddleware), StringComparison.Ordinal));
    }

    // ---- /uploads ----

    [Fact]
    public async Task Serving_an_image_does_not_read_the_bearer_header_and_never_touches_the_database()
    {
        var client = factory.CreateClient().WithToken(WellFormedToken);

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Head })
        {
            using var response = await client.SendAsync(new HttpRequestMessage(method, "/uploads/" + RandomFileName()));
            Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        }

        using var invalidName = await client.GetAsync("/uploads/gecersiz-ad");
        Assert.Equal(HttpStatusCode.NotFound, invalidName.StatusCode);
    }

    [Fact]
    public async Task Control_the_same_header_on_an_ordinary_endpoint_does_reach_the_database()
    {
        // Yukarıdaki iki testin gücünü gösterir: aynı başlık sıradan bir uçta sorgu üretir ve kapalı veritabanında 5xx verir.
        using var response = await factory.CreateClient().WithToken(WellFormedToken).GetAsync("/probe/whoami");

        Assert.True((int)response.StatusCode >= 500, response.StatusCode.ToString());
    }

    // ---- Havuz tükenmesi 503 ----

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Pool_exhaustion_is_503_with_retry_after_even_when_the_query_path_wraps_it(bool wrapped)
    {
        factory.Logs.Clear();

        using var response = await factory.CreateClient().GetAsync($"/probe/pool-timeout?wrapped={wrapped.ToString().ToLowerInvariant()}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("5", Assert.Single(response.Headers.GetValues("Retry-After")));
        var error = await response.ReadErrorAsync();
        Assert.Equal("service_unavailable", error.Code);
        Assert.DoesNotContain("pool", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("42P01")]
    [InlineData("23502")]
    [InlineData("23514")]
    public async Task Genuine_server_side_database_errors_stay_500_without_retry_after(string sqlState)
    {
        using var response = await factory.CreateClient().GetAsync($"/probe/pg-error?state={sqlState}");

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.False(response.Headers.Contains("Retry-After"));
    }

    // ---- Kilitlenme / serileştirme hatası: yeniden denenebilir çakışma, 503 + kısa Retry-After (ESZ-04) ----

    [Theory]
    [InlineData("pg-error", "40P01")]
    [InlineData("pg-error", "40001")]
    [InlineData("db-update-error", "40P01")]
    [InlineData("db-update-error", "40001")]
    public async Task A_deadlock_or_serialization_failure_is_503_with_a_one_second_retry_after_and_one_stackless_warning(string path, string sqlState)
    {
        factory.Logs.Clear();

        using var response = await factory.CreateClient().GetAsync($"/probe/{path}?state={sqlState}");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("1", Assert.Single(response.Headers.GetValues("Retry-After")));
        var error = await response.ReadErrorAsync();
        Assert.Equal("service_unavailable", error.Code);
        Assert.DoesNotContain(sqlState, error.Message);

        var problem = Assert.Single(factory.Logs.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Warning, problem.Level);
        Assert.EndsWith(nameof(ExceptionHandlingMiddleware), problem.Category);
        Assert.Contains("Veritabanı çakışması (yeniden denenebilir)", problem.Message);
        Assert.Contains(sqlState, problem.Message);
        // Havuz/zaman aşımı iletisi bu dala karışmaz; yığın da yazılmaz (beklenen, yeniden denenen bir olay).
        Assert.DoesNotContain("zaman aşımı", problem.Message);
        Assert.DoesNotContain("   at ", problem.Message);
        Assert.DoesNotContain("Exception", problem.Message);
    }

    [Fact]
    public async Task Pool_exhaustion_keeps_its_own_five_second_retry_after_and_timeout_error_record()
    {
        factory.Logs.Clear();

        using var response = await factory.CreateClient().GetAsync("/probe/pool-timeout?wrapped=false");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("5", Assert.Single(response.Headers.GetValues("Retry-After")));
        var problem = Assert.Single(factory.Logs.Entries, e => e.Level >= LogLevel.Warning);
        Assert.Equal(LogLevel.Error, problem.Level);
        Assert.Contains("Veritabanı zaman aşımı", problem.Message);
        Assert.DoesNotContain("çakışması", problem.Message);
    }

    [Fact]
    public void The_conflict_check_recognises_deadlock_and_serialization_failures_even_when_wrapped_and_nothing_else()
    {
        var deadlock = new PostgresException("kilitlenme", "ERROR", "ERROR", PostgresErrorCodes.DeadlockDetected);
        var serialization = new PostgresException("serileştirme", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure);
        Assert.Same(deadlock, ExceptionHandlingMiddleware.RetryableConflict(deadlock));
        Assert.Same(serialization, ExceptionHandlingMiddleware.RetryableConflict(new Microsoft.EntityFrameworkCore.DbUpdateException("yazılamadı", serialization)));
        Assert.Same(deadlock, ExceptionHandlingMiddleware.RetryableConflict(new InvalidOperationException("geçici", deadlock)));

        Assert.Null(ExceptionHandlingMiddleware.RetryableConflict(new InvalidOperationException("başka")));
        Assert.Null(ExceptionHandlingMiddleware.RetryableConflict(new PostgresException("tablo yok", "ERROR", "ERROR", PostgresErrorCodes.UndefinedTable)));
        Assert.Null(ExceptionHandlingMiddleware.RetryableConflict(new PostgresException("çok fazla bağlantı", "FATAL", "FATAL", PostgresErrorCodes.TooManyConnections)));
        Assert.Null(ExceptionHandlingMiddleware.RetryableConflict(new NpgsqlException("havuz", new TimeoutException())));
        // İki denetim birbirini kapsamaz: çakışma "yoğunluk" sayılmaz, yoğunluk da "çakışma".
        Assert.False(ExceptionHandlingMiddleware.IsDatabaseBusy(deadlock));
        Assert.Null(ExceptionHandlingMiddleware.RetryableConflict(new TimeoutException()));
    }

    [Fact]
    public void The_database_busy_check_recognises_pool_and_connection_limit_errors_and_nothing_else()
    {
        var timeout = new NpgsqlException("havuz", new TimeoutException());
        Assert.True(ExceptionHandlingMiddleware.IsDatabaseBusy(timeout));
        Assert.True(ExceptionHandlingMiddleware.IsDatabaseBusy(new InvalidOperationException("geçici", timeout)));
        Assert.True(ExceptionHandlingMiddleware.IsDatabaseBusy(new TimeoutException()));
        Assert.True(ExceptionHandlingMiddleware.IsDatabaseBusy(new PostgresException("çok fazla bağlantı", "FATAL", "FATAL", PostgresErrorCodes.TooManyConnections)));

        Assert.False(ExceptionHandlingMiddleware.IsDatabaseBusy(new InvalidOperationException("başka")));
        Assert.False(ExceptionHandlingMiddleware.IsDatabaseBusy(new NpgsqlException("bağlantı reddedildi", new IOException())));
        Assert.False(ExceptionHandlingMiddleware.IsDatabaseBusy(new PostgresException("serileştirme", "ERROR", "ERROR", PostgresErrorCodes.SerializationFailure)));
    }
}

/// <summary>
/// GET/HEAD /uploads/{ad} için ayrı, geniş IP sınırı (RateLimit:Media). Hız sınırı AÇIK ve küçük sınırlarla (genel 5, görsel 8) kurulan
/// sunucu veritabanına bağlanmaz. Her test kendi sunucusunu kurar: sayaçlar bellekte ve testler birbirine karışmaz.
/// </summary>
public sealed class MediaRateLimitOfflineTests : IDisposable
{
    private readonly OfflineApiFactory root = new();
    private readonly WebApplicationFactory<Program> server;

    public MediaRateLimitOfflineTests() => server = root.WithWebHostBuilder(builder =>
    {
        builder.UseSetting("RateLimit:Enabled", "true");
        builder.UseSetting("RateLimit:General:IpPerMinute", "5");
        builder.UseSetting("RateLimit:Media:IpPerMinute", "8");
    });

    public void Dispose()
    {
        server.Dispose();
        root.Dispose();
    }

    private HttpClient ClientFrom(string ip)
    {
        var client = server.CreateClient();
        client.DefaultRequestHeaders.Add("X-Forwarded-For", ip);
        return client;
    }

    private static string RandomFileName() => Guid.NewGuid().ToString("N") + ".jpg";

    private static async Task AssertRateLimitedAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.TooManyRequests, response.StatusCode);
        Assert.Equal("rate_limited", (await response.ReadErrorAsync()).Code);
        Assert.InRange(int.Parse(Assert.Single(response.Headers.GetValues("Retry-After"))), 1, 3600);
    }

    [Fact]
    public async Task Images_are_limited_by_their_own_generous_limit_and_not_by_the_general_one()
    {
        var client = ClientFrom("198.51.100.10");

        // Genel sınır 5: görsel sınırı (8) ayrı olduğundan 8 istek de geçer (404: dosya yok, ama sınırdan geçti).
        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/" + RandomFileName())).StatusCode);
        }

        await AssertRateLimitedAsync(await client.GetAsync("/uploads/" + RandomFileName()));
    }

    [Fact]
    public async Task Invalid_names_and_head_requests_count_against_the_same_limit()
    {
        var client = ClientFrom("198.51.100.11");

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/gecersiz-ad-" + i)).StatusCode);
        }

        for (var i = 0; i < 3; i++)
        {
            using var head = await client.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/uploads/" + RandomFileName()));
            Assert.Equal(HttpStatusCode.NotFound, head.StatusCode);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/" + RandomFileName())).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/gecersiz-ad-x")).StatusCode);

        await AssertRateLimitedAsync(await client.GetAsync("/uploads/gecersiz-ad-y"));
    }

    [Theory]
    [InlineData("?x=%00")]
    [InlineData("?%00=1")]
    [InlineData("?a=1&b=%00")]
    public async Task A_nul_in_the_query_of_an_image_request_is_still_counted_against_the_image_limit(string query)
    {
        var client = ClientFrom("198.51.100.15");

        // NUL denetimi bu uçta yapılmaz: istek 400 ile hız sınırlayıcıdan ÖNCE bitseydi hiçbir sayaca (ne genel ne görsel) yazılmazdı ve
        // aynı IP sınırsız istek gönderebilirdi. Görsel ucu sorgu dizesini kullanmaz; ad geçerli ama dosya yok: 404.
        // (Yoldaki %00 sınanmaz: yol çözümleyici onu ara katmana gelmeden reddeder; test istemcisi bile istek kuramaz.)
        for (var i = 0; i < 8; i++)
        {
            Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/uploads/" + RandomFileName() + query)).StatusCode);
        }

        await AssertRateLimitedAsync(await client.GetAsync("/uploads/" + RandomFileName() + query));
    }

    [Fact]
    public async Task Image_traffic_does_not_eat_the_general_budget_of_other_endpoints_and_other_ips_are_unaffected()
    {
        var client = ClientFrom("198.51.100.12");
        for (var i = 0; i < 9; i++)
        {
            await client.GetAsync("/uploads/" + RandomFileName());
        }

        // Görsel sınırı doldu ama genel bütçe (5) dokunulmamış.
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/probe/anonymous")).StatusCode);
        }

        await AssertRateLimitedAsync(await client.GetAsync("/probe/anonymous"));

        // Başka IP'nin görselleri etkilenmez.
        Assert.Equal(HttpStatusCode.NotFound, (await ClientFrom("198.51.100.13").GetAsync("/uploads/" + RandomFileName())).StatusCode);
    }

    [Fact]
    public async Task Healthz_stays_exempt_while_the_image_limit_is_exhausted()
    {
        var client = ClientFrom("198.51.100.14");
        for (var i = 0; i < 9; i++)
        {
            await client.GetAsync("/uploads/" + RandomFileName());
        }

        // Veritabanı kapalı olduğundan 503; ama 429 DEĞİL (hız sınırı dışında).
        for (var i = 0; i < 10; i++)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.GetAsync("/healthz")).StatusCode);
        }
    }
}
