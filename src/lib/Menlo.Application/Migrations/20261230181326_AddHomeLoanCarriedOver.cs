using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddHomeLoanCarriedOver : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_home_loans_owed",
            schema: "budget",
            table: "home_loans");

        migrationBuilder.AddColumn<bool>(
            name: "is_carried_over",
            schema: "budget",
            table: "home_loans",
            type: "boolean",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddCheckConstraint(
            name: "ck_home_loans_owed",
            schema: "budget",
            table: "home_loans",
            sql: "owed > 0 OR (is_carried_over AND owed = 0)");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_home_loans_owed",
            schema: "budget",
            table: "home_loans");

        migrationBuilder.DropColumn(
            name: "is_carried_over",
            schema: "budget",
            table: "home_loans");

        migrationBuilder.AddCheckConstraint(
            name: "ck_home_loans_owed",
            schema: "budget",
            table: "home_loans",
            sql: "owed > 0");
    }
}
