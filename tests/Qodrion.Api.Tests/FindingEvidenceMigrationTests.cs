using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;
using Qodrion.Api.Data;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0171 — migration GERÇEK PostgreSQL'de: şema bir önceki migration'a kadar kurulur, "eski" (kanıt tablosu olmayan) satırlar
/// ham SQL ile eklenir, son migration uygulanır; kanıt ve risk skoru kapsamı GERİ DOLDURULMALI. QODRION_TEST_POSTGRES yoksa atlanır.
/// </summary>
[Collection("PostgresMigration")]
public class FindingEvidenceMigrationTests
{
    private const string PreviousMigration = "20261204075316_AddScanRunModeAndBuildTest";

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")))
            {
                Skip = "PostgreSQL yok: QODRION_TEST_POSTGRES ortam değişkenini ayarlayın.";
            }
        }
    }

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<List<string?[]>> QueryAsync(string connectionString, string sql, int columns)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string?[]>();
        while (await reader.ReadAsync())
        {
            rows.Add(Enumerable.Range(0, columns).Select(i => reader.IsDBNull(i) ? null : reader.GetValue(i).ToString()).ToArray());
        }

        return rows;
    }

    [PostgresFact]
    public async Task Migration_BackfillsEvidenceAndRiskScoreScope_ForPreExistingRows()
    {
        var admin = Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")!;
        var database = "qodrion_evi_" + Guid.NewGuid().ToString("N");
        var connection = new NpgsqlConnectionStringBuilder(admin) { Database = database }.ConnectionString;
        await ExecAsync(admin, $"CREATE DATABASE \"{database}\"");
        try
        {
            var options = new DbContextOptionsBuilder<QodrionDbContext>().UseNpgsql(connection).Options;
            await using (var db = new QodrionDbContext(options))
            {
                await db.GetService<IMigrator>().MigrateAsync(PreviousMigration);
            }

            // "Eski" veri: kanıt tablosu henüz yok.
            var (tenant, project, scan, f1, f2, f3, score) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            await ExecAsync(connection, $"""
                INSERT INTO "Tenants" ("Id","Name","Mode") VALUES ('{tenant}','Acme','local');
                INSERT INTO "Projects" ("Id","TenantId","Name","Domain","Criticality","Status","CreatedAtUtc")
                    VALUES ('{project}','{tenant}','P','Other','Normal','Active', now());
                INSERT INTO "ScanRuns" ("Id","ProjectId","Status","Profile","Mode","BuildTestEnabled","CreatedAtUtc")
                    VALUES ('{scan}','{project}','Completed','Full','Full',false, now());
                INSERT INTO "Findings" ("Id","ScanRunId","RuleId","Title","Category","Severity","Confidence","FilePath","LineStart","LineEnd",
                                        "EvidenceType","EvidenceHash","AnalyzerName","AnalyzerVersion","LifecycleStatus","CreatedAtUtc") VALUES
                    ('{f1}','{scan}','R1','t','Security','High','High','src/A.cs',NULL,NULL,'config',NULL,'X','1','Open', now()),
                    ('{f2}','{scan}','R2','t','Security','High','High','src/B.cs',10,NULL,'syntax','H2','X','1','Open', now()),
                    ('{f3}','{scan}','R3','t','Security','High','High','src/C.cs',5,12,'redacted','H3','X','1','Open', now());
                INSERT INTO "RiskScores" ("Id","ScanRunId","OverallScore","GateResult","CreatedAtUtc") VALUES ('{score}','{scan}',55,'Warn', now());
                """);

            await using (var db = new QodrionDbContext(options))
            {
                await db.Database.MigrateAsync();
            }

            var evidence = await QueryAsync(connection,
                """SELECT "FindingId","EvidenceType","Location","SnippetHash","RedactedSnippet" FROM "FindingEvidences" ORDER BY "Location" """, 5);
            Assert.Equal(3, evidence.Count);
            Assert.Equal(["src/A.cs", "src/B.cs:10", "src/C.cs:5-12"], evidence.Select(e => e[2]));
            Assert.Equal([f1.ToString(), f2.ToString(), f3.ToString()], evidence.Select(e => e[0]));
            Assert.Equal(["config", "syntax", "redacted"], evidence.Select(e => e[1]));
            Assert.Equal([null, "H2", "H3"], evidence.Select(e => e[3]));
            Assert.All(evidence, e => Assert.Null(e[4]));

            var risk = (await QueryAsync(connection, """SELECT "ScopeType","ScopeId","ThresholdsJson" FROM "RiskScores" """, 3)).Single();
            Assert.Equal("Scan", risk[0]);
            Assert.Equal(scan.ToString(), risk[1]);
            Assert.Null(risk[2]);

            // Bulgu silinince kanıtı da gider (CASCADE); proje silinince snapshot (varsa) da.
            await ExecAsync(connection, $"""DELETE FROM "Findings" WHERE "Id" = '{f1}'""");
            Assert.Equal(2, (await QueryAsync(connection, """SELECT 1 FROM "FindingEvidences" """, 1)).Count);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await ExecAsync(admin, $"DROP DATABASE IF EXISTS \"{database}\" WITH (FORCE)");
        }
    }
}
