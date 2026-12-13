using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTenants : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_battery_types_asp_net_users_owner_id",
                table: "battery_types");

            migrationBuilder.DropForeignKey(
                name: "fk_form_types_asp_net_users_owner_id",
                table: "form_types");

            migrationBuilder.RenameColumn(
                name: "owner_id",
                table: "form_types",
                newName: "tenant_id");

            migrationBuilder.RenameIndex(
                name: "ix_form_types_owner_id",
                table: "form_types",
                newName: "ix_form_types_tenant_id");

            migrationBuilder.RenameColumn(
                name: "owner_id",
                table: "battery_types",
                newName: "tenant_id");

            migrationBuilder.RenameIndex(
                name: "ix_battery_types_owner_id",
                table: "battery_types",
                newName: "ix_battery_types_tenant_id");

            migrationBuilder.AddColumn<Guid>(
                name: "tenant_id",
                table: "asp_net_users",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "tenants",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    updated_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("pk_tenants", x => x.id);
                });

            // One tenant per user, with the id of the user: every renamed owner_id is then
            // already the id of the right tenant.
            migrationBuilder.Sql("""
                INSERT INTO tenants (id, name, created_at, updated_at)
                SELECT id, coalesce(email, ''), now(), now() FROM asp_net_users;
                UPDATE asp_net_users SET tenant_id = id;
                """);

            migrationBuilder.AlterColumn<Guid>(
                name: "tenant_id",
                table: "asp_net_users",
                type: "uuid",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uuid",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_asp_net_users_tenant_id",
                table: "asp_net_users",
                column: "tenant_id");

            migrationBuilder.AddForeignKey(
                name: "fk_asp_net_users_tenants_tenant_id",
                table: "asp_net_users",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_battery_types_tenants_tenant_id",
                table: "battery_types",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "fk_form_types_tenants_tenant_id",
                table: "form_types",
                column: "tenant_id",
                principalTable: "tenants",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_asp_net_users_tenants_tenant_id",
                table: "asp_net_users");

            migrationBuilder.DropForeignKey(
                name: "fk_battery_types_tenants_tenant_id",
                table: "battery_types");

            migrationBuilder.DropForeignKey(
                name: "fk_form_types_tenants_tenant_id",
                table: "form_types");

            // A type had one user. With several users in a tenant, one of them gets all its types.
            migrationBuilder.Sql("""
                UPDATE form_types t SET tenant_id = (SELECT u.id FROM asp_net_users u WHERE u.tenant_id = t.tenant_id ORDER BY u.id LIMIT 1);
                UPDATE battery_types t SET tenant_id = (SELECT u.id FROM asp_net_users u WHERE u.tenant_id = t.tenant_id ORDER BY u.id LIMIT 1);
                """);

            migrationBuilder.DropTable(
                name: "tenants");

            migrationBuilder.DropIndex(
                name: "ix_asp_net_users_tenant_id",
                table: "asp_net_users");

            migrationBuilder.DropColumn(
                name: "tenant_id",
                table: "asp_net_users");

            migrationBuilder.RenameColumn(
                name: "tenant_id",
                table: "form_types",
                newName: "owner_id");

            migrationBuilder.RenameIndex(
                name: "ix_form_types_tenant_id",
                table: "form_types",
                newName: "ix_form_types_owner_id");

            migrationBuilder.RenameColumn(
                name: "tenant_id",
                table: "battery_types",
                newName: "owner_id");

            migrationBuilder.RenameIndex(
                name: "ix_battery_types_tenant_id",
                table: "battery_types",
                newName: "ix_battery_types_owner_id");

            migrationBuilder.AddForeignKey(
                name: "fk_battery_types_asp_net_users_owner_id",
                table: "battery_types",
                column: "owner_id",
                principalTable: "asp_net_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "fk_form_types_asp_net_users_owner_id",
                table: "form_types",
                column: "owner_id",
                principalTable: "asp_net_users",
                principalColumn: "id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
