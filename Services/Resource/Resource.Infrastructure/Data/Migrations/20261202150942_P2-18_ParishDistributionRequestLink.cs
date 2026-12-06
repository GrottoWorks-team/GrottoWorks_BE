using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class P218_ParishDistributionRequestLink : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "distribution_kind",
                table: "parish_distribution",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "INITIAL");

            migrationBuilder.AddColumn<Guid>(
                name: "purchase_request_id",
                table: "parish_distribution",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_parish_distribution_request",
                table: "parish_distribution",
                column: "purchase_request_id");

            migrationBuilder.AddForeignKey(
                name: "FK_parish_distribution_purchase_request_purchase_request_id",
                table: "parish_distribution",
                column: "purchase_request_id",
                principalTable: "purchase_request",
                principalColumn: "purchase_request_id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_parish_distribution_purchase_request_purchase_request_id",
                table: "parish_distribution");

            migrationBuilder.DropIndex(
                name: "ix_parish_distribution_request",
                table: "parish_distribution");

            migrationBuilder.DropColumn(
                name: "distribution_kind",
                table: "parish_distribution");

            migrationBuilder.DropColumn(
                name: "purchase_request_id",
                table: "parish_distribution");
        }
    }
}
