using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace QuestionnaireBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class DropDjangoLeftovers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "questionnaires_questionnairetype_owner_id_33ca2bd1",
                table: "questionnaires_questionnairetype");

            migrationBuilder.DropIndex(
                name: "questionnaires_batterytype_owner_id_37d17dd4",
                table: "questionnaires_batterytype");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "questionnaires_questionnairetype");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "questionnaires_batterytype");

            // Tables of Django's admin, auth, sessions and migration history. Only a
            // database Django built has them. Down does not restore them.
            migrationBuilder.Sql("""
                DROP TABLE IF EXISTS
                    django_admin_log, django_session, django_migrations,
                    auth_user_user_permissions, auth_user_groups, auth_group_permissions,
                    auth_permission, auth_group, auth_user, django_content_type
                CASCADE;
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "owner_id",
                table: "questionnaires_questionnairetype",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "owner_id",
                table: "questionnaires_batterytype",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "questionnaires_questionnairetype_owner_id_33ca2bd1",
                table: "questionnaires_questionnairetype",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "questionnaires_batterytype_owner_id_37d17dd4",
                table: "questionnaires_batterytype",
                column: "owner_id");
        }
    }
}
