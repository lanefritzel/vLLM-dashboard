using Bunit;
using Dashboard.Core.Models;
using Dashboard.Infrastructure.Persistence.V2;
using Dashboard.Web.Components.ModelsRecipes;
using Dashboard.Web.Components.Shared;
using Microsoft.Extensions.DependencyInjection;

namespace Dashboard.Web.Tests;

/// <summary>P5: the recipe editor shows only the dials the target engine has -- one form, with the
/// vLLM-only sections hidden for llama.cpp (the UI counterpart of LlamaCppRecipe having no such
/// properties). The vLLM form is unchanged.</summary>
public class RecipeEditorDialogTests : BunitContext
{
    private static readonly string[] VllmOnlyIds =
    [
        "rc-gpu-mem", "rc-kv-dtype", "rc-dtype", "rc-max-batched", "rc-block-size", "rc-tool-parser", "rc-reasoning-parser",
    ];

    private static readonly string[] VllmOnlyCheckboxes = ["Enforce eager", "Speculative decoding", "Auto tool choice"];

    private readonly List<SourceType?> _validatedWith = new();
    private readonly List<Recipe> _saved = new();

    private IRenderedComponent<RecipeEditorDialog> RenderEditor(SourceType engine, Recipe? recipe = null, bool isNew = false)
    {
        Services.AddSingleton(ProxyStub.Create<IRecipeService>(h =>
        {
            h["ValidateDraftAsync"] = a => { _validatedWith.Add((SourceType?)a[2]); return Task.FromResult(new Dashboard.Core.Recipes.CompatibilityResult()); };
            h["UpdateAsync"] = a => { var r = (Recipe)a[0]!; _saved.Add(r); return Task.FromResult(r); };
            h["CreateAsync"] = a => { var r = (Recipe)a[0]!; _saved.Add(r); return Task.FromResult(r); };
        }));
        // Never called by these tests -- AdminUrl/XenithiumModelId are both left null, so neither
        // the catalogue load nor the memory-cost preview ever reaches this client. Still has to be
        // registered: the dialog's @inject throws at render time otherwise.
        Services.AddSingleton(ProxyStub.Create<Dashboard.Core.Abstractions.ISupervisorClient>(_ => { }));
        JSInterop.Mode = JSRuntimeMode.Loose;
        return Render<RecipeEditorDialog>(p => p
            .Add(c => c.Model, recipe ?? new Recipe { Id = 4, ServerId = 1, Name = "r", ServedModelName = "main", MaxModelLen = 4096 })
            .Add(c => c.IsNew, isNew)
            .Add(c => c.Engine, engine));
    }

    [Fact]
    public void Vllm_ShowsEveryDial_AsToday()
    {
        var cut = RenderEditor(SourceType.Vllm);
        foreach (var id in VllmOnlyIds)
            Assert.NotEmpty(cut.FindAll("#" + id));
        foreach (var label in VllmOnlyCheckboxes)
            Assert.Contains(label, cut.Markup);
        Assert.Contains("Sizing &amp; memory", cut.Markup);
        Assert.Contains("Max model length", cut.Markup);
    }

    /// <summary>P6: the GPU-layers dropdown is llama.cpp-only -- vLLM has its own analogous dial
    /// (GpuMemoryUtilization) and no --gpu-layers concept at all.</summary>
    [Fact]
    public void Vllm_HasNoGpuLayersDropdown()
    {
        var cut = RenderEditor(SourceType.Vllm);
        Assert.Empty(cut.FindAll("#rc-gpu-layers"));
    }

    [Fact]
    public void LlamaCpp_ShowsTheGpuLayersDropdown_WithExactlyThreeOptions_NoFreeText()
    {
        var cut = RenderEditor(SourceType.LlamaCpp);
        var select = cut.Find("#rc-gpu-layers");
        Assert.Equal("select", select.TagName.ToLowerInvariant());
        var options = select.QuerySelectorAll("option");
        Assert.Equal(3, options.Length);
        Assert.Equal(new[] { "auto", "all", "cpu" }, options.Select(o => o.GetAttribute("value")));
    }

