using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TapSync.Models;
using TapSync.Services;
using Windows.UI;

namespace TapSync.Views
{
    public sealed class RollCallRow
    {
        public RollCallRow(Attendee a, RollCallStatus status)
        {
            Id = a.Id;
            Name = a.FullName;
            Initials = UiHelpers.Initials(a);
            Detail = $"{a.Category} · checked in {UiHelpers.FriendlyTime(a.CheckInTime)}";
            StatusLabel = status switch
            {
                RollCallStatus.AccountedFor => "Accounted for",
                RollCallStatus.Missing => "Missing",
                _ => "Unaccounted"
            };
            var color = status switch
            {
                RollCallStatus.AccountedFor => UiHelpers.StatusColor("AccountedFor"),
                RollCallStatus.Missing => UiHelpers.StatusColor("Missing"),
                _ => Color.FromArgb(255, 230, 160, 0)
            };
            StatusDot = new SolidColorBrush(color);
            StatusFill = UiHelpers.SoftBrush(color);
        }

        public string Id { get; }
        public string Name { get; }
        public string Initials { get; }
        public string Detail { get; }
        public string StatusLabel { get; }
        public Brush StatusDot { get; }
        public Brush StatusFill { get; }
    }

    public sealed class RollCallGroup
    {
        public string ZoneName { get; init; } = "";
        public string Summary { get; init; } = "";
        public List<RollCallRow> People { get; init; } = new();
    }

    public sealed partial class RollCallPage : Page
    {
        private readonly MockDataService _data = MockDataService.GetInstance();
        private readonly DispatcherQueueTimer _clock;
        private string _filter = "All";

        public RollCallPage()
        {
            InitializeComponent();

            // Keeps the "synced x ago" label current.
            _clock = DispatcherQueue.CreateTimer();
            _clock.Interval = TimeSpan.FromSeconds(15);
            _clock.Tick += (_, _) => UpdateSyncedText();

            Loaded += (_, _) =>
            {
                _data.DataChanged += Data_Changed;
                _clock.Start();
                ApplyEmergencyMode();
                Refresh();
            };
            Unloaded += (_, _) =>
            {
                _data.DataChanged -= Data_Changed;
                _clock.Stop();
            };
        }

        private void Data_Changed(object? sender, EventArgs e) => Refresh();

        private void Refresh()
        {
            var inside = _data.GetPeopleInside();
            var statuses = inside.ToDictionary(a => a.Id, a => _data.GetRollCallStatus(a.Id));

            int accounted = statuses.Values.Count(s => s == RollCallStatus.AccountedFor);
            int missing = statuses.Values.Count(s => s == RollCallStatus.Missing);
            int unaccounted = inside.Count - accounted - missing;

            UnaccountedNumber.Text = unaccounted.ToString();
            UnaccountedLabel.Text = unaccounted == 1 ? "person still unaccounted" : "people still unaccounted";
            AccountedText.Text = $"{accounted} accounted for";
            MissingText.Text = $"{missing} missing";
            InsideText.Text = $"{inside.Count} inside the venue";
            AccountedBar.Value = inside.Count == 0 ? 100 : accounted * 100.0 / inside.Count;
            UpdateCounterColor(unaccounted, missing);
            UpdateSyncedText();

            bool Matches(RollCallStatus s) => _filter switch
            {
                "Unaccounted" => s == RollCallStatus.Unaccounted,
                "Missing" => s == RollCallStatus.Missing,
                "AccountedFor" => s == RollCallStatus.AccountedFor,
                _ => true
            };

            var groups = inside
                .GroupBy(a => a.CurrentZone ?? "Location unknown")
                .OrderBy(g => g.Key == "Location unknown" ? 1 : 0).ThenBy(g => g.Key)
                .Select(g =>
                {
                    int groupOpen = g.Count(a => statuses[a.Id] == RollCallStatus.Unaccounted);
                    int groupMissing = g.Count(a => statuses[a.Id] == RollCallStatus.Missing);
                    return new RollCallGroup
                    {
                        ZoneName = g.Key,
                        Summary = $"{g.Count()} {(g.Count() == 1 ? "person" : "people")} · {groupOpen} unaccounted" + (groupMissing > 0 ? $" · {groupMissing} missing" : ""),
                        People = g.Where(a => Matches(statuses[a.Id]))
                                  // Missing first, then unaccounted, then accounted for.
                                  .OrderBy(a => statuses[a.Id] switch
                                  {
                                      RollCallStatus.Missing => 0,
                                      RollCallStatus.Unaccounted => 1,
                                      _ => 2
                                  })
                                  .ThenBy(a => a.LastName)
                                  .Select(a => new RollCallRow(a, statuses[a.Id]))
                                  .ToList()
                    };
                })
                .Where(g => g.People.Count > 0)
                .ToList();

            GroupList.ItemsSource = groups;

            EmptyText.Visibility = groups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            EmptyText.Text = inside.Count == 0
                ? "Nobody is checked in, so there is no one to account for."
                : "Nobody matches this filter.";
        }

