using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RenameTablesToDotNetNames : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "forms_battery_battery_type_id_fk",
                table: "forms_battery");

            migrationBuilder.DropForeignKey(
                name: "forms_form_battery_id_fk",
                table: "forms_form");

            migrationBuilder.DropForeignKey(
                name: "forms_form_form_type_id_fk",
                table: "forms_form");

            migrationBuilder.DropPrimaryKey(
                name: "forms_formtype_pkey",
                table: "forms_formtype");

            migrationBuilder.DropPrimaryKey(
                name: "forms_form_pkey",
                table: "forms_form");

            migrationBuilder.DropUniqueConstraint(
                name: "forms_form_share_token_key",
                table: "forms_form");

            migrationBuilder.DropCheckConstraint(
                name: "forms_form_battery_order_check",
                table: "forms_form");

            migrationBuilder.DropPrimaryKey(
                name: "forms_batterytype_pkey",
                table: "forms_batterytype");

            migrationBuilder.DropPrimaryKey(
                name: "forms_battery_pkey",
                table: "forms_battery");

            migrationBuilder.DropUniqueConstraint(
                name: "forms_battery_share_token_key",
                table: "forms_battery");

            migrationBuilder.RenameTable(
                name: "forms_formtype",
                newName: "form_types");

            migrationBuilder.RenameTable(
                name: "forms_form",
                newName: "forms");

            migrationBuilder.RenameTable(
                name: "forms_batterytype",
                newName: "battery_types");

            migrationBuilder.RenameTable(
                name: "forms_battery",
                newName: "batteries");

            migrationBuilder.RenameIndex(
                name: "forms_form_form_type_id",
                table: "forms",
                newName: "ix_forms_form_type_id");

            migrationBuilder.RenameIndex(
                name: "forms_form_battery_id",
                table: "forms",
                newName: "ix_forms_battery_id");

            migrationBuilder.RenameIndex(
                name: "forms_battery_battery_type_id",
                table: "batteries",
                newName: "ix_batteries_battery_type_id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_form_types",
                table: "form_types",
                column: "id");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_forms_share_token",
                table: "forms",
                column: "share_token");

            migrationBuilder.AddPrimaryKey(
                name: "pk_forms",
                table: "forms",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "pk_battery_types",
                table: "battery_types",
                column: "id");

            migrationBuilder.AddUniqueConstraint(
                name: "ak_batteries_share_token",
                table: "batteries",
                column: "share_token");

            migrationBuilder.AddPrimaryKey(
                name: "pk_batteries",
                table: "batteries",
                column: "id");

            migrationBuilder.AddCheckConstraint(
                name: "ck_forms_battery_order",
                table: "forms",
                sql: "battery_order >= 0");

            migrationBuilder.AddForeignKey(
                name: "fk_batteries_battery_types_battery_type_id",
                table: "batteries",
                column: "battery_type_id",
                principalTable: "battery_types",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_forms_batteries_battery_id",
                table: "forms",
                column: "battery_id",
                principalTable: "batteries",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "fk_forms_form_types_form_type_id",
                table: "forms",
                column: "form_type_id",
                principalTable: "form_types",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_batteries_battery_types_battery_type_id",
                table: "batteries");

            migrationBuilder.DropForeignKey(
                name: "fk_forms_batteries_battery_id",
                table: "forms");

            migrationBuilder.DropForeignKey(
                name: "fk_forms_form_types_form_type_id",
                table: "forms");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_forms_share_token",
                table: "forms");

            migrationBuilder.DropPrimaryKey(
                name: "pk_forms",
                table: "forms");

            migrationBuilder.DropCheckConstraint(
                name: "ck_forms_battery_order",
                table: "forms");

            migrationBuilder.DropPrimaryKey(
                name: "pk_form_types",
                table: "form_types");

            migrationBuilder.DropPrimaryKey(
                name: "pk_battery_types",
                table: "battery_types");

            migrationBuilder.DropUniqueConstraint(
                name: "ak_batteries_share_token",
                table: "batteries");

            migrationBuilder.DropPrimaryKey(
                name: "pk_batteries",
                table: "batteries");

            migrationBuilder.RenameTable(
                name: "forms",
                newName: "forms_form");

            migrationBuilder.RenameTable(
                name: "form_types",
                newName: "forms_formtype");

            migrationBuilder.RenameTable(
                name: "battery_types",
                newName: "forms_batterytype");

            migrationBuilder.RenameTable(
                name: "batteries",
                newName: "forms_battery");

            migrationBuilder.RenameIndex(
                name: "ix_forms_form_type_id",
                table: "forms_form",
                newName: "forms_form_form_type_id");

            migrationBuilder.RenameIndex(
                name: "ix_forms_battery_id",
                table: "forms_form",
                newName: "forms_form_battery_id");

            migrationBuilder.RenameIndex(
                name: "ix_batteries_battery_type_id",
                table: "forms_battery",
                newName: "forms_battery_battery_type_id");

            migrationBuilder.AddPrimaryKey(
                name: "forms_form_pkey",
                table: "forms_form",
                column: "id");

            migrationBuilder.AddUniqueConstraint(
                name: "forms_form_share_token_key",
                table: "forms_form",
                column: "share_token");

            migrationBuilder.AddPrimaryKey(
                name: "forms_formtype_pkey",
                table: "forms_formtype",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "forms_batterytype_pkey",
                table: "forms_batterytype",
                column: "id");

            migrationBuilder.AddPrimaryKey(
                name: "forms_battery_pkey",
                table: "forms_battery",
                column: "id");

            migrationBuilder.AddUniqueConstraint(
                name: "forms_battery_share_token_key",
                table: "forms_battery",
                column: "share_token");

            migrationBuilder.AddCheckConstraint(
                name: "forms_form_battery_order_check",
                table: "forms_form",
                sql: "battery_order >= 0");

            migrationBuilder.AddForeignKey(
                name: "forms_battery_battery_type_id_fk",
                table: "forms_battery",
                column: "battery_type_id",
                principalTable: "forms_batterytype",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "forms_form_battery_id_fk",
                table: "forms_form",
                column: "battery_id",
                principalTable: "forms_battery",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "forms_form_form_type_id_fk",
                table: "forms_form",
                column: "form_type_id",
                principalTable: "forms_formtype",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
