using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineInflation : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "follows_inflation",
            schema: "budget",
            table: "lines",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "followed_inflation",
            schema: "budget",
            table: "line_folded_bases",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<decimal>(
            name: "rise_from",
            schema: "budget",
            table: "line_event_amounts",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "rise_percent",
            schema: "budget",
            table: "line_event_amounts",
            type: "numeric(9,4)",
            precision: 9,
            scale: 4,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "rise_from",
            schema: "budget",
            table: "line_changes",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "rise_percent",
            schema: "budget",
            table: "line_changes",
            type: "numeric(9,4)",
            precision: 9,
            scale: 4,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "follows_inflation",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "followed_inflation",
            schema: "budget",
            table: "line_folded_bases");

        migrationBuilder.DropColumn(
            name: "rise_from",
            schema: "budget",
            table: "line_event_amounts");

        migrationBuilder.DropColumn(
            name: "rise_percent",
            schema: "budget",
            table: "line_event_amounts");

        migrationBuilder.DropColumn(
            name: "rise_from",
            schema: "budget",
            table: "line_changes");

        migrationBuilder.DropColumn(
            name: "rise_percent",
            schema: "budget",
            table: "line_changes");
    }
}
