using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using TapSync.Models;

namespace TapSync.Services
{
    public enum ZoneAlertLevel { FillingFast = 1, NearlyFull = 2, Full = 3 }

    /// <summary>A crowd warning about one zone, shown above the heatmap.</summary>
    public sealed class ZoneAlert
    {
        public required string ZoneName { get; init; }
        public ZoneAlertLevel Level { get; set; }
        public string Title { get; set; } = "";
        public string Message { get; set; } = "";
        /// <summary>Closed by the user; it comes back only if things get worse.</summary>
        public bool Dismissed { get; set; }
    }

    /// <summary>How fast a zone is filling or emptying, worked out from the last few minutes.</summary>
    public readonly record struct ZoneTrend(double? PerMinute, double? MinutesToFull);

    /// <summary>A gate whose reader has gone quiet while the rest of the venue is busy.</summary>
    public sealed record QuietGate(string Gate, string Zone, DateTime LastTap, bool NeverTapped)
    {
        public double QuietMinutes => (DateTime.Now - LastTap).TotalMinutes;
    }

    /// <summary>People who moved from one zone to another in the last few minutes.</summary>
    public readonly record struct ZoneFlow(string From, string To, int Count);

    /// <summary>
    /// Keeps an eye on the crowd in the background: how fast each zone is filling, where people are
    /// moving, and which zones need attention. It listens to the same gate taps as the heatmap,
    /// so it works the same for simulated taps and real readers.
    /// </summary>
    public sealed class CrowdWatchService
    {
        /// <summary>How far back fill rates look.</summary>
        public static readonly TimeSpan TrendWindow = TimeSpan.FromMinutes(3);

        /// <summary>How far back movement arrows look.</summary>
        public static readonly TimeSpan FlowWindow = TimeSpan.FromMinutes(10);

        /// <summary>Warn when a zone will be full within this many minutes.</summary>
        public const double FillingFastMinutes = 5;

        private static CrowdWatchService? _instance;

        /// <summary>Create it from the UI thread: its timer runs there.</summary>
        public static CrowdWatchService Instance => _instance ??= new CrowdWatchService();

        private readonly VenueData _data = VenueData.GetInstance();
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly Dictionary<string, List<(DateTime Time, int Count)>> _samples = new();
        private readonly List<(DateTime Time, string From, string To)> _moves = new();
        private readonly Dictionary<string, ZoneAlert> _alerts = new();
        private readonly DispatcherQueueTimer _timer;
        private int _viewers;
        private int _lastTotal;

        // Gate health
        private readonly Dictionary<string, DateTime> _lastTapAtGate = new();
        private readonly HashSet<string> _dismissedGates = new();
        private readonly DateTime _watchStarted = DateTime.Now;
        private DateTime? _lastAnyTap;
        private DateTime? _busySince; // start of the current run of taps without a long lull
        private List<QuietGate> _quietGates = new();

        /// <summary>Raised on the UI thread when a gate goes quiet or starts tapping again.</summary>
        public event EventHandler? GateHealthChanged;

        /// <summary>Raised on the UI thread when an alert appears, changes or goes away.</summary>
        public event EventHandler? AlertsChanged;

        private CrowdWatchService()
        {
            _lastTotal = Counts().Values.Sum();
            SeedGateTimes();
            _data.GateTapped += (_, tap) =>
            {
                var now = DateTime.Now;
                NoteTap(tap.Gate, now);
                if (_dismissedGates.Remove(tap.Gate) | _quietGates.Any(g => g.Gate == tap.Gate)) CheckGates();
                var counts = Counts();
                _lastTotal = counts.Values.Sum();
                if (tap.FromZone != null) AddSample(tap.FromZone, now, counts);
                if (tap.ToZone != null) AddSample(tap.ToZone, now, counts);
                if (tap.Kind == GateTapKind.Entered && tap.FromZone != null && tap.ToZone != null && tap.FromZone != tap.ToZone)
                {
                    _moves.Add((now, tap.FromZone, tap.ToZone));
                }
            };
            _data.DataChanged += (_, _) =>
            {
                // People added or removed in bulk (the demo crowd, an import) aren't anyone
                // walking through a gate, so start the rates afresh rather than read it as a rush.
                int total = Counts().Values.Sum();
                if (Math.Abs(total - _lastTotal) > 5)
                {
                    _samples.Clear();
                    _moves.Clear();
                }
                _lastTotal = total;
                Check();
            };

            _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _timer.Interval = TimeSpan.FromSeconds(2);
            _timer.Tick += (_, _) =>
            {
                var now = DateTime.Now;
                var counts = Counts();
                foreach (var zone in _data.GetZones()) AddSample(zone.Name, now, counts);
                Prune(now);
                Check();
                CheckGates();
            };
            _timer.Start();
        }

