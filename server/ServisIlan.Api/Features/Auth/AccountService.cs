using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Features.Listings;
using ServisIlan.Api.Infrastructure.Audit;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// Oturum açmış kullanıcının kendi hesabı: okuma, güncelleme, silme (KVKK). İstemciden gelen id, role, phone,
/// createdAt ve staffRole HİÇBİR yerde okunmaz: kimlik ve rol oturumdan, yetki sunucudan gelir.
/// </summary>
public sealed class AccountService(
    AppDbContext db,
    ICurrentUser current,
    IUploadedImages images,
    IFileStore store,
    TimeProvider clock)
{
    public async Task<AccountResponse> GetAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var user = await db.Users.AsNoTracking().WithProfile()
            .FirstOrDefaultAsync(u => u.Id == userId && u.Status == UserStatus.Active, cancellationToken)
            ?? throw ApiException.Unauthorized();
        return AccountMapper.ToResponse(user);
    }

    public async Task<AccountResponse> UpdateAsync(UpdateAccountRequest request, CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var now = clock.GetUtcNow();
        var user = await db.Users.WithProfile()
            .FirstOrDefaultAsync(u => u.Id == userId && u.Status == UserStatus.Active, cancellationToken)
            ?? throw ApiException.Unauthorized();

        var input = request.User ?? throw ApiException.Validation("Kullanıcı bilgileri zorunlu.");
        var isCompany = user.Role == UserRole.Company;

        // Rol değişmez; yalnızca kendi türünün bölümü okunur, diğerleri yok sayılır.
        var profile = ProfileValidator.Validate(
            user.Role,
            input.FullName,
            input.Province,
            input.District,
            request.Company?.Name ?? user.Company?.Name,
            request.Driver,
            request.Hostess,
            now,
            requireRoleSection: false);

        var oldImage = isCompany ? user.Company?.LogoUrl : user.PhotoUrl;
        var requestedImage = isCompany
            ? (request.Company is null ? oldImage : request.Company.LogoUrl)
            : input.PhotoUrl;
        // Görsel değişmediyse yeniden doğrulanmaz: adres kökü (PublicBaseUrl, host) sonradan değişse de profil düzenlenebilsin.
        var newImage = requestedImage == oldImage ? oldImage : await images.ResolveAsync(requestedImage, userId, cancellationToken);

        var ownerBefore = OwnerFacts(user);

        user.FullName = profile.FullName;
        user.Province = profile.Province;
        user.District = profile.District;
        if (isCompany)
        {
            var company = user.Company ?? new Company { UserId = userId };
            company.Name = profile.CompanyName!;
            company.ContactName = profile.FullName;
            company.Province = profile.Province;
            company.District = profile.District;
            company.LogoUrl = newImage;
            user.PhotoUrl = null;
            if (user.Company is null)
            {
                user.Company = company;
            }
        }
        else
        {
            user.PhotoUrl = newImage;
        }

        if (profile.Driver is { } driver)
        {
            ApplyDriver(user, driver);
        }

        if (profile.Hostess is { } hostess)
        {
            ApplyHostess(user, hostess);
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        // İlanlardaki herkese açık ad ve görsel, AYNI işlemde güncel tutulur (README sunucu kuralı).
        if (ownerBefore != OwnerFacts(user))
        {
            await ListingOwnerSync.RefreshAsync(db, userId, cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);

        // Değiştirilen/kaldırılan eski görsel başka yerde kullanılmıyorsa diskten silinir (kayıttan SONRA).
        if (oldImage != newImage)
        {
            await images.DeleteIfUnusedAsync([oldImage], cancellationToken);
        }

        return AccountMapper.ToResponse(user);
    }

    /// <summary>
    /// KVKK: hesabı siler. İlanlar, favoriler, bildirimler, oturum anahtarları, yüklenen dosyalar (diskten de) ve profil
    /// satırları silinir; kullanıcı satırı kimliksizleştirilir (telefon boşalır, kişisel alanlar silinir, durum "deleted").
    /// Aynı numara yeniden üye olabilir. Denetim kaydı kişisel veri içermez (yalnızca kimlik ve eylem).
    /// </summary>
    public async Task DeleteAsync(CancellationToken cancellationToken)
    {
        var userId = current.RequiredUserId;
        var now = clock.GetUtcNow();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Id == userId && u.Status == UserStatus.Active, cancellationToken)
            ?? throw ApiException.Unauthorized();
        var phone = user.Phone;

        var fileNames = await db.UploadedFiles.Where(f => f.OwnerId == userId).Select(f => f.FileName).ToListAsync(cancellationToken);

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Listings.Where(l => l.OwnerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Favorites.Where(f => f.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        // Hesap satırı silinmez (kimliksizleşir): engel kayıtları iki yönde de burada silinir.
        await db.UserBlocks.Where(b => b.BlockerId == userId || b.BlockedId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Notifications.Where(n => n.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.SavedSearches.Where(s => s.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.AuthTokens.Where(t => t.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.OtpChallenges.Where(c => c.Phone == phone).ExecuteDeleteAsync(cancellationToken);
        await db.ListingReports.Where(r => r.ReporterId == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.ReporterId, (Guid?)null), cancellationToken);
        await db.Listings.Where(l => l.ReviewedById == userId)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.ReviewedByName, (string?)null), cancellationToken);
        await db.UploadedFiles.Where(f => f.OwnerId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Companies.Where(c => c.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.Vehicles.Where(v => v.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.DriverProfiles.Where(d => d.UserId == userId).ExecuteDeleteAsync(cancellationToken);
        await db.HostessProfiles.Where(h => h.UserId == userId).ExecuteDeleteAsync(cancellationToken);

        user.Phone = "";
        user.FullName = "";
        user.Province = "";
        user.District = "";
        user.PhotoUrl = null;
        user.StaffRole = StaffRole.None;
        user.Status = UserStatus.Deleted;
        user.DeletedAt = now;
        user.LastLoginAt = null;
        user.PrivacyConsentAt = null;
        db.Audit(clock, userId, "user.delete", "user", userId);
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // Diskten silme geri alınamaz; kayıt silindikten sonra yapılır. Silinemeyen dosyayı bakım işi (kayıtsız dosya taraması) toplar.
        foreach (var name in fileNames)
        {
            await store.DeleteAsync(name, cancellationToken);
        }
    }

    /// <summary>İlanlardaki ad ve görseli belirleyen alanlar; değişmediyse ilanlara dokunulmaz.</summary>
    private static (string Name, string? Image) OwnerFacts(User user) => (
        user.Company?.Name ?? NameMasker.Mask(user.FullName),
        user.Company?.LogoUrl ?? user.PhotoUrl);

    private void ApplyDriver(User user, DriverData data)
    {
        var profile = user.Driver;
        if (profile is null)
        {
            profile = new DriverProfile { UserId = user.Id };
            user.Driver = profile;
        }

        profile.LicenseClasses = data.LicenseClasses;
        profile.HasSrc = data.HasSrc;
        profile.HasPsychotechnic = data.HasPsychotechnic;
        profile.Experience = data.Experience;

        if (data.Vehicle is null)
        {
            if (user.Vehicle is not null)
            {
                db.Vehicles.Remove(user.Vehicle);
                user.Vehicle = null;
            }

            return;
        }

        var vehicle = user.Vehicle;
        if (vehicle is null)
        {
            vehicle = new Vehicle { UserId = user.Id };
            user.Vehicle = vehicle;
        }

        vehicle.Type = data.Vehicle.Type;
        vehicle.Capacity = data.Vehicle.Capacity;
        vehicle.ModelYear = data.Vehicle.ModelYear;
    }

    private static void ApplyHostess(User user, HostessData data)
    {
        var profile = user.Hostess;
        if (profile is null)
        {
            profile = new HostessProfile { UserId = user.Id };
            user.Hostess = profile;
        }

        profile.PreferredProvince = data.Province;
        profile.PreferredDistricts = data.Districts;
        profile.Experience = data.Experience;
        profile.StartTime = data.Start;
        profile.EndTime = data.End;
    }
}
