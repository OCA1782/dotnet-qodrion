using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Qodrion.Worker.Common;
using Qodrion.Worker.Fingerprint;

namespace Qodrion.Worker.Analyzers;

/// <summary>
/// QD-DOTNET-SEC-002..005. `BuiltInRuleCatalog`'da (Api) tanımlı ama
/// hiçbir analyzer tarafından üretilmeyen 4 Security kuralını kapatır
/// (bkz. QODR-0059'un MVP çıkış kriterleri kontrol listesi — bu boşluk
/// QODR-0055'in gerçek repo doğrulamasında ampirik olarak ortaya çıktı).
/// `RoslynArchitectureAnalyzer` (QODR-0011/0017) ile aynı teknik karar:
/// tam `MSBuildWorkspace`/semantic model yerine yalnızca
/// `CSharpSyntaxTree.ParseText` ile syntax-tree seviyesinde, isim/tip
/// deseni tabanlı heuristik tespit — false-positive/negative payı
/// bilinçli olarak kabul edilmiştir.
/// </summary>
public class SecurityAnalyzer : IAnalyzer
{
    public string Name => "SecurityAnalyzer";
    public string Version => "1.0.0";

    private static readonly string[] WeakCryptoTypeNames = ["MD5", "SHA1", "DES", "TripleDES", "RC2"];

