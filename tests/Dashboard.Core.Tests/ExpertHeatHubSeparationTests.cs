using Dashboard.Infrastructure.Visualizer;

namespace Dashboard.Core.Tests;

/// <summary>S5.8's review check: a Strata expert-heat frame must never be able to reach
/// the vLLM activation-map control, and the reverse. Structural, not a naming convention --
/// ExpertHeatHub is its own Hub class (so SignalR gives it its own endpoint/connection),
/// with its own group-name function and its own event names, never VisualizerHub's.</summary>
public class ExpertHeatHubSeparationTests
{
    [Fact]
    public void TheTwoHubsAreDifferentClasses_NotOneHubWithTwoModes()
    {
        Assert.NotEqual(typeof(Dashboard.Infrastructure.Visualizer.VisualizerHub), typeof(ExpertHeatHub));
    }

    [Fact]
    public void GroupNamesNeverCollide_ForTheSameSourceId()
    {
        const string sourceId = "7";
        var visualizerGroup = Dashboard.Infrastructure.Visualizer.VisualizerHub.GroupFor(sourceId);
        var expertHeatGroup = ExpertHeatHub.GroupFor(sourceId);

        Assert.NotEqual(visualizerGroup, expertHeatGroup);
        // Not just different strings -- neither is a prefix/suffix of the other, so no
        // broad-match subscription scheme could ever merge them by accident later.
        Assert.DoesNotContain(visualizerGroup, expertHeatGroup, StringComparison.Ordinal);
        Assert.DoesNotContain(expertHeatGroup, visualizerGroup, StringComparison.Ordinal);
    }

    [Fact]
    public void EventNamesNeverCollide()
    {
        Assert.NotEqual(Dashboard.Infrastructure.Visualizer.VisualizerHub.SnapshotEvent, ExpertHeatHub.SnapshotEvent);
        Assert.NotEqual(Dashboard.Infrastructure.Visualizer.VisualizerHub.StatusEvent, ExpertHeatHub.StatusEvent);
    }
}
