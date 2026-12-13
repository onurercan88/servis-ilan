using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>
/// Süreli engeller (tablo: abuse_blocks): ağ SMS engeli, telefon doğrulama kilidi ve aynı şikâyetin yeniden sayılmaması. PostgreSQL'dedir; yeniden
/// başlatmada sıfırlanmaz, birden çok örnekte paylaşılır. Bir engel sürerken yeniden konulursa süre UZATILMAZ
/// (gerçek bir kullanıcı aynı ağda/telefonda sürekli deneyen biri yüzünden sonsuza dek kilitli kalmasın).
/// </summary>
public interface IAbuseBlocker
{
    /// <summary>Engel sürüyorsa kalan süre, yoksa null.</summary>
    Task<TimeSpan?> RemainingAsync(string key, CancellationToken cancellationToken = default);

    /// <returns>Yeni engel konduysa true; zaten engelliyse false (süre değişmez).</returns>
    Task<bool> BlockAsync(string key, TimeSpan duration, string reason, CancellationToken cancellationToken = default);
}

/// <summary>Anahtar adları (tek yerde, yazım hatası olmasın).</summary>
public static class AbuseBlockKeys
{
    public const string NetworkPrefix = "sms.net:";
    public const string PhoneLockPrefix = "otp.lock:";
    public const string PhoneNetworkLockPrefix = "otp.lock.net:";
    public const string ReportedPrefix = "report.seen:";

    public static string Network(string networkKey) => NetworkPrefix + networkKey;

    public static string PhoneLock(string phoneHash) => PhoneLockPrefix + phoneHash;

    /// <summary>Bir telefon için yalnızca bir ağı kilitler (argüman çiftin anahtarlı özetidir).</summary>
    public static string PhoneNetworkLock(string pairHash) => PhoneNetworkLockPrefix + pairHash;

    /// <summary>Bu numara bu ilanı şikâyet etti (özne, telefonun anahtarlı özetidir).</summary>
    public static string Reported(string reporterSubject, Guid listingId) => $"{ReportedPrefix}{reporterSubject}:{listingId:N}";
}

/// <summary>Bir bağlam üzerinde (mevcut işlem içinde de) çalışan engel işlemleri.</summary>
internal static class AbuseBlockStore
{
    public static async Task<TimeSpan?> RemainingAsync(AppDbContext db, string key, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var until = await db.AbuseBlocks.AsNoTracking()
            .Where(b => b.Key == key)
            .Select(b => (DateTimeOffset?)b.BlockedUntil)
            .FirstOrDefaultAsync(cancellationToken);
        return until is { } value && value > now ? value - now : null;
    }

    public static async Task<bool> BlockAsync(
        AppDbContext db, string key, DateTimeOffset now, TimeSpan duration, string reason, CancellationToken cancellationToken)
    {
        var until = now + duration;
        // Satır yoksa ekler; varsa YALNIZCA süresi dolmuşsa yeniler (süren engeli uzatmaz).
        var affected = await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO abuse_blocks (key, blocked_until, reason, created_at)
             VALUES ({key}, {until}, {reason}, {now})
             ON CONFLICT (key)
             DO UPDATE SET blocked_until = EXCLUDED.blocked_until, reason = EXCLUDED.reason, created_at = EXCLUDED.created_at
             WHERE abuse_blocks.blocked_until <= {now}
             """,
            cancellationToken);
        return affected > 0;
    }
}

internal sealed class AbuseBlocker(IDbContextFactory<AppDbContext> factory, TimeProvider clock) : IAbuseBlocker
{
    public async Task<TimeSpan?> RemainingAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await AbuseBlockStore.RemainingAsync(db, key, clock.GetUtcNow(), cancellationToken);
    }

    public async Task<bool> BlockAsync(string key, TimeSpan duration, string reason, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await AbuseBlockStore.BlockAsync(db, key, clock.GetUtcNow(), duration, reason, cancellationToken);
    }
}
