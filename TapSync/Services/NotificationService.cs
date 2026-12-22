using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;

namespace TapSync.Services
{
    public enum NoticeLevel { Info, Warning, Critical }

    /// <summary>Something worth telling the duty manager about.</summary>
    public sealed record Notice(string Key, string Title, string Message, NoticeLevel Level);

    /// <summary>How the last attempt to send through a channel went.</summary>
    public sealed record SendResult(DateTime Time, string ChannelId, string Title, bool Ok, string? Error);

    /// <summary>
    /// Sends crowd alerts, quiet gates and evacuations to people away from the screen: a Teams or
    /// Slack channel, Discord, any webhook, or email.
    ///
    /// When devices share a venue server they all see the same alerts, so only one of them should
    /// send: the PC hosting the server, or a PC working on its own. Connected devices stay quiet.
    /// </summary>
    public sealed class NotificationService
    {
        /// <summary>The same alert isn't sent again within this time.</summary>
        public static readonly TimeSpan RepeatAfter = TimeSpan.FromMinutes(10);

        private static NotificationService? _instance;

        /// <summary>Create it from the UI thread.</summary>
        public static NotificationService Instance => _instance ??= new NotificationService();

        private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };

        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly VenueData _data = VenueData.GetInstance();
        private readonly CrowdWatchService _watch = CrowdWatchService.Instance;
        private readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();

        private readonly Dictionary<string, ZoneAlertLevel> _sentZoneLevels = new();
        private readonly HashSet<string> _sentGates = new();
        private readonly Dictionary<string, DateTime> _lastSent = new();
        private readonly List<SendResult> _history = new();
        private bool _wasEvacuating;

        /// <summary>Raised on the UI thread after each send, for the Settings page.</summary>
        public event EventHandler? Sent;

        /// <summary>Most recent first.</summary>
        public IReadOnlyList<SendResult> History => _history;

        private NotificationService()
        {
            _wasEvacuating = _data.IsEvacuating;
            _watch.AlertsChanged += (_, _) => CheckZones();
            _watch.GateHealthChanged += (_, _) => CheckGates();
            _data.DataChanged += (_, _) => _ui.TryEnqueue(CheckEvacuation);
        }

        /// <summary>
        /// Whether this PC sends. A device connected to someone else's venue server doesn't, so a
        /// phone gets one message per alert, not one from every PC at the venue.
        /// </summary>
        public bool IsSender => _settings.Current.VenueMode != VenueModes.Connect;

        // ------------------------------------------------------------ What to send

        private void CheckZones()
        {
            var active = _watch.ActiveAlerts.ToDictionary(a => a.ZoneName);
            foreach (var zone in _sentZoneLevels.Keys.Where(z => !active.ContainsKey(z)).ToList())
            {
                _sentZoneLevels.Remove(zone); // calmed down: a new alert later is news again
            }

            foreach (var alert in active.Values)
            {
                bool wanted = alert.Level == ZoneAlertLevel.FillingFast ? _settings.Current.NotifyFillingFast : _settings.Current.NotifyZoneFull;
                if (!wanted) continue;
                if (_sentZoneLevels.TryGetValue(alert.ZoneName, out var sent) && sent >= alert.Level) continue;

                _sentZoneLevels[alert.ZoneName] = alert.Level;
                Send(new Notice($"zone:{alert.ZoneName}:{alert.Level}", alert.Title, alert.Message,
                                alert.Level == ZoneAlertLevel.FillingFast ? NoticeLevel.Warning : NoticeLevel.Critical));
            }
        }

        private void CheckGates()
        {
            var quiet = _watch.QuietGates.ToDictionary(g => g.Gate);
            _sentGates.RemoveWhere(g => !quiet.ContainsKey(g));
            if (!_settings.Current.NotifyGateQuiet) return;

            foreach (var gate in quiet.Values.Where(g => !_sentGates.Contains(g.Gate)))
            {
                _sentGates.Add(gate.Gate);
                Send(new Notice($"gate:{gate.Gate}", $"{gate.Gate} has gone quiet",
                    $"No taps at {gate.Gate} ({gate.Zone}) for {CrowdWatchService.FormatMinutes(gate.QuietMinutes)} while other gates are busy. " +
                    "Check that its reader is plugged in and working.", NoticeLevel.Warning));
            }
        }

