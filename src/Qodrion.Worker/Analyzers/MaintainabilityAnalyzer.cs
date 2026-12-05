using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-QUAL-001..005 — v6.1 PRD kapsam boşluğu (QODR-0121):
/// "Maintainability" kategorisi daha önce hiçbir analyzer'a bağlı
/// değildi. `RoslynArchitectureAnalyzer`/`SecurityAnalyzer` ile aynı
/// teknik karar (QODR-0011/0017): tam semantic model yerine yalnızca
/// `CSharpSyntaxTree.ParseText` ile syntax-tree seviyesinde heuristik
/// tespit — false-positive/negative payı bilinçli olarak kabul edilir.
/// Tamamen file-local'dır (incremental scan'de `ChangedFiles`'a göre
/// filtrelenir, bkz. QODR-0117).
/// </summary>
public class MaintainabilityAnalyzer : IAnalyzer
{
    public string Name => "MaintainabilityAnalyzer";
    public string Version => "2.0.0";

    private const int CyclomaticComplexityThreshold = 10;
    private const int LongMethodLineThreshold = 75;

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var allCsFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .ToList();
        // QODR-0117 — incremental scan: raporlama yalnızca değişen dosyalar için (derleme TÜM dosyalarla: tipler dosyalar arası çözülür).
        var reportFiles = allCsFiles.Where(f => context.ChangedFiles is null || context.ChangedFiles.Contains(f)).ToHashSet();

        // QODR-0179 — semantic model: `.Result`/`.Wait()` yalnızca alıcı gerçekten Task/ValueTask ise (ya da tipi çözümlenemiyorsa) bildirilir.
        var trees = SemanticCompilation.Parse(allCsFiles, cancellationToken);
        var compilation = trees.Count is > 0 and <= SemanticCompilation.MaxSharedFiles ? SemanticCompilation.Create(trees) : null;

        foreach (var tree in trees.Where(t => reportFiles.Contains(t.FilePath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AnalyzeTree(tree, compilation?.GetSemanticModel(tree), findings);
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private void AnalyzeTree(SyntaxTree tree, SemanticModel? model, List<Finding> findings)
    {
        var file = tree.FilePath;
        var root = tree.GetCompilationUnitRoot();

        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            AnalyzeComplexity(method, file, findings);
            AnalyzeLength(method, file, findings);
        }

        foreach (var catchClause in root.DescendantNodes().OfType<CatchClauseSyntax>())
        {
            AnalyzeCatchClause(catchClause, file, findings);
        }

        AnalyzeBlockingAsync(root, file, findings, model);
    }

    private void AnalyzeComplexity(MethodDeclarationSyntax method, string file, List<Finding> findings)
    {
        var decisionPoints = method.DescendantNodes().Count(IsDecisionPoint);
        var complexity = 1 + decisionPoints;
        if (complexity > CyclomaticComplexityThreshold)
        {
            findings.Add(CreateFinding("QD-DOTNET-QUAL-001", Severity.Medium, file,
                $"Method '{method.Identifier.Text}' yüksek cyclomatic complexity'ye sahip (~{complexity}, eşik: {CyclomaticComplexityThreshold})."));
        }
    }

    private void AnalyzeLength(MethodDeclarationSyntax method, string file, List<Finding> findings)
    {
        if (method.Body is null)
        {
            return;
        }

        var span = method.Body.GetLocation().GetLineSpan();
        var lineCount = span.EndLinePosition.Line - span.StartLinePosition.Line;
        if (lineCount > LongMethodLineThreshold)
        {
            findings.Add(CreateFinding("QD-DOTNET-QUAL-002", Severity.Medium, file,
                $"Method '{method.Identifier.Text}' çok uzun (~{lineCount} satır, eşik: {LongMethodLineThreshold})."));
        }
    }

    private void AnalyzeCatchClause(CatchClauseSyntax catchClause, string file, List<Finding> findings)
    {
        var block = catchClause.Block;
        if (block.Statements.Count == 0)
        {
            findings.Add(CreateFinding("QD-DOTNET-QUAL-003", Severity.High, file,
                "Tamamen boş catch bloğu tespit edildi — hata sessizce yutuluyor."));
            return;
        }

        var hasLogging = block.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(i => GetInvokedMemberName(i).Contains("Log", StringComparison.OrdinalIgnoreCase));
        var hasThrow = block.DescendantNodes().OfType<ThrowStatementSyntax>().Any();

        if (!hasLogging && !hasThrow)
        {
            findings.Add(CreateFinding("QD-DOTNET-QUAL-004", Severity.Medium, file,
                "Catch bloğu hatayı ne loglanıyor ne yeniden fırlatılıyor — sessizce yutuluyor olabilir."));
        }
    }

    private void AnalyzeBlockingAsync(CompilationUnitSyntax root, string file, List<Finding> findings, SemanticModel? model)
    {
        var hasBlockingWait = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(i => (GetInvokedMemberName(i) == "Wait" && i.Expression is MemberAccessExpressionSyntax waitMember && MayBeTask(waitMember.Expression, model))
                || (GetInvokedMemberName(i) == "GetResult" && GetInvocationTargetName(i).Contains("GetAwaiter", StringComparison.Ordinal)));

        var hasBlockingResult = root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Any(m => m.Name.Identifier.Text == "Result" && m.Parent is not MemberAccessExpressionSyntax && MayBeTask(m.Expression, model));

        if (hasBlockingWait || hasBlockingResult)
        {
            findings.Add(CreateFinding("QD-DOTNET-QUAL-005", Severity.Medium, file,
                "Blocking async çağrısı (.Result/.Wait()/.GetAwaiter().GetResult()) tespit edildi — deadlock riski taşıyabilir."));
        }
    }

    /// <summary>
    /// Alıcı Task/ValueTask (ya da türevi) mi? Tip çözümlenemiyorsa (üçüncü taraf, semantic yok) güvenli yön: Task SAYILIR (eski davranış).
    /// Projede tanımlı, Task'tan türemeyen sınıfların <c>Result</c> özelliği (örn. bir DTO'nun <c>Result</c> alanı) artık yanlış pozitif değildir.
    /// </summary>
    private static bool MayBeTask(ExpressionSyntax receiver, SemanticModel? model)
    {
        var type = model?.GetTypeInfo(receiver).Type;
        if (type is null or { TypeKind: TypeKind.Error })
        {
            return true;
        }

        for (var t = type; t is not null; t = t.BaseType)
        {
            if (t.Name is "Task" or "ValueTask" && t.ContainingNamespace?.ToDisplayString() == "System.Threading.Tasks")
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsDecisionPoint(SyntaxNode node) => node switch
    {
        IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax or WhileStatementSyntax
            or DoStatementSyntax or CatchClauseSyntax or ConditionalExpressionSyntax or SwitchSectionSyntax
            or CaseSwitchLabelSyntax => true,
        BinaryExpressionSyntax binary => binary.IsKind(SyntaxKind.LogicalAndExpression) || binary.IsKind(SyntaxKind.LogicalOrExpression),
        _ => false,
    };

    private static string GetInvokedMemberName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member ? member.Name.Identifier.Text : string.Empty;

    private static string GetInvocationTargetName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member ? member.Expression.ToString() : string.Empty;

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.Maintainability,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "syntax",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "İlgili maintainability sorununu (complexity/uzunluk/error handling/blocking async) gözden geçirin.");
}
