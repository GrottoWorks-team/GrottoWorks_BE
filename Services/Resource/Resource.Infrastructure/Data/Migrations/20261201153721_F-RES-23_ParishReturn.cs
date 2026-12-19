using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class FRES23_ParishReturn : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "parish_return",
                columns: table => new
                {
                    parish_return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parish_id = table.Column<Guid>(type: "uuid", nullable: false),
                    season_id = table.Column<Guid>(type: "uuid", nullable: false),
                    source_work_area_id = table.Column<Guid>(type: "uuid", nullable: false),
                    return_status = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    issued_by_user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issued_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    received_confirmed_by_user_id = table.Column<Guid>(type: "uuid", nullable: true),
                    received_confirmed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    return_note = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    cancel_reason = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parish_return", x => x.parish_return_id);
                });

            migrationBuilder.CreateTable(
                name: "parish_return_item",
                columns: table => new
                {
                    parish_return_item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    parish_return_id = table.Column<Guid>(type: "uuid", nullable: false),
                    material_id = table.Column<Guid>(type: "uuid", nullable: false),
                    returned_quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: false),
                    received_usable_quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true),
                    received_unusable_quantity = table.Column<decimal>(type: "numeric(12,2)", precision: 12, scale: 2, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_parish_return_item", x => x.parish_return_item_id);
                    table.CheckConstraint("parish_return_item_valid_quantities", "\"returned_quantity\" > 0 AND (\"received_usable_quantity\" IS NULL OR \"received_usable_quantity\" >= 0) AND (\"received_unusable_quantity\" IS NULL OR \"received_unusable_quantity\" >= 0)");
                    table.ForeignKey(
                        name: "FK_parish_return_item_material_material_id",
                        column: x => x.material_id,
                        principalTable: "material",
                        principalColumn: "material_id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_parish_return_item_parish_return_parish_return_id",
                        column: x => x.parish_return_id,
                        principalTable: "parish_return",
                        principalColumn: "parish_return_id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_parish_return_parish_season_area",
                table: "parish_return",
                columns: new[] { "parish_id", "season_id", "source_work_area_id" });

            migrationBuilder.CreateIndex(
                name: "IX_parish_return_item_material_id",
                table: "parish_return_item",
                column: "material_id");

            migrationBuilder.CreateIndex(
                name: "ux_parish_return_item_material",
                table: "parish_return_item",
                columns: new[] { "parish_return_id", "material_id" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "parish_return_item");

            migrationBuilder.DropTable(
                name: "parish_return");
        }
    }
}
