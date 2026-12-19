using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Resource.Domain.Catalog;
using Resource.Domain.Inventory;

namespace Resource.Infrastructure.Data.Configurations;

/// <summary><c>stocktake</c> (F-RES-22): one physical count of a work area or the parish warehouse in a season.</summary>
public sealed class StocktakeConfiguration : IEntityTypeConfiguration<Stocktake>
{
    public void Configure(EntityTypeBuilder<Stocktake> builder)
    {
        builder.ToTable("stocktake");
        builder.HasKey(stocktake => stocktake.StocktakeId);
        builder.Property(stocktake => stocktake.StocktakeId).HasColumnName("stocktake_id").ValueGeneratedNever();
        builder.Property(stocktake => stocktake.ParishId).HasColumnName("parish_id").IsRequired();
        builder.Property(stocktake => stocktake.SeasonId).HasColumnName("season_id").IsRequired();
        builder.Property(stocktake => stocktake.WorkAreaId).HasColumnName("work_area_id");
        builder.Property(stocktake => stocktake.Location).HasColumnName("stocktake_location")
            .HasConversion(EnumText.Converter<StocktakeLocation>()).HasMaxLength(30).IsRequired();
        builder.Property(stocktake => stocktake.Status).HasColumnName("stocktake_status")
            .HasConversion(EnumText.Converter<StocktakeStatus>()).HasMaxLength(20).IsRequired();
        builder.Property(stocktake => stocktake.CountedByUserId).HasColumnName("counted_by_user_id").IsRequired();
        builder.Property(stocktake => stocktake.CreatedAt).HasColumnName("created_at")
            .HasColumnType("timestamp with time zone").IsRequired();
        builder.Property(stocktake => stocktake.SubmittedAt).HasColumnName("submitted_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(stocktake => stocktake.ApprovedByUserId).HasColumnName("approved_by_user_id");
        builder.Property(stocktake => stocktake.ApprovedAt).HasColumnName("approved_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(stocktake => stocktake.RejectedByUserId).HasColumnName("rejected_by_user_id");
        builder.Property(stocktake => stocktake.RejectedAt).HasColumnName("rejected_at")
            .HasColumnType("timestamp with time zone");
        builder.Property(stocktake => stocktake.RejectionReason).HasColumnName("rejection_reason")
            .HasMaxLength(Stocktake.MaxReasonLength);
        builder.Property(stocktake => stocktake.SelfApprovalReason).HasColumnName("self_approval_reason")
            .HasMaxLength(Stocktake.MaxReasonLength);
        builder.Property(stocktake => stocktake.Note).HasColumnName("note").HasMaxLength(Stocktake.MaxNoteLength);
        builder.Property(stocktake => stocktake.Version).IsRowVersion();

        builder.HasIndex(stocktake => new { stocktake.ParishId, stocktake.SeasonId, stocktake.WorkAreaId },
            "ix_stocktake_parish_season_area");
        builder.HasIndex(stocktake => new { stocktake.SeasonId, stocktake.Status }, "ix_stocktake_season_status");
        builder.HasMany(stocktake => stocktake.Items).WithOne().HasForeignKey(item => item.StocktakeId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(stocktake => stocktake.Items).HasField("_items").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

/// <summary><c>stocktake_item</c> (F-RES-22): frozen system quantity plus the counted quantities of one material.</summary>
public sealed class StocktakeItemConfiguration : IEntityTypeConfiguration<StocktakeItem>
{
    public void Configure(EntityTypeBuilder<StocktakeItem> builder)
    {
        builder.ToTable("stocktake_item", table => table.HasCheckConstraint(
            "stocktake_item_nonnegative_counts",
            "\"counted_damaged\" >= 0 AND \"counted_lost\" >= 0 AND (\"counted_usable\" IS NULL OR \"counted_usable\" >= 0)"));
        builder.HasKey(item => item.StocktakeItemId);
        builder.Property(item => item.StocktakeItemId).HasColumnName("stocktake_item_id").ValueGeneratedNever();
        builder.Property(item => item.StocktakeId).HasColumnName("stocktake_id").IsRequired();
        builder.Property(item => item.MaterialId).HasColumnName("material_id").IsRequired();
        builder.Property(item => item.SystemQuantity).HasColumnName("system_quantity").HasPrecision(12, 2).IsRequired();
        builder.Property(item => item.CountedUsable).HasColumnName("counted_usable").HasPrecision(12, 2);
        builder.Property(item => item.CountedDamaged).HasColumnName("counted_damaged").HasPrecision(12, 2).IsRequired();
        builder.Property(item => item.CountedLost).HasColumnName("counted_lost").HasPrecision(12, 2).IsRequired();
        builder.Property(item => item.VarianceReason).HasColumnName("variance_reason").HasMaxLength(StocktakeItem.MaxReasonLength);

        builder.HasIndex(item => new { item.StocktakeId, item.MaterialId }).IsUnique()
            .HasDatabaseName("ux_stocktake_item_material");
        builder.HasOne<Material>().WithMany().HasForeignKey(item => item.MaterialId).OnDelete(DeleteBehavior.Restrict);
    }
}
