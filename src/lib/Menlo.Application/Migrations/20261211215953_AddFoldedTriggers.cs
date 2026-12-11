using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddFoldedTriggers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "folded_triggers",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(90)", maxLength: 90, nullable: false),
                expected_month = table.Column<int>(type: "integer", nullable: false),
                source_trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_folded_triggers", x => x.id);
                table.CheckConstraint("ck_folded_triggers_expected_month", "expected_month BETWEEN 1 AND 12");
                table.ForeignKey(
                    name: "fk_folded_triggers_budgets_budget_id",
                    column: x => x.budget_id,
                    principalSchema: "budget",
                    principalTable: "budgets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "line_folded_bases",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                unfolded_baseline = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                folded_baseline = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_bases", x => x.id);
                table.ForeignKey(
                    name: "fk_line_folded_bases_lines_id",
                    column: x => x.id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "folded_proposal_changes",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                folded_trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_folded_proposal_changes", x => x.id);
                table.CheckConstraint("ck_folded_proposal_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)");
                table.ForeignKey(
                    name: "fk_folded_proposal_changes_budgets_budget_id",
                    column: x => x.budget_id,
                    principalSchema: "budget",
                    principalTable: "budgets",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_folded_proposal_changes_folded_triggers_folded_trigger_id",
                    column: x => x.folded_trigger_id,
                    principalSchema: "budget",
                    principalTable: "folded_triggers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_folded_proposal_changes_proposals_proposal_id",
                    column: x => x.proposal_id,
                    principalSchema: "budget",
                    principalTable: "proposals",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "line_folded_effects",
            schema: "budget",
            columns: table => new
            {
                folded_trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_effects", x => new { x.line_id, x.folded_trigger_id });
                table.ForeignKey(
                    name: "fk_line_folded_effects_folded_triggers_folded_trigger_id",
                    column: x => x.folded_trigger_id,
                    principalSchema: "budget",
                    principalTable: "folded_triggers",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_folded_effects_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "line_folded_base_payers",
            schema: "budget",
            columns: table => new
            {
                folded = table.Column<bool>(type: "boolean", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_base_payers", x => new { x.line_id, x.folded, x.user_id });
                table.CheckConstraint("ck_line_folded_base_payers_percent", "percent >= 1 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_folded_base_payers_line_folded_bases_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "line_folded_bases",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_folded_base_payers_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "line_folded_base_shares",
            schema: "budget",
            columns: table => new
            {
                rental_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                unfolded_percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false),
                folded_percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_base_shares", x => new { x.line_id, x.rental_unit_id });
                table.CheckConstraint("ck_line_folded_base_shares_folded_percent", "folded_percent >= 0 AND folded_percent <= 100");
                table.CheckConstraint("ck_line_folded_base_shares_unfolded_percent", "unfolded_percent >= 0 AND unfolded_percent <= 100");
                table.ForeignKey(
                    name: "fk_line_folded_base_shares_line_folded_bases_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "line_folded_bases",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_folded_base_shares_rental_units_rental_unit_id",
                    column: x => x.rental_unit_id,
                    principalSchema: "budget",
                    principalTable: "rental_units",
                    principalColumn: "id");
            });

        migrationBuilder.CreateTable(
            name: "line_folded_effect_changes",
            schema: "budget",
            columns: table => new
            {
                position = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                folded_trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_effect_changes", x => new { x.line_id, x.folded_trigger_id, x.position });
                table.CheckConstraint("ck_line_folded_effect_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)");
                table.ForeignKey(
                    name: "fk_line_folded_effect_changes_line_folded_effects_line_id_fold",
                    columns: x => new { x.line_id, x.folded_trigger_id },
                    principalSchema: "budget",
                    principalTable: "line_folded_effects",
                    principalColumns: new[] { "line_id", "folded_trigger_id" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "line_folded_effect_payers",
            schema: "budget",
            columns: table => new
            {
                sequence = table.Column<int>(type: "integer", nullable: false),
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                folded_trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_effect_payers", x => new { x.line_id, x.folded_trigger_id, x.sequence, x.user_id });
                table.CheckConstraint("ck_line_folded_effect_payers_percent", "percent >= 1 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_folded_effect_payers_line_folded_effects_line_id_folde",
                    columns: x => new { x.line_id, x.folded_trigger_id },
                    principalSchema: "budget",
                    principalTable: "line_folded_effects",
                    principalColumns: new[] { "line_id", "folded_trigger_id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_folded_effect_payers_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "line_folded_effect_shares",
            schema: "budget",
            columns: table => new
            {
                sequence = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: false),
                folded_trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                rental_unit_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_folded_effect_shares", x => new { x.line_id, x.folded_trigger_id, x.sequence });
                table.CheckConstraint("ck_line_folded_effect_shares_percent", "percent >= 0 AND percent <= 100");
                table.ForeignKey(
                    name: "fk_line_folded_effect_shares_line_folded_effects_line_id_folde",
                    columns: x => new { x.line_id, x.folded_trigger_id },
                    principalSchema: "budget",
                    principalTable: "line_folded_effects",
                    principalColumns: new[] { "line_id", "folded_trigger_id" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_folded_effect_shares_rental_units_rental_unit_id",
                    column: x => x.rental_unit_id,
                    principalSchema: "budget",
                    principalTable: "rental_units",
                    principalColumn: "id");
            });

        migrationBuilder.CreateIndex(
            name: "ix_folded_proposal_changes_budget_id",
            schema: "budget",
            table: "folded_proposal_changes",
            column: "budget_id");

        migrationBuilder.CreateIndex(
            name: "ix_folded_proposal_changes_folded_trigger_id",
            schema: "budget",
            table: "folded_proposal_changes",
            column: "folded_trigger_id");

        migrationBuilder.CreateIndex(
            name: "ix_folded_proposal_changes_proposal_id",
            schema: "budget",
            table: "folded_proposal_changes",
            column: "proposal_id");

        migrationBuilder.CreateIndex(
            name: "ix_folded_triggers_budget_id",
            schema: "budget",
            table: "folded_triggers",
            column: "budget_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_folded_base_payers_user_id",
            schema: "budget",
            table: "line_folded_base_payers",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_folded_base_shares_rental_unit_id",
            schema: "budget",
            table: "line_folded_base_shares",
            column: "rental_unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_folded_effect_payers_user_id",
            schema: "budget",
            table: "line_folded_effect_payers",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_folded_effect_shares_rental_unit_id",
            schema: "budget",
            table: "line_folded_effect_shares",
            column: "rental_unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_folded_effects_folded_trigger_id",
            schema: "budget",
            table: "line_folded_effects",
            column: "folded_trigger_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "folded_proposal_changes",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_base_payers",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_base_shares",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_effect_changes",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_effect_payers",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_effect_shares",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_bases",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "line_folded_effects",
            schema: "budget");

        migrationBuilder.DropTable(
            name: "folded_triggers",
            schema: "budget");
    }
}
