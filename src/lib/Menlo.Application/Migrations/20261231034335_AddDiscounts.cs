using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddDiscounts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "discounts",
            schema: "purchases",
            table: "purchases",
            type: "jsonb",
            nullable: false,
            defaultValueSql: "'[]'::jsonb");

        migrationBuilder.AddColumn<decimal>(
            name: "discount",
            schema: "purchases",
            table: "purchased_items",
            type: "numeric(18,2)",
            precision: 18,
            scale: 2,
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "discounts",
            schema: "purchases",
            table: "purchases");

        migrationBuilder.DropColumn(
            name: "discount",
            schema: "purchases",
            table: "purchased_items");
    }
}
