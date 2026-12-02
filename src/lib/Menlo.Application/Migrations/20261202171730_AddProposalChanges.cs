using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations
{
    /// <inheritdoc />
    public partial class AddProposalChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "proposal_changes",
                schema: "budget",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposal_id = table.Column<Guid>(type: "uuid", nullable: false),
                    kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                    position = table.Column<int>(type: "integer", nullable: false),
                    line_id = table.Column<Guid>(type: "uuid", nullable: true),
                    month = table.Column<int>(type: "integer", nullable: true),
                    amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                    trigger_id = table.Column<Guid>(type: "uuid", nullable: true),
                    percent = table.Column<decimal>(type: "numeric(9,4)", precision: 9, scale: 4, nullable: true),
                    category_id = table.Column<Guid>(type: "uuid", nullable: true),
                    line_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    direction = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    line_type = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    can_be_cut = table.Column<bool>(type: "boolean", nullable: false),
                    beneficiary_kind = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: true),
                    beneficiary_member_id = table.Column<Guid>(type: "uuid", nullable: true),
                    beneficiary_tag_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_by = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    modified_by = table.Column<Guid>(type: "uuid", nullable: true),
                    modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_changes", x => x.id);
                    table.CheckConstraint("ck_proposal_changes_month", "month IS NULL OR month BETWEEN 1 AND 12");
                    table.CheckConstraint("ck_proposal_changes_percent_or_amount", "percent IS NULL OR amount IS NULL");
                    table.ForeignKey(
                        name: "fk_proposal_changes_beneficiary_tags_beneficiary_tag_id",
                        column: x => x.beneficiary_tag_id,
                        principalSchema: "budget",
                        principalTable: "beneficiary_tags",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "fk_proposal_changes_categories_category_id",
                        column: x => x.category_id,
                        principalSchema: "budget",
                        principalTable: "categories",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_proposal_changes_proposals_proposal_id",
                        column: x => x.proposal_id,
                        principalSchema: "budget",
                        principalTable: "proposals",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_proposal_changes_triggers_trigger_id",
                        column: x => x.trigger_id,
                        principalSchema: "budget",
                        principalTable: "triggers",
                        principalColumn: "id");
                    table.ForeignKey(
                        name: "fk_proposal_changes_users_beneficiary_member_id",
                        column: x => x.beneficiary_member_id,
                        principalSchema: "shared",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "proposal_change_payers",
                schema: "budget",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    proposal_change_id = table.Column<Guid>(type: "uuid", nullable: false),
                    percent = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_proposal_change_payers", x => new { x.proposal_change_id, x.user_id });
                    table.ForeignKey(
                        name: "fk_proposal_change_payers_proposal_changes_proposal_change_id",
                        column: x => x.proposal_change_id,
                        principalSchema: "budget",
                        principalTable: "proposal_changes",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "fk_proposal_change_payers_users_user_id",
                        column: x => x.user_id,
                        principalSchema: "shared",
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "ix_proposal_change_payers_user_id",
                schema: "budget",
                table: "proposal_change_payers",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_changes_beneficiary_member_id",
                schema: "budget",
                table: "proposal_changes",
                column: "beneficiary_member_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_changes_beneficiary_tag_id",
                schema: "budget",
                table: "proposal_changes",
                column: "beneficiary_tag_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_changes_category_id",
                schema: "budget",
                table: "proposal_changes",
                column: "category_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_changes_proposal_id",
                schema: "budget",
                table: "proposal_changes",
                column: "proposal_id");

            migrationBuilder.CreateIndex(
                name: "ix_proposal_changes_trigger_id",
                schema: "budget",
                table: "proposal_changes",
                column: "trigger_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "proposal_change_payers",
                schema: "budget");

            migrationBuilder.DropTable(
                name: "proposal_changes",
                schema: "budget");
        }
    }
}
