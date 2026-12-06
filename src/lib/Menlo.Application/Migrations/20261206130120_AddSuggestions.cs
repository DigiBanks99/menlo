using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddSuggestions : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "band",
            schema: "budget",
            table: "proposals",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "reason",
            schema: "budget",
            table: "proposals",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "suggested_line_id",
            schema: "budget",
            table: "proposals",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "trigger",
            schema: "budget",
            table: "proposals",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "worked_on",
            schema: "budget",
            table: "proposals",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "dropped_suggestions",
            schema: "budget",
            columns: table => new
            {
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                trigger = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                band = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_dropped_suggestions", x => new { x.budget_id, x.line_id, x.trigger });
                table.ForeignKey(
                    name: "fk_dropped_suggestions_budgets_budget_id",
                    column: x => x.budget_id,
                    principalSchema: "budget",
                    principalTable: "budgets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "dropped_suggestions",
            schema: "budget");

        migrationBuilder.DropColumn(
            name: "band",
            schema: "budget",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "reason",
            schema: "budget",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "suggested_line_id",
            schema: "budget",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "trigger",
            schema: "budget",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "worked_on",
            schema: "budget",
            table: "proposals");
    }
}
