using System.Net;
using Dashboard.Core.Abstractions;
using Dashboard.Core.Models;
using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

/// <summary>P3: SourceType picks the metrics source; llama.cpp reads its single port
/// from InferenceUrl (metrics, health and inference share one port), vLLM from MetricsUrl.</summary>
public class MetricsSourceFactoryTests
{
    private sealed class RecordingHandler : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = new();
        public List<HttpRequestMessage> FullRequests { get; } = new();
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.RequestUri!);
            FullRequests.Add(request);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("") });
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    /// <summary>A cache that never has anything -- every test here cares about scrape
    /// routing/headers, not the SSE-fed live-tick merge (see XenithiumPrometheusSourceTests).</summary>
    private sealed class EmptyLiveTickCache : IXenithiumLiveTickCache
    {
        public void Set(string sourceId, double genTokensPerSecond, DateTime atUtc) { }
        public double? TryGet(string sourceId, DateTime nowUtc) => null;
        public void SetDecodeStep(string sourceId, double stepP50Ms, double stepP95Ms, double decodeFloorMs, DateTime atUtc) { }
        public (double P50Ms, double P95Ms, double FloorMs)? TryGetDecodeStep(string sourceId, DateTime nowUtc) => null;
        public void SetTokensPerStep(string sourceId, double tokensPerStep, DateTime atUtc) { }
        public double? TryGetTokensPerStep(string sourceId, DateTime nowUtc) => null;
        public void SetSlots(string sourceId, IReadOnlyList<XenithiumSlot> slots, DateTime atUtc) { }
        public IReadOnlyList<XenithiumSlot>? TryGetSlots(string sourceId, DateTime nowUtc) => null;
    }

    private static MetricsSourceFactory NewFactory(HttpMessageHandler handler) =>
        new(new Factory(handler), new EmptyLiveTickCache());

    [Fact]
    public void LlamaCpp_ResolvesToTheLlamaCppSource()
    {
        var source = NewFactory(new RecordingHandler())
            .Create(new SourceInfo { Type = SourceType.LlamaCpp, InferenceUrl = "http://h:8080" });
        Assert.IsType<LlamaCppMetricsSource>(source);
        Assert.Equal(SourceType.LlamaCpp, source.Type);
    }

    [Fact]
    public async Task LlamaCpp_ScrapesInferenceUrl_NotMetricsUrl()
    {
        var handler = new RecordingHandler();
        var source = NewFactory(handler).Create(new SourceInfo
        {
            Type = SourceType.LlamaCpp, InferenceUrl = "http://llama.invalid:8080", MetricsUrl = "http://wrong.invalid:1",
        });
        await source.ScrapeAsync();
        Assert.Equal("llama.invalid", handler.Requests.Single().Host);
        Assert.EndsWith("/metrics", handler.Requests.Single().AbsolutePath);
    }

    [Fact]
    public void Vllm_StillResolvesToThePrometheusSource()
    {
        var source = NewFactory(new RecordingHandler())
            .Create(new SourceInfo { Type = SourceType.Vllm, MetricsUrl = "http://h:9999" });
        Assert.IsType<VllmPrometheusSource>(source);
    }

    [Fact]
    public void SourceType_LlamaCpp_RoundTripsThroughStorage()
    {
        Assert.Equal("llamacpp", SourceType.LlamaCpp.ToStorage());
        Assert.Equal(SourceType.LlamaCpp, SourceTypeExtensions.FromStorage("llamacpp"));
    }

    /// <summary>S2.1: the factory's default arm would otherwise swallow Strata into the
    /// vLLM source -- this is the row that fails loudly if someone reorders the switch
    /// and the default arm starts matching Strata again.</summary>
    [Fact]
    public void Strata_ResolvesToTheStrataSource_NotTheVllmOne()
    {
        var source = NewFactory(new RecordingHandler())
            .Create(new SourceInfo { Type = SourceType.Strata, MetricsUrl = "http://h:9999" });
        Assert.IsType<StrataPrometheusSource>(source);
        Assert.Equal(SourceType.Strata, source.Type);
    }

    /// <summary>Xenithium Integration doc, section 12.4: same "fails loudly if the default arm
    /// starts matching" guard as the Strata row above.</summary>
    [Fact]
    public void Xenithium_ResolvesToTheXenithiumSource_NotTheVllmOne()
    {
        var source = NewFactory(new RecordingHandler())
            .Create(new SourceInfo { Type = SourceType.Xenithium, MetricsUrl = "http://h:9999" });
        Assert.IsType<XenithiumPrometheusSource>(source);
        Assert.Equal(SourceType.Xenithium, source.Type);
    }

    /// <summary>S2.1: the vLLM path is unchanged (no Accept header, its existing,
    /// pinned request) and the Strata path asks for the Prometheus dialect by header --
    /// the query form (?format=prometheus) was deliberately not chosen, since it would
    /// fight NormalizeMetricsUrl's blind "always append /metrics" behaviour.</summary>
    [Fact]
    public async Task Vllm_SendsNoAcceptHeader_StrataSendsThePrometheusDialectHeader()
    {
        var vllmHandler = new RecordingHandler();
        await NewFactory(vllmHandler)
            .Create(new SourceInfo { Type = SourceType.Vllm, MetricsUrl = "http://h:9999" })
            .ScrapeAsync();
        Assert.Empty(vllmHandler.FullRequests.Single().Headers.Accept);

        var strataHandler = new RecordingHandler();
        await NewFactory(strataHandler)
            .Create(new SourceInfo { Type = SourceType.Strata, MetricsUrl = "http://h:9999" })
            .ScrapeAsync();
        Assert.Equal("text/plain; version=0.0.4", strataHandler.FullRequests.Single().Headers.Accept.ToString());
    }
}
