using System;
using System.Collections.Generic;
using System.Linq;
using TapSync.Models;

namespace TapSync.Services
{
    /// <summary>Where everyone was at one moment, as rebuilt from the access log.</summary>
    public sealed class VenueMoment
    {
        public DateTime Time { get; init; }

        /// <summary>Attendee ids in each zone at that moment.</summary>
        public required Dictionary<string, List<string>> PeopleByZone { get; init; }

        /// <summary>Moves between zones in the 10 minutes before, busiest first.</summary>
        public required IReadOnlyList<(string From, string To, int Count)> Flows { get; init; }

        /// <summary>Taps turned away in the 10 minutes before.</summary>
        public int TurnedAway { get; init; }

        public int Count(string zone) => PeopleByZone.TryGetValue(zone, out var ids) ? ids.Count : 0;
    }

    /// <summary>How one zone did over the whole event, for the peak report.</summary>
    public sealed class ZoneReport
    {
        public required string Zone { get; init; }
        public int Limit { get; init; }
        public int PeakInside { get; set; }
        public DateTime? PeakTime { get; set; }
        public int Entries { get; set; }
        public int TurnedAway { get; set; }
        public int Visits { get; set; }
        public double TotalStayMinutes { get; set; }
        public Dictionary<string, int> TurnedAwayReasons { get; } = new();

        /// <summary>Average stay of people who came in and later moved on or left; null if nobody has yet.</summary>
        public double? AverageStayMinutes => Visits > 0 ? TotalStayMinutes / Visits : null;

        public string? TopReason => TurnedAwayReasons.Count == 0 ? null
            : TurnedAwayReasons.OrderByDescending(r => r.Value).First().Key;
    }

    /// <summary>
    /// Rebuilds the past from the access log. Every gate tap records which zone someone came from
    /// and went to, so starting from where everyone is now and undoing taps one by one gives where
    /// they were at any earlier moment. People placed without a tap (the demo crowd, manual
    /// check-ins) count as having been there from the start.
    /// </summary>
    public sealed class VenueHistory
    {
        private static readonly TimeSpan RecentWindow = TimeSpan.FromMinutes(10);

        private readonly List<AccessLog> _logs;
        private readonly Dictionary<string, string> _start; // attendee id → zone, before the first tap

        /// <summary>The first and last tap in the log, in UTC. Equal when there are none.</summary>
        public DateTime From { get; }
        public DateTime To { get; }

        public bool IsEmpty => _logs.Count == 0;
        public int TapCount => _logs.Count;

        public VenueHistory(VenueData data)
        {
            var ev = data.GetCurrentEvent();
            _logs = data.GetAccessLogs(ev.Id)
                        .Where(l => !string.IsNullOrEmpty(l.Kind))
                        .OrderBy(l => l.AccessTime)
                        .ToList();

            // Now, then undo every tap backwards to get the starting positions.
            _start = data.GetAllAttendees()
                         .Where(a => a.CheckInStatus == "CheckedIn" && a.CurrentZone != null)
                         .ToDictionary(a => a.Id, a => a.CurrentZone!);
            for (int i = _logs.Count - 1; i >= 0; i--)
            {
                var log = _logs[i];
                if (log.Kind == nameof(GateTapKind.Denied)) continue;
                if (log.FromZone != null) _start[log.AttendeeId] = log.FromZone;
                else _start.Remove(log.AttendeeId);
            }

            From = _logs.Count > 0 ? _logs[0].AccessTime : DateTime.UtcNow;
            To = _logs.Count > 0 ? _logs[^1].AccessTime : From;
        }

