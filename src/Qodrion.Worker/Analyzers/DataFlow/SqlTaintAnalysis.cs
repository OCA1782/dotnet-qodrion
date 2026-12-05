using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Qodrion.Worker.Analyzers.DataFlow;

/// <summary>Bir SQL-injection bulgusu: sink konumu, güven/ciddiyet ve okunur iz.</summary>
public record SqlTaintHit(string File, int Line, string Sink, string Origin, bool Definite, string Trace);

/// <summary>
/// QODR-0177 — SEC-005 için <b>taint (veri akışı) analizi</b>. Eski kural yalnızca doğrudan <c>new SqlCommand("..." + x)</c> ifadesini yakalıyordu:
/// sorgu önce bir değişkende birleştirilirse, StringBuilder/Format/Join ile kurulursa ya da bir yardımcı metottan dönerse KAÇIRIYORDU; öte yandan
/// tamsayı/sabit birleştirmeleri yanlış pozitif üretiyordu.
/// <list type="bullet">
/// <item><b>Etiketler:</b> her ifadenin taint'i bir etiket kümesidir — <c>REQ</c> (kesin kullanıcı girdisi: <c>Request.Query/Form/…</c>, Minimal API lambda parametresi),
/// <c>P{i}:{ad}</c> (metot parametresi: çağıran belirler), <c>UNK</c> (sabit olmayan, kökeni bilinmeyen dize: alan/özellik/çözümlenemeyen çağrı).</item>
/// <item><b>Yayılım:</b> atama, <c>+=</c>, birleştirme, enterpolasyon, <c>string.Format/Concat/Join</c>, dize koruyan metotlar (<c>Trim/Replace/ToLower…</c>),
/// <c>StringBuilder.Append*</c> → <c>ToString</c>, liste <c>Add</c> → <c>Join</c>, <c>?:</c>, <c>??</c>, <c>await</c>. Akış-duyarsız (bir değişkene HERHANGİ bir yerde atanan taint'li değer onu taint'li yapar) — bilinçli, güvenli yön.</item>
/// <item><b>Temizleyiciler:</b> sabitler (<c>const</c>, <c>nameof</c>, literal) ve tür bilgisiyle <b>enjekte edilemeyen tipler</b> (sayısal, bool, enum, Guid, DateTime…): <c>"… WHERE id=" + id</c> (int) güvenlidir.
/// <c>FromSql</c>/<c>ExecuteSql</c>/<c>*Interpolated</c> (EF Core parametreleştirir) sink DEĞİLDİR.</item>
/// <item><b>Metotlar arası:</b> her metot için özet — (a) hangi parametreleri sink'e akar, (b) dönüşü hangi parametrelere/kullanıcı girdisine bağlı — sabit noktaya kadar (≤ 4 tur) hesaplanır;
/// özel yardımcı metotlar çağrı yerinden izlenir. Public/protected metotların parametreleri "dışarıdan gelen" sayılır (controller action → yüksek güven).</item>
/// </list>
/// Sınırlar (belgeli): alan/özellik üzerinden akış, yansıma/delegeler, koleksiyon elemanı duyarlılığı, beyaz liste doğrulaması (<c>if (!allowed.Contains(x)) throw</c>) tanınmaz.
/// </summary>
public sealed class SqlTaintAnalysis(Compilation compilation)
{
    private const string Req = "REQ";
    private const string Unknown = "UNK";

    private static readonly string[] SinkConstructorTypes =
        ["SqlCommand", "NpgsqlCommand", "MySqlCommand", "OracleCommand", "SqliteCommand", "OleDbCommand", "OdbcCommand", "SqlDataAdapter", "NpgsqlDataAdapter", "MySqlDataAdapter"];

    /// <summary>EF Core / Dapper / ADO.NET'te SQL METNİ alan (ilk argüman) metotlar. *Interpolated/FromSql/ExecuteSql parametreleştirilir → sink değil.</summary>
    private static readonly string[] SinkMethodNames =
    [
        "ExecuteSqlRaw", "ExecuteSqlRawAsync", "ExecuteSqlCommand", "ExecuteSqlCommandAsync", "FromSqlRaw", "SqlQueryRaw",
        "Query", "QueryAsync", "QueryFirst", "QueryFirstAsync", "QueryFirstOrDefault", "QueryFirstOrDefaultAsync", "QuerySingle", "QuerySingleAsync",
        "QuerySingleOrDefault", "QuerySingleOrDefaultAsync", "QueryMultiple", "QueryMultipleAsync", "Execute", "ExecuteAsync", "ExecuteScalar", "ExecuteScalarAsync", "ExecuteReader", "ExecuteReaderAsync",
    ];

