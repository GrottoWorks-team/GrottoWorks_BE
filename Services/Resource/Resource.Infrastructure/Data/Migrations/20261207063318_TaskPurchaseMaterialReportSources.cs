using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class TaskPurchaseMaterialReportSources : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "material_allocation_item_id",
                table: "task_material_report_item",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<Guid>(
                name: "self_purchase_item_id",
                table: "task_material_report_item",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_task_material_report_item_self_purchase_item_id",
                table: "task_material_report_item",
                column: "self_purchase_item_id");

            migrationBuilder.CreateIndex(
                name: "ux_task_material_report_item_report_self_purchase_item",
                table: "task_material_report_item",
                columns: new[] { "task_material_report_id", "self_purchase_item_id" },
                unique: true);

            migrationBuilder.AddCheckConstraint(
                name: "task_material_report_item_one_source",
                table: "task_material_report_item",
                sql: "(\"material_allocation_item_id\" IS NOT NULL AND \"self_purchase_item_id\" IS NULL) OR (\"material_allocation_item_id\" IS NULL AND \"self_purchase_item_id\" IS NOT NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_task_material_report_item_self_purchase_item_self_purchase_~",
                table: "task_material_report_item",
                column: "self_purchase_item_id",
                principalTable: "self_purchase_item",
                principalColumn: "self_purchase_item_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_task_material_report_item_self_purchase_item_self_purchase_~",
                table: "task_material_report_item");

            migrationBuilder.DropIndex(
                name: "IX_task_material_report_item_self_purchase_item_id",
                table: "task_material_report_item");

            migrationBuilder.DropIndex(
                name: "ux_task_material_report_item_report_self_purchase_item",
                table: "task_material_report_item");

            migrationBuilder.DropCheckConstraint(
                name: "task_material_report_item_one_source",
                table: "task_material_report_item");

            migrationBuilder.DropColumn(
                name: "self_purchase_item_id",
                table: "task_material_report_item");

            migrationBuilder.AlterColumn<Guid>(
                name: "material_allocation_item_id",
                table: "task_material_report_item",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