    private static readonly string[] SqlExecutionApiNames =
        ["SqlCommand", "ExecuteSqlRaw", "ExecuteSqlRawAsync", "FromSqlRaw"];

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var csFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored)
            .Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            // QODR-0117 — incremental scan: bkz. GitleaksSecretScanner'daki aynı yorum.
            .Where(f => context.ChangedFiles is null || context.ChangedFiles.Contains(f))
            .ToList();

        foreach (var file in csFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AnalyzeFile(file, findings);
        }

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private void AnalyzeFile(string file, List<Finding> findings)
    {
        string source;
        try
        {
            source = File.ReadAllText(file);
        }
        catch (IOException)
        {
            return;
        }

        var tree = CSharpSyntaxTree.ParseText(source, path: file);
        var root = tree.GetCompilationUnitRoot();

        foreach (var classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (IsController(classDecl))
            {
                AnalyzeControllerAuthorization(classDecl, file, findings);
            }
        }

        AnalyzeCorsPolicy(root, file, findings);
        AnalyzeWeakCrypto(root, file, findings);
        AnalyzeSqlInjectionRisk(root, file, findings);
    }

    private static bool IsController(ClassDeclarationSyntax classDecl) =>
        classDecl.Identifier.Text.EndsWith("Controller", StringComparison.Ordinal)
        || (classDecl.BaseList?.Types.Any(t =>
            {
                var name = t.Type.ToString();
                return name is "Controller" or "ControllerBase";
            }) ?? false);

    private void AnalyzeControllerAuthorization(ClassDeclarationSyntax classDecl, string file, List<Finding> findings)
    {
        var classHasAuthorize = HasAttribute(classDecl.AttributeLists, "Authorize");
        var classHasAllowAnonymous = HasAttribute(classDecl.AttributeLists, "AllowAnonymous");

        if (classHasAuthorize || classHasAllowAnonymous)
        {
            return;
        }

        foreach (var method in classDecl.Members.OfType<MethodDeclarationSyntax>())
        {
            var isHttpAction = method.AttributeLists
                .SelectMany(a => a.Attributes)
                .Any(a => a.Name.ToString().StartsWith("Http", StringComparison.Ordinal));

            if (!isHttpAction)
            {
                continue;
            }

            var methodHasAuthorize = HasAttribute(method.AttributeLists, "Authorize");
            var methodHasAllowAnonymous = HasAttribute(method.AttributeLists, "AllowAnonymous");

            if (!methodHasAuthorize && !methodHasAllowAnonymous)
            {
                findings.Add(CreateFinding("QD-DOTNET-SEC-002", Severity.High, file,
                    $"Controller '{classDecl.Identifier.Text}' action '{method.Identifier.Text}' [Authorize]/[AllowAnonymous] içermiyor."));
            }
        }
    }

    private static bool HasAttribute(SyntaxList<AttributeListSyntax> attributeLists, string attributeName) =>
        attributeLists.SelectMany(a => a.Attributes).Any(a =>
        {
            var name = a.Name.ToString();
            return name == attributeName || name == attributeName + "Attribute";
        });

    private void AnalyzeCorsPolicy(CompilationUnitSyntax root, string file, List<Finding> findings)
    {
        var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();

        var hasAllowAnyOrigin = invocations.Any(i => GetInvokedMemberName(i) == "AllowAnyOrigin");
        var hasAllowCredentials = invocations.Any(i => GetInvokedMemberName(i) == "AllowCredentials");

        if (hasAllowAnyOrigin && hasAllowCredentials)
        {
            findings.Add(CreateFinding("QD-DOTNET-SEC-003", Severity.High, file,
                "AllowAnyOrigin() ile AllowCredentials() birlikte kullanılıyor — tehlikeli CORS yapılandırması."));
        }
    }

    private void AnalyzeWeakCrypto(CompilationUnitSyntax root, string file, List<Finding> findings)
    {
        var usesWeakCrypto = root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(i => GetInvokedMemberName(i) == "Create" && IsWeakCryptoTarget(GetInvocationTargetName(i)));

        usesWeakCrypto |= root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Any(o => IsWeakCryptoTarget(o.Type.ToString()));

        if (usesWeakCrypto)
        {
            findings.Add(CreateFinding("QD-DOTNET-SEC-004", Severity.High, file,
                "Zayıf kriptografik algoritma (MD5/SHA1/DES/TripleDES/RC2) kullanımı tespit edildi."));
        }
    }

    private static bool IsWeakCryptoTarget(string typeName) =>
        WeakCryptoTypeNames.Any(w => typeName.StartsWith(w, StringComparison.Ordinal));

    private void AnalyzeSqlInjectionRisk(CompilationUnitSyntax root, string file, List<Finding> findings)
    {
        var hasRisk = root.DescendantNodes().OfType<ObjectCreationExpressionSyntax>()
            .Where(o => o.Type.ToString().Contains("SqlCommand", StringComparison.Ordinal))
            .Any(o => o.ArgumentList is not null && o.ArgumentList.Arguments.Any(a => IsDynamicSqlExpression(a.Expression)));

        hasRisk |= root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => SqlExecutionApiNames.Any(n => GetInvokedMemberName(i) == n))
            .Any(i => i.ArgumentList.Arguments.Any(a => IsDynamicSqlExpression(a.Expression)));

        if (hasRisk)
        {
            findings.Add(CreateFinding("QD-DOTNET-SEC-005", Severity.Critical, file,
                "SQL injection riski taşıyan dinamik sorgu birleştirme (string concatenation/interpolation) tespit edildi."));
        }
    }

    private static bool IsDynamicSqlExpression(ExpressionSyntax expression) =>
        expression is InterpolatedStringExpressionSyntax
        || (expression is BinaryExpressionSyntax binary
            && binary.IsKind(SyntaxKind.AddExpression)
            && (LooksLikeString(binary.Left) || LooksLikeString(binary.Right)));

    private static bool LooksLikeString(ExpressionSyntax expression) =>
        expression is LiteralExpressionSyntax literal && literal.IsKind(SyntaxKind.StringLiteralExpression)
        || expression is InterpolatedStringExpressionSyntax
        || expression is BinaryExpressionSyntax nested && nested.IsKind(SyntaxKind.AddExpression)
            && (LooksLikeString(nested.Left) || LooksLikeString(nested.Right));

    private static string GetInvokedMemberName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member ? member.Name.Identifier.Text : string.Empty;

    private static string GetInvocationTargetName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member ? member.Expression.ToString() : string.Empty;

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.Security,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: null,
        LineEnd: null,
        EvidenceType: "syntax",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "İlgili güvenlik kontrolünü (auth attribute/CORS policy/crypto algoritması/parametreli sorgu) gözden geçirin.");
}
