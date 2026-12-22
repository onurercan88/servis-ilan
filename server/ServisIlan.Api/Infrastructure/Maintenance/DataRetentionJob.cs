using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Options;

namespace ServisIlan.Api.Infrastructure.Maintenance;

/// <param name="AuditLogs">Saklama süresi (<c>Retention:AuditLogDays</c>) dolan denetim kaydı sayısı.</param>
/// <param name="ReportNotes">Şikâyet edeni silinmiş şikâyetlerde serbest metni boşaltılan kayıt sayısı.</param>
/// <param name="DeletedUserLeftovers">Silinmiş hesaplara ait kalıntı satır sayısı (ilan, favori, kayıtlı arama, engel, bildirim, dosya kaydı;
/// ayrıca şikâyetçi kimliği silinmiş hesabı gösteren şikâyetlerde kimliğin boşaltılması).</param>
/// <param name="DeletedUserRows">Silinmiş hesabın kullanıcı satırında yeniden dolmuş kişisel alanları (ad, il, ilçe, telefon, fotoğraf, yetki, son giriş,
/// koşulların kabul zamanı) boşaltılan satır sayısı.</param>
public sealed record RetentionReport(
    int SmsLogs,
    int OtpChallenges,
    int AuthTokens,
    int UsageCounters,
    int AbuseBlocks = 0,
    int AuditLogs = 0,
    int ReportNotes = 0,
    int DeletedUserLeftovers = 0,
    int DeletedUserRows = 0);

