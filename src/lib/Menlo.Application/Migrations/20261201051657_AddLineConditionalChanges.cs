using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddLineConditionalChanges : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "line_conditional_changes",
            schema: "budget",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                trigger_id = table.Column<Guid>(type: "uuid", nullable: false),
                percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                line_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_line_conditional_changes", x => x.id);
                table.CheckConstraint("ck_line_conditional_changes_percent_or_amount", "(percent IS NULL) <> (amount IS NULL)");
                table.ForeignKey(
                    name: "fk_line_conditional_changes_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_line_conditional_changes_triggers_trigger_id",
                    column: x => x.trigger_id,
                    principalSchema: "budget",
                    principalTable: "triggers",
                    principalColumn: "id");
            });

        migrationBuilder.CreateIndex(
            name: "ix_line_conditional_changes_line_id",
            schema: "budget",
            table: "line_conditional_changes",
            column: "line_id");

        migrationBuilder.CreateIndex(
            name: "ix_line_conditional_changes_trigger_id",
            schema: "budget",
            table: "line_conditional_changes",
            column: "trigger_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "line_conditional_changes",
            schema: "budget");
    }
}
