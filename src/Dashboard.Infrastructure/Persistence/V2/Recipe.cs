namespace Dashboard.Infrastructure.Persistence.V2;

/// <summary>A named, model-agnostic vLLM settings bundle (table <c>recipes</c>) — the
/// "spice" that replaces the legacy per-model launch options. Combined with a
/// <see cref="Model"/> to produce a <see cref="Deployment"/>.</summary>
public class Recipe
{
    public int Id { get; set; }
    public int ServerId { get; set; }
    public string Name { get; set; } = "";
    public string? Description { get; set; }

    // 1 - Identity
    public string ServedModelName { get; set; } = "main";

    // 2 - Sizing & memory
    public int MaxModelLen { get; set; } = 8192;
    public float GpuMemoryUtilization { get; set; } = 0.90f;
    public string KvCacheDtype { get; set; } = "auto";

    /// <summary>Save-time validation (P09b): bfloat16 is blocked on the Intel stack;
    /// unset/auto warns there.</summary>
    public string Dtype { get; set; } = "auto";

    // 3 - Performance
    public bool EnforceEager { get; set; }
    public int MaxNumBatchedTokens { get; set; } = 8192;
    public int BlockSize { get; set; } = 16;
    public bool SpeculativeDecoding { get; set; }

    /// <summary>num_speculative_tokens for --speculative-config; method is hard-coded
    /// to "mtp" (P09a, owner-confirmed 2026-10-31) since that's the only method the
    /// recipe schema supports today. Null when speculative decoding has no token
    /// count configured yet, even if SpeculativeDecoding is true.</summary>
    public int? SpeculativeTokens { get; set; }

    // 4 - Tools & reasoning
    public bool EnableAutoToolChoice { get; set; }
    public string? ToolCallParser { get; set; }
    public string? ReasoningParser { get; set; }

    /// <summary>llama.cpp-only (P6): "auto" | "all" | "cpu", stored via
    /// LlamaCppGpuLayersExtensions.ToStorage/FromStorage. Unread for a vLLM recipe.</summary>
    public string GpuLayers { get; set; } = "auto";

    // Strata-only (S4.1): config keys (StrataConfigPlan), never argv -- unread for a
    // vLLM/llama.cpp recipe, same spirit as GpuLayers above. Null means "unset", mapped
    // straight through rather than defaulted, so StrataConfigPlan.From emits nothing for it
    // (its own "never a default value the engine didn't ask for" rule).
    public string? ModelAlias { get; set; }
    public double? Temperature { get; set; }
    public double? TopP { get; set; }
    public double? TopK { get; set; }
    public double? MinP { get; set; }
    public int? ReasoningBudgetTokens { get; set; }
    public string? AnthropicThinking { get; set; }
    public string? EffortPosition { get; set; }
    public bool? FitMaxTokens { get; set; }
    public bool? Mtp { get; set; }
    public bool? LazyLoad { get; set; }
    public int? IdleUnloadSeconds { get; set; }
    public int? EngineSilenceSeconds { get; set; }
    public int? VramReserveMib { get; set; }

    /// <summary>"32k" | "64k" | "128k" | "256k" | a raw token count, Strata's own --context
    /// vocabulary (confirmed via `strata launch --help`) -- never a config key (absent from
    /// the real captured GET /config body, same confirmation StrataConfigPlan's other keys
    /// have), so StrataArgBuilder sends this as a plain argv flag, not through StrataConfigPlan.
    /// Null means "omit --context", which lets Strata fall back to the pack's own default.</summary>
    public string? Context { get; set; }

    /// <summary>Strata's --drafting auto|mtp|dflash2|dfly|off -- which drafter strategy runs,
    /// as opposed to <see cref="Mtp"/> (the base MTP draft layer itself, on/off). Also absent
    /// from the captured /config body, so also a plain argv flag. Null omits --drafting.</summary>
    public string? Drafting { get; set; }

    // Xenithium-only (Xenithium Integration doc, section 9/12.3): XEN_* config keys pushed via
    // PUT /api/settings, never argv -- unread for every other engine, same spirit as the Strata
    // columns above. Null means "omit this key", not "use zero/false".
    public string? XenithiumServedName { get; set; }
    public int? XenithiumContext { get; set; }
    public int? XenithiumSlots { get; set; }
    public string? XenithiumKvPoolTokens { get; set; }
    public string? XenithiumKvDtype { get; set; }
    public int? XenithiumTp { get; set; }
    public bool? XenithiumVision { get; set; }

    // 5 - Advanced (escape hatches) -- key/value rows as jsonb; blank value = boolean flag.
    public string ExtraArgs { get; set; } = "[]";
    public string ExtraEnv { get; set; } = "[]";

    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    public Server? Server { get; set; }
}
