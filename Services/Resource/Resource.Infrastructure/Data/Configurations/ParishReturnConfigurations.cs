using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;

namespace Resource.Infrastructure.Data.Configurations;

/// <summary><c>parish_return</c> (F-RES-23): unused stock of a work area sent back to the parish warehouse.</summary>
public sealed class ParishReturnConfiguration : IEntityTypeConfiguration<ParishReturn>
{
    public void Configure(EntityTypeBuilder<ParishReturn> builder)
    {
        builder.ToTable("parish_return");
        builder.HasKey(parishReturn => parishReturn.ParishReturnId);
        builder.Property(parishReturn => parishReturn.ParishReturnId).HasColumnName("parish_return_id").ValueGeneratedNever();
        builder.Property(parishReturn => parishReturn.CommunityId).HasColumnName("community_id");
        builder.Property(parishReturn => parishReturn.ParishId).HasColumnName("parish_id").IsRequired();
        builder.Property(parishReturn => parishReturn.SeasonId).HasColumnName("season_id").IsRequired();
        builder.Property(parishReturn => parishReturn.SourceWorkAreaId).HasColumnName("source_work_area_id").IsRequired();
        builder.Property(parishReturn => parishReturn.Status).HasColumnName("return_status")
            .HasConversion(EnumText.Converter<ParishReturnStatus>()).HasMaxLength(20).IsRequired();
        builder.Property(parishReturn => parishReturn.IssuedByUserId).HasColumnName("issued_by_user_id").IsRequired();
        builder.Property(parishReturn => parishReturn.IssuedAt).HasColumnName("issued_at")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(parishReturn => parishReturn.ReceivedConfirmedByUserId).HasColumnName("received_confirmed_by_user_id");
        builder.Property(parishReturn => parishReturn.ReceivedConfirmedAt).HasColumnName("received_confirmed_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(parishReturn => parishReturn.Note).HasColumnName("return_note").HasMaxLength(ParishReturn.MaxNoteLength);
        builder.Property(parishReturn => parishReturn.CancelReason).HasColumnName("cancel_reason").HasMaxLength(ParishReturn.MaxReasonLength);
        builder.Property(parishReturn => parishReturn.Version).IsRowVersion();

        builder.HasIndex(parishReturn => new { parishReturn.ParishId, parishReturn.SeasonId, parishReturn.SourceWorkAreaId },
            "ix_parish_return_parish_season_area");
        builder.HasMany(parishReturn => parishReturn.Items).WithOne().HasForeignKey(item => item.ParishReturnId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(parishReturn => parishReturn.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary><c>parish_return_item</c> (F-RES-23).</summary>
public sealed class ParishReturnItemConfiguration : IEntityTypeConfiguration<ParishReturnItem>
{
    public void Configure(EntityTypeBuilder<ParishReturnItem> builder)
    {
        builder.ToTable("parish_return_item", table => table.HasCheckConstraint(
            "parish_return_item_valid_quantities",
            "\"returned_quantity\" > 0 AND (\"received_usable_quantity\" IS NULL OR \"received_usable_quantity\" >= 0) AND " +
            "(\"received_unusable_quantity\" IS NULL OR \"received_unusable_quantity\" >= 0)"));
        builder.HasKey(item => item.ParishReturnItemId);
        builder.Property(item => item.ParishReturnItemId).HasColumnName("parish_return_item_id").ValueGeneratedNever();
        builder.Property(item => item.ParishReturnId).HasColumnName("parish_return_id").IsRequired();
        builder.Property(item => item.MaterialId).HasColumnName("material_id").IsRequired();
        builder.Property(item => item.ReturnedQuantity).HasColumnName("returned_quantity").HasPrecision(12, 2).IsRequired();
        builder.Property(item => item.ReceivedUsableQuantity).HasColumnName("received_usable_quantity").HasPrecision(12, 2);
        builder.Property(item => item.ReceivedUnusableQuantity).HasColumnName("received_unusable_quantity").HasPrecision(12, 2);

        builder.HasIndex(item => new { item.ParishReturnId, item.MaterialId }).IsUnique()
            .HasDatabaseName("ux_parish_return_item_material");
        builder.HasOne<Material>().WithMany().HasForeignKey(item => item.MaterialId).OnDelete(DeleteBehavior.Restrict);
    }
}
