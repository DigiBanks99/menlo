using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProposalRentalShares : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "rental_unit_id",
            schema: "budget",
            table: "proposal_changes",
            type: "uuid",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "ix_proposal_changes_rental_unit_id",
            schema: "budget",
            table: "proposal_changes",
            column: "rental_unit_id");

        migrationBuilder.AddForeignKey(
            name: "fk_proposal_changes_rental_units_rental_unit_id",
            schema: "budget",
            table: "proposal_changes",
            column: "rental_unit_id",
            principalSchema: "budget",
            principalTable: "rental_units",
            principalColumn: "id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "fk_proposal_changes_rental_units_rental_unit_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropIndex(
            name: "ix_proposal_changes_rental_unit_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropColumn(
            name: "rental_unit_id",
            schema: "budget",
            table: "proposal_changes");
    }
}
