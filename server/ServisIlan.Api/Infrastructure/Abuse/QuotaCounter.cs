using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;

namespace ServisIlan.Api.Infrastructure.Abuse;

public readonly record struct QuotaResult(bool Allowed, TimeSpan RetryAfter);

/// <summary>
/// Sabit pencereli (saat/gün) kota sayacı; PostgreSQL'de, TEK atomik SQL ifadesiyle (kilit gerekmez,
/// eşzamanlı isteklerle aşılamaz). Örn. kullanıcı başına günde 10 ilan, 200 telefon açma.
/// Pencereler UTC'ye hizalıdır (gün 00:00 UTC'de sıfırlanır). Kota, işlem başarısız olsa bile tüketilir
/// (denemeyi saymak amaçtır); tek istisna, açık bir işlemin içinde <c>AppDbContext</c> alan aşırı yüklemelerle
/// tüketilen kotadır: o, işlemle birlikte geri alınır. Süresi dolan satırları bakım işi siler.
/// </summary>
public interface IQuotaCounter
{
    /// <param name="bucket">Kota adı, ör. "listing.create".</param>
    /// <param name="subject">Kimin kotası: kullanıcı kimliği, telefon özeti ya da ağ anahtarı. Düz telefon KULLANMAYIN.</param>
    Task<QuotaResult> TryConsumeAsync(string bucket, string subject, TimeSpan window, int limit, CancellationToken cancellationToken = default);

    /// <summary>
    /// Bir seferde <paramref name="cost"/> birim tüketir (ör. yüklenen bayt sayısı). Kalan hak <paramref name="cost"/> değerinden
    /// azsa HİÇBİRİ tüketilmez ve reddedilir.
    /// </summary>
    Task<QuotaResult> TryConsumeAsync(string bucket, string subject, TimeSpan window, int limit, int cost, CancellationToken cancellationToken = default);

    /// <summary>
    /// Şu anki pencerede bu kovanın ne kadar tüketildiğini OKUR (tüketmez). "Bu iş bu pencerede zaten yapıldı mı?"
    /// işaretleri için: işaret ancak iş başarıyla bitince <see cref="TryConsumeAsync(string, string, TimeSpan, int, CancellationToken)"/> ile konur.
    /// </summary>
    Task<int> PeekAsync(string bucket, string subject, TimeSpan window, CancellationToken cancellationToken = default);

    /// <summary>
    /// <see cref="TryConsumeAsync(string, string, TimeSpan, int, CancellationToken)"/> ile aynıdır, ama <paramref name="db"/> bağlamı üzerinde
    /// çalışır: bağlamın açık bir işlemi varsa sayaç AYNI bağlantıyı ve işlemi kullanır (havuzdan ikinci bağlantı istenmez). İşlem
    /// içinden çağıranlar BUNU kullanmalıdır: işlem bağlantıyı tutarken ikinci bağlantıyı beklemek, havuz dolunca isteklerin
    /// birbirini sonsuza dek beklemesine yol açar. Bedeli: sayaç işlemle birlikte geri alınır (işlem başarısız olursa tüketilmez) ve
    /// güncellenen sayaç satırı işlem bitene dek kilitli kalır.
    /// </summary>
    Task<QuotaResult> TryConsumeAsync(AppDbContext db, string bucket, string subject, TimeSpan window, int limit, CancellationToken cancellationToken = default);

    /// <summary><see cref="PeekAsync(string, string, TimeSpan, CancellationToken)"/> ile aynıdır, ama verilen bağlam (ve varsa işlemi) üzerinde okur.</summary>
    Task<int> PeekAsync(AppDbContext db, string bucket, string subject, TimeSpan window, CancellationToken cancellationToken = default);
}

internal sealed class QuotaCounter(IDbContextFactory<AppDbContext> factory, TimeProvider clock) : IQuotaCounter
{
    public Task<QuotaResult> TryConsumeAsync(string bucket, string subject, TimeSpan window, int limit, CancellationToken cancellationToken = default) =>
        TryConsumeAsync(bucket, subject, window, limit, 1, cancellationToken);

    public async Task<int> PeekAsync(string bucket, string subject, TimeSpan window, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await PeekAsync(db, bucket, subject, window, cancellationToken);
    }

    public async Task<QuotaResult> TryConsumeAsync(string bucket, string subject, TimeSpan window, int limit, int cost, CancellationToken cancellationToken = default)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        return await ConsumeAsync(db, bucket, subject, window, limit, cost, cancellationToken);
    }

    public Task<QuotaResult> TryConsumeAsync(AppDbContext db, string bucket, string subject, TimeSpan window, int limit, CancellationToken cancellationToken = default) =>
        ConsumeAsync(db, bucket, subject, window, limit, 1, cancellationToken);

    public async Task<int> PeekAsync(AppDbContext db, string bucket, string subject, TimeSpan window, CancellationToken cancellationToken = default)
    {
        if (window <= TimeSpan.Zero)
        {
            return 0;
        }

        var start = new DateTimeOffset(clock.GetUtcNow().UtcTicks / window.Ticks * window.Ticks, TimeSpan.Zero);
        return await db.UsageCounters.AsNoTracking()
            .Where(c => c.Bucket == bucket && c.Subject == subject && c.WindowStart == start)
            .Select(c => c.Count)
            .FirstOrDefaultAsync(cancellationToken);
    }

    private async Task<QuotaResult> ConsumeAsync(AppDbContext db, string bucket, string subject, TimeSpan window, int limit, int cost, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        if (limit <= 0 || window <= TimeSpan.Zero || cost < 1)
        {
            return new QuotaResult(false, window);
        }

        var startTicks = now.UtcTicks / window.Ticks * window.Ticks;
        var start = new DateTimeOffset(startTicks, TimeSpan.Zero);
        var end = start + window;
        var expires = end + TimeSpan.FromHours(1);

        if (cost > limit)
        {
            // Hiçbir pencerede sığmaz.
            return new QuotaResult(false, end - now);
        }

        // Satır yoksa ekler (sayı = cost); varsa yalnızca sınırı aşmıyorsa artırır. Etkilenen satır 0 ise reddedildi.
        var affected = await db.Database.ExecuteSqlAsync(
            $"""
             INSERT INTO usage_counters (bucket, subject, window_start, count, expires_at)
             VALUES ({bucket}, {subject}, {start}, {cost}, {expires})
             ON CONFLICT (bucket, subject, window_start)
             DO UPDATE SET count = usage_counters.count + {cost}
             WHERE usage_counters.count + {cost} <= {limit}
             """,
            cancellationToken);

        return affected > 0
            ? new QuotaResult(true, TimeSpan.Zero)
            : new QuotaResult(false, end - now);
    }
}
