using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddTenantGitCredentialHost : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Host",
                table: "TenantGitCredentials",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Host",
                table: "TenantGitCredentials");
        }
    }
}
