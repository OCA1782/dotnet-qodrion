using Qodrion.Worker.RuleCatalog;
using Xunit;

namespace Qodrion.Worker.Tests;

public class RuleCatalogTests
{
    [Fact]
    public void Catalog_ContainsAtLeast20Rules()
    {
        Assert.True(RuleCatalog.RuleCatalog.All.Count >= 20);
    }

    [Fact]
    public void Catalog_AllRuleIdsAreUnique()
    {
        var ids = RuleCatalog.RuleCatalog.All.Select(r => r.RuleId).ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }

    [Theory]
    [InlineData("QD-DOTNET-ARCH-001")]
    [InlineData("QD-DOTNET-SEC-001")]
    [InlineData("QD-DOTNET-CONFIG-001")]
    [InlineData("QD-DOTNET-DEP-002")]
    [InlineData("QD-LEGACY-EOL-001")]
    public void Catalog_ContainsExpectedRuleId(string ruleId)
    {
        Assert.NotNull(RuleCatalog.RuleCatalog.Get(ruleId));
    }

    [Fact]
    public void Catalog_Get_UnknownRuleId_ReturnsNull()
    {
        Assert.Null(RuleCatalog.RuleCatalog.Get("QD-DOES-NOT-EXIST"));
    }
}
