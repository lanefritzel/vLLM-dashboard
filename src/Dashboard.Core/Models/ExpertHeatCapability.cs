namespace Dashboard.Core.Models;

/// <summary>What a probe of Strata's saved expert ranking found. Not a static engine
/// claim: the answer belongs to one model on one instance, and it changes when that
/// model's config changes. See <see cref="EngineCapabilities.CanProbeExpertHeat"/> for
/// which engine this probe is worth running against.</summary>
public enum ExpertHeatState
{
    /// <summary>Not probed yet.</summary>
    Unknown,
    /// <summary>A saved profile exists and is showable.</summary>
    Available,
    /// <summary>No saved profile. Detail carries the engine's own sentence.</summary>
    Absent,
    /// <summary>A profile exists but exceeds the endpoint's own limits.</summary>
    TooLarge,
}

/// <summary>State plus the human sentence to show with it.</summary>
public sealed record ExpertHeatCapability(ExpertHeatState State, string? Detail)
{
    public static ExpertHeatCapability Unknown { get; } = new(ExpertHeatState.Unknown, null);
}
