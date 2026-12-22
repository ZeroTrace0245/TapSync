using System;

namespace TapSync.Models
{
    public class AccessLog
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string EventId { get; set; } = string.Empty;
        public string AttendeeId { get; set; } = string.Empty;
        public string Gate { get; set; } = string.Empty;
        public DateTime AccessTime { get; set; } = DateTime.UtcNow;
        public string Status { get; set; } = "Allowed"; // Allowed, Denied, OverrideAllowed
        public string Reason { get; set; } = string.Empty;
        public string? OperatorId { get; set; }

        /// <summary>
        /// What the tap did: "Entered", "Denied" or "Left". Empty for older logs written before
        /// taps recorded where people moved, which replays and reports skip.
        /// </summary>
        public string? Kind { get; set; }

        /// <summary>The zone the attendee was in before the tap; null if they were outside.</summary>
        public string? FromZone { get; set; }

        /// <summary>The zone the tap was for: where they went, or were turned away from. Null for leaving.</summary>
        public string? ToZone { get; set; }
    }
}
