using Dashboard.Infrastructure.Scrapers;

namespace Dashboard.Core.Tests;

public class XenithiumLiveTickCacheTests
{
    [Fact]
    public void TryGet_ReturnsNull_ForASourceIdThatWasNeverSet()
    {
        var cache = new XenithiumLiveTickCache();
        Assert.Null(cache.TryGet("instance-1", DateTime.UtcNow));
    }

    [Fact]
    public void TryGet_ReturnsTheLatestValue_WithinTheGraceWindow()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.Set("instance-1", 182.23, now);

        Assert.Equal(182.23, cache.TryGet("instance-1", now + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TryGet_ReturnsNull_OnceTheGraceWindowHasPassed()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.Set("instance-1", 182.23, now);

        Assert.Null(cache.TryGet("instance-1", now + XenithiumLiveTickCache.GraceWindow + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TryGet_KeepsEachSourceIdIndependent()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.Set("instance-1", 100, now);
        cache.Set("instance-2", 200, now);

        Assert.Equal(100, cache.TryGet("instance-1", now));
        Assert.Equal(200, cache.TryGet("instance-2", now));
    }
}
