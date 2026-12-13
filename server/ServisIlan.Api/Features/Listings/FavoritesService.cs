using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Favoriler (oturum sahibine özel). Listede yalnızca onaylı ilanlar görünür; süresi dolmuş ya da yayından kalkmış ilan
/// listede KALIR (istemci "yayında değil" durumunu gösterir). Onaylanmayan ya da silinen ilan ile sahibi askıya alınmış
/// (ya da silinmiş) ilan listeden düşer: detayda 404 olan ilan favoride de görünmez. Kayıt silinmez; sahibi açılınca geri gelir.
/// Kullanıcının engellediği kişinin ilanı da listede görünmez (engel kalkınca geri gelir).
/// Ekleme ve çıkarma eşgüçlüdür: tekrar çağrı hata değil başarıdır.
/// </summary>
public sealed class FavoritesService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    IOptions<ListingLimitsOptions> limits)
{
    public async Task<List<ListingResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        // En son eklenen favori önce. Üst sınır = favori sayısı sınırı: sınırsız satır dönmez.
        var rows = await Visible(userId)
            .OrderByDescending(f => f.CreatedAt)
            .ThenByDescending(f => f.ListingId)
            .Take(limits.Value.MaxFavorites)
            .Select(f => f.Listing!)
            .ToListAsync(cancellationToken);
        return ListingMapper.ToResponses(rows, _ => false);
    }

    /// <summary>Yalnızca kimlikler (kalp simgesi için hafif liste); listeyle aynı sırada ve aynı kapsamda.</summary>
    public async Task<List<Guid>> IdsAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        return await Visible(userId)
            .OrderByDescending(f => f.CreatedAt)
            .ThenByDescending(f => f.ListingId)
            .Take(limits.Value.MaxFavorites)
            .Select(f => f.ListingId)
            .ToListAsync(cancellationToken);
    }

    private IQueryable<Favorite> Visible(Guid userId) =>
        db.Favorites.AsNoTracking().Where(f =>
            f.UserId == userId &&
            f.Listing!.Moderation == ModerationStatus.Approved &&
            f.Listing!.Owner!.Status == UserStatus.Active &&
            !db.UserBlocks.Any(b => b.BlockerId == userId && b.BlockedId == f.Listing!.OwnerId));

    public async Task AddAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var exists = await db.Listings.AsNoTracking().Approved().AnyAsync(l => l.Id == listingId, cancellationToken);
        if (!exists)
        {
            throw ApiException.NotFound("İlan bulunamadı.");
        }

        // Sayım ve ekleme tek işlemde, kullanıcı başına kilitle: eşzamanlı istekler sınırı aşamaz.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var key = $"favorite.write:{userId:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);

        if (await db.Favorites.AnyAsync(f => f.UserId == userId && f.ListingId == listingId, cancellationToken))
        {
            return;
        }

        var max = limits.Value.MaxFavorites;
        if (await db.Favorites.CountAsync(f => f.UserId == userId, cancellationToken) >= max)
        {
            throw ApiException.Conflict(ErrorCodes.LimitReached, $"En fazla {max} ilanı favorilere ekleyebilirsiniz. Önce birkaçını çıkarın.");
        }

        db.Favorites.Add(new Favorite { UserId = userId, ListingId = listingId, CreatedAt = clock.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation or PostgresErrorCodes.ForeignKeyViolation })
        {
            // Aynı favori zaten eklenmişti (benzersiz anahtar) ya da ilan bu sırada silindi (yabancı anahtar): ikincisi 404'tür.
            if (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
            {
                throw ApiException.NotFound("İlan bulunamadı.");
            }
        }
    }

    public async Task RemoveAsync(Guid listingId, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        await db.Favorites.Where(f => f.UserId == userId && f.ListingId == listingId).ExecuteDeleteAsync(cancellationToken);
    }
}
