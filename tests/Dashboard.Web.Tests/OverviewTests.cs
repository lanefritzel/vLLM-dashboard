using System.Text.Json;
using Bunit;
using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;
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

    private IRenderedComponent<Overview> RenderOverview(SourceType engine, Instance? instanceOverride = null, IHttpClientFactory? httpClientFactory = null)
    {
        Services.AddSingleton(ProxyStub.Create<IServerService>(h =>
            h["ListAsync"] = _ => Task.FromResult<IReadOnlyList<Server>>([new Server { Id = 1, Label = "s" }])));
        Services.AddSingleton(ProxyStub.Create<IInstanceService>(h =>
            h["ListByServerAsync"] = _ => Task.FromResult<IReadOnlyList<Instance>>([instanceOverride ?? MakeInstance(engine)])));
        Services.AddSingleton(ProxyStub.Create<IModelService>(h =>
            h["ListByServerAsync"] = _ => Task.FromResult<IReadOnlyList<Model>>([])));
        Services.AddSingleton(ProxyStub.Create<IRecipeService>(h =>
            h["ListByServerAsync"] = _ => Task.FromResult<IReadOnlyList<Recipe>>([])));
        Services.AddSingleton(ProxyStub.Create<IDeploymentService>(h =>
            h["ListByInstanceAsync"] = _ => Task.FromResult<IReadOnlyList<Deployment>>([])));
        Services.AddSingleton(ProxyStub.Create<ISwapService>());
        Services.AddSingleton(ProxyStub.Create<ISupervisorClient>());
        Services.AddSingleton(ProxyStub.Create<IDialogService>());
        Services.AddSingleton(ProxyStub.Create<IOnboardingService>(h =>
            h["GetStatusAsync"] = _ => Task.FromResult(new OnboardingStatus
            {
                ShouldShow = false, HasServerAndInstance = true, HasModel = true, HasRecipe = true, HasDeployment = true,
            })));
        Services.AddSingleton(ProxyStub.Create<IBootReconciler>());
        Services.AddSingleton(ProxyStub.Create<IMetricsHistory>());
        Services.AddSingleton<IMetricsWidgetCatalog>(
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

    /// <summary>S3.2: deploy/stop/restart/swap are inert for an attached instance, and the
    /// page says why rather than hiding them -- a disabled button with no visible reason
    /// would look the same as a broken one.</summary>
    [Fact]
    public void Strata_DeployStopRestartSwap_AreDisabledWithANamedReason_NotHidden()
    {
        var cut = RenderOverview(SourceType.Strata);

        Assert.Contains("This instance is served by its own Strata.", cut.Markup);
        foreach (var label in new[] { "Swap", "Stop", "Restart", "Deploy" })
        {
            var button = cut.FindAll("button").First(b => b.TextContent.Trim() == label);
            Assert.True(button.HasAttribute("disabled"));
            Assert.Equal("This instance is served by its own Strata.", button.GetAttribute("title"));
        }
    }

    [Fact]
    public void Vllm_DeployStopRestartSwap_AreNotDisabled_NoAttachedReasonShown()
    {
        var cut = RenderOverview(SourceType.Vllm);

        Assert.DoesNotContain("is served by its own", cut.Markup);
    }

    private sealed class FixtureHandler : System.Net.Http.HttpMessageHandler
    {
        // The live_state label names/shape match the real S0 capture (tests/fixtures/strata/
        // metrics_prometheus.txt); trimmed here since only this one gauge matters to the test.
        private const string Body = """
            strata:live_state{model_name="m",state="unloaded"} 0
            strata:live_state{model_name="m",state="idle"} 1
            strata:live_state{model_name="m",state="reading"} 0
            strata:live_state{model_name="m",state="generating"} 0
            """;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new StringContent(Body) });
    }

    private sealed class HttpFactory(System.Net.Http.HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>S3.3: the live-state pill reflects a real read from the Strata-only poll,
    /// not a hard-coded "attached" label -- this exercises the actual polling wiring, not
    /// just the parser in isolation (StrataLiveStateTests covers that).</summary>
    [Fact]
    public void Strata_WithAReachableInstance_ShowsItsRealLiveState_NotJustAttached()
    {
        var cut = RenderOverview(SourceType.Strata,
            instanceOverride: MakeInstance(SourceType.Strata, host: "strata.invalid"),
            httpClientFactory: new HttpFactory(new FixtureHandler()));

        cut.WaitForAssertion(() => Assert.Contains("Idle", cut.Markup), TimeSpan.FromSeconds(5));
    }
}
