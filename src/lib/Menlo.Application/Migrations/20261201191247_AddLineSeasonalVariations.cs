using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineSeasonalVariations : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "line_seasonal_variations",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                months = table.Column<int[]>(type: "integer[]", nullable: false),
                applies_from_month = table.Column<int>(type: "integer", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                line_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_seasonal_variations", x => x.id);
                table.CheckConstraint("ck_line_seasonal_variations_has_months", "cardinality(months) > 0");
                table.CheckConstraint("ck_line_seasonal_variations_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)");
                table.ForeignKey(
                    name: "fk_line_seasonal_variations_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_line_seasonal_variations_line_id",
            schema: "budget",
            table: "line_seasonal_variations",
            column: "line_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "line_seasonal_variations",
            schema: "budget");
    }
}
