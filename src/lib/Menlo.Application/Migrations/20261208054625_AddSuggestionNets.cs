using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddSuggestionNets : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<decimal>(
            name: "net_lowest_planned",
            schema: "budget",
            table: "proposals",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "net_member_id",
            schema: "budget",
            table: "proposals",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<decimal>(
            name: "net_lowest_planned",
            schema: "budget",
            table: "dropped_suggestions",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "net_member_id",
            schema: "budget",
            table: "dropped_suggestions",
            type: "uuid",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "net_lowest_planned",
            schema: "budget",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "net_member_id",
            schema: "budget",
            table: "proposals");

        migrationBuilder.DropColumn(
            name: "net_lowest_planned",
            schema: "budget",
            table: "dropped_suggestions");

        migrationBuilder.DropColumn(
            name: "net_member_id",
            schema: "budget",
            table: "dropped_suggestions");
    }
}
