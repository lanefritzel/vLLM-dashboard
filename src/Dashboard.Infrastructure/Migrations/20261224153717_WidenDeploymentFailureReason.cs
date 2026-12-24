using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Dashboard.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class WidenDeploymentFailureReason : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_deployments_failure_reason",
                table: "deployments");

            migrationBuilder.AlterColumn<string>(
                name: "FailureReason",
                table: "deployments",
                type: "character varying(40)",
                maxLength: 40,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(20)",
                oldMaxLength: 20,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_deployments_failure_reason",
                table: "deployments",
                sql: "\"FailureReason\" IN ('process_exited','health_timeout','bad_args','out_of_memory','xenithium_console_auth_failed','xenithium_console_unreachable')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "ck_deployments_failure_reason",
                table: "deployments");

            migrationBuilder.AlterColumn<string>(
                name: "FailureReason",
                table: "deployments",
                type: "character varying(20)",
                maxLength: 20,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(40)",
                oldMaxLength: 40,
                oldNullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "ck_deployments_failure_reason",
                table: "deployments",
                sql: "\"FailureReason\" IN ('process_exited','health_timeout','bad_args','out_of_memory')");
        }
    }
}
