using System;
using System.Collections.Generic;
using System.Linq;
using TapSync.Models;

namespace TapSync.Services
{
    /// <summary>
    /// In-memory data store for the demo. Everything resets when the app restarts.
    /// Pages subscribe to <see cref="DataChanged"/> to refresh after edits elsewhere.
    /// </summary>
    public class MockDataService
    {
        public static readonly string[] Categories = { "General", "VIP", "Staff", "Press" };
        public static readonly string[] CheckInStatuses = { "Registered", "CheckedIn", "Departed" };

        private static Event? _currentEvent;
        private static readonly List<Attendee> _attendees = new();
        private static readonly List<Credential> _credentials = new();
        private static readonly List<AccessLog> _accessLogs = new();
        private static readonly List<CredentialEvent> _credentialEvents = new();
        private static readonly List<Zone> _zones = new();
        private static readonly List<StaffMember> _staff = new();
        private static readonly Dictionary<string, RollCallStatus> _rollCall = new();

        public event EventHandler? DataChanged;

        public DateTime RollCallLastSynced { get; private set; } = DateTime.Now;

        public MockDataService()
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

        private static void SeedZones()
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

        private static void SeedStaff()
        {
            _staff.Add(new StaffMember { FullName = "Priya Fernando", Email = "priya.fernando@example.com", Role = StaffRoles.Organizer });
            _staff.Add(new StaffMember { FullName = "Kasun Perera", Email = "kasun.perera@example.com", Role = StaffRoles.Supervisor });
            _staff.Add(new StaffMember { FullName = "Nimali Silva", Email = "nimali.silva@example.com", Role = StaffRoles.GateStaff });
            _staff.Add(new StaffMember { FullName = "Tom Becker", Email = "tom.becker@example.com", Role = StaffRoles.GateStaff, IsActive = false });
        }

        private static string NewId(string prefix) => $"{prefix}-{Guid.NewGuid().ToString()[..8]}";

        private static Zone? PickZoneFor(string category)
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

        private static Credential IssueCredential(Attendee attendee, DateTime when, string note)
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

        private static void AddCredentialEvent(string attendeeId, string action, string code, string note, DateTime when)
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

        private static MockDataService? _instance;

        public static MockDataService GetInstance()
        {
            return _instance ??= new MockDataService();
        }
    }
}
