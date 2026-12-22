using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using TapSync.Models;
using TapSync.Sync;

namespace TapSync.Services
{
    /// <summary>
    /// The venue's data: the event, attendees, wristbands, zones, staff and every gate tap, plus
    /// the rules that decide who gets in. The app and the venue server both run this same code.
    /// On its own it lives in memory and starts with sample data; connected to a venue server,
    /// the server's copy is the real one and changes flow both ways (see the Sync section).
    /// Pages subscribe to <see cref="DataChanged"/> to refresh after edits elsewhere.
    /// </summary>
    public class VenueData
    {
        public static readonly string[] Categories = { "General", "VIP", "Staff", "Press" };
        public static readonly string[] CheckInStatuses = { "Registered", "CheckedIn", "Departed" };

        private Event? _currentEvent;
        private readonly List<Attendee> _attendees = new();
        private readonly List<Credential> _credentials = new();
        private readonly List<AccessLog> _accessLogs = new();
        private readonly List<CredentialEvent> _credentialEvents = new();
        private readonly List<Zone> _zones = new();
        private readonly List<StaffMember> _staff = new();
        private readonly Dictionary<string, RollCallStatus> _rollCall = new();

        public event EventHandler? DataChanged;

        public DateTime RollCallLastSynced { get; private set; } = DateTime.Now;

        public VenueData()
        {
            InitializeMockData();
        }

        private void RaiseChanged() => DataChanged?.Invoke(this, EventArgs.Empty);

        private void InitializeMockData()
        {
            _currentEvent = new Event
            {
                Id = "event-001",
                Name = "Tech Conference 2026",
                Venue = "Convention Center Hall A",
                StartDate = DateTime.Today.AddDays(5).AddHours(9),
                EndDate = DateTime.Today.AddDays(7).AddHours(18),
                TotalCapacity = 500,
                Status = "Planning"
            };

            SeedZones();
            SeedStaff();

            var attendeeData = new[]
            {
                ("John", "Smith", "john.smith@example.com", "General"),
                ("Sarah", "Johnson", "sarah.johnson@example.com", "VIP"),
                ("Mike", "Williams", "mike.williams@example.com", "Staff"),
                ("Emily", "Brown", "emily.brown@example.com", "General"),
                ("David", "Davis", "david.davis@example.com", "Press"),
                ("Lisa", "Miller", "lisa.miller@example.com", "VIP"),
                ("James", "Wilson", "james.wilson@example.com", "General"),
                ("Rachel", "Moore", "rachel.moore@example.com", "Staff"),
                ("Chris", "Taylor", "chris.taylor@example.com", "General"),
                ("Amanda", "Anderson", "amanda.anderson@example.com", "General"),
            };

            foreach (var (first, last, email, category) in attendeeData)
            {
                var status = CheckInStatuses[Random.Shared.Next(CheckInStatuses.Length)];
                var attendee = new Attendee
                {
                    Id = NewId("att"),
                    EventId = _currentEvent.Id,
                    FirstName = first,
                    LastName = last,
                    Email = email,
                    Category = category,
                    CheckInStatus = status,
                    CheckInTime = status == "Registered" ? null : DateTime.UtcNow.AddHours(-Random.Shared.Next(1, 12)),
                    CreatedAt = DateTime.UtcNow.AddDays(-Random.Shared.Next(1, 30))
                };
                if (status == "CheckedIn")
                {
                    attendee.CurrentZone = PickZoneFor(category)?.Name;
                }
                _attendees.Add(attendee);
            }

            // Everyone starts with an encoded wristband; roughly one in ten has been revoked.
            foreach (var attendee in _attendees)
            {
                var credential = IssueCredential(attendee, attendee.CreatedAt.ToLocalTime(), "Issued at registration");
                if (Random.Shared.Next(0, 10) == 0)
                {
                    credential.Status = "Revoked";
                    credential.RevokedAt = DateTime.UtcNow.AddHours(-2);
                    credential.RevocationReason = "Reported lost";
                    AddCredentialEvent(attendee.Id, "Revoked", credential.CredentialCode, "Reported lost", DateTime.Now.AddHours(-2));
                }
            }

            foreach (var attendee in _attendees.Where(a => a.CheckInStatus == "CheckedIn"))
            {
                var zone = _zones.FirstOrDefault(z => z.Name == attendee.CurrentZone) ?? _zones[0];
                _accessLogs.Add(new AccessLog
                {
                    Id = NewId("log"),
                    EventId = _currentEvent.Id,
                    AttendeeId = attendee.Id,
                    Gate = zone.Gates.FirstOrDefault() ?? "Main Entrance",
                    AccessTime = attendee.CheckInTime ?? DateTime.UtcNow,
                    Status = "Allowed",
                    Reason = "Access granted"
                });
            }
        }

