using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dashboard.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRecipeXenithiumFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "XenithiumContext",
                table: "recipes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "XenithiumKvDtype",
                table: "recipes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "XenithiumKvPoolTokens",
                table: "recipes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "XenithiumServedName",
                table: "recipes",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "XenithiumSlots",
                table: "recipes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "XenithiumTp",
                table: "recipes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "XenithiumVision",
                table: "recipes",
                type: "boolean",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "XenithiumContext",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "XenithiumKvDtype",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "XenithiumKvPoolTokens",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "XenithiumServedName",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "XenithiumSlots",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "XenithiumTp",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "XenithiumVision",
                table: "recipes");
        }
    }
}
