using Microsoft.EntityFrameworkCore;

namespace Qodrion.Api.Data;

/// <summary>
/// QODR-0162 — birden fazla API kopyası aynı anda açıldığında migration'lar yarışmamalı. EF'in yerleşik
/// kilidi bu senaryoda yeterli olmadı (3 eşzamanlı Migrate: 'relation "AuditLogs" already exists').
/// PostgreSQL'de oturum düzeyinde <c>pg_advisory_lock</c> ile migrate'ler SIRALANIR; kilidi alan uygular,
/// diğerleri bekler ve uygulanacak bir şey kalmadığını görür.
/// </summary>
public static class MigrationRunner
{
    /// <summary>Uygulama genelinde sabit, rastgele seçilmiş advisory lock anahtarı.</summary>
    public const long AdvisoryLockKey = 7_272_160_001L;

    public static async Task MigrateWithLockAsync(QodrionDbContext db, CancellationToken cancellationToken = default)
    {
        if (!db.Database.IsRelational())
        {
            return;
        }

        if (!db.Database.IsNpgsql())
        {
            await db.Database.MigrateAsync(cancellationToken);
            return;
        }

        // Kilit ve migrate AYNI bağlantıda olmalı: bağlantıyı elle açık tutarız.
        await db.Database.OpenConnectionAsync(cancellationToken);
        try
        {
            await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_lock({AdvisoryLockKey})", cancellationToken);
            try
            {
                await db.Database.MigrateAsync(cancellationToken);
            }
            finally
            {
                await db.Database.ExecuteSqlRawAsync($"SELECT pg_advisory_unlock({AdvisoryLockKey})", CancellationToken.None);
            }
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
