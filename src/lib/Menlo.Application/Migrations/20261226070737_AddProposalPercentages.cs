using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProposalPercentages : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "percentage_base_line_id",
            schema: "budget",
            table: "proposal_changes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "percentage_base_payslip_id",
            schema: "budget",
            table: "proposal_changes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "percentage_rate",
            schema: "budget",
            table: "proposal_changes",
            type: "numeric(9,4)",
            precision: 9,
            scale: 4,
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_proposal_changes_percentage_base_payslip_id",
            schema: "budget",
            table: "proposal_changes",
            column: "percentage_base_payslip_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_proposal_changes_percentage_base",
            schema: "budget",
            table: "proposal_changes",
            sql: "(percentage_rate IS NULL AND percentage_base_line_id IS NULL AND percentage_base_payslip_id IS NULL) OR (percentage_rate IS NOT NULL AND (percentage_base_line_id IS NULL) <> (percentage_base_payslip_id IS NULL))");

        migrationBuilder.AddCheckConstraint(
            name: "ck_proposal_changes_percentage_range",
            schema: "budget",
            table: "proposal_changes",
            sql: "percentage_rate IS NULL OR (percentage_rate >= 0 AND percentage_rate <= 100)");

        migrationBuilder.AddForeignKey(
            name: "fk_proposal_changes_payslips_percentage_base_payslip_id",
            schema: "budget",
            table: "proposal_changes",
            column: "percentage_base_payslip_id",
            principalSchema: "budget",
            principalTable: "payslips",
            principalColumn: "id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_proposal_changes_payslips_percentage_base_payslip_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropIndex(
            name: "ix_proposal_changes_percentage_base_payslip_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropCheckConstraint(
            name: "ck_proposal_changes_percentage_base",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropCheckConstraint(
            name: "ck_proposal_changes_percentage_range",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropColumn(
            name: "percentage_base_line_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropColumn(
            name: "percentage_base_payslip_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropColumn(
            name: "percentage_rate",
            schema: "budget",
            table: "proposal_changes");
    }
}
