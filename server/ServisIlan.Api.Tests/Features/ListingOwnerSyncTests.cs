using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Tests.Infrastructure;

namespace ServisIlan.Api.Tests.Features;

/// <summary>İlandaki denormalize sahip adı/görseli, kullanıcı veya firma değişince eşitlenir (README sunucu kuralı).</summary>
public class ListingOwnerSyncTests(ApiFactory factory) : IClassFixture<ApiFactory>
{
    private async Task<Guid> AddListingAsync(Guid ownerId, string name = "eski ad", string? image = "https://eski.example/g.jpg", Guid? companyId = null) =>
        await factory.WithDbAsync(async db =>
        {
            var listing = TestData.NewListing(ownerId, name);
            listing.OwnerImageUrl = image;
            listing.CompanyId = companyId;
            db.Listings.Add(listing);
            await db.SaveChangesAsync();
            return listing.Id;
        });

    private Task<(string Name, string? Image)> ReadAsync(Guid listingId) => factory.WithDbAsync(async db =>
    {
        var row = await db.Listings.AsNoTracking().Where(l => l.Id == listingId).Select(l => new { l.OwnerName, l.OwnerImageUrl }).SingleAsync();
        return (row.OwnerName, row.OwnerImageUrl);
    });

    [Fact]
    public async Task Individual_owner_gets_the_masked_name_and_photo()
    {
        var (userId, _) = await factory.SeedUserAsync(UserRole.Driver, fullName: "Elif Demir");
        await factory.WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == userId).ExecuteUpdateAsync(s => s.SetProperty(u => u.PhotoUrl, "https://cdn.example/elif.jpg"));
        });
        var first = await AddListingAsync(userId);
        var second = await AddListingAsync(userId);

        var updated = await factory.WithDbAsync(db => ListingOwnerSync.RefreshAsync(db, userId));

        Assert.Equal(2, updated);
        Assert.Equal(("Elif D.", "https://cdn.example/elif.jpg"), await ReadAsync(first));
        Assert.Equal(("Elif D.", "https://cdn.example/elif.jpg"), await ReadAsync(second));
    }

    [Fact]
    public async Task Company_owner_shows_the_company_name_and_logo_and_follows_changes_including_logo_removal()
    {
        var (userId, _) = await factory.SeedUserAsync(UserRole.Company, fullName: "Ayşe Yıldız");
        var companyId = await factory.WithDbAsync(async db =>
        {
            var company = new Company { UserId = userId, Name = "Yıldız Turizm", ContactName = "Ayşe Yıldız", Province = "İstanbul", District = "Kadıköy", LogoUrl = "https://cdn.example/logo.png" };
            db.Companies.Add(company);
            await db.SaveChangesAsync();
            return company.Id;
        });
        var listing = await AddListingAsync(userId, companyId: companyId);

        await factory.WithDbAsync(db => ListingOwnerSync.RefreshAsync(db, userId));
        Assert.Equal(("Yıldız Turizm", "https://cdn.example/logo.png"), await ReadAsync(listing));

        await factory.WithDbAsync(db => db.Companies.Where(c => c.Id == companyId)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.Name, "Yeni Ad Turizm").SetProperty(c => c.LogoUrl, (string?)null)));
        await factory.WithDbAsync(db => ListingOwnerSync.RefreshAsync(db, userId));
        Assert.Equal(("Yeni Ad Turizm", null), await ReadAsync(listing));
    }

    [Fact]
    public async Task Other_owners_listings_are_untouched_and_an_unknown_user_updates_nothing()
    {
        var (userId, _) = await factory.SeedUserAsync(UserRole.Driver, fullName: "Ali Veli");
        var (otherId, _) = await factory.SeedUserAsync(UserRole.Driver, fullName: "Can Yılmaz");
        var mine = await AddListingAsync(userId);
        var theirs = await AddListingAsync(otherId, "dokunulmaz", null);

        await factory.WithDbAsync(db => ListingOwnerSync.RefreshAsync(db, userId));

        Assert.Equal("Ali V.", (await ReadAsync(mine)).Name);
        Assert.Equal(("dokunulmaz", null), await ReadAsync(theirs));
        Assert.Equal(0, await factory.WithDbAsync(db => ListingOwnerSync.RefreshAsync(db, Guid.NewGuid())));
    }
}
