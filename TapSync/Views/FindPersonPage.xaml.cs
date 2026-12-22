using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TapSync.Models;
using TapSync.Services;
using Windows.UI;

namespace TapSync.Views
{
    /// <summary>One match in the Find a person list.</summary>
    public sealed class PersonRow
    {
        public required Attendee Attendee { get; init; }
        public string Name => Attendee.FullName;
        public string Initials => UiHelpers.Initials(Attendee);
        public Brush CategoryBrush => UiHelpers.CategoryBrush(Attendee.Category);
        public string Where { get; init; } = "";

        /// <summary>What screen readers say for the row.</summary>
        public override string ToString() => $"{Name}, {Where}";
    }

    /// <summary>One gate tap in a person's history.</summary>
    public sealed class PersonTapRow
    {
        public string Time { get; init; } = "";
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";
        public Brush Dot { get; init; } = new SolidColorBrush(Colors.Gray);

        public override string ToString() => $"{Time}, {Title}, {Detail}";
    }

    /// <summary>
    /// Search anyone by name, email or wristband code and see where they are now (the zone they
    /// last tapped into), when and where they last tapped, their roll call status and every tap.
    /// Updates live as they move.
    /// </summary>
    public sealed partial class FindPersonPage : Page
    {
        private const int MaxResults = 50;
        private readonly VenueData _data = VenueData.GetInstance();
        private Attendee? _selected;

