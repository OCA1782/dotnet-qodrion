using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Qodrion.Worker.Analyzers.DataFlow;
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
    public string Version => "2.1.0";

    private static readonly string[] WeakCryptoTypeNames = ["MD5", "SHA1", "DES", "TripleDES", "RC2"];

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        var findings = new List<Finding>();
        var ignored = FileSystemWalker.BuildIgnoreSet(context.IgnoreRules);
        var allFiles = FileSystemWalker.EnumerateFiles(context.RootPath, ignored).ToList();
        var allCsFiles = allFiles.Where(f => f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)).ToList();
        var csFiles = allCsFiles
            // QODR-0117 — incremental scan: bkz. GitleaksSecretScanner'daki aynı yorum.
            .Where(f => context.ChangedFiles is null || context.ChangedFiles.Contains(f))
            .ToList();

        // QODR-0179 — SEC-002: partial sınıflar ve kalıtım dosyalar arasında çözülür; bu yüzden sınıf yetki özeti TÜM .cs dosyalarından çıkarılır.
        var classIndex = BuildClassAuthorizationIndex(allCsFiles, cancellationToken);

        foreach (var file in csFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            AnalyzeFile(file, classIndex, findings);
        }

        // QODR-0179 — SEC-008: Razor/cshtml içinde kaçışsız çıktı.
        foreach (var view in allFiles.Where(f => IsViewFile(f) && (context.ChangedFiles is null || context.ChangedFiles.Contains(f))))
        {
            cancellationToken.ThrowIfCancellationRequested();
            AnalyzeViewFile(view, findings);
        }

        // QODR-0177 — SEC-005: proje genelinde veri akışı (taint) analizi; derleme TÜM dosyalarla kurulur, raporlama yalnızca değişen dosyalar için.
        AnalyzeSqlInjectionDataFlow(allCsFiles, csFiles.ToHashSet(), findings, cancellationToken);

        return Task.FromResult<IReadOnlyList<Finding>>(findings);
    }

    private sealed class ClassAuth
    {
        public bool HasAuthorize { get; set; }
        public bool HasAllowAnonymous { get; set; }
        public HashSet<string> Bases { get; } = new(StringComparer.Ordinal);
    }

    private static Dictionary<string, ClassAuth> BuildClassAuthorizationIndex(List<string> csFiles, CancellationToken cancellationToken)
    {
        var index = new Dictionary<string, ClassAuth>(StringComparer.Ordinal);
        foreach (var file in csFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string source;
            try
            {
                source = File.ReadAllText(file);
            }
            catch (IOException)
            {
                continue;
            }

            // Hızlı ön süzgeç (büyük depolarda her dosyayı ayrıştırmamak için): yalnızca denetleyici/yetki sözcüğü geçen dosyalar indekslenir.
            if (!source.Contains("Controller", StringComparison.Ordinal)
                && !source.Contains("Authorize", StringComparison.Ordinal)
                && !source.Contains("AllowAnonymous", StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var classDecl in CSharpSyntaxTree.ParseText(source, path: file).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>())
            {
                var name = classDecl.Identifier.Text;
                if (!index.TryGetValue(name, out var entry))
                {
                    index[name] = entry = new ClassAuth();
                }

                // partial bildirimlerin öznitelikleri birleşir (derleyici de böyle davranır).
                entry.HasAuthorize |= HasAttribute(classDecl.AttributeLists, "Authorize");
                entry.HasAllowAnonymous |= HasAttribute(classDecl.AttributeLists, "AllowAnonymous");
                foreach (var baseType in classDecl.BaseList?.Types ?? default)
                {
                    entry.Bases.Add(SimpleTypeName(baseType.Type.ToString()));
                }
            }
        }

        return index;
    }

    private static string SimpleTypeName(string typeName)
    {
        var generic = typeName.IndexOf('<');
        var bare = generic >= 0 ? typeName[..generic] : typeName;
        var dot = bare.LastIndexOf('.');
        return dot >= 0 ? bare[(dot + 1)..] : bare;
    }

    /// <summary>Sınıfın kendisinde ya da (derinlik ≤ 8) kalıtım zincirindeki bir sınıfta [Authorize]/[AllowAnonymous] var mı? Öznitelikler miras alınır.</summary>
    private static (bool Authorize, bool AllowAnonymous) ResolveClassAuth(string className, Dictionary<string, ClassAuth> index)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<(string Name, int Depth)>();
        queue.Enqueue((className, 0));
        var authorize = false;
        var anonymous = false;
        while (queue.Count > 0)
        {
            var (name, depth) = queue.Dequeue();
            if (!visited.Add(name) || !index.TryGetValue(name, out var entry))
            {
                continue;
            }

            authorize |= entry.HasAuthorize;
            anonymous |= entry.HasAllowAnonymous;
            if (depth < 8)
            {
                foreach (var baseName in entry.Bases)
                {
                    queue.Enqueue((baseName, depth + 1));
                }
            }
        }

        return (authorize, anonymous);
    }

    private void AnalyzeFile(string file, Dictionary<string, ClassAuth> classIndex, List<Finding> findings)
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

        // partial bir sınıf birden çok dosyada/blokta bildirilebilir: aynı (dosya, sınıf) için action'lar yalnızca bir kez işlenir.
        foreach (var classDecl in root.DescendantNodes().OfType<ClassDeclarationSyntax>())
        {
            if (IsController(classDecl))
            {
                AnalyzeControllerAuthorization(classDecl, file, classIndex, findings);
            }
        }

        AnalyzeMinimalApiAuthorization(root, tree, file, findings);
        AnalyzeCorsPolicy(root, file, findings);
        AnalyzeWeakCrypto(root, file, findings);
        AnalyzeTlsValidation(root, tree, file, findings);
        AnalyzeInsecureRandom(root, tree, file, findings);
    }

    private static bool IsController(ClassDeclarationSyntax classDecl) =>
        classDecl.Identifier.Text.EndsWith("Controller", StringComparison.Ordinal)
        || HasAttribute(classDecl.AttributeLists, "ApiController")
        || (classDecl.BaseList?.Types.Any(t =>
            {
                var name = SimpleTypeName(t.Type.ToString());
                return name is "Controller" or "ControllerBase";
            }) ?? false);

    private void AnalyzeControllerAuthorization(ClassDeclarationSyntax classDecl, string file, Dictionary<string, ClassAuth> classIndex, List<Finding> findings)
    {
        var (classHasAuthorize, classHasAllowAnonymous) = ResolveClassAuth(classDecl.Identifier.Text, classIndex);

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

    private static readonly string[] MinimalApiVerbs = ["MapGet", "MapPost", "MapPut", "MapDelete", "MapPatch"];
    private static readonly string[] MinimalApiRootReceivers = ["app", "endpoints", "routes", "webApplication", "builder"];

    /// <summary>
    /// QODR-0179 — minimal API: <c>app.MapGet(...)</c> zincirinde <c>RequireAuthorization()</c>/<c>AllowAnonymous()</c> yoksa bulgu. Muhafazakâr:
    /// grup değişkeni (<c>group.MapGet</c>), dosyada <c>MapGroup(...).RequireAuthorization</c>, <c>FallbackPolicy</c> ya da sağlık/swagger yolları → bulgu yok.
    /// </summary>
    private void AnalyzeMinimalApiAuthorization(CompilationUnitSyntax root, SyntaxTree tree, string file, List<Finding> findings)
    {
        var invocations = root.DescendantNodes().OfType<InvocationExpressionSyntax>().ToList();
        var verbCalls = invocations.Where(i => i.Expression is MemberAccessExpressionSyntax m && MinimalApiVerbs.Contains(m.Name.Identifier.Text)).ToList();
        if (verbCalls.Count == 0)
        {
            return;
        }

        var fileText = root.ToFullString();
        if (fileText.Contains("FallbackPolicy", StringComparison.Ordinal)
            || fileText.Contains("RequireAuthorization", StringComparison.Ordinal) && fileText.Contains("MapGroup", StringComparison.Ordinal))
        {
            return;
        }

        foreach (var call in verbCalls)
        {
            var member = (MemberAccessExpressionSyntax)call.Expression;
            if (member.Expression is not IdentifierNameSyntax receiver || !MinimalApiRootReceivers.Contains(receiver.Identifier.Text))
            {
                continue; // grup/yerel değişken: yetki grup düzeyinde olabilir
            }

            var path = call.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax lit ? lit.Token.ValueText : string.Empty;
            if (path.Contains("health", StringComparison.OrdinalIgnoreCase) || path.Contains("swagger", StringComparison.OrdinalIgnoreCase)
                || path.Contains("ping", StringComparison.OrdinalIgnoreCase) || path.Contains("metrics", StringComparison.OrdinalIgnoreCase) || path == "/")
            {
                continue;
            }

            // Zincirin devamı: app.MapGet(...).RequireAuthorization() — çağrının üst ifadelerinde ara.
            var chainHasAuth = false;
            SyntaxNode? node = call;
            while (node?.Parent is MemberAccessExpressionSyntax parentMember && parentMember.Parent is InvocationExpressionSyntax parentCall)
            {
                if (parentMember.Name.Identifier.Text is "RequireAuthorization" or "AllowAnonymous")
                {
                    chainHasAuth = true;
                    break;
                }

                node = parentCall;
            }

            // İşleyici lambda/metodunda [Authorize]/[AllowAnonymous] özniteliği (ör. .MapGet("/x", [Authorize] () => ...)).
            var handlerHasAttr = call.ArgumentList.Arguments.Skip(1)
                .Any(a => a.Expression.DescendantNodesAndSelf().OfType<AttributeSyntax>().Any(at => at.Name.ToString() is "Authorize" or "AllowAnonymous" or "AuthorizeAttribute"));

            if (!chainHasAuth && !handlerHasAttr)
            {
                findings.Add(CreateFinding("QD-DOTNET-SEC-002", Severity.High, file,
                    $"Minimal API endpoint '{member.Name.Identifier.Text}(\"{path}\")' RequireAuthorization()/AllowAnonymous() içermiyor.",
                    line: tree.GetLineSpan(call.Span).StartLinePosition.Line + 1));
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

        // QODR-0179 — HashAlgorithm.Create("MD5") / CryptoConfig.CreateFromName("SHA1") (algoritma ADI string olarak verilir).
        usesWeakCrypto |= root.DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Any(i => GetInvokedMemberName(i) is "Create" or "CreateFromName"
                && SimpleTypeName(GetInvocationTargetName(i)) is "HashAlgorithm" or "CryptoConfig" or "SymmetricAlgorithm" or "KeyedHashAlgorithm"
                && i.ArgumentList.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax { Token.ValueText: var alg }
                && IsWeakCryptoTarget(alg.ToUpperInvariant()));

        // HashAlgorithmName.MD5/SHA1 (Rfc2898DeriveBytes, RSA.SignData, HMAC vb. için) ve CipherMode.ECB.
        usesWeakCrypto |= root.DescendantNodes().OfType<MemberAccessExpressionSyntax>()
            .Any(m => m.Name.Identifier.Text is "MD5" or "SHA1" or "ECB"
                && ((m.Expression is IdentifierNameSyntax { Identifier.Text: "HashAlgorithmName" } && m.Name.Identifier.Text is "MD5" or "SHA1")
                    || (m.Expression is IdentifierNameSyntax { Identifier.Text: "CipherMode" } && m.Name.Identifier.Text is "ECB")));

        if (usesWeakCrypto)
        {
            findings.Add(CreateFinding("QD-DOTNET-SEC-004", Severity.High, file,
                "Zayıf kriptografik algoritma/mod (MD5/SHA1/DES/TripleDES/RC2/ECB) kullanımı tespit edildi."));
        }
    }

    private static bool IsWeakCryptoTarget(string typeName) =>
        WeakCryptoTypeNames.Any(w => typeName.StartsWith(w, StringComparison.Ordinal));

    private static readonly string[] CertificateCallbackNames = ["ServerCertificateCustomValidationCallback", "ServerCertificateValidationCallback", "RemoteCertificateValidationCallback"];
    private static readonly string[] LegacyTlsProtocols = ["Ssl2", "Ssl3", "Tls", "Tls11", "SystemDefault"];

    /// <summary>
    /// QODR-0179 — SEC-006: TLS sertifika doğrulamasının kapatılması (<c>=&gt; true</c> callback, <c>DangerousAcceptAnyServerCertificateValidator</c>)
    /// ve eski protokol sürümleri (<c>SecurityProtocolType.Ssl3/Tls/Tls11</c>). Dosya başına tek bulgu (ilk ihlalin satırı).
    /// </summary>
    private void AnalyzeTlsValidation(CompilationUnitSyntax root, SyntaxTree tree, string file, List<Finding> findings)
    {
        foreach (var node in root.DescendantNodes())
        {
            string? reason = null;
            switch (node)
            {
                case MemberAccessExpressionSyntax m when m.Name.Identifier.Text == "DangerousAcceptAnyServerCertificateValidator":
                    reason = "DangerousAcceptAnyServerCertificateValidator tüm sertifikaları kabul eder.";
                    break;
                case AssignmentExpressionSyntax a when IsCertificateCallbackTarget(a.Left) && AlwaysReturnsTrue(a.Right):
                    reason = "Sertifika doğrulama callback'i koşulsuz true döndürüyor (MITM'e açık).";
                    break;
                case AssignmentExpressionSyntax a when SimpleName(a.Left) == "SecurityProtocol"
                    && a.Right.DescendantNodesAndSelf().OfType<MemberAccessExpressionSyntax>().Any(m => LegacyTlsProtocols.Contains(m.Name.Identifier.Text) && m.Expression.ToString() is "SecurityProtocolType" or "SslProtocols"):
                    reason = "Eski/güvensiz TLS protokol sürümü (SSL3/TLS1.0/1.1) zorlanıyor.";
                    break;
            }

            if (reason is not null)
            {
                findings.Add(CreateFinding("QD-DOTNET-SEC-006", Severity.High, file, $"TLS doğrulaması zayıflatılmış: {reason}",
                    line: tree.GetLineSpan(node.Span).StartLinePosition.Line + 1));
                return;
            }
        }
    }

    private static string? SimpleName(ExpressionSyntax expression) =>
        expression is MemberAccessExpressionSyntax m ? m.Name.Identifier.Text : (expression as IdentifierNameSyntax)?.Identifier.Text;

    private static bool IsCertificateCallbackTarget(ExpressionSyntax left) =>
        SimpleName(left) is { } name && CertificateCallbackNames.Contains(name);

    /// <summary>Lambda / anonim metot gövdesi sabit <c>true</c> mu? (<c>(a,b,c,d) =&gt; true</c>, <c>delegate { return true; }</c>, tek <c>return true;</c> bloğu.)</summary>
    private static bool AlwaysReturnsTrue(ExpressionSyntax right)
    {
        switch (right)
        {
            case LambdaExpressionSyntax lambda:
                return lambda.ExpressionBody is LiteralExpressionSyntax { RawKind: (int)SyntaxKind.TrueLiteralExpression }
                    || IsSingleReturnTrue(lambda.Block);
            case AnonymousMethodExpressionSyntax anonymous:
                return IsSingleReturnTrue(anonymous.Block);
            default:
                return false;
        }
    }

    private static bool IsSingleReturnTrue(BlockSyntax? block) =>
        block is { Statements: [ReturnStatementSyntax { Expression: LiteralExpressionSyntax { RawKind: (int)SyntaxKind.TrueLiteralExpression } }] };

    private static readonly System.Text.RegularExpressions.Regex SensitiveNamePattern = new(
        "token|password|passwd|pwd|otp|secret|salt|nonce|apikey|api_key|session|csrf|verification|resetcode|temppass|sifre|parola",
        System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>
    /// QODR-0179 — SEC-007: kriptografik olmayan <c>System.Random</c> ile güvenlik değeri üretimi. Yalnızca <c>new Random()</c> /
    /// <c>Random.Shared</c> kullanımı, çevreleyen üye/değişken/sınıf adı güvenlik terimi (token, password, otp, salt, session…) içeriyorsa raporlanır
    /// (rastgele sayı kullanan her yeri işaretlemek gürültü olurdu).
    /// </summary>
    private void AnalyzeInsecureRandom(CompilationUnitSyntax root, SyntaxTree tree, string file, List<Finding> findings)
    {
        foreach (var node in root.DescendantNodes())
        {
            var isRandom = node switch
            {
                ObjectCreationExpressionSyntax creation => SimpleTypeName(creation.Type.ToString()) == "Random",
                ImplicitObjectCreationExpressionSyntax implicitCreation =>
                    implicitCreation.Parent is EqualsValueClauseSyntax { Parent: VariableDeclaratorSyntax { Parent: VariableDeclarationSyntax decl } } && SimpleTypeName(decl.Type.ToString()) == "Random",
                MemberAccessExpressionSyntax member => member.Name.Identifier.Text == "Shared" && member.Expression.ToString() is "Random" or "System.Random",
                _ => false,
            };

            if (!isRandom)
            {
                continue;
            }

            var context = string.Join(' ', node.Ancestors().Select(ContextName).Where(n => n is not null));
            if (SensitiveNamePattern.IsMatch(context))
            {
                findings.Add(CreateFinding("QD-DOTNET-SEC-007", Severity.Medium, file,
                    "Güvenlik değeri (token/parola/OTP/salt…) kriptografik olmayan System.Random ile üretiliyor; RandomNumberGenerator kullanın.",
                    line: tree.GetLineSpan(node.Span).StartLinePosition.Line + 1));
                return;
            }
        }
    }

    private static string? ContextName(SyntaxNode node) => node switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        PropertyDeclarationSyntax p => p.Identifier.Text,
        VariableDeclaratorSyntax v => v.Identifier.Text,
        ClassDeclarationSyntax c => c.Identifier.Text,
        LocalFunctionStatementSyntax l => l.Identifier.Text,
        _ => null,
    };

    private static bool IsViewFile(string file) =>
        file.EndsWith(".cshtml", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".razor", StringComparison.OrdinalIgnoreCase);

    // @Html.Raw(x) (x sabit string değilse) ve Blazor (MarkupString)x; sabit literal güvenlidir.
    private static readonly System.Text.RegularExpressions.Regex RawOutputPattern = new(
        @"Html\.Raw\(\s*(?!""[^""]*""\s*\))|\(\s*MarkupString\s*\)\s*(?!""[^""]*""\s*[;)}])",
        System.Text.RegularExpressions.RegexOptions.Compiled,
        TimeSpan.FromSeconds(1));

    /// <summary>QODR-0179 — SEC-008: Razor/cshtml'de <c>Html.Raw(değişken)</c> / <c>(MarkupString)değişken</c> → kaçışsız HTML çıktısı (XSS).</summary>
    private void AnalyzeViewFile(string file, List<Finding> findings)
    {
        string text;
        try
        {
            text = File.ReadAllText(file);
        }
        catch (IOException)
        {
            return;
        }

        var match = RawOutputPattern.Match(text);
        if (!match.Success)
        {
            return;
        }

        var line = text.AsSpan(0, match.Index).Count('\n') + 1;
        findings.Add(CreateFinding("QD-DOTNET-SEC-008", Severity.High, file,
            "Razor görünümünde kaçışsız HTML çıktısı (Html.Raw/MarkupString) sabit olmayan bir değerle kullanılıyor — XSS riski.",
            line: line));
    }

    private void AnalyzeSqlInjectionDataFlow(List<string> allCsFiles, HashSet<string> reportFiles, List<Finding> findings, CancellationToken cancellationToken)
    {
        if (reportFiles.Count == 0)
        {
            return;
        }

        var trees = SemanticCompilation.Parse(allCsFiles, cancellationToken);
        IEnumerable<SqlTaintHit> hits;
        if (trees.Count <= SemanticCompilation.MaxSharedFiles)
        {
            hits = new SqlTaintAnalysis(SemanticCompilation.Create(trees)).Analyze(reportFiles, cancellationToken);
        }
        else
        {
            // Çok büyük depo: dosya başına derleme (dosya içi akış korunur; dosyalar arası özet yok).
            hits = trees.Where(t => reportFiles.Contains(t.FilePath))
                .SelectMany(t => new SqlTaintAnalysis(SemanticCompilation.Create([t])).Analyze(reportFiles, cancellationToken));
        }

        foreach (var hit in hits)
        {
            var origin = hit.Origin;
            var (severity, confidence) = hit.Definite
                ? (Severity.Critical, Confidence.High)
                : origin.StartsWith("parametre", StringComparison.Ordinal) ? (Severity.Critical, Confidence.Medium) : (Severity.High, Confidence.Low);

            findings.Add(new Finding(
                RuleId: "QD-DOTNET-SEC-005",
                Title: $"SQL injection riski: {hit.Trace} [{hit.Sink}].",
                Category: FindingCategory.Security,
                Severity: severity,
                Confidence: confidence,
                FilePath: hit.File,
                LineStart: hit.Line,
                LineEnd: hit.Line,
                EvidenceType: "dataflow",
                EvidenceHash: null,
                AnalyzerName: Name,
                AnalyzerVersion: Version,
                RemediationHint: "Sorguyu parametreli yazın (SqlParameter / @param, EF Core FromSql/ExecuteSql ya da *Interpolated); tablo/kolon adları için sabit bir beyaz liste kullanın."));
        }
    }

    private static string GetInvokedMemberName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member ? member.Name.Identifier.Text : string.Empty;

    private static string GetInvocationTargetName(InvocationExpressionSyntax invocation) =>
        invocation.Expression is MemberAccessExpressionSyntax member ? member.Expression.ToString() : string.Empty;

    private Finding CreateFinding(string ruleId, Severity severity, string filePath, string title, int? line = null) => new(
        RuleId: ruleId,
        Title: title,
        Category: FindingCategory.Security,
        Severity: severity,
        Confidence: Confidence.Medium,
        FilePath: filePath,
        LineStart: line,
        LineEnd: line,
        EvidenceType: "syntax",
        EvidenceHash: null,
        AnalyzerName: Name,
        AnalyzerVersion: Version,
        RemediationHint: "İlgili güvenlik kontrolünü (auth attribute/CORS policy/crypto algoritması/TLS doğrulaması/çıktı kaçışı/parametreli sorgu) gözden geçirin.");
}
