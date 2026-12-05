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
    /// <summary>S5.1: the endpoint answered 404 naming <c>expert_profile_save</c> -- this
    /// model's config does not save a profile at all. The endpoint is reachable; it
    /// answered. Never call this "unavailable", which implies a connection failure.</summary>
    NotConfigured,
    /// <summary>S5.1: configured (200, <c>configured: true</c>) but nothing saved yet
    /// (<c>saved_at: null</c>) -- the profile is still being built.</summary>
    NotSavedYet,
    /// <summary>A profile exists but exceeds the endpoint's own limits.</summary>
    TooLarge,
    /// <summary>S5.1: the only state that is an actual connection failure -- the request
    /// itself didn't succeed. Distinct from every other state, which is a real answer.</summary>
    NotReachable,
}

/// <summary>State plus the human sentence to show with it. The profile fields (S5.2/S5.3)
/// are populated only when <see cref="State"/> is <see cref="ExpertHeatState.Available"/> --
/// everywhere else they stay null, same as the field just isn't in the engine's body.</summary>
public sealed record ExpertHeatCapability(
    ExpertHeatState State, string? Detail,
    int? EveryMin = null, string? SavedAt = null, int? Layers = null, int? Experts = null,
    int? Ranked = null, int[]? Rank = null)
{
    public static ExpertHeatCapability Unknown { get; } = new(ExpertHeatState.Unknown, null);
}
