using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>QODR-0169 — yerleşik sır kural seti (pozitif + negatif korpus) ve opsiyonel gerçek gitleaks entegrasyonu (sahte ikiliyle).</summary>
[Collection("SecretScanner")] // QODRION_GITLEAKS_PATH süreç-genel ortam değişkenini değiştirir → seri
public class SecretScannerTests
{
    private static readonly ProjectTechStack Tech = new(false, true, false, false, false, "dotnet");

    private static async Task<(IReadOnlyList<Finding> Findings, string Root)> ScanAsync(string fileName, string content, IReadOnlySet<string>? changed = null)
    {
        var root = Directory.CreateTempSubdirectory("qodrion-secret-").FullName;
        var path = Path.Combine(root, fileName);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        var findings = await new GitleaksSecretScanner().AnalyzeAsync(new AnalyzerContext(root, Tech, [], changed?.Select(c => Path.Combine(root, c)).ToHashSet()), CancellationToken.None);
        return (findings, root);
    }

    private static async Task<IReadOnlyList<Finding>> Scan(string fileName, string content)
    {
        var (findings, root) = await ScanAsync(fileName, content);
        Directory.Delete(root, true);
        return findings;
    }

    // ------------------------------------------------------------------ pozitif korpus (sağlayıcıya özgü biçimler: tırnak/anahtar adı gerekmez)

    [Theory]
    [InlineData("var x = \"ghp_aB3dE6gH9jK2mN5pQ8sT1vW4yZ7bC0eF3hIj\";", "GitHub Token")]
    [InlineData("github_pat_11ABCDEFG0abcdefghijkl_mnopqrstuvwxyz0123456789ABCDEFGHIJKLMNOPQRSTU", "GitHub Token")]
    [InlineData("SLACK=xoxb-1234567890-1234567890123-AbCdEfGhIjKlMnOpQrStUvWx", "Slack Token")]
    [InlineData("hook https://hooks.slack.com/services/T01234567/B01234567/AbCdEfGhIjKlMnOpQrStUvWx", "Slack Webhook")]
    [InlineData("key=AIzaSyA1b2C3d4E5f6G7h8I9j0K1l2M3n4O5p6Q", "Google API Key")]
    [InlineData("stripe sk_live_4eC39HqLyjWDarjtT1zdp7dc", "Stripe Key")]
    [InlineData("SG.abcdefghijklmnop.qrstuvwxyz012345", "SendGrid Key")]
    [InlineData("//registry npm_abcdefghijklmnopqrstuvwxyz0123456789", "npm Token")]
    [InlineData("DefaultEndpointsProtocol=https;AccountName=a;AccountKey=ZmFrZS1hY2NvdW50LWtleS1mYWtlLWFjY291bnQta2V5LWZha2U=", "Azure Storage/Service Bus Key")]
    [InlineData("https://acct.blob.core.windows.net/c?sv=2022-11-02&sig=abcDEF123456%2Bxyz789ABCdef", "Azure SAS Token")]
    [InlineData("eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJzdWIiOiJhZG1pbiJ9.SIGNATUREsignature123", "JWT")]
    [InlineData("AKIAIOSFODNN7EXAMPLF", "AWS Access Key")]
    [InlineData("-----BEGIN RSA PRIVATE KEY-----", "Private Key Header")]
    public async Task ProviderSpecificFormats_AreDetected_WithHighConfidence(string line, string kind)
    {
        var findings = await Scan("Code.cs", line);

        var finding = Assert.Single(findings);
        Assert.Contains(kind, finding.Title);
        Assert.Equal(Confidence.High, finding.Confidence);
        Assert.Equal("QD-DOTNET-SEC-001", finding.RuleId);
    }