        private void SeedZones()
        {
            _zones.Add(new Zone
            {
                Name = "Main Hall",
                Description = "Keynotes, expo floor and catering",
                Gates = { "Main Entrance", "North Doors" },
                AllowedCategories = { "General", "VIP", "Staff", "Press" },
                MaxOccupancy = 400,
                AllowReentry = true
            });
            _zones.Add(new Zone
            {
                Name = "VIP Lounge",
                Description = "Hospitality suite for VIP guests",
                Gates = { "VIP Entrance" },
                AllowedCategories = { "VIP", "Staff" },
                MaxOccupancy = 40,
                AllowReentry = true,
                OpenFrom = new TimeSpan(18, 0, 0),
                OpenUntil = new TimeSpan(22, 0, 0)
            });
            _zones.Add(new Zone
            {
                Name = "Registration Desk",
                Description = "Badge pickup and help desk",
                Gates = { "Lobby" },
                AllowedCategories = { "General", "VIP", "Staff", "Press" },
                MaxOccupancy = 60,
                AllowReentry = true,
                OpenFrom = new TimeSpan(8, 0, 0),
                OpenUntil = new TimeSpan(17, 0, 0)
            });
            _zones.Add(new Zone
            {
                Name = "Press Area",
                Description = "Media briefings and interview rooms",
                Gates = { "Press Door" },
                AllowedCategories = { "Press", "Staff" },
                MaxOccupancy = 30,
                AllowReentry = false
            });
            _zones.Add(new Zone
            {
                Name = "Backstage",
                Description = "Crew and speaker preparation",
                Gates = { "Staff Entrance", "Loading Dock" },
                AllowedCategories = { "Staff" },
                MaxOccupancy = 25,
                AllowReentry = true
            });
        }

        private void SeedStaff()
        {
            _staff.Add(new StaffMember { FullName = "Priya Fernando", Email = "priya.fernando@example.com", Role = StaffRoles.Organizer });
            _staff.Add(new StaffMember { FullName = "Kasun Perera", Email = "kasun.perera@example.com", Role = StaffRoles.Supervisor });
            _staff.Add(new StaffMember { FullName = "Nimali Silva", Email = "nimali.silva@example.com", Role = StaffRoles.GateStaff });
            _staff.Add(new StaffMember { FullName = "Tom Becker", Email = "tom.becker@example.com", Role = StaffRoles.GateStaff, IsActive = false });
        }

        private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid().ToString()[..8]}";

        private Zone? PickZoneFor(string category)
        {
            var allowed = _zones.Where(z => z.AllowedCategories.Contains(category)).ToList();
            return allowed.Count == 0 ? null : allowed[Random.Shared.Next(allowed.Count)];
        }

        // ---------------------------------------------------------------- Event

        public Event GetCurrentEvent()
        {
            return _currentEvent ?? throw new InvalidOperationException("No event available");
        }

        public void UpdateEvent(Action<Event> change)
        {
            change(GetCurrentEvent());
            RaiseChanged();
        }

        // ------------------------------------------------------------ Attendees

        public IEnumerable<Attendee> GetAttendees(string eventId)
        {
            return _attendees.Where(a => a.EventId == eventId).ToList();
        }

        public IEnumerable<Attendee> GetAllAttendees()
        {
            return new List<Attendee>(_attendees);
        }

        public Attendee? GetAttendee(string attendeeId)
        {
            return _attendees.FirstOrDefault(a => a.Id == attendeeId);
        }

