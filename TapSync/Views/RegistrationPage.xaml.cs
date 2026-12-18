using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.Windows.Storage.Pickers;
using TapSync.Models;
using TapSync.Services;

namespace TapSync.Views
{
    /// <summary>One row of the attendee table.</summary>
    public sealed class AttendeeRow
    {
        public AttendeeRow(Attendee a)
        {
            Attendee = a;
            var statusColor = UiHelpers.StatusColor(a.CheckInStatus);
            StatusDot = new SolidColorBrush(statusColor);
            StatusFill = UiHelpers.SoftBrush(statusColor);
            CategoryFill = UiHelpers.SoftBrush(UiHelpers.CategoryColor(a.Category));
        }

        public Attendee Attendee { get; }
        public string Id => Attendee.Id;
        public string Name => Attendee.FullName;
        public string Initials => UiHelpers.Initials(Attendee);
        public string Email => Attendee.Email;
        public string Category => Attendee.Category;
        public string StatusLabel => UiHelpers.StatusText(Attendee.CheckInStatus);
        public string CheckInText => UiHelpers.FriendlyTime(Attendee.CheckInTime);
        public Brush StatusDot { get; }
        public Brush StatusFill { get; }
        public Brush CategoryFill { get; }
    }

    public sealed partial class RegistrationPage : Page
    {
        private static readonly Dictionary<string, string> ColumnTitles = new()
        {
            ["Name"] = "Name",
            ["Email"] = "Email",
            ["Category"] = "Category",
            ["Status"] = "Status",
            ["Time"] = "Checked in"
        };

        private readonly MockDataService _data = MockDataService.GetInstance();
        private string _sortColumn = "Name";
        private bool _sortAscending = true;

        public RegistrationPage()
        {
            InitializeComponent();
            Loaded += (_, _) => { _data.DataChanged += Data_Changed; Refresh(); };
            Unloaded += (_, _) => _data.DataChanged -= Data_Changed;
        }

        private void Data_Changed(object? sender, EventArgs e) => Refresh();

        private IEnumerable<ToggleButton> CategoryChips => new[] { ChipGeneral, ChipVip, ChipStaff, ChipPress };
        private IEnumerable<ToggleButton> StatusChips => new[] { ChipCheckedIn, ChipRegistered, ChipDeparted };

        /// <summary>The attendees that pass the search box and chips, in the current sort order.</summary>
        private List<Attendee> VisibleAttendees()
        {
            var query = SearchBox.Text.Trim();
            var categories = CategoryChips.Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToHashSet();
            var statuses = StatusChips.Where(c => c.IsChecked == true).Select(c => (string)c.Tag).ToHashSet();

            var items = _data.GetAttendees(_data.GetCurrentEvent().Id)
                .Where(a => query.Length == 0 ||
                            a.FullName.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                            a.Email.Contains(query, StringComparison.OrdinalIgnoreCase))
                .Where(a => categories.Count == 0 || categories.Contains(a.Category))
                .Where(a => statuses.Count == 0 || statuses.Contains(a.CheckInStatus));

            Func<Attendee, object> key = _sortColumn switch
            {
                "Email" => a => a.Email,
                "Category" => a => a.Category,
                "Status" => a => a.CheckInStatus,
                "Time" => a => a.CheckInTime ?? DateTime.MinValue,
                _ => a => a.LastName + " " + a.FirstName
            };

            return (_sortAscending ? items.OrderBy(key) : items.OrderByDescending(key)).ToList();
        }

        private void Refresh()
        {
            var all = _data.GetAttendees(_data.GetCurrentEvent().Id).ToList();
            var visible = VisibleAttendees();

            AttendeeList.ItemsSource = visible.Select(a => new AttendeeRow(a)).ToList();
            EmptyState.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            int checkedIn = all.Count(a => a.CheckInStatus == "CheckedIn");
            SubtitleText.Text = visible.Count == all.Count
                ? $"{all.Count} attendees · {checkedIn} checked in"
                : $"Showing {visible.Count} of {all.Count} attendees · {checkedIn} checked in";

            bool anyFilter = CategoryChips.Concat(StatusChips).Any(c => c.IsChecked == true) || SearchBox.Text.Length > 0;
            ClearFiltersButton.Visibility = anyFilter ? Visibility.Visible : Visibility.Collapsed;

            foreach (var button in new[] { SortName, SortEmail, SortCategory, SortStatus, SortTime })
            {
                var column = (string)button.Tag;
                string arrow = column == _sortColumn ? (_sortAscending ? "  ↑" : "  ↓") : "";
                button.Content = ColumnTitles[column] + arrow;
            }
        }

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => Refresh();

