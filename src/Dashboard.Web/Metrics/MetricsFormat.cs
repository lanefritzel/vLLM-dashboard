namespace Dashboard.Web.Metrics;

public static class MetricsFormat
{
    public static string Fmt(double? v) => v is null ? "—" : v.Value.ToString("0.#");
}
