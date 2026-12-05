using Dashboard.Web.Metrics;

namespace Dashboard.Web.Tests;

/// <summary>W3 (Widgets &amp; Capability Model Refactor): the catalog aggregates every registered
/// IMetricsWidgetSource, ordered deterministically -- never left to DI's own enumeration order.</summary>
public class MetricsWidgetCatalogTests
{
    private sealed class FakeSource(int sortOrder, string key) : IMetricsWidgetSource
    {
        public int SortOrder => sortOrder;
        public MetricsWidgetDefinition Definition { get; } = new(
            Key: key,
            Capability: null,
            StatLabel: key,
            ChartTitle: key,
            Unit: "",
            UnavailableMessage: "",
            SparkCanvasId: key + "-spark",
            SparkSeries: [],
            SparkOptions: null,
            FullCanvasId: key + "-full",
            FullSeries: [],
            FullOptions: null);
    }

    [Fact]
    public void OrdersWidgetsBySortOrder_RegardlessOfRegistrationOrder()
    {
        var catalog = new MetricsWidgetCatalog([new FakeSource(10, "b"), new FakeSource(0, "a")]);

        Assert.Equal(["a", "b"], catalog.Widgets.Select(w => w.Key));
    }

    [Fact]
    public void RealRegisteredWidgets_AreAllPresent()
    {
        IMetricsWidgetSource[] sources =
            [new ThroughputWidgetSource(), new KvCacheWidgetSource(), new StrataContextUsageWidgetSource()];
        var catalog = new MetricsWidgetCatalog(sources);

        Assert.Equal(["throughput", "kv-cache", "strata-context-usage"], catalog.Widgets.Select(w => w.Key));
    }
}
