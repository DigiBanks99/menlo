using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddPurchases : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.EnsureSchema(
            name: "purchases");

        migrationBuilder.CreateTable(
            name: "purchases",
            schema: "purchases",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                payment_id = table.Column<Guid>(type: "uuid", nullable: false),
                source = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                shop = table.Column<string>(type: "text", nullable: true),
                shop_key = table.Column<string>(type: "text", nullable: true),
                date = table.Column<DateOnly>(type: "date", nullable: false),
                is_refund = table.Column<bool>(type: "boolean", nullable: false),
                total = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_purchases", x => x.id);
                table.ForeignKey(
                    name: "fk_purchases_payments_payment_id",
                    column: x => x.payment_id,
                    principalSchema: "budget",
                    principalTable: "payments",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "purchased_items",
            schema: "purchases",
            columns: table => new
            {
                purchase_id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                text = table.Column<string>(type: "text", nullable: true),
                size = table.Column<string>(type: "text", nullable: true),
                price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: true),
                line_id = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_purchased_items", x => new { x.purchase_id, x.position });
                table.CheckConstraint("ck_purchased_items_text_or_price", "text IS NOT NULL OR price IS NOT NULL");
                table.ForeignKey(
                    name: "fk_purchased_items_lines_line_id",
                    column: x => x.line_id,
                    principalSchema: "budget",
                    principalTable: "lines",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_purchased_items_purchases_purchase_id",
                    column: x => x.purchase_id,
                    principalSchema: "purchases",
                    principalTable: "purchases",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_purchased_items_line_id",
            schema: "purchases",
            table: "purchased_items",
            column: "line_id");

        migrationBuilder.CreateIndex(
            name: "ix_purchases_payment_id",
            schema: "purchases",
            table: "purchases",
            column: "payment_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "purchased_items",
            schema: "purchases");

        migrationBuilder.DropTable(
            name: "purchases",
            schema: "purchases");
    }
}
