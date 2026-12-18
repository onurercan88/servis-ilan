using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Npgsql;
using ServisIlan.Api.Data;
using ServisIlan.Api.Domain;
using ServisIlan.Api.Infrastructure.Abuse;
using ServisIlan.Api.Infrastructure.Audit;
using ServisIlan.Api.Infrastructure.Auth;
using ServisIlan.Api.Infrastructure.Errors;
using ServisIlan.Api.Infrastructure.Files;
using ServisIlan.Api.Infrastructure.Options;
using ServisIlan.Api.Infrastructure.Text;

namespace ServisIlan.Api.Features.Auth;

/// <summary>
/// Giriş, üyelik ve çıkış. Kod doğrulaması <see cref="OtpService"/>'tedir. Kural: "hesap yok" (404 not_found) ve
/// "numara kayıtlı" (409 phone_taken) YALNIZCA kod doğrulandıktan sonra söylenir; doğru kodu bilmeyen kişi numaranın
/// kayıtlı olup olmadığını öğrenemez. Yönetici yetkisi yalnızca sunucu yapılandırmasından (Admin:Phones) verilir.
/// </summary>
public sealed class AuthService(
    AppDbContext db,
    OtpService otp,
    IUploadedImages images,
    IQuotaCounter quota,
    IClientNetwork network,
    IOptions<AuthOptions> authOptions,
    IOptions<AdminOptions> adminOptions,
    IOptions<AbuseOptions> abuseOptions,
    TimeProvider clock)
{
    private const string RegisterBucket = "auth.register";

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken cancellationToken)
    {
        var phone = PhoneNumber.Normalize(request.Phone) ?? throw ApiException.Validation(OtpService.PhoneError);
        var verification = await otp.VerifyAsync(phone, request.Code, cancellationToken);

        var user = await db.Users.WithProfile()
            .FirstOrDefaultAsync(u => u.Phone == phone && u.Status != UserStatus.Deleted, cancellationToken);
        if (user is null)
        {
            // Kod doğrulandı ama hesap yok: kod TÜKETİLMEZ (istemci aynı kodla üyeliğe geçer).
            throw ApiException.NotFound("Bu numarayla kayıtlı bir hesap bulunamadı. Üye olabilirsiniz.");
        }

        if (user.Status == UserStatus.Blocked)
        {
            throw ApiException.Forbidden("Hesabınız engellenmiş. Destek için bizimle iletişime geçin.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await otp.ConsumeAsync(verification.ChallengeId, cancellationToken);
        var token = await SignInAsync(user, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new AuthResponse(token, AccountMapper.ToResponse(user));
    }

    public async Task<AuthResponse> RegisterAsync(RegisterRequest request, CancellationToken cancellationToken)
    {
        var phone = PhoneNumber.Normalize(request.Phone) ?? throw ApiException.Validation(OtpService.PhoneError);
        var role = request.Role ?? throw ApiException.Validation("Hesap türünü seçin.");
        var now = clock.GetUtcNow();

        // Alanlar kod doğrulanmadan önce denetlenir (kodu boşa harcatmaz); sonuç numaranın varlığına bağlı değildir.
        var profile = ProfileValidator.Validate(
            role, request.FullName, request.Province, request.District, request.CompanyName, request.Driver, request.Hostess, now, requireRoleSection: true);

        var verification = await otp.VerifyAsync(phone, request.Code, cancellationToken);

        if (await db.Users.AnyAsync(u => u.Phone == phone && u.Status != UserStatus.Deleted, cancellationToken))
        {
            throw ApiException.Conflict(ErrorCodes.PhoneTaken, "Bu telefon numarası zaten kayıtlı. Giriş yapın.");
        }

        var userId = Guid.CreateVersion7();
        var imageUrl = await images.ResolveAsync(request.ImageUrl, userId, cancellationToken);

        // Hesap oluşturma ağ başına günlük kotası (toplu sahte hesap açmayı yavaşlatır).
        var allowed = await quota.TryConsumeAsync(
            RegisterBucket, network.Key, TimeSpan.FromDays(1), abuseOptions.Value.Quotas.RegisterPerNetworkPerDay, cancellationToken);
        if (!allowed.Allowed)
        {
            throw ApiException.RateLimited(allowed.RetryAfter);
        }

        var user = Build(userId, phone, role, profile, imageUrl, now);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.Users.Add(user);
            await otp.ConsumeAsync(verification.ChallengeId, cancellationToken);
            var token = await SignInAsync(user, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new AuthResponse(token, AccountMapper.ToResponse(user));
        }
        catch (DbUpdateException exception) when (exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            // Aynı numarayla eşzamanlı iki üyelik: benzersiz indeks kazananı belirler, kaybeden 409 alır.
            throw ApiException.Conflict(ErrorCodes.PhoneTaken, "Bu telefon numarası zaten kayıtlı. Giriş yapın.");
        }
    }

    /// <summary>Geçerli oturum anahtarını iptal eder (başka cihazlardaki anahtarlar etkilenmez). Tekrar çağrı zararsızdır.</summary>
    public async Task LogoutAsync(string? bearerToken, CancellationToken cancellationToken)
    {
        if (!TokenCodec.LooksValid(bearerToken))
        {
            return;
        }

        var hash = TokenCodec.Hash(bearerToken!);
        var now = clock.GetUtcNow();
        await db.AuthTokens.Where(t => t.TokenHash == hash && t.RevokedAt == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
    }

    /// <summary>
    /// Kullanıcının TÜM açık oturum anahtarlarını (isteği yapan dahil) iptal eder: "tüm cihazlardan çıkış" ve kayıp/çalıntı telefon için.
    /// İptal ile denetim kaydı (<c>auth.logout_all</c>, yalnızca iptal sayısı) tek işlemde yazılır. Tekrar çağrı zararsızdır.
    /// İptal edilen ve sayılan anahtarlar yalnızca GERÇEKTEN açık olanlardır (iptal edilmemiş ve süresi dolmamış): süresi dolmuş anahtar
    /// zaten geçersizdir (<c>BearerTokenHandler</c>) ve bakım işi siler; onu iptal etmek yetkiyi değiştirmez, yalnızca sayıyı şişirirdi.
    /// </summary>
    public async Task LogoutAllAsync(Guid userId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var revoked = await db.AuthTokens.Where(t => t.UserId == userId && t.RevokedAt == null && t.ExpiresAt > now)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAt, now), cancellationToken);
        db.Audit(clock, userId, "auth.logout_all", "user", userId, new { revoked });
        await db.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private User Build(Guid userId, string phone, UserRole role, ProfileData profile, string? imageUrl, DateTimeOffset now)
    {
        var user = new User
        {
            Id = userId,
            Phone = phone,
            Role = role,
            // İstemcinin gönderdiği staffRole hiçbir yerde okunmaz; yetki yalnızca SignInAsync'te yapılandırmadan verilir.
            StaffRole = StaffRole.None,
            Status = UserStatus.Active,
            FullName = profile.FullName,
            Province = profile.Province,
            District = profile.District,
            PhotoUrl = role == UserRole.Company ? null : imageUrl,
            CreatedAt = now,
            // KVKK aydınlatma onayı üyelik formundaki onay kutusuyla alınır; zamanı kayda geçer.
            PrivacyConsentAt = now,
        };

        if (role == UserRole.Company)
        {
            user.Company = new Company
            {
                UserId = userId,
                Name = profile.CompanyName!,
                ContactName = profile.FullName,
                Province = profile.Province,
                District = profile.District,
                LogoUrl = imageUrl,
            };
        }

        if (profile.Driver is { } driver)
        {
            user.Driver = new DriverProfile
            {
                UserId = userId,
                LicenseClasses = driver.LicenseClasses,
                HasSrc = driver.HasSrc,
                HasPsychotechnic = driver.HasPsychotechnic,
                Experience = driver.Experience,
            };
            if (driver.Vehicle is { } vehicle)
            {
                user.Vehicle = new Vehicle { UserId = userId, Type = vehicle.Type, Capacity = vehicle.Capacity, ModelYear = vehicle.ModelYear };
            }
        }

        if (profile.Hostess is { } hostess)
        {
            user.Hostess = new HostessProfile
            {
                UserId = userId,
                PreferredProvince = hostess.Province,
                PreferredDistricts = hostess.Districts,
                Experience = hostess.Experience,
                StartTime = hostess.Start,
                EndTime = hostess.End,
            };
        }

        return user;
    }

    /// <summary>Son giriş zamanını yazar, yapılandırmadaki yönetici telefonuna yetki verir, oturum anahtarı üretir ve kaydeder.</summary>
    private async Task<string> SignInAsync(User user, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        user.LastLoginAt = now;

        if (adminOptions.Value.IsAdminPhone(user.Phone) && user.StaffRole != StaffRole.Admin)
        {
            user.StaffRole = StaffRole.Admin;
            // Denetim kaydında telefon yoktur; yalnızca kullanıcı kimliği ve kaynak.
            db.Audit(clock, actorId: null, "admin.assigned", "user", user.Id, new { source = "config" });
        }

        var token = TokenCodec.Generate();
        db.AuthTokens.Add(new AuthToken
        {
            TokenHash = TokenCodec.Hash(token),
            UserId = user.Id,
            CreatedAt = now,
            LastUsedAt = now,
            ExpiresAt = now + authOptions.Value.TokenLifetime,
        });
        await db.SaveChangesAsync(cancellationToken);
        return token;
    }
}
