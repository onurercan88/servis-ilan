using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Data.Configurations;

internal sealed class UserConfiguration : IEntityTypeConfiguration<User>
{
    public void Configure(EntityTypeBuilder<User> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Phone).HasMaxLength(10).IsRequired();
        b.Property(x => x.FullName).HasMaxLength(120).IsRequired();
        b.Property(x => x.Province).HasMaxLength(60).IsRequired();
        b.Property(x => x.District).HasMaxLength(60).IsRequired();
        b.Property(x => x.PhotoUrl).HasMaxLength(500);

        // Telefon silinmeyen hesaplar arasında benzersizdir: hesabını silen biri aynı numarayla yeniden üye olabilir.
        b.HasIndex(x => x.Phone).IsUnique().HasFilter("status <> 'deleted'").HasDatabaseName("ux_users_phone_active");
        // Yönetim ekranı yalnızca yetkilileri listeler; yetkililer azdır, kısmi indeks yeter.
        b.HasIndex(x => x.StaffRole).HasFilter("staff_role <> 'none'").HasDatabaseName("ix_users_staff_role");
        b.ToTable(t => t.HasCheckConstraint("ck_users_phone_format", "status = 'deleted' OR phone ~ '^5[0-9]{9}$'"));

        b.HasOne(x => x.Company).WithOne(x => x.User).HasForeignKey<Company>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Vehicle).WithOne(x => x.User).HasForeignKey<Vehicle>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Driver).WithOne(x => x.User).HasForeignKey<DriverProfile>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Hostess).WithOne(x => x.User).HasForeignKey<HostessProfile>(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class CompanyConfiguration : IEntityTypeConfiguration<Company>
{
    public void Configure(EntityTypeBuilder<Company> b)
    {
        b.HasKey(x => x.Id);
        b.HasIndex(x => x.UserId).IsUnique().HasDatabaseName("ux_companies_user_id");
        b.Property(x => x.Name).HasMaxLength(120).IsRequired();
        b.Property(x => x.ContactName).HasMaxLength(120).IsRequired();
        b.Property(x => x.Province).HasMaxLength(60).IsRequired();
        b.Property(x => x.District).HasMaxLength(60).IsRequired();
        b.Property(x => x.LogoUrl).HasMaxLength(500);
    }
}

internal sealed class VehicleConfiguration : IEntityTypeConfiguration<Vehicle>
{
    public void Configure(EntityTypeBuilder<Vehicle> b)
    {
        b.HasKey(x => x.UserId);
        b.ToTable(t =>
        {
            t.HasCheckConstraint("ck_vehicles_capacity", "capacity BETWEEN 1 AND 100");
            t.HasCheckConstraint("ck_vehicles_model_year", "model_year BETWEEN 1980 AND 2100");
        });
    }
}

internal sealed class DriverProfileConfiguration : IEntityTypeConfiguration<DriverProfile>
{
    public void Configure(EntityTypeBuilder<DriverProfile> b)
    {
        b.HasKey(x => x.UserId);
        b.Property(x => x.LicenseClasses).HasEnumArrayConversion();
    }
}

internal sealed class HostessProfileConfiguration : IEntityTypeConfiguration<HostessProfile>
{
    public void Configure(EntityTypeBuilder<HostessProfile> b)
    {
        b.HasKey(x => x.UserId);
        b.Property(x => x.PreferredProvince).HasMaxLength(60).IsRequired();
        b.Property(x => x.PreferredDistricts).HasStringArray();
    }
}

internal sealed class AuthTokenConfiguration : IEntityTypeConfiguration<AuthToken>
{
    public void Configure(EntityTypeBuilder<AuthToken> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.TokenHash).HasMaxLength(32).IsRequired();
        b.HasIndex(x => x.TokenHash).IsUnique().HasDatabaseName("ux_auth_tokens_token_hash");
        b.HasIndex(x => x.UserId).HasDatabaseName("ix_auth_tokens_user_id");
        b.HasIndex(x => x.ExpiresAt).HasDatabaseName("ix_auth_tokens_expires_at");
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class OtpChallengeConfiguration : IEntityTypeConfiguration<OtpChallenge>
{
    public void Configure(EntityTypeBuilder<OtpChallenge> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Phone).HasMaxLength(10).IsRequired();
        b.Property(x => x.CodeHash).HasMaxLength(32).IsRequired();
        // Telefonun son kodu: yeni kod eskisini geçersiz kılar, doğrulama en yenisine bakar.
        b.HasIndex(x => new { x.Phone, x.CreatedAt }).HasDatabaseName("ix_otp_challenges_phone_created_at");
        b.HasIndex(x => x.ExpiresAt).HasDatabaseName("ix_otp_challenges_expires_at");
    }
}
