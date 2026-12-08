using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class GuardRentalUnitAndPayslipNames : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // A rental unit's name is its own in the household, ignoring case (EF can't model an expression index).
        // Where a name already repeats, the later units get a number so the index can be made
        migrationBuilder.Sql(
            @"UPDATE budget.rental_units AS unit
                  SET name = left(unit.name, 90) || ' (' || numbered.n || ')'
                  FROM (
                      SELECT id, row_number() OVER (PARTITION BY lower(name) ORDER BY created_at NULLS FIRST, id) AS n
                      FROM budget.rental_units) AS numbered
                  WHERE unit.id = numbered.id AND numbered.n > 1;");
        migrationBuilder.Sql(
            @"CREATE UNIQUE INDEX ix_rental_units_name ON budget.rental_units (lower(name));");

        // A payslip's name is its owner's own within a budget, ignoring case; the same goes for repeats
        migrationBuilder.Sql(
            @"UPDATE budget.payslips AS payslip
                  SET name = left(payslip.name, 90) || ' (' || numbered.n || ')'
                  FROM (
                      SELECT id, row_number() OVER (PARTITION BY budget_id, owner_id, lower(name) ORDER BY created_at NULLS FIRST, id) AS n
                      FROM budget.payslips) AS numbered
                  WHERE payslip.id = numbered.id AND numbered.n > 1;");
        migrationBuilder.Sql(
            @"CREATE UNIQUE INDEX ix_payslips_budget_owner_name ON budget.payslips (budget_id, owner_id, lower(name));");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX budget.ix_payslips_budget_owner_name;");
        migrationBuilder.Sql("DROP INDEX budget.ix_rental_units_name;");
    }
}
