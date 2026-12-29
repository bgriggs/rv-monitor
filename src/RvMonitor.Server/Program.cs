using System.Text.Json;
using System.Text.RegularExpressions;
using RvMonitor.Server.Api;
using RvMonitor.Server.Commands;
using RvMonitor.Server.Options;
using RvMonitor.Server.Panel;
using RvMonitor.Server.Sources;
using RvMonitor.Server.Sources.Controllers;
using RvMonitor.Server.Sources.DieselHeater;
using RvMonitor.Server.Sources.EnergyMonitor;
using RvMonitor.Server.Sources.Victron;
using RvMonitor.Server.State;

var builder = WebApplication.CreateBuilder(args);

builder.Services.Configure<SourcesOptions>(builder.Configuration.GetSection(SourcesOptions.Section));
var sources = builder.Configuration.GetSection(SourcesOptions.Section).Get<SourcesOptions>() ?? new SourcesOptions();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHttpClient();
builder.Services.AddSingleton<SourceStatusTracker>();
builder.Services.AddSingleton<VictronCache>();
builder.Services.AddSingleton<StateComposer>();
builder.Services.AddSingleton<StateBroadcaster>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<StateBroadcaster>());

// The sources are always registered so the composer can read them; in mock mode none of them is started,
// so they simply contribute nothing and every section renders its empty state.
builder.Services.AddSingleton<VictronSource>();
builder.Services.AddSingleton<CirculateSource>();
builder.Services.AddSingleton<TankHeatSource>();
builder.Services.AddSingleton<FuelPumpSource>();
builder.Services.AddSingleton<DieselHeaterSource>();

if (sources.Mock)
{
    builder.Services.AddHostedService<MockVictronLoader>();
}
else
{
    builder.Services.AddHostedService(sp => sp.GetRequiredService<VictronSource>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<CirculateSource>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<TankHeatSource>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<FuelPumpSource>());
    builder.Services.AddHostedService(sp => sp.GetRequiredService<DieselHeaterSource>());
    builder.Services.AddHostedService<EnergyMonitorSource>();
}

// The wall tablet. It self-disables when it has not been configured, so it is registered either way.
builder.Services.Configure<PanelOptions>(builder.Configuration.GetSection(PanelOptions.Section));
// Its own client with the logging taken off: Fully Kiosk takes its Remote Admin password in the query
// string, and the factory's default handler writes the whole URI to the journal at Information.
builder.Services.AddHttpClient(FullyKioskClient.HttpClientName).RemoveAllLoggers();
builder.Services.AddSingleton<FullyKioskClient>();
builder.Services.AddSingleton<PanelWakeStore>();
builder.Services.AddHostedService<PanelWakeService>();

builder.Services.AddSingleton<CommandAuditLog>();
builder.Services.AddSingleton<CommandService>();
if (!sources.Mock)
{
    builder.Services.AddHostedService<FuelPumpRunLimiter>();
}

builder.Services.AddSignalR()
    .AddJsonProtocol(o => o.PayloadSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);
builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase);

// The Angular dev server runs on another origin; in production the app is served from this host.
const string DevCors = "dev";
builder.Services.AddCors(o => o.AddPolicy(DevCors, policy => policy
    .WithOrigins("http://localhost:4200", "http://127.0.0.1:4200")
    .AllowAnyHeader()
    .AllowAnyMethod()
    .AllowCredentials()));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseCors(DevCors);
}

// index.html names the hashed bundles, so a browser holding a stale copy of it is pinned to a build that
// no longer exists on the server — and reloading cannot fix that, because the reload is served from the
// same cache. Without a Cache-Control header browsers cache it heuristically, which on a wall panel means
// showing last month's UI indefinitely. The fingerprinted files never change under their own name, so
// they are the opposite case and can be kept forever.
var staticFiles = new StaticFileOptions
{
    OnPrepareResponse = context => context.Context.Response.Headers.CacheControl =
        ContentHashed().IsMatch(context.File.Name) ? "public, max-age=31536000, immutable" : "no-cache",
};

app.UseDefaultFiles();
app.UseStaticFiles(staticFiles);

app.MapGet("/api/state", (StateBroadcaster broadcaster) => broadcaster.Snapshot());
app.MapGet("/api/health", (StateBroadcaster broadcaster) => broadcaster.Snapshot().Sources);
app.MapCommands();
app.MapHub<StateHub>("/hub/state");

// A mistyped API path should say so, not quietly return the SPA shell with a 200.
app.Map("/api/{**rest}", () => Results.NotFound());

// Any other unknown path belongs to the Angular router.
app.MapFallbackToFile("index.html", staticFiles);

app.Run();

/// <summary>Exposed so the integration tests can spin the host up.</summary>
public partial class Program
{
    /// <summary>
    /// Angular fingerprints its output as name-HASH.js and name-HASH.css. Everything else — index.html,
    /// the self-hosted fonts, the favicon — keeps its name across builds and so has to be revalidated.
    /// </summary>
    [GeneratedRegex(@"-[A-Za-z0-9_-]{8}\.(js|css)$", RegexOptions.IgnoreCase)]
    private static partial Regex ContentHashed();
}
