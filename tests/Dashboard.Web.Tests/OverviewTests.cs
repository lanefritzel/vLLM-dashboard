using System.Text.Json;
using Bunit;
using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;
using Dashboard.Core.Supervisor;
using Dashboard.Infrastructure.Persistence.V2;
using Dashboard.Infrastructure.Visualizer;
using Dashboard.Web.Components.Pages;
using Dashboard.Web.Components.Shared;
using Dashboard.Web.Metrics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dashboard.Web.Tests;

/// <summary>W2/W3 (Widgets &amp; Capability Model Refactor): the Overview page itself -- not just
/// the isolated widget host/catalog -- actually wires an instance's engine into which widgets
/// render as data arrives, the same way production does via the real MetricsWidgetCatalog.</summary>
public class OverviewTests : BunitContext
{
    private static Instance MakeInstance(SourceType engine, string? host = null) =>
        new() { Id = 1, ServerId = 1, Label = "i", ProxySlug = "i", Engine = engine.ToStorage(), Host = host, Port = 8085 };

    private IRenderedComponent<Overview> RenderOverview(
        SourceType engine, Instance? instanceOverride = null, IHttpClientFactory? httpClientFactory = null,
        IDeploymentService? deploymentService = null, IMetricsWidgetCatalog? widgetCatalog = null,
        IServerService? serverService = null, IInstanceService? instanceService = null,
        ISupervisorClient? supervisorClient = null, IModelService? modelService = null)
    {
        Services.AddSingleton(serverService ?? ProxyStub.Create<IServerService>(h =>
            h["ListAsync"] = _ => Task.FromResult<IReadOnlyList<Server>>([new Server { Id = 1, Label = "s" }])));
        Services.AddSingleton(instanceService ?? ProxyStub.Create<IInstanceService>(h =>
            h["ListByServerAsync"] = _ => Task.FromResult<IReadOnlyList<Instance>>([instanceOverride ?? MakeInstance(engine)])));
        Services.AddSingleton(modelService ?? ProxyStub.Create<IModelService>(h =>
            h["ListByServerAsync"] = _ => Task.FromResult<IReadOnlyList<Model>>([])));
        Services.AddSingleton(ProxyStub.Create<IRecipeService>(h =>
            h["ListByServerAsync"] = _ => Task.FromResult<IReadOnlyList<Recipe>>([])));
        Services.AddSingleton(deploymentService ?? ProxyStub.Create<IDeploymentService>(h =>
            h["ListByInstanceAsync"] = _ => Task.FromResult<IReadOnlyList<Deployment>>([])));
        Services.AddSingleton(ProxyStub.Create<ISwapService>());
        Services.AddSingleton(supervisorClient ?? ProxyStub.Create<ISupervisorClient>());
        Services.AddSingleton(ProxyStub.Create<IDialogService>());
        Services.AddSingleton(ProxyStub.Create<IOnboardingService>(h =>
            h["GetStatusAsync"] = _ => Task.FromResult(new OnboardingStatus
            {
                ShouldShow = false, HasServerAndInstance = true, HasModel = true, HasRecipe = true, HasDeployment = true,
            })));
        Services.AddSingleton(ProxyStub.Create<IBootReconciler>());
        Services.AddSingleton(ProxyStub.Create<IMetricsHistory>());
        Services.AddSingleton(widgetCatalog ??
            new MetricsWidgetCatalog([new ThroughputWidgetSource(), new KvCacheWidgetSource()]));
        // vLLM has EngineCapability.ActivationMap (see EngineCapabilities), so Overview also renders
        // <NeuronMap> for it -- that component needs its own control service registered here too.
        var httpFactory = httpClientFactory ?? ProxyStub.Create<IHttpClientFactory>();
        Services.AddSingleton(new VisualizerControlService(
            ProxyStub.Create<IVisualizerEndpointResolver>(),
            httpFactory,
            ProxyStub.Create<IConfigStore>(),
            NullLogger<VisualizerControlService>.Instance));
        Services.AddSingleton(httpFactory);
        JSInterop.Mode = JSRuntimeMode.Loose;

        var cut = Render<Overview>();
        cut.WaitForAssertion(() => Assert.DoesNotContain("Loading…", cut.Markup));
        return cut;
    }

