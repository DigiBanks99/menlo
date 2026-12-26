using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProposalChangeMonths : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int[]>(
            name: "months",
            schema: "budget",
            table: "proposal_changes",
            type: "integer[]",
            nullable: true);

        migrationBuilder.AddCheckConstraint(
            name: "ck_proposal_changes_has_months",
            schema: "budget",
            table: "proposal_changes",
            sql: "months IS NULL OR cardinality(months) > 0");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropCheckConstraint(
            name: "ck_proposal_changes_has_months",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropColumn(
            name: "months",
            schema: "budget",
            table: "proposal_changes");
    }
}
