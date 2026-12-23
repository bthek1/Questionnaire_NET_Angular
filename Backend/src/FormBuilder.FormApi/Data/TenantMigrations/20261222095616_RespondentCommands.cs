using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.FormApi.Data.TenantMigrations
{
    /// <inheritdoc />
    public partial class RespondentCommands : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "user_id",
                table: "command_log",
                type: "uuid",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uuid");

            migrationBuilder.AddColumn<DateTime>(
                name: "client_at",
                table: "command_log",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "payload_json",
                table: "command_log",
                type: "jsonb",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "seq",
                table: "command_log",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "visitor_id",
                table: "command_log",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_command_log_entity_id_seq",
                table: "command_log",
                columns: new[] { "entity_id", "seq" },
                unique: true,
                filter: "seq IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "ck_command_log_respondent",
                table: "command_log",
                sql: "(seq IS NULL) = (payload_json IS NULL) AND (seq IS NULL) = (client_at IS NULL)");

            migrationBuilder.AddCheckConstraint(
                name: "ck_command_log_seq",
                table: "command_log",
                sql: "seq >= 0");

            // Issue #31: a copy of form_events. Respondent events become respondent commands with
            // their seq; a submitted event becomes the SubmitForm row; a created event becomes a
            // CreateForm row unless an owner's CreateForm row is already there. The ids are
            // version 7 from server_at (Postgres 16 has no uuidv7()), so they keep time order.
            migrationBuilder.Sql("""
                INSERT INTO command_log (id, tenant_id, at, user_id, visitor_id, command, entity, entity_id,
                                         action, label, changes_json, seq, client_at, payload_json)
                SELECT encode(set_bit(set_bit(overlay(uuid_send(gen_random_uuid())
                           PLACING substring(int8send(floor(extract(epoch FROM e.server_at) * 1000)::bigint) FROM 3)
                           FROM 1 FOR 6), 52, 1), 53, 1), 'hex')::uuid,
                       t.tenant_id, e.server_at, NULL, e.visitor_id,
                       CASE e.type
                           WHEN 'started' THEN 'StartForm' WHEN 'value_changed' THEN 'ChangeAnswer'
                           WHEN 'page_changed' THEN 'ChangePage' WHEN 'jumped' THEN 'JumpTo'
                           WHEN 'completed' THEN 'CompleteForm' WHEN 'opened' THEN 'OpenForm'
                           WHEN 'closed' THEN 'CloseForm' WHEN 'submitted' THEN 'SubmitForm'
                           WHEN 'created' THEN 'CreateForm' END,
                       'form', e.form_id,
                       CASE WHEN e.seq IS NOT NULL THEN 'recorded' WHEN e.type = 'created' THEN 'created' ELSE 'updated' END,
                       f.name,
                       CASE WHEN e.type = 'submitted' THEN '{"answers":{},"metrics":{}}' ELSE '{}' END::jsonb,
                       e.seq,
                       CASE WHEN e.seq IS NOT NULL THEN e.client_at END,
                       CASE WHEN e.seq IS NOT NULL THEN e.payload_json END
                FROM form_events AS e
                JOIN forms AS f ON f.id = e.form_id
                JOIN form_types AS t ON t.id = f.form_type_id
                WHERE NOT (e.type = 'created' AND EXISTS (
                    SELECT 1 FROM command_log AS c
                    WHERE c.entity = 'form' AND c.entity_id = e.form_id AND c.action = 'created'));
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // form_events still holds every row, and user_id is required again below.
            migrationBuilder.Sql("DELETE FROM command_log WHERE user_id IS NULL;");

            migrationBuilder.DropIndex(
                name: "ix_command_log_entity_id_seq",
                table: "command_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_command_log_respondent",
                table: "command_log");

            migrationBuilder.DropCheckConstraint(
                name: "ck_command_log_seq",
                table: "command_log");

            migrationBuilder.DropColumn(
                name: "client_at",
                table: "command_log");

            migrationBuilder.DropColumn(
                name: "payload_json",
                table: "command_log");

            migrationBuilder.DropColumn(
                name: "seq",
                table: "command_log");

            migrationBuilder.DropColumn(
                name: "visitor_id",
                table: "command_log");

            migrationBuilder.AlterColumn<Guid>(
                name: "user_id",
                table: "command_log",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);
        }
    }
}
