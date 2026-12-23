using Dashboard.Core.Models;

namespace Dashboard.Core.Onboarding;

public sealed record ComposeSnippetRequest
{
    public required SourceType Engine { get; init; }
    public GpuVendor Gpu { get; init; } = GpuVendor.None;

    /// <summary>Host path of the models root; mounted read-only at /models (the container-side
    /// root the arg builders substitute into every model path).</summary>
    public required string ModelsDir { get; init; }

    public string ServiceName { get; init; } = "supervisor";
    public string? ContainerName { get; init; }
    public int AdminPort { get; init; } = 8000;

    /// <summary>Where the supervisor pushes deployment events; omitted from the snippet when null.</summary>
    public string? DashboardEventUrl { get; init; }

    public string BuildContext { get; init; } = "./supervisor";
}

/// <summary>
/// The compose service block a user pastes into their own compose file to run this engine's
/// supervisor (P4). Pure and deterministic -- the dashboard never touches Docker; it only shows
/// text. Uses a <c>build:</c> block (the supervisor is built per hardware stack from this repo;
/// no supervisor images are published yet).
///
/// What is verified: Intel + vLLM mirrors the repo's reference supervisor service
/// (deploy/docker-compose.p16a-test.yml), and llama.cpp on CPU uses Dockerfile.llamacpp's own
/// pinned base. llama.cpp + NVIDIA (P6) points at ghcr.io/ggml-org/llama.cpp:server-cuda,
/// pinned by digest after a real `docker pull` + `docker manifest inspect` -- the image and
/// digest are real, not guessed, but a live GPU deploy against it is P6's own pending
/// Definition-of-Done item, not yet done as of this comment. Bump the digest deliberately,
/// same spirit as Dockerfile.llamacpp's own CPU base digest comment. What is NOT verified in
/// this repo, so the snippet asks the user to fill it in: the NVIDIA vLLM base image, and any
/// Intel-GPU-enabled llama.cpp base image (no such host to test against). The NVIDIA device
/// reservation is Docker Compose's documented format, not something run here.
/// </summary>
public static class ComposeSnippet
{
    private const string IntelVllmBaseImage = "intel/llm-scaler-vllm:0.21.0-b3"; // supervisor/Dockerfile's own default

    // Confirmed to exist via a real `docker pull` + `docker manifest inspect` (P6) -- not
    // guessed. A live GPU deploy against it is still pending (P6's own DoD). Bump deliberately,
    // same spirit as Dockerfile.llamacpp's own CPU base digest comment.
    private const string LlamaCppNvidiaBaseImage =
        "ghcr.io/ggml-org/llama.cpp@sha256:17934f68b6efc68671800735f25e209b489f47b610cfbb5c0a5c30965b54023c";

    /// <summary>User-facing label for a GPU choice, for the picker.</summary>
    public static string GpuLabel(GpuVendor gpu) => gpu switch
    {
        GpuVendor.Nvidia => "NVIDIA",
        GpuVendor.Intel => "Intel",
        _ => "None (CPU only)",
    };

    /// <summary>Best-effort preselection from a server's free-text GPU name -- only a default for the
    /// picker, never authoritative.</summary>
    public static GpuVendor GuessGpu(string? gpuName) =>
        gpuName?.Contains("nvidia", StringComparison.OrdinalIgnoreCase) == true ? GpuVendor.Nvidia
        : gpuName?.Contains("intel", StringComparison.OrdinalIgnoreCase) == true ? GpuVendor.Intel
        : GpuVendor.None;

    public static string Generate(ComposeSnippetRequest r)
    {
        if (!EngineCapabilities.Options.Any(o => o.Type == r.Engine))
            throw new NotSupportedException($"No supervisor image exists for engine '{r.Engine}'.");

        // Xenithium Integration doc, section 8/12.8, revised after the Supervisor Integration
        // Scoping doc's decisions A-E: the dashboard's per-instance-supervisor-container
        // design isn't special-cased away for this one engine. A lightweight supervisor still
        // runs here -- it just never spawns the engine itself, it makes console-API calls
        // through XenithiumSession instead (Dockerfile.xenithium has no engine binary at all).
        if (r.Engine == SourceType.Xenithium)
            return GenerateXenithiumService(r);

        var vllm = r.Engine == SourceType.Vllm;
        var strata = r.Engine == SourceType.Strata;
        var stateVolume = r.ServiceName + "-state";
        var lines = new List<string>
        {
            $"  {r.ServiceName}:",
            "    build:",
            $"      context: {r.BuildContext}",
            $"      dockerfile: {(vllm ? "Dockerfile" : strata ? "Dockerfile.strata" : "Dockerfile.llamacpp")}",
        };

        AppendBuildArgs(lines, r, r.Engine);

        if (r.ContainerName is { Length: > 0 })
            lines.Add($"    container_name: {r.ContainerName}");
        lines.Add("    restart: unless-stopped");
        lines.Add("    network_mode: host");
        lines.Add("    init: true");

        // vLLM wants a shared IPC namespace for its workers; llama.cpp is a single process.
        if (vllm)
            lines.Add("    ipc: host");
        if (vllm && r.Gpu == GpuVendor.Intel)
            lines.Add("    privileged: true");
        if (r.Gpu == GpuVendor.Intel)
        {
            lines.Add("    devices:");
            lines.Add("      - /dev/dri");
        }
        if (r.Gpu == GpuVendor.Nvidia)
        {
            lines.Add("    deploy:");
            lines.Add("      resources:");
            lines.Add("        reservations:");
            lines.Add("          devices:");
            lines.Add("            - driver: nvidia");
            lines.Add("              count: all");
            lines.Add("              capabilities: [gpu]");
        }

        lines.Add("    volumes:");
        if (r.Gpu == GpuVendor.Intel)
            lines.Add("      - /dev/dri/by-path:/dev/dri/by-path");
        lines.Add($"      - {stateVolume}:/state");
        lines.Add($"      - {r.ModelsDir.TrimEnd('/')}:/models:ro");

        lines.Add("    environment:");
        lines.Add($"      ADMIN_PORT: \"{r.AdminPort}\"");
        if (r.DashboardEventUrl is { Length: > 0 })
            lines.Add($"      DASHBOARD_EVENT_URL: \"{r.DashboardEventUrl}\"");
        if (vllm)
        {
            lines.Add("      VLLM_ALLOW_LONG_MAX_MODEL_LEN: \"1\"");
            lines.Add("      VLLM_WORKER_MULTIPROC_METHOD: \"spawn\"");
        }

        lines.Add("");
        lines.Add("# Also add to your top-level `volumes:` section:");
        lines.Add($"#   {stateVolume}:");
        return string.Join("\n", lines) + "\n";
    }