        public FindPersonPage()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _data.DataChanged += Data_Changed;
                _data.GateTapped += Data_GateTapped;
                Search();
                SearchBox.Focus(FocusState.Programmatic);
            };
            Unloaded += (_, _) =>
            {
                _data.DataChanged -= Data_Changed;
                _data.GateTapped -= Data_GateTapped;
            };
        }

        private void Data_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
        {
            // They may have been removed on another device.
            if (_selected != null && _data.GetAttendee(_selected.Id) == null) _selected = null;
            Search(keepSelection: true);
        });

        private void Data_GateTapped(object? sender, GateTap tap)
        {
            if (_selected != null && tap.Attendee.Id == _selected.Id) ShowPerson();
        }

        // ------------------------------------------------------------ Searching

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
        {
            if (args.Reason == AutoSuggestionBoxTextChangeReason.UserInput) Search();
        }

        private void SearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
        {
            Search();
            if (ResultList.Items.Count > 0) ResultList.SelectedIndex = 0;
        }

        private void Search(bool keepSelection = false)
        {
            string query = SearchBox.Text.Trim();
            var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            var matches = _data.GetAllAttendees()
                .Where(a => words.All(w => Matches(a, w)))
                // People inside first: they're the ones you're usually looking for.
                .OrderBy(a => a.CheckInStatus == "CheckedIn" ? 0 : 1)
                .ThenBy(a => a.FirstName).ThenBy(a => a.LastName)
                .Take(MaxResults)
                .Select(a => new PersonRow { Attendee = a, Where = WhereShort(a) })
                .ToList();

            var keep = keepSelection ? _selected : null;
            ResultList.ItemsSource = matches;
            NoResultsText.Text = query.Length == 0 ? "Nobody registered yet." : $"Nobody matches \"{query}\".";
            NoResultsText.Visibility = matches.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            if (keep != null)
            {
                ResultList.SelectedItem = matches.FirstOrDefault(m => m.Attendee.Id == keep.Id);
                _selected = keep;
                ShowPerson();
            }
            else if (matches.Count == 1)
            {
                ResultList.SelectedIndex = 0;
            }
        }

        private bool Matches(Attendee a, string word)
        {
            if (a.FirstName.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
                a.LastName.Contains(word, StringComparison.CurrentCultureIgnoreCase) ||
                a.Email.Contains(word, StringComparison.CurrentCultureIgnoreCase)) return true;
            var credential = _data.GetLatestCredential(a.Id);
            return credential != null && credential.CredentialCode.Contains(word, StringComparison.OrdinalIgnoreCase);
        }

        private static string WhereShort(Attendee a) => a.CheckInStatus switch
        {
            "CheckedIn" => $"{a.Category} · in {a.CurrentZone ?? "the venue"}",
            "Departed" => $"{a.Category} · left the venue",
            _ => $"{a.Category} · not arrived",
        };

        private void ResultList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (ResultList.SelectedItem is PersonRow row)
            {
                _selected = row.Attendee;
                ShowPerson();
            }
        }

        // ------------------------------------------------------------ One person

        private void ShowPerson()
        {
            var a = _selected;
            EmptyCard.Visibility = a == null ? Visibility.Visible : Visibility.Collapsed;
            DetailPanel.Visibility = a == null ? Visibility.Collapsed : Visibility.Visible;
            if (a == null) return;

            var ev = _data.GetCurrentEvent();
            var logs = _data.GetAccessLogsByAttendee(a.Id)
                            .Where(l => l.EventId == ev.Id)
                            .OrderByDescending(l => l.AccessTime)
                            .ToList();
            var last = logs.FirstOrDefault();
            var credential = _data.GetActiveCredential(a.Id) ?? _data.GetLatestCredential(a.Id);

            AvatarBorder.Background = UiHelpers.CategoryBrush(a.Category);
            AvatarText.Text = UiHelpers.Initials(a);
            NameText.Text = a.FullName;
            InfoText.Text = string.Join(" · ", new[]
            {
                a.Category,
                a.Email,
                credential == null ? "no wristband" : $"wristband {credential.CredentialCode}" + (credential.Status != "Active" ? $" ({credential.Status.ToLowerInvariant()})" : "")
            }.Where(s => !string.IsNullOrEmpty(s)));

            switch (a.CheckInStatus)
            {
                case "CheckedIn":
                    WhereLabel.Text = "Last seen in";
                    WhereText.Text = a.CurrentZone ?? "Inside, zone unknown";
                    break;
                case "Departed":
                    WhereLabel.Text = "Where";
                    WhereText.Text = "Left the venue";
                    break;
                default:
                    WhereLabel.Text = "Where";
                    WhereText.Text = "Hasn't arrived yet";
                    break;
            }

            LastTapText.Text = last == null
                ? (a.CheckInStatus == "CheckedIn" ? $"Checked in {UiHelpers.FriendlyTime(a.CheckInTime)}, no gate taps since." : "No gate taps yet.")
                : $"Last tap {Ago(last.AccessTime)} at {last.Gate} ({last.AccessTime.ToLocalTime():t})" +
                  (last.Status == "Denied" ? $": turned away. {last.Reason}" : ".");

            // Roll call only matters for people inside.
            bool inside = a.CheckInStatus == "CheckedIn";
            RollCallCard.Visibility = inside ? Visibility.Visible : Visibility.Collapsed;
            if (inside)
            {
                var status = _data.GetRollCallStatus(a.Id);
                RollCallText.Text = status switch
                {
                    RollCallStatus.AccountedFor => "Accounted for.",
                    RollCallStatus.Missing => "Marked missing.",
                    _ => _data.IsEvacuating ? "Not yet accounted for in this evacuation." : "Not marked."
                };
                RollCallText.Foreground = status == RollCallStatus.Missing
                    ? new SolidColorBrush(Color.FromArgb(255, 220, 50, 40))
                    : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"];
                AccountedButton.Content = status == RollCallStatus.AccountedFor ? "Clear" : "Accounted for";
                MissingButton.Content = status == RollCallStatus.Missing ? "Found" : "Missing";
            }

            TapsSubtitle.Text = logs.Count == 0 ? "" : $"{logs.Count} tap{(logs.Count == 1 ? "" : "s")}, newest first.";
            TapList.ItemsSource = logs.Take(200).Select(TapRow).ToList();
            NoTapsText.Visibility = logs.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private static PersonTapRow TapRow(AccessLog log)
        {
            var local = log.AccessTime.ToLocalTime();
            bool denied = log.Status == "Denied";
            string title = log.Kind switch
            {
                nameof(GateTapKind.Entered) when log.FromZone != null => $"{log.FromZone} → {log.ToZone}",
                nameof(GateTapKind.Entered) => $"Arrived in {log.ToZone}",
                nameof(GateTapKind.Left) => $"Left the venue{(log.FromZone != null ? $" from {log.FromZone}" : "")}",
                nameof(GateTapKind.Denied) => $"Turned away from {log.ToZone}",
                _ => denied ? "Turned away" : "Let in",
            };
            var color = denied ? Color.FromArgb(255, 220, 50, 40)
                : log.Kind == nameof(GateTapKind.Left) ? Color.FromArgb(255, 100, 116, 139)
                : Color.FromArgb(255, 16, 156, 16);
            return new PersonTapRow
            {
                Time = local.Date == DateTime.Today ? local.ToString("T") : local.ToString("g"),
                Title = title,
                Detail = denied ? $"{log.Gate} · {log.Reason}" : log.Gate,
                Dot = new SolidColorBrush(color)
            };
        }

        private static string Ago(DateTime utc)
        {
            var t = DateTime.UtcNow - utc;
            return t.TotalSeconds < 60 ? "just now"
                : t.TotalMinutes < 60 ? $"{(int)t.TotalMinutes} min ago"
                : t.TotalHours < 24 ? $"{(int)t.TotalHours} h {t.Minutes} min ago"
                : $"{(int)t.TotalDays} days ago";
        }

        private void Accounted_Click(object sender, RoutedEventArgs e) => Toggle(RollCallStatus.AccountedFor);

        private void Missing_Click(object sender, RoutedEventArgs e) => Toggle(RollCallStatus.Missing);

        private void Toggle(RollCallStatus status)
        {
            if (_selected == null) return;
            var current = _data.GetRollCallStatus(_selected.Id);
            _data.SetRollCallStatus(_selected.Id, current == status ? RollCallStatus.Unaccounted : status);
        }
    }
}
