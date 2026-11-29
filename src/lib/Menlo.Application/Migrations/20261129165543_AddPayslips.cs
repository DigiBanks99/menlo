using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddPayslips : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "payslip_id",
            schema: "budget",
            table: "lines",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "payslip_kind",
            schema: "budget",
            table: "lines",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.CreateTable(
            name: "payslips",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                owner_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false),
                net_pay_line_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payslips", x => x.id);
                table.ForeignKey(
                    name: "fk_payslips_budgets_budget_id",
                    column: x => x.budget_id,
                    principalSchema: "budget",
                    principalTable: "budgets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_payslips_users_owner_id",
                    column: x => x.owner_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_lines_payslip_id",
            schema: "budget",
            table: "lines",
            column: "payslip_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_lines_payslip_and_kind_together",
            schema: "budget",
            table: "lines",
            sql: "(payslip_id IS NULL) = (payslip_kind IS NULL)");

        migrationBuilder.CreateIndex(
            name: "ix_payslips_budget_id",
            schema: "budget",
            table: "payslips",
            column: "budget_id");

        migrationBuilder.CreateIndex(
            name: "ix_payslips_owner_id",
            schema: "budget",
            table: "payslips",
            column: "owner_id");

        migrationBuilder.AddForeignKey(
            name: "fk_lines_payslips_payslip_id",
            schema: "budget",
            table: "lines",
            column: "payslip_id",
            principalSchema: "budget",
            principalTable: "payslips",
            principalColumn: "id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_lines_payslips_payslip_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropTable(
            name: "payslips",
            schema: "budget");

        migrationBuilder.DropIndex(
            name: "ix_lines_payslip_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropCheckConstraint(
            name: "ck_lines_payslip_and_kind_together",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "payslip_id",
            schema: "budget",
            table: "lines");

        migrationBuilder.DropColumn(
            name: "payslip_kind",
            schema: "budget",
            table: "lines");
    }
}
