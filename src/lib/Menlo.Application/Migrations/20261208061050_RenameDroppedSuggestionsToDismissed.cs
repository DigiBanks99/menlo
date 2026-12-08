using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class RenameDroppedSuggestionsToDismissed : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(
            name: "dropped_suggestions",
            schema: "budget",
            newName: "dismissed_suggestions",
            newSchema: "budget");

        migrationBuilder.RenameIndex(
            name: "pk_dropped_suggestions",
            schema: "budget",
            table: "dismissed_suggestions",
            newName: "pk_dismissed_suggestions");

        migrationBuilder.Sql(
            "ALTER TABLE budget.dismissed_suggestions RENAME CONSTRAINT fk_dropped_suggestions_budgets_budget_id TO fk_dismissed_suggestions_budgets_budget_id;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.RenameTable(
            name: "dismissed_suggestions",
            schema: "budget",
            newName: "dropped_suggestions",
            newSchema: "budget");

        migrationBuilder.RenameIndex(
            name: "pk_dismissed_suggestions",
            schema: "budget",
            table: "dropped_suggestions",
            newName: "pk_dropped_suggestions");

        migrationBuilder.Sql(
            "ALTER TABLE budget.dropped_suggestions RENAME CONSTRAINT fk_dismissed_suggestions_budgets_budget_id TO fk_dropped_suggestions_budgets_budget_id;");
    }
}
