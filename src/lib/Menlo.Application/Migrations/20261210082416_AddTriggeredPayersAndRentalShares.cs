using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddTriggeredPayersAndRentalShares : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "line_kept_payers",
            schema: "budget",
            columns: table => new
            {
                month = table.Column<int>(type: "integer", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_kept_payers", x => new { x.line_id, x.month, x.user_id });
                table.CheckConstraint("ck_line_kept_payers_percent", "percent >= 1 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_kept_payers_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_kept_payers_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "line_kept_rental_shares",
            schema: "budget",
            columns: table => new
            {
                rental_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                month = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_kept_rental_shares", x => new { x.line_id, x.rental_unit_id, x.month });
                table.CheckConstraint("ck_line_kept_rental_shares_percent", "percent >= 0 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_kept_rental_shares_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_kept_rental_shares_rental_units_rental_unit_id",
                    column: x => x.rental_unit_id,
                    principalSchema: "budget",
                    principalTable: "rental_units",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "line_triggered_payer_changes",
            schema: "budget",
            columns: table => new
            {
                change_id = table.Column<Guid>(type: "uuid", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<int>(type: "integer", nullable: false),
                sequence = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_triggered_payer_changes", x => new { x.line_id, x.change_id, x.user_id });
                table.CheckConstraint("ck_line_triggered_payer_changes_percent", "percent >= 1 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_triggered_payer_changes_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_triggered_payer_changes_triggers_trigger_id",
                    column: x => x.trigger_id,
                    principalSchema: "budget",
                    principalTable: "triggers",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "fk_line_triggered_payer_changes_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "line_triggered_rental_shares",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                rental_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                sequence = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_triggered_rental_shares", x => x.id);
                table.CheckConstraint("ck_line_triggered_rental_shares_percent", "percent >= 0 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_triggered_rental_shares_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_triggered_rental_shares_rental_units_rental_unit_id",
                    column: x => x.rental_unit_id,
                    principalSchema: "budget",
                    principalTable: "rental_units",
                    principalColumn: "id");
                table.ForeignKey(
                    name: "fk_line_triggered_rental_shares_triggers_trigger_id",
                    column: x => x.trigger_id,
                    principalSchema: "budget",
                    principalTable: "triggers",
                    principalColumn: "id");
            });

        migrationBuilder.CreateIndex(
            name: "ix_line_kept_payers_user_id",
            schema: "budget",
            table: "line_kept_payers",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_kept_rental_shares_rental_unit_id",
            schema: "budget",
            table: "line_kept_rental_shares",
            column: "rental_unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_triggered_payer_changes_trigger_id",
            schema: "budget",
            table: "line_triggered_payer_changes",
            column: "trigger_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_triggered_payer_changes_user_id",
            schema: "budget",
            table: "line_triggered_payer_changes",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_triggered_rental_shares_line_id",
            schema: "budget",
            table: "line_triggered_rental_shares",
            column: "line_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_triggered_rental_shares_rental_unit_id",
            schema: "budget",
            table: "line_triggered_rental_shares",
            column: "rental_unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_triggered_rental_shares_trigger_id",
            schema: "budget",
            table: "line_triggered_rental_shares",
            column: "trigger_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "line_kept_payers",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_kept_rental_shares",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_triggered_payer_changes",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_triggered_rental_shares",
            schema: "budget");
    }
}
