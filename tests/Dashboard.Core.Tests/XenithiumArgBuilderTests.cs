using Dashboard.Core.Recipes;

namespace Dashboard.Core.Tests;

/// <summary>Xenithium's "argv" builder (Xenithium Supervisor Integration -- Scoping doc):
/// there is no real command line, so <c>argv = ["--model-id", id]</c> names the console's
/// model to launch and every dial lands in <c>Env</c> as an XEN_* key instead of a flag.</summary>
public class XenithiumArgBuilderTests
{
    private static RecipeModel PlainModel(string path = "/data/models/qwen4-35b-a3b") => new() { Path = path };
    private static RecipeServer PlainServer(string modelsDir = "/data/models") => new() { ModelsDir = modelsDir };
    private static RecipeInstance PlainInstance(int port = 9999) => new() { Port = port };
    private static XenithiumRecipe PlainRecipe() => new();

    [Fact]
    public void Build_UsesTheModelPathsLastSegmentAsTheConsoleModelId()
    {
        var result = XenithiumArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());
        Assert.Equal(new[] { "--model-id", "qwen4-35b-a3b" }, result.Argv);
    }

    [Fact]
    public void Build_StripsATrailingSlashFromTheModelPath()
    {
        var model = PlainModel("/data/models/qwen4-35b-a3b/");
        var result = XenithiumArgBuilder.Build(model, PlainRecipe(), PlainInstance(), PlainServer());
        Assert.Equal("qwen4-35b-a3b", result.Argv[1]);
    }

    [Fact]
    public void Build_EmitsNoArgvBeyondModelId_EveryDialGoesToEnv()
    {
        var recipe = new XenithiumRecipe
        {
            ServedName = "qwen4-35b-a3b", Context = 262144, Slots = 16,
            KvPoolTokens = "1048576", KvDtype = "int8-v4", Tp = 1, Vision = true,
        };
        var result = XenithiumArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        Assert.Equal(new[] { "--model-id", "qwen4-35b-a3b" }, result.Argv);
        Assert.Equal("qwen4-35b-a3b", result.Env["XEN_SERVED_NAME"]);
        Assert.Equal("262144", result.Env["XEN_CONTEXT"]);
        Assert.Equal("16", result.Env["XEN_SLOTS"]);
        Assert.Equal("1048576", result.Env["XEN_KV_POOL_TOKENS"]);
        Assert.Equal("int8-v4", result.Env["XEN_KV"]);
        Assert.Equal("1", result.Env["XEN_TP"]);
        Assert.Equal("1", result.Env["XEN_VISION"]);
    }

    [Fact]
    public void Build_OmitsAnyDialTheRecipeLeavesUnset()
    {
        var result = XenithiumArgBuilder.Build(PlainModel(), PlainRecipe(), PlainInstance(), PlainServer());
        Assert.Empty(result.Env);
    }

    [Fact]
    public void Build_VisionFalse_IsEmittedAsZero_NotOmitted()
    {
        var recipe = new XenithiumRecipe { Vision = false };
        var result = XenithiumArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());
        Assert.Equal("0", result.Env["XEN_VISION"]);
    }

    [Fact]
    public void Build_ExtraEnv_OverridesADialsOwnValue()
    {
        var recipe = new XenithiumRecipe
        {
            Context = 262144,
            ExtraEnv = new[] { new RecipeEnvOverride("XEN_CONTEXT", "32768") },
        };
        var result = XenithiumArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());
        Assert.Equal("32768", result.Env["XEN_CONTEXT"]);
    }

    [Fact]
    public void Build_ExtraArgs_PassThroughAsRawXenKeys_NotArgvFlags()
    {
        var recipe = new XenithiumRecipe
        {
            ExtraArgs = new[] { new RecipeExtraArg("XEN_MOE_CPU", "auto"), new RecipeExtraArg("XEN_GRAPHS", null) },
        };
        var result = XenithiumArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());

        Assert.Equal(new[] { "--model-id", "qwen4-35b-a3b" }, result.Argv);
        Assert.Equal("auto", result.Env["XEN_MOE_CPU"]);
        Assert.Equal("1", result.Env["XEN_GRAPHS"]);  // a bare toggle still needs a value in an env dict
    }

    [Fact]
    public void Build_NeverReadsTheSharedBaseFields()
    {
        // ServedModelName/MaxModelLen are deliberately unread here, same convention as
        // StrataRecipe (RecipeArgsInput.cs's own doc comment on XenithiumRecipe) -- the
        // dashboard's generic "Served model name" field is not sent for Xenithium at all.
        var recipe = new XenithiumRecipe { ServedModelName = "should-be-ignored", MaxModelLen = 99999 };
        var result = XenithiumArgBuilder.Build(PlainModel(), recipe, PlainInstance(), PlainServer());
        Assert.DoesNotContain("should-be-ignored", result.Argv);
        Assert.DoesNotContain(result.Env.Values, v => v == "99999");
    }
}
