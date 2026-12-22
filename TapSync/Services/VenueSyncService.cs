using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.UI.Dispatching;
using TapSync.Server;
using TapSync.Sync;

namespace TapSync.Services
{
    public enum VenueSyncState
    {
        /// <summary>Not set up: this device works on its own.</summary>
        Off,
        Connecting,
        Connected,
        /// <summary>Set up but the server can't be reached. Changes are kept and sent later.</summary>
        Offline,
        /// <summary>The server turned us away, e.g. the venue key is wrong. Needs a person to fix.</summary>
        Refused,
    }

    /// <summary>
    /// Keeps this device in step with the venue server, and runs that server on this PC when
    /// Settings say so (the PC then connects to its own server like any other device). Every half second it sends whatever
    /// changed here; the server sends back everyone's changes, and gate taps are decided there.
    /// When the server can't be reached the app carries on by itself, and on reconnecting it
    /// first sends what happened in the meantime, then takes the server's full copy.
    /// Everything here runs on the UI thread, like the rest of the data.
    /// </summary>
    public sealed class VenueSyncService : IVenueRemote
    {
        private static VenueSyncService? _instance;

        /// <summary>Create it on the UI thread.</summary>
        public static VenueSyncService Instance => _instance ??= new VenueSyncService();

        private readonly VenueData _data = VenueData.GetInstance();
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
        private readonly DispatcherQueueTimer _pushTimer;
        private readonly DispatcherQueueTimer _retryTimer;
        /// <summary>Changes that failed to send, sent first after reconnecting.</summary>
        private readonly List<SyncDelta> _unsent = new();
        private HubConnection? _connection;
        private int _generation;
        private bool _ready;

        public VenueSyncState State { get; private set; } = VenueSyncState.Off;

        /// <summary>A sentence for the user about the connection.</summary>
        public string StatusText { get; private set; } = "Not connected to a venue server. This device works on its own.";

        /// <summary>Other devices connected to the same server, counting this one.</summary>
        public int DeviceCount { get; private set; }

        public DateTime? LastSynced { get; private set; }

        /// <summary>The last problem taking in changes, for troubleshooting.</summary>
        public Exception? LastError { get; private set; }

        /// <summary>The venue server this app is hosting, when it is.</summary>
        public VenueServer? HostedServer { get; private set; }

        /// <summary>Where a hosted server keeps the event's data and its venue key.</summary>
        public static string HostedDataFolder => System.IO.Path.Combine(AppSettingsService.DataFolder, "Venue server");

        /// <summary>The address this device uses for its server.</summary>
        public string? ServerAddress { get; private set; }

        public event EventHandler? StateChanged;

        /// <summary>Connected and caught up, so gate taps can go to the server.</summary>
        public bool IsConnected => _ready && _connection?.State == HubConnectionState.Connected;

        private VenueSyncService()
        {
            _pushTimer = _ui.CreateTimer();
            _pushTimer.Interval = TimeSpan.FromMilliseconds(500);
            _pushTimer.Tick += (_, _) => PushChanges();

            _retryTimer = _ui.CreateTimer();
            _retryTimer.Interval = TimeSpan.FromSeconds(5);
            _retryTimer.IsRepeating = false;
            _retryTimer.Tick += (_, _) => _ = ConnectAsync(_generation);
        }

        /// <summary>Connect (or disconnect) to match the saved settings.</summary>
        public async Task ApplySettingsAsync()
        {
            await StopAsync();

            var s = _settings.Current;
            string address, key;

            if (s.VenueMode == VenueModes.Host)
            {
                SetState(VenueSyncState.Connecting, $"Starting the venue server on port {s.VenueServerPort}…");
                int generation = _generation;
                try
                {
                    var server = await VenueServer.StartAsync(new VenueServerOptions
                    {
                        Port = s.VenueServerPort,
                        DataFolder = HostedDataFolder,
                        ConfigureLogging = log => log.AddDebug(),
                    });
                    if (generation != _generation)
                    {
                        await server.DisposeAsync();
                        return;
                    }
                    HostedServer = server;
                    server.Host.DevicesChanged += (_, _) => Run(() => StateChanged?.Invoke(this, EventArgs.Empty));
                }
                catch (Exception ex)
                {
                    SetState(VenueSyncState.Refused, PortInUse(ex)
                        ? $"Couldn't start the venue server: port {s.VenueServerPort} is already in use. Choose another port."
                        : $"Couldn't start the venue server: {ex.Message}");
                    return;
                }
                address = HostedServer.LocalAddress;
                key = HostedServer.Key;
            }
            else if (s.VenueMode == VenueModes.Connect && !string.IsNullOrWhiteSpace(s.VenueServerAddress))
            {
                try
                {
                    address = NormaliseAddress(s.VenueServerAddress);
                }
                catch (UriFormatException)
                {
                    SetState(VenueSyncState.Refused, "That server address doesn't look right. Try something like 192.168.1.20:5180.");
                    return;
                }
                key = s.VenueKey?.Trim() ?? "";
            }
            else
            {
                SetState(VenueSyncState.Off, "Not connected to a venue server. This device works on its own.");
                return;
            }

            ServerAddress = address;

            // What this device has now counts as its starting point; edits from here on get sent.
            _data.ResetBaseline();
            _data.Remote = this;
            string device = Uri.EscapeDataString(Environment.MachineName);

            _connection = new HubConnectionBuilder()
                .WithUrl($"{address}/sync?device={device}", o => o.AccessTokenProvider = () => Task.FromResult<string?>(key))
                .WithAutomaticReconnect(new KeepTrying())
                .AddJsonProtocol(o => o.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, SyncJsonContext.Default))
                .Build();
            _connection.ServerTimeout = TimeSpan.FromSeconds(20);

