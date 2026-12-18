using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Auth;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Audit;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Sms;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Moderation;

/// <summary>
/// Yönetici işlemleri: yetkilileri listele, kullanıcı ara, moderatör yetkisi ver/al, hesap engelle/engeli kaldır. Kurallar istemci mock'uyla
/// (mock_moderation_repository.dart) ve README ile aynıdır. Yönetici yetkisi uygulamadan verilmez ya da alınmaz
/// (yalnızca Admin:Phones). Rol her istekte veritabanından okunduğu için yetki değişikliği mevcut oturumlarda HEMEN etkilidir.
/// TELEFON: kullanıcı araması ve "değişiklik yok" yanıtları telefonu maskeler; bilerek MASKESİZ olanlar yalnızca yetkili listesi,
/// engelli listesi ve gerçekten değiştirilen (denetlenen, hedefe bildirilen) hesabın yanıtıdır (server/README.md "Güvenlik kararları").
/// </summary>
public sealed partial class StaffAdminService(
    AppDbContext db,
    ICurrentUser current,
    TimeProvider clock,
    INotificationService notifications,
    IQuotaCounter quota,
    Paging paging,
    IOptions<ModerationLimitsOptions> limits)
{
    /// <summary>Arama sonucu üst sınırı (istemci mock'u: 20).</summary>
    public const int SearchLimit = 20;

    // Dart searchKey ile aynı katlama, SQL'de: İ I ı -> i, Türkçe harfler -> ASCII, kalan büyük harf lower() ile.
    // (PostgreSQL lower('İ') yerel ayara bağlıdır; translate ile güvenceye alınır.)
    private const string FoldFrom = "İIıÇçĞğÖöŞşÜüÂâÎîÛû";
    private const string FoldTo = "iiiccggoossuuaaiiuu";

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace();

    // ---- Yetkililer ----------------------------------------------------------------------------------------------------

    /// <summary>Önce yöneticiler, sonra moderatörler (ada göre, Türkçe sıra). Telefon MASKESİZ: yalnızca yöneticiye açık uçtur. Engelli yetkili de görünür (yetkisi alınabilsin).</summary>
    public async Task<List<UserResponse>> ModeratorsAsync(CancellationToken cancellationToken)
    {
        RequireAdmin();
        var users = await db.Users.AsNoTracking()
            .Where(u => u.StaffRole != StaffRole.None && u.Status != UserStatus.Deleted)
            .Take(paging.Clamp(int.MaxValue))
            .ToListAsync(cancellationToken);

        return users
            .OrderBy(u => u.StaffRole == StaffRole.Admin ? 0 : 1)
            .ThenBy(u => u.FullName, Comparer<string>.Create(TurkishText.Compare))
            .ThenBy(u => u.Id)
            .Select(u => AccountMapper.ToResponse(u).User)
            .ToList();
    }

    // ---- Kullanıcı arama -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Telefon rakamlarıyla (başında 0 ya da +90 olabilir) ya da ad / firma adı parçasıyla en çok 20 hesap. Harf içeren metin ad aramasıdır
    /// (Türkçe harf ve büyük-küçük duyarsız); yalnızca rakam/işaret içeren metin telefon parçasıdır. Yalnızca etkin hesaplar.
    /// Joker karakterler (% _ \) metin olarak aranır. Saatlik arama kotası vardır.
    /// Telefon YALNIZCA sorgu tam bir 10 haneli numaraysa (0/+90 yazımları dahil) açık döner; ad ve numara parçası aramalarında
    /// maskelidir ("5** *** ** 67"): arama, numara listesi çıkarmanın yolu olmasın. Her gerçek arama denetim kaydına yazılır
    /// (<c>admin.user_search</c>: yönetici, sorgu uzunluğu ve sonuç sayısı; sorgu metni YAZILMAZ).
    /// </summary>
    public async Task<List<AccountResponse>> SearchUsersAsync(string? query, CancellationToken cancellationToken)
    {
        var adminId = RequireAdmin();
        var text = Whitespace().Replace((query ?? string.Empty).Trim(), " ");
        if (text.Length == 0)
        {
            return [];
        }

        if (text.Length > limits.Value.AdminSearchQueryMaxLength)
        {
            throw ApiException.Validation($"Arama metni en fazla {limits.Value.AdminSearchQueryMaxLength} karakter olabilir.");
        }

        var byName = text.Any(char.IsLetter);
        var digits = byName ? string.Empty : PhoneDigits(text);
        if (!byName && digits.Length == 0)
        {
            return [];
        }

        // Kota yalnızca gerçek bir arama yapılacaksa tüketilir (boş/anlamsız sorgu veritabanına gitmez, hak yemez).
        var allowed = await quota.TryConsumeAsync("admin.user_search", adminId.ToString("N"), TimeSpan.FromHours(1), limits.Value.AdminSearchPerHour, cancellationToken);
        if (!allowed.Allowed)
        {
            throw ApiException.RateLimited(allowed.RetryAfter, "Çok fazla arama yaptınız. Biraz sonra tekrar deneyin.");
        }

        var ids = byName
            ? await FindIdsByNameAsync(TurkishText.Fold(text), cancellationToken)
            : await db.Users.AsNoTracking()
                .Where(u => u.Status == UserStatus.Active && u.Phone.Contains(digits))
                .OrderBy(u => u.FullName).ThenBy(u => u.Id)
                .Select(u => u.Id)
                .Take(SearchLimit)
                .ToListAsync(cancellationToken);

        var users = ids.Count == 0
            ? []
            : await db.Users.AsNoTracking().WithProfile().Where(u => ids.Contains(u.Id)).ToListAsync(cancellationToken);

        // Kişisel veriye (telefon) erişim iz bırakır; sorgu metni kendisi kişisel veri olabileceği için YAZILMAZ. Sonuçsuz arama da yazılır.
        db.Audit(clock, adminId, "admin.user_search", "user", detail: new { queryLength = text.Length, resultCount = users.Count });
        await db.SaveChangesAsync(cancellationToken);

        // 10 haneli numara ancak TAM eşleşir (kayıtlı numara 10 haneli); yalnızca bu durumda telefon açık döner.
        var exactPhone = !byName && digits.Length == 10;
        return users
            .OrderBy(u => u.FullName, Comparer<string>.Create(TurkishText.Compare))
            .ThenBy(u => u.Id)
            .Select(AccountMapper.ToResponse)
            .Select(r => exactPhone ? r : r with { User = r.User with { Phone = PhoneMask.Display(r.User.Phone) } })
            .ToList();
    }

    private async Task<List<Guid>> FindIdsByNameAsync(string foldedQuery, CancellationToken cancellationToken)
    {
        var pattern = "%" + foldedQuery.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
        return await db.Database.SqlQuery<Guid>($"""
            SELECT u.id AS "Value"
            FROM users u
            WHERE u.status = 'active'
              AND lower(translate(u.full_name || ' ' || COALESCE((SELECT c.name FROM companies c WHERE c.user_id = u.id), ''), {FoldFrom}, {FoldTo})) LIKE {pattern} ESCAPE '\'
            ORDER BY lower(translate(u.full_name, {FoldFrom}, {FoldTo})), u.id
            LIMIT {SearchLimit}
            """).ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Telefon parçası: yalnızca rakamlar. Kayıtlı numara 5XXXXXXXXX'tir; başındaki 0 / +90 / 0090 atılır
    /// (istemci mock'u: 11 haneden uzun ve 90 ile başlayan, sonra baştaki 0; "+90" ve "0090" açıkça yazılmışsa kısa parçada da atılır).
    /// </summary>
    private static string PhoneDigits(string text)
    {
        var digits = new string(text.Where(char.IsAsciiDigit).ToArray());
        if (digits.StartsWith("0090", StringComparison.Ordinal))
        {
            digits = digits[4..];
        }
        else if (digits.StartsWith("90", StringComparison.Ordinal) && (digits.Length > 10 || text.TrimStart().StartsWith('+')))
        {
            digits = digits[2..];
        }

        return digits.StartsWith('0') ? digits[1..] : digits;
    }

    // ---- Moderatör yetkisi ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Yetki ver (enabled=true) ya da al. Zaten o roldeki kullanıcıya hiçbir şey yapılmaz (bildirim, denetim kaydı yok); yönetici hesabında 403,
    /// olmayan/silinmiş kullanıcıda 404, engelli hesaba yetki verilemez (409; engel kalkınca sessizce yetkili olmasın). Aynı kullanıcı için eşzamanlı
    /// iki istek advisory kilitle sıralanır: çift bildirim ya da yarım durum oluşmaz. Rol/yetki + bildirim + denetim tek işlemdedir.
    /// </summary>
    public async Task<UserResponse> SetModeratorAsync(Guid userId, SetModeratorRequest? request, CancellationToken cancellationToken)
    {
        var adminId = RequireAdmin();
        var enabled = request?.Enabled ?? throw ApiException.Validation("\"enabled\" alanı zorunlu (true ya da false).");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockStaffRoleAsync(userId, cancellationToken);

        var target = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.Status != UserStatus.Deleted, cancellationToken)
            ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        if (target.StaffRole == StaffRole.Admin)
        {
            throw ApiException.Forbidden("Yönetici hesabında yetki değişikliği yapılamaz.");
        }

        var role = enabled ? StaffRole.Moderator : StaffRole.None;
        if (target.StaffRole == role)
        {
            // Değişiklik yok: denetim kaydı ve bildirim da yok. Telefon MASKELİ döner; yoksa bu uç, denetimsiz ve sınırsız (yazma sınırı
            // dışında) numara okumanın yolu olurdu (arama maskesini boşa çıkarırdı). Gerçek değişiklik denetlenir ve hedefe bildirilir.
            return MaskedUser(target);
        }

        if (enabled && target.Status != UserStatus.Active)
        {
            throw ApiException.Conflict(ErrorCodes.InvalidState, "Engellenmiş bir hesaba yetki verilemez.");
        }

        // Koşullu güncelleme: kullanıcı bu arada hesabını sildiyse (anonimleştirme advisory kilidimizi bilmez) satır eşleşmez ve
        // silinmiş hesaba yetki yazılmaz. Rol de beklenen değerdeyse değişir.
        var before = target.StaffRole;
        var updated = await db.Users
            .Where(u => u.Id == userId && u.Status != UserStatus.Deleted && u.StaffRole == before)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.StaffRole, role), cancellationToken);
        if (updated == 0)
        {
            throw ApiException.NotFound("Kullanıcı bulunamadı.");
        }

        target.StaffRole = role;
        notifications.Create(
            target.Id,
            NotificationType.StaffRoleChanged,
            enabled ? NotificationMessages.ModeratorGrantedTitle : NotificationMessages.ModeratorRevokedTitle,
            enabled ? NotificationMessages.ModeratorGrantedBody : NotificationMessages.ModeratorRevokedBody);
        // Telefon ve ad YAZILMAZ: yalnızca kimlikler ve rol değişimi.
        db.Audit(clock, adminId, "user.staff_role_changed", "user", target.Id, new { from = before, to = role });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountMapper.ToResponse(target).User;
    }

    // ---- Hesap engeli --------------------------------------------------------------------------------------------------

    /// <summary>Engellenen hesaplar (ada göre, Türkçe sıra). Telefon MASKESİZ: yalnızca yöneticiye açık uçtur.</summary>
    public async Task<List<UserResponse>> BlockedAsync(CancellationToken cancellationToken)
    {
        RequireAdmin();
        // Liste kesilmez: kayıtlar yalnızca yöneticinin tek tek işlemiyle oluşur ve kesilen hesabın engeli uygulamadan kaldırılamazdı.
        var users = await db.Users.AsNoTracking()
            .Where(u => u.Status == UserStatus.Blocked)
            .ToListAsync(cancellationToken);
        return users
            .OrderBy(u => u.FullName, Comparer<string>.Create(TurkishText.Compare))
            .ThenBy(u => u.Id)
            .Select(u => AccountMapper.ToResponse(u).User)
            .ToList();
    }

    /// <summary>
    /// Hesabı engeller (enabled=true) ya da engeli kaldırır. Engelin etkisi başka yerlerde zaten uygulanır: oturum 401 alır, SMS kodu
    /// gitmez, ilanlar herkese açık listelerden kalkar. Engellerken moderatör yetkisi de alınır (engel kalkınca sessizce yetkili
    /// olmasın) ve anahtarlar iptal edilir (engel kalkınca eski oturum canlanmasın). Yönetici hesabı engellenemez (403).
    /// Zaten o durumdaki hesapta hiçbir şey yapılmaz. Yetki değişikliğiyle aynı kilidi kullanır: ikisi araya giremez.
    /// </summary>
    public async Task<UserResponse> SetBlockedAsync(Guid userId, SetBlockedRequest? request, CancellationToken cancellationToken)
    {
        var adminId = RequireAdmin();
        var enabled = request?.Enabled ?? throw ApiException.Validation("\"enabled\" alanı zorunlu (true ya da false).");

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await LockStaffRoleAsync(userId, cancellationToken);

        var target = await db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId && u.Status != UserStatus.Deleted, cancellationToken)
            ?? throw ApiException.NotFound("Kullanıcı bulunamadı.");
        if (target.StaffRole == StaffRole.Admin)
        {
            throw ApiException.Forbidden("Yönetici hesabı engellenemez.");
        }

        var status = enabled ? UserStatus.Blocked : UserStatus.Active;
        if (target.Status == status)
        {
            // Değişiklik yok: denetim kaydı yok, bu yüzden telefon MASKELİ döner (bkz. SetModeratorAsync).
            return MaskedUser(target);
        }

        var before = target.Status;
        var removedRole = enabled ? target.StaffRole : StaffRole.None;
        var role = enabled ? StaffRole.None : target.StaffRole;
        // Koşullu güncelleme: kullanıcı bu arada hesabını sildiyse satır eşleşmez.
        var updated = await db.Users
            .Where(u => u.Id == userId && u.Status == before)
            .ExecuteUpdateAsync(s => s.SetProperty(u => u.Status, status).SetProperty(u => u.StaffRole, role), cancellationToken);
        if (updated == 0)
        {
            throw ApiException.NotFound("Kullanıcı bulunamadı.");
        }

        if (enabled)
        {
            var now = clock.GetUtcNow();
            await db.AuthTokens.Where(t => t.UserId == userId && t.RevokedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        }

        target.Status = status;
        target.StaffRole = role;
        db.Audit(clock, adminId, enabled ? "user.blocked" : "user.unblocked", "user", target.Id, new { removedRole });

        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return AccountMapper.ToResponse(target).User;
    }

    /// <summary>Telefonu maskelenmiş kullanıcı yanıtı ("5** *** ** 67"): denetimsiz yollarda telefon açık dönmesin.</summary>
    private static UserResponse MaskedUser(User target) =>
        AccountMapper.ToResponse(target).User with { Phone = PhoneMask.Display(target.Phone) };

    private Task LockStaffRoleAsync(Guid userId, CancellationToken cancellationToken)
    {
        var lockKey = $"staff.role:{userId:N}";
        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", cancellationToken);
    }

    private Guid RequireAdmin()
    {
        if (!current.IsAdmin)
        {
            throw ApiException.Forbidden();
        }

        return current.RequiredUserId;
    }
}
