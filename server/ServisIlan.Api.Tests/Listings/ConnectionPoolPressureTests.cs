using System.Diagnostics;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>
/// Bağlantı havuzu baskısı (BIZ-02 / INP-11 / RL-10). Açık işlem bağlantıyı tutarken kota sayacı havuzdan İKİNCİ bağlantı isterse,
/// havuzdan fazla eşzamanlı istek birbirini bekleyip kilitlenirdi. Artık kota sayaçları işlemin kendi bağlantısında çalışır.
/// Bu sınıf VERİTABANI gerektirir.
///
/// Çalıştırma (veritabanı sunucusu için TEST_DB_CONNECTION):
/// <c>dotnet test ServisIlan.Api.Tests -c Release --no-build --nologo --filter "FullyQualifiedName~ConnectionPoolPressureTests" --blame-hang-timeout 5m</c>
/// </summary>
public class ConnectionPoolPressureTests(ConnectionPoolPressureTests.TenConnectionsFactory factory) : IClassFixture<ConnectionPoolPressureTests.TenConnectionsFactory>
{
    /// <summary>Havuz 10 bağlantı, bekleme 5 sn: kilitlenme olsaydı istekler 5 sn sonra 503 verirdi.</summary>
    public sealed class TenConnectionsFactory : ListingsApiFactory
    {
        protected override void ConfigureSettings(IDictionary<string, string?> settings)
        {
            base.ConfigureSettings(settings);
            settings["ConnectionStrings:Default"] = new NpgsqlConnectionStringBuilder(ConnectionString) { MaxPoolSize = 10, Timeout = 5 }.ConnectionString;
        }
    }

    private const int Concurrency = 30;

    [Fact]
    public async Task Thirty_concurrent_listing_creates_on_a_pool_of_ten_all_complete_without_deadlock()
    {
        var actors = new List<Actor>();
        for (var i = 0; i < Concurrency; i++)
        {
            actors.Add(await factory.ActorAsync(UserRole.Company));
        }

        var clock = Stopwatch.StartNew();
        var responses = await Task.WhenAll(actors.Select(actor =>
            actor.Client.CreateAsync(ListingTestSupport.Request(ListingType.DriverWanted))));
        clock.Stop();

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.Created, response.StatusCode));
        // Kilitlenme olsaydı havuz bekleme süresi (5 sn) dolar ve en az bir istek 503 alırdı; sağlıklı akışta saniyeler sürmez.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"Eşzamanlı ilan oluşturma {clock.Elapsed.TotalSeconds:F1} sn sürdü");
        Assert.Equal(Concurrency, await factory.WithDbAsync(db => db.Listings.CountAsync(l => actors.Select(a => a.UserId).Contains(l.OwnerId))));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Thirty_concurrent_contact_reveals_on_a_pool_of_ten_all_complete_and_each_is_counted_once()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var listingId = await factory.SeedListingAsync(owner.UserId);
        var viewers = new List<Actor>();
        for (var i = 0; i < Concurrency; i++)
        {
            viewers.Add(await factory.ActorAsync(UserRole.Driver));
        }

        var responses = await Task.WhenAll(viewers.Select(viewer => viewer.Client.GetAsync($"/api/listings/{listingId}/contact")));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        foreach (var viewer in viewers)
        {
            var subject = await factory.QuotaSubjectAsync(viewer.UserId);
            var days = await factory.WithDbAsync(db => db.UsageCounters.AsNoTracking()
                .Where(c => c.Bucket == "contact.user.day" && c.Subject == subject)
                .SumAsync(c => c.Count));
            Assert.Equal(1, days);
        }

        foreach (var response in responses)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task Thirty_concurrent_updates_on_a_pool_of_ten_all_complete_without_deadlock()
    {
        var owners = new List<Actor>();
        var listings = new List<Guid>();
        for (var i = 0; i < Concurrency; i++)
        {
            var owner = await factory.ActorAsync(UserRole.Company);
            owners.Add(owner);
            listings.Add(await factory.SeedListingAsync(owner.UserId));
        }

        var responses = await Task.WhenAll(owners.Select((owner, index) =>
        {
            var body = ListingTestSupport.Request(ListingType.DriverWanted);
            return owner.Client.PutJsonAsync($"/api/listings/{listings[index]}", body);
        }));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}

/// <summary>
/// Havuz TEK bağlantı: açık işlemi olan bir bağlamda kota sayacı ikinci bağlantı isteseydi 3 sn sonra havuz zaman aşımıyla düşerdi.
/// İşlemin kendi bağlamını alan aşırı yüklemeler bu havuzda bile çalışmalıdır ve işlemle birlikte geri alınır. VERİTABANI gerektirir.
///
/// Çalıştırma: <c>dotnet test ServisIlan.Api.Tests -c Release --no-build --nologo --filter "FullyQualifiedName~QuotaOnTransactionConnectionTests" --blame-hang-timeout 5m</c>
/// </summary>
public class QuotaOnTransactionConnectionTests(QuotaOnTransactionConnectionTests.SingleConnectionFactory factory) : IClassFixture<QuotaOnTransactionConnectionTests.SingleConnectionFactory>
{
    public sealed class SingleConnectionFactory : ListingsApiFactory
    {
        protected override void ConfigureSettings(IDictionary<string, string?> settings)
        {
            base.ConfigureSettings(settings);
            settings["ConnectionStrings:Default"] = new NpgsqlConnectionStringBuilder(ConnectionString) { MaxPoolSize = 1, Timeout = 3 }.ConnectionString;
        }
    }

