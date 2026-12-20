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
/// --data-dir is now a server field (<see cref="RecipeServer.StrataDataDir"/>, 2026-12-12) --
/// per-server, not per-recipe, since every recipe on the same physical Strata install shares
/// one data dir (owner call). Confirmed live on tes.home the same day that getting this wrong
/// (e.g. pointing it at a model's own subfolder, or a host path not mounted into this
/// container) doesn't error -- Strata just treats the mismatched directory as empty and tries
/// to rebuild everything from scratch, silently hiding any already-prepared pack/trunk file.
///
/// KNOWN GAP (S4 doc Addendum, "what it costs"), still open: --access, --parallel and --vision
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
        // Strata's own --model-path wants the FOLDER holding the model's .gguf/.strata
        // files, never a specific shard file -- confirmed live on tes.home: pointing it at
        // a shard-1 file made Strata's prep step report the other shard (and the PLE table
        // it carries) as "not in" that path, because it was trying to list a file as a
        // directory. The catalog's own Model.Path can be a specific shard file (the
        // download picker's "which quant" selection), so the filename is stripped back off
        // here when present -- the model's own subfolder already holds only that one
        // quant's shards, nothing else, so this never reaches into a sibling quant's files.
        var modelPath = ArgBuilderCommon.ContainerModelPath(model.Path, server.ModelsDir);
        if (modelPath.EndsWith(".gguf", StringComparison.OrdinalIgnoreCase))
        {
            var lastSlash = modelPath.LastIndexOf('/');
            if (lastSlash > 0)
                modelPath = modelPath[..lastSlash];
        }

        var argv = new List<string>
        {
            "strata", "launch",
            "--model-path", modelPath,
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

        // Server-level, not recipe-level (see RecipeServer.StrataDataDir's own doc comment) --
        // every recipe on this Strata install shares the same data dir.
        if (!string.IsNullOrWhiteSpace(server.StrataDataDir))
            ArgBuilderCommon.AppendFlag(argv, "--data-dir", server.StrataDataDir);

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
