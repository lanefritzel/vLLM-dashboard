using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Dashboard.Infrastructure.Visualizer;

/// <summary>S5.2 sink seam for the expert-heat feed. Reuses VisualizerStatus (connecting /
/// live / unavailable / idle) -- the state shape is the same; the quantity it describes is
/// not, so the sink interface and the hub are each their own (S5.8's chosen separation:
/// option 1, a structurally separate hub, not a shared group with a different event name).</summary>
public interface IExpertHeatSink
{
    Task SendSnapshotAsync(string sourceId, string json, CancellationToken ct);
    Task SendStatusAsync(string sourceId, VisualizerStatus status, CancellationToken ct);
}

/// <summary>
/// S5.8: its own hub, own connection, own group namespace and own event names -- never
/// VisualizerHub's. The two feeds share one instance id as their source id, and a join
/// replays the last snapshot (see JoinSource below, same as VisualizerHub's); sharing a
/// group between them would let a Strata expert-heat frame reach the vLLM activation-map
/// control (or the reverse) the moment both are joined for the same instance. A second hub
/// makes that impossible by construction, not by convention.
/// </summary>
public sealed class ExpertHeatHub : Hub
{
    public const string SnapshotEvent = "expertHeatSnapshot";
    public const string StatusEvent = "expertHeatStatus";

    private readonly StrataExpertHeatFeedService _feed;
    private readonly ILogger<ExpertHeatHub> _logger;

    public ExpertHeatHub(StrataExpertHeatFeedService feed, ILogger<ExpertHeatHub> logger)
    {
        _feed = feed;
        _logger = logger;
    }

    public static string GroupFor(string sourceId) => "expertheat_" + sourceId;

    public async Task JoinSource(string sourceId)
    {
        try
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, GroupFor(sourceId));
            _feed.Join(Context.ConnectionId, sourceId);
            var (status, last) = _feed.Peek(sourceId);
            await Clients.Caller.SendAsync(StatusEvent, status);
            if (last is not null)
                await Clients.Caller.SendAsync(SnapshotEvent, last);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Expert-heat join failed for source {SourceId}.", sourceId);
        }
    }

    public async Task LeaveSource(string sourceId)
    {
        _feed.Leave(Context.ConnectionId, sourceId);
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, GroupFor(sourceId));
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _feed.Disconnect(Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}

public sealed class SignalRExpertHeatSink : IExpertHeatSink
{
    private readonly IHubContext<ExpertHeatHub> _hub;

    public SignalRExpertHeatSink(IHubContext<ExpertHeatHub> hub) => _hub = hub;

    public Task SendSnapshotAsync(string sourceId, string json, CancellationToken ct) =>
        _hub.Clients.Group(ExpertHeatHub.GroupFor(sourceId)).SendAsync(ExpertHeatHub.SnapshotEvent, json, ct);

    public Task SendStatusAsync(string sourceId, VisualizerStatus status, CancellationToken ct) =>
        _hub.Clients.Group(ExpertHeatHub.GroupFor(sourceId)).SendAsync(ExpertHeatHub.StatusEvent, status, ct);
}
