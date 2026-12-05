using System.Net;
using Dashboard.Core.Models;
using Dashboard.Infrastructure.Visualizer;

namespace Dashboard.Core.Tests;

/// <summary>S5.1: the probe classifies /api/expert-heat into five states, worded so
/// "not configured" never reads as a connection failure -- the endpoint answered.</summary>
public class StrataExpertHeatProbeTests
{
    private sealed class FixedHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _body;

        public FixedHandler(HttpStatusCode status, string body)
        {
            _status = status;
            _body = body;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(_status) { Content = new StringContent(_body) });
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("connection refused");
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private static StrataExpertHeatProbe Probe(HttpMessageHandler handler) =>
        new("http://h:9999", new Factory(handler));

    [Fact]
    public async Task NotFound_MapsToNotConfigured_WithTheEnginesOwnSentence()
    {
        // The real captured S0 fixture: tests/fixtures/strata/api_expert-heat.json.
        var body = StrataFixtures.Read("api_expert-heat.json");
        var result = await Probe(new FixedHandler(HttpStatusCode.NotFound, body)).ProbeAsync();

        Assert.Equal(ExpertHeatState.NotConfigured, result.State);
        Assert.Contains("expert_profile_save", result.Detail);
    }

    [Fact]
    public async Task Configured_SavedAtNull_MapsToNotSavedYet()
    {
        var result = await Probe(new FixedHandler(HttpStatusCode.OK,
            """{"configured":true,"every_min":7,"saved_at":null}""")).ProbeAsync();

        Assert.Equal(ExpertHeatState.NotSavedYet, result.State);
        Assert.Contains("7", result.Detail);
    }

    [Fact]
    public async Task Configured_WithErrorField_MapsToTooLarge()
    {
        var result = await Probe(new FixedHandler(HttpStatusCode.OK,
            """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","error":"the saved profile is too large to show"}"""))
            .ProbeAsync();

        Assert.Equal(ExpertHeatState.TooLarge, result.State);
        Assert.Contains("too large", result.Detail);
    }

    [Fact]
    public async Task Configured_WithSavedAtAndRank_MapsToAvailable()
    {
        var result = await Probe(new FixedHandler(HttpStatusCode.OK,
            """{"configured":true,"every_min":10,"saved_at":"2026-11-30T00:00:00Z","layers":2,"experts":2,"ranked":4,"rank":[0,1,2,3]}"""))
            .ProbeAsync();

        Assert.Equal(ExpertHeatState.Available, result.State);
        Assert.Contains("2026-11-30T00:00:00Z", result.Detail);
    }

    [Fact]
    public async Task UnreachableInstance_MapsToNotReachable()
    {
        var result = await Probe(new ThrowingHandler()).ProbeAsync();
        Assert.Equal(ExpertHeatState.NotReachable, result.State);
    }

    [Fact]
    public async Task AServerError_MapsToNotReachable_NotNotConfigured()
    {
        // A 500 is a real failure, not Strata's own "not configured" answer -- distinct
        // from 404, which the engine deliberately uses to name the config key.
        var result = await Probe(new FixedHandler(HttpStatusCode.InternalServerError, "oops")).ProbeAsync();
        Assert.Equal(ExpertHeatState.NotReachable, result.State);
    }
}
