using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TapSync.Models;
using TapSync.Services;
using Windows.UI;

namespace TapSync.Views
{
    public sealed class StaffRow
    {
        public StaffRow(StaffMember s)
        {
            Id = s.Id;
            Name = s.FullName;
            Email = s.Email;
            Role = s.Role;
            ActiveLabel = s.IsActive ? "" : "Disabled";
            RowOpacity = s.IsActive ? 1.0 : 0.55;
            RoleFill = UiHelpers.SoftBrush(s.Role switch
            {
                StaffRoles.Organizer => Color.FromArgb(255, 136, 84, 208),
                StaffRoles.Supervisor => Color.FromArgb(255, 0, 120, 212),
                _ => Color.FromArgb(255, 16, 156, 16)
            });
        }

        public string Id { get; }
        public string Name { get; }
        public string Email { get; }
        public string Role { get; }
        public string ActiveLabel { get; }
        public double RowOpacity { get; }
        public Brush RoleFill { get; }
    }

    public sealed partial class EventAdminPage : Page
    {
        private static readonly string[] EventStatuses = { "Planning", "Active", "Completed", "Archived" };

        private readonly VenueData _data = VenueData.GetInstance();

        public EventAdminPage()
        {
            InitializeComponent();
            StatusBox.ItemsSource = EventStatuses;

            Loaded += (_, _) =>
            {
                _data.DataChanged += Data_Changed;
                LoadEvent();
                RefreshSummary();
                RefreshStaff();
            };
            Unloaded += (_, _) => _data.DataChanged -= Data_Changed;
        }

        private void Data_Changed(object? sender, EventArgs e)
        {
            RefreshSummary();
            RefreshStaff();
        }

        // ---------------------------------------------------------------- Event

        private void LoadEvent()
        {
            var ev = _data.GetCurrentEvent();
            NameBox.Text = ev.Name;
            VenueBox.Text = ev.Venue;
            StatusBox.SelectedItem = EventStatuses.Contains(ev.Status) ? ev.Status : EventStatuses[0];
            StartDatePicker.Date = ev.StartDate.Date;
            StartTimePicker.SelectedTime = ev.StartDate.TimeOfDay;
            EndDatePicker.Date = ev.EndDate.Date;
            EndTimePicker.SelectedTime = ev.EndDate.TimeOfDay;
            CapacityBox.Value = ev.TotalCapacity;
        }

        private void RefreshSummary()
        {
            var ev = _data.GetCurrentEvent();
            int registered = _data.GetTotalAttendees(ev.Id);

            SummaryName.Text = ev.Name;
            SummaryDetail.Text = $"{ev.Venue}  ·  {ev.StartDate:ddd d MMM}, {ev.StartDate:t} – {ev.EndDate:ddd d MMM}, {ev.EndDate:t}";
            SummaryStatus.Text = ev.Status;
            SummaryStatusBadge.Background = UiHelpers.SoftBrush(ev.Status switch
            {
                "Active" => UiHelpers.StatusColor("Active"),
                "Completed" or "Archived" => UiHelpers.StatusColor("Departed"),
                _ => UiHelpers.StatusColor("Registered")
            });

            var untilStart = ev.StartDate - DateTime.Now;
            SummaryCountdown.Text = untilStart.TotalMinutes > 0
                ? untilStart.TotalDays >= 1 ? $"Starts in {(int)untilStart.TotalDays} days" : $"Starts in {(int)untilStart.TotalHours} h"
                : DateTime.Now < ev.EndDate ? "Happening now" : "Finished";

            CapacityHint.Text = $"{registered} registered so far ({registered * 100.0 / Math.Max(1, ev.TotalCapacity):0}% of capacity)";
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            var name = NameBox.Text.Trim();
            var venue = VenueBox.Text.Trim();

            if (name.Length == 0 || venue.Length == 0)
            {
                ShowResult(InfoBarSeverity.Error, "Missing details", "Enter both an event name and a venue.");
                return;
            }
            if (StartDatePicker.Date == null || EndDatePicker.Date == null)
            {
                ShowResult(InfoBarSeverity.Error, "Missing dates", "Choose a start and end date.");
                return;
            }

            var start = StartDatePicker.Date.Value.Date + (StartTimePicker.SelectedTime ?? TimeSpan.Zero);
            var end = EndDatePicker.Date.Value.Date + (EndTimePicker.SelectedTime ?? TimeSpan.Zero);
            if (end <= start)
            {
                ShowResult(InfoBarSeverity.Error, "Check the dates", "The event must end after it starts.");
                return;
            }

            int capacity = double.IsNaN(CapacityBox.Value) ? 0 : (int)CapacityBox.Value;
            if (capacity < 1)
            {
                ShowResult(InfoBarSeverity.Error, "Check capacity", "Capacity must be at least 1.");
                return;
            }

            _data.UpdateEvent(ev =>
            {
                ev.Name = name;
                ev.Venue = venue;
                ev.Status = (string)StatusBox.SelectedItem;
                ev.StartDate = start;
                ev.EndDate = end;
                ev.TotalCapacity = capacity;
            });

            int registered = _data.GetTotalAttendees(_data.GetCurrentEvent().Id);
            if (registered > capacity)
            {
                ShowResult(InfoBarSeverity.Warning, "Saved, but over capacity",
                    $"{registered} people are registered, which is more than the new capacity of {capacity}.");
            }
            else
            {
                ShowResult(InfoBarSeverity.Success, "Event saved", "Your changes are now shown across the app.");
            }
        }

