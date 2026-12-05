using Dashboard.Infrastructure.Identity;
using Dashboard.Infrastructure.Persistence.V2;
using Dashboard.Infrastructure.Proxy;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Dashboard.Infrastructure.Visualizer;

/// <summary>S5.2: turns a source id into the base URL to GET /api/expert-heat from. Unlike
/// the vLLM plugin (its own port, optionally keyed), Strata's expert-heat endpoint lives on
/// the same host:port as everything else and needs no token (F9: keyless loopback) -- so
/// this is just ModelProxyService's own derivation, not a second resolver shape.</summary>
public interface IExpertHeatEndpointResolver
{
    Task<string?> ResolveBaseUrlAsync(string sourceId, CancellationToken ct);
}

public sealed class InstanceExpertHeatEndpointResolver : IExpertHeatEndpointResolver
{
    private readonly IServiceScopeFactory _scopes;

    public InstanceExpertHeatEndpointResolver(IServiceScopeFactory scopes) => _scopes = scopes;

    public async Task<string?> ResolveBaseUrlAsync(string sourceId, CancellationToken ct)
    {
        if (!int.TryParse(sourceId, out var instanceId)) return null;

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var instance = await db.InstancesV2.AsNoTracking().FirstOrDefaultAsync(i => i.Id == instanceId, ct);
        return instance is null ? null : ModelProxyService.BuildInferenceBaseUrl(instance);
    }
}
