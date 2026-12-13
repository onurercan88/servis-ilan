using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Listings;

/// <summary>ListingFeatures migration'ının veritabanı düzeyindeki garantileri.</summary>
public class ListingSchemaTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    [Fact]
    public async Task The_listings_table_has_owner_search_and_the_public_listing_partial_index()
    {
        var column = await factory.ScalarAsync<string>(
            "SELECT is_nullable FROM information_schema.columns WHERE table_name = 'listings' AND column_name = 'owner_search'");
        var index = await factory.ScalarAsync<string>("SELECT indexdef FROM pg_indexes WHERE indexname = 'ix_listings_public_published'");

        Assert.Equal("NO", column);
        Assert.NotNull(index);
        Assert.Contains("published_at DESC", index);
        Assert.Contains("id DESC", index);
        Assert.Contains("moderation", index);
        Assert.Contains("status", index);
    }

    [Fact]
    public async Task The_database_itself_refuses_a_second_report_from_the_same_user_for_the_same_listing()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var reporter = await factory.ActorAsync(UserRole.Driver);
        var id = await factory.SeedListingAsync(owner.UserId);
        var now = factory.Clock.GetUtcNow();
        ListingReport Row() => new() { ListingId = id, ReporterId = reporter.UserId, Reason = ReportReason.Spam, Note = "", CreatedAt = now };
        await factory.WithDbAsync(async db =>
        {
            db.ListingReports.Add(Row());
            await db.SaveChangesAsync();
        });

        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => factory.WithDbAsync(async db =>
        {
            db.ListingReports.Add(Row());
            await db.SaveChangesAsync();
        }));

        Assert.Equal(PostgresErrorCodes.UniqueViolation, ((PostgresException)exception.InnerException!).SqlState);
    }

    [Fact]
    public async Task Reports_of_deleted_accounts_have_no_reporter_and_are_not_limited_by_the_unique_index()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var id = await factory.SeedListingAsync(owner.UserId);
        var now = factory.Clock.GetUtcNow();

        await factory.WithDbAsync(async db =>
        {
            db.ListingReports.Add(new ListingReport { ListingId = id, ReporterId = null, Reason = ReportReason.Spam, Note = "", CreatedAt = now });
            db.ListingReports.Add(new ListingReport { ListingId = id, ReporterId = null, Reason = ReportReason.Fraud, Note = "", CreatedAt = now });
            await db.SaveChangesAsync();
        });

        Assert.Equal(2, await factory.WithDbAsync(db => db.ListingReports.CountAsync(r => r.ListingId == id && r.ReporterId == null)));
    }

    [Fact]
    public async Task A_listing_seeded_without_owner_search_still_works_and_defaults_to_empty()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var listing = TestData.NewListing(owner.UserId);

        await factory.WithDbAsync(async db =>
        {
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
        });

        Assert.Equal("", (await factory.ReadListingAsync(listing.Id)).OwnerSearch);
    }

    [Fact]
    public async Task The_stored_details_are_jsonb_and_survive_the_database_key_reordering()
    {
        var owner = await factory.ActorAsync(UserRole.Company);
        var created = await owner.Client.CreateOkAsync(ListingTestSupport.Request(ListingType.VehicleWanted));

        var type = await factory.ScalarAsync<string>(
            $"SELECT pg_typeof(details)::text FROM listings WHERE id = '{created.IdOf()}'");
        var vehicleType = await factory.ScalarAsync<string>(
            $"SELECT details->>'vehicleType' FROM listings WHERE id = '{created.IdOf()}'");

        Assert.Equal("jsonb", type);
        Assert.Equal("minibus", vehicleType);
    }
}

/// <summary>IQuotaCounter.PeekAsync: okur, tüketmez, pencereye uyar.</summary>
public class QuotaPeekTests(ListingsApiFactory factory) : IClassFixture<ListingsApiFactory>
{
    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    private IQuotaCounter Counter => factory.Services.GetRequiredService<IQuotaCounter>();

    [Fact]
    public async Task Peek_reads_the_current_count_without_consuming()
    {
        factory.StartFreshDay();
        var subject = Guid.NewGuid().ToString("N");

        Assert.Equal(0, await Counter.PeekAsync("peek.test", subject, Minute));
        await Counter.TryConsumeAsync("peek.test", subject, Minute, 5);
        await Counter.TryConsumeAsync("peek.test", subject, Minute, 5);

        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(2, await Counter.PeekAsync("peek.test", subject, Minute));
        }

        // Okumak hak tüketmedi: kalan 3 hak hâlâ kullanılabilir.
        for (var i = 0; i < 3; i++)
        {
            Assert.True((await Counter.TryConsumeAsync("peek.test", subject, Minute, 5)).Allowed);
        }

        Assert.False((await Counter.TryConsumeAsync("peek.test", subject, Minute, 5)).Allowed);
        Assert.Equal(5, await Counter.PeekAsync("peek.test", subject, Minute));
    }

    [Fact]
    public async Task Peek_is_scoped_to_bucket_subject_and_the_current_window()
    {
        factory.StartFreshDay();
        var subject = Guid.NewGuid().ToString("N");
        await Counter.TryConsumeAsync("peek.a", subject, Minute, 5);

        Assert.Equal(0, await Counter.PeekAsync("peek.b", subject, Minute));
        Assert.Equal(0, await Counter.PeekAsync("peek.a", Guid.NewGuid().ToString("N"), Minute));

        factory.Clock.Advance(Minute);
        Assert.Equal(0, await Counter.PeekAsync("peek.a", subject, Minute));
    }

    [Fact]
    public async Task Peek_with_a_non_positive_window_is_zero()
    {
        Assert.Equal(0, await Counter.PeekAsync("peek.z", Guid.NewGuid().ToString("N"), TimeSpan.Zero));
    }
}
