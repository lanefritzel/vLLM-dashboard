using System.Linq;
using System.Net;
using Bunit;
using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;
using Dashboard.Infrastructure.Persistence.V2;
using Dashboard.Infrastructure.Visualizer;
using Dashboard.Web.Components.Overview;
using Microsoft.Extensions.DependencyInjection;

namespace Dashboard.Web.Tests;

/// <summary>S5.1: the component the Overview page renders for Strata's expert-heat probe,
/// one state at a time -- each wording traced to the probe's own ExpertHeatState, never a
/// static placeholder.</summary>
public class StrataExpertMapTests : BunitContext
{
    private sealed class FixedHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    private sealed class HttpFactory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private IRenderedComponent<StrataExpertMap> Render(HttpStatusCode status, string body)
    {
        Services.AddSingleton<IHttpClientFactory>(new HttpFactory(new FixedHandler(status, body)));
        var instance = new Instance { Id = 1, ServerId = 1, Label = "i", ProxySlug = "i", Engine = "strata", Host = "h", Port = 9999 };
        return Render<StrataExpertMap>(p => p.Add(c => c.Instance, instance));
    }

    private sealed class PathRoutedHandler(string expertHeatBody, string metricsBody) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.RequestUri!.AbsolutePath.EndsWith("/metrics", StringComparison.Ordinal) ? metricsBody : expertHeatBody;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private IRenderedComponent<StrataExpertMap> RenderWithTrafficStrip(string expertHeatBody, string metricsBody)
    {
        Services.AddSingleton<IHttpClientFactory>(new HttpFactory(new PathRoutedHandler(expertHeatBody, metricsBody)));
        var instance = new Instance { Id = 1, ServerId = 1, Label = "i", ProxySlug = "i", Engine = "strata", Host = "h", Port = 9999 };
        return Render<StrataExpertMap>(p => p.Add(c => c.Instance, instance));
    }

    [Fact]
    public void NotConfigured_ShowsTheEnginesOwnSentence()
    {
        var cut = Render(HttpStatusCode.NotFound,
            """{"error":{"message":"this model does not save its expert profile (expert_profile_save in its config)"}}""");
        cut.WaitForAssertion(() => Assert.Contains("expert_profile_save", cut.Markup));
    }

    [Fact]
    public void NotSavedYet_NamesTheSaveInterval()
    {
        var cut = Render(HttpStatusCode.OK, """{"configured":true,"every_min":10,"saved_at":null}""");
        cut.WaitForAssertion(() => Assert.Contains("every 10 minutes", cut.Markup));
    }

    [Fact]
    public void TooLarge_NamesTheEndpointsCaps()
    {
        var cut = Render(HttpStatusCode.OK,
            """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","error":"the saved profile is too large to show"}""");
        cut.WaitForAssertion(() => Assert.Contains("too large", cut.Markup));
        Assert.Contains("512 layers", cut.Markup);
    }

    [Fact]
    public void Available_RendersTheTile_NamingWhenItWasSaved_NeverPerTokenOrPerRequest()
    {
        // S5.4-S5.6: once a profile is Available the tile itself renders (canvas + caption),
        // not the S5.1 placeholder callout -- and the caption must never claim this is a
        // per-token or per-request view (S5.8's wording rule, checked here too).
        var cut = Render(HttpStatusCode.OK,
            """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","layers":2,"experts":2,"ranked":4,"rank":[0,1,2,3]}""");
        cut.WaitForAssertion(() => Assert.Contains("2026-11-30T00:00:00Z", cut.Markup));
        Assert.Contains("Not this token, not this request", cut.Markup);
        Assert.DoesNotContain("ui-callout", cut.Markup);
    }

    [Fact]
    public void Available_ShowsTheLiveTrafficStrip_FromARealReadNotTheExpertHeatBody()
    {
        const string expertHeat = """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","layers":1,"experts":2,"ranked":2,"rank":[0,1]}""";
        const string metrics = """
            {"requests":[{"hit_rate":null,"pcie_share":null,"ram_blobs":0,"file_blobs":0,"file_mb":0}],
             "totals":{"requests":18,"prompt_tokens":250165,"output_tokens":7195},
             "conversation_cache":{"enabled":false,"budget_mib":0,"slots":4,"parked":0,"bytes":0}}
            """;
        var cut = RenderWithTrafficStrip(expertHeat, metrics);

        cut.WaitForAssertion(() => Assert.Contains("requests: 18", cut.Markup));
        Assert.Contains("conversation cache: disabled", cut.Markup);
        Assert.DoesNotContain("waiting for a reading", cut.Markup);
    }

    [Fact]
    public void Available_With512Experts_ShowsTheFourWindowSlices()
    {
        var rank = string.Join(",", Enumerable.Range(0, 48 * 512));
        var cut = Render(HttpStatusCode.OK,
            $$"""{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","layers":48,"experts":512,"ranked":24576,"rank":[{{rank}}]}""");

        cut.WaitForAssertion(() => Assert.Contains("0-127", cut.Markup));
        Assert.Contains("128-255", cut.Markup);
        Assert.Contains("256-383", cut.Markup);
        Assert.Contains("384-511", cut.Markup);
        Assert.Contains("All", cut.Markup);
    }

    [Fact]
    public void Available_With128OrFewerExperts_ShowsNoWindowPicker()
    {
        var cut = Render(HttpStatusCode.OK,
            """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","layers":1,"experts":2,"ranked":2,"rank":[0,1]}""");
        cut.WaitForAssertion(() => Assert.Contains("2026-11-30T00:00:00Z", cut.Markup));
        Assert.DoesNotContain("0-127", cut.Markup);
    }

    [Fact]
    public void NeverSaysUnavailable_ForAConfigAbsence()
    {
        // S5.1's core wording rule: the endpoint answered, so this is not a connection
        // failure -- "unavailable" is reserved for an actual unreachable instance.
        var cut = Render(HttpStatusCode.NotFound, """{"error":{"message":"this model does not save its expert profile"}}""");
        cut.WaitForAssertion(() => Assert.Contains("does not save", cut.Markup));
        Assert.DoesNotContain("unavailable", cut.Markup, StringComparison.OrdinalIgnoreCase);
    }
}
