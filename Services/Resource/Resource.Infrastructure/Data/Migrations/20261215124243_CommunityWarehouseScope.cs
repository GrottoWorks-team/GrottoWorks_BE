using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class CommunityWarehouseScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ux_parish_material_transaction_opening_stock",
                table: "parish_material_transaction");

            migrationBuilder.DropIndex(
                name: "ux_parish_material_transaction_reference",
                table: "parish_material_transaction");

            migrationBuilder.AddColumn<Guid>(
                name: "community_id",
                table: "parish_return",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "community_id",
                table: "parish_material_transaction",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "community_id",
                table: "parish_distribution",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ux_community_opening_stock",
                table: "parish_material_transaction",
                columns: new[] { "community_id", "parish_id", "season_id", "material_id" },
                unique: true,
                filter: "transaction_type = 'OPENING_STOCK' AND community_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_community_transaction_reference",
                table: "parish_material_transaction",
                columns: new[] { "community_id", "reference_type", "reference_id", "transaction_type" },
                unique: true,
                filter: "community_id IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "ux_parish_material_transaction_opening_stock",
                table: "parish_material_transaction",
                columns: new[] { "parish_id", "season_id", "material_id" },
                unique: true,
                filter: "\"transaction_type\" = 'OPENING_STOCK' AND community_id IS NULL");

            migrationBuilder.CreateIndex(
                name: "ux_parish_material_transaction_reference",
                table: "parish_material_transaction",
                columns: new[] { "reference_type", "reference_id", "transaction_type" },
                unique: true,
                filter: "community_id IS NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                DO $$ BEGIN
                    IF EXISTS (SELECT 1 FROM parish_material_transaction WHERE community_id IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM parish_distribution WHERE community_id IS NOT NULL)
                       OR EXISTS (SELECT 1 FROM parish_return WHERE community_id IS NOT NULL) THEN
                        RAISE EXCEPTION 'Community warehouse data must be reconciled before removing warehouse scope';
                    END IF;
                END $$;
                """);

            migrationBuilder.DropIndex(
                name: "ux_community_opening_stock",
                table: "parish_material_transaction");

            migrationBuilder.DropIndex(
                name: "ux_community_transaction_reference",
                table: "parish_material_transaction");

            migrationBuilder.DropIndex(
                name: "ux_parish_material_transaction_opening_stock",
                table: "parish_material_transaction");

            migrationBuilder.DropIndex(
                name: "ux_parish_material_transaction_reference",
                table: "parish_material_transaction");

            migrationBuilder.DropColumn(
                name: "community_id",
                table: "parish_return");

            migrationBuilder.DropColumn(
                name: "community_id",
                table: "parish_material_transaction");

            migrationBuilder.DropColumn(
                name: "community_id",
                table: "parish_distribution");

            migrationBuilder.CreateIndex(
                name: "ux_parish_material_transaction_opening_stock",
                table: "parish_material_transaction",
                columns: new[] { "parish_id", "season_id", "material_id" },
                unique: true,
                filter: "\"transaction_type\" = 'OPENING_STOCK'");

            migrationBuilder.CreateIndex(
                name: "ux_parish_material_transaction_reference",
                table: "parish_material_transaction",
                columns: new[] { "reference_type", "reference_id", "transaction_type" },
                unique: true);
        }
    }
}
