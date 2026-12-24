namespace Dashboard.Core.Supervisor;

/// <summary>Plain DTOs mirroring the supervisor's admin API JSON exactly (doc 5) --
/// deserialized with <c>JsonNamingPolicy.SnakeCaseLower</c>, so these property
/// names are PascalCase while the wire shape stays snake_case.</summary>
public sealed record SupervisorChildInfo
{
    public IReadOnlyList<string> Argv { get; init; } = Array.Empty<string>();
    public int Pid { get; init; }
    public double StartedAt { get; init; }
    public double Uptime { get; init; }
}

/// <summary>Which inference engine the supervisor wraps (P2). Version is null until
/// the supervisor can report one.</summary>
public sealed record SupervisorEngineInfo
{
    public required string Name { get; init; }
    public string? Version { get; init; }
}

public sealed record SupervisorStatus
{
    public required string State { get; init; }
    public SupervisorChildInfo? Child { get; init; }
    public bool VllmHealthy { get; init; }
    public int? ExitCode { get; init; }
    public string? CurrentDeploymentId { get; init; }
    public Dictionary<string, object?>? FailureReport { get; init; }
    public bool? SmokeOk { get; init; }

    /// <summary>Null when talking to a supervisor older than P2.</summary>
    public SupervisorEngineInfo? Engine { get; init; }

    /// <summary>Feature names this supervisor build supports beyond its baseline API
    /// (e.g. "model_delete") -- empty/null for a supervisor older than this field,
    /// never used to gate anything that's been in the baseline API since early
    /// versions. A dashboard feature that depends on a newer supervisor checks for
    /// its own name here before offering itself, rather than assuming presence.</summary>
    public IReadOnlyList<string>? Capabilities { get; init; }
}

public sealed record SupervisorDeploymentEvent
{
    public required string DeploymentId { get; init; }
    public int Seq { get; init; }
    public double Ts { get; init; }
    public required string State { get; init; }
    public Dictionary<string, object?>? Detail { get; init; }
}

public sealed record SupervisorVramInfo
{
    public bool Released { get; init; }
    public long? UsedMb { get; init; }
    public long? TotalMb { get; init; }
}

public sealed record SupervisorStopResult
{
    public required string State { get; init; }
    public required SupervisorVramInfo Vram { get; init; }
}

public sealed record SupervisorCancelResult
{
    public required string DeploymentId { get; init; }
    public required string State { get; init; }
}

public sealed record SupervisorGpuInfo
{
    public required string Vendor { get; init; }
    public int Count { get; init; }
    public long? TotalMb { get; init; }
    public long? UsedMb { get; init; }
}

public sealed record SupervisorSmokeResult
{
    public bool Ok { get; init; }
    public string Excerpt { get; init; } = "";
    public double Ms { get; init; }
}

public sealed record SupervisorRepoFile
{
    public required string Path { get; init; }
    public long Size { get; init; }
}

/// <summary>One selectable quantization in a multi-quant gguf repo -- usually one
/// file, or every shard of a sharded quant grouped together (picking a quant
/// can't leave a shard behind). Empty from the supervisor whenever there's
/// nothing to choose between (a plain repo, or a repo with only one gguf file).</summary>
public sealed record SupervisorQuantGroup
{
    public required string Name { get; init; }
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();
    public long TotalBytes { get; init; }
}

/// <summary>P13's "Add model" flow, step 1: <c>POST /admin/downloads/inspect</c> --
/// the file listing + parsed config.json + the server's own free disk space,
/// BEFORE anything is downloaded (doc 6: "Required X, Available Y" disk check).</summary>
public sealed record SupervisorDownloadInspectResult
{
    public IReadOnlyList<SupervisorRepoFile> Files { get; init; } = Array.Empty<SupervisorRepoFile>();
    public Dictionary<string, object?>? Config { get; init; }
    public long FreeBytes { get; init; }
    public IReadOnlyList<SupervisorQuantGroup> QuantGroups { get; init; } = Array.Empty<SupervisorQuantGroup>();
}

/// <summary>One quant actually downloaded in a multi-quant selection, offered as a
/// candidate for which path becomes the registered model (doc: "let the user pick
/// which quants... then at Save, which one becomes this model").</summary>
public sealed record SupervisorCandidateFile
{
    public required string Path { get; init; }
    public long Size { get; init; }
}

