using Microsoft.EntityFrameworkCore.Migrations;
using System;

#nullable disable

namespace Menlo.Application.Migrations;

/// <inheritdoc />
public partial class AddYearInsightsAndRuns : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "runs",
            schema: "insights",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                night = table.Column<DateOnly>(type: "date", nullable: true),
                asked_year = table.Column<int>(type: "integer", nullable: true),
                started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                outcome = table.Column<string>(type: "character varying(20)", maxLength: 20, nullable: false),
                years = table.Column<int[]>(type: "integer[]", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_runs", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "years",
            schema: "insights",
            columns: table => new
            {
                year = table.Column<int>(type: "integer", nullable: false),
                worked_out_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                fingerprint = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                result = table.Column<string>(type: "jsonb", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                created_by = table.Column<Guid>(type: "uuid", nullable: true),
                modified_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                modified_by = table.Column<Guid>(type: "uuid", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_years", x => x.year);
            });

        migrationBuilder.CreateIndex(
            name: "ix_runs_started_at",
            schema: "insights",
            table: "runs",
            column: "started_at");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "runs",
            schema: "insights");

        migrationBuilder.DropTable(
            name: "years",
            schema: "insights");
    }
}
