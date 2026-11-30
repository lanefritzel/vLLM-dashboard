using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Dashboard.Infrastructure.Persistence.V2;
using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace Dashboard.E2E.Tests;

/// <summary>S3.7 (the phase's own exit test in miniature): the whole create-then-watch
/// story for an attached Strata instance, driven through the real built dashboard in a
/// real browser against tests/fake-strata/fake_strata.py -- a subprocess, not a Docker
/// container, since Strata is attach-only (S0.3) and never spawned by a supervisor
/// (S3.5). No Docker, no GPU, matching the plan's own framing of this unit.</summary>
[Collection("E2E")]
public class StrataE2ETests : IAsyncDisposable
{
    private readonly DashboardAppFixture _fixture;
    private Process? _fakeStrata;

    public StrataE2ETests(DashboardAppFixture fixture) => _fixture = fixture;

    public async ValueTask DisposeAsync()
    {
        if (_fakeStrata is { HasExited: false })
        {
            _fakeStrata.Kill();
            await _fakeStrata.WaitForExitAsync();
        }
        _fakeStrata?.Dispose();
    }

    private static int GetFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, ".git")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException($"Could not find repo root (.git) from {AppContext.BaseDirectory}.");
    }

    /// <summary>Starts the real fake_strata.py as its own process (never through the
    /// supervisor -- S3.5's whole point) and waits for it to actually answer /health.</summary>
    private async Task<int> StartFakeStrataAsync(string model)
    {
        var port = GetFreeTcpPort();
        var script = Path.Combine(FindRepoRoot(), "tests", "fake-strata", "fake_strata.py");
        var startInfo = new ProcessStartInfo
        {
            FileName = "python3",
            Arguments = $"\"{script}\" --port {port} --model {model}",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        _fakeStrata = Process.Start(startInfo) ?? throw new InvalidOperationException("Failed to start fake_strata.py.");
        _fakeStrata.OutputDataReceived += (_, _) => { };
        _fakeStrata.ErrorDataReceived += (_, _) => { };
        _fakeStrata.BeginOutputReadLine();
        _fakeStrata.BeginErrorReadLine();

        using var http = new HttpClient();
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < deadline)
        {
            try
            {
                var resp = await http.GetAsync($"http://127.0.0.1:{port}/health");
                if (resp.IsSuccessStatusCode) return port;
            }
            catch (HttpRequestException) { }
            await Task.Delay(100);
        }
        throw new InvalidOperationException("fake_strata.py never came up.");
    }

    private async Task<(Server Server, Instance Instance)> SeedAttachedInstanceAsync(int port)
    {
        using var db = _fixture.NewDbContext();
        await db.DeploymentsV2.ExecuteDeleteAsync();
        await db.RecipesV2.ExecuteDeleteAsync();
        await db.ModelsV2.ExecuteDeleteAsync();
        await db.InstancesV2.ExecuteDeleteAsync();
        await db.ServersV2.ExecuteDeleteAsync();

        var server = new Server { Label = $"srv-{Guid.NewGuid():N}", ModelsDir = "/models", GpuMemGb = 80 };
        db.ServersV2.Add(server);
        await db.SaveChangesAsync();

        // Attached: Host/Port point straight at the fake process, no AdminUrl -- there is
        // no supervisor for this instance at all (S0.3's Shape A, S3.2's whole premise).
        var instance = new Instance
        {
            ServerId = server.Id, Label = "strata-primary", ProxySlug = $"slug-{Guid.NewGuid():N}",
            Engine = "strata", Host = "127.0.0.1", Port = port, AdminUrl = null,
        };
        db.InstancesV2.Add(instance);
        await db.SaveChangesAsync();

        return (server, instance);
    }

    [Fact]
    public async Task CreateThenWatchAnAttachedStrataInstance_NoDockerNoGpu()
    {
        var port = await StartFakeStrataAsync("qwen-fake");
        await SeedAttachedInstanceAsync(port);

        var page = await _fixture.NewLoggedInPageAsync();

        // Create: the Servers page shows what kind of instance this is, honestly.
        await page.GotoAsync(_fixture.BaseUrl + "/servers", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });
        await page.Locator("text=Strata").First.WaitForAsync();
        await page.Locator("text=attached (no supervisor)").WaitForAsync();
        await Assertions.Expect(page.Locator("text=needs supervisor registration")).Not.ToBeVisibleAsync();

        // Watch: Overview never claims a deployment lifecycle this instance doesn't have,
        // and shows the real, polled live state rather than a static placeholder.
        await page.GotoAsync(_fixture.BaseUrl + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });
        await page.Locator("text=This instance is served by its own Strata.").WaitForAsync();

        foreach (var label in new[] { "Swap", "Stop", "Restart", "Deploy" })
        {
            var button = page.Locator($"button:has-text('{label}')");
            await Assertions.Expect(button).ToBeDisabledAsync();
        }

        // fake_strata.py starts in the "idle" state (S0's confirmed default); the live-state
        // poller (S3.3) should surface it within its own 3s cadence plus grace window.
        await page.Locator(".ui-status-pill:has-text('Idle')").WaitForAsync(new LocatorWaitForOptions { Timeout = 10000 });
    }

    /// <summary>S5's phase exit test, leg 1 (section 11 of the S5 doc): "with fake-strata
    /// serving a canned 48x512 profile the tile renders." The other two legs -- a real
    /// profile-saving model on the card, and the current model's own 404 reason -- are
    /// covered respectively by: not run (no scratch instance with such a model exists;
    /// see the S5 Outline doc's recorded exit-test table) and
    /// StrataExpertHeatProbeTests.NotFound_MapsToNotConfigured_WithTheEnginesOwnSentence,
    /// which replays the real captured 404 body from tests/fixtures/strata/.</summary>
    [Fact]
    public async Task ExpertMap_WithACanned48x512Profile_RendersTheRealRankingThroughTheFullPipeline()
    {
        var port = await StartFakeStrataAsync("qwen-fake");
        await SeedAttachedInstanceAsync(port);

        using (var http = new HttpClient())
        {
            var payload = new StringContent(
                """{"state":"available","saved_at":"2026-11-30T00:00:00Z","layers":48,"experts":512}""",
                System.Text.Encoding.UTF8, "application/json");
            var resp = await http.PostAsync($"http://127.0.0.1:{port}/__test__/set-expert-heat", payload);
            resp.EnsureSuccessStatusCode();
        }

        var page = await _fixture.NewLoggedInPageAsync();
        await page.GotoAsync(_fixture.BaseUrl + "/", new PageGotoOptions { WaitUntil = WaitUntilState.NetworkIdle });

        // The real tile, not the S5.1 absence callout: the caption names the quantity, and
        // the window picker appears because 512 experts is above the 128-wide slice threshold.
        await page.Locator("text=learned ranking").WaitForAsync(new LocatorWaitForOptions { Timeout = 15000 });
        await page.Locator("text=0-127").WaitForAsync();
        await Assertions.Expect(page.Locator(".nm-canvas")).ToBeVisibleAsync();
        await Assertions.Expect(page.Locator("text=Not this token, not this request")).ToBeVisibleAsync();

        // S5.7: the paired live strip renders alongside the ranking, not after it.
        await page.Locator("text=Live traffic (1s)").WaitForAsync();
    }
}
