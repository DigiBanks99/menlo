using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddProducts : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "product_groups",
            schema: "purchases",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_product_groups", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "put_off_texts",
            schema: "purchases",
            columns: table => new
            {
                shop_key = table.Column<string>(type: "text", nullable: false),
                text = table.Column<string>(type: "text", nullable: false),
                put_off_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_put_off_texts", x => new { x.shop_key, x.text });
            });

        migrationBuilder.CreateTable(
            name: "products",
            schema: "purchases",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                group_id = table.Column<Guid>(type: "uuid", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_products", x => x.id);
                table.ForeignKey(
                    name: "fk_products_product_groups_group_id",
                    column: x => x.group_id,
                    principalSchema: "purchases",
                    principalTable: "product_groups",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "spellings",
            schema: "purchases",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                shop_key = table.Column<string>(type: "text", nullable: false),
                text = table.Column<string>(type: "text", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: true),
                added_product = table.Column<bool>(type: "boolean", nullable: false),
                added_group = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_spellings", x => x.id);
                table.ForeignKey(
                    name: "fk_spellings_products_product_id",
                    column: x => x.product_id,
                    principalSchema: "purchases",
                    principalTable: "products",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "item_matches",
            schema: "purchases",
            columns: table => new
            {
                purchase_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                product_id = table.Column<Guid>(type: "uuid", nullable: true),
                origin = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                spelling_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_item_matches", x => new { x.purchase_id, x.position });
                table.ForeignKey(
                    name: "fk_item_matches_products_product_id",
                    column: x => x.product_id,
                    principalSchema: "purchases",
                    principalTable: "products",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_item_matches_purchased_items_purchase_id_position",
                    columns: x => new { x.purchase_id, x.position },
                    principalSchema: "purchases",
                    principalTable: "purchased_items",
                    principalColumns: new[] { "purchase_id", "position" },
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_item_matches_spellings_spelling_id",
                    column: x => x.spelling_id,
                    principalSchema: "purchases",
                    principalTable: "spellings",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_item_matches_product_id",
            schema: "purchases",
            table: "item_matches",
            column: "product_id");

        migrationBuilder.CreateIndex(
            name: "ix_item_matches_spelling_id",
            schema: "purchases",
            table: "item_matches",
            column: "spelling_id");

        migrationBuilder.CreateIndex(
            name: "ix_products_group_id",
            schema: "purchases",
            table: "products",
            column: "group_id");

        migrationBuilder.CreateIndex(
            name: "ix_spellings_product_id",
            schema: "purchases",
            table: "spellings",
            column: "product_id");

        migrationBuilder.CreateIndex(
            name: "ix_spellings_shop_key_text",
            schema: "purchases",
            table: "spellings",
            columns: new[] { "shop_key", "text" },
            unique: true);

        // Without looking at capitals, which EF Core has no index for
        migrationBuilder.Sql("CREATE UNIQUE INDEX ix_product_groups_name ON purchases.product_groups (lower(name));");
        migrationBuilder.Sql("CREATE UNIQUE INDEX ix_products_name ON purchases.products (lower(name));");

        // The groups Menlo starts with. After this they are like any other
        migrationBuilder.Sql(
            """
            INSERT INTO purchases.product_groups (id, name, created_at)
            SELECT gen_random_uuid(), name, now()
            FROM unnest(ARRAY[
                'Vegetables', 'Fruit', 'Meat and fish', 'Dairy and eggs',
                'Bakery', 'Pantry', 'Frozen food', 'Snacks and sweets',
                'Drinks', 'Takeaways and coffee', 'Cleaning', 'Toiletries',
                'Medicine', 'Children', 'Pets', 'Garden',
                'Tools and repairs', 'Furniture and appliances', 'Clothes and shoes', 'Car',
                'School and office', 'Toys and gifts'
            ]) AS name;
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "item_matches",
            schema: "purchases");

        migrationBuilder.DropTable(
            name: "put_off_texts",
            schema: "purchases");

        migrationBuilder.DropTable(
            name: "spellings",
            schema: "purchases");

        migrationBuilder.DropTable(
            name: "products",
            schema: "purchases");

        migrationBuilder.DropTable(
            name: "product_groups",
            schema: "purchases");
    }
}
