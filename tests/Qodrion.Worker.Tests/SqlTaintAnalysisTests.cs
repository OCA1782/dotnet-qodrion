using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;
using Xunit.Abstractions;

namespace Qodrion.Worker.Tests;

/// <summary>
/// QODR-0177 — SEC-005 veri akışı (taint) analizi: ETİKETLİ pozitif/negatif korpus. Her vaka tek bir C# kaynağıdır ve beklenen SEC-005 bulgu sayısını taşır.
/// Pozitifler (zafiyetli) yakalanmalı; negatifler (güvenli) yakalanmamalı. Sonuç özeti (TP/FP/FN, sahte pozitif oranı) test çıktısına yazılır.
/// </summary>
public class SqlTaintAnalysisTests(ITestOutputHelper output)
{
    private static readonly ProjectTechStack Tech = new(false, true, false, false, false, "dotnet");

    private const string Usings = "using System; using System.Collections.Generic; using System.Linq; using System.Text; using System.Threading.Tasks;\n";

    private static async Task<IReadOnlyList<Finding>> Scan(params (string Name, string Code)[] files)
    {
        var root = Directory.CreateTempSubdirectory("qodrion-taint-").FullName;
        try
        {
            foreach (var (name, code) in files)
            {
                File.WriteAllText(Path.Combine(root, name), Usings + code);
            }

            var all = await new SecurityAnalyzer().AnalyzeAsync(new AnalyzerContext(root, Tech, []), CancellationToken.None);
            return all.Where(f => f.RuleId == "QD-DOTNET-SEC-005").ToList();
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private static Task<IReadOnlyList<Finding>> Scan(string code) => Scan(("Case.cs", code));

    // ------------------------------------------------------------------ POZİTİF korpus: zafiyetli kod YAKALANMALI

    public static TheoryData<string, string, int> Vulnerable => new()
    {
        { "doğrudan birleştirme (eski kural)", "public class R { public object F(string n) { return new SqlCommand(\"SELECT * FROM U WHERE N='\" + n + \"'\"); } }", 1 },
        { "değişkende birleştirme sonra komut", "public class R { public object F(string n) { var sql = \"SELECT * FROM U WHERE N='\" + n + \"'\"; return new SqlCommand(sql); } }", 1 },
        { "enterpolasyon değişkende", "public class R { public object F(string n) { var sql = $\"SELECT * FROM U WHERE N='{n}'\"; return new SqlCommand(sql, null); } }", 1 },
        { "string.Format", "public class R { public object F(string n) { var sql = string.Format(\"SELECT * FROM U WHERE N='{0}'\", n); return new SqlCommand(sql); } }", 1 },
        { "string.Concat", "public class R { public object F(string n) { var sql = string.Concat(\"SELECT * FROM U WHERE N='\", n, \"'\"); return new SqlCommand(sql); } }", 1 },
        { "StringBuilder zinciri", "public class R { public object F(string n) { var sb = new StringBuilder(); sb.Append(\"SELECT * FROM U WHERE N='\").Append(n).Append('\\''); return new SqlCommand(sb.ToString()); } }", 1 },
        { "+= ile parça parça", "public class R { public object F(string n) { var sql = \"SELECT * FROM U WHERE 1=1\"; sql += \" AND N='\" + n + \"'\"; return new SqlCommand(sql); } }", 1 },
        { "CommandText ataması", "public class R { public void F(dynamic cmd, string n) { cmd.CommandText = \"SELECT * FROM U WHERE N='\" + n + \"'\"; } }", 1 },
        { "CommandText +=", "public class R { public void F(dynamic cmd, string n) { cmd.CommandText = \"SELECT * FROM U\"; cmd.CommandText += \" WHERE N='\" + n + \"'\"; } }", 1 },
        { "EF FromSqlRaw + enterpolasyon", "public class R { public object F(dynamic db, string n) { return db.Set<object>().FromSqlRaw($\"SELECT * FROM U WHERE N='{n}'\"); } }", 1 },
        { "EF ExecuteSqlRawAsync + birleştirme", "public class R { public Task<int> F(dynamic db, string s) => db.Database.ExecuteSqlRawAsync(\"DELETE FROM U WHERE S='\" + s + \"'\"); }", 1 },
        { "Dapper Query<T> dinamik", "public class R { public object F(dynamic conn, string n) { return conn.Query<object>(\"SELECT * FROM U WHERE N='\" + n + \"'\"); } }", 1 },
        { "özel yardımcı SQL kurar, çağıran kullanır", "public class R { private string Build(string n) => \"SELECT * FROM U WHERE N='\" + n + \"'\"; public object F(string name) { return new SqlCommand(Build(name)); } }", 1 },
        { "özel yardımcı SQL'i çalıştırır (sink yardımcıda)", "public class R { private object Run(string sql) { return new SqlCommand(sql); } public object F(string name) { return Run(\"SELECT * FROM U WHERE N='\" + name + \"'\"); } }", 1 },
        { "iki seviyeli yardımcı zinciri", "public class R { private string A(string x) => \"SELECT \" + x; private string B(string y) => A(y) + \" FROM U\"; public object F(string c) { return new SqlCommand(B(c)); } }", 1 },
        { "Request.Query doğrudan", "public class R { public object F(dynamic Request) { return new SqlCommand(\"SELECT * FROM U WHERE N='\" + Request.Query[\"n\"] + \"'\"); } }", 1 },
        { "HttpContext.Request.Form değişkenle", "public class R { public object F(dynamic context) { var v = context.Request.Form[\"n\"].ToString(); var sql = $\"SELECT * FROM U WHERE N='{v}'\"; return new SqlCommand(sql); } }", 1 },
        { "Minimal API lambda parametresi", "public class Startup { public void Map(dynamic app) { app.MapGet(\"/u\", (string name) => new SqlCommand(\"SELECT * FROM U WHERE N='\" + name + \"'\")); } }", 1 },
        { "üçlü koşul", "public class R { public object F(string n, bool b) { var sql = b ? \"SELECT * FROM U WHERE N='\" + n + \"'\" : \"SELECT 1\"; return new SqlCommand(sql); } }", 1 },
        { "?? birleşimi", "public class R { public object F(string n) { var sql = n ?? \"SELECT 1\"; return new SqlCommand(sql); } }", 1 },
        { "Trim/ToLower dönüşümleri taint'i temizlemez", "public class R { public object F(string n) { var t = n.Trim().ToLowerInvariant(); return new SqlCommand(\"SELECT * FROM U WHERE N='\" + t + \"'\"); } }", 1 },
        { "kaçış (Replace) yetersiz", "public class R { public object F(string n) { return new SqlCommand(\"SELECT * FROM U WHERE N='\" + n.Replace(\"'\", \"''\") + \"'\"); } }", 1 },
        { "DTO özelliği", "public class Req { public string Name { get; set; } = \"\"; } public class R { public object F(Req req) { return new SqlCommand(\"SELECT * FROM U WHERE N='\" + req.Name + \"'\"); } }", 1 },
        { "liste + Join", "public class R { public object F(List<string> cols) { var list = new List<string>(); foreach (var c in cols) { list.Add(c); } return new SqlCommand(\"SELECT \" + string.Join(\",\", list) + \" FROM U\"); } }", 1 },
        { "foreach ile kurma", "public class R { public object F(string[] ids) { var sql = \"SELECT * FROM U WHERE Id IN (\"; foreach (var i in ids) { sql += i + \",\"; } return new SqlCommand(sql + \"0)\"); } }", 1 },
        { "async metot + await", "public class R { public async Task<object> F(string n) { await Task.Delay(1); var sql = \"SELECT * FROM U WHERE N='\" + n + \"'\"; return new SqlCommand(sql); } }", 1 },
        { "tablo adı parametresi (int id temiz)", "public class R { public object F(string table, int id) { return new SqlCommand($\"DELETE FROM {table} WHERE Id = {id}\"); } }", 1 },
        { "yerel işlev içinde", "public class R { public object F(string n) { object Inner() => new SqlCommand(\"SELECT * FROM U WHERE N='\" + n + \"'\"); return Inner(); } }", 1 },
        { "Console.ReadLine", "public class R { public object F() { var n = Console.ReadLine(); return new SqlCommand(\"SELECT * FROM U WHERE N='\" + n + \"'\"); } }", 1 },
        { "controller action (kesin girdi)", "public class UsersController : ControllerBase { [HttpGet] public object Get([FromQuery] string name) { return new SqlCommand(\"SELECT * FROM U WHERE N='\" + name + \"'\"); } }", 1 },
        { "iki ayrı sink iki bulgu (farklı satırlar)", "public class R { public void F(string n) {\n new SqlCommand(\"A\" + n);\n new SqlCommand(\"B\" + n);\n } }", 2 },
    };

    // ------------------------------------------------------------------ NEGATİF korpus: güvenli kod YAKALANMAMALI

    public static TheoryData<string, string> Safe => new()
    {
        { "sabit sorgu", "public class R { public object F() { return new SqlCommand(\"SELECT * FROM U\"); } }" },
        { "parametreli sorgu", "public class R { public object F(string n) { var c = new SqlCommand(\"SELECT * FROM U WHERE N=@n\"); c.Parameters.AddWithValue(\"@n\", n); return c; } }" },
        { "sabitlerin birleşimi", "public class R { private const string T = \"Users\"; public object F() { return new SqlCommand(\"SELECT * FROM \" + T + \" WHERE A=\" + 1 + nameof(R)); } }" },
        { "int ile birleştirme (enjekte edilemez)", "public class R { public object F(int id) { return new SqlCommand(\"SELECT * FROM U WHERE Id=\" + id); } }" },
        { "Guid/DateTime/enum/bool enterpolasyon", "public enum K { A } public class R { public object F(Guid g, DateTime d, K k, bool b) { return new SqlCommand($\"SELECT * FROM U WHERE G='{g}' AND D='{d:yyyy-MM-dd}' AND K={(int)k} AND B={b}\"); } }" },
        { "string parametre int'e çevrilince", "public class R { public object F(string s) { var id = int.Parse(s); return new SqlCommand(\"SELECT * FROM U WHERE Id=\" + id); } }" },
        { "Convert.ToInt32", "public class R { public object F(string s) { return new SqlCommand(\"SELECT * FROM U WHERE Id=\" + Convert.ToInt32(s)); } }" },
        { "long.TryParse out değişkeni", "public class R { public object F(string s) { long.TryParse(s, out var v); return new SqlCommand($\"SELECT * FROM U WHERE Id={v}\"); } }" },
        { "EF FromSql (parametreleştirir)", "public class R { public object F(dynamic db, string n) { return db.Set<object>().FromSql($\"SELECT * FROM U WHERE N={n}\"); } }" },
        { "EF FromSqlInterpolated", "public class R { public object F(dynamic db, string n) { return db.Set<object>().FromSqlInterpolated($\"SELECT * FROM U WHERE N={n}\"); } }" },
        { "EF ExecuteSqlInterpolatedAsync", "public class R { public Task<int> F(dynamic db, string n) => db.Database.ExecuteSqlInterpolatedAsync($\"DELETE FROM U WHERE N={n}\"); }" },
        { "EF ExecuteSql", "public class R { public int F(dynamic db, string n) => db.Database.ExecuteSql($\"DELETE FROM U WHERE N={n}\"); }" },
        { "ExecuteSqlRaw sabit + parametre", "public class R { public Task<int> F(dynamic db, string n) => db.Database.ExecuteSqlRawAsync(\"DELETE FROM U WHERE N={0}\", n); }" },
        { "yardımcı yalnızca sabitle çağrılıyor", "public class R { private object Run(string sql) { return new SqlCommand(sql); } public object F() { return Run(\"SELECT 1\"); } }" },
        { "yardımcı yalnızca int'ten kurulan SQL ile", "public class R { private string Build(int id) => \"SELECT * FROM U WHERE Id=\" + id; public object F(int id) { return new SqlCommand(Build(id)); } }" },
        { "const string bileşimi", "public class R { private const string A = \"SELECT * \"; private const string B = A + \"FROM U\"; public object F() { return new SqlCommand(B); } }" },
        { "salt-okunur alan (sabit) kullanımı", "public class R { private readonly string _q = \"SELECT 1\"; public object F() { return new SqlCommand(_q); } }" },
        { "yalnızca sayısal parametreli string.Format", "public class R { public object F(int a, long b) { return new SqlCommand(string.Format(\"SELECT * FROM U WHERE A={0} AND B={1}\", a, b)); } }" },
        { "StringBuilder yalnızca sabitler", "public class R { public object F() { var sb = new StringBuilder(); sb.Append(\"SELECT \").Append(\"* FROM U\"); return new SqlCommand(sb.ToString()); } }" },
        { "Dapper sabit sorgu + parametre nesnesi", "public class R { public object F(dynamic conn, string n) { return conn.Query<object>(\"SELECT * FROM U WHERE N=@n\", new { n }); } }" },
        { "CommandText sabit + parametre", "public class R { public void F(dynamic cmd, string n) { cmd.CommandText = \"SELECT * FROM U WHERE N=@n\"; cmd.Parameters.Add(\"@n\", n); } }" },
        { "yalnızca günlükleme (sink değil)", "public class R { public void F(string n) { Console.WriteLine(\"q=\" + n); } }" },
        { "enum parametre birleştirme", "public enum S { A, B } public class R { public object F(S s) { return new SqlCommand(\"SELECT * FROM U WHERE S=\" + (int)s + \" -- \" + s); } }" },
        { "özel metotta parametre, çağıran sabit", "public class R { private object Q(string tbl) { return new SqlCommand(\"SELECT * FROM \" + tbl); } public object F() { return Q(\"Users\"); } }" },
        { "nameof ve literal", "public class R { public object F() { return new SqlCommand(\"SELECT '\" + nameof(F) + \"'\"); } }" },
        { "kullanıcı girdisi sorguya girmiyor", "public class R { public object F(string n) { var x = n.ToUpper(); Console.WriteLine(x); return new SqlCommand(\"SELECT 1\"); } }" },
    };

    [Theory]
    [MemberData(nameof(Vulnerable))]
    public async Task Vulnerable_Code_IsFlagged(string name, string code, int expected)
    {
        var findings = await Scan(code);

        Assert.True(findings.Count == expected, $"{name}: beklenen {expected}, bulunan {findings.Count}");
        Assert.All(findings, f => Assert.Equal("dataflow", f.EvidenceType));
    }

    [Theory]
    [MemberData(nameof(Safe))]
    public async Task Safe_Code_IsNotFlagged(string name, string code)
    {
        var findings = await Scan(code);

        Assert.True(findings.Count == 0, $"{name}: sahte pozitif — {string.Join(" | ", findings.Select(f => f.Title))}");
    }

    [Fact]
    public async Task MeasuredOnTheLabelledCorpus_RecallIs100Percent_AndFalsePositiveRateIsZero()
    {
        int tp = 0, fn = 0, fp = 0, tn = 0;
        foreach (var row in Vulnerable)
        {
            var found = (await Scan((string)row[1])).Count;
            var expected = (int)row[2];
            tp += Math.Min(found, expected);
            fn += Math.Max(0, expected - found);
            fp += Math.Max(0, found - expected);
        }

        foreach (var row in Safe)
        {
            if ((await Scan((string)row[1])).Count > 0)
            {
                fp++;
            }
            else
            {
                tn++;
            }
        }

        output.WriteLine($"SEC-005 taint korpusu: pozitif vaka {Vulnerable.Count()}, negatif vaka {Safe.Count()} · TP {tp} · FN {fn} · FP {fp} · TN {tn} · " +
                         $"recall {(double)tp / (tp + fn):P1} · precision {(double)tp / (tp + fp):P1} · sahte pozitif oranı {(double)fp / (fp + tn):P1}");
        Assert.Equal(0, fn);
        Assert.Equal(0, fp);
    }

    // ------------------------------------------------------------------ güven/ciddiyet ve iz

    [Fact]
    public async Task ControllerActionAndRequestFlows_AreHighConfidenceCritical_WithAnExplainableTrace()
    {
        var findings = await Scan("public class UsersController : ControllerBase { [HttpGet] public object Get([FromQuery] string name) { var sql = \"SELECT * FROM U WHERE N='\" + name + \"'\"; return new SqlCommand(sql); } }");

        var f = Assert.Single(findings);
        Assert.Equal(Severity.Critical, f.Severity);
        Assert.Equal(Confidence.High, f.Confidence);
        Assert.Contains("parametre 'name'", f.Title);
        Assert.Contains("'sql' değişkeni", f.Title);
        Assert.Equal(1 + 0, f.LineStart - 1);            // Usings satırından sonraki ilk satır → satır 2
        Assert.Equal(f.LineStart, f.LineEnd);
        Assert.Null(f.EvidenceHash);
    }

    [Fact]
    public async Task PublicNonControllerMethod_IsMediumConfidence_AndRequestAccessIsHigh()
    {
        var parameter = Assert.Single(await Scan("public class R { public object F(string n) { return new SqlCommand(\"A\" + n); } }"));
        Assert.Equal(Confidence.Medium, parameter.Confidence);

        var request = Assert.Single(await Scan("public class R { public object F(dynamic Request) { return new SqlCommand(\"A\" + Request.Query[\"x\"]); } }"));
        Assert.Equal(Confidence.High, request.Confidence);
    }

    [Fact]
    public async Task PrivateHelperSinks_AreReportedAtTheCallSite_NotInsideTheHelper()
    {
        var findings = await Scan(
            "public class R {\n" +
            "    private object Run(string sql) { return new SqlCommand(sql); }\n" +   // satır 2 (Usings sonrası): helper
            "    public object F(string name) {\n" +
            "        return Run(\"SELECT * FROM U WHERE N='\" + name + \"'\");\n" +       // satır 4: çağrı yeri
            "    }\n}\n");

        var f = Assert.Single(findings);
        Assert.Equal(5, f.LineStart); // satır 1 = using'ler; çağrı yeri 5. satır, yardımcının sink'i 3. satır (raporlanmaz)
        Assert.Contains("via Run", f.Title);
    }

    [Fact]
    public async Task UnknownOriginDynamicStrings_AreLowConfidenceHigh_NotCritical()
    {
        var findings = await Scan("public class R { private readonly string _table = Config.Table(); public object F() { return new SqlCommand(\"SELECT * FROM \" + _table); } }");

        var f = Assert.Single(findings);
        Assert.Equal(Severity.High, f.Severity);
        Assert.Equal(Confidence.Low, f.Confidence);
        Assert.Contains("kökeni bilinmeyen", f.Title);
    }

    // ------------------------------------------------------------------ dosyalar arası + incremental + dayanıklılık

    [Fact]
    public async Task CrossFileHelpers_AreFollowed()
    {
        var findings = await Scan(
            ("Builder.cs", "public static class QueryBuilder { public static string Where(string col, string v) => col + \" = '\" + v + \"'\"; }"),
            ("Svc.cs", "public class Svc { public object Find(string name) { return new SqlCommand(\"SELECT * FROM U WHERE \" + QueryBuilder.Where(\"N\", name)); } }"));

        var f = Assert.Single(findings);
        Assert.EndsWith("Svc.cs", f.FilePath);
    }

    [Fact]
    public async Task Incremental_ReportsOnlyChangedFiles_ButStillFollowsFlowsThroughUnchangedOnes()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-taint-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "Builder.cs"), Usings + "public static class B { public static string W(string v) => \"X='\" + v + \"'\"; }");
            var svc = Path.Combine(root, "Svc.cs");
            File.WriteAllText(svc, Usings + "public class Svc { public object F(string n) { return new SqlCommand(\"SELECT \" + B.W(n)); } }");
            File.WriteAllText(Path.Combine(root, "Other.cs"), Usings + "public class O { public object F(string n) { return new SqlCommand(\"A\" + n); } }");

