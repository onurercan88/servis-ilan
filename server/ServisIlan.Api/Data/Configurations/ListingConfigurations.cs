using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Data.Configurations;

internal sealed class ListingConfiguration : IEntityTypeConfiguration<Listing>
{
    public void Configure(EntityTypeBuilder<Listing> b)
    {
        b.HasKey(x => x.Id);

        // Eşzamanlılık: PostgreSQL xmin sistem sütunu (satır her değiştiğinde değişir; ayrı sütun oluşturulmaz).
        // UseXminAsConcurrencyToken() artık eski (derleme uyarısı verir); aynı eşleme elle yazıldı.
        b.Property(x => x.Version)
            .HasColumnName("xmin")
            .HasColumnType("xid")
            .ValueGeneratedOnAddOrUpdate()
            .IsConcurrencyToken();

        b.Property(x => x.OwnerName).HasMaxLength(120).IsRequired();
        b.Property(x => x.OwnerImageUrl).HasMaxLength(500);
        b.Property(x => x.RejectionReason).HasMaxLength(300);
        b.Property(x => x.ReviewedByName).HasMaxLength(120);
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.RouteNote).HasMaxLength(500).IsRequired();
        b.Property(x => x.Description).HasMaxLength(4000).IsRequired();
        b.Property(x => x.Province).HasMaxLength(60).IsRequired();
        b.Property(x => x.DestinationProvince).HasMaxLength(60);
        b.Property(x => x.Districts).HasStringArray();
        b.Property(x => x.DestinationDistricts).HasStringArray();
        b.Property(x => x.WorkDays).HasEnumArrayConversion();
        b.Property(x => x.Details).HasColumnType("jsonb").IsRequired().HasDefaultValueSql("'{}'::jsonb");
        b.Property(x => x.SearchText).IsRequired();
        b.Property(x => x.OwnerSearch).HasMaxLength(200).IsRequired().HasDefaultValue("");

        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Company).WithMany().HasForeignKey(x => x.CompanyId).OnDelete(DeleteBehavior.SetNull);
        b.HasOne(x => x.ReviewedBy).WithMany().HasForeignKey(x => x.ReviewedById).OnDelete(DeleteBehavior.SetNull);

        // Herkese açık liste/arama: yalnızca onaylı, süresi dolmamış, ile göre.
        b.HasIndex(x => new { x.Moderation, x.ExpiresAt, x.Province }).HasDatabaseName("ix_listings_moderation_expires_province");
        b.HasIndex(x => new { x.Type, x.Moderation, x.ExpiresAt }).HasDatabaseName("ix_listings_type_moderation_expires");
        // Onay kuyruğu: en eskiden yeniye.
        b.HasIndex(x => new { x.Moderation, x.SubmittedAt }).HasDatabaseName("ix_listings_moderation_submitted");
        // İlanlarım ve firma sayfası.
        b.HasIndex(x => new { x.OwnerId, x.CreatedAt }).HasDatabaseName("ix_listings_owner_created");
        b.HasIndex(x => x.CompanyId).HasDatabaseName("ix_listings_company_id");
        // Öne çıkanlar az sayıdadır; kısmi indeks.
        b.HasIndex(x => x.IsFeatured).HasFilter("is_featured").HasDatabaseName("ix_listings_featured");
        b.HasIndex(x => x.DestinationProvince).HasDatabaseName("ix_listings_destination_province");
        // İlçe kesişimi (district && ...) sorguları için.
        b.HasIndex(x => x.Districts).HasMethod("gin").HasDatabaseName("ix_listings_districts");
        b.HasIndex(x => x.DestinationDistricts).HasMethod("gin").HasDatabaseName("ix_listings_destination_districts");
        // Arama süzgeçleri.
        b.HasIndex(x => x.VehicleType).HasDatabaseName("ix_listings_vehicle_type");
        b.HasIndex(x => x.Capacity).HasDatabaseName("ix_listings_capacity");
        b.HasIndex(x => x.TimeBand).HasDatabaseName("ix_listings_time_band");
        b.HasIndex(x => x.Experience).HasDatabaseName("ix_listings_experience");
        b.HasIndex(x => new { x.SalaryMin, x.SalaryMax }).HasDatabaseName("ix_listings_salary");
        b.HasIndex(x => x.PublishedAt).IsDescending().HasDatabaseName("ix_listings_published_at");
        // Herkese açık liste ve arama sırası (en yeni önce): yalnızca onaylı ve yayındaki ilanlar. Süre (expires_at) ve sahip
        // durumu kalan süzgeçtir; kısmi indeks yalnızca bu satırları taşır, sıralama için ayrı sıralama gerekmez.
        b.HasIndex(x => new { x.PublishedAt, x.Id }).IsDescending(true, true)
            .HasFilter("moderation = 'approved' AND status = 'published'")
            .HasDatabaseName("ix_listings_public_published");
    }
}

