using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuestionnaireBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "questionnaires_batterytype",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    description = table.Column<string>(type: "text", nullable: true),
                    questionnaire_type_ids = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("questionnaires_batterytype_pkey", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "questionnaires_questionnairetype",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    owner_id = table.Column<int>(type: "integer", nullable: true),
                    title = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    questionnaire_json = table.Column<string>(type: "jsonb", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("questionnaires_questionnairetype_pkey", x => x.id);
                });

            migrationBuilder.CreateTable(
                name: "questionnaires_battery",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    battery_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    share_token = table.Column<Guid>(type: "uuid", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("questionnaires_battery_pkey", x => x.id);
                    table.UniqueConstraint("questionnaires_battery_share_token_key", x => x.share_token);
                    table.ForeignKey(
                        name: "questionnaires_batte_battery_type_id_8895d766_fk_questionn",
                        column: x => x.battery_type_id,
                        principalTable: "questionnaires_batterytype",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "questionnaires_questionnaire",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    questionnaire_type_id = table.Column<Guid>(type: "uuid", nullable: false),
                    battery_id = table.Column<Guid>(type: "uuid", nullable: true),
                    battery_order = table.Column<int>(type: "integer", nullable: true),
                    name = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: false),
                    share_token = table.Column<Guid>(type: "uuid", nullable: false),
                    answers_json = table.Column<string>(type: "jsonb", nullable: false),
                    questionnaire_json_snapshot = table.Column<string>(type: "jsonb", nullable: false),
                    metrics_json = table.Column<string>(type: "jsonb", nullable: false),
                    submitted_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("questionnaires_questionnaire_pkey", x => x.id);
                    table.UniqueConstraint("questionnaires_questionnaire_share_token_key", x => x.share_token);
                    table.CheckConstraint("questionnaires_questionnaire_battery_order_check", "battery_order >= 0");
                    table.ForeignKey(
                        name: "questionnaires_quest_battery_id_fb04baeb_fk_questionn",
                        column: x => x.battery_id,
                        principalTable: "questionnaires_battery",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "questionnaires_quest_questionnaire_type_i_4709d858_fk_questionn",
                        column: x => x.questionnaire_type_id,
                        principalTable: "questionnaires_questionnairetype",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "questionnaires_battery_battery_type_id_8895d766",
                table: "questionnaires_battery",
                column: "battery_type_id");

            migrationBuilder.CreateIndex(
                name: "questionnaires_batterytype_owner_id_37d17dd4",
                table: "questionnaires_batterytype",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "questionnaires_questionnaire_battery_id_fb04baeb",
                table: "questionnaires_questionnaire",
                column: "battery_id");

            migrationBuilder.CreateIndex(
                name: "questionnaires_questionnaire_questionnaire_type_id_4709d858",
                table: "questionnaires_questionnaire",
                column: "questionnaire_type_id");

            migrationBuilder.CreateIndex(
                name: "questionnaires_questionnairetype_owner_id_33ca2bd1",
                table: "questionnaires_questionnairetype",
                column: "owner_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "questionnaires_questionnaire");

            migrationBuilder.DropTable(
                name: "questionnaires_battery");

            migrationBuilder.DropTable(
                name: "questionnaires_questionnairetype");

            migrationBuilder.DropTable(
                name: "questionnaires_batterytype");
        }
    }
}
