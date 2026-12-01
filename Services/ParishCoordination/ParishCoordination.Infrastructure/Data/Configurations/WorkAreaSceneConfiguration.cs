using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ParishCoordination.Domain.Entities;

namespace ParishCoordination.Infrastructure.Data.Configurations;

/// <summary>02/12/2026 (3D phase B): bản scene hiện tại của khu vực (một dòng/khu vực, `scene_json` là jsonb).</summary>
public sealed class WorkAreaSceneConfiguration : IEntityTypeConfiguration<WorkAreaScene>
{
    public void Configure(EntityTypeBuilder<WorkAreaScene> builder)
    {
        builder.ToTable("work_area_scene");
        builder.HasKey(scene => scene.WorkAreaId);

        builder.Property(scene => scene.WorkAreaId).HasColumnName("work_area_id").ValueGeneratedNever();
        builder.Property(scene => scene.SchemaVersion).HasColumnName("schema_version").IsRequired();
        builder.Property(scene => scene.SceneJson).HasColumnName("scene_json").HasColumnType("jsonb").IsRequired();
        builder.Property(scene => scene.ContentHash).HasColumnName("content_hash").HasMaxLength(64).IsRequired();
        builder.Property(scene => scene.Revision).HasColumnName("revision").HasDefaultValue(1).IsConcurrencyToken().IsRequired();
        builder.Property(scene => scene.UpdatedByUserId).HasColumnName("updated_by_user_id").IsRequired();
        builder.Property(scene => scene.UpdatedAt).HasColumnName("updated_at")
            .HasColumnType("timestamp with time zone").IsRequired();

        builder.HasOne<WorkArea>().WithMany()
            .HasForeignKey(scene => scene.WorkAreaId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_work_area_scene_work_area");
    }
}

/// <summary>02/12/2026 (3D phase B): ảnh chụp bất biến mỗi lần Lưu (tối đa một dòng/version_no trong khu vực).</summary>
public sealed class SceneVersionConfiguration : IEntityTypeConfiguration<SceneVersion>
{
    public void Configure(EntityTypeBuilder<SceneVersion> builder)
    {
        builder.ToTable("scene_version");
        builder.HasKey(version => version.Id);

        builder.Property(version => version.Id).HasColumnName("scene_version_id").ValueGeneratedNever();
        builder.Property(version => version.WorkAreaId).HasColumnName("work_area_id").IsRequired();
        builder.Property(version => version.VersionNo).HasColumnName("version_no").IsRequired();
        builder.Property(version => version.SchemaVersion).HasColumnName("schema_version").IsRequired();
        builder.Property(version => version.SceneJson).HasColumnName("scene_json").HasColumnType("jsonb").IsRequired();
        builder.Property(version => version.ContentHash).HasColumnName("content_hash").HasMaxLength(64).IsRequired();
        builder.Property(version => version.Note).HasColumnName("note").HasMaxLength(500);
        builder.Property(version => version.CreatedByUserId).HasColumnName("created_by_user_id").IsRequired();
        builder.Property(version => version.CreatedAt).HasColumnName("created_at")
            .HasColumnType("timestamp with time zone").IsRequired();

        builder.HasOne<WorkArea>().WithMany()
            .HasForeignKey(version => version.WorkAreaId)
            .OnDelete(DeleteBehavior.Cascade)
            .HasConstraintName("fk_scene_version_work_area");

        builder.HasIndex(version => new { version.WorkAreaId, version.VersionNo })
            .IsUnique()
            .HasDatabaseName("ux_scene_version_work_area_version_no");
    }
}