            var findings = await new SecurityAnalyzer().AnalyzeAsync(new AnalyzerContext(root, Tech, [], new HashSet<string> { svc }), CancellationToken.None);

            var f = Assert.Single(findings, x => x.RuleId == "QD-DOTNET-SEC-005");
            Assert.Equal(svc, f.FilePath); // yalnız değişen dosya raporlanır; B.W özeti değişmeyen dosyadan geldi
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RecursionAndMutualRecursion_TerminateWithoutHanging()
    {
        var findings = await Scan("public class R { string A(string x, int n) => n == 0 ? x : B(x + \"a\", n - 1); string B(string x, int n) => n == 0 ? x : A(x + \"b\", n - 1); public object F(string s) { return new SqlCommand(A(s, 3)); } }");

        Assert.Single(findings);
    }

    [Fact]
    public async Task BrokenCode_DoesNotThrow()
    {
        var findings = await Scan("public class R { public object F(string n) { return new SqlCommand(\"A\" + ; } ");

        Assert.NotNull(findings);
    }

    // ------------------------------------------------------------------ BİLİNEN SINIRLAR (belgeli): mevcut davranış kilitlenir; iyileşince bilinçli güncellenir

    [Fact]
    public async Task KnownLimitation_TaintCarriedThroughFields_IsNotTracked()
    {
        var findings = await Scan("public class R { private string _name = \"\"; public void Set(string n) { _name = n; } public object F() { return new SqlCommand(\"SELECT * FROM U WHERE N='\" + _name + \"'\"); } }");

        // Alan üzerinden akış izlenmez; yine de alan "kökeni bilinmeyen dinamik dize" olarak düşük güvenle raporlanır (kaçırma değil, düşük güven).
        var f = Assert.Single(findings);
        Assert.Equal(Confidence.Low, f.Confidence);
    }