        /// <summary>
        /// A heatmap on screen. Alert sounds only play while someone is looking at one, so the
        /// app doesn't beep at nobody.
        /// </summary>
        public void AddViewer() => _viewers++;
        public void RemoveViewer() => _viewers = Math.Max(0, _viewers - 1);

        // ------------------------------------------------------------ Trends

        private Dictionary<string, int> Counts() =>
            _data.GetPeopleByZone().ToDictionary(p => p.Key, p => p.Value.Count);

        private void AddSample(string zone, DateTime now, Dictionary<string, int> counts)
        {
            if (!_samples.TryGetValue(zone, out var list)) _samples[zone] = list = new();
            list.Add((now, counts.TryGetValue(zone, out var c) ? c : 0));
        }

        private void Prune(DateTime now)
        {
            foreach (var list in _samples.Values)
            {
                list.RemoveAll(s => now - s.Time > TrendWindow);
            }
            _moves.RemoveAll(m => now - m.Time > FlowWindow);
        }

        /// <summary>
        /// People per minute going in (positive) or out (negative) over the last few minutes, and
        /// when the zone will be full at that rate. Unknown until there's 45 seconds of history.
        /// </summary>
        public ZoneTrend GetTrend(Zone zone)
        {
            if (!_samples.TryGetValue(zone.Name, out var list) || list.Count < 2) return default;

            var now = DateTime.Now;
            var oldest = list.FirstOrDefault(s => now - s.Time <= TrendWindow);
            var newest = list[^1];
            double minutes = (newest.Time - oldest.Time).TotalMinutes;
            if (minutes < 0.75) return default;

            double perMinute = (newest.Count - oldest.Count) / minutes;
            double? toFull = null;
            if (zone.MaxOccupancy > 0 && perMinute > 0.2)
            {
                toFull = Math.Max(0, (zone.MaxOccupancy - newest.Count) / perMinute);
            }
            return new ZoneTrend(perMinute, toFull);
        }

        /// <summary>Moves between zones in the last 10 minutes, busiest first.</summary>
        public IReadOnlyList<ZoneFlow> GetFlows() =>
            _moves.GroupBy(m => (m.From, m.To))
                  .Select(g => new ZoneFlow(g.Key.From, g.Key.To, g.Count()))
                  .OrderByDescending(f => f.Count)
                  .ToList();

        // ------------------------------------------------------------ Alerts

        /// <summary>Alerts the user hasn't closed, most serious first.</summary>
        public IReadOnlyList<ZoneAlert> ActiveAlerts =>
            _alerts.Values.Where(a => !a.Dismissed).OrderByDescending(a => a.Level).ThenBy(a => a.ZoneName).ToList();

