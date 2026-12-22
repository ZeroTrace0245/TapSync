using System;
using System.Collections.Generic;

namespace TapSync.Models
{
    public class Event
    {
        public string Id { get; set; } = Guid.NewGuid().ToString();
        public string Name { get; set; } = string.Empty;
        public string Venue { get; set; } = string.Empty;
        public DateTime StartDate { get; set; }
        public DateTime EndDate { get; set; }
        public int TotalCapacity { get; set; }
        public string Status { get; set; } = "Planning"; // Planning, Active, Completed, Archived
        public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

        /// <summary>When an evacuation was started (UTC); null when there's none.</summary>
        public DateTime? EvacuationStartedAt { get; set; }

        /// <summary>A short note shown with the evacuation banner, e.g. "Fire alarm, use east exits".</summary>
        public string? EvacuationMessage { get; set; }

        /// <summary>Who started it, for the record.</summary>
        public string? EvacuationStartedBy { get; set; }

        /// <summary>Zones the evacuation put on hold, so ending it only lifts those holds.</summary>
        public List<string> EvacuationHeldZones { get; set; } = new();

        [System.Text.Json.Serialization.JsonIgnore]
        public bool IsEvacuating => EvacuationStartedAt != null;
    }
}
