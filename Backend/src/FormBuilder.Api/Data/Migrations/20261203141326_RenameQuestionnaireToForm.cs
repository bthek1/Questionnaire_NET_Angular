using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    // Renames only. EF would drop and re-add every key and foreign key, which
    // rebuilds their indexes and re-checks every row. Postgres renames a
    // constraint in place, and renaming a primary or unique key renames its index.
    /// <inheritdoc />
    public partial class RenameQuestionnaireToForm : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "questionnaires_questionnairetype", newName: "forms_formtype");
            migrationBuilder.RenameTable(name: "questionnaires_questionnaire", newName: "forms_form");
            migrationBuilder.RenameTable(name: "questionnaires_batterytype", newName: "forms_batterytype");
            migrationBuilder.RenameTable(name: "questionnaires_battery", newName: "forms_battery");

            migrationBuilder.RenameColumn(name: "questionnaire_json", table: "forms_formtype", newName: "form_json");
            migrationBuilder.RenameColumn(name: "questionnaire_type_id", table: "forms_form", newName: "form_type_id");
            migrationBuilder.RenameColumn(name: "questionnaire_json_snapshot", table: "forms_form", newName: "form_json_snapshot");
            migrationBuilder.RenameColumn(name: "questionnaire_type_ids", table: "forms_batterytype", newName: "form_type_ids");

            migrationBuilder.RenameIndex(name: "questionnaires_questionnaire_questionnaire_type_id_4709d858", table: "forms_form", newName: "forms_form_form_type_id");
            migrationBuilder.RenameIndex(name: "questionnaires_questionnaire_battery_id_fb04baeb", table: "forms_form", newName: "forms_form_battery_id");
            migrationBuilder.RenameIndex(name: "questionnaires_battery_battery_type_id_8895d766", table: "forms_battery", newName: "forms_battery_battery_type_id");

            migrationBuilder.Sql("""ALTER TABLE "forms_formtype" RENAME CONSTRAINT "questionnaires_questionnairetype_pkey" TO "forms_formtype_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_batterytype" RENAME CONSTRAINT "questionnaires_batterytype_pkey" TO "forms_batterytype_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_battery" RENAME CONSTRAINT "questionnaires_battery_pkey" TO "forms_battery_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_battery" RENAME CONSTRAINT "questionnaires_battery_share_token_key" TO "forms_battery_share_token_key";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_battery" RENAME CONSTRAINT "questionnaires_batte_battery_type_id_8895d766_fk_questionn" TO "forms_battery_battery_type_id_fk";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_form" RENAME CONSTRAINT "questionnaires_questionnaire_pkey" TO "forms_form_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_form" RENAME CONSTRAINT "questionnaires_questionnaire_share_token_key" TO "forms_form_share_token_key";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_form" RENAME CONSTRAINT "questionnaires_questionnaire_battery_order_check" TO "forms_form_battery_order_check";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_form" RENAME CONSTRAINT "questionnaires_quest_questionnaire_type_i_4709d858_fk_questionn" TO "forms_form_form_type_id_fk";""");
            migrationBuilder.Sql("""ALTER TABLE "forms_form" RENAME CONSTRAINT "questionnaires_quest_battery_id_fb04baeb_fk_questionn" TO "forms_form_battery_id_fk";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "forms_battery", newName: "questionnaires_battery");
            migrationBuilder.RenameTable(name: "forms_batterytype", newName: "questionnaires_batterytype");
            migrationBuilder.RenameTable(name: "forms_form", newName: "questionnaires_questionnaire");
            migrationBuilder.RenameTable(name: "forms_formtype", newName: "questionnaires_questionnairetype");

            migrationBuilder.RenameColumn(name: "form_type_ids", table: "questionnaires_batterytype", newName: "questionnaire_type_ids");
            migrationBuilder.RenameColumn(name: "form_json_snapshot", table: "questionnaires_questionnaire", newName: "questionnaire_json_snapshot");
            migrationBuilder.RenameColumn(name: "form_type_id", table: "questionnaires_questionnaire", newName: "questionnaire_type_id");
            migrationBuilder.RenameColumn(name: "form_json", table: "questionnaires_questionnairetype", newName: "questionnaire_json");

            migrationBuilder.RenameIndex(name: "forms_battery_battery_type_id", table: "questionnaires_battery", newName: "questionnaires_battery_battery_type_id_8895d766");
            migrationBuilder.RenameIndex(name: "forms_form_battery_id", table: "questionnaires_questionnaire", newName: "questionnaires_questionnaire_battery_id_fb04baeb");
            migrationBuilder.RenameIndex(name: "forms_form_form_type_id", table: "questionnaires_questionnaire", newName: "questionnaires_questionnaire_questionnaire_type_id_4709d858");

            migrationBuilder.Sql("""ALTER TABLE "questionnaires_questionnaire" RENAME CONSTRAINT "forms_form_battery_id_fk" TO "questionnaires_quest_battery_id_fb04baeb_fk_questionn";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_questionnaire" RENAME CONSTRAINT "forms_form_form_type_id_fk" TO "questionnaires_quest_questionnaire_type_i_4709d858_fk_questionn";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_questionnaire" RENAME CONSTRAINT "forms_form_battery_order_check" TO "questionnaires_questionnaire_battery_order_check";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_questionnaire" RENAME CONSTRAINT "forms_form_share_token_key" TO "questionnaires_questionnaire_share_token_key";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_questionnaire" RENAME CONSTRAINT "forms_form_pkey" TO "questionnaires_questionnaire_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_battery" RENAME CONSTRAINT "forms_battery_battery_type_id_fk" TO "questionnaires_batte_battery_type_id_8895d766_fk_questionn";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_battery" RENAME CONSTRAINT "forms_battery_share_token_key" TO "questionnaires_battery_share_token_key";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_battery" RENAME CONSTRAINT "forms_battery_pkey" TO "questionnaires_battery_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_batterytype" RENAME CONSTRAINT "forms_batterytype_pkey" TO "questionnaires_batterytype_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "questionnaires_questionnairetype" RENAME CONSTRAINT "forms_formtype_pkey" TO "questionnaires_questionnairetype_pkey";""");
        }
    }
}
