namespace Dashboard.Infrastructure.Persistence.V2;

/// <summary>A physical machine running the supervisor + vLLM (table <c>servers</c>).
/// Single-row MVP, but the schema supports N servers at no extra cost — see doc 4.
/// Distinct from the legacy <see cref="Dashboard.Infrastructure.Persistence.PhysicalServer"/>,
/// which the old swap-era code paths still use until P16.</summary>
public class Server
{
    public int Id { get; set; }
    public string Label { get; set; } = "";
    public string? DockerHost { get; set; }
    public string? GpuName { get; set; }
    public int GpuCount { get; set; } = 1;
    public int? GpuMemGb { get; set; }
    public string ModelsDir { get; set; } = "";

    /// <summary>Strata's own --data-dir -- the root it keeps its prep state (packs,
    /// profiles) under, confirmed to need to be the shared Strata root (e.g.
    /// "/media/nvme/models/strata"'s container-side path), never a specific model's
    /// own subfolder -- a wrong value here silently hides any already-prepared
    /// pack/trunk file instead of erroring, since Strata just treats an unmounted or
    /// mismatched path as empty and tries to rebuild from scratch (found live on
    /// tes.home, 2026-12-12). Null for every non-Strata server, which never reads
    /// this field. Owner call: per-server, not per-recipe -- every recipe deployed to
    /// the same physical Strata install shares the same data dir.</summary>
    public string? StrataDataDir { get; set; }

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;
}