    [Fact]
    public void LlamaCpp_GpuLayers_PrefillsFromTheRecipe_AndRoundTripsThroughSave()
    {
        var recipe = new Recipe { Id = 4, ServerId = 1, Name = "r", ServedModelName = "main", MaxModelLen = 4096, GpuLayers = "all" };
        var cut = RenderEditor(SourceType.LlamaCpp, recipe);

        Assert.Equal("all", cut.Find("#rc-gpu-layers").GetAttribute("value"));

        cut.Find("#rc-gpu-layers").Change("cpu");
        cut.Find("form#recipe-form").Submit();

        var saved = Assert.Single(_saved);
        Assert.Equal("cpu", saved.GpuLayers);
    }

    [Fact]
    public void LlamaCpp_HidesEveryVllmOnlyDial()
    {
        var cut = RenderEditor(SourceType.LlamaCpp);
        foreach (var id in VllmOnlyIds)
            Assert.Empty(cut.FindAll("#" + id));
        foreach (var label in VllmOnlyCheckboxes)
            Assert.DoesNotContain(label, cut.Markup);
        Assert.DoesNotContain("Tools &amp; reasoning", cut.Markup);
        Assert.DoesNotContain("Performance", cut.Markup);
    }

    [Fact]
    public void LlamaCpp_StillShowsTheSharedFields_NamedAfterItsOwnFlags()
    {
        var cut = RenderEditor(SourceType.LlamaCpp);
        foreach (var id in new[] { "rc-name", "rc-description", "rc-served-name", "rc-max-len" })
            Assert.NotEmpty(cut.FindAll("#" + id));
        Assert.Contains("--ctx-size", cut.Markup);
        Assert.Contains("--alias", cut.Markup);
        Assert.DoesNotContain("--max-model-len", cut.Markup);
        Assert.Contains("Extra args", cut.Markup);
        Assert.Contains("Environment vars", cut.Markup);
    }

    [Fact]
    public void Validation_IsAskedForTheEditorsEngine()
    {
        RenderEditor(SourceType.LlamaCpp);
        Assert.Equal(SourceType.LlamaCpp, Assert.Single(_validatedWith));
    }

    /// <summary>Regression: RevalidateAsync is fired with "_ = RevalidateAsync()" from a
    /// synchronous ValueChanged lambda, so Blazor's own post-event render always ran before
    /// that await resolved. Without an explicit StateHasChanged() once it completes, a single
    /// field edit's hard-block Callout would never actually repaint -- it only ever showed up
    /// "one keystroke late", picked up by chance on whatever render happened next.</summary>
    [Fact]
    public async Task HardBlock_FromASingleFieldEdit_ActuallyRepaints()
    {
        Services.AddSingleton(ProxyStub.Create<IRecipeService>(h =>
        {
            h["ValidateDraftAsync"] = _ => Task.FromResult(new Dashboard.Core.Recipes.CompatibilityResult
            {
                HardBlocks = [new Dashboard.Core.Recipes.CompatibilityIssue("gpu_mem_range", "must be greater than 0 and at most 1.")],
            });
        }));
        Services.AddSingleton(ProxyStub.Create<Dashboard.Core.Abstractions.ISupervisorClient>(_ => { }));
        JSInterop.Mode = JSRuntimeMode.Loose;
        var cut = Render<RecipeEditorDialog>(p => p
            .Add(c => c.Model, new Recipe { Id = 4, ServerId = 1, Name = "r", ServedModelName = "main", MaxModelLen = 4096 })
            .Add(c => c.Engine, SourceType.Vllm));

        await cut.InvokeAsync(() => cut.Find("#rc-gpu-mem").Input("1.5"));

        Assert.Contains("must be greater than 0 and at most 1", cut.Markup);
    }

