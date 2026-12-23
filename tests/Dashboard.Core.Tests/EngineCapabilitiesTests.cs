using Dashboard.Core.Models;
using Dashboard.Core.Recipes;

namespace Dashboard.Core.Tests;

/// <summary>P3: what each engine can actually report/support, so the UI shows "not available"
/// instead of a misleading blank or zero (Findings 3).</summary>
public class EngineCapabilitiesTests
{
    [Theory]
    [InlineData(SourceType.Vllm, true)]
    [InlineData(SourceType.LlamaCpp, true)]
    [InlineData(SourceType.Strata, false)]
    public void ReportsKvCacheUsage(SourceType engine, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.Has(engine, EngineCapability.KvCacheUsage));

    [Theory]
    [InlineData(SourceType.Vllm, true)]
    [InlineData(SourceType.LlamaCpp, false)]
    [InlineData(SourceType.Strata, false)]
    public void HasActivationMap(SourceType engine, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.Has(engine, EngineCapability.ActivationMap));

    /// <summary>Plan S3.4: the tile KvCacheUsage's own doc comment promised, reusing the exact
    /// same MetricsSnapshot.KvPct value but under a Strata-only, correctly-worded label. Must
    /// never overlap with KvCacheUsage -- the two labels mean different things, and this engine
    /// capability model is how the UI tells them apart.</summary>
    [Theory]
    [InlineData(SourceType.Vllm, false)]
    [InlineData(SourceType.LlamaCpp, false)]
    [InlineData(SourceType.Strata, true)]
    public void HasStrataRequestContextUsage_IsStrataOnly_AndNeverTrueWhereKvCacheUsageIs(SourceType engine, bool expected)
    {
        Assert.Equal(expected, EngineCapabilities.Has(engine, EngineCapability.StrataRequestContextUsage));
        Assert.False(EngineCapabilities.Has(engine, EngineCapability.KvCacheUsage) &&
                     EngineCapabilities.Has(engine, EngineCapability.StrataRequestContextUsage));
    }

    [Theory]
    [InlineData(SourceType.Vllm, true)]
    [InlineData(SourceType.LlamaCpp, false)]
    [InlineData(SourceType.Strata, false)]
    public void HasWarmupPhase(SourceType engine, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.Has(engine, EngineCapability.WarmupPhase));

    /// <summary>The flag that answers which probe is worth running, not what it found --
    /// see ExpertHeatCapability and StrataExpertHeatProbeTests for the probe result itself
    /// (S5.1).</summary>
    [Theory]
    [InlineData(SourceType.Vllm, false)]
    [InlineData(SourceType.LlamaCpp, false)]
    [InlineData(SourceType.Strata, true)]
    public void CanProbeExpertHeat_IsStrataOnly(SourceType engine, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.CanProbeExpertHeat(engine));

    [Theory]
    [InlineData(SourceType.Vllm, "vLLM")]
    [InlineData(SourceType.LlamaCpp, "llama.cpp")]
    public void DisplayName(SourceType engine, string expected) =>
        Assert.Equal(expected, EngineCapabilities.DisplayName(engine));

    [Theory]
    [InlineData("vllm", true)]
    [InlineData("llamacpp", true)]
    [InlineData("llama", false)]
    [InlineData("", false)]
    [InlineData("VLLM", false)]
    public void IsKnownEngine_AcceptsOnlyTheExactStorageStrings(string value, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.IsKnownEngine(value));

    // ---- the single list every engine picker / validator is built from ----

    [Fact]
    public void Options_AreTheUserSelectableEngines_VllmFirst()
    {
        Assert.Equal(["vllm", "llamacpp", "strata", "xenithium"], EngineCapabilities.Options.Select(o => o.Storage));
        Assert.Equal(SourceType.Vllm, EngineCapabilities.DefaultEngine.Type);
    }

    [Theory]
    [InlineData("strata", true)]
    [InlineData("Strata", false)]
    [InlineData("strtata", false)]
    public void IsKnownEngine_RejectsStrataTypos_AndTheCapitalisedLabel(string value, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.IsKnownEngine(value));

    /// <summary>FromStorage maps anything unrecognised to vLLM -- deliberate, for old rows, but it
    /// means a stored typo becomes a silent vLLM instance. IsKnownEngine is the only guard, and this
    /// pins the trap for a Strata typo specifically so it stays visible.</summary>
    [Fact]
    public void FromStorage_MapsAStrataTypoToVllm_SilentlyByDesign() =>
        Assert.Equal(SourceType.Vllm, SourceTypeExtensions.FromStorage("strtata"));

    [Fact]
    public void EveryOption_RoundTripsThroughStorage_IsKnown_AndHasALabel()
    {
        foreach (var o in EngineCapabilities.Options)
        {
            Assert.Equal(o.Type, SourceTypeExtensions.FromStorage(o.Storage));
            Assert.True(EngineCapabilities.IsKnownEngine(o.Storage));
            Assert.Equal(o.Label, EngineCapabilities.DisplayName(o.Type));
            Assert.False(string.IsNullOrWhiteSpace(o.Label));
        }
    }

