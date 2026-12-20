namespace Dashboard.Core.Recipes;

/// <summary>The engine-independent part of a recipe: only the fields that mean the
/// same thing on every engine (P1). Engine-specific dials live on the derived
/// <see cref="VllmRecipe"/> / <see cref="LlamaCppRecipe"/>, so an engine's builder
/// can't even see another engine's dials -- structural, not runtime-ignored.
/// Deliberately not the EF entity (Dashboard.Infrastructure.Persistence.V2.Recipe):
/// pure code with no DB dependency (P09a).</summary>
public abstract record Recipe
{
    public string ServedModelName { get; init; } = "main";
    public int MaxModelLen { get; init; } = 8192;

    /// <summary>Key/value rows, no leading "--"; a blank value means a boolean flag.
    /// Applied last, after every dial, and in encounter order: a key that
    /// duplicates an earlier flag REPLACES its value in place rather than emitting
    /// the flag twice (doc 11 Phase 9).</summary>
    public IReadOnlyList<RecipeExtraArg> ExtraArgs { get; init; } = Array.Empty<RecipeExtraArg>();

    /// <summary>Env overrides for the engine process. Later entries win on a duplicate
    /// key. The compose-owned base env is merged in by the caller, not here.</summary>
    public IReadOnlyList<RecipeEnvOverride> ExtraEnv { get; init; } = Array.Empty<RecipeEnvOverride>();
}

/// <summary>vLLM's dial set, on top of the shared <see cref="Recipe"/> fields.</summary>
public sealed record VllmRecipe : Recipe
{
    public double GpuMemoryUtilization { get; init; } = 0.90;
    public string KvCacheDtype { get; init; } = "auto";
    public string Dtype { get; init; } = "auto";
    public bool EnforceEager { get; init; }
    public int MaxNumBatchedTokens { get; init; } = 8192;
    public int BlockSize { get; init; } = 16;
    public bool SpeculativeDecoding { get; init; }

    /// <summary>num_speculative_tokens; method is hard-coded to "mtp" (the only
    /// method the schema supports — owner-confirmed 2026-10-31). Ignored unless
    /// <see cref="SpeculativeDecoding"/> is true.</summary>
    public int? SpeculativeTokens { get; init; }

    public bool EnableAutoToolChoice { get; init; }
    public string? ToolCallParser { get; init; }
    public string? ReasoningParser { get; init; }
}

/// <summary>llama.cpp's dial set. The spike found only the shared fields (served name
/// -> --alias, max len -> --ctx-size, extra args/env) carry over directly; <see
/// cref="GpuLayers"/> (P6) is llama.cpp's own, with no vLLM equivalent (vLLM's analogous
/// "how much VRAM" concept is <see cref="VllmRecipe.GpuMemoryUtilization"/>).</summary>
public sealed record LlamaCppRecipe : Recipe
{
    public LlamaCppGpuLayers GpuLayers { get; init; } = LlamaCppGpuLayers.Auto;
}

/// <summary>How many model layers llama-server offloads to the GPU, confirmed against
/// a real CUDA build's own --help (P6): llama.cpp's --gpu-layers takes an exact number,
/// "auto", or "all" -- deliberately a closed dropdown here, not a free number field
/// (owner call: no free text where a fat-finger could land on a nonsense value).
/// "auto" is the engine's own default, so <see cref="Auto"/> omits the flag entirely
/// rather than spelling out the word.</summary>
public enum LlamaCppGpuLayers
{
    Auto,
    All,
    Cpu,
}

public static class LlamaCppGpuLayersExtensions
{
    public static string ToStorage(this LlamaCppGpuLayers value) => value switch
    {
        LlamaCppGpuLayers.All => "all",
        LlamaCppGpuLayers.Cpu => "cpu",
        _ => "auto",
    };

    public static LlamaCppGpuLayers FromStorage(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "all" => LlamaCppGpuLayers.All,
        "cpu" => LlamaCppGpuLayers.Cpu,
        _ => LlamaCppGpuLayers.Auto,
    };
}

