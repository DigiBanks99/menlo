using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class ReviewStatementRows : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "version",
            schema: "financial",
            table: "statements",
            type: "integer",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<string>(
            name: "chosen",
            schema: "financial",
            table: "statement_rows",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "decision",
            schema: "financial",
            table: "statement_rows",
            type: "character varying(20)",
            maxLength: 20,
            nullable: false,
            defaultValue: "Undecided");

        migrationBuilder.AddColumn<string>(
            name: "kind",
            schema: "financial",
            table: "statement_rows",
            type: "character varying(20)",
            maxLength: 20,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "merchant_key",
            schema: "financial",
            table: "statement_rows",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "note",
            schema: "financial",
            table: "statement_rows",
            type: "character varying(500)",
            maxLength: 500,
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "payment_id",
            schema: "financial",
            table: "statement_rows",
            type: "uuid",
            nullable: true);

        // The rows already there get the key their merchant would have had: MerchantKey.Of, in SQL
        migrationBuilder.Sql(
            """
            UPDATE financial.statement_rows
            SET merchant_key = btrim(regexp_replace(regexp_replace(lower(text), '[^[:alpha:][:space:]]', '', 'g'), '[[:space:]]+', ' ', 'g'))
            WHERE is_read;
            """);

        migrationBuilder.CreateTable(
            name: "statement_row_splits",
            schema: "financial",
            columns: table => new
            {
                statement_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                ordinal = table.Column<int>(type: "integer", nullable: false),
                line_id = table.Column<Guid>(type: "uuid", nullable: true),
                category_id = table.Column<Guid>(type: "uuid", nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_statement_row_splits", x => new { x.statement_id, x.position, x.ordinal });
                table.ForeignKey(
                    name: "fk_statement_row_splits_statement_rows_statement_id_position",
                    columns: x => new { x.statement_id, x.position },
                    principalSchema: "financial",
                    principalTable: "statement_rows",
                    principalColumns: new[] { "statement_id", "position" },
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_statement_rows_merchant_key",
            schema: "financial",
            table: "statement_rows",
            column: "merchant_key");

        migrationBuilder.CreateIndex(
            name: "ix_statement_rows_payment_id",
            schema: "financial",
            table: "statement_rows",
            column: "payment_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "statement_row_splits",
            schema: "financial");

        migrationBuilder.DropIndex(
            name: "ix_statement_rows_merchant_key",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropIndex(
            name: "ix_statement_rows_payment_id",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "version",
            schema: "financial",
            table: "statements");

        migrationBuilder.DropColumn(
            name: "chosen",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "decision",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "kind",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "merchant_key",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "note",
            schema: "financial",
            table: "statement_rows");

        migrationBuilder.DropColumn(
            name: "payment_id",
            schema: "financial",
            table: "statement_rows");
    }
}
