using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using TapSync.Models;

namespace TapSync.Sync
{
    /// <summary>
    /// What changed in the venue's data, sent between the app and the venue server. Entities are
    /// sent whole and matched by Id, so applying the same change twice does no harm.
    /// </summary>
    public sealed class SyncDelta
    {
        /// <summary>
        /// A complete copy of everything. Anything the receiver has that isn't in it gets deleted,
        /// so every device ends up with exactly the server's data.
        /// </summary>
        public bool Full { get; set; }

        public Event? Event { get; set; }
        public List<Attendee> Attendees { get; set; } = new();
        public List<Credential> Credentials { get; set; } = new();
        public List<Zone> Zones { get; set; } = new();
        public List<StaffMember> Staff { get; set; } = new();
        public List<AccessLog> AccessLogs { get; set; } = new();
        public List<CredentialEvent> CredentialEvents { get; set; } = new();
        public Dictionary<string, RollCallStatus> RollCall { get; set; } = new();

        /// <summary>Removed entities, as "kind:id" (see <see cref="SyncKeys"/>).</summary>
        public List<string> Deleted { get; set; } = new();

        /// <summary>Gate taps the server just decided, so every screen can show them as they happen.</summary>
        public List<SyncTap> Taps { get; set; } = new();

        [JsonIgnore]
        public bool IsEmpty =>
            Event == null && Attendees.Count == 0 && Credentials.Count == 0 && Zones.Count == 0 &&
            Staff.Count == 0 && AccessLogs.Count == 0 && CredentialEvents.Count == 0 &&
            RollCall.Count == 0 && Deleted.Count == 0 && Taps.Count == 0;
    }

    /// <summary>A gate tap on the wire: the attendee by Id rather than the whole record.</summary>
    public sealed record SyncTap(
        DateTime Time,
        string AttendeeId,
        string Gate,
        string? FromZone,
        string? ToZone,
        GateTapKind Kind,
        string Reason);

    /// <summary>Prefixes for <see cref="SyncDelta.Deleted"/> and for change tracking.</summary>
    public static class SyncKeys
    {
        public const string Event = "event:";
        public const string Attendee = "att:";
        public const string Credential = "cred:";
        public const string Zone = "zone:";
        public const string Staff = "staff:";
        public const string AccessLog = "log:";
        public const string CredentialEvent = "cev:";
        public const string RollCall = "rc:";
    }

    /// <summary>
    /// Ahead-of-time JSON for everything that crosses the network, so it still works when the
    /// app is published trimmed.
    /// </summary>
    [JsonSerializable(typeof(SyncDelta))]
    [JsonSerializable(typeof(SyncTap))]
    [JsonSerializable(typeof(Event))]
    [JsonSerializable(typeof(Attendee))]
    [JsonSerializable(typeof(Credential))]
    [JsonSerializable(typeof(Zone))]
    [JsonSerializable(typeof(StaffMember))]
    [JsonSerializable(typeof(string))]
    [JsonSerializable(typeof(bool))]
    [JsonSerializable(typeof(int))]
    public sealed partial class SyncJsonContext : JsonSerializerContext
    {
    }
}