/// <summary>Strata's dial set. Every name here maps to a key the real captured
/// GET /config advertises (tests/fixtures/strata/config.json, captured 2026-11-28):
/// these are config keys, not argv flags, which is why S1.5's StrataConfigPlan emits a
/// key/value plan rather than a command line. AnthropicThinking and EffortPosition are
/// left as string? rather than a dedicated enum, matching this file's existing treatment
/// of <see cref="VllmRecipe.Dtype"/> and <see cref="VllmRecipe.KvCacheDtype"/> -- a small
/// fixed vocabulary the engine itself validates, not the app. The inherited
/// <see cref="Recipe.MaxModelLen"/> and <see cref="Recipe.ServedModelName"/> are not used
/// to build a Strata plan: context length comes from the model pack (GET /props), not a
/// dial, and the served name is ModelAlias below, a config key rather than an argv flag.</summary>
public sealed record StrataRecipe : Recipe
{
    public string? ModelAlias { get; init; }
    public double? Temperature { get; init; }
    public double? TopP { get; init; }
    public double? TopK { get; init; }
    public double? MinP { get; init; }
    public int? ReasoningBudgetTokens { get; init; }
    public string? AnthropicThinking { get; init; }
    public string? EffortPosition { get; init; }
    public bool? FitMaxTokens { get; init; }
    public bool? Mtp { get; init; }
    public bool? LazyLoad { get; init; }
    public int? IdleUnloadSeconds { get; init; }
    public int? EngineSilenceSeconds { get; init; }
    public int? VramReserveMib { get; init; }
    public string? Context { get; init; }
    public string? Drafting { get; init; }
}

public sealed record RecipeExtraArg(string Key, string? Value);

public sealed record RecipeEnvOverride(string Key, string Value);

/// <summary>The model-intrinsic facts the arg builder needs — never anything the
/// user dials in directly (that's <see cref="Recipe"/>).</summary>
public sealed record RecipeModel
{
    /// <summary>Host path on the models volume, anywhere under models_dir (e.g.
    /// "&lt;models_dir&gt;/qwen" or "&lt;models_dir&gt;/hf-cache/qwen").</summary>
    public required string Path { get; init; }

    public string LoadFormat { get; init; } = "auto";

    /// <summary>Whether this model needs --trust-remote-code — read from the model's
    /// own config/catalog flag, never user-set directly.</summary>
    public bool TrustRemoteCode { get; init; }

    /// <summary>"available" | "downloading" | "download_failed" — a hard-block
    /// unless "available" (P09a compatibility pass).</summary>
    public string Status { get; init; } = "available";

    public long? SizeBytes { get; init; }

    /// <summary>From the model's parsed config.json, when present — drives the
    /// oversized-context-length soft-warning.</summary>
    public long? ConfigMaxPositionEmbeddings { get; init; }

    /// <summary>The exact token Strata's own <c>--model</c> flag expects (e.g. "iq3_xxs",
    /// "sq-10") — user-set on the model catalog entry, not detected. Null for a model
    /// nobody has set this up for yet; every other engine's arg builder ignores it.</summary>
    public string? StrataQuant { get; init; }
}

public sealed record RecipeInstance
{
    public int Port { get; init; } = 9999;
}

public sealed record RecipeServer
{
    /// <summary>Host path prefix that the container sees as "/models" — substituted
    /// out of <see cref="RecipeModel.Path"/> to get the container-side path.</summary>
    public required string ModelsDir { get; init; }

    public int GpuCount { get; init; } = 1;
    public int? GpuMemGb { get; init; }

    /// <summary>Free-text GPU name (P09b). "Intel stack" = this contains "intel"
    /// (case-insensitive) — fragile by design, no vendor enum — used only to
    /// decide the dtype save-time rule in <see cref="CompatibilityPass"/>.</summary>
    public string? GpuName { get; init; }

    /// <summary>Strata's own --data-dir (<see cref="Dashboard.Infrastructure.Persistence.V2.Server.StrataDataDir"/>
    /// mapped straight through) — per-server, not per-recipe, since every recipe on
    /// the same physical Strata install shares one data dir. Null/omitted for every
    /// non-Strata server, which never reads it.</summary>
    public string? StrataDataDir { get; init; }
}
