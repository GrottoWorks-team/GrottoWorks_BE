using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NotificationAudit.Domain.Notifications;

namespace NotificationAudit.Infrastructure.Notifications;

/// <summary><c>device_token</c> (P2-6): one row per phone that asked for push; revoked rows are kept for the audit trail.</summary>
internal sealed class DeviceTokenConfiguration : IEntityTypeConfiguration<DeviceToken>
{
    public void Configure(EntityTypeBuilder<DeviceToken> builder)
    {
        builder.ToTable("device_token");
        builder.HasKey(row => row.DeviceTokenId);
        builder.Property(row => row.DeviceTokenId).HasColumnName("device_token_id");
        builder.Property(row => row.UserId).HasColumnName("user_id").IsRequired();
        builder.Property(row => row.Token).HasColumnName("push_token").HasMaxLength(DeviceToken.MaxTokenLength).IsRequired();
        builder.Property(row => row.Platform).HasColumnName("platform").HasMaxLength(DeviceToken.MaxPlatformLength).IsRequired();
        builder.Property(row => row.CreatedAt).HasColumnName("created_at").IsRequired();
        builder.Property(row => row.LastSeenAt).HasColumnName("last_seen_at").IsRequired();
        builder.Property(row => row.RevokedAt).HasColumnName("revoked_at");

        builder.HasIndex(row => row.Token).IsUnique().HasDatabaseName("ux_device_token_token");
        builder.HasIndex(row => new { row.UserId, row.RevokedAt }).HasDatabaseName("ix_device_token_user_active");
    }
}