            _connection.On<SyncDelta>("Changes", delta => _ui.TryEnqueue(() =>
            {
                if (!_ready) return; // the full copy is on its way and will include this
                try
                {
                    _data.ApplyDelta(delta);
                    LastSynced = DateTime.Now;
                }
                catch (Exception ex)
                {
                    // Something here couldn't take the change in. Rather than drift apart from
                    // the other devices, fetch the server's full copy again.
                    LastError = ex;
                    System.Diagnostics.Debug.WriteLine($"Couldn't apply changes from the venue server, fetching a full copy: {ex}");
                    _ready = false;
                    StartCatchUp();
                }
            }));
            _connection.On<int>("Devices", count => _ui.TryEnqueue(() =>
            {
                DeviceCount = count;
                if (State == VenueSyncState.Connected) SetState(VenueSyncState.Connected, ConnectedText());
            }));

            _connection.Reconnecting += _ => Run(() =>
            {
                _ready = false;
                SetState(VenueSyncState.Offline, "Lost the venue server. This device carries on by itself and catches up when it's back.");
            });
            _connection.Reconnected += _ => Run(StartCatchUp);
            _connection.Closed += _ => Run(() =>
            {
                _ready = false;
                if (State is VenueSyncState.Off or VenueSyncState.Refused) return;
                SetState(VenueSyncState.Offline, "Can't reach the venue server. This device carries on by itself and catches up when it's back.");
                _retryTimer.Start();
            });

            await ConnectAsync(_generation);
        }

        public async Task StopAsync()
        {
            _generation++;
            _ready = false;
            _pushTimer.Stop();
            _retryTimer.Stop();
            _data.Remote = null;
            _unsent.Clear();
            DeviceCount = 0;

            var old = _connection;
            _connection = null;
            if (old != null)
            {
                try { await old.DisposeAsync(); } catch { /* already gone */ }
            }

            var server = HostedServer;
            HostedServer = null;
            ServerAddress = null;
            if (server != null)
            {
                try { await server.DisposeAsync(); } catch { /* stopping anyway */ }
            }
        }

        /// <summary>The app is closing: make sure a hosted server has saved everything.</summary>
        public void SaveBeforeExit() => HostedServer?.Host.SaveNow();

        /// <summary>Make a new venue key for the hosted server. Other devices need the new one.</summary>
        public string? CreateNewKey()
        {
            if (HostedServer == null) return null;
            var key = HostedServer.Host.CreateKey();
            // Reconnect this PC with the new key too.
            _ = ApplySettingsAsync();
            return key;
        }

        private async Task ConnectAsync(int generation)
        {
            var connection = _connection;
            if (connection == null || generation != _generation) return;

            SetState(VenueSyncState.Connecting, HostedServer != null ? "Starting the venue server…" : $"Connecting to {ServerAddress}…");
            try
            {
                await connection.StartAsync();
                if (generation != _generation) return;
                await CatchUpAsync();
            }
            catch (Exception ex) when (generation == _generation)
            {
                if (IsRefusal(ex))
                {
                    SetState(VenueSyncState.Refused, "The venue server didn't accept this device. Check the venue key.");
                    return;
                }
                SetState(VenueSyncState.Offline, $"Can't reach the venue server ({ShortReason(ex)}). Trying again every few seconds; this device works on its own until then.");
                _retryTimer.Start();
            }
        }

        /// <summary>
        /// After (re)connecting: send what happened here while we were apart, then take the
        /// server's full copy so this device matches it exactly.
        /// </summary>
        private async Task CatchUpAsync()
        {
            var connection = _connection;
            if (connection == null) return;
            int generation = _generation;

            try
            {
                foreach (var delta in _unsent.ToArray())
                {
                    await connection.InvokeAsync("Push", delta);
                    _unsent.Remove(delta);
                }
                var mine = _data.TakeChanges();
                if (!mine.IsEmpty)
                {
                    _unsent.Add(mine);
                    await connection.InvokeAsync("Push", mine);
                    _unsent.Remove(mine);
                }

                var everything = await connection.InvokeAsync<SyncDelta>("Hello");
                if (generation != _generation) return;

                everything.Full = true;
                _data.ApplyDelta(everything);
                _ready = true;
                LastSynced = DateTime.Now;
                _pushTimer.Start();
                SetState(VenueSyncState.Connected, ConnectedText());
            }
            catch (Exception ex) when (generation == _generation)
            {
                if (IsRefusal(ex))
                {
                    SetState(VenueSyncState.Refused, "The venue server didn't accept this device. Check the venue key.");
                    await StopAsync();
                    return;
                }
                SetState(VenueSyncState.Offline, $"Lost the venue server while catching up ({ShortReason(ex)}). Trying again.");
                _retryTimer.Start();
            }
        }

