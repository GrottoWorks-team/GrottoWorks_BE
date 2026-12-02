using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class P220_SelfPurchaseApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "approved_by_user_id",
                table: "self_purchase_receipt",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "decided_at",
                table: "self_purchase_receipt",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "decision_note",
                table: "self_purchase_receipt",
                type: "character varying(300)",
                maxLength: 300,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "payee_user_id",
                table: "self_purchase_receipt",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "receipt_status",
                table: "self_purchase_receipt",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "APPROVED");

            migrationBuilder.CreateIndex(
                name: "ix_self_purchase_approval_queue",
                table: "self_purchase_receipt",
                columns: new[] { "parish_id", "receipt_status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_self_purchase_approval_queue",
                table: "self_purchase_receipt");

            migrationBuilder.DropColumn(
                name: "approved_by_user_id",
                table: "self_purchase_receipt");

            migrationBuilder.DropColumn(
                name: "decided_at",
                table: "self_purchase_receipt");

            migrationBuilder.DropColumn(
                name: "decision_note",
                table: "self_purchase_receipt");

            migrationBuilder.DropColumn(
                name: "payee_user_id",
                table: "self_purchase_receipt");

            migrationBuilder.DropColumn(
                name: "receipt_status",
                table: "self_purchase_receipt");
        }
    }
}
