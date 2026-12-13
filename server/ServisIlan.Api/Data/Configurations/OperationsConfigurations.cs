using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ServisIlan.Api.Domain;

namespace ServisIlan.Api.Data.Configurations;

internal sealed class AuditLogConfiguration : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.Action).HasMaxLength(80).IsRequired();
        b.Property(x => x.TargetType).HasMaxLength(40).IsRequired();
        b.Property(x => x.TargetId).HasMaxLength(64);
        b.Property(x => x.Detail).HasColumnType("jsonb");
        b.HasOne(x => x.Actor).WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => new { x.TargetType, x.TargetId, x.At }).HasDatabaseName("ix_audit_logs_target_at");
        b.HasIndex(x => new { x.ActorId, x.At }).HasDatabaseName("ix_audit_logs_actor_at");
        b.HasIndex(x => x.At).HasDatabaseName("ix_audit_logs_at");
    }
}

internal sealed class UploadedFileConfiguration : IEntityTypeConfiguration<UploadedFile>
{
    public void Configure(EntityTypeBuilder<UploadedFile> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.FileName).HasMaxLength(100).IsRequired();
        b.Property(x => x.ContentType).HasMaxLength(100).IsRequired();
        b.Property(x => x.Network).HasMaxLength(64);
        // Sahip silinirse dosya kaydı kalır (OwnerId NULL); bakım işi fiziksel dosyayı ve kaydı temizler.
        b.HasOne(x => x.Owner).WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => x.FileName).IsUnique().HasDatabaseName("ux_uploaded_files_file_name");
        b.HasIndex(x => new { x.OwnerId, x.CreatedAt }).HasDatabaseName("ix_uploaded_files_owner_created");
        b.HasIndex(x => x.CreatedAt).HasFilter("attached_at IS NULL").HasDatabaseName("ix_uploaded_files_unattached");
        b.HasIndex(x => new { x.Network, x.CreatedAt }).HasDatabaseName("ix_uploaded_files_network_created");
    }
}

internal sealed class SmsSendLogConfiguration : IEntityTypeConfiguration<SmsSendLog>
{
    public void Configure(EntityTypeBuilder<SmsSendLog> b)
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.PhoneHash).HasMaxLength(64).IsRequired();
        b.Property(x => x.Network).HasMaxLength(64).IsRequired();
        b.Property(x => x.Reason).HasMaxLength(200);
        b.Property(x => x.ProviderMessageId).HasMaxLength(100);
        // IUsageLimiter sayımları: telefon+zaman, ağ+zaman, genel zaman.
        b.HasIndex(x => new { x.PhoneHash, x.CreatedAt }).HasDatabaseName("ix_sms_send_logs_phone_created");
        b.HasIndex(x => new { x.Network, x.CreatedAt }).HasDatabaseName("ix_sms_send_logs_network_created");
        b.HasIndex(x => x.CreatedAt).HasDatabaseName("ix_sms_send_logs_created");
    }
}

internal sealed class UsageCounterConfiguration : IEntityTypeConfiguration<UsageCounter>
{
    public void Configure(EntityTypeBuilder<UsageCounter> b)
    {
        b.HasKey(x => new { x.Bucket, x.Subject, x.WindowStart });
        b.Property(x => x.Bucket).HasMaxLength(64);
        b.Property(x => x.Subject).HasMaxLength(128);
        b.HasIndex(x => x.ExpiresAt).HasDatabaseName("ix_usage_counters_expires");
    }
}

internal sealed class AbuseBlockConfiguration : IEntityTypeConfiguration<AbuseBlock>
{
    public void Configure(EntityTypeBuilder<AbuseBlock> b)
    {
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(160);
        b.Property(x => x.Reason).HasMaxLength(64).IsRequired();
        b.HasIndex(x => x.BlockedUntil).HasDatabaseName("ix_abuse_blocks_blocked_until");
    }
}
