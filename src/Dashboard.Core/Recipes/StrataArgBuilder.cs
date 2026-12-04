using System.Globalization;

namespace Dashboard.Core.Recipes;

/// <summary>
/// Strata's own `strata launch` argv, built from a <see cref="StrataRecipe"/> (S4.1). Flag
/// names were confirmed against a real `strata launch --help` and the owner's own proven
/// start-strata.sh script on tes.home (S4 doc section 5's Addendum). Unlike vLLM/llama.cpp,
/// most of a Strata recipe's dials are NOT argv -- they are `--set key=value` config pairs
/// (<see cref="StrataConfigPlan"/>), confirmed against a real captured GET /config body
/// (S1.5). <see cref="Recipe.ServedModelName"/> and <see cref="Recipe.MaxModelLen"/> are
/// never read here, same as <see cref="StrataArgvPreview"/> already pinned by test --
/// Strata's served name is ModelAlias (a config key) and its context length is a property
/// of the pack, not a dial (StrataRecipe's own doc comment).
///
/// KNOWN GAP (S4 doc Addendum, "what it costs"): --data-dir, --access, --parallel and --vision
/// are real flags the hand-launched tes.home script passes, but none of them are modeled as a
/// recipe or server field yet -- adding one is a product decision (is it per-recipe,
/// per-server, or a fixed dashboard-wide default?) this builder does not make unilaterally.
/// Omitting them lets Strata fall back to its own defaults, which is honest; it is NOT
/// confirmed those defaults are safe for every card. Revisit before relying on this builder
/// for a real deploy on hardware other than what has been hand-tested.
/// --context and --drafting (S4.2) ARE now recipe dials (<see cref="StrataRecipe.Context"/>,
/// <see cref="StrataRecipe.Drafting"/>) -- unlike the gap above, confirmed absent from the
/// real captured GET /config body, so they're emitted as plain argv flags below rather than
/// through <see cref="StrataConfigPlan"/>.
/// </summary>
public static class StrataArgBuilder
{
    public static ArgBuilderResult Build(RecipeModel model, StrataRecipe recipe, RecipeInstance instance, RecipeServer server)
    {
        var argv = new List<string>
        {
            "strata", "launch",
            "--model-path", ArgBuilderCommon.ContainerModelPath(model.Path, server.ModelsDir),
        };

        // The exact pack quant Strata's own --model flag expects -- a user-set field
        // (RecipeModel.StrataQuant), since nothing in a raw GGUF/pack folder reveals it the
        // way config.json reveals Quantization for the other engines. Omitted, not guessed,
        // when the model catalog entry has never had this filled in.
        if (!string.IsNullOrWhiteSpace(model.StrataQuant))
            ArgBuilderCommon.AppendFlag(argv, "--model", model.StrataQuant);

        // Dashboard-wide keyless-loopback policy (S3 ground rules, Findings F9): every engine
        // this app supervises runs without an API key behind the dashboard's own proxy.
        // Strata's own base image auto-generates one when this is left out -- confirmed live
        // to conflict with that assumption (S4 doc Addendum) -- so this is never omitted.
        ArgBuilderCommon.AppendFlag(argv, "--no-api-key", null);
        // Non-interactive output and auto-restart-on-crash: both proven on tes.home's own
        // script, and both make sense for a process the supervisor itself now owns.
        ArgBuilderCommon.AppendFlag(argv, "--no-tui", null);
        ArgBuilderCommon.AppendFlag(argv, "--restart", null);

        // Null omits the flag, letting Strata fall back to the pack's own default (both
        // dials' own doc comments on StrataRecipe) -- never a dashboard-guessed default.
        if (!string.IsNullOrWhiteSpace(recipe.Context))
            ArgBuilderCommon.AppendFlag(argv, "--context", recipe.Context);
        if (!string.IsNullOrWhiteSpace(recipe.Drafting))
            ArgBuilderCommon.AppendFlag(argv, "--drafting", recipe.Drafting);

        // --set is repeatable (confirmed on tes.home: --set STRATA_VERIFY_NO_HOST=1 is a
        // single key=value per occurrence) -- added directly, never through AppendFlag, whose
        // "replace a duplicate flag's value in place" rule exists for flags that appear once
        // and would silently drop every config key but the last if used here.
        foreach (var (key, value) in StrataConfigPlan.From(recipe).OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            argv.Add("--set");
            argv.Add($"{key}={value}");
        }

        // extra_args: may override anything above, same semantics as the other two builders.
        foreach (var extra in recipe.ExtraArgs)
            ArgBuilderCommon.AppendFlag(argv, "--" + extra.Key, string.IsNullOrEmpty(extra.Value) ? null : extra.Value);

        // The instance's own port, injected last.
        ArgBuilderCommon.AppendFlag(argv, "--port", instance.Port.ToString(CultureInfo.InvariantCulture));

        return new ArgBuilderResult { Argv = argv, Env = ArgBuilderCommon.BuildEnv(recipe) };
    }
}