    /// <summary>Çağrı yalnızca ilk argümanı DİNAMİK dize ise sink sayılır (Execute/Query gibi genel adlarda gürültüyü keser).</summary>
    private static readonly string[] GenericSinkNames = ["Query", "QueryAsync", "Execute", "ExecuteAsync", "ExecuteScalar", "ExecuteScalarAsync", "ExecuteReader", "ExecuteReaderAsync", "QueryFirst", "QueryFirstAsync", "QueryFirstOrDefault", "QueryFirstOrDefaultAsync", "QuerySingle", "QuerySingleAsync", "QuerySingleOrDefault", "QuerySingleOrDefaultAsync", "QueryMultiple", "QueryMultipleAsync"];

    private static readonly string[] StringPreservingMethods =
        ["Trim", "TrimStart", "TrimEnd", "ToLower", "ToUpper", "ToLowerInvariant", "ToUpperInvariant", "Replace", "Substring", "Insert", "Remove", "PadLeft", "PadRight",
         "Normalize", "Concat", "Join", "Format", "ToString", "Clone", "Copy", "Intern", "Escape"];

    private static readonly string[] CollectingMethods = ["Append", "AppendLine", "AppendFormat", "Insert", "Add", "AddRange", "Push", "Enqueue", "Prepend", "Replace"];

    private static readonly string[] RequestMembers = ["Query", "Form", "Headers", "Cookies", "RouteValues", "Path", "QueryString", "Body", "Url", "RawUrl", "Params", "Item"];

    private static readonly string[] MinimalApiMappers = ["MapGet", "MapPost", "MapPut", "MapDelete", "MapPatch", "Map", "MapMethods"];

    private sealed record Summary(HashSet<int> SinkParams, HashSet<int> ReturnFromParams, bool ReturnsRequest);

    private readonly Dictionary<IMethodSymbol, Summary> _summaries = new(SymbolEqualityComparer.Default);

    public IReadOnlyList<SqlTaintHit> Analyze(IReadOnlySet<string> reportFiles, CancellationToken cancellationToken)
    {
        var methods = compilation.SyntaxTrees
            .SelectMany(t => t.GetRoot(cancellationToken).DescendantNodes().OfType<BaseMethodDeclarationSyntax>()
                .Where(m => m.Body is not null || (m as MethodDeclarationSyntax)?.ExpressionBody is not null))
            .ToList();

        // Özetler: sabit noktaya kadar (≤ 4 tur); her tur diğer metotların güncel özetini kullanır.
        for (var round = 0; round < 4; round++)
        {
            var changed = false;
            foreach (var method in methods)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var result = AnalyzeMethod(method, collectHits: false);
                if (result.Symbol is null)
                {
                    continue;
                }

                if (!_summaries.TryGetValue(result.Symbol, out var old) || !SameSummary(old, result.Summary))
                {
                    _summaries[result.Symbol] = result.Summary;
                    changed = true;
                }
            }

            if (!changed)
            {
                break;
            }
        }

        var hits = new List<SqlTaintHit>();
        foreach (var method in methods.Where(m => reportFiles.Contains(m.SyntaxTree.FilePath)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            hits.AddRange(AnalyzeMethod(method, collectHits: true).Hits);
        }

        // Aynı sink konumu bir kez (iç içe lambda/yerel işlev iki kez gezilebilir).
        return hits.GroupBy(h => (h.File, h.Line, h.Sink)).Select(g => g.First()).OrderBy(h => h.File, StringComparer.Ordinal).ThenBy(h => h.Line).ToList();
    }

    private static bool SameSummary(Summary a, Summary b) =>
        a.ReturnsRequest == b.ReturnsRequest && a.SinkParams.SetEquals(b.SinkParams) && a.ReturnFromParams.SetEquals(b.ReturnFromParams);

