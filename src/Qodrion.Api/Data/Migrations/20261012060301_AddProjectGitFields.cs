using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddProjectGitFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "LocalPathHash",
                table: "Projects",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true,
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128);

            migrationBuilder.AddColumn<Guid>(
                name: "GitCredentialId",
                table: "Projects",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GitProvider",
                table: "Projects",
                type: "character varying(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GitRepoUrlHash",
                table: "Projects",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Projects_GitCredentialId",
                table: "Projects",
                column: "GitCredentialId");

            migrationBuilder.AddForeignKey(
                name: "FK_Projects_TenantGitCredentials_GitCredentialId",
                table: "Projects",
                column: "GitCredentialId",
                principalTable: "TenantGitCredentials",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Projects_TenantGitCredentials_GitCredentialId",
                table: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_Projects_GitCredentialId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "GitCredentialId",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "GitProvider",
                table: "Projects");

            migrationBuilder.DropColumn(
                name: "GitRepoUrlHash",
                table: "Projects");

            migrationBuilder.AlterColumn<string>(
                name: "LocalPathHash",
                table: "Projects",
                type: "character varying(128)",
                maxLength: 128,
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "character varying(128)",
                oldMaxLength: 128,
                oldNullable: true);
        }
    }
}
