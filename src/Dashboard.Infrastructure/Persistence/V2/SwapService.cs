using System.Text.Json;
using Dashboard.Core.Abstractions;
using Dashboard.Core.Recipes;
using Dashboard.Core.Supervisor;

namespace Dashboard.Infrastructure.Persistence.V2;

/// <summary>The first end-to-end swap flow (P10a, doc 7): pre-flight -> build
/// argv -> record a pending deployment -> ask the supervisor. Composed
/// entirely out of the P09b services -- no direct AppDbContext access here,
/// since every read/write it needs (model, recipe, server, instance,
/// deployment rows) already has a service for it. The dashboard asks; the
/// supervisor does: nothing here touches the Docker API, and starting/
/// stopping a model always goes through <see cref="ISupervisorClient"/>.
///
/// Fire-and-forget as of P10b: Swap/Rollback/Restart insert the pending row,
/// ask the supervisor, and return immediately ("pending") -- they no longer
/// block waiting for a terminal state. <see cref="IDeploymentEventApplier"/>
/// (fed by the push receiver, with catch-up polling as the fallback path)
/// is what actually flips a row to active/failed/stopped once the outcome
/// is known; P10a's own polling tracker is gone. Stop/Cancel are still
/// synchronous -- they're a direct supervisor call with an immediately-known
/// outcome, nothing to wait on asynchronously.</summary>
public sealed class SwapService : ISwapService
{
    // Confirmed via the real P16a hardware rehearsal: a 27B quantized model
    // with a drafter/MTP model and mamba cache took ~297s (right at the old
    // 5-minute edge) to go from spawn to genuinely healthy on a cold
    // filesystem cache -- every existing E2E test uses the fast fake-vllm
    // double, so this never surfaced before. Bumped to a generous ceiling;
    // this really should be configurable per recipe/model eventually (a
    // tiny model and a large MTP model shouldn't share one hardcoded
    // number), but that's its own follow-up, not a blocker for now.
    private static readonly TimeSpan DefaultHealthTimeout = TimeSpan.FromMinutes(15);

    private readonly IInstanceService _instances;
    private readonly IModelService _models;
    private readonly IRecipeService _recipes;
    private readonly IServerService _servers;
    private readonly IDeploymentService _deployments;
    private readonly ISupervisorClient _supervisorClient;

    public SwapService(
        IInstanceService instances, IModelService models, IRecipeService recipes, IServerService servers,
        IDeploymentService deployments, ISupervisorClient supervisorClient)
    {
        _instances = instances;
        _models = models;
        _recipes = recipes;
        _servers = servers;
        _deployments = deployments;
        _supervisorClient = supervisorClient;
    }

    public async Task<SwapResult> SwapAsync(
        int instanceId, int modelId, int recipeId, bool acknowledgeServedNameChange = false, CancellationToken ct = default)
    {
        var instance = await RequireInstanceAsync(instanceId, ct);
        var model = await _models.GetAsync(modelId, ct) ?? throw new KeyNotFoundException($"No model with id {modelId}.");
        var recipe = await _recipes.GetAsync(recipeId, ct) ?? throw new KeyNotFoundException($"No recipe with id {recipeId}.");
        var server = await _servers.GetAsync(recipe.ServerId, ct) ?? throw new KeyNotFoundException($"No server with id {recipe.ServerId}.");

        // 1 - pre-flight: P09a compatibility + P09b validation, full model-aware check.
        var engine = instance.EngineType;
        var coreRecipe = CoreRecipeMappers.ToCoreRecipe(recipe, engine);
        var compat = CompatibilityPass.Check(
            CoreRecipeMappers.ToCoreModel(model), coreRecipe, CoreRecipeMappers.ToCoreServer(server));
        if (compat.HardBlocks.Count > 0)
            throw new ArgumentException(string.Join(" ", compat.HardBlocks.Select(i => i.Message)));

        var active = await _deployments.GetActiveAsync(instanceId, ct);

        // No "already active, no-op" short-circuit here (removed, owner call): editing a
        // recipe's own fields changes nothing about its (model, recipe) ids, so an id-only
        // comparison can't tell "really nothing changed" apart from "the recipe was just
        // edited in place" -- it silently no-op'd the latter, which is exactly what a
        // deliberate re-deploy click is for. Always rebuilding argv and redeploying is the
        // simpler, always-correct rule: a few seconds of avoidable downtime on a genuine
        // no-op click costs less than a redeploy that silently does nothing.
        //
        // Served-name gate: a raw API call can't bypass the UI's click-through.
        // active.RecipeId can be null if that recipe has since been deleted --
        // nothing to compare against then, so the gate is skipped, not blocked.
        if (active is not null && active.RecipeId is int activeRecipeId)
        {
            var activeRecipe = await _recipes.GetAsync(activeRecipeId, ct);
            if (activeRecipe is not null
                && !string.Equals(activeRecipe.ServedModelName, recipe.ServedModelName, StringComparison.Ordinal)
                && !acknowledgeServedNameChange)
            {
                throw new ServedNameChangeRequiresAcknowledgementException(activeRecipe.ServedModelName, recipe.ServedModelName);
            }
        }

        // 2 - build {argv, env} (P09a).
        var built = new ArgBuilderFactory().Create(engine).Build(
            CoreRecipeMappers.ToCoreModel(model), coreRecipe,
            CoreRecipeMappers.ToCoreInstance(instance), CoreRecipeMappers.ToCoreServer(server));

        // 3 - insert "pending" deployment row, args_snapshot = argv. The partial
        // unique index guarantees one in flight -- a concurrent swap attempt
        // surfaces as DeploymentService's own friendly InvalidOperationException.
        // PendingStopReason="swapped" is what the event applier gives the
        // previous row once THIS one reaches ready (P10b).
        var deployment = await _deployments.CreateAsync(new Deployment
        {
            InstanceId = instanceId, ModelId = modelId, ModelName = model.Name, RecipeId = recipeId, RecipeName = recipe.Name,
            ArgsSnapshot = JsonSerializer.Serialize(built.Argv), Status = "pending", PendingStopReason = "swapped",
        }, ct);

        // 4 - ask the supervisor. The outcome arrives later via push/catch-up.
        return await DeployAsync(instance, deployment.Id, built.Argv, built.Env, ct);
    }