        private void CheckEvacuation()
        {
            var ev = _data.GetCurrentEvent();
            bool evacuating = ev.IsEvacuating;
            if (evacuating == _wasEvacuating) return;
            _wasEvacuating = evacuating;
            if (!_settings.Current.NotifyEvacuation) return;

            if (evacuating)
            {
                int inside = _data.GetPeopleInside().Count;
                Send(new Notice("evacuation", "EVACUATION STARTED",
                    (ev.EvacuationMessage != null ? ev.EvacuationMessage + "\n" : "") +
                    $"Started {ev.EvacuationStartedAt!.Value.ToLocalTime():t}" +
                    (ev.EvacuationStartedBy != null ? $" by {ev.EvacuationStartedBy}" : "") +
                    $". {inside} people inside to account for. All gates are turning people away.",
                    NoticeLevel.Critical), force: true);
            }
            else
            {
                Send(new Notice("evacuation-ended", "Evacuation ended",
                    $"Ended at {DateTime.Now:t}. Zones are letting people in again.", NoticeLevel.Info), force: true);
            }
        }

        // ------------------------------------------------------------ Sending

        /// <summary>Sends to every enabled channel, unless this PC isn't the sender or it went out recently.</summary>
        public void Send(Notice notice, bool force = false)
        {
            if (!IsSender) return;
            var channels = _settings.Current.AlertChannels.Where(c => c.Enabled).ToList();
            if (channels.Count == 0) return;

            var now = DateTime.Now;
            if (!force && _lastSent.TryGetValue(notice.Key, out var last) && now - last < RepeatAfter) return;
            _lastSent[notice.Key] = now;

            foreach (var channel in channels) _ = SendToAsync(channel, notice);
        }

        /// <summary>Sends a test message to one channel and reports how it went.</summary>
        public Task<SendResult> SendTestAsync(AlertChannel channel) =>
            SendToAsync(channel, new Notice("test", "Test from TapSync",
                $"If you can read this, TapSync alerts reach this {Describe(channel.Kind)}. Sent from {Environment.MachineName}.",
                NoticeLevel.Info));

        private async Task<SendResult> SendToAsync(AlertChannel channel, Notice notice)
        {
            SendResult result;
            try
            {
                string target = Unprotect(channel.ProtectedTarget);
                string eventName = _data.GetCurrentEvent().Name;
                if (channel.Kind == AlertChannelKinds.Email) await SendEmailAsync(target, notice, eventName);
                else await PostAsync(channel.Kind, target, notice, eventName);
                result = new SendResult(DateTime.Now, channel.Id, notice.Title, true, null);
            }
            catch (Exception ex)
            {
                result = new SendResult(DateTime.Now, channel.Id, notice.Title, false, Friendly(ex));
            }

            _ui.TryEnqueue(() =>
            {
                _history.Insert(0, result);
                if (_history.Count > 30) _history.RemoveAt(_history.Count - 1);
                Sent?.Invoke(this, EventArgs.Empty);
            });
            return result;
        }

