using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fff.Platform.Migrations;

/// <inheritdoc />
public partial class _20261228084113_Membership : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "household",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reference = table.Column<string>(type: "text", nullable: false),
                season = table.Column<int>(type: "integer", nullable: false),
                plan_name = table.Column<string>(type: "text", nullable: false),
                total = table.Column<int>(type: "integer", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                in_sheet_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lines = table.Column<string>(type: "jsonb", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_household", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "payment",
            columns: table => new
            {
                checkout_id = table.Column<string>(type: "text", nullable: false),
                household_id = table.Column<Guid>(type: "uuid", nullable: false),
                amount = table.Column<int>(type: "integer", nullable: false),
                paid_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_payment", x => x.checkout_id);
                table.ForeignKey(
                    name: "FK_payment_household_household_id",
                    column: x => x.household_id,
                    principalTable: "household",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "person",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                position = table.Column<int>(type: "integer", nullable: false),
                first_name = table.Column<string>(type: "text", nullable: false),
                last_name = table.Column<string>(type: "text", nullable: false),
                birth_year = table.Column<int>(type: "integer", nullable: false),
                sealed_personnummer = table.Column<string>(type: "text", nullable: true),
                email = table.Column<string>(type: "text", nullable: true),
                phone = table.Column<string>(type: "text", nullable: true),
                guardian_name = table.Column<string>(type: "text", nullable: true),
                guardian_contact = table.Column<string>(type: "text", nullable: true),
                competition_licence = table.Column<bool>(type: "boolean", nullable: false),
                paddling_groups = table.Column<List<string>>(type: "text[]", nullable: false),
                gym_price = table.Column<int>(type: "integer", nullable: true),
                household_id = table.Column<Guid>(type: "uuid", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_person", x => x.id);
                table.ForeignKey(
                    name: "FK_person_household_household_id",
                    column: x => x.household_id,
                    principalTable: "household",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "household_not_in_sheet",
            table: "household",
            column: "paid_at",
            filter: "in_sheet_at is null");

        migrationBuilder.CreateIndex(
            name: "household_unpaid",
            table: "household",
            column: "created_at",
            filter: "paid_at is null");

        migrationBuilder.CreateIndex(
            name: "IX_payment_household_id",
            table: "payment",
            column: "household_id");

        migrationBuilder.CreateIndex(
            name: "IX_person_household_id",
            table: "person",
            column: "household_id");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "payment");

        migrationBuilder.DropTable(
            name: "person");

        migrationBuilder.DropTable(
            name: "household");
    }
}