    private static readonly TimeSpan Day = TimeSpan.FromDays(1);

    private IQuotaCounter Counter => factory.Services.GetRequiredService<IQuotaCounter>();

    private AppDbContext NewContext() => factory.Services.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext();

    private static string Subject() => Guid.NewGuid().ToString("N");

    [Fact]
    public async Task Counters_run_on_the_open_transaction_connection_and_do_not_need_a_second_one()
    {
        var subject = Subject();
        await using var db = NewContext();
        await using var transaction = await db.Database.BeginTransactionAsync();

        // Havuzdaki tek bağlantıyı işlem tutuyor: ikinci bir bağlantı gerekseydi 3 sn sonra zaman aşımıyla düşerdi.
        Assert.True((await Counter.TryConsumeAsync(db, "pool.test", subject, Day, 2)).Allowed);
        Assert.Equal(1, await Counter.PeekAsync(db, "pool.test", subject, Day));
        Assert.True((await Counter.TryConsumeAsync(db, "pool.test", subject, Day, 2)).Allowed);
        Assert.False((await Counter.TryConsumeAsync(db, "pool.test", subject, Day, 2)).Allowed);
        await transaction.CommitAsync();

        Assert.Equal(2, await Counter.PeekAsync("pool.test", subject, Day));
    }

    [Fact]
    public async Task A_rolled_back_transaction_takes_its_counter_consumption_with_it()
    {
        var subject = Subject();
        await using (var db = NewContext())
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            Assert.True((await Counter.TryConsumeAsync(db, "pool.rollback", subject, Day, 1)).Allowed);
            await transaction.RollbackAsync();
        }

        Assert.Equal(0, await Counter.PeekAsync("pool.rollback", subject, Day));
        Assert.True((await Counter.TryConsumeAsync("pool.rollback", subject, Day, 1)).Allowed);
    }

    [Fact]
    public async Task Without_a_transaction_the_overloads_behave_like_the_connection_per_call_methods()
    {
        var subject = Subject();
        await using var db = NewContext();

        Assert.True((await Counter.TryConsumeAsync(db, "pool.plain", subject, Day, 1)).Allowed);
        Assert.False((await Counter.TryConsumeAsync(db, "pool.plain", subject, Day, 1)).Allowed);
        Assert.Equal(1, await Counter.PeekAsync(db, "pool.plain", subject, Day));
        Assert.Equal(1, await Counter.PeekAsync("pool.plain", subject, Day));
    }

    [Fact]
    public async Task A_listing_is_created_and_a_contact_revealed_even_with_a_pool_of_one_connection()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        using var created = await owner.Client.CreateAsync(ListingTestSupport.Request(ListingType.DriverWanted));
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);

        var listingId = await factory.SeedListingAsync(owner.UserId);
        var viewer = await factory.ActorAsync(UserRole.Driver);
        using var contact = await viewer.Client.GetAsync($"/api/listings/{listingId}/contact");
        Assert.Equal(HttpStatusCode.OK, contact.StatusCode);
    }
}

/// <summary>
/// OTP sınır denetimi kapısı (OTP-04 / BIZ-10): tek genel advisory kilidi bekleyen istekler havuzdan bağlantı tutardı. Kapı bunu
/// MaxConcurrentChecks ile sınırlar; fazlası bağlantısız bekler ve süre dolunca 503 sms_unavailable + Retry-After alır.
/// Bu sınıf VERİTABANI gerektirir.
///
/// Çalıştırma: <c>dotnet test ServisIlan.Api.Tests -c Release --no-build --nologo --filter "FullyQualifiedName~OtpGatePoolTests" --blame-hang-timeout 5m</c>
/// </summary>
public class OtpGatePoolTests(OtpGatePoolTests.GatedFactory factory) : IClassFixture<OtpGatePoolTests.GatedFactory>
{
    /// <summary>Havuz 10, kapı 2, bekleme 2 sn.</summary>
    public sealed class GatedFactory : ListingsApiFactory
    {
        protected override void ConfigureSettings(IDictionary<string, string?> settings)
        {
            base.ConfigureSettings(settings);
            settings["ConnectionStrings:Default"] = new NpgsqlConnectionStringBuilder(ConnectionString) { MaxPoolSize = 10, Timeout = 5 }.ConnectionString;
            settings["Abuse:Sms:MaxConcurrentChecks"] = "2";
            settings["Abuse:Http:DbCommandTimeoutSeconds"] = "2";
        }
    }

