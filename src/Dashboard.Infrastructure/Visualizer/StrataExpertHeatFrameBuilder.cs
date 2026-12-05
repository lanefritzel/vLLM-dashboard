using System.Linq;
using System.Text.Json;
using Dashboard.Core.Models;

namespace Dashboard.Infrastructure.Visualizer;

/// <summary>S5.3: converts an Available ExpertHeatCapability's rank[] into the exact frame
/// shape neuronmap.js already expects -- { seq, ts, layers, buckets, layer_max[], max, data
/// (base64, layers*buckets bytes) }. IVisualizerSink's signature stays untouched (S2.7-style
/// refusal to widen a shared contract): this produces an opaque JSON string, same as the
/// vLLM plugin's own frames.</summary>
public static class StrataExpertHeatFrameBuilder
{
    /// <summary>rank[i] &gt;= 0 -&gt; cell in [20, 255], shaded by Strata's own formula
    /// (1 - 0.92 * rank / (ranked - 1)); rank[i] == -1 (unranked) -&gt; cell 0, which no ranked
    /// cell can ever read -- the two are unambiguous by construction. layer_max[l] carries the
    /// count of ranked experts in layer l (S5.6's residency reading), not a loudness value.</summary>
    public static string BuildFrameJson(ExpertHeatCapability profile, long seq)
    {
        if (profile.State != ExpertHeatState.Available)
            throw new ArgumentException("Only an Available profile has a frame to build.", nameof(profile));
        if (profile.Layers is not { } layers || profile.Experts is not { } experts ||
            profile.Ranked is not { } ranked || profile.Rank is not { } rank)
            throw new ArgumentException("An Available profile must carry layers/experts/ranked/rank.", nameof(profile));
        if (rank.Length != layers * experts)
            throw new ArgumentException($"rank.Length ({rank.Length}) != layers*experts ({layers * experts}).", nameof(profile));

        var cells = new byte[layers * experts];
        var layerMax = new int[layers];

        for (var i = 0; i < cells.Length; i++)
        {
            var r = rank[i];
            if (r < 0) { cells[i] = 0; continue; }

            layerMax[i / experts]++;
            // Guarded: ranked <= 1 means nothing to normalise against -- the single ranked
            // cell (or the whole set, if ranked == 0 is ever paired with a non-negative rank
            // some other way) reads as the head of the ranking, not a divide-by-zero.
            var shade = ranked <= 1 ? 1.0 : 1.0 - 0.92 * r / (double)(ranked - 1);
            cells[i] = (byte)Math.Round(255 * shade);
        }

        var max = layerMax.Length == 0 ? 0 : layerMax.Max();
        var frame = new
        {
            seq,
            ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            layers,
            buckets = experts,
            layer_max = layerMax,
            max,
            data = Convert.ToBase64String(cells),
        };
        return JsonSerializer.Serialize(frame);
    }
}
