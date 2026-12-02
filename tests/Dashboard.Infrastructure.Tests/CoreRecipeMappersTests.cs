using Dashboard.Core.Models;
using Dashboard.Core.Recipes;
using Dashboard.Infrastructure.Persistence.V2;
using Recipe = Dashboard.Infrastructure.Persistence.V2.Recipe;

namespace Dashboard.Infrastructure.Tests;

/// <summary>ToCoreRecipe's Strata branch (S4.1) -- the EF Recipe entity's 13 Strata-only
/// columns must round-trip into StrataRecipe unchanged, and the vLLM/llama.cpp-only
/// ServedModelName/MaxModelLen columns must NOT leak into it (StrataRecipe's own
/// doc comment: Strata's served name/context come from elsewhere).</summary>
public class CoreRecipeMappersTests
{
    private static Recipe FullStrataRow() => new()
    {
        ServedModelName = "ignored",
        MaxModelLen = 99999,
        ModelAlias = "lab",
        Temperature = 0.7,
        TopP = 0.9,
        TopK = 40,
        MinP = 0.05,
        ReasoningBudgetTokens = 2048,
        AnthropicThinking = "enabled",
        EffortPosition = "high",
        FitMaxTokens = true,
        Mtp = true,
        LazyLoad = false,
        IdleUnloadSeconds = 300,
        EngineSilenceSeconds = 60,
        VramReserveMib = 512,
        ExtraArgs = """[{"key":"data-dir","value":"/data"}]""",
        ExtraEnv = """[{"key":"STRATA_ALLOWED_HOSTS","value":"*"}]""",
    };

    [Fact]
    public void ToCoreRecipe_Strata_MapsAllThirteenDials()
    {
        var recipe = CoreRecipeMappers.ToCoreRecipe(FullStrataRow(), SourceType.Strata);

        var strata = Assert.IsType<StrataRecipe>(recipe);
        Assert.Equal("lab", strata.ModelAlias);
        Assert.Equal(0.7, strata.Temperature);
        Assert.Equal(0.9, strata.TopP);
        Assert.Equal(40, strata.TopK);
        Assert.Equal(0.05, strata.MinP);
        Assert.Equal(2048, strata.ReasoningBudgetTokens);
        Assert.Equal("enabled", strata.AnthropicThinking);
        Assert.Equal("high", strata.EffortPosition);
        Assert.True(strata.FitMaxTokens);
        Assert.True(strata.Mtp);
        Assert.False(strata.LazyLoad);
        Assert.Equal(300, strata.IdleUnloadSeconds);
        Assert.Equal(60, strata.EngineSilenceSeconds);
        Assert.Equal(512, strata.VramReserveMib);
    }

    [Fact]
    public void ToCoreRecipe_Strata_ParsesExtraArgsAndEnv()
    {
        var recipe = CoreRecipeMappers.ToCoreRecipe(FullStrataRow(), SourceType.Strata);

        var strata = Assert.IsType<StrataRecipe>(recipe);
        Assert.Equal("data-dir", Assert.Single(strata.ExtraArgs).Key);
        Assert.Equal("*", Assert.Single(strata.ExtraEnv).Value);
    }

    [Fact]
    public void ToCoreRecipe_Strata_UnsetDials_AreNullNotDefaulted()
    {
        var recipe = CoreRecipeMappers.ToCoreRecipe(new Recipe(), SourceType.Strata);

        var strata = Assert.IsType<StrataRecipe>(recipe);
        Assert.Null(strata.ModelAlias);
        Assert.Null(strata.Temperature);
        Assert.Null(strata.IdleUnloadSeconds);
    }

    [Fact]
    public void ToCoreModel_CarriesStrataQuantThrough()
    {
        var model = CoreRecipeMappers.ToCoreModel(new Model { Path = "/models/x", StrataQuant = "iq3_xxs", Status = "available" });

        Assert.Equal("iq3_xxs", model.StrataQuant);
    }
}
