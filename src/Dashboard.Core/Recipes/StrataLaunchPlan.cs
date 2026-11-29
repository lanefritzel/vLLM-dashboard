using System.Globalization;

namespace Dashboard.Core.Recipes;

/// <summary>What a Strata deployment needs that is not argv: the pack to serve, the
/// alias to serve it under, and the config keys to set. Assembled into a command by the
/// hosted supervisor (plan S4.1), never here -- Strata is attach-only (Shape A) in this
/// phase, so <see cref="ArgBuilderFactory"/> correctly refuses to build argv for it.</summary>
public sealed record StrataLaunchPlan
{
    public required string ModelPath { get; init; }
    public string? ModelAlias { get; init; }
    public IReadOnlyDictionary<string, string> Config { get; init; } =
        new Dictionary<string, string>();
}

/// <summary>Recipe dials to Strata config keys. Key names are copied from the captured
/// GET /config body (tests/fixtures/strata/config.json, S0.2); an unset dial emits
/// nothing at all, never a default value the engine didn't ask for.</summary>
public static class StrataConfigPlan
{
    public static IReadOnlyDictionary<string, string> From(StrataRecipe recipe)
    {
        var config = new Dictionary<string, string>();

        void Set(string key, object? value, string? asText = null)
        {
            if (value is null) return;
            config[key] = asText ?? Convert.ToString(value, CultureInfo.InvariantCulture)!;
        }

        Set("aliases", recipe.ModelAlias);
        Set("sampling.temperature", recipe.Temperature);
        Set("sampling.top_p", recipe.TopP);
        Set("sampling.top_k", recipe.TopK);
        Set("sampling.min_p", recipe.MinP);
        Set("reasoning_budget_tokens", recipe.ReasoningBudgetTokens);
        Set("anthropic_thinking", recipe.AnthropicThinking);
        Set("effort_position", recipe.EffortPosition);
        Set("fit_max_tokens", recipe.FitMaxTokens, recipe.FitMaxTokens is { } f ? (f ? "true" : "false") : null);
        Set("mtp", recipe.Mtp, recipe.Mtp is { } m ? (m ? "true" : "false") : null);
        Set("lazy_load", recipe.LazyLoad, recipe.LazyLoad is { } l ? (l ? "true" : "false") : null);
        Set("idle_unload_s", recipe.IdleUnloadSeconds);
        Set("engine_silence_s", recipe.EngineSilenceSeconds);
        Set("vram_reserve_mib", recipe.VramReserveMib);

        return config;
    }
}

/// <summary>The argv a Strata deploy would emit today: always empty, because Strata takes
/// its dials as config keys (<see cref="StrataConfigPlan"/>), never argv, and
/// <see cref="ArgBuilderFactory"/> refuses to build argv for it at all in this phase. This
/// exists so that fact is pinned by a test now, before S4.1 adds a process-respawn builder --
/// whatever that builder emits, it must still never emit the four shared flags
/// (--served-model-name, --max-model-len, --alias, --ctx-size).</summary>
public static class StrataArgvPreview
{
    public static IReadOnlyList<string> For(StrataRecipe recipe) => Array.Empty<string>();
}
