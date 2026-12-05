using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dashboard.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddRecipeStrataDials : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AnthropicThinking",
                table: "recipes",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "EffortPosition",
                table: "recipes",
                type: "character varying(50)",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "EngineSilenceSeconds",
                table: "recipes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "FitMaxTokens",
                table: "recipes",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IdleUnloadSeconds",
                table: "recipes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "LazyLoad",
                table: "recipes",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "MinP",
                table: "recipes",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ModelAlias",
                table: "recipes",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "Mtp",
                table: "recipes",
                type: "boolean",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ReasoningBudgetTokens",
                table: "recipes",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "Temperature",
                table: "recipes",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "TopK",
                table: "recipes",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<double>(
                name: "TopP",
                table: "recipes",
                type: "double precision",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "VramReserveMib",
                table: "recipes",
                type: "integer",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AnthropicThinking",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "EffortPosition",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "EngineSilenceSeconds",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "FitMaxTokens",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "IdleUnloadSeconds",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "LazyLoad",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "MinP",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "ModelAlias",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "Mtp",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "ReasoningBudgetTokens",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "Temperature",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "TopK",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "TopP",
                table: "recipes");

            migrationBuilder.DropColumn(
                name: "VramReserveMib",
                table: "recipes");
        }
    }
}
