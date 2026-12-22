using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using TapSync.Services;
using TapSync.Sync;

namespace TapSync.Server;

/// <summary>
/// Owns the venue's data on the server: loads it at start, saves it shortly after every change,
/// and makes sure only one change is worked on at a time so every device sees them in the same order.
/// </summary>
public sealed class VenueHost : IDisposable
{
    private readonly ILogger<VenueHost> _log;
    private readonly string _dataFile;
    private readonly string _keyFile;
    private readonly Timer _saveTimer;
    private bool _unsaved;

    /// <summary>The server's own copy of the data, separate from any app hosting it.</summary>
    public VenueData Data { get; } = new();

    /// <summary>One change at a time.</summary>
    public SemaphoreSlim Gate { get; } = new(1, 1);

    public string DataFolder { get; }

    /// <summary>Devices must give this to connect, so not just anyone on the venue Wi-Fi can.</summary>
    public string Key { get; private set; }

    /// <summary>Connected devices by connection id.</summary>
    public ConcurrentDictionary<string, DeviceInfo> Devices { get; } = new();

    /// <summary>Raised (on a background thread) when a device connects or disconnects.</summary>
    public event EventHandler? DevicesChanged;

    public DateTime StartedAt { get; } = DateTime.Now;

    public VenueHost(VenueServerOptions options, ILogger<VenueHost> log)
    {
        _log = log;
        DataFolder = options.DataFolder;
        Directory.CreateDirectory(DataFolder);
        _dataFile = Path.Combine(DataFolder, "venue.json");
        _keyFile = Path.Combine(DataFolder, "venue-key.txt");

        Key = LoadOrCreateKey(options.Key);
        Load();
        _saveTimer = new Timer(_ => SaveNow(), null, Timeout.Infinite, Timeout.Infinite);
    }

    // ------------------------------------------------------------ Venue key

    /// <summary>The key saved in a data folder, if a server has run there before.</summary>
    public static string? ReadSavedKey(string dataFolder)
    {
        var file = Path.Combine(dataFolder, "venue-key.txt");
        return File.Exists(file) && File.ReadAllText(file).Trim() is { Length: > 0 } key ? key : null;
    }

    private string LoadOrCreateKey(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured)) return configured.Trim();
        return ReadSavedKey(DataFolder) ?? CreateKey();
    }

    /// <summary>
    /// A new random key. Every connected device is disconnected and must be given the new key,
    /// so use it if the old one got out.
    /// </summary>
    public string CreateKey()
    {
        // Easy to read out and type: no 0/O or 1/I.
        const string letters = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        Key = string.Join("-", Enumerable.Range(0, 3).Select(_ =>
            new string(Enumerable.Range(0, 4).Select(_ => letters[RandomNumberGenerator.GetInt32(letters.Length)]).ToArray())));
        File.WriteAllText(_keyFile, Key);

        foreach (var device in Devices.Values) device.Connection?.Abort();
        return Key;
    }

    // ------------------------------------------------------------ Devices

    internal void AddDevice(string connectionId, DeviceInfo device)
    {
        Devices[connectionId] = device;
        DevicesChanged?.Invoke(this, EventArgs.Empty);
    }

    internal bool RemoveDevice(string connectionId, out DeviceInfo? device)
    {
        bool removed = Devices.TryRemove(connectionId, out device);
        if (removed) DevicesChanged?.Invoke(this, EventArgs.Empty);
        return removed;
    }

    // ------------------------------------------------------------ Saving

    private void Load()
    {
        if (File.Exists(_dataFile))
        {
            try
            {
                var snapshot = JsonSerializer.Deserialize(File.ReadAllText(_dataFile), SyncJsonContext.Default.SyncDelta);
                if (snapshot != null)
                {
                    snapshot.Full = true;
                    Data.ApplyDelta(snapshot);
                    _log.LogInformation("Loaded the venue's data from {File}", _dataFile);
                }
            }
            catch (Exception ex)
            {
                // Keep the broken file for a person to look at, and start from the sample data.
                var aside = _dataFile + $".broken-{DateTime.Now:yyyyMMdd-HHmmss}";
                File.Move(_dataFile, aside);
                _log.LogError(ex, "Couldn't read {File}; moved it to {Aside} and started with sample data", _dataFile, aside);
            }
        }
        else
        {
            _log.LogInformation("No saved data yet: starting with the sample event. It's saved to {File}", _dataFile);
        }
        Data.ResetBaseline();
    }

    /// <summary>Save a couple of seconds after the last change, not on every gate tap.</summary>
    public void ScheduleSave()
    {
        _unsaved = true;
        _saveTimer.Change(TimeSpan.FromSeconds(2), Timeout.InfiniteTimeSpan);
    }

    public void SaveNow()
    {
        if (!_unsaved) return;
        Gate.Wait();
        try
        {
            var json = JsonSerializer.Serialize(Data.Snapshot(), SyncJsonContext.Default.SyncDelta);
            var temp = _dataFile + ".tmp";
            File.WriteAllText(temp, json);
            File.Move(temp, _dataFile, overwrite: true);
            _unsaved = false;
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "Couldn't save the venue's data");
        }
        finally
        {
            Gate.Release();
        }
    }

    public void Dispose()
    {
        _saveTimer.Dispose();
        SaveNow();
    }
}

/// <summary>A connected TapSync device.</summary>
public sealed record DeviceInfo(string Name, string Address, DateTime ConnectedAt)
{
    /// <summary>To disconnect it when the venue key changes.</summary>
    internal HubCallerContext? Connection { get; init; }
}
