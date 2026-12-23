using Dashboard.Core.Models;
using Dashboard.Core.Onboarding;

namespace Dashboard.Core.Tests;

/// <summary>P4: the compose service block a user pastes into their own compose file. Pure text
/// out, no Docker. Intel/vLLM mirrors the repo's own reference supervisor service
/// (deploy/docker-compose.p16a-test.yml).</summary>
public class ComposeSnippetTests
{
    private static ComposeSnippetRequest Req(SourceType engine, GpuVendor gpu) =>
        new() { Engine = engine, Gpu = gpu, ModelsDir = "/data/models" };

    [Fact]
    public void Vllm_Intel_MatchesTheReferenceSupervisorService()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.Vllm, GpuVendor.Intel));

        Assert.Equal("""
              supervisor:
                build:
                  context: ./supervisor
                  dockerfile: Dockerfile
                  args:
                    BASE_IMAGE: intel/llm-scaler-vllm:0.21.0-b3
                restart: unless-stopped
                network_mode: host
                init: true
                ipc: host
                privileged: true
                devices:
                  - /dev/dri
                volumes:
                  - /dev/dri/by-path:/dev/dri/by-path
                  - supervisor-state:/state
                  - /data/models:/models:ro
                environment:
                  ADMIN_PORT: "8000"
                  VLLM_ALLOW_LONG_MAX_MODEL_LEN: "1"
                  VLLM_WORKER_MULTIPROC_METHOD: "spawn"

            # Also add to your top-level `volumes:` section:
            #   supervisor-state:

            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void LlamaCpp_Cpu_UsesItsOwnDockerfile_AndNeedsNoGpuOrBaseImageOverride()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.LlamaCpp, GpuVendor.None));

        Assert.Equal("""
              supervisor:
                build:
                  context: ./supervisor
                  dockerfile: Dockerfile.llamacpp
                restart: unless-stopped
                network_mode: host
                init: true
                volumes:
                  - supervisor-state:/state
                  - /data/models:/models:ro
                environment:
                  ADMIN_PORT: "8000"

            # Also add to your top-level `volumes:` section:
            #   supervisor-state:

            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void Vllm_Nvidia_ReservesTheGpu_AndAsksForAPinnedBaseImage()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.Vllm, GpuVendor.Nvidia));
        Assert.Contains("driver: nvidia", text);
        Assert.Contains("capabilities: [gpu]", text);
        Assert.Contains("ipc: host", text);
        Assert.DoesNotContain("privileged", text);
        Assert.DoesNotContain("/dev/dri", text);
        // No NVIDIA vLLM base image is verified in this repo, so the user must choose one.
        Assert.Contains("BASE_IMAGE: vllm/vllm-openai:<pin-a-tag>", text);
    }

    /// <summary>Intel has no confirmed GPU-enabled llama.cpp image (no such host to test
    /// against), so it still asks the user to fill one in -- unlike NVIDIA below (P6).</summary>
    [Fact]
    public void LlamaCpp_Intel_AddsPassthrough_ButStillAsksForAGpuBuildOfTheBaseImage()
    {
        var intel = ComposeSnippet.Generate(Req(SourceType.LlamaCpp, GpuVendor.Intel));
        Assert.Contains("- /dev/dri", intel);
        Assert.Contains("# BASE_IMAGE:", intel);
        Assert.DoesNotContain("driver: nvidia", intel);
    }

    /// <summary>P6: confirmed via a real docker pull + manifest inspect -- a real base image
    /// and digest, not a placeholder, unlike the Intel case above.</summary>
    [Fact]
    public void LlamaCpp_Nvidia_UsesTheConfirmedCudaImage_NotAPlaceholder()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.LlamaCpp, GpuVendor.Nvidia));

        Assert.Equal("""
              supervisor:
                build:
                  context: ./supervisor
                  dockerfile: Dockerfile.llamacpp
                  args:
                    BASE_IMAGE: ghcr.io/ggml-org/llama.cpp@sha256:17934f68b6efc68671800735f25e209b489f47b610cfbb5c0a5c30965b54023c
                restart: unless-stopped
                network_mode: host
                init: true
                deploy:
                  resources:
                    reservations:
                      devices:
                        - driver: nvidia
                          count: all
                          capabilities: [gpu]
                volumes:
                  - supervisor-state:/state
                  - /data/models:/models:ro
                environment:
                  ADMIN_PORT: "8000"

            # Also add to your top-level `volumes:` section:
            #   supervisor-state:

            """.Replace("\r\n", "\n"), text);

        Assert.DoesNotContain("# BASE_IMAGE:", text);
    }

    [Fact]
    public void LlamaCpp_NeverCarriesVllmOnlyEnvOrIpc()
    {
        foreach (var gpu in Enum.GetValues<GpuVendor>())
        {
            var text = ComposeSnippet.Generate(Req(SourceType.LlamaCpp, gpu));
            Assert.DoesNotContain("VLLM_", text);
            Assert.DoesNotContain("ipc: host", text);
        }
    }

    [Fact]
    public void ServiceName_ContainerName_AdminPort_AndEventUrl_AreUsed()
    {
        var text = ComposeSnippet.Generate(new ComposeSnippetRequest
        {
            Engine = SourceType.LlamaCpp, Gpu = GpuVendor.None, ModelsDir = "/m/",
            ServiceName = "llama-box", ContainerName = "llama-box-1", AdminPort = 18001,
            DashboardEventUrl = "http://127.0.0.1:8080/internal/supervisor-events",
        });
        Assert.StartsWith("  llama-box:\n", text);
        Assert.Contains("container_name: llama-box-1", text);
        Assert.Contains("llama-box-state:/state", text);
        Assert.Contains("ADMIN_PORT: \"18001\"", text);
        Assert.Contains("DASHBOARD_EVENT_URL: \"http://127.0.0.1:8080/internal/supervisor-events\"", text);
        Assert.Contains("- /m:/models:ro", text); // trailing slash trimmed
    }

    [Fact]
    public void EveryEngineAndGpuCombination_ProducesASnippet_SameInputsSameText()
    {
        foreach (var option in EngineCapabilities.Options)
            foreach (var gpu in Enum.GetValues<GpuVendor>())
            {
                var a = ComposeSnippet.Generate(Req(option.Type, gpu));
                Assert.Equal(a, ComposeSnippet.Generate(Req(option.Type, gpu)));
                Assert.Contains("ADMIN_PORT", a);
            }
    }

    [Fact]
    public void Xenithium_HasALightweightPassthroughSupervisor_NoGpuLinesOrModelsMount()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.Xenithium, GpuVendor.Intel));

        Assert.StartsWith("  supervisor:\n", text);
        Assert.Contains("dockerfile: Dockerfile.xenithium", text);
        Assert.Contains("ADMIN_PORT", text);
        Assert.Contains("XEN_CONSOLE_TOKEN", text);
        Assert.Contains("XEN_CONSOLE_URL", text);
        Assert.DoesNotContain("ipc: host", text);
        Assert.DoesNotContain("privileged", text);
        Assert.DoesNotContain("devices:", text);
        Assert.DoesNotContain(":/models:ro", text);
        Assert.Equal(text, ComposeSnippet.Generate(Req(SourceType.Xenithium, GpuVendor.Intel)));
    }

    [Fact]
    public void AnEngineWithoutASupervisorImage_IsRejected()
    {
        Assert.Throws<NotSupportedException>(() => ComposeSnippet.Generate(Req(SourceType.Ollama, GpuVendor.None)));
    }

    /// <summary>S4: Strata is hosted now, with its own Dockerfile -- must not fall through to
    /// the llama.cpp branch (its "vllm" check is false for every non-vLLM engine) or need a
    /// BASE_IMAGE override (Dockerfile.strata's own ARG default already pins the confirmed
    /// SYCL image).</summary>
    [Fact]
    public void Strata_Cpu_UsesItsOwnDockerfile_AndNeedsNoBaseImageOverride()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.Strata, GpuVendor.None));

        Assert.Equal("""
              supervisor:
                build:
                  context: ./supervisor
                  dockerfile: Dockerfile.strata
                restart: unless-stopped
                network_mode: host
                init: true
                volumes:
                  - supervisor-state:/state
                  - /data/models:/models:ro
                environment:
                  ADMIN_PORT: "8000"

            # Also add to your top-level `volumes:` section:
            #   supervisor-state:

            """.Replace("\r\n", "\n"), text);
    }

    [Fact]
    public void Strata_Intel_AddsPassthrough_ButNoBaseImageOverrideOrVllmOnlySettings()
    {
        var text = ComposeSnippet.Generate(Req(SourceType.Strata, GpuVendor.Intel));
        Assert.Contains("dockerfile: Dockerfile.strata", text);
        Assert.Contains("- /dev/dri", text);
        Assert.DoesNotContain("# BASE_IMAGE:", text);
        Assert.DoesNotContain("BASE_IMAGE:", text);
        Assert.DoesNotContain("ipc: host", text);
        Assert.DoesNotContain("privileged", text);
    }
}