    [Theory]
    [InlineData(".env", "DB_PASSWORD=Pr0d-Db-Passw0rd!")]
    [InlineData(".env.production", "export API_KEY=abcd1234efgh5678")]
    [InlineData("deploy.sh", "export CLIENT_SECRET=s3cr3tV4lue99")]
    [InlineData("app.properties", "db.password=Hunter2Hunter2")]
    [InlineData("setup.ps1", "$Password = \"Sup3rSecret!\"")]
    [InlineData("appsettings.json", "{ \"Cert\": { \"Passphrase\": \"pfx-passphrase-2024\" } }")]
    [InlineData("appsettings.json", "{ \"Storage\": { \"AccountKey\": \"ZmFrZS1hY2NvdW50LWtleS1mYWtl\" } }")]
    [InlineData("appsettings.json", "{ \"Short\": { \"Password\": \"abc123\" } }")]          // parola anahtarında 6 karakter yeter
    [InlineData("NuGet.Config", "<add key=\"ClearTextPassword\" value=\"abcd1234\" />")]
    public async Task GenericAssignments_AreDetected_QuotedAndUnquoted(string file, string content)
    {
        var findings = await Scan(file, content);

        Assert.Single(findings);
        Assert.Equal(Confidence.Medium, findings[0].Confidence);
    }

    // ------------------------------------------------------------------ negatif korpus (yanlış pozitif koruması)

    [Theory]
    [InlineData("appsettings.json", "{ \"Token\": \"%JWT_TOKEN%\" }")]                       // IIS/Windows ortam başvurusu
    [InlineData("appsettings.json", "{ \"ApiKey\": \"${API_KEY}\" }")]
    [InlineData("appsettings.json", "{ \"Password\": \"$(DbPassword)\" }")]
    [InlineData("appsettings.json", "{ \"Secret\": \"{{ vault.secret }}\" }")]
    [InlineData("appsettings.json", "{ \"Secret\": \"@Microsoft.KeyVault(SecretUri=https://v/s)\" }")]
    [InlineData("Code.cs", "var password = \"aaaaaaaa\";")]                                   // düşük entropili dolgu
    [InlineData("Code.cs", "var token = \"11111111\";")]
    [InlineData("Code.cs", "var password = \"changeme-please\";")]
    [InlineData("Code.cs", "var apikey = \"your-secret-here\";")]
    [InlineData("Code.cs", "var token = cts.Token;")]                                         // değişken ataması
    [InlineData("Code.cs", "var pwd = hasher.Hash(input);")]
    [InlineData("Code.cs", "string password = \"abc\";")]                                       // çok kısa
    [InlineData("Code.cs", "var secretKey = \"abcdefg\";")]                                     // parola dışı anahtarda 7 karakter yetmez
    [InlineData("config.yaml", "secretName: my-db-secret-ref")]                                // yaml tırnaksız eşleşmez (referans)
    [InlineData("config.yaml", "token: ${{ secrets.GITHUB_TOKEN }}")]
    [InlineData(".env", "TOKEN_URL=https://auth.example.com/token")]                           // anahtar adı eşleşir ama değer yer tutucu "example"
    [InlineData(".env", "DEBUG_SECRETNAME=db-secret")]                                         // anahtar sonrası ek ("name") kabul edilmez
    [InlineData("README.md", "password: Sup3rSecret99")]                                       // .md taranmaz
    [InlineData("Code.cs", "var url = \"https://api.example.com/v1/items\";")]
    [InlineData("Code.cs", "var id = \"3f2504e0-4f89-11d3-9a0c-0305e82c3301\";")]
    public async Task Placeholders_References_AndOrdinaryCode_AreNotFlagged(string file, string content)
    {
        Assert.Empty(await Scan(file, content));
    }

    [Fact]
    public async Task TheSecretValueNeverAppearsInTheFinding_OnlyItsHash()
    {
        const string secret = "ghp_aB3dE6gH9jK2mN5pQ8sT1vW4yZ7bC0eF3hIj";

        var findings = await Scan("Code.cs", $"var t = \"{secret}\";");

        var finding = Assert.Single(findings);
        Assert.DoesNotContain(secret, finding.Title);
        Assert.DoesNotContain(secret, finding.RemediationHint);
        Assert.Equal(64, finding.EvidenceHash!.Length);
        Assert.Equal("redacted", finding.EvidenceType);
        Assert.Equal(1, finding.LineStart);
    }

    [Fact]
    public async Task CommentedOutRealSecrets_AreStillReported_ByDesign()
    {
        var findings = await Scan("Code.cs", "// old: ghp_aB3dE6gH9jK2mN5pQ8sT1vW4yZ7bC0eF3hIj");

        Assert.Single(findings); // yorumlanmış sır repoda hâlâ sızmıştır (bilinçli karar)
    }

