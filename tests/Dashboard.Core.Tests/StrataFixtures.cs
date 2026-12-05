using System.Text.Json;

namespace Dashboard.Core.Tests;

/// <summary>Reads the S0.2 capture at tests/fixtures/strata/config.json (repo-root fixture,
/// found by walking up to Dashboard.slnx -- same idiom as LegacyOracleFixture.FindRepoRoot),
/// so a test can assert against the engine's own advertised keys instead of a copy of them.</summary>
internal static class StrataFixtures
{
    /// <summary>S2.2: reads a captured body verbatim (e.g. metrics_prometheus.txt,
    /// metrics_json.json) so a test's expectations trace to the capture, never to the
    /// parser's own output.</summary>
    public static string Read(string fileName) =>
        File.ReadAllText(Path.Combine(FindRepoRoot(), "tests", "fixtures", "strata", fileName));

    public static IReadOnlySet<string> ConfigKeys()
    {
        var path = Path.Combine(FindRepoRoot(), "tests", "fixtures", "strata", "config.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        return doc.RootElement.GetProperty("keys").EnumerateArray()
            .Select(k => k.GetProperty("key").GetString()!)
            .ToHashSet();
    }

    private static string FindRepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Dashboard.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("Could not find repo root (Dashboard.slnx) above " + AppContext.BaseDirectory);
    }
}
