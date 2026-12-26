using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProposalRemovals : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<Guid>(
            name: "removed_id",
            schema: "budget",
            table: "proposal_changes",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "removed_kind",
            schema: "budget",
            table: "proposal_changes",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "removed_id",
            schema: "budget",
            table: "proposal_changes");

        migrationBuilder.DropColumn(
            name: "removed_kind",
            schema: "budget",
            table: "proposal_changes");
    }
}
