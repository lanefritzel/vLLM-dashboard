using System.Net;
using Dashboard.Infrastructure.Visualizer;

namespace Dashboard.Core.Tests;

/// <summary>S5.7: reads the live traffic strip from Strata's native JSON dialect, asserted
/// against the real S0 capture (metrics_json.json) -- never against a copy of the parser's
/// own output.</summary>
public class StrataTrafficStripReaderTests
{
    private sealed class FixtureHandler : HttpMessageHandler
    {
        public string? LastAccept;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            LastAccept = request.Headers.Accept.ToString();
            var body = StrataFixtures.Read("metrics_json.json");
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Fact]
    public async Task ReadAsync_SendsNoAcceptHeader_SoStrataAnswersItsNativeJsonDialect()
    {
        var handler = new FixtureHandler();
        await new StrataTrafficStripReader("http://h:9999", new Factory(handler)).ReadAsync();
        Assert.Empty(handler.LastAccept!);
    }

    [Fact]
    public async Task ReadAsync_ReadsTheLatestRequestsPerRequestFields()
    {
        var reader = new StrataTrafficStripReader("http://h:9999", new Factory(new FixtureHandler()));
        var strip = await reader.ReadAsync();

        Assert.NotNull(strip);
        // requests[0] in the real capture: hit_rate and pcie_share are null (feature not
        // exercised live), ram_blobs/file_blobs/file_mb are 0 -- an honest idle reading,
        // not a parse failure.
        Assert.Null(strip!.HitRate);
        Assert.Null(strip.PcieShare);
        Assert.Equal(0, strip.RamBlobs);
        Assert.Equal(0, strip.FileBlobs);
        Assert.Equal(0.0, strip.FileMb);
    }

    [Fact]
    public async Task ReadAsync_ReadsTotals()
    {
        var reader = new StrataTrafficStripReader("http://h:9999", new Factory(new FixtureHandler()));
        var strip = await reader.ReadAsync();

        Assert.Equal(18, strip!.TotalRequests);
        Assert.Equal(250165, strip.TotalPromptTokens);
        Assert.Equal(7195, strip.TotalOutputTokens);
    }

    [Fact]
    public async Task ReadAsync_ReadsConversationCacheResidency_HonestlyDisabled()
    {
        var reader = new StrataTrafficStripReader("http://h:9999", new Factory(new FixtureHandler()));
        var strip = await reader.ReadAsync();

        Assert.False(strip!.CacheEnabled);
        Assert.Equal(0, strip.CacheBudgetMib);
        Assert.Equal(4, strip.CacheSlots);
        Assert.Equal(0, strip.CacheParked);
        Assert.Equal(0, strip.CacheBytes);
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            throw new HttpRequestException("connection refused");
    }

    [Fact]
    public async Task ReadAsync_ReturnsNull_WhenUnreachable()
    {
        var reader = new StrataTrafficStripReader("http://h:9999", new Factory(new ThrowingHandler()));
        Assert.Null(await reader.ReadAsync());
    }
}
