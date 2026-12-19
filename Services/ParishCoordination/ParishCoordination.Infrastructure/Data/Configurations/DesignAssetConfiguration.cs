using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Infrastructure.Data.Configurations;

/// <summary>02/12/2026 (3D giai đoạn C): catalog mẫu model 3D dùng chung, mã ổn định + trạng thái.</summary>
public sealed class DesignAssetConfiguration : IEntityTypeConfiguration<DesignAsset>
{
    public void Configure(EntityTypeBuilder<DesignAsset> builder)
    {
        builder.ToTable("design_asset", table =>
        {
            table.HasCheckConstraint("ck_design_asset_dimensions", "real_width_m > 0 AND real_height_m > 0 AND real_depth_m > 0");
        });
        builder.HasKey(asset => asset.Id);

        builder.Property(asset => asset.Id).HasColumnName("design_asset_id").ValueGeneratedNever();
        builder.Property(asset => asset.Code).HasColumnName("asset_code").HasMaxLength(50).IsRequired();
        builder.Property(asset => asset.Name).HasColumnName("asset_name").HasMaxLength(120).IsRequired();
        builder.Property(asset => asset.Category).HasColumnName("asset_category").HasMaxLength(60).IsRequired();
        builder.Property(asset => asset.GlbFileId).HasColumnName("glb_file_id").IsRequired();
        builder.Property(asset => asset.ThumbnailFileId).HasColumnName("thumbnail_file_id");
        builder.Property(asset => asset.RealWidthM).HasColumnName("real_width_m").HasColumnType("numeric(8,3)").IsRequired();
        builder.Property(asset => asset.RealHeightM).HasColumnName("real_height_m").HasColumnType("numeric(8,3)").IsRequired();
        builder.Property(asset => asset.RealDepthM).HasColumnName("real_depth_m").HasColumnType("numeric(8,3)").IsRequired();
        // `Anchor` là hằng số tính toán (chỉ hỗ trợ BASE_CENTER) — không phải cột.
        builder.Ignore(asset => asset.Anchor);
        builder.Property(asset => asset.License).HasColumnName("license").HasMaxLength(120);
        builder.Property(asset => asset.SourceUrl).HasColumnName("source_url").HasMaxLength(400);
        builder.Property(asset => asset.Status).HasColumnName("asset_status")
            .HasConversion(
                status => status.ToString().ToUpperInvariant(),
                value => Enum.Parse<DesignAssetStatus>(value, true))
            .HasMaxLength(30).IsRequired();
        builder.Property(asset => asset.Version).HasColumnName("version").HasDefaultValue(1).IsConcurrencyToken();
        builder.Property(asset => asset.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(asset => asset.CreatedAt).HasColumnName("created_at")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(asset => asset.UpdatedAt).HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone");

        builder.HasIndex(asset => asset.Code).IsUnique().HasDatabaseName("ux_design_asset_code");
        builder.HasIndex(asset => asset.Status).HasDatabaseName("ix_design_asset_status");
    }
}
