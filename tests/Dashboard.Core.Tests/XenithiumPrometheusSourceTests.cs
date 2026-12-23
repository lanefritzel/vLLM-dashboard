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
}
