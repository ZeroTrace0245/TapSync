using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TapSync.Models;

namespace TapSync.Services
{
    public sealed class CsvImportResult
    {
        public List<Attendee> Attendees { get; } = new();
        public List<string> Errors { get; } = new();
        public int SkippedDuplicates { get; set; }
    }

    /// <summary>Reads and writes attendee lists as CSV, which Excel opens and saves directly.</summary>
    public static class CsvService
    {
        private static readonly string[] Header = { "FirstName", "LastName", "Email", "Category", "Status", "CheckInTime" };

        public static void ExportAttendees(IEnumerable<Attendee> attendees, string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", Header));
            foreach (var a in attendees)
            {
                sb.AppendLine(string.Join(",", new[]
                {
                    a.FirstName,
                    a.LastName,
                    a.Email,
                    a.Category,
                    a.CheckInStatus,
                    a.CheckInTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm") ?? ""
                }.Select(Escape)));
            }

            // UTF-8 with BOM so Excel shows accented names correctly.
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        /// <summary>
        /// The peak report: one row per zone with its busiest moment, entries, people turned away
        /// and average stay, worked out from the access log.
        /// </summary>
        public static void ExportPeakReport(IEnumerable<ZoneReport> zones, string path)
        {
            var sb = new StringBuilder();
            sb.AppendLine(string.Join(",", new[]
            {
                "Zone", "Limit", "PeakInside", "PeakTime", "PeakPercentOfLimit", "Entries",
                "TurnedAway", "AverageStayMinutes", "VisitsCounted", "MainReasonTurnedAway"
            }));
            foreach (var z in zones)
            {
                sb.AppendLine(string.Join(",", new[]
                {
                    z.Zone,
                    z.Limit > 0 ? z.Limit.ToString() : "",
                    z.PeakInside.ToString(),
                    z.PeakTime?.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") ?? "",
                    z.Limit > 0 ? Math.Round(100.0 * z.PeakInside / z.Limit).ToString() : "",
                    z.Entries.ToString(),
                    z.TurnedAway.ToString(),
                    z.AverageStayMinutes?.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) ?? "",
                    z.Visits.ToString(),
                    z.TopReason ?? ""
                }.Select(Escape)));
            }
            File.WriteAllText(path, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
        }

        /// <summary>
        /// Parses a CSV with at least FirstName, LastName and Email columns (any order, header required).
        /// Rows with problems are reported in <see cref="CsvImportResult.Errors"/> and left out.
        /// </summary>
        public static CsvImportResult ImportAttendees(string path, Func<string, bool> emailExists)
        {
            var result = new CsvImportResult();
            var rows = ParseRows(File.ReadAllText(path)).ToList();
            if (rows.Count == 0)
            {
                result.Errors.Add("The file is empty.");
                return result;
            }

            var header = rows[0].Select(h => h.Trim().Replace(" ", "")).ToList();
            int Col(string name) => header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));

            int first = Col("FirstName"), last = Col("LastName"), email = Col("Email");
            int category = Col("Category"), status = Col("Status");

            if (first < 0 || last < 0 || email < 0)
            {
                result.Errors.Add("The first row must be a header containing FirstName, LastName and Email columns.");
                return result;
            }

            var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 1; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row.All(string.IsNullOrWhiteSpace)) continue;

                string Get(int index) => index >= 0 && index < row.Count ? row[index].Trim() : "";
                int line = i + 1;

                var attendee = new Attendee
                {
                    FirstName = Get(first),
                    LastName = Get(last),
                    Email = Get(email),
                    Category = string.IsNullOrEmpty(Get(category)) ? "General" : Get(category),
                    CheckInStatus = "Registered"
                };

                if (attendee.FirstName.Length == 0 || attendee.LastName.Length == 0)
                {
                    result.Errors.Add($"Row {line}: first and last name are required.");
                    continue;
                }
                if (!attendee.Email.Contains('@') || attendee.Email.Contains(' '))
                {
                    result.Errors.Add($"Row {line}: '{attendee.Email}' is not a valid email address.");
                    continue;
                }

                var matchedCategory = VenueData.Categories
                    .FirstOrDefault(c => c.Equals(attendee.Category, StringComparison.OrdinalIgnoreCase));
                if (matchedCategory == null)
                {
                    result.Errors.Add($"Row {line}: unknown category '{attendee.Category}'. Use General, VIP, Staff or Press.");
                    continue;
                }
                attendee.Category = matchedCategory;

                var matchedStatus = VenueData.CheckInStatuses
                    .FirstOrDefault(s => s.Equals(Get(status).Replace(" ", ""), StringComparison.OrdinalIgnoreCase));
                if (matchedStatus != null)
                {
                    attendee.CheckInStatus = matchedStatus;
                }

                if (emailExists(attendee.Email) || !seenEmails.Add(attendee.Email))
                {
                    result.SkippedDuplicates++;
                    continue;
                }

                result.Attendees.Add(attendee);
            }

            return result;
        }

        private static string Escape(string value)
        {
            if (value.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return value;
            return "\"" + value.Replace("\"", "\"\"") + "\"";
        }

        /// <summary>RFC 4180 parser: handles quoted fields, escaped quotes and line breaks inside quotes.</summary>
        private static IEnumerable<List<string>> ParseRows(string text)
        {
            var row = new List<string>();
            var field = new StringBuilder();
            bool inQuotes = false;

            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];

                if (inQuotes)
                {
                    if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else if (c == '"') inQuotes = false;
                    else field.Append(c);
                    continue;
                }

                switch (c)
                {
                    case '"':
                        inQuotes = true;
                        break;
                    case ',':
                        row.Add(field.ToString());
                        field.Clear();
                        break;
                    case '\r':
                        break;
                    case '\n':
                        row.Add(field.ToString());
                        field.Clear();
                        yield return row;
                        row = new List<string>();
                        break;
                    case '﻿':
                        break; // byte-order mark
                    default:
                        field.Append(c);
                        break;
                }
            }

            if (field.Length > 0 || row.Count > 0)
            {
                row.Add(field.ToString());
                yield return row;
            }
        }
    }
}
