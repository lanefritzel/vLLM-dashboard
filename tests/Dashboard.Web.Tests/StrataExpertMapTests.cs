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
    public void Available_NamesWhenItWasSaved_AndThatTheMapIsntBuiltYet()
    {
        var cut = Render(HttpStatusCode.OK,
            """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","layers":2,"experts":2,"ranked":4,"rank":[0,1,2,3]}""");
        cut.WaitForAssertion(() => Assert.Contains("2026-11-30T00:00:00Z", cut.Markup));
        Assert.Contains("isn't built yet", cut.Markup);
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
