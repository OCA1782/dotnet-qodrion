using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Qodrion.Api.Ai;
using Qodrion.Api.Config;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0166 (Faz 6) — v6.1 uyum kalemleri: yapılandırılabilir retention, DB seviyesinde append-only audit.</summary>
public class Phase6SpecComplianceTests
{
    // ---------------- Retention yapılandırılabilirliği (v6.1 §13) ----------------

    private static PromptRun Run(Guid tenantId, int ageDays) => new()
    {
        Id = Guid.NewGuid(), TenantId = tenantId, FindingIdsJson = "[]", TemplateId = "t", TemplateVersion = "1", Model = "m",
        ContextHash = "c", ResponseHash = "r", CreatedAtUtc = DateTime.UtcNow.AddDays(-ageDays),
    };

    private static async Task<List<int>> SurvivingAgesAfterJobAsync(RetentionOptions? options, params int[] ageDays)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        var name = Guid.NewGuid().ToString();
        services.AddDbContext<QodrionDbContext>(o => o.UseInMemoryDatabase(name));
        await using var provider = services.BuildServiceProvider();
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "A" };
        var runs = ageDays.Select(a => (Age: a, Run: Run(tenant.Id, a))).ToList();
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<QodrionDbContext>();
            db.Add(tenant);
            db.AddRange(runs.Select(r => r.Run));
            await db.SaveChangesAsync();
        }

        var job = new PromptRunRetentionJob(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<PromptRunRetentionJob>.Instance,
            options is null ? null : Options.Create(options));
        await job.StartAsync(CancellationToken.None);
        // Job başlangıçta bir tur çalışır; silinecek kayıt varsa kalan sayı düşene kadar bekle (en çok 3 sn).
        for (var i = 0; i < 60; i++)
        {
            using var scope = provider.CreateScope();
            var remaining = await scope.ServiceProvider.GetRequiredService<QodrionDbContext>().PromptRuns.CountAsync();
            if (remaining < runs.Count)
            {
                break;
            }

            await Task.Delay(50);
        }

        await job.StopAsync(CancellationToken.None);

        using var verify = provider.CreateScope();
        var ids = (await verify.ServiceProvider.GetRequiredService<QodrionDbContext>().PromptRuns.Select(p => p.Id).ToListAsync()).ToHashSet();
        return runs.Where(r => ids.Contains(r.Run.Id)).Select(r => r.Age).OrderBy(a => a).ToList();
    }

    [Fact]
    public async Task PromptRunRetention_DefaultsToTheV61Value_90Days()
    {
        Assert.Equal([10, 80], await SurvivingAgesAfterJobAsync(null, 10, 80, 100));
    }

    [Fact]
    public async Task PromptRunRetention_HonoursTheConfiguredPeriod()
    {
        Assert.Equal([10], await SurvivingAgesAfterJobAsync(new RetentionOptions { PromptRunDays = 30 }, 10, 80, 100));
        Assert.Equal([10, 80, 100], await SurvivingAgesAfterJobAsync(new RetentionOptions { PromptRunDays = 365 }, 10, 80, 100));
    }

    [Fact]
    public void RetentionOptions_DefaultsMatchV61()
    {
        var o = new RetentionOptions();
        Assert.Equal((180, 180, 90, 30, 7), (o.ReportDays, o.PatchRunDays, o.PromptRunDays, o.RawAnalyzerOutputDays, o.ScanArtifactDays));
    }

    [Theory]
    [InlineData("Retention:ReportDays", "0")]
    [InlineData("Retention:PatchRunDays", "-1")]
    [InlineData("Retention:PromptRunDays", "abc")]
    [InlineData("Retention:RawAnalyzerOutputDays", "0")]
    [InlineData("Retention:ScanArtifactDays", "-7")]
    public void Validator_RejectsNonPositiveRetention(string key, string value)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ConnectionStrings:Postgres"] = "Host=x",
            ["Cors:AllowedOrigins:0"] = "http://localhost:3000",
            ["RabbitMq:Host"] = "r",
            [key] = value,
        }).Build();

        Assert.Contains(StartupConfigValidator.Validate(config, isDevelopment: true), e => e.Contains(key));
    }

    // ---------------- Audit append-only: veritabanı seviyesi (v6.1 §13) ----------------

    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")))
            {
                Skip = "PostgreSQL yok: QODRION_TEST_POSTGRES ayarlayın.";
            }
        }
    }

    [PostgresFact]
    public async Task AuditLogs_RejectUpdateAndDelete_EvenViaRawSql_ButAllowInsert()
    {
        var admin = Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")!;
        var databaseName = "qodrion_audit_" + Guid.NewGuid().ToString("N");
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = databaseName }.ConnectionString;
        await using (var conn = new NpgsqlConnection(admin))
        {
            await conn.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", conn).ExecuteNonQueryAsync();
        }

        try
        {
            await using var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseNpgsql(connectionString).Options);
            await MigrationRunner.MigrateWithLockAsync(db);
            var tenant = new Tenant { Id = Guid.NewGuid(), Name = "T" };
            var logId = Guid.NewGuid();
            db.Tenants.Add(tenant);
            db.AuditLogs.Add(new AuditLog { Id = logId, TenantId = tenant.Id, Action = "A", EntityType = "E", EntityId = "1" });
            await db.SaveChangesAsync(); // INSERT serbest

            var update = await Assert.ThrowsAsync<PostgresException>(() =>
                db.Database.ExecuteSqlInterpolatedAsync($"""UPDATE "AuditLogs" SET "Action" = 'HACK' WHERE "Id" = {logId}"""));
            Assert.Equal("23001", update.SqlState);
            Assert.Contains("append-only", update.MessageText);

            var delete = await Assert.ThrowsAsync<PostgresException>(() =>
                db.Database.ExecuteSqlInterpolatedAsync($"""DELETE FROM "AuditLogs" WHERE "Id" = {logId}"""));
            Assert.Equal("23001", delete.SqlState);

            Assert.Equal(1, await db.AuditLogs.IgnoreQueryFilters().CountAsync());
            Assert.Equal("A", (await db.AuditLogs.IgnoreQueryFilters().SingleAsync()).Action);
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await using var conn = new NpgsqlConnection(admin);
            await conn.OpenAsync();
            await new NpgsqlCommand($"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)", conn).ExecuteNonQueryAsync();
        }
    }
}
