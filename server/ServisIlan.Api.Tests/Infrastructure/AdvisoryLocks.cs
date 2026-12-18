using Npgsql;

namespace ServisIlan.Api.Tests.Infrastructure;

/// <summary>
/// Danışma kilidi yarışlarını belirlenimli kılar: kilit dışarıdan (ayrı bağlantıda açık işlemle) tutulur, sunucudaki istekler kilidin
/// önünde sıraya girer, test bekleyenleri sayar ve kilidi bırakır. Anahtar dizgeleri sunucudakiyle birebir aynı olmalıdır.
/// </summary>
public static class AdvisoryLocks
{
    /// <summary>Ayrı bir bağlantıda açık işlem + danışma kilidi: sunucunun kilidi bu işlem bitene kadar bekler.</summary>
    public static async Task<NpgsqlTransaction> HoldAsync(NpgsqlConnection connection, string key)
    {
        await connection.OpenAsync();
        var holder = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended(@key, 0))", connection, holder);
        command.Parameters.AddWithValue("key", key);
        await command.ExecuteNonQueryAsync();
        return holder;
    }

    /// <summary>Test veritabanında kilidi BEKLEYEN (verilmemiş) danışma kilidi sayısı en az <paramref name="count"/> olana kadar bekler.</summary>
    public static async Task WaitForWaitersAsync(ApiFactory factory, long count)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (await factory.ScalarAsync<long>(
                   "SELECT count(*) FROM pg_locks l JOIN pg_database d ON d.oid = l.database " +
                   "WHERE d.datname = current_database() AND l.locktype = 'advisory' AND NOT l.granted") < count)
        {
            Assert.True(DateTime.UtcNow < deadline, "İstekler kilidi beklemeye başlamadı.");
            await Task.Delay(25);
        }
    }
}
