using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class FRES22_Stocktake : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "parish_material_transaction_quantity_sign",
                table: "parish_material_transaction");

            migrationBuilder.DropCheckConstraint(
                name: "material_transaction_quantity_sign",
                table: "material_transaction");

            migrationBuilder.CreateTable(
                name: "stocktake",
                columns: table => new
                {
                    stocktake_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parish_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_id = table.Column<Guid>(type: "uuid", nullable: false),
                    work_area_id = table.Column<Guid>(type: "uuid", nullable: true),
                    stocktake_location = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    stocktake_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    counted_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    submitted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    approved_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    approved_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejected_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    rejected_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    rejection_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stocktake", x => x.stocktake_id);
                });

            migrationBuilder.CreateTable(
                name: "stocktake_item",
                columns: table => new
                {
                    stocktake_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    stocktake_id = table.Column<Guid>(type: "uuid", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: false),
                    system_quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    counted_usable = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    counted_damaged = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    counted_lost = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    variance_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_stocktake_item", x => x.stocktake_item_id);
                    table.CheckConstraint("stocktake_item_nonnegative_counts", "\"counted_damaged\" >= 0 AND \"counted_lost\" >= 0 AND (\"counted_usable\" IS NULL OR \"counted_usable\" >= 0)");
                    table.ForeignKey(
                        name: "FK_stocktake_item_material_material_id",
                        column: x => x.material_id,
                        principalTable: "material",
                        principalColumn: "material_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_stocktake_item_stocktake_stocktake_id",
                        column: x => x.stocktake_id,
                        principalTable: "stocktake",
                        principalColumn: "stocktake_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.AddCheckConstraint(
                name: "parish_material_transaction_quantity_sign",
                table: "parish_material_transaction",
                sql: "(\"transaction_type\" IN ('OPENING_STOCK','PURCHASE_DELIVERY','DONATION_RECEIPT','DISTRIBUTION_RETURN','ADJUSTMENT_SURPLUS') AND \"transaction_quantity\" > 0) OR (\"transaction_type\" IN ('DISTRIBUTION_OUT','ADJUSTMENT_DAMAGED','ADJUSTMENT_LOST','ADJUSTMENT_DISPOSED') AND \"transaction_quantity\" < 0)");

            migrationBuilder.AddCheckConstraint(
                name: "material_transaction_quantity_sign",
                table: "material_transaction",
                sql: "(\"transaction_type\" IN ('OPENING_STOCK','PURCHASE_DELIVERY','DONATION_RECEIPT','TASK_RETURN','TRANSFER_IN','ADJUSTMENT_SURPLUS') AND \"transaction_quantity\" > 0) OR (\"transaction_type\" IN ('TRANSFER_OUT','ADJUSTMENT_DAMAGED','ADJUSTMENT_LOST','ADJUSTMENT_DISPOSED') AND \"transaction_quantity\" < 0)");

            migrationBuilder.CreateIndex(
                name: "ix_stocktake_parish_season_area",
                table: "stocktake",
                columns: new[] { "parish_id", "season_id", "work_area_id" });

            migrationBuilder.CreateIndex(
                name: "ix_stocktake_season_status",
                table: "stocktake",
                columns: new[] { "season_id", "stocktake_status" });

            migrationBuilder.CreateIndex(
                name: "IX_stocktake_item_material_id",
                table: "stocktake_item",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ux_stocktake_item_material",
                table: "stocktake_item",
                columns: new[] { "stocktake_id", "material_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "stocktake_item");

            migrationBuilder.DropTable(
                name: "stocktake");

            migrationBuilder.DropCheckConstraint(
                name: "parish_material_transaction_quantity_sign",
                table: "parish_material_transaction");

            migrationBuilder.DropCheckConstraint(
                name: "material_transaction_quantity_sign",
                table: "material_transaction");

            migrationBuilder.AddCheckConstraint(
                name: "parish_material_transaction_quantity_sign",
                table: "parish_material_transaction",
                sql: "(\"transaction_type\" IN ('OPENING_STOCK','PURCHASE_DELIVERY','DONATION_RECEIPT','DISTRIBUTION_RETURN') AND \"transaction_quantity\" > 0) OR (\"transaction_type\" IN ('DISTRIBUTION_OUT','ADJUSTMENT_DAMAGED','ADJUSTMENT_LOST','ADJUSTMENT_DISPOSED') AND \"transaction_quantity\" < 0)");

            migrationBuilder.AddCheckConstraint(
                name: "material_transaction_quantity_sign",
                table: "material_transaction",
                sql: "(\"transaction_type\" IN ('OPENING_STOCK','PURCHASE_DELIVERY','DONATION_RECEIPT','TASK_RETURN','TRANSFER_IN') AND \"transaction_quantity\" > 0) OR (\"transaction_type\" IN ('TRANSFER_OUT','ADJUSTMENT_DAMAGED','ADJUSTMENT_LOST','ADJUSTMENT_DISPOSED') AND \"transaction_quantity\" < 0)");
        }
    }
}
