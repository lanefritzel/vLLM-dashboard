using Dashboard.Application.Metrics;
using Dashboard.Core.Abstractions;
using Dashboard.Infrastructure.Identity;
using Dashboard.Infrastructure.Persistence;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.StaticFiles;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Dashboard.Web.Components;
using Dashboard.Web.Components.Account;
using Dashboard.Web.Middleware;

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? Environment.GetEnvironmentVariable("DB_CONNECTION")
    ?? "Host=localhost;Port=5432;Database=dashboard;Username=dashboard;Password=dashboard";

// Durable log capture: docker logs is tied to the container's lifetime and is wiped
// on every redeploy — a real incident needed evidence to survive that. DbLogger writes
// into this channel (never blocking/awaiting), DbLogWriterService batches it into the
// database in the background, and RollupService prunes it on the same retention
// window as metrics, so this never grows unbounded.
var dbLogChannel = System.Threading.Channels.Channel.CreateUnbounded<Dashboard.Infrastructure.Logging.AppLogRecord>();
builder.Services.AddSingleton(dbLogChannel.Reader);
builder.Logging.AddProvider(new Dashboard.Infrastructure.Logging.DbLoggerProvider(
    dbLogChannel.Writer, minLevelForApp: LogLevel.Information, minLevelForOther: LogLevel.Warning));
builder.Services.AddHostedService<Dashboard.Infrastructure.Logging.DbLogWriterService>();

builder.Services.AddRazorComponents()
    .AddInteractiveServerComponents();

builder.Services.AddCascadingAuthenticationState();
builder.Services.AddScoped<IdentityRedirectManager>();
builder.Services.AddScoped<AuthenticationStateProvider, IdentityRevalidatingAuthenticationStateProvider>();

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme = IdentityConstants.ApplicationScheme;
    options.DefaultSignInScheme = IdentityConstants.ExternalScheme;
})
.AddIdentityCookies();

var dataProtectionDirectory = Environment.GetEnvironmentVariable("DATAPROTECTION_KEYS_DIR")
    ?? "/data/dataprotection";
try
{
    Directory.CreateDirectory(dataProtectionDirectory);
    builder.Services.AddDataProtection()
        .PersistKeysToFileSystem(new System.IO.DirectoryInfo(dataProtectionDirectory))
        .SetApplicationName("vllm-dashboard");
}
catch
{
    builder.Services.AddDataProtection().SetApplicationName("vllm-dashboard");
}

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

// ---- Metrics / live telemetry wiring --------------------------------------
builder.Services.AddSignalR();
// Applies to every hub, including Blazor Server's own circuit connection: pinging
// more often gives an intermediate router/firewall's idle-connection reaping less
// opportunity to kill a persistent WebSocket that's just sitting quiet between
// events — seen in practice as the whole circuit (and any open hub, e.g. Live
// Traffic) dropping and reconnecting every 20-30s on some home networks, with
// nothing logged server-side since the connection dies in the network path, not
// in the app. Shorter pings don't fix a hard network-level timeout below this
// interval, but they meaningfully narrow the exposure window.
builder.Services.Configure<HubOptions>(o =>
{
    o.KeepAliveInterval = TimeSpan.FromSeconds(5);
    o.ClientTimeoutInterval = TimeSpan.FromSeconds(20);
});

