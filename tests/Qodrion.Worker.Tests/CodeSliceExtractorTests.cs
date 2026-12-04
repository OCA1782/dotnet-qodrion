using Qodrion.Worker.Evidence;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0170 — AST Context Slicer: kapsayan üye dilimi, pencere, redaction, sır bulgularında hiç dilim yok.</summary>
public class CodeSliceExtractorTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("qodrion-slice-").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string name, string content)
    {
        var path = Path.Combine(_dir, name);
        File.WriteAllText(path, content);
        return path;
    }

    private const string ShortClass = """
        namespace App;

        public class Hasher
        {
            private readonly int _x = 1;

            public byte[] Hash(string input)
            {
                var md5 = System.Security.Cryptography.MD5.Create();
                return md5.ComputeHash(System.Text.Encoding.UTF8.GetBytes(input));
            }

            public void Other()
            {
                var unrelated = 5;
            }
        }
        """;

    [Fact]
    public void ShortMember_IsSlicedWhole_WithLineNumbers_AndWithoutNeighbours()
    {
        var file = Write("Hasher.cs", ShortClass);

        var slice = CodeSliceExtractor.Extract(file, "QD-DOTNET-SEC-004", 9, 9)!;

        var lines = slice.Split('\n');
        Assert.Equal("7:     public byte[] Hash(string input)", lines[0]); // imza satırı, girintisiyle
        Assert.Equal("11:     }", lines[^1]);                              // üyenin kapanışı
        Assert.Equal(5, lines.Length);                                     // 7..11
        Assert.Contains("9:         var md5", slice);
        Assert.DoesNotContain("Other", slice);                             // komşu üye yok
        Assert.DoesNotContain("_x", slice);                                // alan yok
    }

    [Fact]
    public void Property_AndField_AreSlicedAsMembers()
    {
        var file = Write("P.cs", "class P\n{\n    public string Name { get; set; } = \"x\";\n    int other;\n}\n");

        var slice = CodeSliceExtractor.Extract(file, "QD-X-1", 3, 3)!;

        Assert.Equal("3:     public string Name { get; set; } = \"x\";", slice);
    }

    [Fact]
    public void LongMember_KeepsTheSignature_AndTheWindowAroundTheFinding_WithAnEllipsisBetween()
    {
        var body = string.Join("\n", Enumerable.Range(1, 40).Select(i => $"        var v{i} = {i};"));
        var file = Write("Long.cs", $"class L\n{{\n    void M()\n    {{\n{body}\n    }}\n}}\n");
        // M: satır 3; gövde 5..44; bulgu 30. satırda (v26)

        var slice = CodeSliceExtractor.Extract(file, "QD-X-1", 30, 30)!;

        Assert.StartsWith("3:     void M()", slice);
        Assert.Contains("\n…\n", slice);
        Assert.Contains("30:         var v26 = 26;", slice);
        Assert.DoesNotContain("var v1 =", slice);
        Assert.True(slice.Length <= CodeSliceExtractor.MaxChars + 2, slice.Length.ToString());
    }

    [Fact]
    public void NonCSharpFile_UsesAWindowAroundTheFinding()
    {
        var content = string.Join("\n", Enumerable.Range(1, 30).Select(i => $"line{i}"));
        var file = Write("Dockerfile", content);

        var slice = CodeSliceExtractor.Extract(file, "QD-DOTNET-DOCKER-001", 10, 10)!;

        Assert.Equal(string.Join("\n", Enumerable.Range(7, 7).Select(i => $"{i}: line{i}")), slice); // 10 ± 3
    }

    [Fact]
    public void WindowIsClampedAtFileBoundaries()
    {
        var file = Write("small.yml", "a: 1\nb: 2\nc: 3\n");

        Assert.Equal("1: a: 1\n2: b: 2\n3: c: 3\n4: ".TrimEnd(), CodeSliceExtractor.Extract(file, "QD-X-1", 1, 1)!.TrimEnd());
    }

    [Fact]
    public void SecretFindings_NeverProduceASnippet()
    {
        var file = Write("Settings.cs", "class S { string k = \"AKIAIOSFODNN7EXAMPLE\"; }");

        Assert.Null(CodeSliceExtractor.Extract(file, "QD-DOTNET-SEC-001", 1, 1));
        Assert.Null(CodeSliceExtractor.Extract(file, "qd-dotnet-sec-001", 1, 1)); // büyük/küçük harf duyarsız
    }

    [Fact]
    public void Secrets_InsideAnOtherwiseAllowedSnippet_AreRedacted()
    {
        var file = Write("Db.cs", "class Db\n{\n    string C = \"Server=db;User Id=svc;Password=Pw0rd!xyz;\";\n    string J = \"Bearer abcDEF123456789xyz\";\n}\n");

        var slice = CodeSliceExtractor.Extract(file, "QD-DOTNET-CFG-001", 3, 3)!;

        Assert.DoesNotContain("Pw0rd!xyz", slice);
        Assert.DoesNotContain("svc", slice);
        Assert.Contains("[REDACTED]", slice);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(500)] // dosya sonunun ötesi
    public void InvalidOrOutOfRangeLines_YieldNoSnippet(int? line)
    {
        var file = Write("A.cs", "class A { }\n");

        Assert.Null(CodeSliceExtractor.Extract(file, "QD-X-1", line, line));
    }

    [Fact]
    public void MissingOrBinaryOrHugeFiles_YieldNoSnippet()
    {
        Assert.Null(CodeSliceExtractor.Extract(Path.Combine(_dir, "nope.cs"), "QD-X-1", 1, 1));

        var binary = Path.Combine(_dir, "b.dll");
        File.WriteAllBytes(binary, [0x4D, 0x5A, 0x00, 0x01, 0x02]);
        Assert.Null(CodeSliceExtractor.Extract(binary, "QD-X-1", 1, 1));

        var huge = Path.Combine(_dir, "huge.txt");
        File.WriteAllText(huge, new string('x', 1_100_000));
        Assert.Null(CodeSliceExtractor.Extract(huge, "QD-X-1", 1, 1));
    }

    [Fact]
    public void SyntaxBrokenCSharp_FallsBackToAWindow_WithoutThrowing()
    {
        var file = Write("Broken.cs", "class {{{ ??? \n  x = ;\n  y\n  z\n");

        var slice = CodeSliceExtractor.Extract(file, "QD-X-1", 2, 2);

        Assert.NotNull(slice);
        Assert.Contains("2:", slice);
    }

    [Fact]
    public void LongLines_AreCutAtTheCharacterBudget_WithAnEllipsisMarker()
    {
        var file = Write("Wide.json", string.Join("\n", Enumerable.Range(1, 10).Select(i => new string('a', 120))));

        var slice = CodeSliceExtractor.Extract(file, "QD-X-1", 5, 5)!;

        Assert.True(slice.Length <= CodeSliceExtractor.MaxChars + 2);
        Assert.EndsWith("…", slice);
    }

    [Fact]
    public void CrLfFiles_AreHandled()
    {
        var file = Write("Crlf.cs", "class C\r\n{\r\n    int Run()\r\n    {\r\n        return 1;\r\n    }\r\n}\r\n");

        var slice = CodeSliceExtractor.Extract(file, "QD-X-1", 5, 5)!;

        Assert.DoesNotContain('\r', slice);
        Assert.StartsWith("3:     int Run()", slice);
    }
}
