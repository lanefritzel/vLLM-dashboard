using Dashboard.Core.Models;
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

    [Fact]
    public void TryGetDecodeStep_ReturnsNull_ForASourceIdThatWasNeverSet()
    {
        var cache = new XenithiumLiveTickCache();
        Assert.Null(cache.TryGetDecodeStep("instance-1", DateTime.UtcNow));
    }

    [Fact]
    public void TryGetDecodeStep_ReturnsTheLatestValue_WithinTheGraceWindow()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetDecodeStep("instance-1", 11.375, 11.9375, 4.77, now);

        var result = cache.TryGetDecodeStep("instance-1", now + TimeSpan.FromSeconds(1));

        Assert.NotNull(result);
        Assert.Equal(11.375, result!.Value.P50Ms);
        Assert.Equal(11.9375, result.Value.P95Ms);
        Assert.Equal(4.77, result.Value.FloorMs);
    }

    [Fact]
    public void TryGetDecodeStep_ReturnsNull_OnceTheGraceWindowHasPassed()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetDecodeStep("instance-1", 11.375, 11.9375, 4.77, now);

        Assert.Null(cache.TryGetDecodeStep("instance-1", now + XenithiumLiveTickCache.GraceWindow + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TryGetDecodeStep_IsIndependentOfTheGenTokSCache()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.Set("instance-1", 182.23, now);

        Assert.Equal(182.23, cache.TryGet("instance-1", now));
        Assert.Null(cache.TryGetDecodeStep("instance-1", now));
    }

    [Fact]
    public void TryGetTokensPerStep_ReturnsNull_ForASourceIdThatWasNeverSet()
    {
        var cache = new XenithiumLiveTickCache();
        Assert.Null(cache.TryGetTokensPerStep("instance-1", DateTime.UtcNow));
    }

    [Fact]
    public void TryGetTokensPerStep_ReturnsTheLatestValue_WithinTheGraceWindow()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetTokensPerStep("instance-1", 2.2439, now);

        Assert.Equal(2.2439, cache.TryGetTokensPerStep("instance-1", now + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TryGetTokensPerStep_ReturnsNull_OnceTheGraceWindowHasPassed()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetTokensPerStep("instance-1", 2.2439, now);

        Assert.Null(cache.TryGetTokensPerStep("instance-1", now + XenithiumLiveTickCache.GraceWindow + TimeSpan.FromSeconds(1)));
    }

    private static readonly XenithiumSlot Slot0 = new(0, "decode", 124, 534, 199.16, 2.21, 37.14, "chatcmpl-3d3c6592", "127.0.0.1", null, null);

    [Fact]
    public void TryGetSlots_ReturnsNull_ForASourceIdThatWasNeverSet()
    {
        var cache = new XenithiumLiveTickCache();
        Assert.Null(cache.TryGetSlots("instance-1", DateTime.UtcNow));
    }

    [Fact]
    public void TryGetSlots_ReturnsTheLatestValue_WithinTheGraceWindow()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetSlots("instance-1", [Slot0], now);

        var result = cache.TryGetSlots("instance-1", now + TimeSpan.FromSeconds(1));

        Assert.NotNull(result);
        Assert.Single(result);
        Assert.Equal(0, result![0].Slot);
    }

    [Fact]
    public void TryGetSlots_ReturnsNull_OnceTheGraceWindowHasPassed()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetSlots("instance-1", [Slot0], now);

        Assert.Null(cache.TryGetSlots("instance-1", now + XenithiumLiveTickCache.GraceWindow + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void TryGetSlots_KeepsAnEmptyList_AsARealZeroStreamsReading()
    {
        var cache = new XenithiumLiveTickCache();
        var now = DateTime.UtcNow;
        cache.SetSlots("instance-1", [], now);

        var result = cache.TryGetSlots("instance-1", now);

        Assert.NotNull(result);
        Assert.Empty(result!);
    }
}
