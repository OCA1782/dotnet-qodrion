using Qodrion.Worker.Analyzers;
using Qodrion.Worker.Fingerprint;
using Xunit;

namespace Qodrion.Worker.Tests;

/// <summary>Sözleşmenin (IAnalyzer) derlenebilir ve uygulanabilir olduğunu doğrulayan sahte analyzer.</summary>
file sealed class FakeAnalyzer : IAnalyzer
{
    public string Name => "FakeAnalyzer";
    public string Version => "1.0.0";

    public bool CanAnalyze(ProjectTechStack techStack) => techStack.HasCsProj;

    public Task<IReadOnlyList<Finding>> AnalyzeAsync(AnalyzerContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<Finding> findings =
        [
            new Finding(
                RuleId: "QD-DOTNET-ARCH-001",
                Title: "Test finding",
                Category: FindingCategory.Architecture,
                Severity: Severity.High,
                Confidence: Confidence.High,
                FilePath: "Fake.cs",
                LineStart: 1,
                LineEnd: 1,
                EvidenceType: "snippet",
                EvidenceHash: null,
                AnalyzerName: Name,
                AnalyzerVersion: Version,
                RemediationHint: null),
        ];
        return Task.FromResult(findings);
    }
}

public class AnalyzerContractTests
{
    [Fact]
    public async Task FakeAnalyzer_CanAnalyzeAndProduceFinding()
    {
        IAnalyzer analyzer = new FakeAnalyzer();
        var techStack = new ProjectTechStack(true, true, false, false, false, "dotnet-modern");

        Assert.True(analyzer.CanAnalyze(techStack));

        var context = new AnalyzerContext("C:\\fake", techStack, []);
        var findings = await analyzer.AnalyzeAsync(context, CancellationToken.None);

        var finding = Assert.Single(findings);
        Assert.Equal("QD-DOTNET-ARCH-001", finding.RuleId);
        Assert.Equal(FindingCategory.Architecture, finding.Category);
        Assert.NotEqual(Guid.Empty, finding.FindingId);
    }

    [Fact]
    public void FakeAnalyzer_CannotAnalyze_WhenNoCsProj()
    {
        IAnalyzer analyzer = new FakeAnalyzer();
        var techStack = new ProjectTechStack(false, false, false, false, false, "unknown");

        Assert.False(analyzer.CanAnalyze(techStack));
    }
}
