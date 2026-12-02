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

    /// <summary>S4.1: the gap this test used to pin (ArgBuilderFactory refusing Strata,
    /// StrataArgvPreview always empty) is closed -- see StrataArgBuilderTests for the real
    /// builder's own coverage, including the "never emits the four shared flags" contract.</summary>
    [Fact]
    public void ArgBuilderFactory_BuildsStrataArgv_ViaTheRealProcessRespawnBuilder()
    {
        var builder = new ArgBuilderFactory().Create(SourceType.Strata);
        Assert.Equal(SourceType.Strata, builder.Engine);

        var result = builder.Build(
            new RecipeModel { Path = "/data/models/lab", StrataQuant = "iq3_xxs" },
            new StrataRecipe { ModelAlias = "lab" },
            new RecipeInstance { Port = 9999 },
            new RecipeServer { ModelsDir = "/data/models" });

        Assert.Contains("strata", result.Argv);
        Assert.Contains("launch", result.Argv);
    }

    [Fact]
    public void ArgBuilderFactory_StrataBuilder_RejectsANonStrataRecipe()
    {
        var builder = new ArgBuilderFactory().Create(SourceType.Strata);
        Assert.Throws<ArgumentException>(() => builder.Build(
            new RecipeModel { Path = "/data/models/lab" },
            new VllmRecipe(),
            new RecipeInstance(),
            new RecipeServer { ModelsDir = "/data/models" }));
    }
}
