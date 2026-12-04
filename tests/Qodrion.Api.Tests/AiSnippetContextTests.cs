using Microsoft.EntityFrameworkCore;
using Qodrion.Api.Ai;
using Qodrion.Api.Data;
using Qodrion.Api.Data.Entities;
using Xunit;

namespace Qodrion.Api.Tests;

/// <summary>QODR-0170 — AI bağlamı artık Worker'ın AST dilimini (FindingEvidence.RedactedSnippet) taşır; dilim prompt'a girer ve Api'de bir kez daha redakte edilir.</summary>
public class AiSnippetContextTests
{
    private static async Task<(QodrionDbContext Db, Guid FindingId)> SeedAsync(string? snippet, int? lineStart = 42, int? lineEnd = 43)
    {
        var db = new QodrionDbContext(new DbContextOptionsBuilder<QodrionDbContext>().UseInMemoryDatabase(Guid.NewGuid().ToString()).Options);
        var tenant = new Tenant { Id = Guid.NewGuid(), Name = "Acme" };
        var project = new Project { Id = Guid.NewGuid(), TenantId = tenant.Id, Name = "S", LocalPathHash = "h" };
        var scan = new ScanRun { Id = Guid.NewGuid(), ProjectId = project.Id, Status = ScanStatus.Completed };
        var finding = new Finding
        {
            Id = Guid.NewGuid(), ScanRunId = scan.Id, RuleId = "QD-DOTNET-SEC-004", Title = "Weak hash", Category = FindingCategory.Security,
            Severity = FindingSeverity.High, Confidence = FindingConfidence.High, FilePath = "src/Auth/Hasher.cs", LineStart = lineStart, LineEnd = lineEnd,
            EvidenceType = "syntax", AnalyzerName = "SecurityAnalyzer", AnalyzerVersion = "1.0.0",
        };
        db.AddRange(tenant, project, scan, finding);
        if (snippet is not null)
        {
            db.FindingEvidences.Add(new FindingEvidence { Id = Guid.NewGuid(), FindingId = finding.Id, EvidenceType = "syntax", Location = "src/Auth/Hasher.cs:42", RedactedSnippet = snippet });
        }

        await db.SaveChangesAsync();
        return (db, finding.Id);
    }

    [Fact]
    public async Task Context_CarriesLinesAndTheSnippet()
    {
        var (db, id) = await SeedAsync("42: var h = MD5.Create();\n43: return h;");
        await using var _ = db;

        var result = await AiContextBuilder.BuildAsync(db, id);

        Assert.Equal(42, result.Context.LineStart);
        Assert.Equal(43, result.Context.LineEnd);
        Assert.Equal("42: var h = MD5.Create();\n43: return h;", result.Context.RedactedSnippet);
        Assert.False(result.RedactionApplied);
    }

    [Fact]
    public async Task Context_RedactsTheSnippetAgain_AndFlagsIt()
    {
        var (db, id) = await SeedAsync("42: var c = \"Server=db;User Id=svc;Password=Pw0rd!xyz;\";");
        await using var _ = db;

        var result = await AiContextBuilder.BuildAsync(db, id);

        Assert.DoesNotContain("Pw0rd!xyz", result.Context.RedactedSnippet);
        Assert.DoesNotContain("svc", result.Context.RedactedSnippet);
        Assert.True(result.RedactionApplied);
    }

    [Fact]
    public async Task Context_WithoutEvidence_HasNoSnippet()
    {
        var (db, id) = await SeedAsync(snippet: null);
        await using var _ = db;

        var result = await AiContextBuilder.BuildAsync(db, id);

        Assert.Null(result.Context.RedactedSnippet);
    }

    [Fact]
    public async Task Prompts_IncludeTheSnippetBlock_OrSayThereIsNone()
    {
        var (db, id) = await SeedAsync("42: var h = MD5.Create();");
        await using var _ = db;
        var withSnippet = (await AiContextBuilder.BuildAsync(db, id)).Context;
        var without = withSnippet with { RedactedSnippet = null };

        var explain = PromptTemplateRegistry.BuildExplainFindingPrompt(withSnippet);
        var suggest = PromptTemplateRegistry.BuildSuggestRemediationPrompt(withSnippet);

        Assert.Contains("42: var h = MD5.Create();", explain.PromptText);
        Assert.Contains("42: var h = MD5.Create();", suggest.PromptText);
        Assert.Contains("ONLY code you can see", explain.PromptText);
        Assert.Equal("4", explain.TemplateVersion);
        Assert.Equal("4", suggest.TemplateVersion);

        var none = PromptTemplateRegistry.BuildExplainFindingPrompt(without).PromptText;
        Assert.Contains("(none — the source code was not provided)", none);
        Assert.DoesNotContain("```", none);
    }

    [Fact]
    public async Task EndToEnd_StubEcho_OfAGroundedContext_IsOk()
    {
        // Stub yanıtı prompt'un ilk satırlarını yansıtır; geçerli bağlamla yapısal guard'a takılmamalı.
        var (db, id) = await SeedAsync("42: var h = MD5.Create();");
        await using var _ = db;
        var context = (await AiContextBuilder.BuildAsync(db, id)).Context;
        var prompt = PromptTemplateRegistry.BuildExplainFindingPrompt(context).PromptText;

        var completion = await new StubAiProvider().CompleteAsync(prompt);

        Assert.Equal(PromptRunStatus.Ok, AiResponseValidator.Validate(completion.Text, [context]));
    }
}
