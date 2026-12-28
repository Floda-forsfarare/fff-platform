using System;
using System.Collections.Generic;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Fff.Platform.Migrations;

/// <inheritdoc />
public partial class _20261228083733_Initial : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "fault_report",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                reference = table.Column<string>(type: "text", nullable: false),
                what = table.Column<string>(type: "text", nullable: false),
                description = table.Column<string>(type: "text", nullable: false),
                photo_urls = table.Column<List<string>>(type: "text[]", nullable: false),
                name = table.Column<string>(type: "text", nullable: true),
                email = table.Column<string>(type: "text", nullable: true),
                listed = table.Column<bool>(type: "boolean", nullable: false),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                in_sheet_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                alerted_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_fault_report", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "job_lease",
            columns: table => new
            {
                name = table.Column<string>(type: "text", nullable: false),
                until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_job_lease", x => x.name);
            });

        migrationBuilder.CreateTable(
            name: "outbox_mail",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false),
                to = table.Column<string>(type: "text", nullable: false),
                template = table.Column<string>(type: "text", nullable: false),
                payload = table.Column<string>(type: "jsonb", nullable: false),
                status = table.Column<string>(type: "text", nullable: false),
                attempts = table.Column<int>(type: "integer", nullable: false),
                last_error = table.Column<string>(type: "text", nullable: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                sent_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                next_attempt_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_outbox_mail", x => x.id);
            });

        migrationBuilder.CreateIndex(
            name: "fault_report_not_in_sheet",
            table: "fault_report",
            column: "created_at",
            filter: "in_sheet_at is null");

        migrationBuilder.CreateIndex(
            name: "IX_fault_report_reference",
            table: "fault_report",
            column: "reference",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "outbox_mail_due",
            table: "outbox_mail",
            column: "next_attempt_at",
            filter: "status in ('Pending', 'Sending')");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "fault_report");

        migrationBuilder.DropTable(
            name: "job_lease");

        migrationBuilder.DropTable(
            name: "outbox_mail");
    }
}
