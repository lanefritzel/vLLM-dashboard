using Dashboard.Core.Recipes;

namespace Dashboard.Core.Tests;

/// <summary>Strata's argv builder over <see cref="StrataRecipe"/> (S4.1). Unlike vLLM/llama.cpp,
/// most dials are "--set key=value" config pairs (<see cref="StrataConfigPlan"/>), not argv
/// flags -- these tests pin that --set is repeated once per key, never collapsed or
/// overwritten the way <see cref="ArgBuilderCommon.AppendFlag"/> would treat a duplicate
/// single-value flag.</summary>
public class StrataArgBuilderTests
{
    private static RecipeModel PlainModel(string path = "/data/models/plain-model", string? quant = "iq3_xxs") =>
        new() { Path = path, StrataQuant = quant };
    private static RecipeServer PlainServer(string modelsDir = "/data/models") => new() { ModelsDir = modelsDir };
    private static RecipeInstance PlainInstance(int port = 9999) => new() { Port = port };
    private static StrataRecipe PlainRecipe() => new();

    private static List<string> Sets(IReadOnlyList<string> argv)
    {
        var sets = new List<string>();
        for (var i = 0; i < argv.Count - 1; i++)
            if (argv[i] == "--set")
                sets.Add(argv[i + 1]);
        return sets;
    }

    private static Dictionary<string, string?> ToFlagDictionary(IReadOnlyList<string> argv)
    {
        var result = new Dictionary<string, string?>(StringComparer.Ordinal);
        for (var i = 2; i < argv.Count; i++)
        {
            var token = argv[i];
            if (!token.StartsWith("--", StringComparison.Ordinal) || token == "--set")
                continue;
            var hasValue = i + 1 < argv.Count && !argv[i + 1].StartsWith("--", StringComparison.Ordinal);
            result[token] = hasValue ? argv[++i] : null;
        }
        return result;
    }

    [Fact]
    public void Build_PlainModel_EmitsStrataLaunchModelPathAndQuant()
    {
        var result = StrataArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());

