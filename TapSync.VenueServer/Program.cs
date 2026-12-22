using Microsoft.Extensions.Configuration;
using TapSync.Server;

// The TapSync venue server on its own, for a PC that doesn't need the full app. Then in each
// TapSync app: Settings > Venue server > Connect to a venue server, with an address and the
// venue key printed below. (The app can also host this same server: Settings > Venue server.)

var config = new ConfigurationBuilder()
    .SetBasePath(AppContext.BaseDirectory)
    .AddJsonFile("appsettings.json", optional: true)
    .AddEnvironmentVariables()
    .AddCommandLine(args)
    .Build();

var options = new VenueServerOptions
{
    Port = config.GetValue("Venue:Port", VenueServerOptions.DefaultPort),
    DataFolder = config["Venue:DataFolder"] is { Length: > 0 } folder ? folder : VenueServerOptions.DefaultDataFolder,
    Key = config["Venue:Key"],
};

await using var server = await VenueServer.StartAsync(options, args);

Console.WriteLine();
Console.WriteLine("  TapSync venue server is running.");
Console.WriteLine();
Console.WriteLine("  In each TapSync app, open Settings > Venue server and enter:");
foreach (var address in server.Addresses) Console.WriteLine($"    Address:   {address}");
Console.WriteLine($"    Venue key: {server.Key}");
Console.WriteLine();
Console.WriteLine($"  Status page: {server.LocalAddress}   Data: {server.DataFolder}");
Console.WriteLine("  If other devices can't connect, allow this app through Windows Firewall on private networks.");
Console.WriteLine("  Press Ctrl+C to stop.");
Console.WriteLine();

await server.WaitForShutdownAsync();
