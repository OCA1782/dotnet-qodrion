using Qodrion.Api.Remediation;
using Xunit;

namespace Qodrion.Api.Tests;

public class RemediationRuleCatalogTests
{
    [Theory]
    [InlineData("QD-DOTNET-SEC-001", RemediationRuleCatalog.SecretPlaceholderTemplate)]
    [InlineData("QD-DOCKER-SEC-001", RemediationRuleCatalog.DockerfileUserTemplate)]
    [InlineData("QD-DOTNET-TEST-002", RemediationRuleCatalog.TestSkeletonTemplate)]
    [InlineData("QD-DOCKER-SEC-002", RemediationRuleCatalog.DockerfileHealthcheckTemplate)]
    public void IsRemediationAllowed_ForEligibleRules_ReturnsTrueWithCorrectTemplate(string ruleId, string expectedTemplate)
    {
        Assert.True(RemediationRuleCatalog.IsRemediationAllowed(ruleId));
        Assert.Equal(expectedTemplate, RemediationRuleCatalog.GetTemplateKey(ruleId));
    }

    [Theory]
    [InlineData("QD-DOTNET-ARCH-001")]
    [InlineData("QD-LEGACY-EOL-001")]
    [InlineData("QD-DOES-NOT-EXIST")]
    [InlineData("QD-DOTNET-TEST-001")]
    public void IsRemediationAllowed_ForIneligibleRules_ReturnsFalse(string ruleId)
    {
        Assert.False(RemediationRuleCatalog.IsRemediationAllowed(ruleId));
        Assert.Null(RemediationRuleCatalog.GetTemplateKey(ruleId));
    }
}
