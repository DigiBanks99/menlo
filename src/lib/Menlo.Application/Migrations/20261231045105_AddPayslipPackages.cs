using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddPayslipPackages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "cash_line_id",
            schema: "budget",
            table: "payslips",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "payslip_funds",
            schema: "budget",
            columns: table => new
            {
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                percentage = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                position = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payslip_funds", x => new { x.payslip_id, x.line_id });
                table.CheckConstraint("ck_payslip_funds_amount", "amount >= 0");
                table.CheckConstraint("ck_payslip_funds_percentage", "percentage >= 0 AND percentage <= 100");
                table.CheckConstraint("ck_payslip_funds_share", "(percentage IS NULL) <> (amount IS NULL)");
                table.ForeignKey(
                    name: "fk_payslip_funds_payslips_payslip_id",
                    column: x => x.payslip_id,
                    principalSchema: "budget",
                    principalTable: "payslips",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "payslip_packages",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payslip_packages", x => new { x.payslip_id, x.month });
                table.CheckConstraint("ck_payslip_packages_amount", "amount > 0");
                table.CheckConstraint("ck_payslip_packages_month", "month BETWEEN 0 AND 12");
                table.ForeignKey(
                    name: "fk_payslip_packages_payslips_payslip_id",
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
            name: "payslip_funds",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "payslip_packages",
            schema: "budget");

        migrationBuilder.DropColumn(
            name: "cash_line_id",
            schema: "budget",
            table: "payslips");
    }
}