    /// <summary>S1.8: Strata's served name is a config alias and its context length comes from
    /// the model pack -- neither is an argv flag, so the editor must never print one for it
    /// (the trap the doc calls out: the no-dials branch used to fall through to vLLM's tokens).</summary>
    [Fact]
    public void Strata_ShowsNoArgvTokenAnywhereInTheForm()
    {
        var cut = RenderEditor(SourceType.Strata);
        foreach (var flag in new[] { "--max-model-len", "--served-model-name", "--alias", "--ctx-size" })
            Assert.DoesNotContain(flag, cut.Markup);
    }

    [Fact]
    public void Strata_HidesTheVllmSizingBlock_AndShowsAReasonBearingCalloutInstead()
    {
        var cut = RenderEditor(SourceType.Strata);
        Assert.Empty(cut.FindAll("#rc-max-len"));
        Assert.DoesNotContain("Sizing", cut.Markup);
        Assert.Contains("No served name or context size here", cut.Markup);
    }

    [Fact]
    public void Strata_StillShowsTheSharedIdentityFields()
    {
        var cut = RenderEditor(SourceType.Strata);
        foreach (var id in new[] { "rc-name", "rc-description", "rc-served-name" })
            Assert.NotEmpty(cut.FindAll("#" + id));
    }

    private static readonly string[] StrataDialIds =
    [
        "rc-strata-alias", "rc-strata-temp", "rc-strata-topp", "rc-strata-topk", "rc-strata-minp",
        "rc-strata-budget", "rc-strata-thinking", "rc-strata-effort", "rc-strata-idle", "rc-strata-silence", "rc-strata-vram",
        "rc-strata-context", "rc-strata-drafting", "rc-strata-mtp",
    ];

    [Fact]
    public void Strata_ShowsItsOwnThirteenDials()
    {
        var cut = RenderEditor(SourceType.Strata);
        foreach (var id in StrataDialIds)
            Assert.NotEmpty(cut.FindAll("#" + id));
        Assert.Contains("Fit max tokens", cut.Markup);
        Assert.Contains("MTP", cut.Markup);
        Assert.Contains("Lazy load", cut.Markup);
    }

    /// <summary>S4.2: Context/Drafting replace the Extra-Args workaround the owner was using
    /// (confirmed live: a real recipe had drafting=auto/mtp=off set via Extra Args before
    /// these dials existed) -- round-trips through the form into the saved draft.</summary>
    [Fact]
    public async Task Strata_ContextAndDrafting_RoundTripThroughSave()
    {
        var cut = RenderEditor(SourceType.Strata);

        cut.Find("#rc-strata-context").Input("128k");
        cut.Find("#rc-strata-drafting").Change("auto");
        await cut.InvokeAsync(() => cut.Find("form").Submit());

        Assert.Equal("128k", _saved.Single().Context);
        Assert.Equal("auto", _saved.Single().Drafting);
    }

    /// <summary>Only two of the five Drafting choices actually read the MTP fallback dial --
    /// disabling them when it's explicitly off is the UI making that dependency impossible to
    /// miss, rather than silently accepting a contradictory combination at save time.</summary>
    [Fact]
    public void Strata_MtpExplicitlyOff_DisablesTheDraftingOptionsThatDependOnIt()
    {
        var cut = RenderEditor(SourceType.Strata);
        cut.Find("#rc-strata-mtp").Change("off");

        var options = cut.Find("#rc-strata-drafting").Children.ToDictionary(o => o.GetAttribute("value") ?? "");
        Assert.NotNull(options["auto"].GetAttribute("disabled"));
        Assert.NotNull(options["mtp"].GetAttribute("disabled"));
        Assert.Null(options["dflash2"].GetAttribute("disabled"));
        Assert.Null(options["dfly"].GetAttribute("disabled"));
        Assert.Null(options["off"].GetAttribute("disabled"));
    }

