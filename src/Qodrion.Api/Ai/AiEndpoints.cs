using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Qodrion.Api.Risk;
using static Qodrion.Api.Ai.AiCompletionPostProcessor;

namespace Qodrion.Api.Ai;

public static class AiEndpoints
{
    public static void MapAiEndpoints(this WebApplication app)
    {
        app.MapPost("/api/ai/explain-finding", async (
            ExplainFindingRequest request, QodrionDbContext db, IAiProviderResolver aiProviderResolver, ClaimsPrincipal principal,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            // QODR-0155 — eskiden yalnızca Finding'in VAR OLUP OLMADIĞI kontrol
            // ediliyordu; herhangi bir tenant, başka bir tenant'ın Finding'i
            // için AI açıklaması üretebiliyordu (bkz. TenantOwnership deseni,
            // diğer tüm endpoint'lerde zaten kullanılıyor).
            if (await TenantOwnership.FindingTenantIdAsync(db, request.FindingId) != tenantId)
            {
                return Results.NotFound();
            }

            var aiProvider = await aiProviderResolver.ResolveAsync(tenantId, cancellationToken);
            var contextResult = await AiContextBuilder.BuildAsync(db, request.FindingId, cancellationToken);
            var template = PromptTemplateRegistry.BuildExplainFindingPrompt(contextResult.Context);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var (responseText, status, redactionApplied, reviewReason) = ValidateAndRedactResponseDetailed(
                completion.Text, contextResult.Context, contextResult.RedactionApplied);

            var promptRun = await PersistPromptRunAsync(
                db, tenantId, [request.FindingId], template, completion, responseText, redactionApplied, status, cancellationToken, reviewReason);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, responseText, promptRun.Status.ToString(), promptRun.Model, promptRun.Model == StubAiProvider.ModelName));
        }).RequireAuthorization();

        app.MapPost("/api/ai/suggest-remediation", async (
            SuggestRemediationRequest request, QodrionDbContext db, IAiProviderResolver aiProviderResolver, ClaimsPrincipal principal,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.FindingTenantIdAsync(db, request.FindingId) != tenantId)
            {
                return Results.NotFound();
            }

            var aiProvider = await aiProviderResolver.ResolveAsync(tenantId, cancellationToken);
            var contextResult = await AiContextBuilder.BuildAsync(db, request.FindingId, cancellationToken);
            var template = PromptTemplateRegistry.BuildSuggestRemediationPrompt(contextResult.Context);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var (responseText, status, redactionApplied, reviewReason) = ValidateAndRedactResponseDetailed(
                completion.Text, contextResult.Context, contextResult.RedactionApplied);

            var promptRun = await PersistPromptRunAsync(
                db, tenantId, [request.FindingId], template, completion, responseText, redactionApplied, status, cancellationToken, reviewReason);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, responseText, promptRun.Status.ToString(), promptRun.Model, promptRun.Model == StubAiProvider.ModelName));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        app.MapPost("/api/ai/generate-report-narrative", async (
            GenerateReportNarrativeRequest request, QodrionDbContext db, IAiProviderResolver aiProviderResolver, ClaimsPrincipal principal,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, request.ScanRunId) != tenantId)
            {
                return Results.NotFound();
            }

            var findingIds = await db.Findings
                .Where(f => f.ScanRunId == request.ScanRunId)
                .Select(f => f.Id)
                .ToListAsync(cancellationToken);

            if (findingIds.Count == 0)
            {
                return Results.BadRequest(new { message = "ScanRun has no findings to narrate." });
            }

            var contextResults = new List<AiContextResult>();
            foreach (var findingId in findingIds)
            {
                contextResults.Add(await AiContextBuilder.BuildAsync(db, findingId, cancellationToken));
            }

            var contexts = contextResults.Select(r => r.Context).ToList();
            var redactionApplied = contextResults.Any(r => r.RedactionApplied);

            var aiProvider = await aiProviderResolver.ResolveAsync(tenantId, cancellationToken);
            var template = PromptTemplateRegistry.BuildGenerateReportNarrativePrompt(contexts);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var (responseText, status, finalRedactionApplied, reviewReason) = ValidateAndRedactResponseDetailed(
                completion.Text, contexts, redactionApplied);

            var promptRun = await PersistPromptRunAsync(
                db, tenantId, findingIds, template, completion, responseText, finalRedactionApplied, status, cancellationToken, reviewReason);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, responseText, promptRun.Status.ToString(), promptRun.Model, promptRun.Model == StubAiProvider.ModelName));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0078 — v6.1 bölüm 1.1 "Legacy modernization roadmap". Yalnızca
        // Legacy kategorisi bulgularına dayanır; Legacy Obsolescence Index
        // (bölüm 8.3) AI'a önceliklendirme bağlamı olarak verilir. Roadmap'in
        // gerçek rapora enjeksiyonu ayrı bir görevdir (QODR-0079) — bu endpoint
        // diğer AI endpoint'leri gibi bağımsız da çağrılabilir.
        app.MapPost("/api/ai/generate-modernization-roadmap", async (
            GenerateModernizationRoadmapRequest request, QodrionDbContext db, IAiProviderResolver aiProviderResolver, ClaimsPrincipal principal,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            if (await TenantOwnership.ScanRunTenantIdAsync(db, request.ScanRunId) != tenantId)
            {
                return Results.NotFound();
            }

            var allFindings = await db.Findings
                .Where(f => f.ScanRunId == request.ScanRunId)
                .ToListAsync(cancellationToken);

            var legacyFindingIds = allFindings
                .Where(f => f.Category == FindingCategory.Legacy)
                .Select(f => f.Id)
                .ToList();

            if (legacyFindingIds.Count == 0)
            {
                return Results.BadRequest(new { message = "ScanRun has no Legacy findings to create a roadmap for." });
            }

            var contextResults = new List<AiContextResult>();
            foreach (var findingId in legacyFindingIds)
            {
                contextResults.Add(await AiContextBuilder.BuildAsync(db, findingId, cancellationToken));
            }

            var contexts = contextResults.Select(r => r.Context).ToList();
            var redactionApplied = contextResults.Any(r => r.RedactionApplied);

            var legacyObsolescenceIndex = LegacyObsolescenceIndexCalculator.Calculate(allFindings);
            var legacyObsolescenceCategory = LegacyObsolescenceIndexCalculator.Categorize(legacyObsolescenceIndex);

            var aiProvider = await aiProviderResolver.ResolveAsync(tenantId, cancellationToken);
            var template = PromptTemplateRegistry.BuildModernizationRoadmapPrompt(
                contexts, legacyObsolescenceIndex, legacyObsolescenceCategory);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var (responseText, status, finalRedactionApplied, reviewReason) = ValidateAndRedactResponseDetailed(
                completion.Text, contexts, redactionApplied);

            var promptRun = await PersistPromptRunAsync(
                db, tenantId, legacyFindingIds, template, completion, responseText, finalRedactionApplied, status, cancellationToken, reviewReason);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, responseText, promptRun.Status.ToString(), promptRun.Model, promptRun.Model == StubAiProvider.ModelName));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        // QODR-0091 — tekil GET/mark-review Sprint 6'dan beri var, ama hiçbir
        // liste endpoint'i yoktu (bir PromptRun'ı görüntülemek için önce ID'sini
        // bilmek gerekiyordu). `AuditEndpoints`'teki filtre+sayfalama deseniyle
        // tutarlı; farklı olarak burada TenantId'ye göre de filtrelenir (bkz.
        // QODR-0074'teki tenant izolasyonu kararı).
        app.MapGet("/api/ai/prompt-runs", async (
            QodrionDbContext db,
            ClaimsPrincipal principal,
            string? templateId,
            string? status,
            bool includeArchived = false,
            int skip = 0,
            int take = 50) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var query = db.PromptRuns.Where(p => p.TenantId == tenantId);

            if (!string.IsNullOrWhiteSpace(templateId))
            {
                query = query.Where(p => p.TemplateId == templateId);
            }

            if (!string.IsNullOrWhiteSpace(status))
            {
                if (!Enum.TryParse<PromptRunStatus>(status, ignoreCase: true, out var statusValue))
                {
                    return Results.BadRequest(new { message = $"Invalid status: {status}" });
                }
                query = query.Where(p => p.Status == statusValue);
            }

            var promptRuns = await query.OrderByDescending(p => p.CreatedAtUtc).ToListAsync();
            var responses = await ToResponsesAsync(db, promptRuns);

            // Arşivlenen projenin AI kayıtları varsayılan olarak gizlenir (proje geri aktif edilince yeniden görünür).
            return Results.Ok(responses
                .Where(r => includeArchived || r.ProjectArchived != true)
                .Skip(Math.Max(skip, 0))
                .Take(Math.Clamp(take, 1, 200))
                .ToList());
        }).RequireAuthorization(Policies.AdminOrApprover);

        // QODR-0155 — `FindAsync(id)` tenant'a bakmıyordu; liste endpoint'i
        // (yukarıda) zaten `TenantId`'ye göre filtreliyordu ama ID bilinen bir
        // kayıt doğrudan GET/mark-review/resolve-review ile başka bir
        // tenant'tan da okunabiliyor/değiştirilebiliyordu.
        app.MapGet("/api/ai/prompt-runs/{id:guid}", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var promptRun = await db.PromptRuns.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            return promptRun is null ? Results.NotFound() : Results.Ok((await ToResponsesAsync(db, [promptRun]))[0]);
        }).RequireAuthorization(Policies.AdminOrApprover);

        // Detay ekranı: kaydın süreci için gereken her şey (ilgili bulgular, kaynak proje/tarama, incelemeyi kapatan kişi).
        app.MapGet("/api/ai/prompt-runs/{id:guid}/detail", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var promptRun = await db.PromptRuns.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (promptRun is null)
            {
                return Results.NotFound();
            }

            var findingIds = ParseFindingIds(promptRun.FindingIdsJson);
            var shownIds = findingIds.Take(50).ToList();
            var findings = (await db.Findings
                .Where(f => shownIds.Contains(f.Id))
                .Select(f => new { f.Id, f.RuleId, f.Title, f.Severity, f.Category, f.FilePath, f.LineStart })
                .ToListAsync())
                .OrderByDescending(f => f.Severity)
                .Select(f => new PromptRunFindingItem(f.Id, f.RuleId, f.Title, f.Severity.ToString(), f.Category.ToString(), f.FilePath, f.LineStart))
                .ToList();

            string? reviewedByName = null;
            if (promptRun.ReviewedByUserId is { } reviewerId)
            {
                reviewedByName = await db.Users.Where(u => u.Id == reviewerId).Select(u => u.DisplayName).FirstOrDefaultAsync();
            }

            return Results.Ok(new PromptRunDetailResponse(
                (await ToResponsesAsync(db, [promptRun]))[0], findingIds.Count, findings, reviewedByName));
        }).RequireAuthorization(Policies.AdminOrApprover);

        app.MapPost("/api/ai/prompt-runs/{id:guid}/mark-review", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var promptRun = await db.PromptRuns.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (promptRun is null)
            {
                return Results.NotFound();
            }

            promptRun.Status = PromptRunStatus.NeedsReview;
            promptRun.ReviewReason = "Bir yönetici bu kaydı manuel olarak incelemeye aldı.";
            promptRun.ReviewedByUserId = null;
            promptRun.ReviewedAtUtc = null;
            promptRun.ReviewNote = null;
            await db.SaveChangesAsync();

            return Results.Ok((await ToResponsesAsync(db, [promptRun]))[0]);
        }).RequireAuthorization(Policies.AdminOrApprover);

        // QODR-0148 — NeedsReview tek yönlü bir bayraktı, kapatacak hiçbir
        // aksiyon yoktu (kullanıcı geri bildirimi: "bu durumda nereden
        // nasıl aksiyon almalıyım?"). Gerçek prompt/response metni yine
        // gösterilmez/saklanmaz — bu yalnızca "bu kaydı harici olarak
        // inceledim" sinyalini kapatan bir denetim izidir.
        app.MapPost("/api/ai/prompt-runs/{id:guid}/resolve-review", async (
            Guid id, ResolvePromptRunReviewRequest request, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId || principal.GetUserId() is not { } userId)
            {
                return Results.Unauthorized();
            }

            var promptRun = await db.PromptRuns.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (promptRun is null)
            {
                return Results.NotFound();
            }

            if (promptRun.Status != PromptRunStatus.NeedsReview)
            {
                return Results.BadRequest(new { message = "Yalnızca NeedsReview durumundaki kayıtlar incelemeye kapatılabilir." });
            }

            promptRun.Status = PromptRunStatus.Reviewed;
            promptRun.ReviewedByUserId = userId;
            promptRun.ReviewedAtUtc = DateTime.UtcNow;
            promptRun.ReviewNote = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
            await db.SaveChangesAsync();

            return Results.Ok((await ToResponsesAsync(db, [promptRun]))[0]);
        }).RequireAuthorization(Policies.AdminOrApprover);

        // Bir AI denetim kaydını siler (Admin). Kayıtlar zaten 90 gün sonra saklama işiyle silinir; bu uç, listeyi elle temizlemek içindir.
        app.MapDelete("/api/ai/prompt-runs/{id:guid}", async (Guid id, QodrionDbContext db, ClaimsPrincipal principal) =>
        {
            if (principal.GetTenantId() is not { } tenantId)
            {
                return Results.Unauthorized();
            }

            var promptRun = await db.PromptRuns.FirstOrDefaultAsync(p => p.Id == id && p.TenantId == tenantId);
            if (promptRun is null)
            {
                return Results.NotFound();
            }

            db.PromptRuns.Remove(promptRun);
            await db.SaveChangesAsync();
            return Results.NoContent();
        }).RequireAuthorization(Policies.AdminOnly);
    }

    /// <summary>
    /// Kaydın hangi proje/taramaya ait olduğunu, ilk bulgusu üzerinden çözer (PromptRun'da proje bağı saklanmaz).
    /// Proje silindiğinde ilgili kayıtlar da silinir; bu yüzden burada çözülemeyen kayıt yalnızca eski/yetim veridir.
    /// </summary>
    private static async Task<List<PromptRunResponse>> ToResponsesAsync(QodrionDbContext db, IReadOnlyList<PromptRun> runs)
    {
        var firstFindingIds = runs.Select(FirstFindingId).Where(id => id != Guid.Empty).Distinct().ToList();
        var contexts = firstFindingIds.Count == 0
            ? new Dictionary<Guid, (Guid ScanRunId, Guid ProjectId, string ProjectName, bool Archived)>()
            : (await db.Findings
                .Where(f => firstFindingIds.Contains(f.Id))
                .Select(f => new { f.Id, f.ScanRunId, f.ScanRun!.ProjectId, ProjectName = f.ScanRun.Project!.Name, Archived = f.ScanRun.Project.Status == ProjectStatus.Archived })
                .ToListAsync())
                .ToDictionary(x => x.Id, x => (x.ScanRunId, x.ProjectId, x.ProjectName, x.Archived));

        return runs.Select(p =>
        {
            var found = contexts.TryGetValue(FirstFindingId(p), out var c);
            return new PromptRunResponse(
                p.Id, p.TemplateId, p.TemplateVersion, p.Model, p.TokenCount, p.ContextHash, p.ResponseHash,
                p.RedactionApplied, p.Status.ToString(), p.CreatedAtUtc, p.ReviewedByUserId, p.ReviewedAtUtc, p.ReviewNote,
                p.ReviewReason, found ? c.ProjectId : null, found ? c.ProjectName : null, found ? c.ScanRunId : null, found ? c.Archived : null);
        }).ToList();
    }

    internal static Guid FirstFindingId(PromptRun p) =>
        ParseFindingIds(p.FindingIdsJson).FirstOrDefault();

    internal static List<Guid> ParseFindingIds(string json)
    {
        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<Guid>>(json) ?? [];
        }
        catch (System.Text.Json.JsonException)
        {
            return [];
        }
    }

    private static IResult ProviderUnavailableResult() => Results.Problem(
        title: "AI sağlayıcısına şu anda ulaşılamıyor.",
        statusCode: StatusCodes.Status502BadGateway);
}

/// <summary>Yalnızca `ILogger&lt;T&gt;` kategori adı için kullanılan işaretçi tip.</summary>
public sealed class AiEndpointsLogCategory;
