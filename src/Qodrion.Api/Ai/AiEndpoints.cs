using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Auth;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;

namespace Qodrion.Api.Ai;

public static class AiEndpoints
{
    public static void MapAiEndpoints(this WebApplication app)
    {
        app.MapPost("/api/ai/explain-finding", async (
            ExplainFindingRequest request, QodrionDbContext db, IAiProvider aiProvider,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (!await db.Findings.AnyAsync(f => f.Id == request.FindingId, cancellationToken))
            {
                return Results.NotFound();
            }

            var contextResult = await AiContextBuilder.BuildAsync(db, request.FindingId, cancellationToken);
            var template = PromptTemplateRegistry.BuildExplainFindingPrompt(contextResult.Context);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var status = AiResponseValidator.Validate(completion.Text, contextResult.Context);

            var promptRun = await PersistPromptRunAsync(
                db, [request.FindingId], template, completion, contextResult.RedactionApplied, status, cancellationToken);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, completion.Text, promptRun.Status.ToString()));
        }).RequireAuthorization();

        app.MapPost("/api/ai/suggest-remediation", async (
            SuggestRemediationRequest request, QodrionDbContext db, IAiProvider aiProvider,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (!await db.Findings.AnyAsync(f => f.Id == request.FindingId, cancellationToken))
            {
                return Results.NotFound();
            }

            var contextResult = await AiContextBuilder.BuildAsync(db, request.FindingId, cancellationToken);
            var template = PromptTemplateRegistry.BuildSuggestRemediationPrompt(contextResult.Context);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var status = AiResponseValidator.Validate(completion.Text, contextResult.Context);

            var promptRun = await PersistPromptRunAsync(
                db, [request.FindingId], template, completion, contextResult.RedactionApplied, status, cancellationToken);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, completion.Text, promptRun.Status.ToString()));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        app.MapPost("/api/ai/generate-report-narrative", async (
            GenerateReportNarrativeRequest request, QodrionDbContext db, IAiProvider aiProvider,
            ILogger<AiEndpointsLogCategory> logger, CancellationToken cancellationToken) =>
        {
            if (!await db.ScanRuns.AnyAsync(s => s.Id == request.ScanRunId, cancellationToken))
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

            var template = PromptTemplateRegistry.BuildGenerateReportNarrativePrompt(contexts);
            var completion = await TryCompleteAsync(aiProvider, template.PromptText, logger, cancellationToken);
            if (completion is null)
            {
                return ProviderUnavailableResult();
            }
            var status = AiResponseValidator.Validate(completion.Text, contexts);

            var promptRun = await PersistPromptRunAsync(
                db, findingIds, template, completion, redactionApplied, status, cancellationToken);

            return Results.Ok(new AiCompletionResponse(promptRun.Id, completion.Text, promptRun.Status.ToString()));
        }).RequireAuthorization(Policies.AdminOrReviewer);

        app.MapGet("/api/ai/prompt-runs/{id:guid}", async (Guid id, QodrionDbContext db) =>
        {
            var promptRun = await db.PromptRuns.FindAsync(id);
            return promptRun is null ? Results.NotFound() : Results.Ok(ToResponse(promptRun));
        }).RequireAuthorization(Policies.AdminOrApprover);

        app.MapPost("/api/ai/prompt-runs/{id:guid}/mark-review", async (Guid id, QodrionDbContext db) =>
        {
            var promptRun = await db.PromptRuns.FindAsync(id);
            if (promptRun is null)
            {
                return Results.NotFound();
            }

            promptRun.Status = PromptRunStatus.NeedsReview;
            await db.SaveChangesAsync();

            return Results.Ok(ToResponse(promptRun));
        }).RequireAuthorization(Policies.AdminOrApprover);
    }

    private static async Task<PromptRun> PersistPromptRunAsync(
        QodrionDbContext db,
        IReadOnlyList<Guid> findingIds,
        PromptTemplateResult template,
        AiCompletionResult completion,
        bool redactionApplied,
        PromptRunStatus status,
        CancellationToken cancellationToken)
    {
        var tenant = await db.Tenants.FirstAsync(cancellationToken);

        var promptRun = new PromptRun
        {
            Id = Guid.NewGuid(),
            TenantId = tenant.Id,
            FindingIdsJson = JsonSerializer.Serialize(findingIds),
            TemplateId = template.TemplateId,
            TemplateVersion = template.TemplateVersion,
            Model = completion.Model,
            TokenCount = completion.TokenCount,
            ContextHash = ComputeHash(template.PromptText),
            ResponseHash = ComputeHash(completion.Text),
            RedactionApplied = redactionApplied,
            Status = status,
        };

        db.PromptRuns.Add(promptRun);
        await db.SaveChangesAsync(cancellationToken);

        return promptRun;
    }

    private static string ComputeHash(string text) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static PromptRunResponse ToResponse(PromptRun p) => new(
        p.Id, p.TemplateId, p.TemplateVersion, p.Model, p.TokenCount, p.ContextHash, p.ResponseHash,
        p.RedactionApplied, p.Status.ToString(), p.CreatedAtUtc);

    /// <summary>
    /// QODR-0071 — sağlayıcıdan bağımsız tek bir hata sınırı: bir gerçek
    /// AI sağlayıcısı (`AnthropicAiProvider`) ağ/kimlik doğrulama/rate
    /// limit gibi nedenlerle fırlatabilir; `StubAiProvider` asla fırlatmaz
    /// ama aynı yoldan geçer. Ham exception/stack trace hiçbir zaman HTTP
    /// yanıtına sızmaz — yalnızca loglanır, çağırana `null` döner.
    /// </summary>
    private static async Task<AiCompletionResult?> TryCompleteAsync(
        IAiProvider aiProvider, string prompt, ILogger logger, CancellationToken cancellationToken)
    {
        try
        {
            return await aiProvider.CompleteAsync(prompt, cancellationToken);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AI sağlayıcı çağrısı başarısız oldu.");
            return null;
        }
    }

    private static IResult ProviderUnavailableResult() => Results.Problem(
        title: "AI sağlayıcısına şu anda ulaşılamıyor.",
        statusCode: StatusCodes.Status502BadGateway);
}

/// <summary>Yalnızca `ILogger&lt;T&gt;` kategori adı için kullanılan işaretçi tip.</summary>
public sealed class AiEndpointsLogCategory;