    /// <summary>A real compose service, same shape as every other engine's -- but it builds
    /// <c>Dockerfile.xenithium</c> (no engine binary at all) and never touches the GPU itself,
    /// so it carries none of the device/ipc/privileged lines the process-spawning engines need.
    /// It makes console-API calls through XenithiumSession instead of spawning a child, and
    /// never mounts the models root -- the console already resolves model paths on its own
    /// host. <c>XEN_CONSOLE_URL</c>/<c>XEN_CONSOLE_TOKEN</c> point it at that console (default
    /// port 8800; token from that host's <c>config/console.env</c>).</summary>
    private static string GenerateXenithiumService(ComposeSnippetRequest r)
    {
        var stateVolume = r.ServiceName + "-state";
        var lines = new List<string>
        {
            $"  {r.ServiceName}:",
            "    build:",
            $"      context: {r.BuildContext}",
            "      dockerfile: Dockerfile.xenithium",
        };

        if (r.ContainerName is { Length: > 0 })
            lines.Add($"    container_name: {r.ContainerName}");
        lines.Add("    restart: unless-stopped");
        // Reaches the console at its own loopback address with zero extra config when the
        // console also runs host-networked on this host. No devices/ipc/privileged: this
        // container never touches the GPU itself, only the console's HTTP API.
        lines.Add("    network_mode: host");
        lines.Add("    init: true");

        lines.Add("    volumes:");
        lines.Add($"      - {stateVolume}:/state");

        lines.Add("    environment:");
        lines.Add($"      ADMIN_PORT: \"{r.AdminPort}\"");
        if (r.DashboardEventUrl is { Length: > 0 })
            lines.Add($"      DASHBOARD_EVENT_URL: \"{r.DashboardEventUrl}\"");
        lines.Add("      XEN_CONSOLE_URL: \"http://127.0.0.1:8800\"  # the console's own address, if different");
        lines.Add("      XEN_CONSOLE_TOKEN: \"<XEN_CONSOLE_TOKEN from that host's config/console.env>\"");

        lines.Add("");
        lines.Add("# Also add to your top-level `volumes:` section:");
        lines.Add($"#   {stateVolume}:");
        return string.Join("\n", lines) + "\n";
    }

    private static void AppendBuildArgs(List<string> lines, ComposeSnippetRequest r, SourceType engine)
    {
        if (engine == SourceType.Vllm)
        {
            lines.Add("      args:");
            lines.Add(r.Gpu == GpuVendor.Intel
                ? $"        BASE_IMAGE: {IntelVllmBaseImage}"
                : "        BASE_IMAGE: vllm/vllm-openai:<pin-a-tag>");
        }
        else if (engine == SourceType.Strata)
        {
            // Dockerfile.strata's own ARG BASE_IMAGE default already points at the one
            // confirmed Strata image (S4.1, Intel/SYCL) -- no override needed. Nvidia Strata
            // has no confirmed image either (S0.1), so there is nothing to pin for it yet.
        }
        else if (r.Gpu == GpuVendor.Nvidia)
        {
            lines.Add("      args:");
            lines.Add($"        BASE_IMAGE: {LlamaCppNvidiaBaseImage}");
        }
        else if (r.Gpu != GpuVendor.None)
        {
            // CPU needs no override (Dockerfile.llamacpp pins a CPU base). Intel has no
            // confirmed GPU-enabled llama.cpp image yet (no such host to test against).
            lines.Add("      args:");
            lines.Add("        # BASE_IMAGE: <a GPU-enabled llama.cpp server image for your hardware>");
        }
    }
}
