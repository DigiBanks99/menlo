using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineCopiedFrom : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "copied_from_line_id",
            schema: "budget",
            table: "lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_lines_copied_from_line_id",
            schema: "budget",
            table: "lines",
            column: "copied_from_line_id");

        migrationBuilder.AddForeignKey(
            name: "fk_lines_lines_copied_from_line_id",
            schema: "budget",
            table: "lines",
            column: "copied_from_line_id",
            principalSchema: "budget",
            principalTable: "lines",
            principalColumn: "id",
            onDelete: ReferentialAction.SetNull);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_lines_lines_copied_from_line_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropIndex(
            name: "ix_lines_copied_from_line_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "copied_from_line_id",
            schema: "budget",
            table: "lines");
    }
}
