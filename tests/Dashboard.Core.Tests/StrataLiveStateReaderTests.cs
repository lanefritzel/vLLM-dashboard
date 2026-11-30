using System.Net;
using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>S3.3: StrataLiveStateReader is its own GET, separate from StrataPrometheusSource's
/// normal scrape -- asserted against a stub handler the same way MetricsSourceFactoryTests
/// and StrataStatusCacheTests already do, never against a live instance.</summary>
public class StrataLiveStateReaderTests
{
    private sealed class FixtureHandler : HttpMessageHandler
    {
        public HttpRequestMessage? LastRequest;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastRequest = request;
            var body = StrataFixtures.Read("metrics_prometheus.txt");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Fact]
    public async Task ReadAsync_SendsTheProseHeader_AndParsesTheLiveState()
    {
        var handler = new FixtureHandler();
        var reader = new StrataLiveStateReader("http://h:9999", new Factory(handler));

        var state = await reader.ReadAsync();

        Assert.Equal("idle", state);
        Assert.Equal("text/plain; version=0.0.4", handler.LastRequest!.Headers.Accept.ToString());
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("connection refused");
    }

    [Fact]
    public async Task ReadAsync_ReturnsNull_WhenTheInstanceIsUnreachable()
    {
        var reader = new StrataLiveStateReader("http://h:9999", new Factory(new ThrowingHandler()));
        Assert.Null(await reader.ReadAsync());
    }
}
