using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Features.Listings;

/// <summary>
/// Kullanıcı başına yazma kilitleri (PostgreSQL danışma kilidi, işlem sonunda kendiliğinden bırakılır). Sayım + ekleme yapan her yazma
/// (ilan, favori, kayıtlı arama, engel) kendi kilidini alır: eşzamanlı istekler sınırı aşamaz. Anahtarlar TEK yerde üretilir ki
/// hesap silme ile yazan kod AYNI kilitleri alsın (silme sırasında yetim satır kalmasın).
/// KURAL: bir istek bu kilitlerden en çok BİRİNİ tutar ve ardından kota sayacı satırlarına gider; tek istisna hesap silmedir:
/// hepsini <see cref="DeleteOrder"/> sırasıyla, başka hiçbir kilit/satır kilidinden ÖNCE alır. Böylece kilitler arasında döngü oluşmaz.
/// Hangi yol hangi kilidi alır: ilan oluşturma/düzenleme/yenileme, profil güncelleme (<c>AccountService.UpdateAsync</c>: ilanlardaki ad
/// ve görseli de yeniler) ve şikâyet gönderme <see cref="Listing"/>; favori <see cref="Favorite"/>; kayıtlı arama <see cref="SavedSearch"/>;
/// engelleme <see cref="Block"/> (yalnızca ENGELLEYENİN kilidi: hedef için ikinci kilit alınsaydı karşılıklı engellemede döngü olurdu).
/// Şikâyet, kullanıcı kilidinden SONRA yalnızca (kullanıcı, ilan) çiftinin <c>report.create</c> kilidini alır; bu çift kilidini başka hiçbir
/// kod almaz, bu yüzden sıra (önce kullanıcı kilidi, sonra çift kilidi) döngü oluşturamaz.
/// KİLİTSİZ yollar (giriş, dosya yükleme, başka kullanıcıya bildirim, silinen hesabı hedef alan engelleme): silmeyle yarışırsa
/// silinmiş hesaba satır düşebilir; bunları <c>DataRetentionJob</c> süpürür.
/// </summary>
internal static class UserWriteLocks
{
    public static string Listing(Guid userId) => $"listing.write:{userId:N}";

    public static string Favorite(Guid userId) => $"favorite.write:{userId:N}";

    public static string SavedSearch(Guid userId) => $"savedsearch.write:{userId:N}";

    public static string Block(Guid userId) => $"block.write:{userId:N}";

    /// <summary>Hesap silmenin kilitleri aldığı sabit sıra.</summary>
    public static IReadOnlyList<string> DeleteOrder(Guid userId) => [Listing(userId), Favorite(userId), SavedSearch(userId), Block(userId)];

    /// <summary>Açık işlemde anahtarı kilitler (başkası tutuyorsa bırakana kadar bekler).</summary>
    public static Task AcquireAsync(AppDbContext db, string key, CancellationToken cancellationToken) =>
        db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({key}, 0))", cancellationToken);

    /// <summary>
    /// Kilidi alır ve hesabın HÂLÂ etkin olduğunu kilidin İÇİNDE doğrular: kilidi beklerken hesap silindiyse 401 (yetim satır yazılmaz).
    /// Kimlik doğrulaması kilitten önce yapıldığı için bu kontrol olmadan silme sonrası gelen yazma sızabilirdi.
    /// </summary>
    public static async Task AcquireForActiveUserAsync(AppDbContext db, string key, Guid userId, CancellationToken cancellationToken)
    {
        await AcquireAsync(db, key, cancellationToken);
        if (!await db.Users.AsNoTracking().AnyAsync(u => u.Id == userId && u.Status == UserStatus.Active, cancellationToken))
        {
            throw ApiException.Unauthorized();
        }
    }
}
