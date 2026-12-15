using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLinePercentage : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_tax_rate_range",
            schema: "budget",
            table: "lines");

        migrationBuilder.RenameColumn(
            name: "tax_rate",
            schema: "budget",
            table: "lines",
            newName: "percentage_rate");

        migrationBuilder.AddColumn<Guid>(
            name: "percentage_base_line_id",
            schema: "budget",
            table: "lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "percentage_base_payslip_id",
            schema: "budget",
            table: "lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_lines_percentage_base_line_id",
            schema: "budget",
            table: "lines",
            column: "percentage_base_line_id");

        migrationBuilder.CreateIndex(
            name: "ix_lines_percentage_base_payslip_id",
            schema: "budget",
            table: "lines",
            column: "percentage_base_payslip_id");

        // A tax rate becomes a percentage of its own payslip's gross at the same rate: the rate column carries over as it
        // is, and no planned amount is touched
        migrationBuilder.Sql(
            """
            UPDATE budget.lines
            SET percentage_base_payslip_id = payslip_id
            WHERE percentage_rate IS NOT NULL AND payslip_id IS NOT NULL;
            """);
        migrationBuilder.Sql(
            """
            UPDATE budget.lines
            SET percentage_rate = NULL
            WHERE percentage_rate IS NOT NULL AND percentage_base_payslip_id IS NULL;
            """);

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_percentage_base",
            schema: "budget",
            table: "lines",
            sql: "(percentage_rate IS NULL AND percentage_base_line_id IS NULL AND percentage_base_payslip_id IS NULL) OR (percentage_rate IS NOT NULL AND (percentage_base_line_id IS NULL) <> (percentage_base_payslip_id IS NULL))");

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_percentage_range",
            schema: "budget",
            table: "lines",
            sql: "percentage_rate IS NULL OR (percentage_rate >= 0 AND percentage_rate <= 100)");

        migrationBuilder.AddForeignKey(
            name: "fk_lines_lines_percentage_base_line_id",
            schema: "budget",
            table: "lines",
            column: "percentage_base_line_id",
            principalSchema: "budget",
            principalTable: "lines",
            principalColumn: "id");

        migrationBuilder.AddForeignKey(
            name: "fk_lines_payslips_percentage_base_payslip_id",
            schema: "budget",
            table: "lines",
            column: "percentage_base_payslip_id",
            principalSchema: "budget",
            principalTable: "payslips",
            principalColumn: "id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_lines_lines_percentage_base_line_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropForeignKey(
            name: "fk_lines_payslips_percentage_base_payslip_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropIndex(
            name: "ix_lines_percentage_base_line_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropIndex(
            name: "ix_lines_percentage_base_payslip_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_percentage_base",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_percentage_range",
            schema: "budget",
            table: "lines");

        // Only a payslip's tax line following its own payslip's gross has a tax rate to go back to
        migrationBuilder.Sql(
            """
            UPDATE budget.lines
            SET percentage_rate = NULL
            WHERE percentage_rate IS NOT NULL
              AND NOT (percentage_base_payslip_id IS NOT NULL
                       AND percentage_base_payslip_id = payslip_id
                       AND payslip_kind = 'Tax');
            """);

        migrationBuilder.DropColumn(
            name: "percentage_base_line_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "percentage_base_payslip_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.RenameColumn(
            name: "percentage_rate",
            schema: "budget",
            table: "lines",
            newName: "tax_rate");

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_tax_rate_range",
            schema: "budget",
            table: "lines",
            sql: "tax_rate IS NULL OR (tax_rate >= 0 AND tax_rate <= 100)");
    }
}
