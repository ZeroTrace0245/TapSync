using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Dispatching;
using TapSync.Models;

namespace TapSync.Services
{
    /// <summary>
    /// Pretends to be the gate readers: every fraction of a second a few wristbands tap into
    /// zones, get turned away, arrive or leave. It goes through <see cref="MockDataService.RecordGateTap"/>,
    /// exactly like real readers will, so every page sees the same data.
    /// </summary>
    public sealed class GateSimulationService
    {
        private static GateSimulationService? _instance;
        public static GateSimulationService Instance => _instance ??= new GateSimulationService();

        private readonly MockDataService _data = MockDataService.GetInstance();
        private DispatcherQueueTimer? _timer;
        private readonly DateTime _started = DateTime.Now;

        public bool IsRunning => _timer?.IsRunning == true;

        public event EventHandler? RunningChanged;

        private GateSimulationService() { }

        /// <summary>Starts on the calling (UI) thread, so the data is only touched there.</summary>
        public void Start()
        {
            if (IsRunning) return;

            _timer ??= CreateTimer();
            _timer.Start();
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }

        public void Stop()
        {
            if (!IsRunning) return;
            _timer!.Stop();
            RunningChanged?.Invoke(this, EventArgs.Empty);
        }

        private DispatcherQueueTimer CreateTimer()
        {
            var timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(450);
            timer.Tick += (_, _) => Tick();
            return timer;
        }

        private void Tick()
        {
            var zones = _data.GetZones();
            if (zones.Count == 0) return;

            var everyone = _data.GetAllAttendees().Where(a => a.IsActive).ToList();
            var inside = everyone.Where(a => a.CheckInStatus == "CheckedIn").ToList();
            var outside = everyone.Where(a => a.CheckInStatus != "CheckedIn").ToList();

            int taps = Random.Shared.Next(1, 4);
            for (int i = 0; i < taps; i++)
            {
                int roll = Random.Shared.Next(100);

                if (roll < 12 && outside.Count > 0)
                {
                    // Someone arrives and taps in at one of the public zones.
                    var person = outside[Random.Shared.Next(outside.Count)];
                    var entry = zones.Where(z => z.AllowedCategories.Count >= 3).DefaultIfEmpty(zones[0]).ToList();
                    var zone = entry[Random.Shared.Next(entry.Count)];
                    _data.RecordGateTap(person, zone, PickGate(zone));
                    outside.Remove(person);
                }
                else if (roll < 18 && inside.Count > 0)
                {
                    // Someone heads home.
                    var person = inside[Random.Shared.Next(inside.Count)];
                    var zone = zones.FirstOrDefault(z => z.Name == person.CurrentZone);
                    _data.RecordExit(person, zone != null ? PickGate(zone) : "Main Entrance");
                    inside.Remove(person);
                }
                else if (inside.Count > 0)
                {
                    // Someone moves between zones. Now and then they try a zone they can't use.
                    var person = inside[Random.Shared.Next(inside.Count)];
                    var choices = Random.Shared.Next(100) < 8
                        ? zones.Where(z => z.Name != person.CurrentZone).ToList()
                        : zones.Where(z => z.Name != person.CurrentZone && z.AllowedCategories.Contains(person.Category)).ToList();
                    if (choices.Count == 0) continue;

                    var zone = PickByPopularity(choices);
                    _data.RecordGateTap(person, zone, PickGate(zone));
                }
            }
        }

        private static string PickGate(Zone zone) =>
            zone.Gates.Count > 0 ? zone.Gates[Random.Shared.Next(zone.Gates.Count)] : $"{zone.Name} Gate";

        /// <summary>
        /// Bigger zones pull more people, and each zone's pull rises and falls slowly over a few
        /// minutes, so hot spots move around the venue the way crowds do.
        /// </summary>
        private Zone PickByPopularity(IReadOnlyList<Zone> zones)
        {
            double minutes = (DateTime.Now - _started).TotalMinutes;
            var weights = zones.Select(z =>
            {
                double size = Math.Sqrt(Math.Max(10, z.MaxOccupancy));
                double phase = (z.Name.GetHashCode() & 0xFFFF) / 65535.0 * Math.PI * 2;
                double wave = 1 + 0.7 * Math.Sin(minutes / 2.5 * Math.PI + phase);
                return size * wave;
            }).ToList();

            double pick = Random.Shared.NextDouble() * weights.Sum();
            for (int i = 0; i < zones.Count; i++)
            {
                pick -= weights[i];
                if (pick <= 0) return zones[i];
            }
            return zones[^1];
        }
    }
}
