using System;

namespace TapSync.Models
{
    public enum GateTapKind
    {
        /// <summary>Allowed in: the attendee is now in <see cref="GateTap.ToZone"/>.</summary>
        Entered,
        /// <summary>Refused by the zone's rules; the attendee stays where they were.</summary>
        Denied,
        /// <summary>Tapped out at an exit: the attendee has left the venue.</summary>
        Left
    }

    /// <summary>One wristband tap at a gate, as shown on the live heatmap.</summary>
    public sealed record GateTap(
        DateTime Time,
        Attendee Attendee,
        string Gate,
        string? FromZone,
        string? ToZone,
        GateTapKind Kind,
        string Reason);
}
