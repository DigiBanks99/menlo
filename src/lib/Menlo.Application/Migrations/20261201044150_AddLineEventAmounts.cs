using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineEventAmounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "line_event_amounts",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_event_amounts", x => new { x.line_id, x.month });
                table.ForeignKey(
                    name: "fk_line_event_amounts_lines_line_id",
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
            name: "line_event_amounts",
            schema: "budget");
    }
}
