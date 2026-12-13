using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Infrastructure.Errors;

namespace ServisIlan.Api.Infrastructure.Files;

/// <summary>
/// Profil ve ilan görseli adreslerinin DOĞRULANMASI. İstemciden gelen görsel adresi (profil fotoğrafı, firma logosu,
/// ilan görseli) yalnızca BİZİM yüklediğimiz bir dosyaya işaret edebilir: başka site, izleme pikseli, javascript:
/// ya da başkasının dosyası reddedilir. Özellik ajanları görsel adresi alan HER uçta bunu kullanmalıdır.
/// </summary>
public interface IUploadedImages
{
    /// <summary>
    /// <paramref name="url"/> boşsa null döner (görsel kaldırıldı). Doluysa bizim /uploads adresimiz olmalı, dosya
    /// kayıtlı olmalı ve ya <paramref name="ownerId"/>'ye ait ya da sahipsiz (oturumsuz yüklenmiş, henüz bağlanmamış)
    /// olmalı; aksi 400 validation_error. Geçerliyse dosya bu kullanıcıya BAĞLANIR (sahipsiz temizliğinden çıkar) ve
    /// kanonik adres döner. Bağlama izlenen kayıtta yapılır: çağıran SaveChanges ile kaydetmelidir (iş değişikliğiyle
    /// aynı işlemde). Kullanıcı kimliği henüz yoksa (üyelikte) önceden üretilmiş kimliği verin; Users satırı aynı SaveChanges'te eklenmelidir.
    /// </summary>
    Task<string?> ResolveAsync(string? url, Guid ownerId, CancellationToken cancellationToken = default);

    /// <summary>
    /// Görsel adresleri (örn. değiştirilen eski profil fotoğrafı) artık hiçbir kullanıcı/firma/ilan kaydında yoksa
    /// dosyayı ve kaydını siler. Değişiklik KAYDEDİLDİKTEN SONRA çağırın (disk silmesi geri alınamaz).
    /// </summary>
    Task DeleteIfUnusedAsync(IEnumerable<string?> urls, CancellationToken cancellationToken = default);
}

internal sealed class UploadedImages(AppDbContext db, IUploadUrls urls, IFileStore store, TimeProvider clock) : IUploadedImages
{
    private static ApiException Invalid() =>
        ApiException.Validation("Görsel adresi geçersiz. Fotoğrafı uygulamadan yeniden yükleyin.");

    public async Task<string?> ResolveAsync(string? url, Guid ownerId, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return null;
        }

        if (!urls.TryGetFileName(url.Trim(), out var name))
        {
            throw Invalid();
        }

        var row = await db.UploadedFiles.FirstOrDefaultAsync(f => f.FileName == name, cancellationToken) ?? throw Invalid();
        var mine = row.OwnerId == ownerId;
        var unclaimed = row.OwnerId is null && row.AttachedAt is null;
        if (!mine && !unclaimed)
        {
            throw Invalid();
        }

        row.OwnerId = ownerId;
        row.AttachedAt ??= clock.GetUtcNow();
        return urls.Build(name);
    }

    public async Task DeleteIfUnusedAsync(IEnumerable<string?> imageUrls, CancellationToken cancellationToken = default)
    {
        foreach (var url in imageUrls.Where(u => !string.IsNullOrWhiteSpace(u)).Distinct())
        {
            if (!urls.TryGetFileName(url, out var name))
            {
                continue;
            }

            var suffix = UploadUrls.PathPrefix + name;
            var used =
                await db.Users.AnyAsync(u => u.PhotoUrl != null && u.PhotoUrl.EndsWith(suffix), cancellationToken) ||
                await db.Companies.AnyAsync(c => c.LogoUrl != null && c.LogoUrl.EndsWith(suffix), cancellationToken) ||
                await db.Listings.AnyAsync(l => l.OwnerImageUrl != null && l.OwnerImageUrl.EndsWith(suffix), cancellationToken);
            if (used)
            {
                continue;
            }

            await store.DeleteAsync(name, cancellationToken);
            await db.UploadedFiles.Where(f => f.FileName == name).ExecuteDeleteAsync(cancellationToken);
        }
    }
}
