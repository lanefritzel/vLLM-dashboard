namespace Dashboard.Web.Metrics;

/// <summary>Every registered <see cref="IMetricsWidgetSource"/>'s definition, in a stable order --
/// a page asks this for "what's available" instead of hardcoding a widget list (Widgets &amp;
/// Capability Model Refactor, W3).</summary>
public interface IMetricsWidgetCatalog
{
    IReadOnlyList<MetricsWidgetDefinition> Widgets { get; }
}

public sealed class MetricsWidgetCatalog : IMetricsWidgetCatalog
{
    public IReadOnlyList<MetricsWidgetDefinition> Widgets { get; }

    public MetricsWidgetCatalog(IEnumerable<IMetricsWidgetSource> sources) =>
        Widgets = sources.OrderBy(s => s.SortOrder).Select(s => s.Definition).ToList();
}
