using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineTaxRate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "tax_rate",
            schema: "budget",
            table: "lines",
            type: "numeric(9,4)",
            precision: 9,
            scale: 4,
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_tax_rate_range",
            schema: "budget",
            table: "lines",
            sql: "tax_rate IS NULL OR (tax_rate >= 0 AND tax_rate <= 100)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_tax_rate_range",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "tax_rate",
            schema: "budget",
            table: "lines");
    }
}
