using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "owner_id",
                table: "form_types",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "owner_id",
                table: "battery_types",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "ix_form_types_owner_id",
                table: "form_types",
                column: "owner_id");

            migrationBuilder.CreateIndex(
                name: "ix_battery_types_owner_id",
                table: "battery_types",
                column: "owner_id");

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

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "fk_battery_types_asp_net_users_owner_id",
                table: "battery_types");

            migrationBuilder.DropForeignKey(
                name: "fk_form_types_asp_net_users_owner_id",
                table: "form_types");

            migrationBuilder.DropIndex(
                name: "ix_form_types_owner_id",
                table: "form_types");

            migrationBuilder.DropIndex(
                name: "ix_battery_types_owner_id",
                table: "battery_types");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "form_types");

            migrationBuilder.DropColumn(
                name: "owner_id",
                table: "battery_types");
        }
    }
}