    [Fact]
    public void Strata_MtpEngineDefaultOrOn_LeavesEveryDraftingOptionEnabled()
    {
        var cut = RenderEditor(SourceType.Strata);

        var options = cut.Find("#rc-strata-drafting").Children;
        Assert.All(options, o => Assert.Null(o.GetAttribute("disabled")));

        cut.Find("#rc-strata-mtp").Change("on");
        Assert.All(cut.Find("#rc-strata-drafting").Children, o => Assert.Null(o.GetAttribute("disabled")));
    }

    /// <summary>Switching MTP off after Drafting was already set to "auto"/"mtp" would otherwise
    /// save a contradiction the disabled options above already warn against -- this is the
    /// save-time half of that same guarantee.</summary>
    [Fact]
    public async Task Strata_TurningMtpOff_ClearsAContradictoryDraftingChoice_BackToEngineDefault()
    {
        var cut = RenderEditor(SourceType.Strata);
        cut.Find("#rc-strata-drafting").Change("auto");

        cut.Find("#rc-strata-mtp").Change("off");
        await cut.InvokeAsync(() => cut.Find("form").Submit());

        Assert.Null(_saved.Single().Drafting);
        Assert.False(_saved.Single().Mtp);
    }

    [Fact]
    public void Vllm_NeverShowsTheStrataDials()
    {
        var cut = RenderEditor(SourceType.Vllm);
        foreach (var id in StrataDialIds)
            Assert.Empty(cut.FindAll("#" + id));
    }

    [Fact]
    public void LlamaCpp_NeverShowsTheStrataDials()
    {
        var cut = RenderEditor(SourceType.LlamaCpp);
        foreach (var id in StrataDialIds)
            Assert.Empty(cut.FindAll("#" + id));
    }

    [Fact]
    public void Strata_DialsPrefillFromTheRecipe_AndRoundTripThroughSave()
    {
        var recipe = new Recipe
        {
            Id = 4, ServerId = 1, Name = "r", ServedModelName = "main", MaxModelLen = 4096,
            ModelAlias = "lab", Temperature = 0.7, IdleUnloadSeconds = 300, LazyLoad = true,
        };
        var cut = RenderEditor(SourceType.Strata, recipe);

        Assert.Equal("lab", cut.Find("#rc-strata-alias").GetAttribute("value"));
        Assert.Equal("0.7", cut.Find("#rc-strata-temp").GetAttribute("value"));
        Assert.Equal("300", cut.Find("#rc-strata-idle").GetAttribute("value"));

        cut.Find("#rc-strata-alias").Input("renamed-alias");
        cut.Find("form#recipe-form").Submit();

        var saved = Assert.Single(_saved);
        Assert.Equal("renamed-alias", saved.ModelAlias);
        Assert.Equal(0.7, saved.Temperature);
        Assert.Equal(300, saved.IdleUnloadSeconds);
        Assert.True(saved.LazyLoad);
    }

    [Fact]
    public void SavingALlamaCppRecipe_LeavesTheHiddenVllmValuesUntouched()
    {
        // A recipe isn't tied to one engine; hiding a dial must not reset what a vLLM instance may still use.
        var recipe = new Recipe
        {
            Id = 4, ServerId = 1, Name = "r", ServedModelName = "main", MaxModelLen = 4096,
            GpuMemoryUtilization = 0.5f, Dtype = "float16", BlockSize = 32, ToolCallParser = "qwen3_coder",
        };
        var cut = RenderEditor(SourceType.LlamaCpp, recipe);
        cut.Find("#rc-name").Input("renamed");
        cut.Find("form#recipe-form").Submit();

        var saved = Assert.Single(_saved);
        Assert.Equal("renamed", saved.Name);
        Assert.Equal(0.5f, saved.GpuMemoryUtilization);
        Assert.Equal("float16", saved.Dtype);
        Assert.Equal(32, saved.BlockSize);
        Assert.Equal("qwen3_coder", saved.ToolCallParser);
    }

