using System.Globalization;

namespace Dashboard.Core.Recipes;

/// <summary>What a Strata deployment needs that is not argv: the pack to serve, the
/// alias to serve it under, and the config keys to set. Assembled into a command by
/// <see cref="StrataArgBuilder"/> (S4.1), which is the actual builder <see
/// cref="ArgBuilderFactory"/> now hands back for <see cref="Dashboard.Core.Models.SourceType.Strata"/>.</summary>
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
