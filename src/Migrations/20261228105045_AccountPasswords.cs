using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fff.Platform.Migrations;

/// <inheritdoc />
public partial class _20261228105045_AccountPasswords : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "account_token",
            columns: table => new
            {
                user_id = table.Column<Guid>(type: "uuid", nullable: false),
                login_provider = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_account_token", x => new { x.user_id, x.login_provider, x.name });
                table.ForeignKey(
                    name: "FK_account_token_account_user_id",
                    column: x => x.user_id,
                    principalTable: "account",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "attempt_count",
            columns: table => new
            {
                key = table.Column<string>(type: "text", nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                window_ends_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_attempt_count", x => x.key);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "account_token");

        migrationBuilder.DropTable(
            name: "attempt_count");
    }
}
