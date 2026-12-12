using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemovePublicForms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_public",
                table: "forms");

            migrationBuilder.RenameColumn(
                name: "is_public_response",
                table: "forms",
                newName: "created_by_visitor");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "created_by_visitor",
                table: "forms",
                newName: "is_public_response");

            migrationBuilder.AddColumn<bool>(
                name: "is_public",
                table: "forms",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }
    }
}
