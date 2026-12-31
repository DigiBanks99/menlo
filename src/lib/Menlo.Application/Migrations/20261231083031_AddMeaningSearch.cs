using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddMeaningSearch : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // The version of a match is PostgreSQL's own xmin system column, which every table has: there is no column to add

        migrationBuilder.CreateTable(
            name: "matching_runs",
            schema: "purchases",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false),
                model = table.Column<string>(type: "text", nullable: false),
                min_spelling_score = table.Column<double>(type: "double precision", nullable: false),
                rule_version = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_matching_runs", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "text_vectors",
            schema: "purchases",
            columns: table => new
            {
                text = table.Column<string>(type: "text", nullable: false),
                model = table.Column<string>(type: "text", nullable: false),
                numbers = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_text_vectors", x => x.text);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "matching_runs",
            schema: "purchases");

        migrationBuilder.DropTable(
            name: "text_vectors",
            schema: "purchases");
    }
}