    private static string SampleJson(SourceType engine) => JsonSerializer.Serialize(new MetricsSample
    {
        Ts = DateTime.UtcNow,
        SourceId = InstanceMetricsPollingService.SourceIdFor(1),
        KvPct = 55,
        GenTps = 12,
    });

    [Fact]
    public async Task Vllm_WhenASampleArrives_BothThroughputAndKvWidgetsRender()
    {
        var cut = RenderOverview(SourceType.Vllm);

        await cut.InvokeAsync(() => cut.Instance.OnSample(SampleJson(SourceType.Vllm)));

        Assert.Contains("id=\"ov2-throughput-spark\"", cut.Markup);
        Assert.Contains("id=\"ov2-kv-spark\"", cut.Markup);
        Assert.DoesNotContain("doesn't report KV cache usage", cut.Markup);
    }

    [Fact]
    public async Task Ollama_WhenASampleArrives_KvWidgetSaysUnavailable_ThroughputStillRenders()
    {
        // Ollama has no EngineCapability.KvCacheUsage entry (see EngineCapabilities) -- the page
        // must show the honest "not available" message instead of a blank/broken KV tile.
        var cut = RenderOverview(SourceType.Ollama);

        await cut.InvokeAsync(() => cut.Instance.OnSample(SampleJson(SourceType.Ollama)));

        Assert.Contains("id=\"ov2-throughput-spark\"", cut.Markup);
        Assert.Contains("doesn't report KV cache usage", cut.Markup);
        Assert.DoesNotContain("id=\"ov2-kv-spark\"", cut.Markup);
    }

    [Fact]
    public async Task Strata_WhenASampleArrives_KvWidgetSaysUnavailable_ThroughputStillRenders()
    {
        // S2.4: Strata's vllm:kv_cache_usage_perc is the running request's share of its own
        // context, not vLLM's shared-pool quantity the "KV cache" label names -- so the card
        // stays honest and unavailable rather than relabel a different measurement under the
        // old name. Flipping this waits for a tile that can name Strata's own quantity (S3.4).
        var cut = RenderOverview(SourceType.Strata);

        await cut.InvokeAsync(() => cut.Instance.OnSample(SampleJson(SourceType.Strata)));

        Assert.Contains("id=\"ov2-throughput-spark\"", cut.Markup);
        Assert.Contains("doesn't report KV cache usage", cut.Markup);
        Assert.DoesNotContain("id=\"ov2-kv-spark\"", cut.Markup);
    }

    /// <summary>Regression (2026-12-04): adding a third widget (StrataContextUsageWidgetSource)
    /// broke BOTH Throughput's and the new widget's full charts, because the compact stat row
    /// only ever rendered two hardcoded widgets by Key. A widget that's available for this
    /// engine but missing its compact sparkline canvas means chart_create fails for it on every
    /// poll, so EnsureChartsAsync's _chartKey never latches, so its chart_dispose_all() keeps
    /// re-running and wipes every other chart (full/expanded included) too. This pins the
    /// general rule: every widget the catalog says is available for an engine must get a compact
    /// canvas in the markup -- not just "throughput" and "kv-cache" -- for any catalog, present
    /// or future.</summary>
    [Fact]
    public async Task Strata_EveryAvailableWidget_GetsItsOwnCompactSparklineCanvas()
    {
        var catalog = new MetricsWidgetCatalog(
            [new ThroughputWidgetSource(), new KvCacheWidgetSource(), new StrataContextUsageWidgetSource()]);
        var cut = RenderOverview(SourceType.Strata, widgetCatalog: catalog);

        await cut.InvokeAsync(() => cut.Instance.OnSample(SampleJson(SourceType.Strata)));

        foreach (var w in catalog.Widgets.Where(w => w.IsAvailable(SourceType.Strata)))
            Assert.Contains($"id=\"{w.SparkCanvasId}\"", cut.Markup);
    }

