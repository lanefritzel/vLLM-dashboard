using System.Globalization;

namespace Dashboard.Core.Recipes;

/// <summary>
/// Xenithium's "argv" (Xenithium Supervisor Integration -- Scoping doc): there is no real
/// command line, since the supervisor never spawns a process for this engine -- it only
/// calls the console API. ArgBuilderResult's own shape (argv + env) is still exactly what
/// that console-API-client deploy path needs though, so this reuses it as a deliberate
/// encoding rather than inventing a parallel return type SwapService would have to special
/// case: <c>argv = ["--model-id", &lt;id&gt;]</c> names which of the console's known models to
/// launch, and every dial becomes an <c>XEN_*</c> env entry pushed via PUT /api/settings
/// before launch -- the same XEN_* key names the console's own /api/settings response uses
/// (confirmed live on tes.home, 2026-12-22).
///
/// <paramref name="model"/>'s console model-id is assumed to be its folder's own name (the
/// last segment of <see cref="RecipeModel.Path"/>) -- confirmed live that the console's
/// GET /api/models "id" matches the model folder name under its models root, but NOT
/// confirmed that the dashboard's own catalog path always uses that same folder name for
/// every Xenithium setup. Revisit (e.g. a dedicated "console model id" field) if that
/// assumption ever breaks in practice.
/// </summary>
public static class XenithiumArgBuilder
{
    public static ArgBuilderResult Build(RecipeModel model, XenithiumRecipe recipe, RecipeInstance instance, RecipeServer server)
    {
        var modelId = model.Path.TrimEnd('/').Split('/').Last();
        var argv = new List<string> { "--model-id", modelId };

        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!string.IsNullOrWhiteSpace(recipe.ServedName))
            env["XEN_SERVED_NAME"] = recipe.ServedName;
        if (recipe.Context is int context)
            env["XEN_CONTEXT"] = context.ToString(CultureInfo.InvariantCulture);
        if (recipe.Slots is int slots)
            env["XEN_SLOTS"] = slots.ToString(CultureInfo.InvariantCulture);
        if (!string.IsNullOrWhiteSpace(recipe.KvPoolTokens))
            env["XEN_KV_POOL_TOKENS"] = recipe.KvPoolTokens;
        if (!string.IsNullOrWhiteSpace(recipe.KvDtype))
            env["XEN_KV"] = recipe.KvDtype;
        if (recipe.Tp is int tp)
            env["XEN_TP"] = tp.ToString(CultureInfo.InvariantCulture);
        if (recipe.Vision is bool vision)
            env["XEN_VISION"] = vision ? "1" : "0";

        // extra_env, same override-wins semantics as every other engine's builder.
        foreach (var e in recipe.ExtraEnv)
            env[e.Key] = e.Value;
        // extra_args has no argv to append to here (there is only --model-id) -- folded into
        // the same env dict instead, as raw XEN_* overrides, matching section 9 of the doc:
        // "unknown XEN_* keys pass through as file lines."
        foreach (var a in recipe.ExtraArgs)
        {
            // Blank value = boolean flag (Recipe.ExtraArgs' own documented convention) -- a.Value
            // being "" rather than null (code review, 2026-12-23: a manually-typed blank row,
            // as opposed to an omitted one) used to fall through to env[a.Key] = "", pushing an
            // empty XEN_* setting to the console instead of the same "1" every other blank row gets.
            if (!string.IsNullOrEmpty(a.Key))
                env[a.Key] = string.IsNullOrEmpty(a.Value) ? "1" : a.Value;
        }

        return new ArgBuilderResult { Argv = argv, Env = env };
    }
}
