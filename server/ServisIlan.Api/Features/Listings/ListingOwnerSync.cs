using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// İlandaki denormalize sahip bilgisini (ownerName, ownerImageUrl) günceller. Kullanıcı adı, firma adı ya da
/// görseli (kaldırılması dahil) değişince, aynı işlemde ya da hemen ardından ÇAĞRILMALIDIR (README sunucu kuralı).
/// Kural istemci mock'uyla aynıdır: ad = firma adı ya da "Ad S."; görsel = firma logosu ya da kullanıcı fotoğrafı.
/// </summary>
public static class ListingOwnerSync
{
    /// <returns>Güncellenen ilan sayısı.</returns>
    public static async Task<int> RefreshAsync(AppDbContext db, Guid userId, CancellationToken cancellationToken = default)
    {
        var owner = await db.Users.AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new
            {
                u.FullName,
                u.PhotoUrl,
                CompanyName = u.Company != null ? u.Company.Name : null,
                CompanyLogo = u.Company != null ? u.Company.LogoUrl : null,
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (owner is null)
        {
            return 0;
        }

        var name = owner.CompanyName ?? NameMasker.Mask(owner.FullName);
        var image = owner.CompanyLogo ?? owner.PhotoUrl;
        // Arama için katlanmış ad da aynı sorguda güncellenir (ad değişince eski adla bulunmasın).
        var search = TurkishText.Fold(name);
        return await db.Listings.Where(l => l.OwnerId == userId)
            .ExecuteUpdateAsync(
                s => s.SetProperty(l => l.OwnerName, name)
                    .SetProperty(l => l.OwnerSearch, search)
                    .SetProperty(l => l.OwnerImageUrl, image),
                cancellationToken);
    }
}