        private void DiscardButton_Click(object sender, RoutedEventArgs e)
        {
            LoadEvent();
            ResultInfoBar.IsOpen = false;
        }

        // ---------------------------------------------------------------- Staff

        private void RefreshStaff()
        {
            var staff = _data.GetStaff();
            StaffList.ItemsSource = staff
                .OrderBy(s => Array.IndexOf(StaffRoles.All, s.Role))
                .ThenBy(s => s.FullName)
                .Select(s => new StaffRow(s))
                .ToList();

            int active = staff.Count(s => s.IsActive);
            StaffSummary.Text = $"{active} active of {staff.Count} · " +
                string.Join(", ", StaffRoles.All.Select(r => $"{staff.Count(s => s.Role == r && s.IsActive)} {r}"));
        }

        private async void AddStaffButton_Click(object sender, RoutedEventArgs e)
        {
            var member = await EditStaffAsync(null);
            if (member == null) return;

            _data.AddStaff(member);
            ShowResult(InfoBarSeverity.Success, "Staff added", $"{member.FullName} was added as {member.Role}.");
        }

        private async void EditStaff_Click(object sender, RoutedEventArgs e)
        {
            var member = _data.GetStaff().FirstOrDefault(s => s.Id == (string)((Button)sender).Tag);
            if (member == null) return;

            if (await EditStaffAsync(member) != null)
            {
                _data.UpdateStaff(member);
            }
        }

        private async void DeleteStaff_Click(object sender, RoutedEventArgs e)
        {
            var member = _data.GetStaff().FirstOrDefault(s => s.Id == (string)((Button)sender).Tag);
            if (member == null) return;

            var staff = _data.GetStaff();
            if (member.Role == StaffRoles.Organizer && member.IsActive &&
                staff.Count(s => s.Role == StaffRoles.Organizer && s.IsActive) == 1)
            {
                ShowResult(InfoBarSeverity.Error, "Can't remove the last organizer",
                    "Every event needs at least one active organizer. Add another organizer first.");
                return;
            }

            bool confirmed = await UiHelpers.ConfirmAsync(XamlRoot, $"Remove {member.FullName}?",
                "They will lose access to TapSync for this event. To keep their history, disable the account instead.",
                "Remove");
            if (confirmed)
            {
                _data.DeleteStaff(member.Id);
            }
        }

        /// <summary>Add/edit form for a staff account. Returns null if cancelled.</summary>
        private async Task<StaffMember?> EditStaffAsync(StaffMember? existing)
        {
            var name = new TextBox { Header = "Full name", Text = existing?.FullName ?? "" };
            var email = new TextBox { Header = "Email", Text = existing?.Email ?? "" };
            var role = new ComboBox
            {
                Header = "Role",
                ItemsSource = StaffRoles.All,
                SelectedItem = existing?.Role ?? StaffRoles.GateStaff,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var active = new ToggleSwitch { Header = "Account enabled", IsOn = existing?.IsActive ?? true };
            var error = new TextBlock
            {
                Foreground = new SolidColorBrush(UiHelpers.StatusColor("Revoked")),
                TextWrapping = TextWrapping.Wrap,
                Visibility = Visibility.Collapsed
            };

            var form = new StackPanel { Spacing = 12, MinWidth = 360 };
            form.Children.Add(name);
            form.Children.Add(email);
            form.Children.Add(role);
            form.Children.Add(active);
            form.Children.Add(error);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = existing == null ? "Add staff member" : "Edit staff member",
                Content = form,
                PrimaryButtonText = existing == null ? "Add" : "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = ActualTheme
            };

            dialog.PrimaryButtonClick += (_, args) =>
            {
                var others = _data.GetStaff().Where(s => s.Id != existing?.Id).ToList();
                bool wouldLoseLastOrganizer = existing is { Role: StaffRoles.Organizer, IsActive: true } &&
                    ((string)role.SelectedItem != StaffRoles.Organizer || !active.IsOn) &&
                    !others.Any(s => s.Role == StaffRoles.Organizer && s.IsActive);

                string? problem =
                    string.IsNullOrWhiteSpace(name.Text) ? "Enter a name." :
                    !email.Text.Contains('@') || email.Text.Trim().Contains(' ') ? "Enter a valid email address." :
                    others.Any(s => s.Email.Equals(email.Text.Trim(), StringComparison.OrdinalIgnoreCase)) ? "Another staff member uses this email." :
                    wouldLoseLastOrganizer ? "This is the only active organizer. Add another organizer before changing this account." :
                    null;

                error.Text = problem ?? "";
                error.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
                args.Cancel = problem != null;
            };

            if (await UiHelpers.ShowDialogAsync(dialog) != ContentDialogResult.Primary) return null;

            var target = existing ?? new StaffMember();
            target.FullName = name.Text.Trim();
            target.Email = email.Text.Trim();
            target.Role = (string)role.SelectedItem;
            target.IsActive = active.IsOn;
            return target;
        }

        private void ShowResult(InfoBarSeverity severity, string title, string message)
        {
            ResultInfoBar.Severity = severity;
            ResultInfoBar.Title = title;
            ResultInfoBar.Message = message;
            ResultInfoBar.IsOpen = true;
        }
    }
}
