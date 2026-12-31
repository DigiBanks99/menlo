using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddSpellingSearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:pg_trgm", ",,");

        migrationBuilder.AddColumn<string>(
            name: "compared_text",
            schema: "purchases",
            table: "spellings",
            type: "text",
            nullable: false,
            defaultValue: "");

        // As ComparedText.Of does for a new spelling
        migrationBuilder.Sql(
            """
            UPDATE purchases.spellings
            SET compared_text = regexp_replace(text, '^(PNP|CHK|CHKRS|SPAR|WW|CLK|DC|MRP|PEP|BW|GM|MKR|MDS) (?=.*[[:alnum:]])', '');
            """);

        migrationBuilder.CreateIndex(
            name: "ix_spellings_compared_text",
            schema: "purchases",
            table: "spellings",
            column: "compared_text",
            filter: "product_id IS NOT NULL")
            .Annotation("Npgsql:IndexMethod", "gist")
            .Annotation("Npgsql:IndexOperators", new[] { "gist_trgm_ops" });

        migrationBuilder.CreateIndex(
            name: "ix_products_name_similarity",
            schema: "purchases",
            table: "products",
            column: "name")
            .Annotation("Npgsql:IndexMethod", "gist")
            .Annotation("Npgsql:IndexOperators", new[] { "gist_trgm_ops" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "ix_spellings_compared_text",
            schema: "purchases",
            table: "spellings");

        migrationBuilder.DropIndex(
            name: "ix_products_name_similarity",
            schema: "purchases",
            table: "products");

        migrationBuilder.DropColumn(
            name: "compared_text",
            schema: "purchases",
            table: "spellings");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:pg_trgm", ",,");
    }
}