        private void Chip_Click(object sender, RoutedEventArgs e) => Refresh();

        private void ClearFiltersButton_Click(object sender, RoutedEventArgs e)
        {
            foreach (var chip in CategoryChips.Concat(StatusChips)) chip.IsChecked = false;
            SearchBox.Text = "";
            Refresh();
        }

        private void SortButton_Click(object sender, RoutedEventArgs e)
        {
            var column = (string)((Button)sender).Tag;
            _sortAscending = column != _sortColumn || !_sortAscending;
            _sortColumn = column;
            Refresh();
        }

        // ------------------------------------------------------------- Editing

        private async void AddButton_Click(object sender, RoutedEventArgs e)
        {
            var attendee = await UiHelpers.EditAttendeeAsync(XamlRoot, null);
            if (attendee == null) return;

            if (attendee.CheckInStatus != "Registered") attendee.CheckInTime = DateTime.UtcNow;
            _data.AddAttendee(attendee);
            _data.UpdateAttendee(attendee); // assigns a zone if checked in
            ShowResult(InfoBarSeverity.Success, "Attendee added", $"{attendee.FullName} was registered and given an NFC credential.");
        }

        private async void EditRow_Click(object sender, RoutedEventArgs e)
        {
            await EditAsync((string)((Button)sender).Tag);
        }

        private async void AttendeeList_DoubleTapped(object sender, DoubleTappedRoutedEventArgs e)
        {
            if (AttendeeList.SelectedItem is AttendeeRow row)
            {
                await EditAsync(row.Id);
            }
        }

        private async System.Threading.Tasks.Task EditAsync(string attendeeId)
        {
            var attendee = _data.GetAttendee(attendeeId);
            if (attendee == null) return;

            if (await UiHelpers.EditAttendeeAsync(XamlRoot, attendee) != null)
            {
                _data.UpdateAttendee(attendee);
            }
        }

        private async void DeleteRow_Click(object sender, RoutedEventArgs e)
        {
            var attendee = _data.GetAttendee((string)((Button)sender).Tag);
            if (attendee == null) return;

            bool confirmed = await UiHelpers.ConfirmAsync(XamlRoot,
                $"Delete {attendee.FullName}?",
                "This removes the attendee, their NFC credentials and their gate history. This can't be undone.",
                "Delete");

            if (confirmed)
            {
                _data.DeleteAttendee(attendee.Id);
                ShowResult(InfoBarSeverity.Informational, "Attendee deleted", $"{attendee.FullName} was removed.");
            }
        }

        // ------------------------------------------------------ Import / export

        private async void ImportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
                {
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                    CommitButtonText = "Import"
                };
                picker.FileTypeFilter.Add(".csv");

                var file = await picker.PickSingleFileAsync();
                if (file == null) return;

                var result = CsvService.ImportAttendees(file.Path, email => _data.EmailInUse(email));
                int added = _data.AddAttendees(result.Attendees);

                var parts = new List<string> { $"{added} attendee{(added == 1 ? "" : "s")} imported." };
                if (result.SkippedDuplicates > 0) parts.Add($"{result.SkippedDuplicates} skipped because the email already exists.");
                if (result.Errors.Count > 0)
                {
                    parts.Add($"{result.Errors.Count} row{(result.Errors.Count == 1 ? "" : "s")} had problems:");
                    parts.AddRange(result.Errors.Take(5).Select(err => "• " + err));
                    if (result.Errors.Count > 5) parts.Add($"…and {result.Errors.Count - 5} more.");
                }

                var severity = result.Errors.Count > 0
                    ? (added > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Error)
                    : InfoBarSeverity.Success;
                ShowResult(severity, "Import finished", string.Join("\n", parts));
            }
            catch (Exception ex)
            {
                ShowResult(InfoBarSeverity.Error, "Import failed", ex.Message);
            }
        }

        private async void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
                {
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                    SuggestedFileName = $"TapSync attendees {DateTime.Now:yyyy-MM-dd}",
                    CommitButtonText = "Export"
                };
                picker.FileTypeChoices.Add("CSV (opens in Excel)", new List<string> { ".csv" });

                var file = await picker.PickSaveFileAsync();
                if (file == null) return;

                var attendees = VisibleAttendees();
                CsvService.ExportAttendees(attendees, file.Path);
                ShowResult(InfoBarSeverity.Success, "Export finished",
                    $"Saved {attendees.Count} attendees to {System.IO.Path.GetFileName(file.Path)}.");
            }
            catch (Exception ex)
            {
                ShowResult(InfoBarSeverity.Error, "Export failed", ex.Message);
            }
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
