using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fff.Platform.Migrations;

/// <inheritdoc />
public partial class _20261228084925_ClubhouseKeys : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "clubhouse_key",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                address = table.Column<string>(type: "text", nullable: false),
                season = table.Column<int>(type: "integer", nullable: false),
                reference = table.Column<string>(type: "text", nullable: false),
                ordered_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                parakey_id = table.Column<string>(type: "text", nullable: true),
                alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_clubhouse_key", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_clubhouse_key_address_season",
            table: "clubhouse_key",
            columns: new[] { "address", "season" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "clubhouse_key");
    }
}
