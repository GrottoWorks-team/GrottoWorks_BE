using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TaskExecution.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class P216_SupportSourceApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "source_approved_at",
                table: "support_response_material",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "source_approved_by_user_id",
                table: "support_response_material",
                type: "uuid",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "source_approved_at",
                table: "support_response_material");

            migrationBuilder.DropColumn(
                name: "source_approved_by_user_id",
                table: "support_response_material");
        }
    }
}
