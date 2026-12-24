using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ArchitectPortal.Data.Migrations
{
    /// <inheritdoc />
    public partial class DesignInformation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ARCHITECT_CONTACT",
                table: "ARCH_REQUEST",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ARCHITECT_NAME",
                table: "ARCH_REQUEST",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DESIGN_PROCESS",
                table: "ARCH_REQUEST",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "DESIGN_TYPE",
                table: "ARCH_REQUEST",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<string>(
                name: "ENGINEER_FIRM",
                table: "ARCH_REQUEST",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ENGINEER_NAME",
                table: "ARCH_REQUEST",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NATURE_OF_CONSTRUCTION",
                table: "ARCH_REQUEST",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OPTIONAL_FEATURES",
                table: "ARCH_REQUEST",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "URGENCY",
                table: "ARCH_REQUEST",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "DISCIPLINE",
                table: "ARCH_DRAWING",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "OUT_OF_HOUSE_ONLY",
                table: "ARCH_DOCUMENT_TYPE",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ARCHITECT_CONTACT",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "ARCHITECT_NAME",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "DESIGN_PROCESS",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "DESIGN_TYPE",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "ENGINEER_FIRM",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "ENGINEER_NAME",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "NATURE_OF_CONSTRUCTION",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "OPTIONAL_FEATURES",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "URGENCY",
                table: "ARCH_REQUEST");

            migrationBuilder.DropColumn(
                name: "DISCIPLINE",
                table: "ARCH_DRAWING");

            migrationBuilder.DropColumn(
                name: "OUT_OF_HOUSE_ONLY",
                table: "ARCH_DOCUMENT_TYPE");
        }
    }
}