    [Fact]
    public async Task KnownLimitation_AllowListValidationIsNotUnderstood_SoItIsAFalsePositive()
    {
        var findings = await Scan("public class R { static readonly string[] Allowed = { \"A\", \"B\" }; public object F(string col) { if (!Allowed.Contains(col)) throw new ArgumentException(); return new SqlCommand(\"SELECT \" + col + \" FROM U\"); } }");

        Assert.Single(findings); // beyaz liste doğrulaması tanınmaz (belgeli sahte pozitif)
    }

    [Fact]
    public async Task KnownLimitation_FlowInsensitivity_ReassignmentToAConstantStillCounts()
    {
        var findings = await Scan("public class R { public object F(string n) { var sql = \"A\" + n; sql = \"SELECT 1\"; return new SqlCommand(sql); } }");

        Assert.Single(findings); // akış-duyarsız: bilinçli güvenli yön (belgeli sahte pozitif)
    }

    [Fact]
    public async Task KnownLimitation_GenericExecuteNamesAreSinks_WhenTheArgumentIsTainted()
    {
        var findings = await Scan("public class R { public void F(dynamic runner, string cmd) { runner.Execute(\"echo \" + cmd); } }");

        Assert.Single(findings); // `Execute`/`Query` genel adlı çağrılar SQL sayılır (belgeli sahte pozitif)
    }
}
