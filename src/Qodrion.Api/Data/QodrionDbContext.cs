using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Data;

public class QodrionDbContext(DbContextOptions<QodrionDbContext> options, ICurrentTenant? currentTenant = null) : DbContext(options)
{
    /// <summary>EF sorgu filtreleri bu özelliği her sorguda yeniden değerlendirir (context örneğine bağlı).</summary>
    private Guid? CurrentTenantId => currentTenant?.TenantId;

    public DbSet<Tenant> Tenants => Set<Tenant>();
    public DbSet<User> Users => Set<User>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<AuditLog> AuditLogs => Set<AuditLog>();
    public DbSet<ScanRun> ScanRuns => Set<ScanRun>();
    public DbSet<Finding> Findings => Set<Finding>();
    public DbSet<RiskScore> RiskScores => Set<RiskScore>();
    public DbSet<FindingEvidence> FindingEvidences => Set<FindingEvidence>();
    public DbSet<RepositorySnapshot> RepositorySnapshots => Set<RepositorySnapshot>();
    public DbSet<Suppression> Suppressions => Set<Suppression>();
    public DbSet<Report> Reports => Set<Report>();
    public DbSet<PolicyPack> PolicyPacks => Set<PolicyPack>();
    public DbSet<PolicyRule> PolicyRules => Set<PolicyRule>();
    public DbSet<PolicyChangeRequest> PolicyChangeRequests => Set<PolicyChangeRequest>();
    public DbSet<PromptRun> PromptRuns => Set<PromptRun>();
    public DbSet<RemediationPlan> RemediationPlans => Set<RemediationPlan>();
    public DbSet<PatchRun> PatchRuns => Set<PatchRun>();
    public DbSet<WindowsAgentStatus> WindowsAgentStatuses => Set<WindowsAgentStatus>();
    public DbSet<GateThresholdConfig> GateThresholdConfigs => Set<GateThresholdConfig>();
    public DbSet<TenantAiConfig> TenantAiConfigs => Set<TenantAiConfig>();
    public DbSet<TenantGitCredential> TenantGitCredentials => Set<TenantGitCredential>();
    public DbSet<GovernanceApproval> GovernanceApprovals => Set<GovernanceApproval>();
    public DbSet<RawAnalyzerOutput> RawAnalyzerOutputs => Set<RawAnalyzerOutput>();
    public DbSet<GateOverride> GateOverrides => Set<GateOverride>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Tenant>(entity =>
        {
            entity.HasKey(t => t.Id);
            entity.Property(t => t.Name).IsRequired().HasMaxLength(200);
        });

        modelBuilder.Entity<User>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(u => u.Id);
            entity.Property(u => u.DisplayName).IsRequired().HasMaxLength(200);
            entity.Property(u => u.Username).IsRequired().HasMaxLength(100);
            entity.HasIndex(u => u.Username).IsUnique();
            entity.Property(u => u.Role).HasConversion<string>();
            entity.Property(u => u.Status).HasConversion<string>();
            entity
                .HasOne(u => u.Tenant)
                .WithMany(t => t.Users)
                .HasForeignKey(u => u.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).IsRequired().HasMaxLength(200);
            entity.Property(p => p.LocalPathHash).HasMaxLength(128);
            entity.Property(p => p.GitRepoUrlHash).HasMaxLength(128);
            entity.Property(p => p.GitProvider).HasConversion<string>().HasMaxLength(30);
            entity.Property(p => p.Domain).HasConversion<string>();
            entity.Property(p => p.Criticality).HasConversion<string>();
            entity.Property(p => p.Status).HasConversion<string>();
            entity
                .HasOne(p => p.Tenant)
                .WithMany(t => t.Projects)
                .HasForeignKey(p => p.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            // QODR-0151 — credential silinirse proje Git-kaynaklı olduğunu
            // kaybetmez, yalnızca hangi credential'ı kullandığı bilgisini.
            entity
                .HasOne<TenantGitCredential>()
                .WithMany()
                .HasForeignKey(p => p.GitCredentialId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<AuditLog>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(a => a.Id);
            entity.Property(a => a.Action).IsRequired().HasMaxLength(100);
            entity.Property(a => a.EntityType).IsRequired().HasMaxLength(100);
            entity.Property(a => a.EntityId).IsRequired().HasMaxLength(100);
            entity.HasIndex(a => new { a.TenantId, a.TimestampUtc });
        });

