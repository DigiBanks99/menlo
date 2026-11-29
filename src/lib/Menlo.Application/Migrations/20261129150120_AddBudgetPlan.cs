using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddBudgetPlan : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "is_set_up",
            schema: "budget",
            table: "categories",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "line_changes",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_changes", x => new { x.line_id, x.month });
                table.ForeignKey(
                    name: "fk_line_changes_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "line_planned_amounts",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_planned_amounts", x => new { x.line_id, x.month });
                table.ForeignKey(
                    name: "fk_line_planned_amounts_lines_line_id",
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
            name: "line_changes",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_planned_amounts",
            schema: "budget");

        migrationBuilder.DropColumn(
            name: "is_set_up",
            schema: "budget",
            table: "categories");
    }
}
