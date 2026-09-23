using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddRawAnalyzerOutput : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RawAnalyzerOutputs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ScanRunId = table.Column<Guid>(type: "uuid", nullable: false),
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    RawFindingsJson = table.Column<string>(type: "text", nullable: false),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RawAnalyzerOutputs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RawAnalyzerOutputs_ScanRuns_ScanRunId",
                        column: x => x.ScanRunId,
                        principalTable: "ScanRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RawAnalyzerOutputs_Tenants_TenantId",
                        column: x => x.TenantId,
                        principalTable: "Tenants",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RawAnalyzerOutputs_CreatedAtUtc",
                table: "RawAnalyzerOutputs",
                column: "CreatedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_RawAnalyzerOutputs_ScanRunId",
                table: "RawAnalyzerOutputs",
                column: "ScanRunId");

            migrationBuilder.CreateIndex(
                name: "IX_RawAnalyzerOutputs_TenantId",
                table: "RawAnalyzerOutputs",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RawAnalyzerOutputs");
        }
    }
}