    // ------------------------------------------------------------------ bir metodun analizi

    private sealed record MethodResult(IMethodSymbol? Symbol, Summary Summary, List<SqlTaintHit> Hits);

    private MethodResult AnalyzeMethod(BaseMethodDeclarationSyntax method, bool collectHits)
    {
        var model = compilation.GetSemanticModel(method.SyntaxTree);
        var symbol = model.GetDeclaredSymbol(method) as IMethodSymbol;
        var env = new Dictionary<ISymbol, HashSet<string>>(SymbolEqualityComparer.Default);
        var paramInfo = new Dictionary<string, (string Name, bool IsString)>();

        var isEntry = symbol is { DeclaredAccessibility: Accessibility.Public or Accessibility.Protected or Accessibility.ProtectedOrInternal };
        var isAction = symbol is not null && IsControllerAction(symbol, method);

        if (symbol is not null)
        {
            for (var i = 0; i < symbol.Parameters.Length; i++)
            {
                var p = symbol.Parameters[i];
                if (!IsUserControllableType(p.Type))
                {
                    continue;
                }

                var label = $"P{i}:{p.Name}";
                env[p] = [label];
                paramInfo[label] = (p.Name, true);
            }
        }

        // Minimal API: Map*(…, (string id) => …) lambda parametreleri doğrudan kullanıcı girdisidir.
        foreach (var lambda in method.DescendantNodes().OfType<ParenthesizedLambdaExpressionSyntax>().Cast<AnonymousFunctionExpressionSyntax>()
                     .Concat(method.DescendantNodes().OfType<SimpleLambdaExpressionSyntax>()))
        {
            if (lambda.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax inv } } && MinimalApiMappers.Contains(InvokedName(inv)))
            {
                foreach (var p in LambdaParameters(lambda).Select(l => model.GetDeclaredSymbol(l)).OfType<IParameterSymbol>().Where(p => !IsInjectionSafeType(p.Type)))
                {
                    env[p] = [Req];
                }
            }
        }

        // Akış-duyarsız sabit nokta: taint'li bir değer bir değişkene HERHANGİ bir yerde atanırsa o değişken taint'lidir.
        for (var pass = 0; pass < 6; pass++)
        {
            var changed = false;
            foreach (var node in method.DescendantNodes())
            {
                changed |= Propagate(node, model, env);
            }

            if (!changed)
            {
                break;
            }
        }

        var sinkParams = new HashSet<int>();
        var returnFromParams = new HashSet<int>();
        var returnsRequest = false;
        var hits = new List<SqlTaintHit>();

        foreach (var node in method.DescendantNodes())
        {
            switch (node)
            {
                case ReturnStatementSyntax { Expression: { } ret } when OwnerIs(ret, method):
                    CollectReturn(Eval(ret, model, env), ref returnsRequest, returnFromParams);
                    break;
                case ArrowExpressionClauseSyntax arrow when arrow.Parent == method && arrow.Expression is { } expr:
                    CollectReturn(Eval(expr, model, env), ref returnsRequest, returnFromParams);
                    break;
            }

            foreach (var (sinkNode, sqlExpr, sinkName, viaMethod) in FindSinks(node, model))
            {
                var labels = Eval(sqlExpr, model, env);
                if (labels.Count == 0)
                {
                    continue;
                }

                foreach (var label in labels.Where(l => l.StartsWith('P')))
                {
                    sinkParams.Add(int.Parse(label[1..label.IndexOf(':')]));
                }

                if (collectHits && ShouldReport(labels, isEntry, isAction, sqlExpr, out var definite))
                {
                    hits.Add(new SqlTaintHit(
                        method.SyntaxTree.FilePath, Line(sinkNode), viaMethod is null ? sinkName : $"{sinkName} (via {viaMethod})",
                        Describe(labels, paramInfo), definite, TraceOf(sqlExpr, labels, paramInfo, sinkNode)));
                }
            }
        }

        return new MethodResult(symbol, new Summary(sinkParams, returnFromParams, returnsRequest), hits);
    }

    private static void CollectReturn(HashSet<string> labels, ref bool returnsRequest, HashSet<int> returnFromParams)
    {
        returnsRequest |= labels.Contains(Req);
        foreach (var label in labels.Where(l => l.StartsWith('P')))
        {
            returnFromParams.Add(int.Parse(label[1..label.IndexOf(':')]));
        }
    }

    /// <summary>Dönüş ifadesi bu metoda mı ait (iç içe lambda/yerel işlevin dönüşü değil)?</summary>
    private static bool OwnerIs(SyntaxNode node, BaseMethodDeclarationSyntax method) =>
        node.Ancestors().FirstOrDefault(a => a is BaseMethodDeclarationSyntax or AnonymousFunctionExpressionSyntax or LocalFunctionStatementSyntax) == method;

    /// <summary>
    /// Raporlama kuralı: kesin kullanıcı girdisi (REQ) → her zaman (yüksek güven). Parametre kökenli → yalnızca dışarıya açık metot (public/protected) ve parametre dize benzeri;
    /// özel/internal yardımcılar çağrı yerinden (özet) raporlanır. Yalnızca UNK (kökeni bilinmeyen dinamik dize) → yalnızca sözdizimsel olarak dinamik ifadede (düşük güven).
    /// </summary>
    private static bool ShouldReport(HashSet<string> labels, bool isEntry, bool isAction, ExpressionSyntax sqlExpr, out bool definite)
    {
        definite = labels.Contains(Req) || (isAction && labels.Any(l => l.StartsWith('P')));
        if (labels.Contains(Req))
        {
            return true;
        }

        if (labels.Any(l => l.StartsWith('P')))
        {
            return isEntry;
        }

        return IsSyntacticallyDynamic(sqlExpr);
    }

    private static bool IsControllerAction(IMethodSymbol symbol, BaseMethodDeclarationSyntax method)
    {
        if (method.AttributeLists.SelectMany(a => a.Attributes).Any(a => a.Name.ToString().StartsWith("Http", StringComparison.Ordinal)))
        {
            return true;
        }

        for (var t = symbol.ContainingType; t is not null; t = t.BaseType)
        {
            if (t.Name.EndsWith("Controller", StringComparison.Ordinal) || t.Name is "ControllerBase" or "PageModel" or "Hub")
            {
                return symbol.DeclaredAccessibility == Accessibility.Public;
            }
        }

        return false;
    }

    // ------------------------------------------------------------------ yayılım (değişkenlere atamalar)

    private bool Propagate(SyntaxNode node, SemanticModel model, Dictionary<ISymbol, HashSet<string>> env)
    {
        switch (node)
        {
            case VariableDeclaratorSyntax { Initializer: { } init } declarator:
                return Merge(env, model.GetDeclaredSymbol(declarator), Eval(init.Value, model, env));

            case AssignmentExpressionSyntax assignment when assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) || assignment.IsKind(SyntaxKind.AddAssignmentExpression):
                return Merge(env, model.GetSymbolInfo(assignment.Left).Symbol, Eval(assignment.Right, model, env));

            case ForEachStatementSyntax forEach:
                return Merge(env, model.GetDeclaredSymbol(forEach), Eval(forEach.Expression, model, env));

            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax member } invocation when CollectingMethods.Contains(member.Name.Identifier.Text):
            {
                var changed = false;
                // Akıcı zincir `sb.Append(a).Append(b)`: kök alıcı (sb) bulunur; zincirdeki her çağrı ayrı gezilir.
                var receiver = model.GetSymbolInfo(RootReceiver(member.Expression)).Symbol;
                foreach (var arg in invocation.ArgumentList.Arguments)
                {
                    changed |= Merge(env, receiver, Eval(arg.Expression, model, env));
                }

                return changed;
            }
        }

        return false;
    }

    private static ExpressionSyntax RootReceiver(ExpressionSyntax expression)
    {
        while (true)
        {
            switch (expression)
            {
                case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax m }:
                    expression = m.Expression;
                    break;
                case ParenthesizedExpressionSyntax p:
                    expression = p.Expression;
                    break;
                default:
                    return expression;
            }
        }
    }

    private static bool Merge(Dictionary<ISymbol, HashSet<string>> env, ISymbol? target, HashSet<string> labels)
    {
        if (target is null || labels.Count == 0 || target is IFieldSymbol or IPropertySymbol)
        {
            return false; // alan/özellik üzerinden akış izlenmez (belgeli sınır)
        }

        if (!env.TryGetValue(target, out var existing))
        {
            env[target] = [.. labels];
            return true;
        }

        var before = existing.Count;
        existing.UnionWith(labels);
        return existing.Count != before;
    }

    // ------------------------------------------------------------------ ifade taint'i

    private HashSet<string> Eval(ExpressionSyntax expression, SemanticModel model, Dictionary<ISymbol, HashSet<string>> env)
    {
        var constant = model.GetConstantValue(expression);
        if (constant.HasValue)
        {
            return [];
        }

        var type = model.GetTypeInfo(expression).Type;
        if (type is not null && IsInjectionSafeType(type))
        {
            return []; // sayısal/bool/enum/Guid/DateTime…: SQL'e enjekte edilemez
        }

        switch (expression)
        {
            case ParenthesizedExpressionSyntax p:
                return Eval(p.Expression, model, env);
            case CastExpressionSyntax c:
                return Eval(c.Expression, model, env);
            case AwaitExpressionSyntax a:
                return Eval(a.Expression, model, env);
            case PostfixUnaryExpressionSyntax postfix when postfix.IsKind(SyntaxKind.SuppressNullableWarningExpression):
                return Eval(postfix.Operand, model, env);
            case LiteralExpressionSyntax:
                return [];
            case InterpolatedStringExpressionSyntax interpolated:
                return Union(interpolated.Contents.OfType<InterpolationSyntax>().Select(i => Eval(i.Expression, model, env)));
            case BinaryExpressionSyntax binary when binary.IsKind(SyntaxKind.AddExpression) || binary.IsKind(SyntaxKind.CoalesceExpression):
                return Union([Eval(binary.Left, model, env), Eval(binary.Right, model, env)]);
            case ConditionalExpressionSyntax conditional:
                return Union([Eval(conditional.WhenTrue, model, env), Eval(conditional.WhenFalse, model, env)]);
            case IdentifierNameSyntax or MemberAccessExpressionSyntax or ElementAccessExpressionSyntax or MemberBindingExpressionSyntax:
                return EvalReference(expression, model, env);
            case ConditionalAccessExpressionSyntax access:
                return Union([Eval(access.Expression, model, env), Eval(access.WhenNotNull, model, env)]);
            case InvocationExpressionSyntax invocation:
                return EvalInvocation(invocation, model, env);
            case ObjectCreationExpressionSyntax or ImplicitObjectCreationExpressionSyntax:
                return EvalCreation((BaseObjectCreationExpressionSyntax)expression, model, env);
            case ArrayCreationExpressionSyntax { Initializer: { } init }:
                return Union(init.Expressions.Select(e => Eval(e, model, env)));
            case InitializerExpressionSyntax init:
                return Union(init.Expressions.Select(e => Eval(e, model, env)));
            case AnonymousFunctionExpressionSyntax:
                return [];
            default:
                return type is null or { TypeKind: TypeKind.Error } ? [Unknown] : [];
        }
    }

    private HashSet<string> EvalReference(ExpressionSyntax expression, SemanticModel model, Dictionary<ISymbol, HashSet<string>> env)
    {
        if (IsRequestAccess(expression))
        {
            return [Req];
        }

        var symbol = model.GetSymbolInfo(expression).Symbol;
        if (symbol is ILocalSymbol or IParameterSymbol or IRangeVariableSymbol)
        {
            return env.TryGetValue(symbol, out var labels) ? [.. labels] : [];
        }

        // `x.Name`/`x[i]`/`x.Prop` — nesnenin kendisi taint'li ise parçası da taint'lidir.
        var receiver = expression switch
        {
            MemberAccessExpressionSyntax m => m.Expression,
            ElementAccessExpressionSyntax e => e.Expression,
            _ => null,
        };
        if (receiver is not null)
        {
            var inherited = Eval(receiver, model, env);
            if (inherited.Count > 0)
            {
                return inherited;
            }
        }

        // Alan/özellik/çözümlenemeyen: kökeni bilinmeyen (yapılandırma olabilir) → UNK.
        var typeInfo = model.GetTypeInfo(expression).Type;
        return symbol is IFieldSymbol { IsConst: true } ? [] : (typeInfo is null || typeInfo.SpecialType is SpecialType.System_String or SpecialType.System_Object || typeInfo.TypeKind == TypeKind.Error) ? [Unknown] : [];
    }

    private HashSet<string> EvalInvocation(InvocationExpressionSyntax invocation, SemanticModel model, Dictionary<ISymbol, HashSet<string>> env)
    {
        var name = InvokedName(invocation);
        var receiverLabels = invocation.Expression is MemberAccessExpressionSyntax member ? Eval(member.Expression, model, env) : [];

        if (IsRequestAccess(invocation))
        {
            return [Req];
        }

        // Projede tanımlı metot: özet.
        if (model.GetSymbolInfo(invocation).Symbol is IMethodSymbol method && _summaries.TryGetValue(method.OriginalDefinition, out var summary))
        {
            var result = new HashSet<string>();
            if (summary.ReturnsRequest)
            {
                result.Add(Req);
            }

            foreach (var index in summary.ReturnFromParams)
            {
                var arg = ArgumentFor(invocation, method, index);
                if (arg is not null)
                {
                    result.UnionWith(Eval(arg, model, env));
                }
            }

            return result;
        }

        if (StringPreservingMethods.Contains(name) || name is "ToString")
        {
            return Union([receiverLabels, .. invocation.ArgumentList.Arguments.Select(a => Eval(a.Expression, model, env))]);
        }

        // Bilinmeyen dış çağrı: taint'li argüman/alıcı varsa yayılır; yoksa dize-benzeri dönüş kökeni bilinmeyen (UNK).
        var propagated = Union([receiverLabels, .. invocation.ArgumentList.Arguments.Select(a => Eval(a.Expression, model, env))]);
        if (propagated.Count > 0)
        {
            return propagated;
        }

        var type = model.GetTypeInfo(invocation).Type;
        return type is null or { TypeKind: TypeKind.Error } || type.SpecialType is SpecialType.System_String or SpecialType.System_Object ? [Unknown] : [];
    }

    private HashSet<string> EvalCreation(BaseObjectCreationExpressionSyntax creation, SemanticModel model, Dictionary<ISymbol, HashSet<string>> env)
    {
        // new StringBuilder(x), new string(chars), new List<string>(items)…: yapıcı argümanlarının taint'i.
        var args = creation.ArgumentList?.Arguments.Select(a => Eval(a.Expression, model, env)) ?? [];
        var result = Union(args);
        if (creation.Initializer is { } init)
        {
            result.UnionWith(Union(init.Expressions.Select(e => Eval(e, model, env))));
        }

        return result;
    }

    private static HashSet<string> Union(IEnumerable<HashSet<string>> sets)
    {
        var result = new HashSet<string>();
        foreach (var set in sets)
        {
            result.UnionWith(set);
        }

        return result;
    }

    /// <summary><c>Request.Query["x"]</c>, <c>HttpContext.Request.Form</c>, <c>context.Request.Path</c>… (zincirde bir <c>Request</c> üyesi + bilinen girdi üyesi).</summary>
    private static bool IsRequestAccess(ExpressionSyntax expression)
    {
        var text = expression.ToString();
        if (!text.Contains("Request", StringComparison.Ordinal) && !text.Contains("Console.ReadLine", StringComparison.Ordinal))
        {
            return false;
        }

        if (text.Contains("Console.ReadLine", StringComparison.Ordinal))
        {
            return true;
        }

        return RequestMembers.Any(m => text.Contains("Request." + m, StringComparison.Ordinal) || text.Contains("Request?." + m, StringComparison.Ordinal));
    }

    // ------------------------------------------------------------------ sink'ler

    private IEnumerable<(SyntaxNode Node, ExpressionSyntax Sql, string Sink, string? Via)> FindSinks(SyntaxNode node, SemanticModel model)
    {
        switch (node)
        {
            case BaseObjectCreationExpressionSyntax creation when SinkConstructorTypes.Contains(TypeSimpleName(creation, model)) && creation.ArgumentList is { Arguments.Count: > 0 } args:
                yield return (creation, args.Arguments[0].Expression, TypeSimpleName(creation, model), null);
                break;

            case AssignmentExpressionSyntax assignment when (assignment.IsKind(SyntaxKind.SimpleAssignmentExpression) || assignment.IsKind(SyntaxKind.AddAssignmentExpression))
                                                           && LastName(assignment.Left) == "CommandText":
                yield return (assignment, assignment.Right, "CommandText", null);
                break;

            case InvocationExpressionSyntax invocation:
            {
                var name = InvokedName(invocation);
                if (name is "ExecuteSqlInterpolated" or "ExecuteSqlInterpolatedAsync" or "FromSqlInterpolated" or "FromSql" or "ExecuteSql" or "ExecuteSqlAsync" or "SqlQuery")
                {
                    break; // EF Core: enterpolasyon parametreleştirilir
                }

                if (SinkMethodNames.Contains(name) && invocation.ArgumentList.Arguments.Count > 0)
                {
                    var first = invocation.ArgumentList.Arguments[0].Expression;
                    // Genel adlı metotlarda (Query/Execute…) yalnızca DİNAMİK dize sink sayılır.
                    if (!GenericSinkNames.Contains(name) || IsSyntacticallyDynamic(first) || first is IdentifierNameSyntax)
                    {
                        yield return (invocation, first, name, null);
                    }
                }

                // Özel yardımcı: parametresi sink'e akan projede tanımlı metot.
                if (model.GetSymbolInfo(invocation).Symbol is IMethodSymbol callee && _summaries.TryGetValue(callee.OriginalDefinition, out var summary))
                {
                    foreach (var index in summary.SinkParams)
                    {
                        var arg = ArgumentFor(invocation, callee, index);
                        if (arg is not null)
                        {
                            yield return (invocation, arg, "SQL sink", callee.Name);
                        }
                    }
                }

                break;
            }
        }
    }

    private static ExpressionSyntax? ArgumentFor(InvocationExpressionSyntax invocation, IMethodSymbol method, int parameterIndex)
    {
        if (parameterIndex >= method.Parameters.Length)
        {
            return null;
        }

        var parameter = method.Parameters[parameterIndex];
        var named = invocation.ArgumentList.Arguments.FirstOrDefault(a => a.NameColon?.Name.Identifier.Text == parameter.Name);
        if (named is not null)
        {
            return named.Expression;
        }

        // Uzantı metodu çağrısında (this parametresi) argüman kayması: `x.Foo(a)` → parametre 0 alıcıdır.
        var offset = method.IsExtensionMethod && invocation.Expression is MemberAccessExpressionSyntax ? 1 : 0;
        if (method.IsExtensionMethod && invocation.Expression is MemberAccessExpressionSyntax member && parameterIndex == 0)
        {
            return member.Expression;
        }

        var position = parameterIndex - offset;
        return position >= 0 && position < invocation.ArgumentList.Arguments.Count ? invocation.ArgumentList.Arguments[position].Expression : null;
    }

    // ------------------------------------------------------------------ yardımcılar

    private static bool IsSyntacticallyDynamic(ExpressionSyntax expression) => expression switch
    {
        InterpolatedStringExpressionSyntax => true,
        BinaryExpressionSyntax b when b.IsKind(SyntaxKind.AddExpression) => true,
        InvocationExpressionSyntax i => InvokedName(i) is "Format" or "Concat" or "Join" or "ToString" or "Replace",
        ParenthesizedExpressionSyntax p => IsSyntacticallyDynamic(p.Expression),
        _ => false,
    };

    /// <summary>
    /// Parametre kullanıcı girdisi taşıyabilir mi: dize/object/dynamic, çözümlenemeyen tip, projede tanımlı sınıf/record (DTO) ve bunların dizi/koleksiyonları.
    /// Altyapı nesneleri (SqlConnection, DbContext, ILogger, HttpContext…) ve enjekte edilemeyen tipler etiketlenmez (aksi hâlde sahte taint yayılırdı).
    /// </summary>
    private bool IsUserControllableType(ITypeSymbol type)
    {
        if (IsInjectionSafeType(type))
        {
            return false;
        }

        if (type is IArrayTypeSymbol array)
        {
            return IsUserControllableType(array.ElementType);
        }

        if (type is INamedTypeSymbol { IsGenericType: true } generic && generic.TypeArguments.Length > 0 && type.SpecialType != SpecialType.System_Nullable_T)
        {
            return generic.TypeArguments.Any(IsUserControllableType);
        }

        if (type.SpecialType is SpecialType.System_String or SpecialType.System_Object || type.TypeKind is TypeKind.Error or TypeKind.Dynamic)
        {
            return true;
        }

        // Projede tanımlı sınıf/record/struct (DTO); arayüzler (servisler) hariç.
        return type.TypeKind is TypeKind.Class or TypeKind.Struct
            && type.ContainingAssembly is not null
            && SymbolEqualityComparer.Default.Equals(type.ContainingAssembly, compilation.Assembly);
    }

    private static bool IsInjectionSafeType(ITypeSymbol type)
    {
        if (type is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullable)
        {
            return IsInjectionSafeType(nullable.TypeArguments[0]);
        }

        if (type.TypeKind == TypeKind.Enum)
        {
            return true;
        }

        if (type.SpecialType is SpecialType.System_Boolean or SpecialType.System_Char or SpecialType.System_SByte or SpecialType.System_Byte or SpecialType.System_Int16
            or SpecialType.System_UInt16 or SpecialType.System_Int32 or SpecialType.System_UInt32 or SpecialType.System_Int64 or SpecialType.System_UInt64
            or SpecialType.System_Decimal or SpecialType.System_Single or SpecialType.System_Double or SpecialType.System_DateTime)
        {
            return true;
        }

        return type.ToDisplayString() is "System.Guid" or "System.TimeSpan" or "System.DateTimeOffset" or "System.DateOnly" or "System.TimeOnly" or "System.Threading.CancellationToken";
    }

    private static string InvokedName(InvocationExpressionSyntax invocation) => invocation.Expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        IdentifierNameSyntax i => i.Identifier.Text,
        MemberBindingExpressionSyntax b => b.Name.Identifier.Text,
        GenericNameSyntax g => g.Identifier.Text,
        _ => string.Empty,
    };

    private static string LastName(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.Text,
        IdentifierNameSyntax i => i.Identifier.Text,
        _ => string.Empty,
    };

    private static string TypeSimpleName(BaseObjectCreationExpressionSyntax creation, SemanticModel model)
    {
        if (creation is ObjectCreationExpressionSyntax typed)
        {
            return typed.Type switch
            {
                QualifiedNameSyntax q => q.Right.Identifier.Text,
                IdentifierNameSyntax i => i.Identifier.Text,
                GenericNameSyntax g => g.Identifier.Text,
                _ => typed.Type.ToString(),
            };
        }

        return model.GetTypeInfo(creation).Type?.Name ?? string.Empty;
    }

    private static IEnumerable<ParameterSyntax> LambdaParameters(AnonymousFunctionExpressionSyntax lambda) => lambda switch
    {
        ParenthesizedLambdaExpressionSyntax p => p.ParameterList.Parameters,
        SimpleLambdaExpressionSyntax s => [s.Parameter],
        _ => [],
    };

    private static int Line(SyntaxNode node) => node.GetLocation().GetLineSpan().StartLinePosition.Line + 1;

    private static string Describe(HashSet<string> labels, Dictionary<string, (string Name, bool IsString)> paramInfo)
    {
        if (labels.Contains(Req))
        {
            return "HTTP isteği/konsol girdisi";
        }

        var parameters = labels.Where(l => l.StartsWith('P')).Select(l => paramInfo.TryGetValue(l, out var info) ? info.Name : l).ToList();
        return parameters.Count > 0 ? $"parametre '{string.Join("', '", parameters)}'" : "kökeni bilinmeyen dinamik dize";
    }

    private static string TraceOf(ExpressionSyntax sql, HashSet<string> labels, Dictionary<string, (string Name, bool IsString)> paramInfo, SyntaxNode sink)
    {
        var origin = Describe(labels, paramInfo);
        var via = sql is IdentifierNameSyntax id ? $" → '{id.Identifier.Text}' değişkeni" : string.Empty;
        return $"{origin}{via} → SQL (satır {Line(sink)})";
    }
}
