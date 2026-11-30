using Dashboard.Core.Models;
using Dashboard.Infrastructure.Visualizer;

namespace Dashboard.Core.Tests;

/// <summary>S5.3: pins the rank-to-cell-byte mapping -- the load-bearing decision of this
/// unit, per the S5 doc's own framing. A rank runs 0..ranked-1 and does not fit in a byte,
/// so the conversion happens here, not in the renderer.</summary>
public class StrataExpertHeatFrameBuilderTests
{
    private static ExpertHeatCapability Profile(int layers, int experts, int ranked, int[] rank) =>
        new(ExpertHeatState.Available, "detail", EveryMin: 10, SavedAt: "2026-11-30T00:00:00Z",
            Layers: layers, Experts: experts, Ranked: ranked, Rank: rank);

    [Fact]
    public void Rank0_IsTheHead_MapsToByte255()
    {
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(1, 2, 2, [0, 1]), seq: 1);
        var cells = Decode(json);
        Assert.Equal(255, cells[0]);
    }

    [Fact]
    public void RankRankedMinus1_IsTheTail_MapsToByte20_NeverZero()
    {
        // Strata's own boundary value: shade 0.08 at the tail -- 255 * 0.08 = 20.4, rounds to 20.
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(1, 2, 2, [0, 1]), seq: 1);
        var cells = Decode(json);
        Assert.Equal(20, cells[1]);
    }

    [Fact]
    public void UnrankedCell_MapsToByte0_UnambiguouslyDistinctFromTheTail()
    {
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(1, 3, 2, [0, 1, -1]), seq: 1);
        var cells = Decode(json);
        Assert.Equal(0, cells[2]);
        // No ranked cell can ever read 0 -- the tail is 20, so 0 is reserved for "absent".
        Assert.All(cells, c => Assert.True(c == 0 || c >= 20));
    }

    [Fact]
    public void Midpoint_MapsCloseToByte137()
    {
        // ranked=5 (ranks 0..4), rank=2 is the exact midpoint: shade = 1 - 0.92*2/4 = 0.54.
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(1, 5, 5, [0, 1, 2, 3, 4]), seq: 1);
        var cells = Decode(json);
        Assert.Equal((byte)Math.Round(255 * 0.54), cells[2]);
    }

    [Fact]
    public void RankedIsOne_DoesNotDivideByZero_ReadsAsTheHead()
    {
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(1, 1, 1, [0]), seq: 1);
        var cells = Decode(json);
        Assert.Equal(255, cells[0]);
    }

    [Fact]
    public void LayerMax_CountsRankedExpertsPerLayer_NotLoudness()
    {
        // Layer 0: both experts ranked. Layer 1: one ranked, one absent.
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(2, 2, 3, [0, 1, 2, -1]), seq: 1);
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var layerMax = doc.RootElement.GetProperty("layer_max").EnumerateArray().Select(e => e.GetInt32()).ToArray();
        Assert.Equal([2, 1], layerMax);
        Assert.Equal(2, doc.RootElement.GetProperty("max").GetInt32());
    }

    [Fact]
    public void A48x512Profile_Produces24576Cells_MatchingTheS04Measurement()
    {
        const int layers = 48, experts = 512, ranked = layers * experts;
        var rank = Enumerable.Range(0, ranked).ToArray();
        var json = StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(layers, experts, ranked, rank), seq: 1);

        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.Equal(48, doc.RootElement.GetProperty("layers").GetInt32());
        Assert.Equal(512, doc.RootElement.GetProperty("buckets").GetInt32());
        var cells = Decode(json);
        Assert.Equal(24_576, cells.Length);
        // First cell (rank 0) is the head; last cell (rank 24575, the tail) reads 20.
        Assert.Equal(255, cells[0]);
        Assert.Equal(20, cells[^1]);
    }

    [Fact]
    public void RankLengthMismatch_Throws_RatherThanBuildAWronglySizedFrame()
    {
        // setSnapshot in neuronmap.js drops a wrong-sized frame silently (atob(s.data).length
        // !== rows*cols) -- catching the mismatch here, loudly, is strictly better than
        // shipping a frame that renders as nothing with no diagnostic.
        Assert.Throws<ArgumentException>(() => StrataExpertHeatFrameBuilder.BuildFrameJson(Profile(2, 2, 2, [0, 1]), seq: 1));
    }

    [Fact]
    public void NotAvailable_Throws()
    {
        var notConfigured = new ExpertHeatCapability(ExpertHeatState.NotConfigured, "nope");
        Assert.Throws<ArgumentException>(() => StrataExpertHeatFrameBuilder.BuildFrameJson(notConfigured, seq: 1));
    }

    private static byte[] Decode(string frameJson)
    {
        using var doc = System.Text.Json.JsonDocument.Parse(frameJson);
        return Convert.FromBase64String(doc.RootElement.GetProperty("data").GetString()!);
    }
}
