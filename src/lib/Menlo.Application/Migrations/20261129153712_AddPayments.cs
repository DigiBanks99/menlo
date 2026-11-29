using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddPayments : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "takes_payments",
            schema: "budget",
            table: "lines",
            type: "boolean",
            nullable: false,
            defaultValue: true);

        migrationBuilder.CreateTable(
            name: "payments",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false),
                member_id = table.Column<Guid>(type: "uuid", nullable: false),
                note = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payments", x => x.id);
                table.ForeignKey(
                    name: "fk_payments_budgets_budget_id",
                    column: x => x.budget_id,
                    principalSchema: "budget",
                    principalTable: "budgets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_payments_users_member_id",
                    column: x => x.member_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "payment_splits",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: true),
                category_id = table.Column<Guid>(type: "uuid", nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_payment_splits", x => x.id);
                table.CheckConstraint("ck_payment_splits_one_target", "(line_id IS NULL) <> (category_id IS NULL)");
                table.ForeignKey(
                    name: "fk_payment_splits_categories_category_id",
                    column: x => x.category_id,
                    principalSchema: "budget",
                    principalTable: "categories",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_payment_splits_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_payment_splits_payments_payment_id",
                    column: x => x.payment_id,
                    principalSchema: "budget",
                    principalTable: "payments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_payment_splits_category_id",
            schema: "budget",
            table: "payment_splits",
            column: "category_id");

        migrationBuilder.CreateIndex(
            name: "ix_payment_splits_line_id",
            schema: "budget",
            table: "payment_splits",
            column: "line_id");

        migrationBuilder.CreateIndex(
            name: "ix_payment_splits_payment_id",
            schema: "budget",
            table: "payment_splits",
            column: "payment_id");

        migrationBuilder.CreateIndex(
            name: "ix_payments_budget_id_date",
            schema: "budget",
            table: "payments",
            columns: new[] { "budget_id", "date" });

        migrationBuilder.CreateIndex(
            name: "ix_payments_member_id",
            schema: "budget",
            table: "payments",
            column: "member_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payment_splits",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "payments",
            schema: "budget");

        migrationBuilder.DropColumn(
            name: "takes_payments",
            schema: "budget",
            table: "lines");
    }
}
