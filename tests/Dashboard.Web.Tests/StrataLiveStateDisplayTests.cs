using Dashboard.Web.Metrics;

namespace Dashboard.Web.Tests;

/// <summary>S3.3: the grace window that holds the last known live state through a brief
/// read gap, so a load/unload transition can't flash the Overview tile to "unknown".</summary>
public class StrataLiveStateDisplayTests
{
    [Fact]
    public void Observe_WithANonNullRead_ShowsItImmediately()
    {
        var display = new StrataLiveStateDisplay();
        display.Observe("idle", DateTime.UtcNow);
        Assert.Equal("idle", display.Current);
    }

    [Fact]
    public void Observe_ANullReadWithinTheGraceWindow_HoldsTheLastKnownState()
    {
        var display = new StrataLiveStateDisplay();
        var t0 = DateTime.UtcNow;
        display.Observe("generating", t0);
        display.Observe(null, t0 + TimeSpan.FromSeconds(2));
        Assert.Equal("generating", display.Current);
    }

    [Fact]
    public void Observe_ANullReadPastTheGraceWindow_ClearsToUnknown()
    {
        var display = new StrataLiveStateDisplay();
        var t0 = DateTime.UtcNow;
        display.Observe("generating", t0);
        display.Observe(null, t0 + StrataLiveStateDisplay.GraceWindow + TimeSpan.FromSeconds(1));
        Assert.Null(display.Current);
    }

    [Fact]
    public void Observe_ANewNonNullReadMidGap_ReplacesTheHeldState()
    {
        // A real transition, not just a gap: idle -> (brief miss) -> generating. The hold
        // must never pin the display to a state that is no longer true.
        var display = new StrataLiveStateDisplay();
        var t0 = DateTime.UtcNow;
        display.Observe("idle", t0);
        display.Observe(null, t0 + TimeSpan.FromSeconds(1));
        display.Observe("generating", t0 + TimeSpan.FromSeconds(2));
        Assert.Equal("generating", display.Current);
    }

    [Fact]
    public void Observe_NeverHadAKnownState_StaysNullOnANullRead()
    {
        var display = new StrataLiveStateDisplay();
        display.Observe(null, DateTime.UtcNow);
        Assert.Null(display.Current);
    }
}
