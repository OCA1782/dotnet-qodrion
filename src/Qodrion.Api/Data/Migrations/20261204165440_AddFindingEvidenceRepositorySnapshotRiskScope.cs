using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Qodrion.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddFindingEvidenceRepositorySnapshotRiskScope : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "SnapshotId",
                table: "ScanRuns",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ScopeId",
                table: "RiskScores",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ScopeType",
                table: "RiskScores",
                type: "character varying(50)",
                maxLength: 50,
                nullable: false,
                defaultValue: "Scan");

            migrationBuilder.AddColumn<string>(
                name: "ThresholdsJson",
                table: "RiskScores",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "FindingEvidences",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    FindingId = table.Column<Guid>(type: "uuid", nullable: false),
                    EvidenceType = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    Location = table.Column<string>(type: "character varying(1100)", maxLength: 1100, nullable: false),
                    SnippetHash = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true),
                    RedactedSnippet = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FindingEvidences", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FindingEvidences_Findings_FindingId",
                        column: x => x.FindingId,
                        principalTable: "Findings",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RepositorySnapshots",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectId = table.Column<Guid>(type: "uuid", nullable: false),
                    CommitSha = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    Branch = table.Column<string>(type: "character varying(255)", maxLength: 255, nullable: true),
                    FileCount = table.Column<int>(type: "integer", nullable: true),
                    FileHashIndexSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    ArtifactRef = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepositorySnapshots", x => x.Id);
                    table.ForeignKey(
                        name: "FK_RepositorySnapshots_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ScanRuns_SnapshotId",
                table: "ScanRuns",
                column: "SnapshotId");

            migrationBuilder.CreateIndex(
                name: "IX_RiskScores_ScopeType_ScopeId",
                table: "RiskScores",
                columns: new[] { "ScopeType", "ScopeId" });

            migrationBuilder.CreateIndex(
                name: "IX_FindingEvidences_FindingId",
                table: "FindingEvidences",
                column: "FindingId");

            migrationBuilder.CreateIndex(
                name: "IX_RepositorySnapshots_ProjectId_CreatedAtUtc",
                table: "RepositorySnapshots",
                columns: new[] { "ProjectId", "CreatedAtUtc" });

            migrationBuilder.AddForeignKey(
                name: "FK_ScanRuns_RepositorySnapshots_SnapshotId",
                table: "ScanRuns",
                column: "SnapshotId",
                principalTable: "RepositorySnapshots",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);

            // QODR-0171 — GERİ DOLDURMA: mevcut bulguların kanıtı (tip + hash + konum) yeni tabloya taşınır; raporlar artık
            // kanıtı FindingEvidences'tan okur. Kırpılmış bağlam eski kayıtlarda yoktu → NULL. gen_random_uuid() PostgreSQL 13+.
            migrationBuilder.Sql("""
                INSERT INTO "FindingEvidences" ("Id", "FindingId", "EvidenceType", "Location", "SnippetHash", "RedactedSnippet", "CreatedAtUtc")
                SELECT gen_random_uuid(), f."Id", f."EvidenceType",
                       f."FilePath" || CASE
                           WHEN f."LineStart" IS NULL THEN ''
                           WHEN f."LineEnd" IS NULL OR f."LineEnd" = f."LineStart" THEN ':' || f."LineStart"::text
                           ELSE ':' || f."LineStart"::text || '-' || f."LineEnd"::text
                       END,
                       f."EvidenceHash", NULL, f."CreatedAtUtc"
                FROM "Findings" f;
                """);

            // Mevcut risk skorları "Scan" kapsamlıdır; eşikler o gün hangi değerle hesaplandığı bilinmediğinden NULL kalır.
            migrationBuilder.Sql("""UPDATE "RiskScores" SET "ScopeId" = "ScanRunId" WHERE "ScopeId" IS NULL;""");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ScanRuns_RepositorySnapshots_SnapshotId",
                table: "ScanRuns");

            migrationBuilder.DropTable(
                name: "FindingEvidences");

            migrationBuilder.DropTable(
                name: "RepositorySnapshots");

            migrationBuilder.DropIndex(
                name: "IX_ScanRuns_SnapshotId",
                table: "ScanRuns");

            migrationBuilder.DropIndex(
                name: "IX_RiskScores_ScopeType_ScopeId",
                table: "RiskScores");

            migrationBuilder.DropColumn(
                name: "SnapshotId",
                table: "ScanRuns");

            migrationBuilder.DropColumn(
                name: "ScopeId",
                table: "RiskScores");

            migrationBuilder.DropColumn(
                name: "ScopeType",
                table: "RiskScores");

            migrationBuilder.DropColumn(
                name: "ThresholdsJson",
                table: "RiskScores");
        }
    }
}