    [Fact]
    public void Strata_HasNoActivationMap_ButGetsAReasonBearingCalloutInstead()
    {
        // S1.3: Strata can't be fed into the vLLM-only activation map (a different plugin,
        // a different quantity), but the page must never render a blank/empty section where
        // llama.cpp's absence is silent and correct. S5.1: with no Host configured on this
        // test instance, the real probe (StrataExpertMap) answers NotReachable honestly --
        // a different, equally real reason, not the old static placeholder text.
        var cut = RenderOverview(SourceType.Strata);

        Assert.DoesNotContain("nm-canvas", cut.Markup);
        cut.WaitForAssertion(() => Assert.Contains("no host configured yet", cut.Markup));
    }

    /// <summary>S4: Strata is hosted now, the same as vLLM/llama.cpp -- there is no more
    /// "attached, inert buttons" state to show for it.</summary>
    [Fact]
    public void Strata_DeployStopRestartSwap_AreNotDisabled_NoAttachedReasonShown()
    {
        var cut = RenderOverview(SourceType.Strata);

        Assert.DoesNotContain("is served by its own", cut.Markup);
    }

    [Fact]
    public void Vllm_DeployStopRestartSwap_AreNotDisabled_NoAttachedReasonShown()
    {
        var cut = RenderOverview(SourceType.Vllm);

        Assert.DoesNotContain("is served by its own", cut.Markup);
    }

    private static Deployment ActiveDeployment() => new()
    {
        Id = 1, InstanceId = 1, Status = "active", ModelName = "m", RecipeName = "r", StartedAt = DateTime.UtcNow,
    };

    /// <summary>Only an engine that reports LiveState (today: Strata) shows this chip -- it's
    /// additive to the existing "N running" chip, not a replacement, and only ever appears
    /// once a deployment is actually active (see RenderOverview's otherwise-null Deployments
    /// stub in every other test above).</summary>
    [Fact]
    public async Task Strata_SampleWithLiveState_ShowsALiveStateChip()
    {
        var deploymentService = ProxyStub.Create<IDeploymentService>(h =>
        {
            h["GetActiveAsync"] = _ => Task.FromResult<Deployment?>(ActiveDeployment());
            h["ListByInstanceAsync"] = _ => Task.FromResult<IReadOnlyList<Deployment>>([]);
        });
        var cut = RenderOverview(SourceType.Strata, deploymentService: deploymentService);

        await cut.InvokeAsync(() => cut.Instance.OnSample(JsonSerializer.Serialize(new MetricsSample
        {
            Ts = DateTime.UtcNow,
            SourceId = InstanceMetricsPollingService.SourceIdFor(1),
            LiveState = "generating",
        })));

        Assert.Contains("Generating", cut.Markup);
    }

    [Fact]
    public async Task Vllm_SampleWithNoLiveState_ShowsNoLiveStateChip()
    {
        var deploymentService = ProxyStub.Create<IDeploymentService>(h =>
        {
            h["GetActiveAsync"] = _ => Task.FromResult<Deployment?>(ActiveDeployment());
            h["ListByInstanceAsync"] = _ => Task.FromResult<IReadOnlyList<Deployment>>([]);
        });
        var cut = RenderOverview(SourceType.Vllm, deploymentService: deploymentService);

        await cut.InvokeAsync(() => cut.Instance.OnSample(SampleJson(SourceType.Vllm)));

        Assert.DoesNotContain("Generating", cut.Markup);
        Assert.DoesNotContain("Idle", cut.Markup);
    }

    private static Server[] TwoServers() => [new Server { Id = 1, Label = "s" }, new Server { Id = 2, Label = "other-server" }];

    private static Instance OtherInstance(string? adminUrl = "http://other-admin") =>
        new() { Id = 2, ServerId = 2, Label = "o", ProxySlug = "o", Engine = SourceType.Strata.ToStorage(), AdminUrl = adminUrl, Port = 8086 };

    private IInstanceService TwoServerInstances() => ProxyStub.Create<IInstanceService>(h =>
        h["ListByServerAsync"] = args => (int)args[0]! == 1
            ? Task.FromResult<IReadOnlyList<Instance>>([MakeInstance(SourceType.Vllm)])
            : Task.FromResult<IReadOnlyList<Instance>>([OtherInstance()]));

