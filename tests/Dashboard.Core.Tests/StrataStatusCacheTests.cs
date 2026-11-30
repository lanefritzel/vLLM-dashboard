using System.Net;
using Dashboard.Core.Models;
using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>S2.8: VRAM total, loaded models and slot count come from the real /v1/status and
/// /props captures, never from machine.hardware_static.gpu_vram_total_mib -- asserted against
/// fixtures so this mapping is tested without touching a live instance.</summary>
public class StrataStatusCacheTests
{
    private sealed class FixtureHandler : HttpMessageHandler
    {
        public int StatusRequests;
        public int PropsRequests;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            string body;
            if (path.EndsWith("/v1/status", StringComparison.Ordinal))
            {
                StatusRequests++;
                body = StrataFixtures.Read("v1_status.json");
            }
            else if (path.EndsWith("/props", StringComparison.Ordinal))
            {
                PropsRequests++;
                body = StrataFixtures.Read("props.json");
            }
            else
            {
                body = StrataFixtures.Read("metrics_prometheus.txt");
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) });
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    [Fact]
    public async Task ScrapeAsync_FillsVramLoadedModelsAndSlotCount_FromStatusAndProps()
    {
        var source = new StrataPrometheusSource("http://h:9999", new Factory(new FixtureHandler()));

        var snapshot = await source.ScrapeAsync();

        Assert.True(snapshot.Up);
        // props.json total_slots: 1 -- the evidence S0.3 cites for the model-swap gate question.
        Assert.Equal(1, snapshot.CatalogCount);
        // v1_status.json: "loaded": true, "model": "qwen3.8-flash-next-iq3_xxs".
        Assert.Equal(["qwen3.8-flash-next-iq3_xxs"], snapshot.LoadedModels);
        // v1_status.json machine.gpu.total_mib: 32656.0, converted to bytes -- never read from
        // machine.hardware_static.gpu_vram_total_mib, which is a config declaration (and reads
        // null in the real metrics_json.json capture), not this live measurement.
        Assert.Equal(32656L * 1024 * 1024, snapshot.TotalVramBytes);
    }

    [Fact]
    public async Task ScrapeAsync_CachesStatusAndProps_SoASecondScrapeDoesNotRefetchThem()
    {
        var handler = new FixtureHandler();
        var source = new StrataPrometheusSource("http://h:9999", new Factory(handler));

        await source.ScrapeAsync();
        await source.ScrapeAsync();

        // Two metrics scrapes, but /v1/status and /props are each fetched once -- the
        // StrataStatusCache lifetime (30s) is far longer than this test, by design (S2.8:
        // these endpoints change on the scale of minutes, not seconds).
        Assert.Equal(1, handler.StatusRequests);
        Assert.Equal(1, handler.PropsRequests);
    }
}
