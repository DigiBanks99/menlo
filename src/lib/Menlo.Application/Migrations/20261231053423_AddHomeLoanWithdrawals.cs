using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddHomeLoanWithdrawals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "home_loan_withdrawals",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                home_loan_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_home_loan_withdrawals", x => x.id);
                table.CheckConstraint("ck_home_loan_withdrawals_amount", "amount > 0");
                table.ForeignKey(
                    name: "fk_home_loan_withdrawals_home_loans_home_loan_id",
                    column: x => x.home_loan_id,
                    principalSchema: "budget",
                    principalTable: "home_loans",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_home_loan_withdrawals_home_loan_id",
            schema: "budget",
            table: "home_loan_withdrawals",
            column: "home_loan_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "home_loan_withdrawals",
            schema: "budget");
    }
}