        private void StartCatchUp() => _ = CatchUpAsync();

        /// <summary>Send whatever changed here since last time.</summary>
        private async void PushChanges()
        {
            if (!IsConnected || _connection is not { } connection) return;
            var delta = _data.TakeChanges();
            if (delta.IsEmpty) return;

            _unsent.Add(delta);
            try
            {
                await connection.InvokeAsync("Push", delta);
                _unsent.Remove(delta);
                LastSynced = DateTime.Now;
            }
            catch (Exception ex)
            {
                // Kept in _unsent; it goes first once we're back.
                System.Diagnostics.Debug.WriteLine($"Couldn't send changes to the venue server: {ex.Message}");
            }
        }

        // ------------------------------------------------------------ Gate taps

        public void SendTap(string attendeeId, string zoneId, string gate) =>
            Send("Tap", attendeeId, zoneId, gate);

        public void SendExit(string attendeeId, string gate) =>
            Send("Exit", attendeeId, gate);

        private async void Send(string method, string attendeeId, string arg1, string? arg2 = null)
        {
            try
            {
                if (_connection == null) throw new InvalidOperationException("Not connected");
                if (arg2 == null) await _connection.InvokeAsync(method, attendeeId, arg1);
                else await _connection.InvokeAsync(method, attendeeId, arg1, arg2);
            }
            catch (Exception ex)
            {
                // The server didn't get it: decide here instead, so nobody is stuck at the gate.
                // It reaches the server with everything else once we reconnect.
                System.Diagnostics.Debug.WriteLine($"Gate tap couldn't reach the venue server, decided here: {ex.Message}");
                var remote = _data.Remote;
                _data.Remote = null;
                try
                {
                    var attendee = _data.GetAttendee(attendeeId);
                    if (attendee == null) return;
                    if (method == "Exit") _data.RecordExit(attendee, arg1);
                    else if (_data.GetZones().FirstOrDefault(z => z.Id == arg1) is { } zone) _data.RecordGateTap(attendee, zone, arg2!);
                }
                finally
                {
                    _data.Remote = remote;
                }
            }
        }

        // ------------------------------------------------------------ Helpers

        private string ConnectedText()
        {
            string others = DeviceCount > 1 ? $"{DeviceCount - 1} other device{(DeviceCount == 2 ? "" : "s")} connected" : "no other devices yet";
            return HostedServer != null
                ? $"This PC is the venue server, {others}."
                : $"Connected to {ServerAddress}, {others}.";
        }

        private static bool PortInUse(Exception ex) =>
            ex is System.IO.IOException { InnerException: Microsoft.AspNetCore.Connections.AddressInUseException } ||
            ex.GetType().Name.Contains("AddressInUse") || ex.InnerException?.GetType().Name.Contains("AddressInUse") == true;

        private void SetState(VenueSyncState state, string text)
        {
            State = state;
            StatusText = text;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Do it on the UI thread. Returns a finished task, for SignalR's connection events.</summary>
        private Task Run(Action action)
        {
            _ui.TryEnqueue(() => action());
            return Task.CompletedTask;
        }

        /// <summary>Accepts "192.168.1.20", "192.168.1.20:5180" or a full http address.</summary>
        public static string NormaliseAddress(string address)
        {
            address = address.Trim().TrimEnd('/');
            if (!address.Contains("://")) address = "http://" + address;
            var uri = new Uri(address);
            if (uri.IsDefaultPort && !address.Contains($":{uri.Port}") && uri.Scheme == "http")
            {
                address = $"{uri.Scheme}://{uri.Host}:5180";
            }
            return address;
        }

        private static bool IsRefusal(Exception ex) =>
            ex.Message.Contains("venue key", StringComparison.OrdinalIgnoreCase) ||
            ex.Message.Contains("401") || ex.Message.Contains("403");

        private static string ShortReason(Exception ex) => ex switch
        {
            System.Net.Http.HttpRequestException { InnerException: System.Net.Sockets.SocketException s } => s.SocketErrorCode switch
            {
                System.Net.Sockets.SocketError.ConnectionRefused => "nothing is answering at that address",
                System.Net.Sockets.SocketError.TimedOut => "it didn't answer in time",
                System.Net.Sockets.SocketError.HostNotFound => "that address wasn't found",
                _ => s.Message,
            },
            TaskCanceledException or TimeoutException => "it didn't answer in time",
            _ => ex.Message,
        };

        /// <summary>Never give up reconnecting: quickly at first, then every 10 seconds.</summary>
        private sealed class KeepTrying : IRetryPolicy
        {
            public TimeSpan? NextRetryDelay(RetryContext context) => context.PreviousRetryCount switch
            {
                0 => TimeSpan.Zero,
                1 => TimeSpan.FromSeconds(2),
                2 => TimeSpan.FromSeconds(5),
                _ => TimeSpan.FromSeconds(10),
            };
        }
    }
}
