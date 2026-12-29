using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace Reporting.Infrastructure.Data.Migrations;

[DbContext(typeof(ReportingDbContext))]
[Migration("20261229020000_MaterialBalanceClock")]
public sealed class MaterialBalanceClock : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder) =>
        migrationBuilder.AddColumn<DateTimeOffset>("balance_updated_at", "rm_material_line", type: "timestamp with time zone", nullable: true);

    protected override void Down(MigrationBuilder migrationBuilder) =>
        migrationBuilder.DropColumn("balance_updated_at", "rm_material_line");
}