        public bool EmailInUse(string email, string? exceptAttendeeId = null)
        {
            return _attendees.Any(a => a.Id != exceptAttendeeId &&
                                       string.Equals(a.Email, email.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public Attendee AddAttendee(Attendee attendee, bool issueCredential = true)
        {
            attendee.Id = NewId("att");
            attendee.EventId = GetCurrentEvent().Id;
            attendee.CreatedAt = DateTime.UtcNow;
            _attendees.Add(attendee);

            if (issueCredential)
            {
                IssueCredential(attendee, DateTime.Now, "Issued at registration");
            }

            RaiseChanged();
            return attendee;
        }

        /// <summary>Adds many attendees at once (CSV import) with a single change notification.</summary>
        public int AddAttendees(IEnumerable<Attendee> attendees)
        {
            int count = 0;
            foreach (var attendee in attendees)
            {
                attendee.Id = NewId("att");
                attendee.EventId = GetCurrentEvent().Id;
                attendee.CreatedAt = DateTime.UtcNow;
                _attendees.Add(attendee);
                IssueCredential(attendee, DateTime.Now, "Issued on import");
                count++;
            }

            if (count > 0) RaiseChanged();
            return count;
        }

        public void UpdateAttendee(Attendee attendee)
        {
            if (attendee.CheckInStatus == "CheckedIn")
            {
                attendee.CheckInTime ??= DateTime.UtcNow;
                attendee.CurrentZone ??= PickZoneFor(attendee.Category)?.Name;
            }
            else
            {
                attendee.CurrentZone = null;
            }
            RaiseChanged();
        }

        public void DeleteAttendee(string attendeeId)
        {
            _attendees.RemoveAll(a => a.Id == attendeeId);
            _credentials.RemoveAll(c => c.AttendeeId == attendeeId);
            _accessLogs.RemoveAll(l => l.AttendeeId == attendeeId);
            _credentialEvents.RemoveAll(e => e.AttendeeId == attendeeId);
            _rollCall.Remove(attendeeId);
            RaiseChanged();
        }

        public void UpdateAttendeeCheckIn(string attendeeId, string status)
        {
            var attendee = GetAttendee(attendeeId);
            if (attendee == null) return;

            attendee.CheckInStatus = status;
            if (status == "CheckedIn")
            {
                attendee.CheckInTime = DateTime.UtcNow;
            }
            UpdateAttendee(attendee);
        }

        // ---------------------------------------------------------- Credentials

        public IEnumerable<Credential> GetCredentials(string eventId)
        {
            var attendeeIds = _attendees.Where(a => a.EventId == eventId).Select(a => a.Id).ToHashSet();
            return _credentials.Where(c => attendeeIds.Contains(c.AttendeeId)).ToList();
        }

        public Credential? GetCredentialByCode(string credentialCode)
        {
            return _credentials.FirstOrDefault(c =>
                string.Equals(c.CredentialCode, credentialCode.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public Credential? GetActiveCredential(string attendeeId)
        {
            return _credentials.LastOrDefault(c => c.AttendeeId == attendeeId && c.Status == "Active");
        }

        public Credential? GetLatestCredential(string attendeeId)
        {
            return _credentials.LastOrDefault(c => c.AttendeeId == attendeeId);
        }

        public IReadOnlyList<CredentialEvent> GetCredentialHistory(string attendeeId)
        {
            return _credentialEvents
                .Where(e => e.AttendeeId == attendeeId)
                .OrderByDescending(e => e.Time)
                .ToList();
        }

        /// <summary>Writes a new credential to a blank card. Fails if the attendee already has an active one.</summary>
        public Credential EncodeCredential(string attendeeId)
        {
            var attendee = GetAttendee(attendeeId) ?? throw new InvalidOperationException("Attendee not found.");
            if (GetActiveCredential(attendeeId) != null)
            {
                throw new InvalidOperationException($"{attendee.FullName} already has an active credential. Use Replace instead.");
            }

            var credential = IssueCredential(attendee, DateTime.Now, "Encoded at credential desk");
            RaiseChanged();
            return credential;
        }

        /// <summary>Checks a tapped code and records the result in the attendee's history.</summary>
        public (bool IsValid, Attendee? Attendee, string Message) VerifyCredential(string credentialCode)
        {
            var credential = GetCredentialByCode(credentialCode);
            if (credential == null)
            {
                return (false, null, "Unknown credential. This card is not registered for the event.");
            }

            var attendee = GetAttendee(credential.AttendeeId);
            bool valid = credential.Status == "Active";
            string message = valid
                ? $"Valid credential for {attendee?.FullName} ({attendee?.Category})."
                : $"Credential is {credential.Status.ToLowerInvariant()}" +
                  (string.IsNullOrEmpty(credential.RevocationReason) ? "." : $": {credential.RevocationReason}.");

            AddCredentialEvent(credential.AttendeeId, valid ? "Verified" : "Verify failed", credential.CredentialCode, message, DateTime.Now);
            RaiseChanged();
            return (valid, attendee, message);
        }

        /// <summary>Permanently disables the attendee's active credential.</summary>
        public void RevokeCredential(string attendeeId, string reason)
        {
            var credential = GetActiveCredential(attendeeId)
                ?? throw new InvalidOperationException("There is no active credential to revoke.");

            credential.Status = "Revoked";
            credential.RevokedAt = DateTime.UtcNow;
            credential.RevocationReason = reason;
            AddCredentialEvent(attendeeId, "Revoked", credential.CredentialCode, reason, DateTime.Now);
            RaiseChanged();
        }

        /// <summary>Disables the current credential (if any) and encodes a new card.</summary>
        public Credential ReplaceCredential(string attendeeId, string reason)
        {
            var attendee = GetAttendee(attendeeId) ?? throw new InvalidOperationException("Attendee not found.");

            var old = GetActiveCredential(attendeeId);
            if (old != null)
            {
                old.Status = "Replaced";
                old.RevokedAt = DateTime.UtcNow;
                old.RevocationReason = reason;
            }

            var credential = IssueCredential(attendee, DateTime.Now, "Replacement card");
            AddCredentialEvent(attendeeId, "Replaced", old?.CredentialCode ?? "—",
                $"{reason}. New card {credential.CredentialCode}", DateTime.Now);
            RaiseChanged();
            return credential;
        }

        private Credential IssueCredential(Attendee attendee, DateTime when, string note)
        {
            var credential = new Credential
            {
                Id = NewId("cred"),
                AttendeeId = attendee.Id,
                CredentialCode = $"NFC-{Guid.NewGuid().ToString("N")[..12].ToUpperInvariant()}",
                Status = "Active",
                IssuedAt = when.ToUniversalTime()
            };
            _credentials.Add(credential);
            attendee.CredentialId = credential.Id;
            AddCredentialEvent(attendee.Id, "Encoded", credential.CredentialCode, note, when);
            return credential;
        }

        private void AddCredentialEvent(string attendeeId, string action, string code, string note, DateTime when)
        {
            _credentialEvents.Add(new CredentialEvent
            {
                AttendeeId = attendeeId,
                Action = action,
                CredentialCode = code,
                Note = note,
                Time = when
            });
        }

        // --------------------------------------------------------- Zones & rules

        public IReadOnlyList<Zone> GetZones() => _zones.ToList();

        public Zone AddZone(string name)
        {
            var zone = new Zone
            {
                Name = name,
                AllowedCategories = { "Staff" },
                Gates = { $"{name} Gate" }
            };
            _zones.Add(zone);
            RaiseChanged();
            return zone;
        }

        public void UpdateZone(Zone zone) => RaiseChanged();

        /// <summary>Stops (or lets back) new people into a zone; its gates deny taps while held.</summary>
        public void SetEntriesHeld(Zone zone, bool held)
        {
            if (zone.EntriesHeld == held) return;
            zone.EntriesHeld = held;
            RaiseChanged();
        }

        public void DeleteZone(string zoneId)
        {
            var zone = _zones.FirstOrDefault(z => z.Id == zoneId);
            if (zone == null) return;

            _zones.Remove(zone);
            foreach (var attendee in _attendees.Where(a => a.CurrentZone == zone.Name))
            {
                attendee.CurrentZone = null;
            }
            RaiseChanged();
        }

        public int GetOccupancy(string zoneName) =>
            _attendees.Count(a => a.CheckInStatus == "CheckedIn" && a.CurrentZone == zoneName);

        /// <summary>Checked-in people per zone name, in one pass.</summary>
        public Dictionary<string, List<Attendee>> GetPeopleByZone() =>
            _attendees.Where(a => a.CheckInStatus == "CheckedIn" && a.CurrentZone != null)
                      .GroupBy(a => a.CurrentZone!)
                      .ToDictionary(g => g.Key, g => g.ToList());

        /// <summary>Applies a zone's rules the same way a gate does.</summary>
        public (bool Allowed, string Reason) EvaluateAccess(Zone zone, string category, TimeSpan time)
        {
            if (_currentEvent?.IsEvacuating == true)
            {
                return (false, "Denied: the venue is being evacuated.");
            }

            if (!zone.AllowedCategories.Contains(category))
            {
                return (false, $"Denied: {zone.Name} is not open to {category} attendees.");
            }

            if (zone.EntriesHeld)
            {
                return (false, $"Denied: entries to {zone.Name} are on hold.");
            }

            if (zone.HasTimeWindow && !zone.IsOpenAt(time))
            {
                return (false, $"Denied: {zone.Name} is only open {FormatTime(zone.OpenFrom!.Value)}–{FormatTime(zone.OpenUntil!.Value)}.");
            }

            int inside = GetOccupancy(zone.Name);
            if (zone.MaxOccupancy > 0 && inside >= zone.MaxOccupancy)
            {
                return (false, $"Denied: {zone.Name} is full ({inside} of {zone.MaxOccupancy}).");
            }

            return (true, $"Allowed: {category} attendees can enter {zone.Name} at {FormatTime(time)}" +
                          (zone.AllowReentry ? ", and may leave and come back." : ". Re-entry is not allowed."));
        }

        public static string FormatTime(TimeSpan time) => DateTime.Today.Add(time).ToString("t");

        // ------------------------------------------------------------ Gate taps

        /// <summary>Raised for every gate tap, allowed or denied. Always raised on the caller's thread.</summary>
        public event EventHandler<GateTap>? GateTapped;

        private readonly List<GateTap> _recentTaps = new();

        /// <summary>The latest gate taps, newest first.</summary>
        public IReadOnlyList<GateTap> RecentTaps => _recentTaps;

        /// <summary>
        /// A wristband tapped a gate into <paramref name="zone"/>. Checks the zone's rules, moves the
        /// attendee there if allowed, and logs the tap. This is what a real reader will call.
        /// </summary>
        public GateTap RecordGateTap(Attendee attendee, Zone zone, string gate)
        {
            var (allowed, reason) = EvaluateAccess(zone, attendee.Category, DateTime.Now.TimeOfDay);
            var from = attendee.CheckInStatus == "CheckedIn" ? attendee.CurrentZone : null;

            // Connected to a venue server: it decides, so two gates can't both let in the last
            // person a zone has room for. The decision comes back to every device as a change.
            if (Remote is { IsConnected: true } remote)
            {
                remote.SendTap(attendee.Id, zone.Id, gate);
                return new GateTap(DateTime.Now, attendee, gate, from, zone.Name,
                                   allowed ? GateTapKind.Entered : GateTapKind.Denied, reason.Replace("Denied: ", ""));
            }

            if (allowed)
            {
                if (attendee.CheckInStatus != "CheckedIn")
                {
                    attendee.CheckInStatus = "CheckedIn";
                    attendee.CheckInTime = DateTime.UtcNow;
                }
                attendee.CurrentZone = zone.Name;
            }

            return LogTap(attendee, gate, from, zone.Name, allowed ? GateTapKind.Entered : GateTapKind.Denied,
                          allowed ? "Access granted" : reason.Replace("Denied: ", ""));
        }

        /// <summary>A wristband tapped out at an exit gate: the attendee has left the venue.</summary>
        public GateTap RecordExit(Attendee attendee, string gate)
        {
            var from = attendee.CurrentZone;
            if (Remote is { IsConnected: true } remote)
            {
                remote.SendExit(attendee.Id, gate);
                return new GateTap(DateTime.Now, attendee, gate, from, null, GateTapKind.Left, "Left the venue");
            }
            attendee.CheckInStatus = "Departed";
            attendee.CurrentZone = null;
            return LogTap(attendee, gate, from, null, GateTapKind.Left, "Left the venue");
        }

        private GateTap LogTap(Attendee attendee, string gate, string? from, string? to, GateTapKind kind, string reason)
        {
            _accessLogs.Add(new AccessLog
            {
                Id = NewId("log"),
                EventId = attendee.EventId,
                AttendeeId = attendee.Id,
                Gate = gate,
                AccessTime = DateTime.UtcNow,
                Status = kind == GateTapKind.Denied ? "Denied" : "Allowed",
                Reason = reason,
                Kind = kind.ToString(),
                FromZone = from,
                ToZone = to
            });

            var tap = new GateTap(DateTime.Now, attendee, gate, from, to, kind, reason);
            _recentTaps.Insert(0, tap);
            if (_recentTaps.Count > 50) _recentTaps.RemoveAt(_recentTaps.Count - 1);
            GateTapped?.Invoke(this, tap);
            return tap;
        }

        // ------------------------------------------------------------ Demo crowd

        public const string DemoEmailDomain = "demo.tapsync.test";

        public int DemoCrowdCount => _attendees.Count(IsDemo);

        private static bool IsDemo(Attendee a) => a.Email.EndsWith("@" + DemoEmailDomain, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Adds made-up attendees so the heatmap has a crowd to show. Most start inside, spread over
        /// the zones they're allowed in that are open now; the rest are still on their way.
        /// </summary>
        public int AddDemoCrowd(int count)
        {
            string[] first = { "Ava", "Noah", "Mia", "Liam", "Zara", "Ethan", "Isla", "Arjun", "Leah", "Omar", "Nina", "Kai", "Sofia", "Ravi", "Elena", "Lucas", "Amara", "Theo", "Hana", "Dilan", "Maya", "Sam", "Tara", "Yusuf", "Chloe", "Nuwan", "Grace", "Leo", "Ishani", "Ben" };
            string[] last = { "Perera", "Khan", "Garcia", "Chen", "Silva", "Novak", "Okafor", "Fernando", "Müller", "Rossi", "Patel", "Kim", "Dubois", "Haddad", "Jayasuriya", "Nguyen", "Larsen", "Costa", "Ito", "Walker" };
            var now = DateTime.Now.TimeOfDay;
            var openZones = _zones.Where(z => !z.HasTimeWindow || z.IsOpenAt(now)).ToList();
            int start = DemoCrowdCount;

            for (int i = 0; i < count; i++)
            {
                int roll = Random.Shared.Next(100);
                string category = roll < 72 ? "General" : roll < 82 ? "VIP" : roll < 93 ? "Staff" : "Press";
                var attendee = new Attendee
                {
                    Id = NewId("att"),
                    EventId = GetCurrentEvent().Id,
                    FirstName = first[Random.Shared.Next(first.Length)],
                    LastName = last[Random.Shared.Next(last.Length)],
                    Email = $"guest{start + i + 1:000}@{DemoEmailDomain}",
                    Category = category,
                    CreatedAt = DateTime.UtcNow
                };

                // Four in five are already inside, in a zone that would let them in right now.
                var candidates = openZones.Where(z => z.AllowedCategories.Contains(category) &&
                                                      (z.MaxOccupancy == 0 || GetOccupancy(z.Name) < z.MaxOccupancy)).ToList();
                if (Random.Shared.Next(5) > 0 && candidates.Count > 0)
                {
                    attendee.CheckInStatus = "CheckedIn";
                    attendee.CheckInTime = DateTime.UtcNow.AddMinutes(-Random.Shared.Next(5, 180));
                    attendee.CurrentZone = PickWeighted(candidates).Name;
                }

                _attendees.Add(attendee);
                IssueCredential(attendee, DateTime.Now, "Demo crowd");
            }

            RaiseChanged();
            return count;
        }

        public int RemoveDemoCrowd()
        {
            var ids = _attendees.Where(IsDemo).Select(a => a.Id).ToHashSet();
            _attendees.RemoveAll(a => ids.Contains(a.Id));
            _credentials.RemoveAll(c => ids.Contains(c.AttendeeId));
            _credentialEvents.RemoveAll(e => ids.Contains(e.AttendeeId));
            _accessLogs.RemoveAll(l => ids.Contains(l.AttendeeId));
            foreach (var id in ids) _rollCall.Remove(id);
            _recentTaps.RemoveAll(t => ids.Contains(t.Attendee.Id));
            RaiseChanged();
            return ids.Count;
        }

        /// <summary>Bigger zones draw bigger crowds.</summary>
        private static Zone PickWeighted(IReadOnlyList<Zone> zones)
        {
            double total = zones.Sum(z => Math.Max(10, z.MaxOccupancy));
            double pick = Random.Shared.NextDouble() * total;
            foreach (var zone in zones)
            {
                pick -= Math.Max(10, zone.MaxOccupancy);
                if (pick <= 0) return zone;
            }
            return zones[^1];
        }

        // ------------------------------------------------------------ Evacuation

        public bool IsEvacuating => GetCurrentEvent().IsEvacuating;

        /// <summary>
        /// Starts an evacuation: every zone stops letting people in (taps out still work), and a
        /// new roll call begins with everyone inside unaccounted. Through the venue server this
        /// reaches every device, which all show the evacuation banner.
        /// </summary>
        public void StartEvacuation(string? message, string? startedBy)
        {
            var ev = GetCurrentEvent();
            if (ev.IsEvacuating) return;

            ev.EvacuationStartedAt = DateTime.UtcNow;
            ev.EvacuationMessage = string.IsNullOrWhiteSpace(message) ? null : message.Trim();
            ev.EvacuationStartedBy = startedBy;
            ev.EvacuationHeldZones = _zones.Where(z => !z.EntriesHeld).Select(z => z.Id).ToList();
            foreach (var zone in _zones) zone.EntriesHeld = true;

            _rollCall.Clear();
            RollCallLastSynced = DateTime.Now;
            RaiseChanged();
        }

        /// <summary>Ends the evacuation and lets people into the zones it put on hold. Zones held before stay held.</summary>
        public void EndEvacuation()
        {
            var ev = GetCurrentEvent();
            if (!ev.IsEvacuating) return;

            foreach (var zone in _zones.Where(z => ev.EvacuationHeldZones.Contains(z.Id))) zone.EntriesHeld = false;
            ev.EvacuationStartedAt = null;
            ev.EvacuationMessage = null;
            ev.EvacuationStartedBy = null;
            ev.EvacuationHeldZones = new();
            RaiseChanged();
        }

        /// <summary>People who tapped out of the venue since the evacuation started.</summary>
        public int CountLeftSinceEvacuation()
        {
            var ev = GetCurrentEvent();
            if (ev.EvacuationStartedAt is not DateTime since) return 0;
            return _accessLogs.Where(l => l.EventId == ev.Id && l.Kind == nameof(GateTapKind.Left) && l.AccessTime >= since)
                              .Select(l => l.AttendeeId).Distinct().Count();
        }

        // ------------------------------------------------------------ Roll call

        /// <summary>Everyone currently checked in, i.e. the people who must be accounted for.</summary>
        public IReadOnlyList<Attendee> GetPeopleInside() =>
            _attendees.Where(a => a.CheckInStatus == "CheckedIn").ToList();

        public RollCallStatus GetRollCallStatus(string attendeeId) =>
            _rollCall.TryGetValue(attendeeId, out var status) ? status : RollCallStatus.Unaccounted;

        public void SetRollCallStatus(string attendeeId, RollCallStatus status)
        {
            _rollCall[attendeeId] = status;
            RaiseChanged();
        }

        public void ResetRollCall()
        {
            _rollCall.Clear();
            RollCallLastSynced = DateTime.Now;
            RaiseChanged();
        }

        /// <summary>Re-reads who is inside. With real gate hardware this would pull the latest taps.</summary>
        public void SyncRollCall()
        {
            RollCallLastSynced = DateTime.Now;
            RaiseChanged();
        }

        // ---------------------------------------------------------------- Staff

        public IReadOnlyList<StaffMember> GetStaff() => _staff.ToList();

        public void AddStaff(StaffMember member)
        {
            _staff.Add(member);
            RaiseChanged();
        }

        public void UpdateStaff(StaffMember member) => RaiseChanged();

        public void DeleteStaff(string staffId)
        {
            _staff.RemoveAll(s => s.Id == staffId);
            RaiseChanged();
        }

        // ---------------------------------------------------------- Access logs

        public IEnumerable<AccessLog> GetAccessLogs(string eventId)
        {
            return _accessLogs.Where(l => l.EventId == eventId).ToList();
        }

        public IEnumerable<AccessLog> GetAccessLogsByAttendee(string attendeeId)
        {
            return _accessLogs.Where(l => l.AttendeeId == attendeeId).ToList();
        }

        public void AddAccessLog(AccessLog log)
        {
            _accessLogs.Add(log);
            RaiseChanged();
        }

        // -------------------------------------------------------------- Metrics

        public int GetCheckInCount(string eventId)
        {
            return _attendees.Count(a => a.EventId == eventId && a.CheckInStatus == "CheckedIn");
        }

        public int GetTotalAttendees(string eventId)
        {
            return _attendees.Count(a => a.EventId == eventId);
        }

        public Dictionary<string, int> GetCheckInsByCategory(string eventId)
        {
            return Categories.ToDictionary(
                category => category,
                category => _attendees.Count(a =>
                    a.EventId == eventId && a.Category == category && a.CheckInStatus == "CheckedIn"));
        }

        public class DashboardMetrics
        {
            public int CheckedInCount { get; set; }
            public int TotalAttendees { get; set; }
            public double VIPCapacityPercentage { get; set; }
            public double GeneralCapacityPercentage { get; set; }
            public double StaffCapacityPercentage { get; set; }
        }

        public DashboardMetrics GetDashboardMetrics()
        {
            var eventAttendees = _attendees.Where(a => a.EventId == GetCurrentEvent().Id).ToList();

            double Share(string category)
            {
                var group = eventAttendees.Where(a => a.Category == category).ToList();
                return group.Count == 0 ? 0 : group.Count(a => a.CheckInStatus == "CheckedIn") * 100.0 / group.Count;
            }

            return new DashboardMetrics
            {
                CheckedInCount = eventAttendees.Count(a => a.CheckInStatus == "CheckedIn"),
                TotalAttendees = eventAttendees.Count,
                VIPCapacityPercentage = Share("VIP"),
                GeneralCapacityPercentage = Share("General"),
                StaffCapacityPercentage = Share("Staff")
            };
        }

        // ------------------------------------------------------------ Sync

        /// <summary>The venue server connection, when there is one. Gate taps go through it.</summary>
        public IVenueRemote? Remote { get; set; }

        /// <summary>What each entity looked like when last sent or received, as JSON, by sync key.</summary>
        private readonly Dictionary<string, string> _baseline = new();

        /// <summary>Everything, for a device that has just connected.</summary>
        public SyncDelta Snapshot()
        {
            var delta = new SyncDelta
            {
                Full = true,
                Event = _currentEvent,
                Attendees = _attendees.ToList(),
                Credentials = _credentials.ToList(),
                Zones = _zones.ToList(),
                Staff = _staff.ToList(),
                AccessLogs = _accessLogs.ToList(),
                CredentialEvents = _credentialEvents.ToList(),
                RollCall = new Dictionary<string, RollCallStatus>(_rollCall),
            };
            return delta;
        }

        /// <summary>
        /// What changed since the last call (or since <see cref="ResetBaseline"/>), found by
        /// comparing every entity with how it looked then. Pages don't have to report their edits:
        /// anything they changed shows up here.
        /// </summary>
        public SyncDelta TakeChanges()
        {
            var delta = new SyncDelta();
            var seen = new HashSet<string>();

            if (_currentEvent != null && Changed(SyncKeys.Event + _currentEvent.Id, _currentEvent, SyncJsonContext.Default.Event, seen))
                delta.Event = _currentEvent;
            foreach (var a in _attendees)
                if (Changed(SyncKeys.Attendee + a.Id, a, SyncJsonContext.Default.Attendee, seen)) delta.Attendees.Add(a);
            foreach (var c in _credentials)
                if (Changed(SyncKeys.Credential + c.Id, c, SyncJsonContext.Default.Credential, seen)) delta.Credentials.Add(c);
            foreach (var z in _zones)
                if (Changed(SyncKeys.Zone + z.Id, z, SyncJsonContext.Default.Zone, seen)) delta.Zones.Add(z);
            foreach (var m in _staff)
                if (Changed(SyncKeys.Staff + m.Id, m, SyncJsonContext.Default.StaffMember, seen)) delta.Staff.Add(m);

            // Logs and credential history are only ever added to, so knowing the Id is enough.
            foreach (var l in _accessLogs)
                if (Added(SyncKeys.AccessLog + l.Id, seen)) delta.AccessLogs.Add(l);
            foreach (var e in _credentialEvents)
                if (Added(SyncKeys.CredentialEvent + e.Id, seen)) delta.CredentialEvents.Add(e);
            foreach (var (id, status) in _rollCall)
            {
                string key = SyncKeys.RollCall + id, value = status.ToString();
                seen.Add(key);
                if (!_baseline.TryGetValue(key, out var old) || old != value)
                {
                    _baseline[key] = value;
                    delta.RollCall[id] = status;
                }
            }

            foreach (var key in _baseline.Keys.Where(k => !seen.Contains(k)).ToList())
            {
                _baseline.Remove(key);
                delta.Deleted.Add(key);
            }
            return delta;
        }

        /// <summary>Treat the current data as already in sync.</summary>
        public void ResetBaseline()
        {
            _baseline.Clear();
            TakeChanges();
        }

        private bool Changed<T>(string key, T entity, JsonTypeInfo<T> type, HashSet<string> seen)
        {
            seen.Add(key);
            string json = JsonSerializer.Serialize(entity, type);
            if (_baseline.TryGetValue(key, out var old) && old == json) return false;
            _baseline[key] = json;
            return true;
        }

        private bool Added(string key, HashSet<string> seen)
        {
            seen.Add(key);
            if (_baseline.ContainsKey(key)) return false;
            _baseline[key] = "";
            return true;
        }

        /// <summary>
        /// Takes in changes from another device. Existing records are updated in place, so pages
        /// holding on to them see the new values. Gate taps in it are raised through <see cref="GateTapped"/>.
        /// </summary>
        /// <param name="markAsSynced">
        /// True on a device: the changes came from the server, so don't send them back. False on
        /// the server: they came from one device and still have to go out to all the others.
        /// </param>
        public void ApplyDelta(SyncDelta delta, bool markAsSynced = true)
        {
            if (delta.Event != null)
            {
                if (_currentEvent == null || _currentEvent.Id != delta.Event.Id) _currentEvent = delta.Event;
                else Copy(delta.Event, _currentEvent);
            }

            Upsert(_attendees, delta.Attendees, a => a.Id, Copy);
            Upsert(_credentials, delta.Credentials, c => c.Id, Copy);
            Upsert(_zones, delta.Zones, z => z.Id, Copy);
            Upsert(_staff, delta.Staff, m => m.Id, Copy);
            Upsert(_accessLogs, delta.AccessLogs, l => l.Id, null);
            Upsert(_credentialEvents, delta.CredentialEvents, e => e.Id, null);
            foreach (var (id, status) in delta.RollCall) _rollCall[id] = status;

            foreach (var key in delta.Deleted)
            {
                int colon = key.IndexOf(':');
                if (colon < 0) continue;
                string prefix = key[..(colon + 1)], id = key[(colon + 1)..];
                switch (prefix)
                {
                    case SyncKeys.Attendee: _attendees.RemoveAll(a => a.Id == id); break;
                    case SyncKeys.Credential: _credentials.RemoveAll(c => c.Id == id); break;
                    case SyncKeys.Zone: _zones.RemoveAll(z => z.Id == id); break;
                    case SyncKeys.Staff: _staff.RemoveAll(m => m.Id == id); break;
                    case SyncKeys.AccessLog: _accessLogs.RemoveAll(l => l.Id == id); break;
                    case SyncKeys.CredentialEvent: _credentialEvents.RemoveAll(e => e.Id == id); break;
                    case SyncKeys.RollCall: _rollCall.Remove(id); break;
                }
            }

            if (delta.Full)
            {
                Keep(_attendees, delta.Attendees, a => a.Id);
                Keep(_credentials, delta.Credentials, c => c.Id);
                Keep(_zones, delta.Zones, z => z.Id);
                Keep(_staff, delta.Staff, m => m.Id);
                Keep(_accessLogs, delta.AccessLogs, l => l.Id);
                Keep(_credentialEvents, delta.CredentialEvents, e => e.Id);
                foreach (var id in _rollCall.Keys.Where(k => !delta.RollCall.ContainsKey(k)).ToList()) _rollCall.Remove(id);
                var ids = _attendees.Select(a => a.Id).ToHashSet();
                _recentTaps.RemoveAll(t => !ids.Contains(t.Attendee.Id));
                if (markAsSynced) ResetBaseline();
            }
            else if (markAsSynced)
            {
                // What we just received is what the server has: remember it as sent.
                foreach (var key in delta.Deleted) _baseline.Remove(key);
                var ignore = new HashSet<string>();
                if (delta.Event != null) Changed(SyncKeys.Event + _currentEvent!.Id, _currentEvent, SyncJsonContext.Default.Event, ignore);
                foreach (var a in delta.Attendees) Absorb(SyncKeys.Attendee + a.Id, _attendees.FirstOrDefault(x => x.Id == a.Id), SyncJsonContext.Default.Attendee);
                foreach (var c in delta.Credentials) Absorb(SyncKeys.Credential + c.Id, _credentials.FirstOrDefault(x => x.Id == c.Id), SyncJsonContext.Default.Credential);
                foreach (var z in delta.Zones) Absorb(SyncKeys.Zone + z.Id, _zones.FirstOrDefault(x => x.Id == z.Id), SyncJsonContext.Default.Zone);
                foreach (var m in delta.Staff) Absorb(SyncKeys.Staff + m.Id, _staff.FirstOrDefault(x => x.Id == m.Id), SyncJsonContext.Default.StaffMember);
                foreach (var l in delta.AccessLogs) _baseline[SyncKeys.AccessLog + l.Id] = "";
                foreach (var e in delta.CredentialEvents) _baseline[SyncKeys.CredentialEvent + e.Id] = "";
                foreach (var (id, status) in delta.RollCall) _baseline[SyncKeys.RollCall + id] = status.ToString();
            }

            // A gate tap only moves people; pages follow those through GateTapped, the same as
            // for local taps, so don't make every page reload for each one.
            var tapped = delta.Taps.Select(t => t.AttendeeId).ToHashSet();
            bool onlyTaps = !delta.Full && delta.Taps.Count > 0 && delta.Event == null && delta.Credentials.Count == 0 &&
                            delta.Zones.Count == 0 && delta.Staff.Count == 0 && delta.CredentialEvents.Count == 0 &&
                            delta.RollCall.Count == 0 && delta.Deleted.Count == 0 &&
                            delta.Attendees.All(a => tapped.Contains(a.Id));
            if (!onlyTaps) RaiseChanged();

            foreach (var t in delta.Taps)
            {
                var attendee = GetAttendee(t.AttendeeId);
                if (attendee == null) continue;
                var tap = new GateTap(t.Time, attendee, t.Gate, t.FromZone, t.ToZone, t.Kind, t.Reason);
                _recentTaps.Insert(0, tap);
                if (_recentTaps.Count > 50) _recentTaps.RemoveAt(_recentTaps.Count - 1);
                GateTapped?.Invoke(this, tap);
            }
        }

        public static SyncTap ToSyncTap(GateTap tap) =>
            new(tap.Time, tap.Attendee.Id, tap.Gate, tap.FromZone, tap.ToZone, tap.Kind, tap.Reason);

        private void Absorb<T>(string key, T? local, JsonTypeInfo<T> type) where T : class
        {
            if (local != null) _baseline[key] = JsonSerializer.Serialize(local, type);
        }

        private static void Upsert<T>(List<T> list, List<T> incoming, Func<T, string> id, Action<T, T>? copy)
        {
            if (incoming.Count == 0) return;
            var byId = new Dictionary<string, T>();
            foreach (var item in list) byId[id(item)] = item;
            foreach (var item in incoming)
            {
                if (byId.TryGetValue(id(item), out var existing))
                {
                    copy?.Invoke(item, existing);
                }
                else
                {
                    list.Add(item);
                    byId[id(item)] = item;
                }
            }
        }

        private static void Keep<T>(List<T> list, List<T> wanted, Func<T, string> id)
        {
            var ids = wanted.Select(id).ToHashSet();
            list.RemoveAll(item => !ids.Contains(id(item)));
        }

        private static void Copy(Event from, Event to)
        {
            to.Name = from.Name; to.Venue = from.Venue; to.StartDate = from.StartDate; to.EndDate = from.EndDate;
            to.TotalCapacity = from.TotalCapacity; to.Status = from.Status; to.CreatedAt = from.CreatedAt;
            to.EvacuationStartedAt = from.EvacuationStartedAt; to.EvacuationMessage = from.EvacuationMessage;
            to.EvacuationStartedBy = from.EvacuationStartedBy; to.EvacuationHeldZones = from.EvacuationHeldZones.ToList();
        }

        private static void Copy(Attendee from, Attendee to)
        {
            to.EventId = from.EventId; to.FirstName = from.FirstName; to.LastName = from.LastName; to.Email = from.Email;
            to.Category = from.Category; to.CheckInStatus = from.CheckInStatus; to.CheckInTime = from.CheckInTime;
            to.CredentialId = from.CredentialId; to.CurrentZone = from.CurrentZone; to.IsActive = from.IsActive;
            to.CreatedAt = from.CreatedAt;
        }

        private static void Copy(Credential from, Credential to)
        {
            to.AttendeeId = from.AttendeeId; to.CredentialCode = from.CredentialCode; to.Status = from.Status;
            to.IssuedAt = from.IssuedAt; to.RevokedAt = from.RevokedAt; to.RevocationReason = from.RevocationReason;
        }

        private static void Copy(Zone from, Zone to)
        {
            to.Name = from.Name; to.Description = from.Description; to.Gates = from.Gates;
            to.AllowedCategories = from.AllowedCategories; to.MaxOccupancy = from.MaxOccupancy;
            to.AllowReentry = from.AllowReentry; to.OpenFrom = from.OpenFrom; to.OpenUntil = from.OpenUntil;
            to.EntriesHeld = from.EntriesHeld;
        }

        private static void Copy(StaffMember from, StaffMember to)
        {
            to.FullName = from.FullName; to.Email = from.Email; to.Role = from.Role; to.IsActive = from.IsActive;
        }

        /// <summary>This app's own copy. (A venue server hosted in the app keeps a separate one.)</summary>
        private static VenueData? _instance;

        public static VenueData GetInstance()
        {
            return _instance ??= new VenueData();
        }
    }
}
