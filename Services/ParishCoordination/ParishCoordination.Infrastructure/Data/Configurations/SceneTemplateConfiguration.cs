using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Infrastructure.Data.Configurations;

/// <summary>
/// 03/12/2026: template công trình dùng chung (`scene_template`) — scene JSON nhiều lớp do trưởng khu
/// chia sẻ. Không có khoá ngoại tới khu vực/giáo xứ: template là bản sao độc lập, xoá khu vực nguồn
/// không được làm mất template đã chia sẻ.
/// </summary>
public sealed class SceneTemplateConfiguration : IEntityTypeConfiguration<SceneTemplate>
{
    public void Configure(EntityTypeBuilder<SceneTemplate> builder)
    {
        builder.ToTable("scene_template");
        builder.HasKey(template => template.Id);

        builder.Property(template => template.Id).HasColumnName("scene_template_id").ValueGeneratedNever();
        builder.Property(template => template.Name).HasColumnName("name").HasMaxLength(SceneTemplate.MaxNameLength).IsRequired();
        builder.Property(template => template.Description).HasColumnName("description")
            .HasMaxLength(SceneTemplate.MaxDescriptionLength);
        builder.Property(template => template.SchemaVersion).HasColumnName("schema_version").IsRequired();
        builder.Property(template => template.SceneJson).HasColumnName("scene_json").HasColumnType("jsonb").IsRequired();
        builder.Property(template => template.ContentHash).HasColumnName("content_hash").HasMaxLength(64).IsRequired();
        builder.Property(template => template.LayerCount).HasColumnName("layer_count").IsRequired();
        builder.Property(template => template.ItemCount).HasColumnName("item_count").IsRequired();
        builder.Property(template => template.Status).HasColumnName("status")
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired();
        builder.Property(template => template.SourceWorkAreaId).HasColumnName("source_work_area_id");
        builder.Property(template => template.SourceParishId).HasColumnName("source_parish_id");
        builder.Property(template => template.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(template => template.CreatedAt).HasColumnName("created_at")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(template => template.PublishedAt).HasColumnName("published_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(template => template.UpdatedAt).HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone");

        builder.HasIndex(template => template.ContentHash)
            .IsUnique()
            .HasDatabaseName("ux_scene_template_content_hash");
        builder.HasIndex(template => new { template.Status, template.PublishedAt })
            .HasDatabaseName("ix_scene_template_status_published_at");
        builder.HasIndex(template => template.CreatedByUserId)
            .HasDatabaseName("ix_scene_template_created_by");
    }
}