        public void Dismiss(string zoneName)
        {
            if (_alerts.TryGetValue(zoneName, out var alert) && !alert.Dismissed)
            {
                alert.Dismissed = true;
                AlertsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        /// <summary>Looks at every zone and raises, updates or clears its alert.</summary>
        public void Check()
        {
            bool changed = false, louder = false;
            var counts = Counts();
            var now = DateTime.Now.TimeOfDay;
            var zones = _data.GetZones();

            foreach (var name in _alerts.Keys.Where(n => zones.All(z => z.Name != n)).ToList())
            {
                _alerts.Remove(name);
                changed = true;
            }

            foreach (var zone in zones)
            {
                int inside = counts.TryGetValue(zone.Name, out var c) ? c : 0;
                bool watched = zone.MaxOccupancy > 0 && !zone.EntriesHeld && zone.IsOpenAt(now);
                double ratio = zone.MaxOccupancy > 0 ? (double)inside / zone.MaxOccupancy : 0;
                var trend = GetTrend(zone);

                ZoneAlertLevel? level = !watched ? null
                    : ratio >= 1 ? ZoneAlertLevel.Full
                    : ratio >= 0.9 ? ZoneAlertLevel.NearlyFull
                    : ratio >= 0.5 && trend.MinutesToFull <= FillingFastMinutes ? ZoneAlertLevel.FillingFast
                    : null;

                _alerts.TryGetValue(zone.Name, out var alert);

                if (level == null)
                {
                    // Clear only once it has clearly calmed down, so an alert doesn't flicker on
                    // and off around the line.
                    bool calm = !watched || (ratio < 0.8 && !(trend.MinutesToFull <= FillingFastMinutes * 2));
                    if (alert != null && calm)
                    {
                        _alerts.Remove(zone.Name);
                        changed = true;
                    }
                    continue;
                }

                string eta = trend.MinutesToFull is double m ? $" Full in {FormatMinutes(m)} at the current rate." : "";
                string rate = trend.PerMinute is double r && r >= 0.5 ? $" {r:0} more people a minute." : "";
                var (title, message) = level switch
                {
                    ZoneAlertLevel.Full => ($"{zone.Name} is full",
                        $"{inside} of {zone.MaxOccupancy} inside. Its gates are turning people away."),
                    ZoneAlertLevel.NearlyFull => ($"{zone.Name} is {ratio:P0} full",
                        $"{inside} of {zone.MaxOccupancy} inside.{eta}"),
                    _ => ($"{zone.Name} is filling fast",
                        $"{ratio:P0} full now.{eta}{rate}"),
                };

                if (alert == null)
                {
                    _alerts[zone.Name] = new ZoneAlert { ZoneName = zone.Name, Level = level.Value, Title = title, Message = message };
                    changed = louder = true;
                }
                else
                {
                    if (level > alert.Level)
                    {
                        // Worse than before: show it again even if it was closed.
                        alert.Dismissed = false;
                        louder = true;
                    }
                    if (alert.Level != level || alert.Title != title || alert.Message != message) changed = true;
                    alert.Level = level.Value;
                    alert.Title = title;
                    alert.Message = message;
                }
            }

            if (louder && _viewers > 0 && _settings.Current.HeatmapAlertSound)
            {
                MessageBeep(MB_ICONEXCLAMATION);
            }
            if (changed) AlertsChanged?.Invoke(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------ Gate health

        /// <summary>Gates that have gone quiet, quietest first, leaving out ones the user closed.</summary>
        public IReadOnlyList<QuietGate> QuietGates => _quietGates.Where(g => !_dismissedGates.Contains(g.Gate)).ToList();

        /// <summary>When each gate last had a tap, local time; null if not since the app started.</summary>
        public DateTime? LastTapAt(string gate) => _lastTapAtGate.TryGetValue(gate, out var t) ? t : null;

        /// <summary>Hides a quiet gate's warning until it taps again and later goes quiet again.</summary>
        public void DismissGate(string gate)
        {
            if (_dismissedGates.Add(gate)) GateHealthChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Picks up where things were from the access log, so a restart doesn't hide a dead reader.</summary>
        private void SeedGateTimes()
        {
            foreach (var log in _data.GetAccessLogs(_data.GetCurrentEvent().Id).OrderBy(l => l.AccessTime))
            {
                NoteTap(log.Gate, log.AccessTime.ToLocalTime());
            }
        }

        private void NoteTap(string gate, DateTime at)
        {
            var limit = TimeSpan.FromMinutes(Math.Max(1, _settings.Current.GateQuietMinutes));
            // After a lull (doors not open yet, a break) the first tap starts a new busy period;
            // other gates get the full time from then before they count as quiet.
            if (_lastAnyTap is not DateTime last || at - last >= limit) _busySince = at;
            if (_lastAnyTap == null || at > _lastAnyTap) _lastAnyTap = at;
            if (!_lastTapAtGate.TryGetValue(gate, out var t) || at > t) _lastTapAtGate[gate] = at;
        }

        /// <summary>
        /// A gate is quiet when it hasn't had a tap for the set number of minutes, all of it while
        /// other gates were busy. If the whole venue is quiet (before doors open, overnight) nothing is flagged.
        /// Gates of zones that are closed right now are left alone.
        /// </summary>
        public void CheckGates()
        {
            var now = DateTime.Now;
            var limit = TimeSpan.FromMinutes(Math.Max(1, _settings.Current.GateQuietMinutes));
            var quiet = new List<QuietGate>();

            bool venueBusy = _lastAnyTap is DateTime last && now - last < limit && _busySince != null;
            if (venueBusy)
            {
                foreach (var zone in _data.GetZones().Where(z => z.IsOpenAt(now.TimeOfDay)))
                {
                    var gates = zone.Gates.Count > 0 ? zone.Gates : new List<string> { $"{zone.Name} Gate" };
                    foreach (var gate in gates)
                    {
                        bool seen = _lastTapAtGate.TryGetValue(gate, out var at);
                        var since = seen ? at : _watchStarted;
                        // Only count quiet time while the venue has been busy.
                        var counting = since > _busySince!.Value ? since : _busySince.Value;
                        if (now - counting >= limit && quiet.All(q => q.Gate != gate))
                        {
                            quiet.Add(new QuietGate(gate, zone.Name, since, !seen));
                        }
                    }
                }
            }

            quiet = quiet.OrderBy(q => q.LastTap).ToList();
            bool changed = !quiet.Select(q => q.Gate).SequenceEqual(_quietGates.Select(q => q.Gate));
            _quietGates = quiet;
            // Minutes tick on, so let pages refresh the text now and then even if the list didn't change.
            if (changed || (quiet.Count > 0 && now.Second < 2)) GateHealthChanged?.Invoke(this, EventArgs.Empty);
        }

        public static string FormatMinutes(double minutes) =>
            minutes < 1 ? "under a minute" : minutes < 1.5 ? "about 1 minute" : $"about {Math.Round(minutes):0} minutes";

        private const uint MB_ICONEXCLAMATION = 0x30;

        [DllImport("user32.dll")]
        private static extern bool MessageBeep(uint type);
    }
}