        Assert.Equal(new[] { "strata", "launch", "--model-path", "/models/plain-model" }, result.Argv.Take(4));
        var flags = ToFlagDictionary(result.Argv);
        Assert.Equal("iq3_xxs", flags["--model"]);
        Assert.Equal("9999", flags["--port"]);
    }

    [Fact]
    public void Build_SubstitutesTheModelsDirPrefixForTheContainerPath()
    {
        var model = PlainModel("/home/user/hf-models/hf-cache/some-model");
        var server = PlainServer("/home/user/hf-models");
        var result = StrataArgBuilder.Build(model, PlainRecipe(), PlainInstance(), server);

        Assert.Equal("/models/hf-cache/some-model", result.Argv[3]);
    }

    [Fact]
    public void Build_NoQuantSet_OmitsTheModelFlag_RatherThanGuessingOne()
    {
        var result = StrataArgBuilder.Build(PlainModel(quant: null), PlainRecipe(), PlainInstance(), PlainServer());

        Assert.False(ToFlagDictionary(result.Argv).ContainsKey("--model"));
    }

    [Fact]
    public void Build_InjectsTheInstancesPort()
    {
        var result = StrataArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(port: 8123), PlainServer());

        Assert.Equal("8123", ToFlagDictionary(result.Argv)["--port"]);
    }

    /// <summary>S3 ground rules, Findings F9: every engine this app supervises runs keyless --
    /// Strata's own base image auto-generates a key when this is left out, which conflicts
    /// with that assumption, so it is never omitted.</summary>
    [Fact]
    public void Build_AlwaysPassesNoApiKey()
    {
        var result = StrataArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());

        var flags = ToFlagDictionary(result.Argv);
        Assert.True(flags.ContainsKey("--no-api-key"));
        Assert.Null(flags["--no-api-key"]);
    }

    [Fact]
    public void Build_AlwaysPassesNoTuiAndRestart()
    {
        var result = StrataArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());

        var flags = ToFlagDictionary(result.Argv);
        Assert.True(flags.ContainsKey("--no-tui"));
        Assert.True(flags.ContainsKey("--restart"));
    }

    [Fact]
    public void Build_UnsetDials_EmitNoSetFlagsAtAll()
    {
        var result = StrataArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());

        Assert.Empty(Sets(result.Argv));
    }

    [Fact]
    public void Build_EachConfiguredDial_BecomesItsOwnSetFlag_NeverCollapsedIntoOne()
    {
        var recipe = PlainRecipe() with { ModelAlias = "lab", MinP = 0.1, IdleUnloadSeconds = 300 };
        var result = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        var sets = Sets(result.Argv);
        Assert.Equal(3, sets.Count); // not collapsed into one --set, and none dropped
        Assert.Contains("aliases=lab", sets);
        Assert.Contains("sampling.min_p=0.1", sets);
        Assert.Contains("idle_unload_s=300", sets);
    }

    [Fact]
    public void Build_SetFlags_AreOrderedByKey_SameInputsSameOrder()
    {
        var recipe = PlainRecipe() with { ModelAlias = "lab", Mtp = true, IdleUnloadSeconds = 60 };
        var first = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());
        var second = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        Assert.Equal(first.Argv, second.Argv);
        Assert.Equal(Sets(first.Argv).OrderBy(s => s, StringComparer.Ordinal), Sets(first.Argv));
    }

    [Fact]
    public void Build_NeverEmitsTheFourSharedArgvFlags_ServedNameAndContextComeFromTheEngineOrThePack()
    {
        var recipe = PlainRecipe() with { ModelAlias = "lab" };
        var result = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        foreach (var flag in new[] { EngineFlags.VllmServedModelName, EngineFlags.VllmMaxModelLen, EngineFlags.LlamaCppAlias, EngineFlags.LlamaCppCtxSize })
            Assert.DoesNotContain(flag, result.Argv);
    }

    [Fact]
    public void Build_ExtraArgOverridingADial_ReplacesInPlace_NeverTwice()
    {
        var recipe = PlainRecipe() with { ExtraArgs = new[] { new RecipeExtraArg("model", "q4_k_m") } };
        var result = StrataArgBuilder.Build(PlainModel(quant: "iq3_xxs"), recipe, PlainInstance(), PlainServer());

        Assert.Single(result.Argv, a => a == "--model");
        Assert.Equal("q4_k_m", ToFlagDictionary(result.Argv)["--model"]);
    }

    /// <summary>The instance's own port is injected last, same precedence as the other two
    /// builders ("...then extra_args, which may override anything above...then the
    /// instance's own --port, injected last") -- an extra_arg can't win against it.</summary>
    [Fact]
    public void Build_InstancesOwnPort_AlwaysWinsOverAnExtraArgTryingToOverrideIt()
    {
        var recipe = PlainRecipe() with { ExtraArgs = new[] { new RecipeExtraArg("port", "7777") } };
        var result = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(port: 9999), PlainServer());

        Assert.Single(result.Argv, a => a == "--port");
        Assert.Equal("9999", ToFlagDictionary(result.Argv)["--port"]);
    }

    [Fact]
    public void Build_ExtraArgWithBlankValue_EmitsABooleanFlag()
    {
        var recipe = PlainRecipe() with { ExtraArgs = new[] { new RecipeExtraArg("retune", "") } };
        var result = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        var flags = ToFlagDictionary(result.Argv);
        Assert.True(flags.ContainsKey("--retune"));
        Assert.Null(flags["--retune"]);
    }

    [Fact]
    public void Build_ExtraEnv_MergesWithLaterKeyWinningOnADuplicate()
    {
        var recipe = PlainRecipe() with
        {
            ExtraEnv = new[]
            {
                new RecipeEnvOverride("STRATA_ALLOWED_HOSTS", "a"),
                new RecipeEnvOverride("STRATA_ALLOWED_HOSTS", "b"),
            },
        };
        var result = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        Assert.Equal("b", result.Env["STRATA_ALLOWED_HOSTS"]);
    }

    /// <summary>S4.2: Context/Drafting are plain argv flags, not --set config pairs (confirmed
    /// absent from the real captured GET /config body, same confirmation every StrataConfigPlan
    /// key has) -- so they must show up as ordinary flags, never inside a Sets() entry.</summary>
    [Fact]
    public void Build_ContextAndDrafting_EmitAsPlainArgvFlags_NotSetPairs()
    {
        var recipe = PlainRecipe() with { Context = "128k", Drafting = "auto" };
        var result = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        var flags = ToFlagDictionary(result.Argv);
        Assert.Equal("128k", flags["--context"]);
        Assert.Equal("auto", flags["--drafting"]);
        Assert.Empty(Sets(result.Argv));
    }

    [Fact]
    public void Build_ContextAndDraftingUnset_OmitBothFlags()
    {
        var result = StrataArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());

        var flags = ToFlagDictionary(result.Argv);
        Assert.False(flags.ContainsKey("--context"));
        Assert.False(flags.ContainsKey("--drafting"));
    }

    [Fact]
    public void Build_SameInputsAlwaysProduceIdenticalArgvOrder()
    {
        var recipe = PlainRecipe() with { ModelAlias = "lab", LazyLoad = true };
        var first = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());
        var second = StrataArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        Assert.Equal(first.Argv, second.Argv);
    }
}
