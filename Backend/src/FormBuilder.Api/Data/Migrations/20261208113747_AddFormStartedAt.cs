using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormStartedAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "started_at",
                table: "forms",
                type: "timestamp with time zone",
                nullable: true);

            // Forms that already have a log started when their first event reached the server.
            migrationBuilder.Sql("""
                UPDATE forms f SET started_at = e.first_at
                FROM (SELECT form_id, min(server_at) AS first_at FROM form_events GROUP BY form_id) e
                WHERE e.form_id = f.id
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "started_at",
                table: "forms");
        }
    }
}
