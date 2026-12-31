using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddPayslipHourlyRates : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "hourly_line_id",
            schema: "budget",
            table: "payslips",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "payslip_hourly_rates",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payslip_hourly_rates", x => new { x.payslip_id, x.month });
                table.CheckConstraint("ck_payslip_hourly_rates_amount", "amount > 0");
                table.CheckConstraint("ck_payslip_hourly_rates_month", "month BETWEEN 0 AND 12");
                table.ForeignKey(
                    name: "fk_payslip_hourly_rates_payslips_payslip_id",
                    column: x => x.payslip_id,
                    principalSchema: "budget",
                    principalTable: "payslips",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "payslip_hours",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                payslip_id = table.Column<Guid>(type: "uuid", nullable: false),
                hours = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payslip_hours", x => new { x.payslip_id, x.month });
                table.CheckConstraint("ck_payslip_hours_hours", "hours >= 0 AND hours <= 744");
                table.CheckConstraint("ck_payslip_hours_month", "month BETWEEN 1 AND 12");
                table.ForeignKey(
                    name: "fk_payslip_hours_payslips_payslip_id",
                    column: x => x.payslip_id,
                    principalSchema: "budget",
                    principalTable: "payslips",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.AddCheckConstraint(
            name: "ck_payslips_one_pay",
            schema: "budget",
            table: "payslips",
            sql: "cash_line_id IS NULL OR hourly_line_id IS NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payslip_hourly_rates",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "payslip_hours",
            schema: "budget");

        migrationBuilder.DropCheckConstraint(
            name: "ck_payslips_one_pay",
            schema: "budget",
            table: "payslips");

        migrationBuilder.DropColumn(
            name: "hourly_line_id",
            schema: "budget",
            table: "payslips");
    }
}