    /// <summary>S4.1 gave Strata a real arg builder (StrataEngineBuilder), so every option in
    /// the picker had one -- until Xenithium (Xenithium Integration doc, section 8's DECIDED
    /// hybrid/console-API-client architecture): the dashboard never spawns xenithium-server
    /// itself, so there is no argv for it to build, and ArgBuilderFactory.Create deliberately
    /// throws NotSupportedException for it rather than fabricate one with nothing to run.</summary>
    [Fact]
    public void EveryOption_HasAnArgBuilder()
    {
        foreach (var o in EngineCapabilities.Options.Where(o => o.Type != SourceType.Xenithium))
            Assert.Equal(o.Type, new ArgBuilderFactory().Create(o.Type).Engine);
    }

    /// <summary>Xenithium's own mirror of the test above: no argv builder exists for it, by
    /// design (see that test's doc comment).</summary>
    [Fact]
    public void Xenithium_HasNoArgBuilder_ByDesign() =>
        Assert.Throws<NotSupportedException>(() => new ArgBuilderFactory().Create(SourceType.Xenithium));

    /// <summary>S3.2's flag (Overview reads it to disable deploy/stop/restart/swap for an
    /// attached instance) -- S4 flipped Strata to hosted, so no engine is attach-only today.</summary>
    [Theory]
    [InlineData(SourceType.Vllm)]
    [InlineData(SourceType.LlamaCpp)]
    [InlineData(SourceType.Strata)]
    [InlineData(SourceType.Xenithium)]
    public void IsAttachOnly_IsFalseForEveryEngine(SourceType engine) =>
        Assert.False(EngineCapabilities.IsAttachOnly(engine));

    [Fact]
    public void IsKnownEngine_IsDerivedFromTheOptions_NotASecondList()
    {
        // Every SourceType that is NOT an option (Ollama, Mock) must be rejected.
        foreach (var type in Enum.GetValues<SourceType>().Where(t => EngineCapabilities.Options.All(o => o.Type != t)))
            Assert.False(EngineCapabilities.IsKnownEngine(type.ToStorage()));
    }

    // ---- recipe-editor facts, derived from the same flag constants the arg builders emit ----

    [Theory]
    [InlineData(SourceType.Vllm, true)]
    [InlineData(SourceType.LlamaCpp, false)]
    [InlineData(SourceType.Strata, false)]
    public void HasTuningDials(SourceType engine, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.Has(engine, EngineCapability.TuningDials));

    /// <summary>S1.8: Strata takes neither its served name nor its context length as an argv
    /// token, so a UI call site must gate on this before calling ServedNameFlag/ContextLengthFlag.</summary>
    [Theory]
    [InlineData(SourceType.Vllm, true)]
    [InlineData(SourceType.LlamaCpp, true)]
    [InlineData(SourceType.Strata, false)]
    public void SetsNameAndContextViaArgv_IsFalseOnlyForStrata(SourceType engine, bool expected) =>
        Assert.Equal(expected, EngineCapabilities.SetsNameAndContextViaArgv(engine));

    [Fact]
    public void ServedNameFlag_ThrowsForStrata_InsteadOfFallingThroughToVllm() =>
        Assert.Throws<NotSupportedException>(() => EngineCapabilities.ServedNameFlag(SourceType.Strata));

    [Fact]
    public void ContextLengthFlag_ThrowsForStrata_InsteadOfFallingThroughToVllm() =>
        Assert.Throws<NotSupportedException>(() => EngineCapabilities.ContextLengthFlag(SourceType.Strata));

    [Fact]
    public void FlagLabels_AreExactlyTheFlagsEachArgBuilderEmits()
    {
        var model = new RecipeModel { Path = "/data/models/m" };
        var server = new RecipeServer { ModelsDir = "/data/models" };
        var instance = new RecipeInstance();

        var vllm = ArgBuilder.Build(model, new VllmRecipe { MaxModelLen = 111, ServedModelName = "x" }, instance, server).Argv.ToList();
        Assert.Equal("111", vllm[vllm.IndexOf(EngineCapabilities.ContextLengthFlag(SourceType.Vllm)) + 1]);
        Assert.Equal("x", vllm[vllm.IndexOf(EngineCapabilities.ServedNameFlag(SourceType.Vllm)) + 1]);

        var llama = LlamaCppArgBuilder.Build(model, new LlamaCppRecipe { MaxModelLen = 222, ServedModelName = "y" }, instance, server).Argv.ToList();
        Assert.Equal("222", llama[llama.IndexOf(EngineCapabilities.ContextLengthFlag(SourceType.LlamaCpp)) + 1]);
        Assert.Equal("y", llama[llama.IndexOf(EngineCapabilities.ServedNameFlag(SourceType.LlamaCpp)) + 1]);
    }
}
