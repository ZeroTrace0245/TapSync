using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;
using TapSync.Sync;

namespace TapSync.Server;

/// <summary>
/// The line every TapSync device keeps open to the server. Devices send what they changed and
/// ask the server to decide gate taps; the server sends every change to every device.
/// </summary>
public sealed class VenueHub : Hub
{
    private readonly VenueHost _host;
    private readonly ILogger<VenueHub> _log;

    public VenueHub(VenueHost host, ILogger<VenueHub> log)
    {
        _host = host;
        _log = log;
    }

    public override async Task OnConnectedAsync()
    {
        var http = Context.GetHttpContext();
        string? key = http?.Request.Query["access_token"];
        if (string.IsNullOrEmpty(key))
        {
            var auth = http?.Request.Headers.Authorization.ToString() ?? "";
            if (auth.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) key = auth[7..];
        }

        if (!string.Equals(key?.Trim(), _host.Key, StringComparison.OrdinalIgnoreCase))
        {
            _log.LogWarning("Turned away a device at {Address}: wrong venue key", http?.Connection.RemoteIpAddress);
            Context.Abort();
            return;
        }

        string name = http?.Request.Query["device"].ToString() is { Length: > 0 } d ? d : "Unnamed device";
        var address = http?.Connection.RemoteIpAddress;
        string where = address == null ? "?" : System.Net.IPAddress.IsLoopback(address) ? "this PC" : address.MapToIPv4().ToString();
        _host.AddDevice(Context.ConnectionId, new DeviceInfo(name, where, DateTime.Now) { Connection = Context });
        Context.Items["ok"] = true;
        _log.LogInformation("{Device} connected from {Address}", name, http?.Connection.RemoteIpAddress);
        await base.OnConnectedAsync();
        await Clients.All.SendAsync("Devices", _host.Devices.Count);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (_host.RemoveDevice(Context.ConnectionId, out var device))
        {
            _log.LogInformation("{Device} disconnected", device!.Name);
            await Clients.All.SendAsync("Devices", _host.Devices.Count);
        }
        await base.OnDisconnectedAsync(exception);
    }

    private void RequireKey()
    {
        if (!Context.Items.ContainsKey("ok")) throw new HubException("Wrong venue key.");
    }

    /// <summary>Everything the server has, for a device that has just connected.</summary>
    public async Task<SyncDelta> Hello()
    {
        RequireKey();
        await _host.Gate.WaitAsync();
        try
        {
            return _host.Data.Snapshot();
        }
        finally
        {
            _host.Gate.Release();
        }
    }

    /// <summary>A device's own edits: new attendees, check-ins, zone changes, holds and so on.</summary>
    public async Task Push(SyncDelta delta)
    {
        RequireKey();
        delta.Full = false;
        delta.Taps.Clear();
        await _host.Gate.WaitAsync();
        try
        {
            _host.Data.ApplyDelta(delta, markAsSynced: false);
            // Whatever that changed here, everyone gets, the sender included (it's harmless twice).
            var changes = _host.Data.TakeChanges();
            if (!changes.IsEmpty)
            {
                await Clients.All.SendAsync("Changes", changes);
                _host.ScheduleSave();
            }
        }
        finally
        {
            _host.Gate.Release();
        }
    }

    /// <summary>A wristband tapped a gate into a zone. The server applies the zone's rules.</summary>
    public async Task<bool> Tap(string attendeeId, string zoneId, string gate)
    {
        RequireKey();
        await _host.Gate.WaitAsync();
        try
        {
            var attendee = _host.Data.GetAttendee(attendeeId);
            var zone = _host.Data.GetZones().FirstOrDefault(z => z.Id == zoneId);
            if (attendee == null || zone == null) return false;

            var tap = _host.Data.RecordGateTap(attendee, zone, gate);
            await SendTapAsync(tap);
            return tap.Kind == Models.GateTapKind.Entered;
        }
        finally
        {
            _host.Gate.Release();
        }
    }

    /// <summary>A wristband tapped out of the venue.</summary>
    public async Task Exit(string attendeeId, string gate)
    {
        RequireKey();
        await _host.Gate.WaitAsync();
        try
        {
            var attendee = _host.Data.GetAttendee(attendeeId);
            if (attendee == null) return;
            await SendTapAsync(_host.Data.RecordExit(attendee, gate));
        }
        finally
        {
            _host.Gate.Release();
        }
    }

    private async Task SendTapAsync(Models.GateTap tap)
    {
        var changes = _host.Data.TakeChanges();
        changes.Taps.Add(Services.VenueData.ToSyncTap(tap));
        await Clients.All.SendAsync("Changes", changes);
        _host.ScheduleSave();
    }
}
