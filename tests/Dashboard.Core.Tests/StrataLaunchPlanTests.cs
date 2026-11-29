using Dashboard.Core.Models;
using Dashboard.Core.Recipes;

namespace Dashboard.Core.Tests;

/// <summary>S1.5: Strata's dials are config keys, never argv -- confirmed against the
/// real captured GET /config body, not re-derived from this doc's own prose.</summary>
public class StrataLaunchPlanTests
{
    [Fact]
    public void StrataConfigPlan_EmitsOnlyKeysTheEngineAdvertises()
    {
        var advertised = StrataFixtures.ConfigKeys();
        var plan = StrataConfigPlan.From(new StrataRecipe
        {
            ModelAlias = "lab",
            MinP = 0.1,
            IdleUnloadSeconds = 300,
            Mtp = false,
        });

        Assert.NotEmpty(plan);
        foreach (var key in plan.Keys)
            Assert.Contains(key, advertised);
    }

    [Fact]
    public void StrataConfigPlan_EmitsNothingForUnsetDials() =>
        Assert.Empty(StrataConfigPlan.From(new StrataRecipe()));

    [Fact]
    public void StrataDeploy_EmitsNoneOfTheFourSharedArgvFlags()
    {
        var argv = StrataArgvPreview.For(new StrataRecipe { ModelAlias = "lab" });
        foreach (var flag in new[] { EngineFlags.VllmServedModelName, EngineFlags.VllmMaxModelLen, EngineFlags.LlamaCppAlias, EngineFlags.LlamaCppCtxSize })
            Assert.DoesNotContain(flag, argv);
    }

    [Fact]
    public void ArgBuilderFactory_RefusesStrata_UntilS4_1BuildsAProcessRespawnBuilder() =>
        Assert.Throws<NotSupportedException>(() => new ArgBuilderFactory().Create(SourceType.Strata));
}