    [Fact]
    public async Task Incremental_OnlyChangedFilesAreScanned()
    {
        var root = Directory.CreateTempSubdirectory("qodrion-secret-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "A.cs"), "var t = \"ghp_aB3dE6gH9jK2mN5pQ8sT1vW4yZ7bC0eF3hIj\";");
            File.WriteAllText(Path.Combine(root, "B.cs"), "var t = \"ghp_zZ9yY8xX7wW6vV5uU4tT3sS2rR1qQ0pP9oOn\";");

            var findings = await new GitleaksSecretScanner().AnalyzeAsync(
                new AnalyzerContext(root, Tech, [], new HashSet<string> { Path.Combine(root, "B.cs") }), CancellationToken.None);

            Assert.Equal(Path.Combine(root, "B.cs"), Assert.Single(findings).FilePath);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("aaaaaaaa", 0.0)]
    [InlineData("abababab", 1.0)]
    [InlineData("abcdefgh", 3.0)]
    public void ShannonEntropy_IsExact(string value, double expected) => Assert.Equal(expected, GitleaksSecretScanner.ShannonEntropy(value), 6);

    // ------------------------------------------------------------------ gerçek gitleaks entegrasyonu (SAHTE ikili: JSON rapor yazan betik)

    private static string FakeGitleaks(string dir, string reportJson, int exitCode = 0, string extra = "")
    {
        // Betik, TARANAN klasörün DIŞINDA durur (içindeki JSON'daki "Secret" alanı yerleşik tarayıcıya sahte bulgu olurdu).
        var binDir = Directory.CreateTempSubdirectory("qodrion-fakebin-").FullName;
        var script = Path.Combine(binDir, "fake-gitleaks.sh");
        File.WriteAllText(script,
            "#!/bin/sh\n" + extra +
            "while [ $# -gt 0 ]; do if [ \"$1\" = \"--report-path\" ]; then shift; out=\"$1\"; fi; shift; done\n" +
            $"cat > \"$out\" <<'JSONEOF'\n{reportJson}\nJSONEOF\nexit {exitCode}\n");
        File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return script;
    }

    private static async Task<T> WithBinary<T>(string? path, Func<Task<T>> action)
    {
        Environment.SetEnvironmentVariable(GitleaksCli.PathEnvironmentVariable, path);
        try
        {
            return await action();
        }
        finally
        {
            Environment.SetEnvironmentVariable(GitleaksCli.PathEnvironmentVariable, null);
        }
    }

