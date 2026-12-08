using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations
{
    /// <inheritdoc />
    public partial class GuardBudgetChanges : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // The budget's version is PostgreSQL's own xmin system column, which every table has: there is no
            // column to add. EF scaffolds one for the shadow property, so it is left out here.

            // A tag's name is its own, ignoring case (EF can't model an expression index)
            migrationBuilder.Sql(
                @"CREATE UNIQUE INDEX ix_beneficiary_tags_name ON budget.beneficiary_tags (lower(name));");

            // A category's name is its own among its siblings, ignoring case; the top level has no parent, so it
            // is compared as the empty uuid
            migrationBuilder.Sql(
                @"CREATE UNIQUE INDEX ix_categories_budget_parent_name ON budget.categories
                    (budget_id, COALESCE(parent_id, '00000000-0000-0000-0000-000000000000'::uuid), lower(name));");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP INDEX budget.ix_categories_budget_parent_name;");
            migrationBuilder.Sql("DROP INDEX budget.ix_beneficiary_tags_name;");
        }
    }
}
