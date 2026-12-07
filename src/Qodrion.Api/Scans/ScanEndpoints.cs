using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Qodrion.Api.Audit;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Git;
using Qodrion.Api.Messaging;

namespace Qodrion.Api.Scans;

public static class ScanEndpoints
{
    private static readonly HashSet<ScanStatus> InProgressStatuses =
        [ScanStatus.Queued, ScanStatus.DiscoveryRunning, ScanStatus.AnalyzerRunning, ScanStatus.RiskScoring];

    public static void MapScanEndpoints(this WebApplication app)
    {
        // QODR-0115 — New Scan formundaki analyzer seçim listesini besler;
        // sabit bir liste olduğundan tenant/proje bağlamına ihtiyaç duymaz.
        app.MapGet("/api/scans/available-analyzers", () => Results.Ok(KnownAnalyzerNames.All))
            .RequireAuthorization();

        // QODR-0097 — daha önce tenant kontrolü yoktu: herhangi bir
        // authenticated Admin/Reviewer başka bir tenant'ın projesi için
        // scan başlatabiliyordu.
        app.MapPost("/api/projects/{projectId:guid}/scans", async (
            Guid projectId, StartScanRequest request, QodrionDbContext db, IScanRequestPublisher publisher,
            GitCredentialResolver gitCredentialResolver, IOptions<ScanPathOptions> scanPathOptions,
            ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(projectId);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            if (project.Status == ProjectStatus.Archived)
            {
                return Results.BadRequest(new { message = "Arşivlenmiş projede tarama başlatılamaz; önce projeyi Aktif Et." });
            }

            // QODR-0151 — Path/GitUrl birbirini dışlar: tam olarak biri verilmeli.
            var hasPath = !string.IsNullOrWhiteSpace(request.Path);
            var hasGitUrl = !string.IsNullOrWhiteSpace(request.GitUrl);
            if (hasPath == hasGitUrl)
            {
                return Results.BadRequest(new { message = "Path veya GitUrl alanlarından tam olarak biri verilmelidir." });
            }

            string? authenticatedGitUrl = null;
            string? resolvedLocalPath = null;
            if (hasGitUrl)
            {
                if (!Uri.TryCreate(request.GitUrl, UriKind.Absolute, out var gitUri) || gitUri.Scheme != Uri.UriSchemeHttps)
                {
                    return Results.BadRequest(new { message = "GitUrl geçerli bir HTTPS URL'si olmalıdır." });
                }

                var (resolveStatus, resolvedUrl) = await gitCredentialResolver.ResolveAuthenticatedUrlAsync(
                    tenantId, request.GitCredentialId, request.GitUrl!, CancellationToken.None);
                if (resolveStatus == GitCredentialResolver.ResolveStatus.CredentialNotFound)
                {
                    return Results.NotFound(new { message = "Git credential bulunamadı." });
                }

                // QODR-0155 — bir credential yalnızca kaydedildiği host için
                // kullanılabilir (bkz. `TenantGitCredential.Host`); başka bir
                // host'a kullanılmaya çalışılırsa token asla o URL'ye gömülmez.
                if (resolveStatus == GitCredentialResolver.ResolveStatus.HostMismatch)
                {
                    return Results.BadRequest(new
                    {
                        message = "Seçili Git kimlik bilgisi bu repo'nun host'u için kayıtlı değil. " +
                            "Settings → Git Kimlik Bilgileri'nde bu host için yeni bir kimlik bilgisi ekleyin.",
                    });
                }

                authenticatedGitUrl = resolvedUrl;
            }
            else
            {
                // QODR-0154 — kullanıcı ham host (Windows) yolunu yazar; Api bunu
                // QODRION_SCAN_ROOT mount'una göre container-side yola çevirir.
                var (pathOk, resolved, pathError) = HostPathResolver.ResolveInRoots(scanPathOptions.Value.Roots(), request.Path!);
                if (!pathOk)
                {
                    return Results.BadRequest(new { message = pathError });
                }

                if (!Directory.Exists(resolved))
                {
                    return Results.BadRequest(new { message = "Path not found or inaccessible." });
                }

                resolvedLocalPath = resolved;
            }

            // QODR-0115 — Worker'ın tanıdığı analyzer adlarıyla eşleşmeyen bir
            // isim, mesaj kuyruğa girdikten sonra sessizce görmezden
            // gelineceğinden (bkz. ScanWorker.FilterAnalyzers), burada erkenden
            // 400 ile reddedilir.
            if (request.EnabledAnalyzers is { Count: > 0 } enabledAnalyzers &&
                enabledAnalyzers.Any(name => !KnownAnalyzerNames.All.Contains(name, StringComparer.OrdinalIgnoreCase)))
            {
                return Results.BadRequest(new { message = "EnabledAnalyzers alanı bilinmeyen bir analyzer adı içeriyor." });
            }

            if (request.TimeoutSeconds is { } timeoutSeconds && (timeoutSeconds < 10 || timeoutSeconds > 3600))
            {
                return Results.BadRequest(new { message = "TimeoutSeconds 10-3600 aralığında olmalıdır." });
            }

            // QODR-0167 — scanMode (v6.1 §6/§11): Full | Incremental | Differential. Eski `IncrementalScan=true` bayrağı
            // geriye dönük uyumlu: scanMode verilmemişse Incremental sayılır.
            var modeResult = ResolveScanMode(request, hasGitUrl, resolvedLocalPath);
            if (modeResult.Error is not null)
            {
                return Results.BadRequest(new { message = modeResult.Error });
            }

            var scanMode = modeResult.Mode;

            var scanRun = new ScanRun
            {
                Id = Guid.NewGuid(),
                ProjectId = project.Id,
                Status = ScanStatus.Queued,
                Profile = "Full",
                Mode = scanMode,
                BuildTestEnabled = request.BuildTestEnabled,
            };

            db.ScanRuns.Add(scanRun);
            await db.SaveChangesAsync();

            var ignoreRules = project.IgnoreRulesJson is not null
                ? JsonSerializer.Deserialize<string[]>(project.IgnoreRulesJson) ?? []
                : [];

            // QODR-0117 — `IncrementalScan=true` ise, projenin en son
            // `FileHashesJson`'ı dolu scan'i baz al; böyle bir referans yoksa
            // (ilk scan) `previousFileHashes` null kalır ve Worker sessizce
            // tam taramaya düşer (fail-open).
            IReadOnlyDictionary<string, string>? previousFileHashes = null;
            if (scanMode == ScanMode.Incremental)
            {
                var previousScan = await db.ScanRuns
                    .Where(s => s.ProjectId == project.Id && s.Id != scanRun.Id && s.FileHashesJson != null)
                    .OrderByDescending(s => s.CreatedAtUtc)
                    .FirstOrDefaultAsync();
                if (previousScan?.FileHashesJson is not null)
                {
                    previousFileHashes = JsonSerializer.Deserialize<Dictionary<string, string>>(previousScan.FileHashesJson);
                }
            }

            // Gerçek path/GitUrl yalnızca burada, kuyruk mesajında taşınır; DB'ye asla yazılmaz.
            await publisher.PublishAsync(new ScanRequested(
                scanRun.Id, project.Id, resolvedLocalPath ?? "", ignoreRules, request.EnabledAnalyzers, request.TimeoutSeconds,
                previousFileHashes, authenticatedGitUrl, request.GitRef, scanMode.ToString(), BuildTestEnabled: request.BuildTestEnabled));

            return Results.Created($"/api/scans/{scanRun.Id}", ToResponse(scanRun));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0096 — çağıranın tenant'ına ait olmayan bir scan için de
        // kayıt var olsa bile 404 döner (403 değil, var olup olmadığını
        // sızdırmamak için).
        app.MapGet("/api/scans/{scanId:guid}", async (Guid scanId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var scanRun = await db.ScanRuns.Include(s => s.Snapshot).FirstOrDefaultAsync(s => s.Id == scanId);
            if (scanRun is null || await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            return Results.Ok(ToResponse(scanRun));
        }).RequireAuthorization().Produces<ScanRunResponse>();

        // QODR-0105 — Worker'ın DB erişimi yok (QODR-0008) ve teslim
        // edilmiş bir RabbitMQ mesajı geri çekilemez; bu yüzden bu uç
        // Worker'ı gerçekten durdurmuyor, yalnızca ScanRun'ı Cancelled
        // işaretliyor. Geç gelen sonuç `ScanResultConsumer` tarafında
        // görmezden gelinir (bkz. o dosya).
        app.MapPost("/api/scans/{scanId:guid}/cancel", async (
            Guid scanId, QodrionDbContext db, IAuditLogger audit, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var scanRun = await db.ScanRuns.FindAsync(scanId);
            if (scanRun is null || await TenantOwnership.ScanRunTenantIdAsync(db, scanId) != tenantId)
            {
                return Results.NotFound();
            }

            if (!InProgressStatuses.Contains(scanRun.Status))
            {
                return Results.Conflict(new { message = $"Scan is not in progress (status: {scanRun.Status})." });
            }

            scanRun.Status = ScanStatus.Cancelled;
            scanRun.FinishedAtUtc = DateTime.UtcNow;
            await db.SaveChangesAsync();

            await audit.LogAsync(tenantId, "ScanCancelled", nameof(ScanRun), scanRun.Id.ToString(), principal.GetUserId());

            return Results.Ok(ToResponse(scanRun));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0062 — Web Console Dashboard'ın "son scan durumu" sütunu
        // için eklendi (bkz. GET /api/scans/{scanId}/reports deseniyle
        // tutarlı, bir kaynağın alt-koleksiyonu).
        app.MapGet("/api/projects/{projectId:guid}/scans", async (Guid projectId, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var project = await db.Projects.FindAsync(projectId);
            if (project is null || project.TenantId != tenantId)
            {
                return Results.NotFound();
            }

            var scanRuns = await db.ScanRuns
                .Include(s => s.Snapshot)
                .Where(s => s.ProjectId == projectId)
                .OrderByDescending(s => s.CreatedAtUtc)
                .ToListAsync();

            return Results.Ok(scanRuns.Select(ToResponse));
        }).RequireAuthorization();
    }

    /// <summary>QODR-0167 — tarama kapsamını çözer ve doğrular (saf fonksiyon; testlenebilir).</summary>
    public static (ScanMode Mode, string? Error) ResolveScanMode(StartScanRequest request, bool hasGitUrl, string? resolvedLocalPath)
    {
        ScanMode mode;
        if (string.IsNullOrWhiteSpace(request.ScanMode))
        {
            mode = request.IncrementalScan ? ScanMode.Incremental : ScanMode.Full;
        }
        else if (!Enum.TryParse(request.ScanMode, ignoreCase: true, out mode) || !Enum.IsDefined(mode))
        {
            return (ScanMode.Full, "ScanMode Full, Incremental veya Differential olmalıdır (iki commit arası fark Faz 2, uzak PR analizi Faz 3'tür).");
        }
        else if (request.IncrementalScan && mode != ScanMode.Incremental)
        {
            return (ScanMode.Full, "IncrementalScan=true ile ScanMode çelişiyor; yalnızca ScanMode kullanın.");
        }

        if (mode == ScanMode.Differential)
        {
            if (hasGitUrl)
            {
                return (mode, "Differential tarama yalnızca yerel Git çalışma kopyası için desteklenir (working copy ↔ HEAD); uzak Git URL'siyle başlatılan taramada kullanılamaz.");
            }

            // v6.1: "Git yoksa pasif". Proje klasörü bir Git çalışma kopyasının içinde olmalı (kökü veya alt klasörü — monorepo);
            // `.git` klasör (normal repo) ya da dosya (worktree/submodule) olabilir.
            if (resolvedLocalPath is null || !IsInsideGitWorkingCopy(resolvedLocalPath))
            {
                return (mode, "Differential tarama için proje yolu bir Git çalışma kopyasının içinde olmalıdır (.git bulunamadı).");
            }
        }

        return (mode, null);
    }

    private static bool IsInsideGitWorkingCopy(string path)
    {
        for (var dir = new DirectoryInfo(path); dir is not null; dir = dir.Parent)
        {
            var git = System.IO.Path.Combine(dir.FullName, ".git");
            if (Directory.Exists(git) || File.Exists(git))
            {
                return true;
            }
        }

        return false;
    }

    private static ScanRunResponse ToResponse(ScanRun scanRun) => new(
        scanRun.Id,
        scanRun.ProjectId,
        scanRun.Status.ToString(),
        scanRun.Profile,
        scanRun.Mode.ToString(),
        scanRun.BuildTestEnabled,
        scanRun.StartedAtUtc,
        scanRun.FinishedAtUtc,
        scanRun.ScoreSummaryJson,
        scanRun.CreatedAtUtc,
        scanRun.Snapshot?.CommitSha,
        scanRun.Snapshot?.Branch,
        ParseBuildTest(scanRun.BuildTestResultJson));

    private static BuildTestResultResponse? ParseBuildTest(string? json)
    {
        if (json is null)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<BuildTestResultResponse>(json);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
