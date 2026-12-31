using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProductSearchIndexes : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateIndex(
            name: "ix_purchases_date",
            schema: "purchases",
            table: "purchases",
            column: "date");

        // For a search by any part of a name or of a receipt's text, which EF Core has no index for on lower(name)
        migrationBuilder.Sql("CREATE INDEX ix_products_name_trigrams ON purchases.products USING gin (lower(name) gin_trgm_ops);");
        migrationBuilder.Sql("CREATE INDEX ix_spellings_text_trigrams ON purchases.spellings USING gin (text gin_trgm_ops);");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP INDEX purchases.ix_spellings_text_trigrams;");
        migrationBuilder.Sql("DROP INDEX purchases.ix_products_name_trigrams;");

        migrationBuilder.DropIndex(
            name: "ix_purchases_date",
            schema: "purchases",
            table: "purchases");
    }
}
