using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Qodrion.Api.Audit;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Messaging;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>
/// QODR-0117 — incremental scan carry-forward: `ScanCompleted.SkippedFiles`
/// ile bildirilen (bu scan'de değişmediği için file-local analyzer'ların
/// yeniden işlemediği) dosyaların önceki scan'deki bulgularının, aynı
/// LifecycleStatus/AssignedToUserId ile yeni ScanRun'a taşındığını doğrular.
/// </summary>
public class ScanResultConsumerIncrementalTests
{
    private static QodrionDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<QodrionDbContext>()
            .UseInMemoryDatabase(Guid.NewGuid().ToString())
            .Options;
        return new QodrionDbContext(options);
    }

    private static async Task<Guid> SeedProjectAsync(QodrionDbContext db)
    {
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Sample", LocalPathHash = "hash" };
        db.AddRange(tenant, project);
        await db.SaveChangesAsync();
        return project.Id;
    }

    private static ScanFindingMessage MakeFindingMessage(string ruleId, string analyzerName, string filePath) =>
        new(ruleId, $"Finding {ruleId}", "Security", "Critical", "High", filePath, 1, 1, "test", null, analyzerName, "1.0.0", null);

    [Fact]
    public async Task HandleMessageAsync_SkippedFileFinding_IsCarriedForwardWithSameLifecycleStatus()
    {
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var firstScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = firstScan.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "test",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
            LifecycleStatus = FindingLifecycleStatus.AcceptedRisk,
            AssignedToUserId = Guid.NewGuid(),
        };
        db.AddRange(firstScan, oldFinding);
        await db.SaveChangesAsync();

        var secondScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow.AddSeconds(1) };
        db.ScanRuns.Add(secondScan);
        await db.SaveChangesAsync();

        // Settings.cs değişmedi (SkippedFiles'ta) — bu scan'de Gitleaks tarafından taze üretilmedi.
        var message = new ScanCompleted(secondScan.Id, projectId, "Completed", null, null, [],
            FileHashesJson: "{}", SkippedFiles: ["src/Settings.cs"]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var carried = Assert.Single(await db.Findings.Where(f => f.ScanRunId == secondScan.Id).ToListAsync());
        Assert.Equal("QD-DOTNET-SEC-001", carried.RuleId);
        Assert.Equal(FindingLifecycleStatus.AcceptedRisk, carried.LifecycleStatus);
        Assert.Equal(oldFinding.AssignedToUserId, carried.AssignedToUserId);
        Assert.NotEqual(oldFinding.Id, carried.Id);
    }

    [Fact]
    public async Task HandleMessageAsync_SkippedFileWithFixedFinding_IsNotCarriedForward()
    {
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var firstScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = firstScan.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "test",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
            LifecycleStatus = FindingLifecycleStatus.Fixed,
        };
        db.AddRange(firstScan, oldFinding);
        await db.SaveChangesAsync();

        var secondScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow.AddSeconds(1) };
        db.ScanRuns.Add(secondScan);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(secondScan.Id, projectId, "Completed", null, null, [],
            FileHashesJson: "{}", SkippedFiles: ["src/Settings.cs"]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        Assert.Empty(await db.Findings.Where(f => f.ScanRunId == secondScan.Id).ToListAsync());
    }

    [Fact]
    public async Task HandleMessageAsync_AlwaysFreshRuleId_IsNeverCarriedForward_EvenIfFileSkipped()
    {
        // QODR-0117 — QD-DOTNET-ARCH-005 (circular reference), RoslynArchitectureAnalyzer'ın
        // whole-project kısmından gelir ve her scan'de zaten taze üretilir;
        // carry-forward'a dahil edilirse mükerrer olur.
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var firstScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = firstScan.Id,
            RuleId = "QD-DOTNET-ARCH-005",
            Title = "Circular project reference",
            Category = FindingCategory.Architecture,
            Severity = FindingSeverity.High,
            Confidence = FindingConfidence.Medium,
            FilePath = "src/A.csproj",
            EvidenceType = "syntax",
            AnalyzerName = "RoslynArchitectureAnalyzer",
            AnalyzerVersion = "1.0.0",
        };
        db.AddRange(firstScan, oldFinding);
        await db.SaveChangesAsync();

        var secondScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow.AddSeconds(1) };
        db.ScanRuns.Add(secondScan);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(secondScan.Id, projectId, "Completed", null, null, [],
            FileHashesJson: "{}", SkippedFiles: ["src/A.csproj"]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        Assert.Empty(await db.Findings.Where(f => f.ScanRunId == secondScan.Id).ToListAsync());
    }

    [Fact]
    public async Task HandleMessageAsync_NonIncrementalAnalyzerFinding_IsNotCarriedForward_EvenIfFileSkipped()
    {
        // NuGetDependencyAnalyzer whole-project bırakıldı — bu isimdeki bir
        // bulgu, dosyası "skipped" olarak raporlanmış olsa bile taşınmamalı
        // (zaten her scan'de taze üretiliyor).
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var firstScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = firstScan.Id,
            RuleId = "QD-DOTNET-DEP-002",
            Title = "Vulnerable package",
            Category = FindingCategory.ConfigDependency,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "Sample.csproj",
            EvidenceType = "dependency",
            AnalyzerName = "NuGetDependencyAnalyzer",
            AnalyzerVersion = "1.0.0",
        };
        db.AddRange(firstScan, oldFinding);
        await db.SaveChangesAsync();

        var secondScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow.AddSeconds(1) };
        db.ScanRuns.Add(secondScan);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(secondScan.Id, projectId, "Completed", null, null, [],
            FileHashesJson: "{}", SkippedFiles: ["Sample.csproj"]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        Assert.Empty(await db.Findings.Where(f => f.ScanRunId == secondScan.Id).ToListAsync());
    }

    [Fact]
    public async Task HandleMessageAsync_CarriedForwardFinding_RespectsDisabledPolicyRule()
    {
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var tenant = await db.Tenants.SingleAsync();
        var pack = new PolicyPack { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "Test Pack", Version = "1.0", IsActive = true };
        var rule = new PolicyRule
        {
            Id = Guid.NewGuid(),
            PolicyPackId = pack.Id,
            RuleId = "QD-DOTNET-SEC-001",
            RuleJson = "{}",
            IsEnabled = false,
            DisabledReason = "Test",
            DisabledAtUtc = DateTime.UtcNow,
        };
        db.AddRange(pack, rule);

        var firstScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = firstScan.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "test",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
        };
        db.AddRange(firstScan, oldFinding);
        await db.SaveChangesAsync();

        var secondScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow.AddSeconds(1) };
        db.ScanRuns.Add(secondScan);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(secondScan.Id, projectId, "Completed", null, null, [],
            FileHashesJson: "{}", SkippedFiles: ["src/Settings.cs"]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        Assert.Empty(await db.Findings.Where(f => f.ScanRunId == secondScan.Id).ToListAsync());
    }

    [Fact]
    public async Task HandleMessageAsync_FileHashesJson_IsPersistedOnScanRun()
    {
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var scanRun = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning };
        db.ScanRuns.Add(scanRun);
        await db.SaveChangesAsync();

        var message = new ScanCompleted(scanRun.Id, projectId, "Completed", null, null, [],
            FileHashesJson: """{"a.cs":"abc123"}""");

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        var reloaded = await db.ScanRuns.FindAsync(scanRun.Id);
        Assert.Equal("""{"a.cs":"abc123"}""", reloaded!.FileHashesJson);
    }

    [Fact]
    public async Task HandleMessageAsync_NoSkippedFiles_DoesNotCarryAnythingForward()
    {
        await using var db = CreateContext();
        var projectId = await SeedProjectAsync(db);

        var firstScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.Completed };
        var oldFinding = new Finding
        {
            Id = Guid.NewGuid(),
            ScanRunId = firstScan.Id,
            RuleId = "QD-DOTNET-SEC-001",
            Title = "Hardcoded secret",
            Category = FindingCategory.Security,
            Severity = FindingSeverity.Critical,
            Confidence = FindingConfidence.High,
            FilePath = "src/Settings.cs",
            EvidenceType = "test",
            AnalyzerName = "GitleaksSecretScanner",
            AnalyzerVersion = "1.0.0",
        };
        db.AddRange(firstScan, oldFinding);
        await db.SaveChangesAsync();

        var secondScan = new ScanRun { Id = Guid.NewGuid(), ProjectId = projectId, Status = ScanStatus.AnalyzerRunning, CreatedAtUtc = DateTime.UtcNow.AddSeconds(1) };
        db.ScanRuns.Add(secondScan);
        await db.SaveChangesAsync();

        // Normal (non-incremental) scan — SkippedFiles null/empty.
        var message = new ScanCompleted(secondScan.Id, projectId, "Completed", null, null,
        [
            MakeFindingMessage("QD-DOTNET-SEC-001", "GitleaksSecretScanner", "src/Settings.cs"),
        ]);

        await ScanResultConsumer.HandleMessageAsync(db, new AuditLogger(db), NullLogger.Instance, message, CancellationToken.None);

        // Only the freshly-reported finding, no duplicate carry-forward.
        var persisted = Assert.Single(await db.Findings.Where(f => f.ScanRunId == secondScan.Id).ToListAsync());
        Assert.Equal("QD-DOTNET-SEC-001", persisted.RuleId);
    }
}