    /// <summary>The banner's whole reason to exist (doc discussion): a model loaded on a
    /// DIFFERENT server than the one selected must still show up here, so switching the
    /// dropdown can never silently hide a live engine elsewhere.</summary>
    [Fact]
    public async Task OtherServer_ActuallyServing_ShowsItsModelInTheBanner()
    {
        var supervisorClient = ProxyStub.Create<ISupervisorClient>(h =>
            h["GetStatusAsync"] = _ => Task.FromResult(new SupervisorStatus
            {
                State = "ready", Child = new SupervisorChildInfo { Argv = ["strata", "launch"] },
            }));
        var deploymentService = ProxyStub.Create<IDeploymentService>(h =>
        {
            h["ListByInstanceAsync"] = _ => Task.FromResult<IReadOnlyList<Deployment>>([]);
            h["GetActiveAsync"] = args => (int)args[0]! == 2
                ? Task.FromResult<Deployment?>(new Deployment { Id = 5, InstanceId = 2, Status = "active", ModelName = "other-model", RecipeName = "r", StartedAt = DateTime.UtcNow })
                : Task.FromResult<Deployment?>(null);
        });

        var cut = RenderOverview(SourceType.Vllm,
            serverService: ProxyStub.Create<IServerService>(h => h["ListAsync"] = _ => Task.FromResult<IReadOnlyList<Server>>(TwoServers())),
            instanceService: TwoServerInstances(), supervisorClient: supervisorClient, deploymentService: deploymentService);

        cut.WaitForAssertion(() => Assert.Contains("other-model", cut.Markup));
        Assert.Contains("Also active elsewhere", cut.Markup);
    }

    /// <summary>Live status only, never the DB's own "active deployment" bookkeeping (doc
    /// discussion): a server that doesn't answer is shown as unreachable rather than silently
    /// omitted or guessed from the DB -- showing nothing would be confidently wrong, not neutral.</summary>
    [Fact]
    public async Task OtherServer_Unreachable_ShowsUnreachable_NotTheDbsStaleIdea()
    {
        var supervisorClient = ProxyStub.Create<ISupervisorClient>(h =>
            h["GetStatusAsync"] = _ => throw new HttpRequestException("connection refused"));
        var deploymentService = ProxyStub.Create<IDeploymentService>(h =>
        {
            h["ListByInstanceAsync"] = _ => Task.FromResult<IReadOnlyList<Deployment>>([]);
            // The DB still thinks the other server is serving something -- must NOT leak through.
            h["GetActiveAsync"] = args => (int)args[0]! == 2
                ? Task.FromResult<Deployment?>(new Deployment { Id = 5, InstanceId = 2, Status = "active", ModelName = "stale-model", RecipeName = "r", StartedAt = DateTime.UtcNow })
                : Task.FromResult<Deployment?>(null);
        });

        var cut = RenderOverview(SourceType.Vllm,
            serverService: ProxyStub.Create<IServerService>(h => h["ListAsync"] = _ => Task.FromResult<IReadOnlyList<Server>>(TwoServers())),
            instanceService: TwoServerInstances(), supervisorClient: supervisorClient, deploymentService: deploymentService);

        cut.WaitForAssertion(() => Assert.Contains("unreachable", cut.Markup));
        Assert.DoesNotContain("stale-model", cut.Markup);
    }

    /// <summary>The common case -- nothing else running -- must stay clutter-free: no banner
    /// at all, not an empty one.</summary>
    [Fact]
    public async Task OtherServer_ReachableButIdle_NoBannerAtAll()
    {
        var supervisorClient = ProxyStub.Create<ISupervisorClient>(h =>
            h["GetStatusAsync"] = _ => Task.FromResult(new SupervisorStatus { State = "idle", Child = null }));

        var cut = RenderOverview(SourceType.Vllm,
            serverService: ProxyStub.Create<IServerService>(h => h["ListAsync"] = _ => Task.FromResult<IReadOnlyList<Server>>(TwoServers())),
            instanceService: TwoServerInstances(), supervisorClient: supervisorClient);

        // Give the fire-and-forget other-engines check a chance to complete before asserting absence.
        await Task.Delay(50);
        cut.Render();
        Assert.DoesNotContain("Also active elsewhere", cut.Markup);
    }
}
