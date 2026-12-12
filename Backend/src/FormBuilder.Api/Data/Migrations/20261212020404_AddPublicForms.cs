using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPublicForms : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "is_public",
                table: "forms",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "is_public_response",
                table: "forms",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "is_public",
                table: "forms");

            migrationBuilder.DropColumn(
                name: "is_public_response",
                table: "forms");
        }
    }
}
