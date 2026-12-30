using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddKnownTaxes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "known_tax_line_id",
            schema: "budget",
            table: "payslips",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "is_taxed",
            schema: "budget",
            table: "lines",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.CreateTable(
            name: "payslip_known_taxes",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                tax = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                taxable_income = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                top_rate = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payslip_known_taxes", x => new { x.payslip_id, x.month });
                table.CheckConstraint("ck_payslip_known_taxes_amounts", "tax >= 0 AND taxable_income >= 0");
                table.CheckConstraint("ck_payslip_known_taxes_month", "month BETWEEN 0 AND 12");
                table.CheckConstraint("ck_payslip_known_taxes_top_rate", "top_rate >= 0 AND top_rate <= 100");
                table.ForeignKey(
                    name: "fk_payslip_known_taxes_payslips_payslip_id",
                    column: x => x.payslip_id,
                    principalSchema: "budget",
                    principalTable: "payslips",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payslip_known_taxes",
            schema: "budget");

        migrationBuilder.DropColumn(
            name: "known_tax_line_id",
            schema: "budget",
            table: "payslips");

        migrationBuilder.DropColumn(
            name: "is_taxed",
            schema: "budget",
            table: "lines");
    }
}
