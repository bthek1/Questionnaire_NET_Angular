using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FormBuilder.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFormEventChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "event_gaps",
                table: "forms",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "events_match",
                table: "forms",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "event_gaps",
                table: "forms");

            migrationBuilder.DropColumn(
                name: "events_match",
                table: "forms");
        }
    }
}
