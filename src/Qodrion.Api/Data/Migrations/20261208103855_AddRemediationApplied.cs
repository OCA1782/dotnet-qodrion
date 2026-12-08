using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRemediationApplied : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "AppliedAtUtc",
                table: "RemediationPlans",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AppliedBranch",
                table: "RemediationPlans",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "AppliedByUserId",
                table: "RemediationPlans",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AppliedCommitRef",
                table: "RemediationPlans",
                type: "character varying(200)",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "AppliedNote",
                table: "RemediationPlans",
                type: "character varying(1000)",
                maxLength: 1000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AppliedAtUtc",
                table: "RemediationPlans");

            migrationBuilder.DropColumn(
                name: "AppliedBranch",
                table: "RemediationPlans");

            migrationBuilder.DropColumn(
                name: "AppliedByUserId",
                table: "RemediationPlans");

            migrationBuilder.DropColumn(
                name: "AppliedCommitRef",
                table: "RemediationPlans");

            migrationBuilder.DropColumn(
                name: "AppliedNote",
                table: "RemediationPlans");
        }
    }
}