        private void UpdateSyncedText()
        {
            var ago = DateTime.Now - _data.RollCallLastSynced;
            string when = ago.TotalSeconds < 60 ? "just now"
                : ago.TotalMinutes < 60 ? $"{(int)ago.TotalMinutes} min ago"
                : _data.RollCallLastSynced.ToString("t");
            SyncedText.Text = $"Last synced {when} ({_data.RollCallLastSynced:T})";
        }

        private void UpdateCounterColor(int unaccounted, int missing)
        {
            Color color = missing > 0 ? UiHelpers.StatusColor("Missing")
                : unaccounted > 0 ? Color.FromArgb(255, 230, 160, 0)
                : UiHelpers.StatusColor("AccountedFor");

            // In emergency mode keep maximum contrast: yellow on black unless everyone is safe.
            if (EmergencyToggle.IsOn && unaccounted + missing > 0)
            {
                color = Colors.Yellow;
            }

            UnaccountedNumber.Foreground = new SolidColorBrush(color);
        }

        private void FilterBar_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
        {
            _filter = sender.SelectedItem?.Tag as string ?? "All";
            Refresh();
        }

        // ------------------------------------------------------------- Marking

        private void Mark(string attendeeId, RollCallStatus status)
        {
            // Pressing the same button again clears the mark.
            var current = _data.GetRollCallStatus(attendeeId);
            _data.SetRollCallStatus(attendeeId, current == status ? RollCallStatus.Unaccounted : status);
        }

        private void MarkAccounted_Click(object sender, RoutedEventArgs e) =>
            Mark((string)((Button)sender).Tag, RollCallStatus.AccountedFor);

        private void MarkMissing_Click(object sender, RoutedEventArgs e) =>
            Mark((string)((Button)sender).Tag, RollCallStatus.Missing);

        private void SwipeAccounted_Invoked(SwipeItem sender, SwipeItemInvokedEventArgs args) =>
            _data.SetRollCallStatus((string)args.SwipeControl.Tag, RollCallStatus.AccountedFor);

        private void SwipeMissing_Invoked(SwipeItem sender, SwipeItemInvokedEventArgs args) =>
            _data.SetRollCallStatus((string)args.SwipeControl.Tag, RollCallStatus.Missing);

        private void SyncButton_Click(object sender, RoutedEventArgs e) => _data.SyncRollCall();

        private async void ResetButton_Click(object sender, RoutedEventArgs e)
        {
            bool confirmed = await UiHelpers.ConfirmAsync(XamlRoot, "Start a new roll call?",
                "Every person inside will be set back to unaccounted.", "Start new roll call");
            if (confirmed)
            {
                _data.ResetRollCall();
            }
        }

        // ------------------------------------------------------ Emergency mode

        private void EmergencyToggle_Toggled(object sender, RoutedEventArgs e)
        {
            ApplyEmergencyMode();
            Refresh();
        }

        /// <summary>Solid black page, forced dark theme and a bright yellow counter for readability under stress.</summary>
        private void ApplyEmergencyMode()
        {
            bool on = EmergencyToggle.IsOn;
            RootGrid.RequestedTheme = on ? ElementTheme.Dark : ElementTheme.Default;
            RootGrid.Background = on ? new SolidColorBrush(Colors.Black) : null;
            CounterCard.BorderBrush = on
                ? new SolidColorBrush(Colors.Yellow)
                : (Brush)Application.Current.Resources["CardStrokeColorDefaultBrush"];
            CounterCard.BorderThickness = new Thickness(on ? 2 : 1);
            UnaccountedNumber.FontSize = on ? 72 : 56;
        }
    }
}
