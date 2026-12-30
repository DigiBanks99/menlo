using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddHomeLoan : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "home_loans",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                owed = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                owed_at_end_of = table.Column<DateOnly>(type: "date", nullable: false),
                months_left = table.Column<int>(type: "integer", nullable: false),
                interest_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                capital_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                extra_payments_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                homeowners_insurance_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                bond_insurance_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                monthly_fee_line_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_home_loans", x => x.id);
                table.CheckConstraint("ck_home_loans_months_left", "months_left >= 1 AND months_left <= 480");
                table.CheckConstraint("ck_home_loans_owed", "owed > 0");
                table.ForeignKey(
                    name: "fk_home_loans_budgets_budget_id",
                    column: x => x.budget_id,
                    principalSchema: "budget",
                    principalTable: "budgets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "home_loan_rates",
            schema: "budget",
            columns: table => new
            {
                counts_from = table.Column<DateOnly>(type: "date", nullable: false),
                home_loan_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_home_loan_rates", x => new { x.home_loan_id, x.counts_from });
                table.CheckConstraint("ck_home_loan_rates_percent", "percent >= 0 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_home_loan_rates_home_loans_home_loan_id",
                    column: x => x.home_loan_id,
                    principalSchema: "budget",
                    principalTable: "home_loans",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_home_loans_budget_id",
            schema: "budget",
            table: "home_loans",
            column: "budget_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "home_loan_rates",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "home_loans",
            schema: "budget");
    }
}