    [Fact]
    public async Task RealGitleaksFindings_AreMerged_DedupedAndFiltered()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory("qodrion-gl-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(root, "Hidden.txt"), "a\nb\nsomething sensitive\n");
            File.WriteAllText(Path.Combine(root, "Same.cs"), "var t = \"ghp_aB3dE6gH9jK2mN5pQ8sT1vW4yZ7bC0eF3hIj\";");
            Directory.CreateDirectory(Path.Combine(root, "bin"));
            var json = $$"""
                [
                  {"RuleID":"generic-api-key","File":"{{root}}/Hidden.txt","StartLine":3,"Fingerprint":"fp-1","Secret":"REDACTED"},
                  {"RuleID":"github-pat","File":"{{root}}/Same.cs","StartLine":1,"Fingerprint":"fp-2","Secret":"REDACTED"},
                  {"RuleID":"generic-api-key","File":"{{root}}/bin/junk.dll.txt","StartLine":1,"Fingerprint":"fp-3","Secret":"REDACTED"}
                ]
                """;
            var binary = FakeGitleaks(root, json);

            var findings = await WithBinary(binary, () => new GitleaksSecretScanner().AnalyzeAsync(new AnalyzerContext(root, Tech, ["bin", "obj"]), CancellationToken.None));

            Assert.Equal(2, findings.Count); // yerleşik (Same.cs:1) + gitleaks'in ek bulduğu (Hidden.txt:3); aynı satır tekrarlanmaz; bin/ elenir
            var extra = findings.Single(f => f.FilePath.EndsWith("Hidden.txt"));
            Assert.Equal(3, extra.LineStart);
            Assert.Contains("gitleaks: generic-api-key", extra.Title);
            Assert.Equal(Confidence.High, extra.Confidence);
            Assert.DoesNotContain("REDACTED", extra.Title);
            Assert.Equal(64, extra.EvidenceHash!.Length); // parmak izinden türetilmiş karma; sır değeri süreçte hiç yok
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Gitleaks_PassesRedactAndTheDirectoryAsArguments()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory("qodrion-gl-").FullName;
        try
        {
            var argsLog = Path.Combine(root, "args.txt");
            var binary = FakeGitleaks(root, "[]", extra: $"echo \"$@\" > \"{argsLog}\"\n");

            await WithBinary(binary, () => GitleaksCli.RunAsync(root, CancellationToken.None));

            var args = File.ReadAllText(argsLog);
            Assert.Contains("dir " + root, args);
            Assert.Contains("--redact", args); // sır değeri rapora hiç yazılmaz
            Assert.Contains("--report-format json", args);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("not json", 0)]
    [InlineData("{\"RuleID\":\"x\"}", 0)]
    [InlineData("[{\"RuleID\":\"x\"}]", 0)]               // eksik alanlar
    [InlineData("[]", 0)]
    public async Task BrokenOrIrrelevantReports_YieldNothing_WithoutThrowing(string json, int exitCode)
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory("qodrion-gl-").FullName;
        try
        {
            var hits = await WithBinary(FakeGitleaks(root, json, exitCode), () => GitleaksCli.RunAsync(root, CancellationToken.None));

            Assert.Empty(hits);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task NonZeroExit_MissingBinary_AndTimeout_AreFailOpen()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory("qodrion-gl-").FullName;
        try
        {
            var valid = "[{\"RuleID\":\"x\",\"File\":\"a.txt\",\"StartLine\":1,\"Fingerprint\":\"f\"}]";

            Assert.Empty(await WithBinary(FakeGitleaks(root, valid, exitCode: 2), () => GitleaksCli.RunAsync(root, CancellationToken.None)));
            Assert.Empty(await WithBinary(Path.Combine(root, "no-such-binary"), () => GitleaksCli.RunAsync(root, CancellationToken.None)));

            var slow = FakeGitleaks(root, valid, extra: "sleep 30\n");
            var sw = System.Diagnostics.Stopwatch.StartNew();
            Assert.Empty(await WithBinary(slow, () => GitleaksCli.RunAsync(root, CancellationToken.None, TimeSpan.FromSeconds(1))));
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(20), sw.Elapsed.ToString());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task ScanCancellation_PropagatesFromTheGitleaksRun()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        var root = Directory.CreateTempSubdirectory("qodrion-gl-").FullName;
        try
        {
            var slow = FakeGitleaks(root, "[]", extra: "sleep 30\n");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                WithBinary(slow, () => GitleaksCli.RunAsync(root, cts.Token)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Parse_ReadsRuleFileLineAndBuildsAFingerprintBasedKey()
    {
        var hits = GitleaksCli.Parse("[{\"RuleID\":\"aws-access-token\",\"File\":\"src/a.cs\",\"StartLine\":7,\"Fingerprint\":\"src/a.cs:aws-access-token:7\"}]");

        var hit = Assert.Single(hits);
        Assert.Equal("aws-access-token", hit.RuleId);
        Assert.Equal("src/a.cs", hit.File);
        Assert.Equal(7, hit.StartLine);
        Assert.Contains("src/a.cs:aws-access-token:7", hit.Fingerprint);
    }

    [Fact]
    public void ResolveBinary_UsesTheEnvironmentOverride_ElseThePathName()
    {
        Assert.Equal("gitleaks", GitleaksCli.ResolveBinary());
        Environment.SetEnvironmentVariable(GitleaksCli.PathEnvironmentVariable, "/opt/gl");
        try
        {
            Assert.Equal("/opt/gl", GitleaksCli.ResolveBinary());
        }
        finally
        {
            Environment.SetEnvironmentVariable(GitleaksCli.PathEnvironmentVariable, null);
        }
    }
}

[CollectionDefinition("SecretScanner", DisableParallelization = true)]
public class SecretScannerCollection;
