using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddPatchRunBuildOutcomeAndBranchSuggestion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BranchSuggestion",
                table: "PatchRuns",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BuildOutcome",
                table: "PatchRuns",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BranchSuggestion",
                table: "PatchRuns");

            migrationBuilder.DropColumn(
                name: "BuildOutcome",
                table: "PatchRuns");
        }
    }
}