    public async Task<SwapResult> RollbackAsync(int instanceId, CancellationToken ct = default)
    {
        var instance = await RequireInstanceAsync(instanceId, ct);
        var active = await _deployments.GetActiveAsync(instanceId, ct)
            ?? throw new InvalidOperationException("Nothing to roll back on this instance -- no active deployment.");

        // "The PREVIOUS deployment" -- the one the current active row itself
        // replaced -- not the active row's own args_snapshot (that would just
        // replay what's already running). History is newest-first; the most
        // recently stopped row other than the active one is exactly that.
        var history = await _deployments.ListByInstanceAsync(instanceId, ct);
        var previous = history.FirstOrDefault(d => d.Id != active.Id && d.Status == "stopped")
            ?? throw new InvalidOperationException("No previous deployment to roll back to on this instance.");

        var argv = JsonSerializer.Deserialize<List<string>>(previous.ArgsSnapshot)
            ?? throw new InvalidOperationException($"Deployment {previous.Id}'s args_snapshot could not be read.");

        // Rollback replays the PREVIOUS deployment's own args_snapshot
        // byte-for-byte -- never the live recipe/model, which may have
        // changed since (doc 7). A rollback row still references the same
        // model/recipe ids for bookkeeping, even though what actually runs
        // is frozen in args_snapshot, not rebuilt from them.
        var deployment = await _deployments.CreateAsync(new Deployment
        {
            InstanceId = instanceId, ModelId = previous.ModelId, ModelName = previous.ModelName, RecipeId = previous.RecipeId, RecipeName = previous.RecipeName,
            ArgsSnapshot = previous.ArgsSnapshot, Status = "pending", PendingStopReason = "rollback",
        }, ct);

        return await DeployAsync(instance, deployment.Id, argv, env: null, ct);
    }

    public async Task<SwapResult> RedeployAsync(int deploymentId, CancellationToken ct = default)
    {
        var source = await _deployments.GetAsync(deploymentId, ct)
            ?? throw new KeyNotFoundException($"No deployment with id {deploymentId}.");
        var instance = await RequireInstanceAsync(source.InstanceId, ct);

        var argv = JsonSerializer.Deserialize<List<string>>(source.ArgsSnapshot)
            ?? throw new InvalidOperationException($"Deployment {source.Id}'s args_snapshot could not be read.");

        var deployment = await _deployments.CreateAsync(new Deployment
        {
            InstanceId = source.InstanceId, ModelId = source.ModelId, ModelName = source.ModelName, RecipeId = source.RecipeId, RecipeName = source.RecipeName,
            ArgsSnapshot = source.ArgsSnapshot, Status = "pending", PendingStopReason = "swapped",
        }, ct);

        return await DeployAsync(instance, deployment.Id, argv, env: null, ct);
    }

    public async Task<SupervisorStopResult> StopAsync(int instanceId, CancellationToken ct = default)
    {
        var instance = await RequireInstanceAsync(instanceId, ct);
        var result = await _supervisorClient.StopAsync(instance.AdminUrl!, ct);

        var now = DateTime.UtcNow;
        var active = await _deployments.GetActiveAsync(instanceId, ct);
        if (active is not null)
            await _deployments.TransitionAsync(active.Id, status: "stopped", stopReason: "manual", stoppedAt: now, ct: ct);
        var pending = await _deployments.GetPendingAsync(instanceId, ct);
        if (pending is not null)
            await _deployments.TransitionAsync(pending.Id, status: "stopped", stopReason: "manual", stoppedAt: now, ct: ct);

        return result;
    }

