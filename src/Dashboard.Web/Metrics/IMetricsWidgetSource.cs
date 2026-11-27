namespace Dashboard.Web.Metrics;

/// <summary>One widget type, self-registered in DI (Widgets &amp; Capability Model Refactor, W3) --
/// adding a widget means adding a class implementing this and one DI registration line, not
/// editing whichever page shows it. <see cref="SortOrder"/> exists because DI's own
/// <c>IEnumerable&lt;T&gt;</c> resolution order isn't guaranteed.</summary>
public interface IMetricsWidgetSource
{
    int SortOrder { get; }
    MetricsWidgetDefinition Definition { get; }
}