        private static async Task PostAsync(string kind, string url, Notice notice, string eventName)
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) throw new InvalidOperationException("The webhook address isn't a valid web address.");
            string footer = $"TapSync · {eventName} · {DateTime.Now:t}";
            string icon = notice.Level switch { NoticeLevel.Critical => "🚨", NoticeLevel.Warning => "⚠️", _ => "ℹ️" };

            JsonNode body = kind switch
            {
                AlertChannelKinds.Slack => new JsonObject { ["text"] = $"{icon} *{notice.Title}*\n{notice.Message}\n_{footer}_" },
                AlertChannelKinds.Discord => new JsonObject { ["content"] = Truncate($"{icon} **{notice.Title}**\n{notice.Message}\n*{footer}*", 1900) },
                AlertChannelKinds.Teams => TeamsCard(notice, footer),
                _ => new JsonObject
                {
                    ["source"] = "TapSync",
                    ["event"] = eventName,
                    ["key"] = notice.Key,
                    ["level"] = notice.Level.ToString().ToLowerInvariant(),
                    ["title"] = notice.Title,
                    ["message"] = notice.Message,
                    ["time"] = DateTimeOffset.Now.ToString("o")
                },
            };

            using var content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
            using var response = await Http.PostAsync(uri, content);
            if (!response.IsSuccessStatusCode)
            {
                string detail = await response.Content.ReadAsStringAsync();
                throw new InvalidOperationException($"The service answered {(int)response.StatusCode} {response.ReasonPhrase}." +
                                                    (detail.Length > 0 ? " " + Truncate(detail, 200) : ""));
            }
        }

        /// <summary>An Adaptive Card, which Teams' "When a Teams webhook request is received" workflow posts to a channel.</summary>
        private static JsonNode TeamsCard(Notice notice, string footer) => new JsonObject
        {
            ["type"] = "message",
            ["attachments"] = new JsonArray
            {
                new JsonObject
                {
                    ["contentType"] = "application/vnd.microsoft.card.adaptive",
                    ["content"] = new JsonObject
                    {
                        ["$schema"] = "http://adaptivecards.io/schemas/adaptive-card.json",
                        ["type"] = "AdaptiveCard",
                        ["version"] = "1.4",
                        ["body"] = new JsonArray
                        {
                            new JsonObject
                            {
                                ["type"] = "TextBlock", ["text"] = notice.Title, ["weight"] = "Bolder", ["size"] = "Medium", ["wrap"] = true,
                                ["color"] = notice.Level switch { NoticeLevel.Critical => "Attention", NoticeLevel.Warning => "Warning", _ => "Default" }
                            },
                            new JsonObject { ["type"] = "TextBlock", ["text"] = notice.Message, ["wrap"] = true },
                            new JsonObject { ["type"] = "TextBlock", ["text"] = footer, ["isSubtle"] = true, ["size"] = "Small", ["wrap"] = true },
                        }
                    }
                }
            }
        };

        private async Task SendEmailAsync(string recipients, Notice notice, string eventName)
        {
            var smtp = _settings.Current.Smtp;
            if (string.IsNullOrWhiteSpace(smtp.Host)) throw new InvalidOperationException("Set up the email server first (Settings > Alerts > Email server).");

            var to = recipients.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            if (to.Length == 0) throw new InvalidOperationException("No email addresses to send to.");
            string from = string.IsNullOrWhiteSpace(smtp.From) ? smtp.UserName : smtp.From;

            using var message = new MailMessage
            {
                From = new MailAddress(from, "TapSync"),
                Subject = $"[TapSync] {notice.Title}",
                Body = $"{notice.Message}\n\n{eventName} · {DateTime.Now:f}\nSent by TapSync on {Environment.MachineName}.",
                Priority = notice.Level == NoticeLevel.Critical ? MailPriority.High : MailPriority.Normal
            };
            foreach (var address in to) message.To.Add(address);

            using var client = new SmtpClient(smtp.Host, smtp.Port) { EnableSsl = smtp.UseSsl, Timeout = 20000 };
            if (!string.IsNullOrEmpty(smtp.UserName))
            {
                client.Credentials = new NetworkCredential(smtp.UserName, Unprotect(smtp.ProtectedPassword));
            }
            await client.SendMailAsync(message);
        }

        // ------------------------------------------------------------ Helpers

        /// <summary>Encrypts for the current Windows user, so the settings file alone is no use to anyone else.</summary>
        public static string Protect(string plain) =>
            string.IsNullOrEmpty(plain) ? "" :
            Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser));

        public static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored)) return "";
            try
            {
                return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(stored), Entropy, DataProtectionScope.CurrentUser));
            }
            catch (Exception ex) when (ex is CryptographicException or FormatException)
            {
                throw new InvalidOperationException("This was saved by another Windows user or PC. Enter it again.", ex);
            }
        }

        private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TapSync alert channel");

        public static string Describe(string kind) => kind switch
        {
            AlertChannelKinds.Teams => "Teams channel",
            AlertChannelKinds.Slack => "Slack channel",
            AlertChannelKinds.Discord => "Discord channel",
            AlertChannelKinds.Email => "email address",
            _ => "webhook",
        };

        private static string Friendly(Exception ex) => ex switch
        {
            TaskCanceledException => "No answer within 15 seconds. Check the address and this PC's internet connection.",
            HttpRequestException h => $"Couldn't reach it: {h.Message}",
            SmtpException s => $"The email server refused: {s.Message}",
            _ => ex.Message,
        };

        private static string Truncate(string text, int max) => text.Length <= max ? text : text[..max] + "…";
    }
}