        /// <summary>Where everyone was at <paramref name="utc"/>.</summary>
        public VenueMoment At(DateTime utc)
        {
            var where = new Dictionary<string, string>(_start);
            var since = utc - RecentWindow;
            var flows = new Dictionary<(string, string), int>();
            int denied = 0;

            foreach (var log in _logs)
            {
                if (log.AccessTime > utc) break;
                bool recent = log.AccessTime >= since;

                if (log.Kind == nameof(GateTapKind.Denied))
                {
                    if (recent) denied++;
                    continue;
                }
                if (log.ToZone != null) where[log.AttendeeId] = log.ToZone;
                else where.Remove(log.AttendeeId);

                if (recent && log.FromZone != null && log.ToZone != null && log.FromZone != log.ToZone)
                {
                    var key = (log.FromZone, log.ToZone);
                    flows[key] = flows.TryGetValue(key, out var n) ? n + 1 : 1;
                }
            }

            return new VenueMoment
            {
                Time = utc,
                PeopleByZone = where.GroupBy(p => p.Value).ToDictionary(g => g.Key, g => g.Select(p => p.Key).ToList()),
                Flows = flows.Select(f => (f.Key.Item1, f.Key.Item2, f.Value)).OrderByDescending(f => f.Value).ToList(),
                TurnedAway = denied
            };
        }

        /// <summary>
        /// Each zone's busiest moment, entries, people turned away and how long people stayed,
        /// over the whole log. Zones that have since been removed are included too.
        /// </summary>
        public IReadOnlyList<ZoneReport> Report(IReadOnlyList<Zone> zones)
        {
            var reports = zones.ToDictionary(z => z.Name, z => new ZoneReport { Zone = z.Name, Limit = z.MaxOccupancy });
            ZoneReport For(string zone) =>
                reports.TryGetValue(zone, out var r) ? r : reports[zone] = new ZoneReport { Zone = zone };

            var where = new Dictionary<string, string>(_start);
            var arrived = new Dictionary<string, DateTime>(); // when each person came into their zone, if seen
            var counts = where.Values.GroupBy(z => z).ToDictionary(g => g.Key, g => g.Count());
            foreach (var (zone, count) in counts)
            {
                var r = For(zone);
                r.PeakInside = count;
                r.PeakTime = _logs.Count > 0 ? _logs[0].AccessTime : null;
            }

            foreach (var log in _logs)
            {
                if (log.Kind == nameof(GateTapKind.Denied))
                {
                    if (log.ToZone == null) continue;
                    var r = For(log.ToZone);
                    r.TurnedAway++;
                    string reason = string.IsNullOrWhiteSpace(log.Reason) ? "No reason given" : log.Reason;
                    r.TurnedAwayReasons[reason] = r.TurnedAwayReasons.TryGetValue(reason, out var n) ? n + 1 : 1;
                    continue;
                }

                // Leaving the old zone.
                if (where.TryGetValue(log.AttendeeId, out var old))
                {
                    counts[old] = Math.Max(0, (counts.TryGetValue(old, out var c) ? c : 0) - 1);
                    if (arrived.TryGetValue(log.AttendeeId, out var since))
                    {
                        var r = For(old);
                        r.Visits++;
                        r.TotalStayMinutes += (log.AccessTime - since).TotalMinutes;
                    }
                }
                arrived.Remove(log.AttendeeId);
                where.Remove(log.AttendeeId);

                // Arriving in the new one.
                if (log.ToZone != null)
                {
                    where[log.AttendeeId] = log.ToZone;
                    arrived[log.AttendeeId] = log.AccessTime;
                    int now = counts[log.ToZone] = (counts.TryGetValue(log.ToZone, out var c) ? c : 0) + 1;
                    var r = For(log.ToZone);
                    r.Entries++;
                    if (now > r.PeakInside)
                    {
                        r.PeakInside = now;
                        r.PeakTime = log.AccessTime;
                    }
                }
            }

            var order = zones.Select((z, i) => (z.Name, i)).ToDictionary(p => p.Name, p => p.i);
            return reports.Values.OrderBy(r => order.TryGetValue(r.Zone, out var i) ? i : int.MaxValue)
                                 .ThenBy(r => r.Zone)
                                 .ToList();
        }
    }
}