builder.Services.AddHttpClient("metrics", c => c.Timeout = TimeSpan.FromSeconds(5));
// Xenithium's own SSE tick stream (GET /xenithium/v1/events) is a long-lived streaming
// connection, not a one-shot scrape -- same reasoning as "docker-logs" below.
builder.Services.AddHttpClient("xenithium-stream", c => c.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient("docker", c => c.Timeout = TimeSpan.FromSeconds(30));
// Docker's log-follow endpoint is a long-lived streaming connection, not a normal
// request/response call — needs the same infinite timeout as the "proxy" client.
builder.Services.AddHttpClient("docker-logs", c => c.Timeout = Timeout.InfiniteTimeSpan);
// Same story for an image pull: Docker streams progress over one open connection
// until the pull actually finishes, which for a multi-GB image can easily take
// minutes — the general "docker" client's 30s timeout would (and did, in testing)
// kill the request outright while the pull was still genuinely progressing.
builder.Services.AddHttpClient("docker-pull", c => c.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddHttpClient("inference", c => c.Timeout = TimeSpan.FromSeconds(30));
// The supervisor's own admin API (P10a) -- short timeout per call; a real
// deploy taking longer than this is tracked via polling (events?after=),
// never by holding one request open the way docker-pull's streaming calls do.
builder.Services.AddHttpClient("supervisor", c => c.Timeout = TimeSpan.FromSeconds(30));
builder.Services.AddHttpClient("huggingface", c =>
{
    c.Timeout = TimeSpan.FromSeconds(15);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("vLLM-Dashboard/1.0");
});
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IHuggingFaceModelLookup, Dashboard.Application.HuggingFace.HuggingFaceModelLookupService>();
// No client-side timeout: a proxied inference request (in particular a streaming SSE
// chat completion) has no natural fixed duration. Cancellation comes from the actual
// client disconnecting (HttpContext.RequestAborted), not a timer.
builder.Services.AddHttpClient("proxy", c => c.Timeout = Timeout.InfiniteTimeSpan);

// Themed confirm/alert dialogs — scoped, not singleton: each circuit's pending
// dialog (if any) is its own, never shared across users.
builder.Services.AddScoped<Dashboard.Web.Components.Shared.IDialogService, Dashboard.Web.Components.Shared.DialogService>();

// Transient toast notifications — scoped for the same reason as IDialogService.
builder.Services.AddScoped<Dashboard.Web.Components.Shared.IToastService, Dashboard.Web.Components.Shared.ToastService>();

// Singletons (no DB scope captured).
builder.Services.AddSingleton<IConfigStore, ConfigStore>();
builder.Services.AddSingleton<ISampleStore, SampleStore>();
builder.Services.AddSingleton<IMetricsAggregator, Dashboard.Infrastructure.Scrapers.MetricsAggregator>();
builder.Services.AddSingleton<IBroadcastThrottler, Dashboard.Application.Metrics.MetricsBroadcastThrottler>();
builder.Services.AddSingleton<IMetricsService, Dashboard.Application.Metrics.MetricsService>();
builder.Services.AddSingleton<IMetricsSourceFactory, Dashboard.Infrastructure.Scrapers.MetricsSourceFactory>();
builder.Services.AddSingleton<IInferenceProbe, Dashboard.Application.Metrics.InferenceProbeService>();
// Every registered metrics widget (W3): a page asks IMetricsWidgetCatalog for what's
// available instead of hardcoding a list -- adding a widget is a new IMetricsWidgetSource
// class plus one line here, nothing else.
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.ThroughputWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.KvCacheWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.StrataContextUsageWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.TtftPercentileWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.DecodeStepWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.TokensPerStepWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetSource, Dashboard.Web.Metrics.SpecDecodeWidgetSource>();
builder.Services.AddSingleton<Dashboard.Web.Metrics.IMetricsWidgetCatalog, Dashboard.Web.Metrics.MetricsWidgetCatalog>();
// P7: the proxy (observing a real llama.cpp stream) and the poller (scraping /metrics)
// are two producers feeding the same IMetricsService/MetricsHub consumer -- this is the
// proxy-side producer's own broadcaster, needed because Dashboard.Infrastructure and
// Dashboard.Application are sibling projects that don't reference each other.
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IMetricsBroadcaster, Dashboard.Application.Metrics.MetricsBroadcaster>();
builder.Services.AddSingleton<Dashboard.Core.Abstractions.ILlamaCppLiveMetricsPublisher, Dashboard.Infrastructure.Proxy.LlamaCppLiveMetricsPublisher>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Proxy.IModelProxyService, Dashboard.Infrastructure.Proxy.ModelProxyService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Proxy.IInFlightTrafficTracker, Dashboard.Infrastructure.Proxy.InFlightTrafficTracker>();
builder.Services.AddSingleton<IMetricsHistory, MetricsHistory>();

// Neuron map (Overview section): one stream to the vLLM visualizer plugin per watched
// instance, only while a browser is viewing it. Infinite timeout: it is a long-lived SSE read.
builder.Services.Configure<Dashboard.Infrastructure.Visualizer.VisualizerOptions>(builder.Configuration.GetSection("Visualizer"));
builder.Services.AddHttpClient("visualizer", c => c.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.IVisualizerSink, Dashboard.Infrastructure.Visualizer.SignalRVisualizerSink>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.IVisualizerEndpointResolver, Dashboard.Infrastructure.Visualizer.InstanceVisualizerEndpointResolver>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.VisualizerFeedService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.VisualizerControlService>();

// S5.2/S5.8: Strata's expert map -- a poll, not a stream, and its own hub (ExpertHeatHub),
// kept structurally separate from the vLLM activation-map feed above so a frame from one
// can never reach the other's control, even by a shared group name.
builder.Services.Configure<Dashboard.Infrastructure.Visualizer.ExpertHeatOptions>(builder.Configuration.GetSection("ExpertHeat"));
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.IExpertHeatSink, Dashboard.Infrastructure.Visualizer.SignalRExpertHeatSink>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.IExpertHeatEndpointResolver, Dashboard.Infrastructure.Visualizer.InstanceExpertHeatEndpointResolver>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Visualizer.StrataExpertHeatFeedService>();

// Read-only write guard (P12) -- registered before the V2 services below
// since they all depend on it.
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IReadOnlyGuard, Dashboard.Infrastructure.Persistence.V2.ReadOnlyGuard>();
builder.Services.AddHostedService<Dashboard.Infrastructure.Persistence.V2.DatabaseHealthMonitorService>();

// New-schema (V2) service layer (P09b) -- same singleton + per-operation-scope
// pattern as the legacy catalogs above.
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.IServerService, Dashboard.Infrastructure.Persistence.V2.ServerService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.IInstanceService, Dashboard.Infrastructure.Persistence.V2.InstanceService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.IModelService, Dashboard.Infrastructure.Persistence.V2.ModelService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.IRecipeService, Dashboard.Infrastructure.Persistence.V2.RecipeService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.IDeploymentService, Dashboard.Infrastructure.Persistence.V2.DeploymentService>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.IApiKeyService, Dashboard.Infrastructure.Persistence.V2.ApiKeyService>();

// Swap orchestration (P10a).
builder.Services.AddSingleton<Dashboard.Core.Abstractions.ISupervisorClient, Dashboard.Infrastructure.Supervisor.SupervisorClient>();
builder.Services.AddSingleton<Dashboard.Core.Abstractions.ISwapService, Dashboard.Infrastructure.Persistence.V2.SwapService>();

// Event receiver + catch-up (P10b).
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IDeploymentEventApplier, Dashboard.Infrastructure.Persistence.V2.DeploymentEventApplier>();
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.SupervisorEventReceiver>();
builder.Services.AddHostedService<Dashboard.Infrastructure.Persistence.V2.DeploymentCatchUpService>();

// Boot reconcile + degradation (P12).
builder.Services.AddSingleton<Dashboard.Infrastructure.Persistence.V2.BootReconciler>();
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IBootReconciler>(sp => sp.GetRequiredService<Dashboard.Infrastructure.Persistence.V2.BootReconciler>());
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IReconcileActions>(sp => sp.GetRequiredService<Dashboard.Infrastructure.Persistence.V2.BootReconciler>());
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IMinimalDockerClient, Dashboard.Infrastructure.Docker.MinimalDockerClient>();
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IFilesystemBrowser, Dashboard.Infrastructure.Filesystem.LocalFilesystemBrowser>();

// First-run onboarding checklist (P15b).
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IOnboardingService, Dashboard.Infrastructure.Persistence.V2.OnboardingService>();

// Hosted services. Order matters: hosted services start in registration order,
// so the DB initializer (migrations + seed) must start before the metrics
// polling and rollup loops that depend on the schema.
builder.Services.AddHostedService<Dashboard.Web.DbInitializerHostedService>();
builder.Services.AddHostedService<Dashboard.Web.Metrics.InstanceMetricsPollingService>();
builder.Services.AddSingleton<Dashboard.Core.Abstractions.IXenithiumLiveTickCache, Dashboard.Infrastructure.Scrapers.XenithiumLiveTickCache>();
builder.Services.AddHostedService<Dashboard.Web.Metrics.XenithiumLiveTickHostedService>();
builder.Services.AddHostedService<RollupService>();

builder.Services.AddIdentityCore<ApplicationUser>(options =>
{
    options.SignIn.RequireConfirmedAccount = false;
    options.Password.RequiredLength = 6;
    options.Password.RequireNonAlphanumeric = false;
    options.Password.RequireUppercase = false;
    options.Password.RequireLowercase = false;
    options.Password.RequireDigit = false;
})
.AddRoles<IdentityRole>()
.AddEntityFrameworkStores<AppDbContext>()
.AddSignInManager()
.AddDefaultTokenProviders();

builder.Services.AddSingleton<IEmailSender<ApplicationUser>, IdentityNoOpEmailSender>();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseMigrationsEndPoint();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);

app.UseAntiforgery();
app.UseAuthentication();
app.UseAuthorization();
app.UsePendingUserGuard();

app.MapStaticAssets();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.MapHub<MetricsHub>("/metrics-hub").RequireAuthorization();
app.MapHub<Dashboard.Infrastructure.Proxy.TrafficHub>("/traffic-hub").RequireAuthorization();
app.MapHub<Dashboard.Infrastructure.Events.DeploymentHub>("/deployment-hub").RequireAuthorization();
app.MapHub<Dashboard.Infrastructure.Visualizer.VisualizerHub>("/visualizer-hub").RequireAuthorization();
app.MapHub<Dashboard.Infrastructure.Visualizer.ExpertHeatHub>("/expert-heat-hub").RequireAuthorization();

// Supervisor event receiver (P10b) -- machine-to-machine, NOT under /proxy
// and NOT the cookie login (doc 5): it's reachable on the published port
// (unlike the supervisor's own admin API, which only binds 127.0.0.1), so it
// still needs a check -- loopback-only, not RequireAuthorization (the
// dashboard's own cookie auth), since the only caller is ever the supervisor
// running alongside this same host.
app.MapPost("/internal/supervisor-events", async (
    HttpContext context,
    Dashboard.Core.Supervisor.SupervisorPushEvent evt,
    Dashboard.Infrastructure.Persistence.V2.SupervisorEventReceiver receiver) =>
{
    var isLoopback = System.Net.IPAddress.IsLoopback(context.Connection.RemoteIpAddress ?? System.Net.IPAddress.None);
    var result = await receiver.HandleAsync(evt, isLoopback, context.RequestAborted);
    return result switch
    {
        Dashboard.Infrastructure.Persistence.V2.SupervisorEventReceiverResult.Ok => Results.Ok(),
        Dashboard.Infrastructure.Persistence.V2.SupervisorEventReceiverResult.BadRequest => Results.BadRequest(),
        Dashboard.Infrastructure.Persistence.V2.SupervisorEventReceiverResult.NotFound => Results.NotFound(),
        _ => Results.Unauthorized(),
    };
});
app.MapAdditionalIdentityEndpoints();

// Transparent proxy (P11): inference clients hit this stable URL instead of an
// instance's own vLLM address. A thin mirror -- no auto-swap, no idle-unload, no
// preload; a request for a registered-but-not-active model gets a helpful error
// instead of a silent swap (the dashboard asks the supervisor to change what's
// running, via P10a's ISwapService; nothing on this request path ever does).
// Deliberately NOT behind .RequireAuthorization() — this is a machine-to-machine
// endpoint for API clients, not a dashboard page, and they can't do the
// interactive cookie login the rest of this app uses. The route segment is
// always the instance's proxy_slug (invariant: /proxy/<slug>/v1 never changes).
// Gated by an API key instead, but only when Security settings has that turned on
// (off by default, so an existing install isn't locked out on upgrade) -- see
// IConfigStore.RequireApiKey / IApiKeyService.
app.Map("/proxy/{slug}/{**path}", async (
    HttpContext context, string slug, string? path,
    Dashboard.Infrastructure.Proxy.IModelProxyService proxy,
    Dashboard.Core.Abstractions.IConfigStore config,
    Dashboard.Infrastructure.Persistence.V2.IApiKeyService apiKeys) =>
{
    if (config.RequireApiKey)
    {
        var rawKey = ExtractBearerToken(context.Request.Headers.Authorization);
        if (await apiKeys.ValidateAsync(rawKey, context.RequestAborted) is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return;
        }
    }
    await proxy.HandleAsync(context, slug, path ?? "");
});

app.Run();

// Standard OpenAI-client convention (Authorization: Bearer <key>) rather than a
// custom header -- every OpenAI-compatible client already has an "API key" field
// that sends exactly this, so pointing one at /proxy needs no special config.
static string? ExtractBearerToken(Microsoft.Extensions.Primitives.StringValues authHeader)
{
    var value = authHeader.ToString();
    const string prefix = "Bearer ";
    return value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? value[prefix.Length..] : null;
}

/// <summary>Standard ASP.NET Core testing marker -- lets the P13 E2E harness
/// locate this project's own built assembly (<c>typeof(Program).Assembly.Location</c>)
/// to launch it as a real process, rather than hard-coding a relative bin path.
/// No behavior change.</summary>
public partial class Program;
