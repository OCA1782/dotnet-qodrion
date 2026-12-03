using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;
using Npgsql;
using Qodrion.Api.Config;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Health;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0162 (Faz 2) — yapılandırma doğrulaması, sağlık uçları, migration güvenliği.</summary>
public class Phase2ConfigAndOpsTests
{
    private static IConfiguration Config(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private static Dictionary<string, string?> Valid() => new()
    {
        ["ConnectionStrings:Postgres"] = "Host=x",
        ["Cors:AllowedOrigins:0"] = "http://localhost:3000",
        ["RabbitMq:Host"] = "rabbit",
        ["RabbitMq:Port"] = "5672",
        ["DataProtection:KeysPath"] = "/keys",
    };

    // ---------------- Açılış doğrulaması ----------------

    [Fact]
    public void Validator_AcceptsAValidConfiguration_InAnyEnvironment()
    {
        Assert.Empty(StartupConfigValidator.Validate(Config(Valid()), isDevelopment: false));
        Assert.Empty(StartupConfigValidator.Validate(Config(Valid()), isDevelopment: true));
        StartupConfigValidator.ValidateOrThrow(Config(Valid()), isDevelopment: false);
    }

    [Fact]
    public void Validator_RequiresPersistentDataProtection_OnlyOutsideDevelopment()
    {
        var values = Valid();
        values["DataProtection:KeysPath"] = "";
        Assert.Single(StartupConfigValidator.Validate(Config(values), isDevelopment: false), e => e.Contains("DataProtection:KeysPath"));
        Assert.Empty(StartupConfigValidator.Validate(Config(values), isDevelopment: true));
    }

    [Theory]
    [InlineData("localhost:3000")]
    [InlineData("ftp://localhost")]
    [InlineData("http://localhost:3000/app")]
    [InlineData("http://localhost:3000/?x=1")]
    [InlineData("not a url")]
    public void Validator_RejectsMalformedCorsOrigins(string origin)
    {
        var values = Valid();
        values["Cors:AllowedOrigins:0"] = origin;
        Assert.Contains(StartupConfigValidator.Validate(Config(values), true), e => e.Contains("Cors:AllowedOrigins"));
    }

    [Fact]
    public void Validator_ReportsEveryProblemAtOnce()
    {
        var values = new Dictionary<string, string?>
        {
            ["RabbitMq:Port"] = "99999",
            ["Outbox:PollSeconds"] = "0",
            ["Outbox:BatchSize"] = "abc",
            ["Reconciler:StuckAfterMinutes"] = "-5",
        };
        var errors = StartupConfigValidator.Validate(Config(values), isDevelopment: false);
        foreach (var expected in new[] { "ConnectionStrings:Postgres", "Cors:AllowedOrigins", "RabbitMq:Host", "RabbitMq:Port",
                     "DataProtection:KeysPath", "Outbox:PollSeconds", "Outbox:BatchSize", "Reconciler:StuckAfterMinutes" })
        {
            Assert.Contains(errors, e => e.Contains(expected));
        }

        var ex = Assert.Throws<InvalidOperationException>(() => StartupConfigValidator.ValidateOrThrow(Config(values), false));
        Assert.Contains("yapılandırması geçersiz", ex.Message);
        Assert.Contains("RabbitMq:Port", ex.Message);
    }

    [Fact]
    public void App_RefusesToStart_WhenConfigurationIsInvalid()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(b =>
            b.UseSetting("Cors:AllowedOrigins:0", "http://localhost:3000/bad-path"));
        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());
        Assert.Contains("Cors:AllowedOrigins", ex.ToString());
    }

    // ---------------- Sağlık uçları ----------------

    [Fact]
    public async Task Health_Live_IsAnonymousAndIndependentOfDependencies()
    {
        using var factory = new CustomWebApplicationFactory();
        var response = await factory.CreateClient().GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Health_Ready_ReportsEachDependency_AndStaysReadyWhenOnlyTheBrokerIsDown()
    {
        using var factory = new CustomWebApplicationFactory().WithWebHostBuilder(b =>
        {
            b.UseSetting("RabbitMq:Host", "127.0.0.1");
            b.UseSetting("RabbitMq:Port", "1");
        });
        var response = await factory.CreateClient().GetAsync("/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode); // Degraded → 200: outbox mesajları saklar
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Degraded", json.RootElement.GetProperty("status").GetString());
        var checks = json.RootElement.GetProperty("checks");
        Assert.Equal("Healthy", checks.GetProperty("database").GetProperty("status").GetString());
        Assert.Equal("Degraded", checks.GetProperty("rabbitmq").GetProperty("status").GetString());
        Assert.Equal("Healthy", checks.GetProperty("outbox").GetProperty("status").GetString());
    }

    [Fact]
    public async Task OutboxHealthCheck_IsDegraded_ForAbandonedOrStaleMessages()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options;
        await using var db = new QodrionDbContext(options);
        var check = new OutboxHealthCheck(db);
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status);

        db.OutboxMessages.Add(new OutboxMessage { Id = Guid.NewGuid(), Queue = "q", ProtectedPayload = "x", CreatedAtUtc = DateTime.UtcNow, NextAttemptAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        Assert.Equal(HealthStatus.Healthy, (await check.CheckHealthAsync(new HealthCheckContext())).Status); // taze

        db.OutboxMessages.Add(new OutboxMessage { Id = Guid.NewGuid(), Queue = "q", ProtectedPayload = "x", CreatedAtUtc = DateTime.UtcNow.AddMinutes(-10), NextAttemptAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(new HealthCheckContext())).Status); // bayat

        db.OutboxMessages.RemoveRange(db.OutboxMessages);
        db.OutboxMessages.Add(new OutboxMessage { Id = Guid.NewGuid(), Queue = "q", CreatedAtUtc = DateTime.UtcNow, NextAttemptAtUtc = DateTime.UtcNow, AbandonedAtUtc = DateTime.UtcNow });
        await db.SaveChangesAsync();
        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(new HealthCheckContext())).Status); // vazgeçilmiş
    }

    [Fact]
    public async Task DatabaseHealthCheck_IsUnhealthy_WhenTheDatabaseIsUnreachable()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseNpgsql("Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x;Timeout=2;Command Timeout=2").Options;
        await using var db = new QodrionDbContext(options);
        Assert.Equal(HealthStatus.Unhealthy, (await new DatabaseHealthCheck(db).CheckHealthAsync(new HealthCheckContext())).Status);
    }

    [Fact]
    public async Task RabbitMqHealthCheck_IsDegraded_WhenUnreachable()
    {
        var check = new RabbitMqHealthCheck(Options.Create(new RabbitMqOptions { Host = "127.0.0.1", Port = 1 }));
        Assert.Equal(HealthStatus.Degraded, (await check.CheckHealthAsync(new HealthCheckContext())).Status);
    }

    // ---------------- Migration güvenliği ----------------

    [Fact]
    public void Model_HasNoPendingChanges_ComparedToTheLatestMigration()
    {
        // Entity/DbContext değişikliği yapılıp migration eklenmezse CI burada kırılır.
        using var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseNpgsql("Host=localhost").Options);
        Assert.False(db.Database.HasPendingModelChanges(),
            "Model değişti ama migration eklenmedi: `dotnet ef migrations add <Ad> --project src/Qodrion.Api --output-dir Data/Migrations` çalıştırın.");
    }

    [Fact]
    public async Task MigrationRunner_IsANoOpForNonRelationalProviders()
    {
        await using var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        await MigrationRunner.MigrateWithLockAsync(db); // atılmamalı
    }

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
    public async Task Migrations_RunConcurrentlyOnAFreshDatabase_WithoutErrors_UsingAdvisoryLock()
    {
        var admin = Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")!;
        var databaseName = "qodrion_lock_" + Guid.NewGuid().ToString("N");
        var connectionString = new NpgsqlConnectionStringBuilder(admin) { Database = databaseName }.ConnectionString;
        await using (var conn = new NpgsqlConnection(admin))
        {
            await conn.OpenAsync();
            await new NpgsqlCommand($"CREATE DATABASE \"{databaseName}\"", conn).ExecuteNonQueryAsync();
        }

        try
        {
            // 3 kopya aynı anda açılışta migrate eder (çoklu API kopyası senaryosu).
            await Task.WhenAll(Enumerable.Range(0, 3).Select(async _ =>
            {
                await using var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseNpgsql(connectionString).Options);
                await MigrationRunner.MigrateWithLockAsync(db);
            }));

            await using var verify = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseNpgsql(connectionString).Options);
            Assert.Empty(await verify.Database.GetPendingMigrationsAsync());
            Assert.Equal(0, await verify.OutboxMessages.CountAsync());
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