/// <summary>
/// Eski kayıtların temizliği: SmsSendLog (7 gün), süresi dolan OTP istekleri (1 gün sonra), süresi dolan/iptal
/// edilmiş oturum anahtarları (30 gün sonra), süresi dolan kota sayaçları, <c>Retention:AuditLogDays</c>'ten eski denetim kayıtları,
/// şikâyet edeni silinmiş şikâyetlerin serbest metni (<c>Retention:ReportNoteDays</c>) ve silinmiş hesapların kalıntıları
/// (hesap silme kilitle korunmayan bir yoldan, ör. yükleme, giriş ya da başka kullanıcının yazdığı bildirim, satır bırakmışsa). Zaman TimeProvider'dan gelir.
/// Silinmiş hesap kalıntıları: ilan, favori, kayıtlı arama, engel (iki yönde), bildirim, dosya (diskten de); şikâyetlerde silinmiş hesabı gösteren
/// şikâyetçi kimliği NULL yapılır (notu sonraki adım saklama süresi sonunda boşaltır); kullanıcı satırında yeniden dolan kişisel alanlar boşaltılır.
/// Büyüyebilecek adımlar KÜÇÜK DİLİMLERLE döner: tek komut 5 sn komut zaman aşımını (Abuse:Http:DbCommandTimeoutSeconds) aşmasın.
/// Her adım KENDİ hata yalıtımıyla çalışır (<see cref="StepAsync"/>): bir adımın hatası (zaman aşımı, kilit) günlüğe yazılır ve sonraki
/// adımları engellemez. Sıra: önce kişisel veri taşıyan adımlar (silinmiş hesap kalıntıları, kullanıcı satırı, şikâyet notu), sonra denetim
/// kayıtları, en sonda eskiden beri dilimsiz çalışan toplu silmeler (SMS günlüğü, OTP, anahtar, sayaç, ağ engeli).
/// </summary>
public sealed class DataRetentionJob(
    AppDbContext db,
    TimeProvider clock,
    IOptions<AbuseOptions> abuse,
    IOptions<RetentionOptions> retention,
    IFileStore store,
    ILogger<DataRetentionJob> logger)
{
    /// <summary>Dilim başına en çok satır (silmenin cascade ettiği ilanlar için de makul).</summary>
    private const int SliceSize = 200;

    /// <summary>Favoriler bileşik anahtarlıdır: dilim kullanıcı sayısıyla sınırlanır (kullanıcı başına en çok 500 favori).</summary>
    private const int FavoriteSliceUsers = 10;

    /// <summary>
    /// Silinmiş hesabın kullanıcı satırında BOŞ olması gereken alanlar: <c>AccountService.DeleteAsync</c>'in boşalttığı kümeyle birebir aynıdır
    /// (durum ve silinme zamanı kalır). Bu koşula uyan satır "yeniden dolmuş"tur; uymayana (zaten boş) hiç dokunulmaz.
    /// </summary>
    private static readonly Expression<Func<User, bool>> DeletedUserHoldsPersonalData = u =>
        u.Status == UserStatus.Deleted &&
        (u.Phone != "" || u.FullName != "" || u.Province != "" || u.District != "" || u.PhotoUrl != null ||
         u.StaffRole != StaffRole.None || u.LastLoginAt != null || u.PrivacyConsentAt != null);

    public async Task<RetentionReport> RunAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var smsCutoff = now - TimeSpan.FromDays(abuse.Value.Sms.LogRetentionDays);
        var otpCutoff = now - TimeSpan.FromDays(1);
        var tokenCutoff = now - TimeSpan.FromDays(30);

        // Kişisel veri taşıyanlar önce: aşağıdaki eski toplu silmelerden biri takılsa bile bunlar her turda çalışır.
        var leftovers = await DeleteDeletedUserLeftoversAsync(cancellationToken);
        var rows = await StepAsync("silinmiş hesap kullanıcı satırları", () => BlankDeletedUserRowsAsync(cancellationToken));
        // Şikâyetçi kimliği yukarıda NULL yapıldıysa not aynı turda saklama süresine göre boşaltılabilir.
        var notes = await StepAsync("şikâyet notları", () => BlankOrphanedReportNotesAsync(now, cancellationToken));
        var audit = await StepAsync("denetim kayıtları", () => DeleteOldAuditLogsAsync(now, cancellationToken));

        var sms = await StepAsync("SMS günlüğü", () => db.SmsSendLogs.Where(l => l.CreatedAt < smsCutoff).ExecuteDeleteAsync(cancellationToken));
        var otp = await StepAsync("OTP istekleri", () => db.OtpChallenges.Where(c => c.ExpiresAt < otpCutoff).ExecuteDeleteAsync(cancellationToken));
        var tokens = await StepAsync(
            "oturum anahtarları",
            () => db.AuthTokens
                .Where(t => t.ExpiresAt < tokenCutoff || (t.RevokedAt != null && t.RevokedAt < tokenCutoff))
                .ExecuteDeleteAsync(cancellationToken));
        var counters = await StepAsync("kota sayaçları", () => db.UsageCounters.Where(c => c.ExpiresAt < now).ExecuteDeleteAsync(cancellationToken));
        // Süresi dolmuş engeller (ağ SMS engeli, doğrulama kilidi) bir gün sonra silinir.
        var blocks = await StepAsync("ağ engelleri", () => db.AbuseBlocks.Where(b => b.BlockedUntil < otpCutoff).ExecuteDeleteAsync(cancellationToken));

        return new RetentionReport(sms, otp, tokens, counters, blocks, audit, notes, leftovers, rows);
    }

    /// <summary>
    /// Adımı çalıştırır; iptal dışındaki hata günlüğe yazılır ve 0 döner: bir adımın zaman aşımı/kilit hatası sonraki adımları (özellikle
    /// kişisel veri silen adımları) engellemez. Aynı adım bir sonraki turda yeniden denenir (dilimli adımlar kaldığı yerden sürer).
    /// </summary>
    private async Task<int> StepAsync(string name, Func<Task<int>> run)
    {
        try
        {
            return await run();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "Bakım adımı başarısız, sonraki adımlar sürüyor: {Step}", name);
            return 0;
        }
    }

    /// <summary>Denetim kayıtları kimlik ve eylem tutar; sonsuza dek kalmaz. 0 = silme.</summary>
    private async Task<int> DeleteOldAuditLogsAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var days = retention.Value.AuditLogDays;
        if (days <= 0)
        {
            return 0;
        }

        var cutoff = now - TimeSpan.FromDays(days);
        return await InSlicesAsync(async () =>
        {
            var ids = await db.AuditLogs.Where(a => a.At < cutoff).OrderBy(a => a.At).Select(a => a.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0 ? 0 : await db.AuditLogs.Where(a => ids.Contains(a.Id)).ExecuteDeleteAsync(cancellationToken);
        });
    }

    /// <summary>
    /// Şikâyet edenin hesabı silindiyse (ReporterId NULL) serbest metin notu, şikâyet çözümlendikten (çözümlenmediyse açıldıktan)
    /// <c>Retention:ReportNoteDays</c> sonra boşaltılır. Şikâyetin kendisi, sebebi ve kararı kalır. 0 = boşaltma.
    /// </summary>
    private async Task<int> BlankOrphanedReportNotesAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var days = retention.Value.ReportNoteDays;
        if (days <= 0)
        {
            return 0;
        }

        var cutoff = now - TimeSpan.FromDays(days);
        return await InSlicesAsync(async () =>
        {
            var ids = await db.ListingReports
                .Where(r => r.ReporterId == null && r.Note != "" && (r.ResolvedAt ?? r.CreatedAt) < cutoff)
                .OrderBy(r => r.CreatedAt).Select(r => r.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0
                ? 0
                : await db.ListingReports.Where(r => ids.Contains(r.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.Note, ""), cancellationToken);
        });
    }

    /// <summary>
    /// Hesap silme tek işlemde her şeyi siler; silme işleminden SONRA, kilitle korunmayan bir yoldan yazılan satırlar (yükleme, başka
    /// kullanıcının yazdığı bildirim, silinen hesabı hedef alan engelleme) burada süpürülür. Silinmiş hesabın verisi için bekleme süresi yoktur.
    /// Her alt adım ayrı yalıtılır; sıra: diskteki dosyalar (en küçük ve en hassas, ÖNCE), ilan, favori, kayıtlı arama, engel, şikâyetçi kimliği
    /// ve en büyük tablo olan bildirim EN SON.
    /// </summary>
    private async Task<int> DeleteDeletedUserLeftoversAsync(CancellationToken cancellationToken)
    {
        var total = 0;

        total += await StepAsync("silinmiş hesap dosyaları", () => InSlicesAsync(async () =>
        {
            var files = await db.UploadedFiles.Where(f => f.Owner!.Status == UserStatus.Deleted).OrderBy(f => f.Id)
                .Select(f => new { f.Id, f.FileName }).Take(SliceSize).ToListAsync(cancellationToken);
            if (files.Count == 0)
            {
                return 0;
            }

            // Önce diskten (UnattachedFileCleanup ile aynı sıra): yarıda kesilirse kayıt kalır ve bir sonraki tur yeniden dener.
            foreach (var file in files)
            {
                await store.DeleteAsync(file.FileName, cancellationToken);
            }

            var ids = files.Select(f => f.Id).ToList();
            return await db.UploadedFiles.Where(f => ids.Contains(f.Id)).ExecuteDeleteAsync(cancellationToken);
        }));

        total += await StepAsync("silinmiş hesap ilanları", () => InSlicesAsync(async () =>
        {
            var ids = await db.Listings.Where(l => l.Owner!.Status == UserStatus.Deleted).OrderBy(l => l.Id).Select(l => l.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0 ? 0 : await db.Listings.Where(l => ids.Contains(l.Id)).ExecuteDeleteAsync(cancellationToken);
        }));

        total += await StepAsync("silinmiş hesap favorileri", () => InSlicesAsync(async () =>
        {
            var userIds = await db.Favorites.Where(f => f.User!.Status == UserStatus.Deleted).Select(f => f.UserId).Distinct()
                .OrderBy(id => id).Take(FavoriteSliceUsers).ToListAsync(cancellationToken);
            return userIds.Count == 0 ? 0 : await db.Favorites.Where(f => userIds.Contains(f.UserId)).ExecuteDeleteAsync(cancellationToken);
        }));

        total += await StepAsync("silinmiş hesap kayıtlı aramaları", () => InSlicesAsync(async () =>
        {
            var ids = await db.SavedSearches.Where(s => s.User!.Status == UserStatus.Deleted).OrderBy(s => s.Id).Select(s => s.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0 ? 0 : await db.SavedSearches.Where(s => ids.Contains(s.Id)).ExecuteDeleteAsync(cancellationToken);
        }));

        // Engelleme, silinen hesabı HEDEF alırsa hedefin kilidi alınmadığı için (karşılıklı engellemede kilit döngüsü olmasın) satır silme
        // temizliğinden sonra yazılabilir. Bileşik anahtar: dilim çiftlerle sınırlanır, her çift anahtarından silinir. Silinen çift filtreden çıkar.
        total += await StepAsync("silinmiş hesap engelleri", () => InSlicesAsync(async () =>
        {
            var pairs = await db.UserBlocks
                .Where(b => b.Blocker!.Status == UserStatus.Deleted || b.Blocked!.Status == UserStatus.Deleted)
                .OrderBy(b => b.BlockerId).ThenBy(b => b.BlockedId)
                .Select(b => new { b.BlockerId, b.BlockedId })
                .Take(SliceSize).ToListAsync(cancellationToken);
            var removed = 0;
            foreach (var pair in pairs)
            {
                removed += await db.UserBlocks.Where(b => b.BlockerId == pair.BlockerId && b.BlockedId == pair.BlockedId)
                    .ExecuteDeleteAsync(cancellationToken);
            }

            return removed;
        }));

        // Şikâyeti silmeden sonra yazılmış satır (şikâyet yolu silme kilidinin dışında kalmışsa) silinmiş hesabın kimliğini taşır: kimlik
        // boşaltılır, şikâyet kanıt olarak kalır; notu bir sonraki adım saklama süresi sonunda boşaltır. Güncellenen satır süzgeçten çıkar.
        total += await StepAsync("silinmiş hesap şikâyetçi kimlikleri", () => InSlicesAsync(async () =>
        {
            var ids = await db.ListingReports.Where(r => r.Reporter!.Status == UserStatus.Deleted).OrderBy(r => r.Id).Select(r => r.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0
                ? 0
                : await db.ListingReports.Where(r => ids.Contains(r.Id))
                    .ExecuteUpdateAsync(s => s.SetProperty(r => r.ReporterId, (Guid?)null), cancellationToken);
        }));

        total += await StepAsync("silinmiş hesap bildirimleri", () => InSlicesAsync(async () =>
        {
            var ids = await db.Notifications.Where(n => n.User!.Status == UserStatus.Deleted).OrderBy(n => n.Id).Select(n => n.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0 ? 0 : await db.Notifications.Where(n => ids.Contains(n.Id)).ExecuteDeleteAsync(cancellationToken);
        }));

        return total;
    }

    /// <summary>
    /// Silinmiş hesabın kullanıcı satırında kişisel alan yeniden dolmuşsa boşaltır (silmeyle yarışan giriş: son giriş zamanı, yönetici
    /// yetkisi; ya da kilitsiz bir yoldan yazılan alan). Boşaltılan küme <c>AccountService.DeleteAsync</c>'inkiyle aynıdır
    /// (<see cref="DeletedUserHoldsPersonalData"/>); zaten boş satıra DOKUNULMAZ (gereksiz yazma yok) ve boşalan satır süzgeçten çıkar.
    /// <c>users.status</c> üzerinde indeks yoktur: süzgeç tabloyu tarar (tur başına bir kez; bu ölçekte ucuz, kullanıcı sayısı çok büyürse
    /// <c>WHERE status = 'deleted'</c> kısmi indeksi eklenebilir).
    /// </summary>
    private async Task<int> BlankDeletedUserRowsAsync(CancellationToken cancellationToken) =>
        await InSlicesAsync(async () =>
        {
            var ids = await db.Users.Where(DeletedUserHoldsPersonalData).OrderBy(u => u.Id).Select(u => u.Id)
                .Take(SliceSize).ToListAsync(cancellationToken);
            return ids.Count == 0
                ? 0
                : await db.Users.Where(DeletedUserHoldsPersonalData).Where(u => ids.Contains(u.Id))
                    .ExecuteUpdateAsync(
                        s => s.SetProperty(u => u.Phone, "")
                            .SetProperty(u => u.FullName, "")
                            .SetProperty(u => u.Province, "")
                            .SetProperty(u => u.District, "")
                            .SetProperty(u => u.PhotoUrl, (string?)null)
                            .SetProperty(u => u.StaffRole, StaffRole.None)
                            .SetProperty(u => u.LastLoginAt, (DateTimeOffset?)null)
                            .SetProperty(u => u.PrivacyConsentAt, (DateTimeOffset?)null),
                        cancellationToken);
        });

    /// <summary>Dilim silinen/güncellenen satır vermeyene kadar tekrarlar; toplamı döner.</summary>
    private static async Task<int> InSlicesAsync(Func<Task<int>> slice)
    {
        var total = 0;
        while (true)
        {
            var affected = await slice();
            if (affected == 0)
            {
                return total;
            }

            total += affected;
        }
    }
}

/// <summary>Bakım işini düzenli çalıştırır. Hata uygulamayı düşürmez, günlüğe yazılır.</summary>
public sealed class DataRetentionService(
    IServiceScopeFactory scopes,
    IOptions<MaintenanceOptions> options,
    ILogger<DataRetentionService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Value.Enabled)
        {
            return;
        }

        // Açılışta hemen değil: uygulama ısınsın.
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(Math.Max(1, options.Value.IntervalMinutes)));
        try
        {
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
            do
            {
                try
                {
                    await using var scope = scopes.CreateAsyncScope();
                    var report = await scope.ServiceProvider.GetRequiredService<DataRetentionJob>().RunAsync(stoppingToken);
                    logger.LogInformation(
                        "Bakım tamamlandı: sms={Sms} otp={Otp} anahtar={Tokens} sayaç={Counters} engel={Blocks} denetim={Audit} şikâyetNotu={Notes} silinmişKalıntı={Leftovers} silinmişSatır={Rows}",
                        report.SmsLogs, report.OtpChallenges, report.AuthTokens, report.UsageCounters, report.AbuseBlocks,
                        report.AuditLogs, report.ReportNotes, report.DeletedUserLeftovers, report.DeletedUserRows);
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogError(exception, "Bakım işi başarısız");
                }
            }
            while (await timer.WaitForNextTickAsync(stoppingToken));
        }
        catch (OperationCanceledException)
        {
            // Kapanış.
        }
    }
}
