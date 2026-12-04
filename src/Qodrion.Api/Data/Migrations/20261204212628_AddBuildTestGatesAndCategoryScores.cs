using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddBuildTestGatesAndCategoryScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BuildTestResultJson",
                table: "ScanRuns",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "CategoryScoresJson",
                table: "RiskScores",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GatesJson",
                table: "RiskScores",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BuildTestResultJson",
                table: "ScanRuns");

            migrationBuilder.DropColumn(
                name: "CategoryScoresJson",
                table: "RiskScores");

            migrationBuilder.DropColumn(
                name: "GatesJson",
                table: "RiskScores");
        }
    }
}
