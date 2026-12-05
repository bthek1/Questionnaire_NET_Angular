using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    // Moves from the Django app_model names (forms_formtype, forms_form_pkey) to
    // the snake case convention names (form_types, pk_form_types). Renames only,
    // for the same reason as RenameQuestionnaireToForm: EF would drop and re-add
    // every key, which rebuilds the indexes and re-checks every row.
    /// <inheritdoc />
    public partial class RenameTablesToDotNetNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameTable(name: "forms_formtype", newName: "form_types");
            migrationBuilder.RenameTable(name: "forms_form", newName: "forms");
            migrationBuilder.RenameTable(name: "forms_batterytype", newName: "battery_types");
            migrationBuilder.RenameTable(name: "forms_battery", newName: "batteries");

            migrationBuilder.RenameIndex(name: "forms_form_form_type_id", table: "forms", newName: "ix_forms_form_type_id");
            migrationBuilder.RenameIndex(name: "forms_form_battery_id", table: "forms", newName: "ix_forms_battery_id");
            migrationBuilder.RenameIndex(name: "forms_battery_battery_type_id", table: "batteries", newName: "ix_batteries_battery_type_id");

            migrationBuilder.Sql("""ALTER TABLE "form_types" RENAME CONSTRAINT "forms_formtype_pkey" TO "pk_form_types";""");
            migrationBuilder.Sql("""ALTER TABLE "battery_types" RENAME CONSTRAINT "forms_batterytype_pkey" TO "pk_battery_types";""");
            migrationBuilder.Sql("""ALTER TABLE "batteries" RENAME CONSTRAINT "forms_battery_pkey" TO "pk_batteries";""");
            migrationBuilder.Sql("""ALTER TABLE "batteries" RENAME CONSTRAINT "forms_battery_share_token_key" TO "ak_batteries_share_token";""");
            migrationBuilder.Sql("""ALTER TABLE "batteries" RENAME CONSTRAINT "forms_battery_battery_type_id_fk" TO "fk_batteries_battery_types_battery_type_id";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "forms_form_pkey" TO "pk_forms";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "forms_form_share_token_key" TO "ak_forms_share_token";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "forms_form_battery_order_check" TO "ck_forms_battery_order";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "forms_form_form_type_id_fk" TO "fk_forms_form_types_form_type_id";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "forms_form_battery_id_fk" TO "fk_forms_batteries_battery_id";""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "fk_forms_batteries_battery_id" TO "forms_form_battery_id_fk";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "fk_forms_form_types_form_type_id" TO "forms_form_form_type_id_fk";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "ck_forms_battery_order" TO "forms_form_battery_order_check";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "ak_forms_share_token" TO "forms_form_share_token_key";""");
            migrationBuilder.Sql("""ALTER TABLE "forms" RENAME CONSTRAINT "pk_forms" TO "forms_form_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "batteries" RENAME CONSTRAINT "fk_batteries_battery_types_battery_type_id" TO "forms_battery_battery_type_id_fk";""");
            migrationBuilder.Sql("""ALTER TABLE "batteries" RENAME CONSTRAINT "ak_batteries_share_token" TO "forms_battery_share_token_key";""");
            migrationBuilder.Sql("""ALTER TABLE "batteries" RENAME CONSTRAINT "pk_batteries" TO "forms_battery_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "battery_types" RENAME CONSTRAINT "pk_battery_types" TO "forms_batterytype_pkey";""");
            migrationBuilder.Sql("""ALTER TABLE "form_types" RENAME CONSTRAINT "pk_form_types" TO "forms_formtype_pkey";""");

            migrationBuilder.RenameIndex(name: "ix_batteries_battery_type_id", table: "batteries", newName: "forms_battery_battery_type_id");
            migrationBuilder.RenameIndex(name: "ix_forms_battery_id", table: "forms", newName: "forms_form_battery_id");
            migrationBuilder.RenameIndex(name: "ix_forms_form_type_id", table: "forms", newName: "forms_form_form_type_id");

            migrationBuilder.RenameTable(name: "batteries", newName: "forms_battery");
            migrationBuilder.RenameTable(name: "battery_types", newName: "forms_batterytype");
            migrationBuilder.RenameTable(name: "forms", newName: "forms_form");
            migrationBuilder.RenameTable(name: "form_types", newName: "forms_formtype");
        }
    }
}
