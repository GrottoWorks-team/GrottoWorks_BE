using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Resource.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class P221_DonationSupportRequest : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "support_request_id",
                table: "donation",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_donation_support_request",
                table: "donation",
                column: "support_request_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_donation_support_request",
                table: "donation");

            migrationBuilder.DropColumn(
                name: "support_request_id",
                table: "donation");
        }
    }
}
