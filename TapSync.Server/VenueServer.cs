using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using TapSync.Sync;

namespace TapSync.Server;

public sealed class VenueServerOptions
{
    public const int DefaultPort = 5180;

    /// <summary>The port devices connect to.</summary>
    public int Port { get; set; } = DefaultPort;

    /// <summary>Where the event's data and the venue key are kept.</summary>
    public string DataFolder { get; set; } = DefaultDataFolder;

    /// <summary>A fixed venue key; empty to use the saved one (or make one the first time).</summary>
    public string? Key { get; set; }

    /// <summary>Where log lines go; the console by default.</summary>
    public Action<ILoggingBuilder>? ConfigureLogging { get; set; }

    public static string DefaultDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TapSync Server");
}

/// <summary>
/// A running venue server. Start it with <see cref="StartAsync"/>; TapSync devices connect to
/// http://this-pc:port with the venue key. Also serves a small status page at that address.
/// </summary>
public sealed class VenueServer : IAsyncDisposable
{
    private readonly WebApplication _app;

    public VenueHost Host { get; }
    public int Port { get; }
    public string Key => Host.Key;
    public string DataFolder => Host.DataFolder;

    /// <summary>Addresses other devices can use, e.g. http://192.168.1.20:5180.</summary>
    public IReadOnlyList<string> Addresses => LanAddresses().Select(a => $"http://{a}:{Port}").ToList();

    /// <summary>For a device on this same PC.</summary>
    public string LocalAddress => $"http://localhost:{Port}";

    private VenueServer(WebApplication app, VenueHost host, int port)
    {
        _app = app;
        Host = host;
        Port = port;
    }

    /// <summary>Starts listening on every network card. Throws if the port is in use.</summary>
    public static async Task<VenueServer> StartAsync(VenueServerOptions options, string[]? args = null)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args ?? Array.Empty<string>(),
            // Not the hosting app's folder: nothing to serve from disk.
            ContentRootPath = AppContext.BaseDirectory,
        });
        builder.WebHost.UseUrls($"http://0.0.0.0:{options.Port}");

        builder.Logging.ClearProviders();
        if (options.ConfigureLogging != null) options.ConfigureLogging(builder.Logging);
        else builder.Logging.AddSimpleConsole(o => o.SingleLine = true);
        builder.Logging.AddFilter("Microsoft.AspNetCore", LogLevel.Warning);

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<VenueHost>();
        builder.Services.AddSignalR(o =>
            {
                o.MaximumReceiveMessageSize = 16 * 1024 * 1024; // a first sync can carry the whole event
            })
            .AddJsonProtocol(o => o.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, SyncJsonContext.Default));

        var app = builder.Build();
        var host = app.Services.GetRequiredService<VenueHost>();
        app.Lifetime.ApplicationStopping.Register(host.SaveNow);

        app.MapHub<VenueHub>("/sync");
        var server = new VenueServer(app, host, options.Port);
        app.MapGet("/", (HttpContext http) => Results.Content(server.StatusPage(http), "text/html"));

        await app.StartAsync();
        return server;
    }

    public async Task StopAsync()
    {
        await _app.StopAsync();
        Host.SaveNow();
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        await _app.DisposeAsync();
    }

    public Task WaitForShutdownAsync() => HostingAbstractionsHostExtensions.WaitForShutdownAsync(_app);

    // ------------------------------------------------------------ Status page

    private string StatusPage(HttpContext http)
    {
        bool onThisPc = http.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip);
        var data = Host.Data;
        var ev = data.GetCurrentEvent();
        var devices = Host.Devices.Values.OrderBy(d => d.ConnectedAt).ToList();
        string Esc(string s) => WebUtility.HtmlEncode(s);

        var addresses = string.Join("", Addresses.Select(a => $"<li><code>{Esc(a)}</code></li>"));
        var deviceRows = devices.Count == 0
            ? "<li class=muted>No devices connected yet.</li>"
            : string.Join("", devices.Select(d => $"<li>{Esc(d.Name)} <span class=muted>· {Esc(d.Address)} · since {d.ConnectedAt:t}</span></li>"));
        var key = onThisPc
            ? $"<code class=key>{Esc(Host.Key)}</code>"
            : "<span class=muted>Shown only on the server PC itself.</span>";
        var held = data.GetZones().Where(z => z.EntriesHeld).Select(z => z.Name).ToList();

        return $$"""
            <!doctype html>
            <html lang="en"><head><meta charset="utf-8"><meta http-equiv="refresh" content="5">
            <meta name="viewport" content="width=device-width, initial-scale=1">
            <title>TapSync venue server</title>
            <style>
              body { font-family: "Segoe UI Variable", "Segoe UI", sans-serif; background:#0b1120; color:#e2e8f0; margin:0; padding:40px; }
              main { max-width:760px; margin:auto; }
              h1 { font-weight:600; margin:0 0 4px; } .muted { color:#94a3b8; }
              .card { background:#111a2e; border:1px solid #1e293b; border-radius:12px; padding:20px 24px; margin-top:16px; }
              h2 { font-size:15px; margin:0 0 10px; color:#cbd5e1; font-weight:600; }
              code { background:#1e293b; padding:2px 8px; border-radius:6px; font-size:15px; }
              .key { font-size:22px; letter-spacing:2px; padding:6px 12px; }
              ul { margin:0; padding-left:20px; line-height:1.9; }
              .dot { display:inline-block; width:10px; height:10px; border-radius:50%; background:#22c55e; margin-right:8px; }
            </style></head>
            <body><main>
              <h1><span class="dot"></span>TapSync venue server</h1>
              <div class="muted">{{Esc(ev.Name)}} · running since {{Host.StartedAt:t}}</div>
              <div class="card"><h2>Connect a TapSync device</h2>
                <p class="muted">In TapSync, open Settings &gt; Venue server, choose "Connect to a venue server" and enter one of these addresses and the venue key.</p>
                <ul>{{addresses}}</ul>
                <p>Venue key: {{key}}</p></div>
              <div class="card"><h2>Connected devices ({{devices.Count}})</h2><ul>{{deviceRows}}</ul></div>
              <div class="card"><h2>The event</h2><ul>
                <li>{{data.GetAllAttendees().Count()}} attendees, {{data.GetPeopleInside().Count}} inside now</li>
                <li>{{data.GetZones().Count}} zones{{(held.Count > 0 ? ", entries on hold at " + Esc(string.Join(", ", held)) : "")}}</li>
                <li>Saved in <code>{{Esc(Host.DataFolder)}}</code></li></ul></div>
            </main></body></html>
            """;
    }

    /// <summary>This PC's addresses on the local network (IPv4), or "localhost" if it has none.</summary>
    public static IEnumerable<string> LanAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Where(a => a.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a.Address))
            .Select(a => a.Address.ToString())
            .Distinct()
            .DefaultIfEmpty("localhost");
}
