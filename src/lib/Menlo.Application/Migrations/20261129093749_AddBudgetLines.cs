using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations
{
    /// <inheritdoc />
    public partial class AddBudgetLines : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "beneficiary_tags",
                schema: "budget",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_beneficiary_tags", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "lines",
                schema: "budget",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    budget_id = table.Column<Guid>(type: "uuid", nullable: false),
                    category_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    line_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    can_be_cut = table.Column<bool>(type: "boolean", nullable: false),
                    beneficiary_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    beneficiary_member_id = table.Column<Guid>(type: "uuid", nullable: true),
                    beneficiary_tag_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_lines", x => x.id);
                    table.ForeignKey(
                        name: "fk_lines_beneficiary_tags_beneficiary_tag_id",
                        column: x => x.beneficiary_tag_id,
                        principalSchema: "budget",
                        principalTable: "beneficiary_tags",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lines_budgets_budget_id",
                        column: x => x.budget_id,
                        principalSchema: "budget",
                        principalTable: "budgets",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_lines_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "budget",
                        principalTable: "categories",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_lines_users_beneficiary_member_id",
                        column: x => x.beneficiary_member_id,
                        principalSchema: "shared",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "line_payers",
                schema: "budget",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: false),
                    percent = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_line_payers", x => new { x.line_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_line_payers_lines_line_id",
                        column: x => x.line_id,
                        principalSchema: "budget",
                        principalTable: "lines",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_line_payers_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "shared",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_line_payers_user_id",
                schema: "budget",
                table: "line_payers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_lines_beneficiary_member_id",
                schema: "budget",
                table: "lines",
                column: "beneficiary_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_lines_beneficiary_tag_id",
                schema: "budget",
                table: "lines",
                column: "beneficiary_tag_id");

            migrationBuilder.CreateIndex(
                name: "ix_lines_budget_id",
                schema: "budget",
                table: "lines",
                column: "budget_id");

            migrationBuilder.CreateIndex(
                name: "ix_lines_category_id",
                schema: "budget",
                table: "lines",
                column: "category_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "line_payers",
                schema: "budget");

            migrationBuilder.DropTable(
                name: "lines",
                schema: "budget");

            migrationBuilder.DropTable(
                name: "beneficiary_tags",
                schema: "budget");
        }
    }
}
