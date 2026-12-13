using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Auth;

namespace ServisIlan.Api.Infrastructure.Abuse;

/// <summary>
/// Kullanıcıya özgü kotaların öznesi: telefon numarasının anahtarlı özeti, kullanıcı kimliği DEĞİL. Kimlik, hesap silinip
/// aynı numarayla yeniden üye olununca değişir ve günlük sınırlar sıfırlanırdı.
/// </summary>
public sealed class UserQuotaSubject(AppDbContext db, SecretHasher hasher)
{
    public async Task<string> ForAsync(Guid userId, CancellationToken cancellationToken)
    {
        var phone = await db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => u.Phone).FirstOrDefaultAsync(cancellationToken);
        // Telefonsuz kayıt (silinmiş hesap) beklenmez; olursa kota yine uygulanır.
        return string.IsNullOrEmpty(phone) ? userId.ToString("N") : For(hasher, phone);
    }

    public static string For(SecretHasher hasher, string normalizedPhone) => hasher.HashFor("quota-subject", normalizedPhone);
}
