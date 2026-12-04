using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;
using Qodrion.Api.Auth;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0159 — temiz bir PostgreSQL veritabanında API başlatıldığında EF migration'ları
/// otomatik uygulanmalı. Eskiden şema hiç oluşmuyor ve her istek
/// 'relation "Users" does not exist' ile düşüyordu. GERÇEK bir PostgreSQL gerektirir:
/// QODRION_TEST_POSTGRES (ör. "Host=localhost;Username=postgres;Password=pw;Database=postgres")
/// ayarlı değilse atlanır; CI'da bir postgres service container'ı sağlanır.
/// </summary>
[Collection("PostgresMigration")]
public class MigrationOnStartupTests
{
    private sealed class PostgresFactAttribute : FactAttribute
    {
        public PostgresFactAttribute()
        {
            if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")))
            {
                Skip = "PostgreSQL yok: QODRION_TEST_POSTGRES ortam değişkenini ayarlayın (CI'da service container sağlanır).";
            }
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    [PostgresFact]
    public async Task Startup_OnEmptyDatabase_AppliesMigrations_SoTheAppIsUsable()
    {
        var adminConnection = Environment.GetEnvironmentVariable("QODRION_TEST_POSTGRES")!;
        var databaseName = "qodrion_mig_" + Guid.NewGuid().ToString("N");
        var appConnection = new NpgsqlConnectionStringBuilder(adminConnection) { Database = databaseName }.ConnectionString;
        var previous = Environment.GetEnvironmentVariable("ConnectionStrings__Postgres");

        await ExecuteAsync(adminConnection, $"CREATE DATABASE \"{databaseName}\"");
        try
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", appConnection);
            using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder => builder.UseEnvironment("Development"));
            var client = factory.CreateClient();

            // Şema yoksa bu çağrı 500 verirdi.
            var status = await client.GetAsync("/api/auth/status");
            Assert.Equal(HttpStatusCode.OK, status.StatusCode);
            var body = await status.Content.ReadFromJsonAsync<Dictionary<string, bool>>();
            Assert.True(body!["setupRequired"]);

            var setup = await client.PostAsJsonAsync("/api/setup/first-admin",
                new FirstAdminSetupRequest("Qodrion Local", "Admin User", "admin", "Str0ngP@ssw0rd!"));
            Assert.Equal(HttpStatusCode.Created, setup.StatusCode);
            var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("admin", "Str0ngP@ssw0rd!"));
            Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        }
        finally
        {
            Environment.SetEnvironmentVariable("ConnectionStrings__Postgres", previous);
            NpgsqlConnection.ClearAllPools();
            await ExecuteAsync(adminConnection, $"DROP DATABASE IF EXISTS \"{databaseName}\" WITH (FORCE)");
        }
    }
}

/// <summary>
/// QODR-0167 — bu koleksiyon SÜREÇ GENELİNDEKİ `ConnectionStrings__Postgres` ortam değişkenini değiştirir; aynı anda host
/// kuran başka testler yanlış bağlantı dizesini okuyabilirdi. Paralel çalışmaz.
/// </summary>
[CollectionDefinition("PostgresMigration", DisableParallelization = true)]
public sealed class PostgresMigrationCollection;
