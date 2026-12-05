using Dashboard.Core.Models;
using Dashboard.Infrastructure.Identity;
using Dashboard.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Dashboard.Infrastructure.Tests;

/// <summary>Confirmed live (2026-12-04): a Strata deploy's Peak/Avg/Low(30d) stats and historical
/// chart showed an impossible 4611 tok/s peak, because the persisted GenTps column stored the
/// raw counter-derived rate (a brief huge spike for an engine whose counter only advances at
/// request completion -- ThroughputWidgetSource.Gen's own doc comment) instead of the engine's
/// true instantaneous rate (LiveTokensPerSec, Strata's strata:live_tok_s) the live tile already
/// preferred. These tests pin the fix at the one place every downstream reader (history, rollups,
/// Peak/Avg/Low) sources from.</summary>
[Collection("Postgres")]
public class SampleStoreTests(PostgresFixture postgres)
{
    private async Task<(SampleStore Store, IServiceScopeFactory ScopeFactory)> NewStoreAsync()
    {
        var connectionString = await postgres.CreateFreshDatabaseAsync();
        var services = new ServiceCollection();
        services.AddDbContext<AppDbContext>(o => o.UseNpgsql(connectionString));
        var provider = services.BuildServiceProvider();

        using var scope = provider.CreateScope();
        await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync();

        var scopeFactory = provider.GetRequiredService<IServiceScopeFactory>();
        return (new SampleStore(scopeFactory, NullLogger<SampleStore>.Instance), scopeFactory);
    }

    [Fact]
    public async Task Flush_PrefersLiveTokensPerSec_OverTheCounterDerivedGenTps()
    {
        var (store, scopeFactory) = await NewStoreAsync();
        store.Append(new MetricsSample
        {
            SourceId = "instance-1", Ts = DateTime.UtcNow, Up = true,
            GenTps = 4611.2, LiveTokensPerSec = 51.6,
        });
        await store.FlushAsync();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.MetricsSamples.SingleAsync();
        Assert.Equal(51.6, row.GenTps);
    }

    [Fact]
    public async Task Flush_FallsBackToGenTps_WhenTheEngineReportsNoLiveRate()
    {
        var (store, scopeFactory) = await NewStoreAsync();
        store.Append(new MetricsSample
        {
            SourceId = "instance-1", Ts = DateTime.UtcNow, Up = true,
            GenTps = 123.4, LiveTokensPerSec = null,
        });
        await store.FlushAsync();

        using var scope = scopeFactory.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var row = await db.MetricsSamples.SingleAsync();
        Assert.Equal(123.4, row.GenTps);
    }
}
