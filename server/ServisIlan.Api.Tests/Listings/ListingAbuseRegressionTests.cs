using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Tests.Auth;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>Kopya ilan anahtarı, eşzamanlı çift gönderim, listenin başına dönme ve hesabı yeniden açarak sınır sıfırlama.</summary>
public class ListingAbuseRegressionTests(TightListingsApiFactory factory) : IClassFixture<TightListingsApiFactory>
{
    private static Dictionary<string, object?> Driver(string title, string routeNote = "Kadıköy - Üsküdar")
    {
        var body = ListingTestSupport.Request(ListingType.DriverWanted, title);
        body["routeNote"] = routeNote;
        return body;
    }

    [Fact]
    public async Task Ads_that_differ_only_by_route_note_or_type_are_not_duplicates()
    {
        // İstemci boş başlığı türden ve ilçeden üretir: farklı hatların ilanları aynı başlık ve açıklamayla gelir.
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var title = "Kadıköy ilanı " + ListingTestSupport.Unique();

        await owner.Client.CreateOkAsync(Driver(title, "1 numaralı hat"));
        await owner.Client.CreateOkAsync(Driver(title, "2 numaralı hat"));
        var hostess = ListingTestSupport.Request(ListingType.HostessWanted, title);
        hostess["routeNote"] = "1 numaralı hat";
        await owner.Client.CreateOkAsync(hostess);

        using var same = await owner.Client.CreateAsync(Driver(title, "1  NUMARALI hat"));
        Assert.Equal(ErrorCodes.DuplicateListing, (await same.ReadErrorAsync()).Code);
    }

    [Fact]
    public async Task Editing_only_the_hours_of_an_ad_that_has_a_twin_is_not_refused_as_a_duplicate()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = Driver("İkiz ilan " + ListingTestSupport.Unique());
        var first = await owner.Client.CreateOkAsync(body);
        factory.Clock.Advance(TimeSpan.FromHours(25));
        await owner.Client.CreateOkAsync(body);   // pencere dışında aynı içerik yeniden gönderilebilir

        var later = new Dictionary<string, object?>(body) { ["startTime"] = "06:15" };
        using var response = await owner.Client.PutJsonAsync($"/api/listings/{first.IdOf()}", later);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("renew")]
    [InlineData("update")]
    public async Task A_double_submit_that_queues_behind_the_owners_lock_succeeds_both_times(string operation)
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var body = Driver("Çift gönderim " + ListingTestSupport.Unique());
        var id = (await owner.Client.CreateOkAsync(body)).IdOf();
        await factory.ModifyAsync(id, l => ListingLifecycle.Approve(l, factory.Clock.GetUtcNow(), reviewerName: "Zeynep A."));
        factory.Clock.Advance(TimeSpan.FromDays(1));
        var changed = new Dictionary<string, object?>(body) { ["startTime"] = "06:15" };
        Task<HttpResponseMessage> Send() => operation == "renew"
            ? owner.Client.PostAsync($"/api/listings/{id}/renew", null)
            : owner.Client.PutJsonAsync($"/api/listings/{id}", changed);

        // Sunucunun kullanıcı kilidini dışarıdan tutarak iki isteği de kilidin önünde biriktirir.
        await using var connection = new NpgsqlConnection(factory.ConnectionString);
        await connection.OpenAsync();
        await using var holder = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, holder))
        {
            command.Parameters.AddWithValue("key", $"listing.write:{owner.UserId:N}");
            await command.ExecuteNonQueryAsync();
        }

        var requests = new[] { Send(), Send() };
        await WaitForAdvisoryWaitersAsync(2);
        await holder.CommitAsync();
        var responses = await Task.WhenAll(requests);

        Assert.All(responses, r => Assert.Equal(HttpStatusCode.OK, r.StatusCode));
    }

    private async Task WaitForAdvisoryWaitersAsync(long count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await factory.ScalarAsync<long>(
                   "SELECT count(*) FROM pg_locks l JOIN pg_database d ON d.oid = l.database " +
                   "WHERE d.datname = current_database() AND l.locktype = 'advisory' AND NOT l.granted") < count)
        {
            Assert.True(DateTime.UtcNow < deadline, "İstekler kullanıcı kilidini beklemeye başlamadı.");
            await Task.Delay(25);
        }
    }

    [Fact]
    public async Task Unpublishing_and_republishing_moves_a_listing_to_the_top_only_once_a_day()
    {
        factory.StartFreshDay();
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = (await owner.Client.CreateOkAsync(Driver("Başa dönme " + ListingTestSupport.Unique()))).IdOf();
        await factory.ModifyAsync(id, l => ListingLifecycle.Approve(l, factory.Clock.GetUtcNow(), reviewerName: "Zeynep A."));

        async Task<DateTimeOffset> RepublishAsync()
        {
            using var off = await owner.Client.PostAsync($"/api/listings/{id}/unpublish", null);
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
            factory.Clock.Advance(TimeSpan.FromMinutes(10));
            using var on = await owner.Client.PostAsync($"/api/listings/{id}/renew", null);
            var listing = await on.ReadElementAsync();
            Assert.Equal("published", listing.GetProperty("status").GetString());
            return listing.GetProperty("publishedAt").GetDateTimeOffset();
        }

        var first = await RepublishAsync();
        Assert.Equal(factory.Clock.GetUtcNow(), first);
        Assert.Equal(first, await RepublishAsync());   // yayına döner ama sırası değişmez

        factory.Clock.Advance(TimeSpan.FromDays(1));
        var nextDay = await RepublishAsync();
        Assert.Equal(factory.Clock.GetUtcNow(), nextDay);
    }

    [Fact]
    public async Task Deleting_the_account_and_signing_up_again_does_not_reset_the_report_quota_or_allow_a_second_report()
    {
        factory.StartFreshDay();
        var company = await factory.CompanyAsync();
        var listings = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            listings.Add(await factory.SeedListingAsync(company.UserId));
        }

        var phone = TestData.NewPhone();
        async Task<HttpClient> SignUpAsync()
        {
            var (_, token) = await factory.SeedUserAsync(UserRole.Driver, phone: phone);
            return factory.ClientFrom().WithToken(token);
        }

        static Task<HttpResponseMessage> Report(HttpClient client, Guid id) =>
            client.PostJsonAsync($"/api/listings/{id}/reports", new { reason = "fraud" });

        var before = await SignUpAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await Report(before, listings[0])).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await before.DeleteAsync("/api/users/me")).StatusCode);

        var after = await SignUpAsync();
        // Aynı numara aynı ilanı ikinci kez şikâyet edemez (sessizce başarılı); günlük hak (2) da sıfırlanmaz.
        Assert.Equal(HttpStatusCode.NoContent, (await Report(after, listings[0])).StatusCode);
        Assert.Equal(1, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == listings[0])));
        Assert.Equal(HttpStatusCode.NoContent, (await Report(after, listings[1])).StatusCode);
        using var third = await Report(after, listings[2]);
        Assert.Equal(HttpStatusCode.TooManyRequests, third.StatusCode);

        // İz takvim penceresine değil şikâyet anına bağlıdır: 29 gün sonra da geçerlidir.
        factory.Clock.Advance(TimeSpan.FromDays(29));
        var muchLater = await SignUpAgainAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await Report(muchLater, listings[0])).StatusCode);
        Assert.Equal(1, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == listings[0])));

        async Task<HttpClient> SignUpAgainAsync()
        {
            Assert.Equal(HttpStatusCode.NoContent, (await after.DeleteAsync("/api/users/me")).StatusCode);
            return await SignUpAsync();
        }
    }
}
