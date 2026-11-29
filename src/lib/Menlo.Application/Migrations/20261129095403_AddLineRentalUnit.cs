using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineRentalUnit : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "rental_unit_id",
            schema: "budget",
            table: "lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_lines_rental_unit_id",
            schema: "budget",
            table: "lines",
            column: "rental_unit_id");

        migrationBuilder.AddForeignKey(
            name: "fk_lines_rental_units_rental_unit_id",
            schema: "budget",
            table: "lines",
            column: "rental_unit_id",
            principalSchema: "budget",
            principalTable: "rental_units",
            principalColumn: "id",
            onDelete: ReferentialAction.Restrict);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_lines_rental_units_rental_unit_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropIndex(
            name: "ix_lines_rental_unit_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "rental_unit_id",
            schema: "budget",
            table: "lines");
    }
}
