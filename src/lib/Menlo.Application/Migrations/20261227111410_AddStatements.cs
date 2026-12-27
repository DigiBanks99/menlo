using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddStatements : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "statements",
            schema: "financial",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                member_id = table.Column<Guid>(type: "uuid", nullable: false),
                layout = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                uploaded_by = table.Column<Guid>(type: "uuid", nullable: false),
                uploaded_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                first_day = table.Column<DateOnly>(type: "date", nullable: true),
                last_day = table.Column<DateOnly>(type: "date", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_statements", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "statement_rows",
            schema: "financial",
            columns: table => new
            {
                statement_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                is_read = table.Column<bool>(type: "boolean", nullable: false),
                text = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                month = table.Column<int>(type: "integer", nullable: true),
                day = table.Column<int>(type: "integer", nullable: true),
                date = table.Column<DateOnly>(type: "date", nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                balance_after = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                balance_follows = table.Column<bool>(type: "boolean", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_statement_rows", x => new { x.statement_id, x.position });
                table.ForeignKey(
                    name: "fk_statement_rows_statements_statement_id",
                    column: x => x.statement_id,
                    principalSchema: "financial",
                    principalTable: "statements",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_statements_uploaded_at",
            schema: "financial",
            table: "statements",
            column: "uploaded_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "statement_rows",
            schema: "financial");

        migrationBuilder.DropTable(
            name: "statements",
            schema: "financial");
    }
}
