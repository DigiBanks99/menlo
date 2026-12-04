using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineRentalShares : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "line_rental_shares",
            schema: "budget",
            columns: table => new
            {
                rental_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                from_month = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_rental_shares", x => new { x.line_id, x.rental_unit_id, x.from_month });
                table.CheckConstraint("ck_line_rental_shares_percent", "percent >= 0 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_rental_shares_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_rental_shares_rental_units_rental_unit_id",
                    column: x => x.rental_unit_id,
                    principalSchema: "budget",
                    principalTable: "rental_units",
                    principalColumn: "id");
            });

        migrationBuilder.CreateIndex(
            name: "ix_line_rental_shares_rental_unit_id",
            schema: "budget",
            table: "line_rental_shares",
            column: "rental_unit_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "line_rental_shares",
            schema: "budget");
    }
}
