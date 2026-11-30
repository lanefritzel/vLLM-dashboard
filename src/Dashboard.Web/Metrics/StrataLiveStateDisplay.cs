namespace Dashboard.Web.Metrics;

/// <summary>S3.3: holds the last known live state through a brief read gap instead of
/// flashing to "unknown" on a single missed poll -- the same problem Strata's own Monitor
/// solves with its <c>metricsHold</c>. A load/unload transition can momentarily answer
/// nothing (or time out); only a gap longer than <see cref="GraceWindow"/> clears the
/// display to unknown, so the tile doesn't flicker through a false reading mid-transition.</summary>
public sealed class StrataLiveStateDisplay
{
    public static readonly TimeSpan GraceWindow = TimeSpan.FromSeconds(5);

    private string? _lastKnown;
    private DateTime? _lastKnownAt;

    public string? Current { get; private set; }

    public void Observe(string? read, DateTime nowUtc)
    {
        if (read is not null)
        {
            _lastKnown = read;
            _lastKnownAt = nowUtc;
            Current = read;
            return;
        }

        Current = _lastKnownAt is { } at && nowUtc - at < GraceWindow
            ? _lastKnown // hold through the gap
            : null; // gap outlasted the grace window -- now genuinely unknown
    }
}