    [Fact]
    public async Task A_flood_of_otp_requests_behind_a_held_global_lock_leaves_the_pool_free_and_ends_in_503_with_retry_after()
    {
        // Genel advisory kilidi test tutuyor: bütün denetimler bu kilidi bekler (gerçekte yavaş bir işlem gibi).
        await using var holder = new NpgsqlConnection(factory.ConnectionString);
        await holder.OpenAsync();
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_lock(hashtextextended('sms:global', 0))", holder))
        {
            await command.ExecuteNonQueryAsync();
        }

        var flood = Enumerable.Range(0, 60)
            .Select(_ => factory.ClientFrom().OtpAsync(TestData.NewPhone()))
            .ToList();

        // Sel sürerken sıradan bir okuma havuz bulabilmelidir (denetimlerde en çok 2 bağlantı bekler).
        await Task.Delay(500);
        using var browse = await factory.Anonymous().GetAsync("/api/listings");
        Assert.Equal(HttpStatusCode.OK, browse.StatusCode);

        // Kilidi bekleyen 2 denetim komut zaman aşımıyla (2 sn), kapıda bekleyenler bekleme süresiyle, fazlası hemen düşer: hepsi 503.
        var responses = await Task.WhenAll(flood);
        await using (var release = new NpgsqlCommand("SELECT pg_advisory_unlock(hashtextextended('sms:global', 0))", holder))
        {
            await release.ExecuteNonQueryAsync();
        }

        var smsUnavailable = 0;
        foreach (var response in responses)
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.NotNull(response.RetryAfterSeconds());
            if ((await response.ReadErrorAsync()).Code == "sms_unavailable")
            {
                smsUnavailable++;
            }

            response.Dispose();
        }

        // Kilidi tutan 2 istek DB zaman aşımıyla (service_unavailable) biter; geri kalan 58'i kapı reddeder.
        Assert.True(smsUnavailable >= 50, $"sms_unavailable sayısı {smsUnavailable}");
        Assert.Equal(0, factory.Sms.Count);
    }

    [Fact]
    public async Task Requests_pass_normally_when_nothing_holds_the_lock()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => factory.ClientFrom().OtpAsync(TestData.NewPhone())));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.NoContent, response.StatusCode));
        foreach (var response in responses)
        {
            response.Dispose();
        }
    }
}

/// <summary>
/// Görsel sunma ucunun ayrı IP sınırı (RL-03): küçük sınırla gerçek dosya sunulur, sınır aşılınca 429 gelir, genel sınır ve başka IP
/// etkilenmez. VERİTABANI gerektirir (ApiFactory); DB'siz karşılığı <c>MediaRateLimitOfflineTests</c>'tir.
///
/// Çalıştırma: <c>dotnet test ServisIlan.Api.Tests -c Release --no-build --nologo --filter "FullyQualifiedName~MediaLimitWithRealFilesTests" --blame-hang-timeout 5m</c>
/// </summary>
public class MediaLimitWithRealFilesTests(MediaLimitWithRealFilesTests.SmallMediaFactory factory) : IClassFixture<MediaLimitWithRealFilesTests.SmallMediaFactory>
{
    public sealed class SmallMediaFactory : RateLimitApiFactory
    {
        protected override void ConfigureSettings(IDictionary<string, string?> settings)
        {
            base.ConfigureSettings(settings);
            settings["RateLimit:General:IpPerMinute"] = "5";
            settings["RateLimit:Media:IpPerMinute"] = "12";
            settings["RateLimit:Upload:IpPerMinute"] = "100";
        }
    }

    [Fact]
    public async Task A_real_image_is_served_up_to_the_media_limit_then_429_and_the_general_limit_is_not_involved()
    {
        var url = await factory.ClientFrom().UploadOkAsync(TestImages.Jpeg());
        var path = new Uri(url).PathAndQuery;
        var client = factory.ClientFrom();

        // Genel sınır 5, görsel sınırı 12: 12 başarılı okuma geçer (genel sınır devreye girseydi 6.'da 429 olurdu).
        for (var i = 0; i < 12; i++)
        {
            using var served = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, served.StatusCode);
        }

        using var limited = await client.GetAsync(path);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        Assert.NotNull(limited.RetryAfterSeconds());

        // Başka bir IP'den aynı dosya hâlâ açılır.
        using var other = await factory.ClientFrom().GetAsync(path);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
    }

    [Fact]
    public async Task A_bearer_header_on_an_image_request_is_ignored_even_when_it_is_garbage()
    {
        var url = await factory.ClientFrom().UploadOkAsync(TestImages.Jpeg());
        var client = factory.ClientFrom().WithToken("0123456789012345678901234567890123456789012");

        using var served = await client.GetAsync(new Uri(url).PathAndQuery);

        Assert.Equal(HttpStatusCode.OK, served.StatusCode);
    }
}
