using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineOverrides : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "calculated_amount",
            schema: "budget",
            table: "line_planned_amounts",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: false,
            defaultValue: 0m);

        // No month was overridden before now, so what each month plans is what was calculated
        migrationBuilder.Sql("UPDATE budget.line_planned_amounts SET calculated_amount = amount;");

        migrationBuilder.CreateTable(
            name: "line_overrides",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_overrides", x => new { x.line_id, x.month });
                table.ForeignKey(
                    name: "fk_line_overrides_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "line_overrides",
            schema: "budget");

        migrationBuilder.DropColumn(
            name: "calculated_amount",
            schema: "budget",
            table: "line_planned_amounts");
    }
}
