using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddFoldedTriggeredEffects : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_folded_proposal_changes_percent_or_amount",
            schema: "budget",
            table: "folded_proposal_changes");

        // Year copy dismissed only conditional changes before
        migrationBuilder.AddColumn<string>(
            name: "kind",
            schema: "budget",
            table: "folded_proposal_changes",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "ConditionalChange");

        migrationBuilder.AddColumn<Guid>(
            name: "rental_unit_id",
            schema: "budget",
            table: "folded_proposal_changes",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "folded_proposal_change_payers",
            schema: "budget",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                folded_proposal_change_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_folded_proposal_change_payers", x => new { x.folded_proposal_change_id, x.user_id });
                table.ForeignKey(
                    name: "fk_folded_proposal_change_payers_folded_proposal_changes_folde",
                    column: x => x.folded_proposal_change_id,
                    principalSchema: "budget",
                    principalTable: "folded_proposal_changes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_folded_proposal_change_payers_users_user_id",
                    column: x => x.user_id,
                    principalSchema: "shared",
                    principalTable: "users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "ix_folded_proposal_changes_rental_unit_id",
            schema: "budget",
            table: "folded_proposal_changes",
            column: "rental_unit_id");

        migrationBuilder.AddCheckConstraint(
            name: "ck_folded_proposal_changes_percent_or_amount",
            schema: "budget",
            table: "folded_proposal_changes",
            sql: "CASE WHEN kind = 'TriggeredPayers' THEN percent IS NULL AND amount IS NULL ELSE (percent IS NULL) <> (amount IS NULL) END");

        migrationBuilder.CreateIndex(
            name: "ix_folded_proposal_change_payers_user_id",
            schema: "budget",
            table: "folded_proposal_change_payers",
            column: "user_id");

        migrationBuilder.AddForeignKey(
            name: "fk_folded_proposal_changes_rental_units_rental_unit_id",
            schema: "budget",
            table: "folded_proposal_changes",
            column: "rental_unit_id",
            principalSchema: "budget",
            principalTable: "rental_units",
            principalColumn: "id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_folded_proposal_changes_rental_units_rental_unit_id",
            schema: "budget",
            table: "folded_proposal_changes");

        migrationBuilder.DropTable(
            name: "folded_proposal_change_payers",
            schema: "budget");

        migrationBuilder.DropIndex(
            name: "ix_folded_proposal_changes_rental_unit_id",
            schema: "budget",
            table: "folded_proposal_changes");

        migrationBuilder.DropCheckConstraint(
            name: "ck_folded_proposal_changes_percent_or_amount",
            schema: "budget",
            table: "folded_proposal_changes");

        migrationBuilder.DropColumn(
            name: "kind",
            schema: "budget",
            table: "folded_proposal_changes");

        migrationBuilder.DropColumn(
            name: "rental_unit_id",
            schema: "budget",
            table: "folded_proposal_changes");

        migrationBuilder.AddCheckConstraint(
            name: "ck_folded_proposal_changes_percent_or_amount",
            schema: "budget",
            table: "folded_proposal_changes",
            sql: "(percent IS NULL) <> (amount IS NULL)");
    }
}
