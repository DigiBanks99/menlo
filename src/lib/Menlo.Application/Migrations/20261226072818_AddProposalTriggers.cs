using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProposalTriggers : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_proposal_changes_triggers_trigger_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropIndex(
            name: "ix_proposal_changes_trigger_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.AddColumn<string>(
            name: "trigger_name",
            schema: "budget",
            table: "proposal_changes",
            type: "character varying(90)",
            maxLength: 90,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "trigger_name",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.CreateIndex(
            name: "ix_proposal_changes_trigger_id",
            schema: "budget",
            table: "proposal_changes",
            column: "trigger_id");

        migrationBuilder.AddForeignKey(
            name: "fk_proposal_changes_triggers_trigger_id",
            schema: "budget",
            table: "proposal_changes",
            column: "trigger_id",
            principalSchema: "budget",
            principalTable: "triggers",
            principalColumn: "id");
    }
}