    public async Task<SwapResult> CancelAsync(int instanceId, CancellationToken ct = default)
    {
        var instance = await RequireInstanceAsync(instanceId, ct);
        var pending = await _deployments.GetPendingAsync(instanceId, ct)
            ?? throw new InvalidOperationException("Nothing to cancel on this instance -- no deploy in flight.");

        var result = await _supervisorClient.CancelAsync(instance.AdminUrl!, pending.Id.ToString(), ct);

        var now = DateTime.UtcNow;
        await _deployments.TransitionAsync(pending.Id, status: "stopped", stopReason: "cancelled", stoppedAt: now, ct: ct);

        // Phase 2 (supervisor reports "idle"): nothing is left running at
        // all, including the model this instance had before the swap --
        // the previous-active row must not keep showing "active" in the DB
        // once the instance is verifiably idle (owner-confirmed 2026-11-01).
        // Phase 1 ("ready"): the old model was never touched, so its row
        // legitimately stays active -- nothing to do here.
        if (string.Equals(result.State, "idle", StringComparison.Ordinal))
        {
            var active = await _deployments.GetActiveAsync(instanceId, ct);
            if (active is not null)
                await _deployments.TransitionAsync(active.Id, status: "stopped", stopReason: "cancelled", stoppedAt: now, ct: ct);
        }

        return new SwapResult { Outcome = "cancelled", DeploymentId = pending.Id };
    }

    public async Task<SwapResult> RestartAsync(int instanceId, CancellationToken ct = default)
    {
        var instance = await RequireInstanceAsync(instanceId, ct);
        var active = await _deployments.GetActiveAsync(instanceId, ct)
            ?? throw new InvalidOperationException("Nothing to restart on this instance -- no active deployment.");

        var argv = JsonSerializer.Deserialize<List<string>>(active.ArgsSnapshot)
            ?? throw new InvalidOperationException($"Deployment {active.Id}'s args_snapshot could not be read.");

        var deployment = await _deployments.CreateAsync(new Deployment
        {
            InstanceId = instanceId, ModelId = active.ModelId, ModelName = active.ModelName, RecipeId = active.RecipeId, RecipeName = active.RecipeName,
            ArgsSnapshot = active.ArgsSnapshot, Status = "pending", PendingStopReason = "swapped",
        }, ct);

        return await DeployAsync(instance, deployment.Id, argv, env: null, ct, restart: true);
    }

    public async Task<SwapResult> ForceRedeployAsync(int instanceId, CancellationToken ct = default)
    {
        var instance = await RequireInstanceAsync(instanceId, ct);
        var active = await _deployments.GetActiveAsync(instanceId, ct)
            ?? throw new InvalidOperationException("Nothing to fix on this instance -- no active deployment recorded.");

        var argv = JsonSerializer.Deserialize<List<string>>(active.ArgsSnapshot)
            ?? throw new InvalidOperationException($"Deployment {active.Id}'s args_snapshot could not be read.");

        // Unlike SwapAsync, this never short-circuits on "same (model,
        // recipe) already active" -- that's exactly the condition "Fix" is
        // called to resolve (the DB's own row says so, but the supervisor
        // disagrees), and the stopped-vs-active bookkeeping below reflects
        // the DB's own (wrong) row being replaced, not a real swap.
        var deployment = await _deployments.CreateAsync(new Deployment
        {
            InstanceId = instanceId, ModelId = active.ModelId, ModelName = active.ModelName, RecipeId = active.RecipeId, RecipeName = active.RecipeName,
            ArgsSnapshot = active.ArgsSnapshot, Status = "pending", PendingStopReason = "swapped",
        }, ct);

        return await DeployAsync(instance, deployment.Id, argv, env: null, ct);
    }

    /// <summary>Step 4 shared by Swap/Rollback/Restart: ask the supervisor,
    /// and return "pending" immediately -- the event applier (push, falling
    /// back to catch-up) resolves the actual outcome asynchronously (P10b).</summary>
    private async Task<SwapResult> DeployAsync(
        Instance instance, int deploymentId, IReadOnlyList<string> argv,
        IReadOnlyDictionary<string, string>? env, CancellationToken ct, bool restart = false)
    {
        try
        {
            if (restart)
                await _supervisorClient.RestartAsync(instance.AdminUrl!, deploymentId.ToString(), ct);
            else
                await _supervisorClient.DeployAsync(
                    instance.AdminUrl!, argv, env, deploymentId.ToString(), DefaultHealthTimeout.TotalSeconds, smoke: null, ct: ct);
        }
        catch (Exception)
        {
            await _deployments.TransitionAsync(deploymentId, status: "failed", ct: ct);
            throw;
        }

        return new SwapResult { Outcome = "pending", DeploymentId = deploymentId };
    }

    private async Task<Instance> RequireInstanceAsync(int instanceId, CancellationToken ct)
    {
        var instance = await _instances.GetAsync(instanceId, ct) ?? throw new KeyNotFoundException($"No instance with id {instanceId}.");
        if (string.IsNullOrWhiteSpace(instance.AdminUrl))
            throw new SupervisorNotRegisteredException(instanceId);
        return instance;
    }

}
