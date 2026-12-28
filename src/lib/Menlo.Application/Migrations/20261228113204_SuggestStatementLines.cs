using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class SuggestStatementLines : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "suggestion_timeouts",
            schema: "financial",
            table: "statements",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "suggestions",
            schema: "financial",
            table: "statements",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Waiting");

        migrationBuilder.AddColumn<Guid>(
            name: "suggested_line_id",
            schema: "financial",
            table: "statement_rows",
            type: "uuid",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "was_asked_about",
            schema: "financial",
            table: "statement_rows",
            type: "boolean",
            nullable: false,
            defaultValue: false);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "suggestion_timeouts",
            schema: "financial",
            table: "statements");

        migrationBuilder.DropColumn(
            name: "suggestions",
            schema: "financial",
            table: "statements");

        migrationBuilder.DropColumn(
            name: "suggested_line_id",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "was_asked_about",
            schema: "financial",
            table: "statement_rows");
    }
}
