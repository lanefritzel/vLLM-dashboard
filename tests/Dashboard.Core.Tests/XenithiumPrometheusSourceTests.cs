using System.Net;
using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>Xenithium Integration doc, section 12.4: /metrics scrapes exactly like vLLM's,
/// then merges in live tok/s from the SSE-fed cache -- the same "merge a separately-fetched
/// value onto an otherwise-normal snapshot" shape as StrataPrometheusSource's own status merge.</summary>
public class XenithiumPrometheusSourceTests
{
    private sealed class StaticHandler(string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    private const string VllmStyleBody = """vllm:num_requests_running{model_name="qwen4-35b-a3b"} 2""";

    [Fact]
    public async Task ScrapeAsync_MergesTheCachedLiveTokS_OntoTheNormalSnapshot()
    {
        var cache = new XenithiumLiveTickCache();
        cache.Set("instance-1", 182.23, DateTime.UtcNow);
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.True(snapshot.Up);
        Assert.Equal(182.23, snapshot.LiveTokensPerSec);
    }

    [Fact]
    public async Task ScrapeAsync_LeavesLiveTokSNull_WhenTheCacheHasNothingForThisSourceId()
    {
        var cache = new XenithiumLiveTickCache(); // never Set for "instance-1"
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.True(snapshot.Up);
        Assert.Null(snapshot.LiveTokensPerSec);
    }

    [Fact]
    public async Task ScrapeAsync_NeverMergesAnotherInstancesCachedValue()
    {
        var cache = new XenithiumLiveTickCache();
        cache.Set("instance-2", 999, DateTime.UtcNow); // a different instance's tick
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.Null(snapshot.LiveTokensPerSec);
    }

    [Fact]
    public async Task ScrapeAsync_MergesTheCachedDecodeStep_OntoTheNormalSnapshot()
    {
        var cache = new XenithiumLiveTickCache();
        cache.SetDecodeStep("instance-1", 11.375, 11.9375, 4.77, DateTime.UtcNow);
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.Equal(11.375, snapshot.DecodeStepP50Ms);
        Assert.Equal(11.9375, snapshot.DecodeStepP95Ms);
        Assert.Equal(4.77, snapshot.DecodeFloorMs);
    }

    [Fact]
    public async Task ScrapeAsync_LeavesDecodeStepNull_WhenTheCacheHasNothingForThisSourceId()
    {
        var cache = new XenithiumLiveTickCache(); // never SetDecodeStep for "instance-1"
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.Null(snapshot.DecodeStepP50Ms);
        Assert.Null(snapshot.DecodeStepP95Ms);
        Assert.Null(snapshot.DecodeFloorMs);
    }

    [Fact]
    public async Task ScrapeAsync_MergesTheCachedTokensPerStep_OntoTheNormalSnapshot()
    {
        var cache = new XenithiumLiveTickCache();
        cache.SetTokensPerStep("instance-1", 2.2439, DateTime.UtcNow);
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.Equal(2.2439, snapshot.TokensPerStep);
    }

    [Fact]
    public async Task ScrapeAsync_LeavesTokensPerStepNull_WhenTheCacheHasNothingForThisSourceId()
    {
        var cache = new XenithiumLiveTickCache(); // never SetTokensPerStep for "instance-1"
        var source = new XenithiumPrometheusSource("http://h:9999", "instance-1", new Factory(new StaticHandler(VllmStyleBody)), cache);

        var snapshot = await source.ScrapeAsync();

        Assert.Null(snapshot.TokensPerStep);
    }
}