        modelBuilder.Entity<ScanRun>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Status).HasConversion<string>();
            entity.Property(s => s.Profile).IsRequired().HasMaxLength(50);
            entity.Property(s => s.Mode).HasConversion<string>().HasMaxLength(20).HasDefaultValue(ScanMode.Full);
            entity
                .HasOne(s => s.Project)
                .WithMany(p => p.ScanRuns)
                .HasForeignKey(s => s.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => new { s.ProjectId, s.CreatedAtUtc });
            entity
                .HasOne(s => s.Snapshot)
                .WithMany()
                .HasForeignKey(s => s.SnapshotId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // QODR-0171 — v6.1 §13: idx_snapshot_project_time
        modelBuilder.Entity<RepositorySnapshot>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.CommitSha).HasMaxLength(64);
            entity.Property(r => r.Branch).HasMaxLength(255);
            entity.Property(r => r.FileHashIndexSha256).HasMaxLength(64);
            entity.Property(r => r.ArtifactRef).HasMaxLength(500);
            entity
                .HasOne(r => r.Project)
                .WithMany()
                .HasForeignKey(r => r.ProjectId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.ProjectId, r.CreatedAtUtc });
        });

        modelBuilder.Entity<FindingEvidence>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.EvidenceType).IsRequired().HasMaxLength(50);
            entity.Property(e => e.Location).IsRequired().HasMaxLength(1100);
            entity.Property(e => e.SnippetHash).HasMaxLength(128);
            entity.Property(e => e.RedactedSnippet).HasMaxLength(FindingEvidence.MaxRedactedSnippetLength);
            entity
                .HasOne(e => e.Finding)
                .WithMany(f => f.Evidence)
                .HasForeignKey(e => e.FindingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(e => e.FindingId);
        });

        modelBuilder.Entity<Finding>(entity =>
        {
            entity.HasKey(f => f.Id);
            entity.Property(f => f.RuleId).IsRequired().HasMaxLength(100);
            entity.Property(f => f.Title).IsRequired().HasMaxLength(500);
            entity.Property(f => f.Category).HasConversion<string>();
            entity.Property(f => f.Severity).HasConversion<string>();
            entity.Property(f => f.Confidence).HasConversion<string>();
            entity.Property(f => f.FilePath).IsRequired().HasMaxLength(1000);
            entity.Property(f => f.EvidenceType).IsRequired().HasMaxLength(50);
            entity.Property(f => f.AnalyzerName).IsRequired().HasMaxLength(100);
            entity.Property(f => f.AnalyzerVersion).IsRequired().HasMaxLength(50);
            entity.Property(f => f.LifecycleStatus).HasConversion<string>();
            entity
                .HasOne(f => f.ScanRun)
                .WithMany(s => s.Findings)
                .HasForeignKey(f => f.ScanRunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(f => new { f.ScanRunId, f.Severity });
            entity.HasIndex(f => new { f.ScanRunId, f.LifecycleStatus });
        });

        modelBuilder.Entity<RiskScore>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.GateResult).HasConversion<string>();
            entity.Property(r => r.ScopeType).IsRequired().HasMaxLength(50).HasDefaultValue(RiskScore.ScopeTypes.Scan);
            entity.HasIndex(r => new { r.ScopeType, r.ScopeId }); // v6.1 idx_score_scope
            entity
                .HasOne(r => r.ScanRun)
                .WithOne(s => s.RiskScore)
                .HasForeignKey<RiskScore>(r => r.ScanRunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => r.ScanRunId).IsUnique();
        });

        modelBuilder.Entity<Suppression>(entity =>
        {
            entity.HasKey(s => s.Id);
            entity.Property(s => s.Reason).IsRequired().HasMaxLength(1000);
            entity
                .HasOne(s => s.Finding)
                .WithMany()
                .HasForeignKey(s => s.FindingId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(s => new { s.FindingId, s.CreatedAtUtc });
        });

        modelBuilder.Entity<Report>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Format).HasConversion<string>();
            entity.Property(r => r.Status).HasConversion<string>();
            entity.Property(r => r.TemplateVersion).IsRequired().HasMaxLength(20);
            entity.Property(r => r.FilePath).HasMaxLength(1000);
            entity
                .HasOne(r => r.ScanRun)
                .WithMany(s => s.Reports)
                .HasForeignKey(r => r.ScanRunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.ScanRunId, r.Status });
        });

        modelBuilder.Entity<PolicyPack>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Name).IsRequired().HasMaxLength(200);
            entity.Property(p => p.Version).IsRequired().HasMaxLength(50);
            entity
                .HasOne(p => p.Tenant)
                .WithMany(t => t.PolicyPacks)
                .HasForeignKey(p => p.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PolicyRule>(entity =>
        {
            entity.HasKey(r => r.Id);
            entity.Property(r => r.RuleId).IsRequired().HasMaxLength(100);
            entity.Property(r => r.RuleJson).IsRequired();
            entity
                .HasOne(r => r.PolicyPack)
                .WithMany(p => p.Rules)
                .HasForeignKey(r => r.PolicyPackId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.PolicyPackId, r.RuleId }).IsUnique();
        });

        modelBuilder.Entity<PolicyChangeRequest>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(r => r.Id);
            entity.Property(r => r.Type).HasConversion<string>();
            entity.Property(r => r.TargetId).IsRequired().HasMaxLength(100);
            entity.Property(r => r.ProposedChangeJson).IsRequired();
            entity.Property(r => r.Status).HasConversion<string>();
            entity.Property(r => r.RejectionReason).HasMaxLength(1000);
            entity.Property(r => r.RequiredApprovalCount).HasDefaultValue(1);
            entity
                .HasOne(r => r.Tenant)
                .WithMany()
                .HasForeignKey(r => r.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => new { r.TenantId, r.Status });
        });

        modelBuilder.Entity<PromptRun>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(p => p.Id);
            entity.Property(p => p.FindingIdsJson).IsRequired();
            entity.Property(p => p.TemplateId).IsRequired().HasMaxLength(100);
            entity.Property(p => p.TemplateVersion).IsRequired().HasMaxLength(20);
            entity.Property(p => p.Model).IsRequired().HasMaxLength(100);
            entity.Property(p => p.ContextHash).IsRequired().HasMaxLength(128);
            entity.Property(p => p.ResponseHash).IsRequired().HasMaxLength(128);
            entity.Property(p => p.Status).HasConversion<string>();
            entity.Property(p => p.ReviewNote).HasMaxLength(1000);
            entity.Property(p => p.ReviewReason).HasMaxLength(500);
            entity
                .HasOne(p => p.Tenant)
                .WithMany()
                .HasForeignKey(p => p.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(p => new { p.TenantId, p.CreatedAtUtc });
        });

        modelBuilder.Entity<RemediationPlan>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(p => p.Id);
            entity.Property(p => p.FindingIdsJson).IsRequired();
            entity.Property(p => p.Strategy).IsRequired().HasMaxLength(100);
            entity.Property(p => p.Status).HasConversion<string>();
            entity.Property(p => p.RejectionReason).HasMaxLength(1000);
            entity.Property(p => p.RequiredApprovalCount).HasDefaultValue(1);
            entity.Property(p => p.AppliedCommitRef).HasMaxLength(200);
            entity.Property(p => p.AppliedBranch).HasMaxLength(200);
            entity.Property(p => p.AppliedNote).HasMaxLength(1000);
            entity
                .HasOne(p => p.Tenant)
                .WithMany()
                .HasForeignKey(p => p.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(p => new { p.TenantId, p.Status });
        });

        modelBuilder.Entity<PatchRun>(entity =>
        {
            entity.HasKey(p => p.Id);
            entity.Property(p => p.Status).HasConversion<string>();
            entity.Property(p => p.DiffRef).HasMaxLength(1000);
            entity
                .HasOne(p => p.RemediationPlan)
                .WithMany(p => p.PatchRuns)
                .HasForeignKey(p => p.RemediationPlanId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(p => new { p.RemediationPlanId, p.Status });
        });

        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.HasKey(m => m.Id);
            entity.Property(m => m.Queue).HasMaxLength(200).IsRequired();
            entity.Property(m => m.LastError).HasMaxLength(1000);
            entity.Property(m => m.CorrelationId).HasMaxLength(64);
            entity.HasIndex(m => new { m.AbandonedAtUtc, m.NextAttemptAtUtc });
        });

        modelBuilder.Entity<WindowsAgentStatus>(entity =>
        {
            entity.HasKey(w => w.Id);
        });

        modelBuilder.Entity<GateThresholdConfig>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(g => g.Id);
            entity
                .HasOne(g => g.Tenant)
                .WithMany()
                .HasForeignKey(g => g.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(g => g.TenantId).IsUnique();
        });

        modelBuilder.Entity<TenantAiConfig>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Provider).IsRequired().HasMaxLength(50);
            entity.Property(c => c.EncryptedApiKey).IsRequired();
            entity.Property(c => c.Model).IsRequired().HasMaxLength(200);
            entity
                .HasOne(c => c.Tenant)
                .WithMany()
                .HasForeignKey(c => c.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(c => c.TenantId).IsUnique();
        });

        modelBuilder.Entity<TenantGitCredential>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(c => c.Id);
            entity.Property(c => c.Name).IsRequired().HasMaxLength(200);
            entity.Property(c => c.Provider).IsRequired().HasConversion<string>().HasMaxLength(30);
            entity.Property(c => c.Username).HasMaxLength(200);
            entity.Property(c => c.EncryptedToken).IsRequired();
            entity
                .HasOne(c => c.Tenant)
                .WithMany()
                .HasForeignKey(c => c.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(c => c.TenantId);
            entity.HasIndex(c => new { c.TenantId, c.Name }).IsUnique();
        });

        modelBuilder.Entity<GovernanceApproval>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(a => a.Id);
            entity.Property(a => a.EntityType).HasConversion<string>();
            entity
                .HasOne(a => a.Tenant)
                .WithMany()
                .HasForeignKey(a => a.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(a => new { a.EntityType, a.EntityId, a.ApproverUserId }).IsUnique();
        });

        modelBuilder.Entity<RawAnalyzerOutput>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(r => r.Id);
            entity.Property(r => r.RawFindingsJson).IsRequired();
            entity
                .HasOne(r => r.ScanRun)
                .WithMany()
                .HasForeignKey(r => r.ScanRunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(r => r.Tenant)
                .WithMany()
                .HasForeignKey(r => r.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(r => r.CreatedAtUtc);
        });

        modelBuilder.Entity<GateOverride>(entity =>
        {
            entity.HasQueryFilter(e => CurrentTenantId == null || e.TenantId == CurrentTenantId);
            entity.HasKey(g => g.Id);
            entity.Property(g => g.Reason).IsRequired().HasMaxLength(1000);
            entity
                .HasOne(g => g.ScanRun)
                .WithMany()
                .HasForeignKey(g => g.ScanRunId)
                .OnDelete(DeleteBehavior.Cascade);
            entity
                .HasOne(g => g.Tenant)
                .WithMany()
                .HasForeignKey(g => g.TenantId)
                .OnDelete(DeleteBehavior.Cascade);
            entity.HasIndex(g => new { g.ScanRunId, g.ExpiresAtUtc });
        });
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnsureAuditLogsAreAppendOnly();
        return base.SaveChangesAsync(cancellationToken);
    }

    public override int SaveChanges()
    {
        EnsureAuditLogsAreAppendOnly();
        return base.SaveChanges();
    }

    private void EnsureAuditLogsAreAppendOnly()
    {
        var violations = ChangeTracker.Entries<AuditLog>()
            .Where(e => e.State is EntityState.Modified or EntityState.Deleted)
            .ToList();

        if (violations.Count > 0)
        {
            throw new InvalidOperationException(
                "AuditLog is append-only: entries cannot be modified or deleted.");
        }
    }
}
