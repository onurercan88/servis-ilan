using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Kullanıcının kullanıcıyı engellemesi (oturum sahibine özel). Engellenen kişinin ilanları engelleyene listelerde, aramada,
/// firma sayfasında ve favorilerde görünmez (<see cref="ListingLifecycle.VisibleTo"/>). Tek yönlüdür; engellenen kişiye
/// bildirim gitmez. Ekleme ve çıkarma eşgüçlüdür.
/// </summary>
public sealed class UserBlockService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    IOptions<ListingLimitsOptions> limits)
{
    /// <summary>En son engellenen önce.</summary>
    public async Task<List<BlockedUserResponse>> ListAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var rows = await db.UserBlocks.AsNoTracking()
            .Where(b => b.BlockerId == userId)
            .OrderByDescending(b => b.CreatedAt).ThenByDescending(b => b.BlockedId)
            .Take(limits.Value.MaxBlockedUsers)
            .Select(b => new
            {
                b.BlockedId,
                b.CreatedAt,
                b.Blocked!.FullName,
                CompanyName = b.Blocked!.Company != null ? b.Blocked.Company.Name : null,
            })
            .ToListAsync(cancellationToken);
        return rows.Select(b => new BlockedUserResponse(b.BlockedId, b.CompanyName ?? NameMasker.Mask(b.FullName), b.CreatedAt)).ToList();
    }

    public async Task BlockAsync(Guid blockedId, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        if (blockedId == userId)
        {
            throw ApiException.Validation("Kendinizi engelleyemezsiniz.");
        }

        // Hedefin silinmemiş olduğu kilit DIŞINDA denetlenir ve hedef için kilit ALINMAZ: A->B ile B->A eşzamanlı engellemelerinde iki taraf
        // birbirinin kilidini bekleyip kilitlenirdi. Hedef bu denetimle ekleme arasında hesabını silerse yetim satır (yalnızca iki kimlik, kişisel veri
        // yok) kalabilir; engelleyen onu listeden kaldırabilir ve DataRetentionJob süpürür.
        var exists = await db.Users.AsNoTracking().AnyAsync(u => u.Id == blockedId && u.Status != UserStatus.Deleted, cancellationToken);
        if (!exists)
        {
            throw ApiException.NotFound("Kullanıcı bulunamadı.");
        }

        // Sayım ve ekleme tek işlemde, kullanıcı başına kilitle: eşzamanlı istekler sınırı aşamaz.
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await UserWriteLocks.AcquireForActiveUserAsync(db, UserWriteLocks.Block(userId), userId, cancellationToken);

        if (await db.UserBlocks.AnyAsync(b => b.BlockerId == userId && b.BlockedId == blockedId, cancellationToken))
        {
            return;
        }

        var max = limits.Value.MaxBlockedUsers;
        if (await db.UserBlocks.CountAsync(b => b.BlockerId == userId, cancellationToken) >= max)
        {
            throw ApiException.Conflict(ErrorCodes.LimitReached, $"En fazla {max} kullanıcı engelleyebilirsiniz. Önce birkaçının engelini kaldırın.");
        }

        db.UserBlocks.Add(new UserBlock { BlockerId = userId, BlockedId = blockedId, CreatedAt = clock.GetUtcNow() });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            throw ApiException.NotFound("Kullanıcı bulunamadı.");
        }
    }

    public async Task UnblockAsync(Guid blockedId, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        await db.UserBlocks.Where(b => b.BlockerId == userId && b.BlockedId == blockedId).ExecuteDeleteAsync(cancellationToken);
    }
}