    /// <summary>Xenithium's served name and context are XEN_* config keys, not argv flags --
    /// same trap as Strata (doc section 12.8): the no-dials branch must never fall through to
    /// vLLM's --max-model-len/--served-model-name tokens.</summary>
    [Fact]
    public void Xenithium_ShowsNoArgvTokenAnywhereInTheForm()
    {
        var cut = RenderEditor(SourceType.Xenithium);
        foreach (var flag in new[] { "--max-model-len", "--served-model-name", "--alias", "--ctx-size" })
            Assert.DoesNotContain(flag, cut.Markup);
    }

    [Fact]
    public void Xenithium_HidesTheVllmSizingBlock_AndShowsAReasonBearingCalloutInstead()
    {
        var cut = RenderEditor(SourceType.Xenithium);
        Assert.Empty(cut.FindAll("#rc-max-len"));
        Assert.Contains("No served name or context size here", cut.Markup);
    }

    [Fact]
    public void Xenithium_StillShowsTheSharedIdentityFields()
    {
        var cut = RenderEditor(SourceType.Xenithium);
        foreach (var id in new[] { "rc-name", "rc-description", "rc-served-name" })
            Assert.NotEmpty(cut.FindAll("#" + id));
    }

    private static readonly string[] XenithiumDialIds =
    [
        "rc-xen-served-name", "rc-xen-context", "rc-xen-slots", "rc-xen-kv-pool", "rc-xen-kv-dtype", "rc-xen-tp",
    ];

    [Fact]
    public void Xenithium_ShowsItsOwnDials()
    {
        var cut = RenderEditor(SourceType.Xenithium);
        foreach (var id in XenithiumDialIds)
            Assert.NotEmpty(cut.FindAll("#" + id));
        Assert.Contains("Vision", cut.Markup);
    }

    [Fact]
    public void Vllm_NeverShowsTheXenithiumDials()
    {
        var cut = RenderEditor(SourceType.Vllm);
        foreach (var id in XenithiumDialIds)
            Assert.Empty(cut.FindAll("#" + id));
    }

    [Fact]
    public void LlamaCpp_NeverShowsTheXenithiumDials()
    {
        var cut = RenderEditor(SourceType.LlamaCpp);
        foreach (var id in XenithiumDialIds)
            Assert.Empty(cut.FindAll("#" + id));
    }

    [Fact]
    public void Xenithium_DialsPrefillFromTheRecipe_AndRoundTripThroughSave()
    {
        var recipe = new Recipe
        {
            Id = 4, ServerId = 1, Name = "r", ServedModelName = "main", MaxModelLen = 4096,
            XenithiumServedName = "lab", XenithiumContext = 32768, XenithiumSlots = 4,
            XenithiumKvPoolTokens = "8192", XenithiumKvDtype = "fp8", XenithiumTp = 2, XenithiumVision = true,
        };
        var cut = RenderEditor(SourceType.Xenithium, recipe);

        Assert.Equal("lab", cut.Find("#rc-xen-served-name").GetAttribute("value"));
        Assert.Equal("32768", cut.Find("#rc-xen-context").GetAttribute("value"));
        Assert.Equal("4", cut.Find("#rc-xen-slots").GetAttribute("value"));

        cut.Find("#rc-xen-served-name").Input("renamed-served");
        cut.Find("form#recipe-form").Submit();

        var saved = Assert.Single(_saved);
        Assert.Equal("renamed-served", saved.XenithiumServedName);
        Assert.Equal(32768, saved.XenithiumContext);
        Assert.Equal(4, saved.XenithiumSlots);
        Assert.Equal("8192", saved.XenithiumKvPoolTokens);
        Assert.Equal("fp8", saved.XenithiumKvDtype);
        Assert.Equal(2, saved.XenithiumTp);
        Assert.True(saved.XenithiumVision);
    }
}
