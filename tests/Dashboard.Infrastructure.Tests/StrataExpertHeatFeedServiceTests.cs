using System.Collections.Concurrent;
using Dashboard.Infrastructure.Visualizer;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace Dashboard.Infrastructure.Tests;

/// <summary>S5.2: the expert-heat poller against a stand-in Strata, mutable mid-test --
/// no GPU, no database, no real engine. Mirrors VisualizerFeedServiceTests' shape for the
/// vLLM stream, but this is a poll loop, not an open connection.</summary>
public sealed class StrataExpertHeatFeedServiceTests : IAsyncLifetime
{
    private WebApplication _app = null!;
    private TestServer _server = null!;
    private volatile string _responseBody = """{"error":{"message":"this model does not save its expert profile (expert_profile_save in its config)"}}""";
    private volatile int _statusCode = 404;
    private int _requestCount;

    public async Task InitializeAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        _app = builder.Build();
        _app.MapGet("/api/expert-heat", async (HttpContext ctx) =>
        {
            Interlocked.Increment(ref _requestCount);
            ctx.Response.StatusCode = _statusCode;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(_responseBody);
        });
        await _app.StartAsync();
        _server = _app.GetTestServer();
    }

    public async Task DisposeAsync() => await _app.DisposeAsync();

    private void SetNotConfigured() { _statusCode = 404; _responseBody = """{"error":{"message":"this model does not save its expert profile (expert_profile_save in its config)"}}"""; }
    private void SetAvailable(string savedAt, int layers = 1, int experts = 2) =>
        (_statusCode, _responseBody) = (200,
            $$"""{"configured":true,"every_min":10,"saved_at":"{{savedAt}}","layers":{{layers}},"experts":{{experts}},"ranked":{{layers * experts}},"rank":[0,1]}""");

    private sealed class Sink : IExpertHeatSink
    {
        public readonly ConcurrentQueue<string> Snapshots = new();
        public readonly ConcurrentQueue<VisualizerStatus> Statuses = new();
        public Task SendSnapshotAsync(string sourceId, string json, CancellationToken ct) { Snapshots.Enqueue(json); return Task.CompletedTask; }
        public Task SendStatusAsync(string sourceId, VisualizerStatus status, CancellationToken ct) { Statuses.Enqueue(status); return Task.CompletedTask; }
    }

    private sealed class Resolver : IExpertHeatEndpointResolver
    {
        public string? BaseUrl { get; set; }
        public Task<string?> ResolveBaseUrlAsync(string sourceId, CancellationToken ct) => Task.FromResult(BaseUrl);
    }

    private sealed class Factory(TestServer server) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => server.CreateClient();
    }

    private (StrataExpertHeatFeedService Feed, Sink Sink, Resolver Resolver) Make()
    {
        var sink = new Sink();
        var resolver = new Resolver { BaseUrl = "http://strata.test" };
        var feed = new StrataExpertHeatFeedService(
            resolver, sink, new Factory(_server),
            Options.Create(new ExpertHeatOptions { PollIntervalSeconds = 1 }),
            NullLogger<StrataExpertHeatFeedService>.Instance);
        return (feed, sink, resolver);
    }

    private static async Task WaitUntil(Func<bool> cond, int ms = 8000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            if (cond()) return;
            await Task.Delay(20);
        }
        Assert.True(cond(), "condition not met in time");
    }

    [Fact]
    public async Task Available_SendsOneFrame_AndMarksTheFeedLive()
    {
        SetAvailable("2026-11-30T00:00:00Z");
        var (feed, sink, _) = Make();
        await using var _d = feed;
        feed.Join("c1", "7");

        await WaitUntil(() => sink.Snapshots.Count >= 1);
        Assert.Contains(sink.Statuses, s => s.State == "live");
    }

    [Fact]
    public async Task UnchangedSavedAt_NeverSendsASecondFrame()
    {
        SetAvailable("2026-11-30T00:00:00Z");
        var (feed, sink, _) = Make();
        await using var _d = feed;
        feed.Join("c1", "7");
        await WaitUntil(() => sink.Snapshots.Count >= 1);

        // Three more poll ticks at the same saved_at -- a frame rebuilt on every poll for
        // unchanged data is exactly the "lies about freshness" failure mode S5.2 forbids.
        await Task.Delay(3500);
        Assert.Single(sink.Snapshots);
    }

    [Fact]
    public async Task SavedAtChanges_SendsASecondFrame()
    {
        SetAvailable("2026-11-30T00:00:00Z");
        var (feed, sink, _) = Make();
        await using var _d = feed;
        feed.Join("c1", "7");
        await WaitUntil(() => sink.Snapshots.Count >= 1);

        SetAvailable("2026-11-30T00:10:00Z");
        await WaitUntil(() => sink.Snapshots.Count >= 2);
    }

    [Fact]
    public async Task NotConfigured_NeverSendsAFrame_AndStatusIsIdleNotUnavailable()
    {
        SetNotConfigured();
        var (feed, sink, _) = Make();
        await using var _d = feed;
        feed.Join("c1", "7");

        await WaitUntil(() => sink.Statuses.Any(s => s.State == "idle"));
        Assert.Empty(sink.Snapshots);
        // A real, reachable answer -- never "unavailable", which S5.1/S5.2 reserve for an
        // actual connection failure.
        Assert.DoesNotContain(sink.Statuses, s => s.State == "unavailable");
    }

    [Fact]
    public async Task NoHostConfigured_MarksTheFeedUnavailable()
    {
        var (feed, sink, resolver) = Make();
        resolver.BaseUrl = null;
        await using var _d = feed;
        feed.Join("c1", "7");

        await WaitUntil(() => sink.Statuses.Any(s => s.State == "unavailable"));
        Assert.Empty(sink.Snapshots);
    }

    [Fact]
    public async Task LastViewerLeaving_StopsPolling()
    {
        SetAvailable("2026-11-30T00:00:00Z");
        var (feed, sink, _) = Make();
        await using var _d = feed;
        feed.Join("c1", "7");
        await WaitUntil(() => sink.Snapshots.Count >= 1);

        feed.Leave("c1", "7");
        var countAtLeave = Volatile.Read(ref _requestCount);
        await Task.Delay(2500);
        // Allow one in-flight poll to land, but no steady stream of new requests after that.
        Assert.True(Volatile.Read(ref _requestCount) <= countAtLeave + 1);
    }
}
