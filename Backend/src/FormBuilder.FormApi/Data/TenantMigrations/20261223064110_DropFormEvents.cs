using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace FormBuilder.FormApi.Data.TenantMigrations
{
    // Issue #31: command_log holds the respondent log since RespondentCommands, and nothing has
    // written form_events since Phase 4. Down refills it from command_log, the reverse of that copy.
    /// <inheritdoc />
    public partial class DropFormEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "form_events");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "form_events",
                columns: table => new
                {
                    id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    client_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    form_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_json = table.Column<string>(type: "jsonb", nullable: false),
                    seq = table.Column<int>(type: "integer", nullable: true),
                    server_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    type = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    visitor_id = table.Column<Guid>(type: "uuid", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_form_events", x => x.id);
                    table.CheckConstraint("ck_form_events_seq", "seq >= 0");
                    table.CheckConstraint("ck_form_events_server_type", "(seq IS NULL) = (type IN ('created', 'submitted'))");
                    table.ForeignKey(
                        name: "fk_form_events_forms_form_id",
                        column: x => x.form_id,
                        principalTable: "forms",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_form_events_form_id_seq",
                table: "form_events",
                columns: new[] { "form_id", "seq" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "ix_form_events_form_id_type",
                table: "form_events",
                columns: new[] { "form_id", "type" },
                unique: true,
                filter: "seq IS NULL");

            migrationBuilder.Sql("""
                INSERT INTO form_events (form_id, seq, type, payload_json, client_at, server_at, visitor_id)
                SELECT entity_id, seq,
                       CASE command WHEN 'StartForm' THEN 'started' WHEN 'ChangeAnswer' THEN 'value_changed'
                                    WHEN 'ChangePage' THEN 'page_changed' WHEN 'JumpTo' THEN 'jumped'
                                    WHEN 'CompleteForm' THEN 'completed' WHEN 'OpenForm' THEN 'opened'
                                    WHEN 'CloseForm' THEN 'closed' END,
                       payload_json, client_at, at, visitor_id
                FROM command_log WHERE seq IS NOT NULL AND entity_id IN (SELECT id FROM forms);

                INSERT INTO form_events (form_id, type, payload_json, client_at, server_at, visitor_id)
                SELECT DISTINCT ON (entity_id, command) entity_id,
                       CASE command WHEN 'CreateForm' THEN 'created' ELSE 'submitted' END, '{}', at, at, visitor_id
                FROM command_log
                WHERE ((command = 'CreateForm' AND action = 'created') OR command = 'SubmitForm')
                  AND entity_id IN (SELECT id FROM forms)
                ORDER BY entity_id, command, at;
                """);
        }
    }
}
