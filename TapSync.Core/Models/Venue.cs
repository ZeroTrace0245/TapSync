using System;
using System.Collections.Generic;

namespace TapSync.Models
{
    /// <summary>An area of the venue with its own gates and entry rules.</summary>
    public class Zone
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public List<string> Gates { get; set; } = new();

        /// <summary>Attendee categories allowed in: General, VIP, Staff, Press.</summary>
        public HashSet<string> AllowedCategories { get; set; } = new();

        /// <summary>Maximum people inside at once; 0 means no limit.</summary>
        public int MaxOccupancy { get; set; }

        public bool AllowReentry { get; set; } = true;

        /// <summary>Daily opening window; both null means open all day.</summary>
        public TimeSpan? OpenFrom { get; set; }
        public TimeSpan? OpenUntil { get; set; }

        /// <summary>
        /// Set from the heatmap when a zone is too full: its gates turn everyone away until
        /// entries are resumed. People already inside can still leave.
        /// </summary>
        public bool EntriesHeld { get; set; }

        public bool HasTimeWindow => OpenFrom.HasValue && OpenUntil.HasValue;

        public bool IsOpenAt(TimeSpan time)
        {
            if (!HasTimeWindow) return true;
            var from = OpenFrom!.Value;
            var until = OpenUntil!.Value;
            // A window like 22:00–02:00 crosses midnight.
            return from <= until ? time >= from && time < until : time >= from || time < until;
        }
    }

    public static class StaffRoles
    {
        public const string Organizer = "Organizer";
        public const string Supervisor = "Supervisor";
        public const string GateStaff = "Gate Staff";

        public static readonly string[] All = { Organizer, Supervisor, GateStaff };
    }

    public class StaffMember
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string FullName { get; set; } = string.Empty;
        public string Email { get; set; } = string.Empty;
        public string Role { get; set; } = StaffRoles.GateStaff;
        public bool IsActive { get; set; } = true;
    }

    /// <summary>One entry in an attendee's credential history.</summary>
    public class CredentialEvent
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string AttendeeId { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty; // Encoded, Verified, Verify failed, Revoked, Replaced
        public string CredentialCode { get; set; } = string.Empty;
        public DateTime Time { get; set; } = DateTime.Now;
        public string Note { get; set; } = string.Empty;
    }

    public enum RollCallStatus
    {
        Unaccounted,
        AccountedFor,
        Missing
    }
}
