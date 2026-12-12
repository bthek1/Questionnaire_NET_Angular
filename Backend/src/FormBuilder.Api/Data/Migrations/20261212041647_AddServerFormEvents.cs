using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddServerFormEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<int>(
                name: "seq",
                table: "form_events",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.CreateIndex(
                name: "ix_form_events_form_id_type",
                table: "form_events",
                columns: new[] { "form_id", "type" },
                unique: true,
                filter: "seq IS NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_form_events_server_type",
                table: "form_events",
                sql: "(seq IS NULL) = (type IN ('created', 'submitted'))");

            // Existing forms get the same events, at the times the form row already holds.
            migrationBuilder.Sql("""
                INSERT INTO form_events (form_id, type, payload_json, client_at, server_at)
                SELECT id, 'created', '{}'::jsonb, created_at, created_at FROM forms
                UNION ALL
                SELECT id, 'submitted', '{}'::jsonb, submitted_at, submitted_at FROM forms WHERE submitted_at IS NOT NULL
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "ix_form_events_form_id_type",
                table: "form_events");

            migrationBuilder.DropCheckConstraint(
                name: "ck_form_events_server_type",
                table: "form_events");

            migrationBuilder.Sql("DELETE FROM form_events WHERE seq IS NULL");

            migrationBuilder.AlterColumn<int>(
                name: "seq",
                table: "form_events",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);
        }
    }
}
