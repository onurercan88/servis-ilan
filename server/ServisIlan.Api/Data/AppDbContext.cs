using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Data;

public class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Company> Companies => Set<Company>();
    public DbSet<Vehicle> Vehicles => Set<Vehicle>();
    public DbSet<DriverProfile> DriverProfiles => Set<DriverProfile>();
    public DbSet<HostessProfile> HostessProfiles => Set<HostessProfile>();
    public DbSet<Listing> Listings => Set<Listing>();
    public DbSet<Favorite> Favorites => Set<Favorite>();
    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<ListingReport> ListingReports => Set<ListingReport>();
    public DbSet<UserBlock> UserBlocks => Set<UserBlock>();
    public DbSet<SavedSearch> SavedSearches => Set<SavedSearch>();
    public DbSet<ReviewSighting> ReviewSightings => Set<ReviewSighting>();
    public DbSet<OtpChallenge> OtpChallenges => Set<OtpChallenge>();
    public DbSet<AuthToken> AuthTokens => Set<AuthToken>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<UploadedFile> UploadedFiles => Set<UploadedFile>();
    public DbSet<SmsSendLog> SmsSendLogs => Set<SmsSendLog>();
    public DbSet<UsageCounter> UsageCounters => Set<UsageCounter>();
    public DbSet<AbuseBlock> AbuseBlocks => Set<AbuseBlock>();

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        // Tüm enum sütunları tel adıyla (camelCase metin) saklanır.
        builder.Properties<UserRole>().HaveConversion<EnumStringConverter<UserRole>>();
        builder.Properties<StaffRole>().HaveConversion<EnumStringConverter<StaffRole>>();
        builder.Properties<UserStatus>().HaveConversion<EnumStringConverter<UserStatus>>();
        builder.Properties<ListingType>().HaveConversion<EnumStringConverter<ListingType>>();
        builder.Properties<ListingStatus>().HaveConversion<EnumStringConverter<ListingStatus>>();
        builder.Properties<ModerationStatus>().HaveConversion<EnumStringConverter<ModerationStatus>>();
        builder.Properties<VehicleType>().HaveConversion<EnumStringConverter<VehicleType>>();
        builder.Properties<Experience>().HaveConversion<EnumStringConverter<Experience>>();
        builder.Properties<TimeBand>().HaveConversion<EnumStringConverter<TimeBand>>();
        builder.Properties<NotificationType>().HaveConversion<EnumStringConverter<NotificationType>>();
        builder.Properties<ReportReason>().HaveConversion<EnumStringConverter<ReportReason>>();
        builder.Properties<SmsKind>().HaveConversion<EnumStringConverter<SmsKind>>();
        builder.Properties<SmsSendResult>().HaveConversion<EnumStringConverter<SmsSendResult>>();
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AppDbContext).Assembly);
        ApplySnakeCaseNames(modelBuilder);
    }

    /// <summary>
    /// Tablo, sütun, anahtar ve indeks adlarını snake_case yapar (ek paket kullanmadan).
    /// Önce tablo ve sütunlar, sonra bunlardan türeyen anahtar/indeks adları dönüştürülür.
    /// </summary>
    private static void ApplySnakeCaseNames(ModelBuilder modelBuilder)
    {
        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.GetTableName() is { } table)
            {
                entity.SetTableName(Snake(table));
            }
        }

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            var storeObject = Microsoft.EntityFrameworkCore.Metadata.StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            foreach (var property in entity.GetProperties())
            {
                if (property.GetColumnName(storeObject) is { } column)
                {
                    property.SetColumnName(Snake(column), storeObject);
                }
            }
        }

        foreach (var entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (var key in entity.GetKeys())
            {
                if (key.GetName() is { } name)
                {
                    key.SetName(Snake(name));
                }
            }

            foreach (var foreignKey in entity.GetForeignKeys())
            {
                if (foreignKey.GetConstraintName() is { } name)
                {
                    foreignKey.SetConstraintName(Snake(name));
                }
            }

            foreach (var index in entity.GetIndexes())
            {
                if (index.GetDatabaseName() is { } name)
                {
                    index.SetDatabaseName(Snake(name));
                }
            }
        }
    }

    internal static string Snake(string name) =>
        Regex.Replace(Regex.Replace(name, "([a-z0-9])([A-Z])", "$1_$2"), "([A-Z]+)([A-Z][a-z])", "$1_$2").ToLowerInvariant();
}
