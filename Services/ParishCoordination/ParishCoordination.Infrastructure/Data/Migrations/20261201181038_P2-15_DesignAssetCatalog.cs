using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ParishCoordination.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class P215_DesignAssetCatalog : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "design_asset",
                columns: table => new
                {
                    design_asset_id = table.Column<Guid>(type: "uuid", nullable: false),
                    asset_code = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    asset_name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    asset_category = table.Column<string>(type: "character varying(60)", maxLength: 60, nullable: false),
                    glb_file_id = table.Column<Guid>(type: "uuid", nullable: false),
                    thumbnail_file_id = table.Column<Guid>(type: "uuid", nullable: true),
                    real_width_m = table.Column<decimal>(type: "numeric(8,3)", nullable: false),
                    real_height_m = table.Column<decimal>(type: "numeric(8,3)", nullable: false),
                    real_depth_m = table.Column<decimal>(type: "numeric(8,3)", nullable: false),
                    license = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: true),
                    source_url = table.Column<string>(type: "character varying(400)", maxLength: 400, nullable: true),
                    asset_status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    version = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                    created_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_design_asset", x => x.design_asset_id);
                    table.CheckConstraint("ck_design_asset_dimensions", "real_width_m > 0 AND real_height_m > 0 AND real_depth_m > 0");
                });

            migrationBuilder.CreateIndex(
                name: "ix_design_asset_status",
                table: "design_asset",
                column: "asset_status");

            migrationBuilder.CreateIndex(
                name: "ux_design_asset_code",
                table: "design_asset",
                column: "asset_code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "design_asset");
        }
    }
}