/// <summary>Polled via <c>GET /admin/downloads/{id}</c> for the progress bar
/// (doc 6: "40.2% · 105 MB/s · 4m 48s", "file 5 of 14"). "download_failed",
/// not "failed" -- a failed download is not a failed swap.</summary>
public sealed record SupervisorDownloadStatus
{
    public required string Status { get; init; } // "downloading" | "done" | "download_failed" | "cancelled"
    public int FilesTotal { get; init; }
    public int FilesDone { get; init; }
    public long TotalBytes { get; init; }
    public long DownloadedBytes { get; init; }
    public double ProgressPct { get; init; }
    public double SpeedBps { get; init; }
    public double? EtaSeconds { get; init; }
    public string? Error { get; init; }
    public string? Path { get; init; }
    public long? SizeBytes { get; init; }
    public Dictionary<string, object?>? Config { get; init; }
    public string? LoadFormat { get; init; }

    /// <summary>Populated only for a multi-quant selection (more than one file
    /// requested) -- one representative per quant actually downloaded, for the
    /// "which one becomes this model" picker. Empty otherwise.</summary>
    public IReadOnlyList<SupervisorCandidateFile> CandidateFiles { get; init; } = Array.Empty<SupervisorCandidateFile>();
}

/// <summary>Thrown by <see cref="Dashboard.Core.Abstractions.ISupervisorClient"/>
/// for any non-2xx response the caller needs to react to (409 "already in
/// flight"/"not serving", 401, 404, etc.) -- callers branch on
/// <see cref="StatusCode"/> rather than parsing a message string.</summary>
// Xenithium console passthrough DTOs (Xenithium Integration doc Appendix D.5 layers 1/3) --
// GET /admin/xenithium/catalogue, GET /admin/xenithium/settings/{model_id}, POST /admin/xenithium/plan.
// Fields the recipe editor doesn't read (e.g. "aliases", "removed", "preset") are left off rather than
// modeled -- System.Text.Json ignores an unmapped JSON property by default, it doesn't throw.

public sealed record XenithiumCatalogueSetting
{
    public required string Key { get; init; }
    public required string Name { get; init; }
    public required string Group { get; init; }
    public string Type { get; init; } = "text";
    public string? Unit { get; init; }
    public List<string> Values { get; init; } = new();
    public System.Text.Json.JsonElement? Min { get; init; }
    public System.Text.Json.JsonElement? Max { get; init; }
    public System.Text.Json.JsonElement? Default { get; init; }
    public string? Help { get; init; }
    public Dictionary<string, string> Labels { get; init; } = new();
    public bool Restart { get; init; }
    public bool InPlan { get; init; }
    public bool Relevant { get; init; } = true;
}

public sealed record XenithiumCatalogue
{
    public List<string> Groups { get; init; } = new();
    public List<XenithiumCatalogueSetting> Settings { get; init; } = new();
}

public sealed record XenithiumSettingsResponse
{
    public long Version { get; init; }
    public Dictionary<string, string> Values { get; init; } = new();
}

public sealed record XenithiumPlanCardPart
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public double Gib { get; init; }
}

public sealed record XenithiumPlanCard
{
    public int Index { get; init; }
    public double UsableGib { get; init; }
    public double FreeGib { get; init; }
    public List<XenithiumPlanCardPart> Parts { get; init; } = new();
}

public sealed record XenithiumPlanKv
{
    public long? PoolTokens { get; init; }
    public double PerCardGib { get; init; }
    public double Contexts { get; init; }
}

public sealed record XenithiumPlanHost
{
    public double PinnedGib { get; init; }
    public double FreeGib { get; init; }
    public double PrefixCacheGib { get; init; }
}

public sealed record XenithiumPlanExperts
{
    public int Total { get; init; }
    public int Hot { get; init; }
    public double HotGib { get; init; }
    public double ColdGib { get; init; }
}

public sealed record XenithiumPlanOutcome
{
    public bool Loads { get; init; }
    public List<XenithiumPlanCard> Cards { get; init; } = new();
    public XenithiumPlanKv? Kv { get; init; }
    public XenithiumPlanHost? Host { get; init; }
    public XenithiumPlanExperts? Experts { get; init; }
    public List<System.Text.Json.JsonElement> Problems { get; init; } = new();
    public string? Command { get; init; }
}

public sealed record XenithiumPlanVariant
{
    public required string Value { get; init; }
    public required XenithiumPlanOutcome Plan { get; init; }
}

public sealed record XenithiumPlanResult
{
    public required XenithiumPlanOutcome Plan { get; init; }
    public List<XenithiumPlanVariant> Variants { get; init; } = new();
}

public sealed class SupervisorApiException : Exception
{
    public int StatusCode { get; }
    public string? Body { get; }

    public SupervisorApiException(int statusCode, string? body, string message) : base(message)
    {
        StatusCode = statusCode;
        Body = body;
    }
}