internal sealed class ReviewSightingConfiguration : IEntityTypeConfiguration<ReviewSighting>
{
    public void Configure(EntityTypeBuilder<ReviewSighting> b)
    {
        b.HasKey(x => new { x.ReviewerId, x.ListingId });
        b.HasOne<User>().WithMany().HasForeignKey(x => x.ReviewerId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne<Listing>().WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.ListingId).HasDatabaseName("ix_review_sightings_listing_id");
    }
}

internal sealed class FavoriteConfiguration : IEntityTypeConfiguration<Favorite>
{
    public void Configure(EntityTypeBuilder<Favorite> b)
    {
        b.HasKey(x => new { x.UserId, x.ListingId });
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        // Favori listesi (en yeni üstte) ve ilan silinirken ters yön.
        b.HasIndex(x => new { x.UserId, x.CreatedAt }).IsDescending(false, true).HasDatabaseName("ix_favorites_user_created");
        b.HasIndex(x => x.ListingId).HasDatabaseName("ix_favorites_listing_id");
    }
}

internal sealed class NotificationConfiguration : IEntityTypeConfiguration<Notification>
{
    public void Configure(EntityTypeBuilder<Notification> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Title).HasMaxLength(200).IsRequired();
        b.Property(x => x.Body).HasMaxLength(1000).IsRequired();
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.SetNull);
        // Okunmamış sayısı ve liste.
        b.HasIndex(x => new { x.UserId, x.IsRead }).HasDatabaseName("ix_notifications_user_read");
        b.HasIndex(x => new { x.UserId, x.CreatedAt }).IsDescending(false, true).HasDatabaseName("ix_notifications_user_created");
        b.HasIndex(x => x.ListingId).HasDatabaseName("ix_notifications_listing_id");
        // Eski bildirimlerin temizliği (Notifications:RetentionDays): tüm kullanıcılar üzerinde tarih aralığı taraması.
        b.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_notifications_created_at");
    }
}

internal sealed class ListingReportConfiguration : IEntityTypeConfiguration<ListingReport>
{
    public void Configure(EntityTypeBuilder<ListingReport> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Note).HasMaxLength(1000).IsRequired();
        b.HasOne(x => x.Listing).WithMany().HasForeignKey(x => x.ListingId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Reporter).WithMany().HasForeignKey(x => x.ReporterId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => new { x.ListingId, x.CreatedAt }).HasDatabaseName("ix_listing_reports_listing_created");
        b.HasIndex(x => new { x.ReporterId, x.CreatedAt }).HasDatabaseName("ix_listing_reports_reporter_created");
        // Bir kullanıcı bir ilanı bir kez şikâyet eder (eşzamanlı çift istek de ikinci satırı yazamaz).
        // Hesap silinince ReporterId NULL olur; NULL'lar benzersizliğe girmez.
        b.HasIndex(x => new { x.ListingId, x.ReporterId }).IsUnique()
            .HasFilter("reporter_id IS NOT NULL")
            .HasDatabaseName("ux_listing_reports_listing_reporter");
        // Yetkilinin açık şikâyet listesi ve sayacı.
        b.HasIndex(x => x.CreatedAt).HasFilter("resolved_at IS NULL").HasDatabaseName("ix_listing_reports_open");
    }
}

internal sealed class SavedSearchConfiguration : IEntityTypeConfiguration<SavedSearch>
{
    public void Configure(EntityTypeBuilder<SavedSearch> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Criteria).HasMaxLength(4000).IsRequired();
        b.Property(x => x.Province).HasMaxLength(60);
        b.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => new { x.UserId, x.CreatedAt }).HasDatabaseName("ix_saved_searches_user_created");
        b.HasIndex(x => new { x.Province, x.Type }).HasDatabaseName("ix_saved_searches_prefilter");
    }
}

internal sealed class UserBlockConfiguration : IEntityTypeConfiguration<UserBlock>
{
    public void Configure(EntityTypeBuilder<UserBlock> b)
    {
        // Anahtar aynı zamanda "bu kullanıcı bunu engelledi mi?" süzgecinin indeksidir.
        b.HasKey(x => new { x.BlockerId, x.BlockedId });
        b.HasOne(x => x.Blocker).WithMany().HasForeignKey(x => x.BlockerId).OnDelete(DeleteBehavior.Cascade);
        b.HasOne(x => x.Blocked).WithMany().HasForeignKey(x => x.BlockedId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.BlockedId).HasDatabaseName("ix_user_blocks_blocked_id");
    }
}
