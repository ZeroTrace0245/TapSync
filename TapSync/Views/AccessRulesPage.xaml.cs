using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using TapSync.Models;
using TapSync.Services;
using Windows.System;

namespace TapSync.Views
{
    /// <summary>Content of one node in the zone tree: either a zone or one of its gates.</summary>
    public sealed class ZoneTreeItem
    {
        public string ZoneId { get; init; } = "";
        public string Name { get; init; } = "";
        public string Glyph { get; init; } = "";
        public string Badge { get; init; } = "";
    }

    public sealed partial class AccessRulesPage : Page
    {
        private readonly MockDataService _data = MockDataService.GetInstance();
        private string? _selectedZoneId;
        private List<string> _draftGates = new();

        public AccessRulesPage()
        {
            InitializeComponent();

            TestCategoryBox.ItemsSource = MockDataService.Categories;
            TestCategoryBox.SelectedIndex = 0;
            TestTimePicker.SelectedTime = new TimeSpan(DateTime.Now.Hour, 0, 0);

            Loaded += (_, _) =>
            {
                _data.DataChanged += Data_Changed;
                _selectedZoneId ??= _data.GetZones().FirstOrDefault()?.Id;
                RefreshTree();
                LoadEditor();
            };
            Unloaded += (_, _) => _data.DataChanged -= Data_Changed;
        }

        private void Data_Changed(object? sender, EventArgs e) => RefreshTree();

        private IEnumerable<ToggleButton> CategoryToggles => new[] { AllowGeneral, AllowVip, AllowStaff, AllowPress };

        private Zone? SelectedZone => _data.GetZones().FirstOrDefault(z => z.Id == _selectedZoneId);

        // ---------------------------------------------------------------- Tree

        private void RefreshTree()
        {
            ZoneTree.RootNodes.Clear();
            TreeViewNode? selected = null;

            foreach (var zone in _data.GetZones())
            {
                int inside = _data.GetOccupancy(zone.Name);
                var node = new TreeViewNode
                {
                    Content = new ZoneTreeItem
                    {
                        ZoneId = zone.Id,
                        Name = zone.Name,
                        Glyph = "",
                        Badge = zone.MaxOccupancy > 0 ? $"{inside}/{zone.MaxOccupancy}" : $"{inside}"
                    },
                    IsExpanded = true
                };

                foreach (var gate in zone.Gates)
                {
                    node.Children.Add(new TreeViewNode
                    {
                        Content = new ZoneTreeItem { ZoneId = zone.Id, Name = gate, Glyph = "" }
                    });
                }

                ZoneTree.RootNodes.Add(node);
                if (zone.Id == _selectedZoneId) selected = node;
            }

            ZoneTree.SelectedNode = selected;
        }

        private void ZoneTree_ItemInvoked(TreeView sender, TreeViewItemInvokedEventArgs args)
        {
            if (args.InvokedItem is TreeViewNode { Content: ZoneTreeItem item } && item.ZoneId != _selectedZoneId)
            {
                _selectedZoneId = item.ZoneId;
                ResultInfoBar.IsOpen = false;
                LoadEditor();
            }
        }

        // -------------------------------------------------------------- Editor

        private void LoadEditor()
        {
            var zone = SelectedZone;
            NoSelectionPanel.Visibility = zone == null ? Visibility.Visible : Visibility.Collapsed;
            EditorPanel.Visibility = zone == null ? Visibility.Collapsed : Visibility.Visible;
            if (zone == null) return;

            NameBox.Text = zone.Name;
            DescriptionBox.Text = zone.Description;
            foreach (var toggle in CategoryToggles)
            {
                toggle.IsChecked = zone.AllowedCategories.Contains((string)toggle.Tag);
            }
            MaxOccupancyBox.Value = zone.MaxOccupancy;
            ReentryToggle.IsOn = zone.AllowReentry;
            TimeWindowToggle.IsOn = zone.HasTimeWindow;
            OpenFromPicker.SelectedTime = zone.OpenFrom ?? new TimeSpan(9, 0, 0);
            OpenUntilPicker.SelectedTime = zone.OpenUntil ?? new TimeSpan(17, 0, 0);
            TimeWindowPanel.Visibility = zone.HasTimeWindow ? Visibility.Visible : Visibility.Collapsed;

            _draftGates = zone.Gates.ToList();
            GatesList.ItemsSource = _draftGates.ToList();

            int inside = _data.GetOccupancy(zone.Name);
            OccupancyText.Text = zone.MaxOccupancy > 0
                ? $"{inside} of {zone.MaxOccupancy} people inside now"
                : $"{inside} people inside now · no limit";
            OccupancyBar.Value = zone.MaxOccupancy > 0 ? Math.Min(100, inside * 100.0 / zone.MaxOccupancy) : 0;

            UpdateTestResult();
        }

        private void TimeWindowToggle_Toggled(object sender, RoutedEventArgs e)
        {
            TimeWindowPanel.Visibility = TimeWindowToggle.IsOn ? Visibility.Visible : Visibility.Collapsed;
        }

        private void AddGate_Click(object sender, RoutedEventArgs e) => AddGate();

        private void NewGateBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                AddGate();
                e.Handled = true;
            }
        }

        private void AddGate()
        {
            var name = NewGateBox.Text.Trim();
            if (name.Length == 0) return;

            if (_draftGates.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                ShowResult(InfoBarSeverity.Warning, "Gate already listed", $"{name} is already a gate for this zone.");
                return;
            }

            _draftGates.Add(name);
            GatesList.ItemsSource = _draftGates.ToList();
            NewGateBox.Text = "";
        }

        private void RemoveGate_Click(object sender, RoutedEventArgs e)
        {
            _draftGates.Remove((string)((Button)sender).Tag);
            GatesList.ItemsSource = _draftGates.ToList();
        }

        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            var zone = SelectedZone;
            if (zone == null) return;

            var name = NameBox.Text.Trim();
            if (name.Length == 0)
            {
                ShowResult(InfoBarSeverity.Error, "Name required", "Give the zone a name.");
                return;
            }
            if (_data.GetZones().Any(z => z.Id != zone.Id && z.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                ShowResult(InfoBarSeverity.Error, "Name in use", $"Another zone is already called {name}.");
                return;
            }

            var from = OpenFromPicker.SelectedTime;
            var until = OpenUntilPicker.SelectedTime;
            if (TimeWindowToggle.IsOn && from == until)
            {
                ShowResult(InfoBarSeverity.Error, "Check opening hours", "Opening and closing times can't be the same.");
                return;
            }

            // Keep attendees located in this zone pointing at it after a rename.
            if (zone.Name != name)
            {
                foreach (var attendee in _data.GetAllAttendees().Where(a => a.CurrentZone == zone.Name))
                {
                    attendee.CurrentZone = name;
                }
            }

            zone.Name = name;
            zone.Description = DescriptionBox.Text.Trim();
            zone.AllowedCategories = CategoryToggles.Where(t => t.IsChecked == true).Select(t => (string)t.Tag).ToHashSet();
            zone.MaxOccupancy = double.IsNaN(MaxOccupancyBox.Value) ? 0 : (int)MaxOccupancyBox.Value;
            zone.AllowReentry = ReentryToggle.IsOn;
            zone.OpenFrom = TimeWindowToggle.IsOn ? from : null;
            zone.OpenUntil = TimeWindowToggle.IsOn ? until : null;
            zone.Gates = _draftGates.ToList();

            _data.UpdateZone(zone);
            LoadEditor();

            string who = zone.AllowedCategories.Count == 0 ? "nobody (zone closed)" : string.Join(", ", zone.AllowedCategories);
            ShowResult(InfoBarSeverity.Success, "Rules saved", $"{zone.Name} is open to {who}.");
        }

        private void DiscardButton_Click(object sender, RoutedEventArgs e)
        {
            ResultInfoBar.IsOpen = false;
            LoadEditor();
        }

        private async void AddZoneButton_Click(object sender, RoutedEventArgs e)
        {
            var name = await UiHelpers.PromptAsync(XamlRoot, "Add zone", "Zone name", "Add");
            if (name == null) return;

            if (_data.GetZones().Any(z => z.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                ShowResult(InfoBarSeverity.Error, "Name in use", $"A zone called {name} already exists.");
                return;
            }

            var zone = _data.AddZone(name);
            _selectedZoneId = zone.Id;
            RefreshTree();
            LoadEditor();
            ShowResult(InfoBarSeverity.Informational, "Zone added", "New zones start open to Staff only. Choose who can enter, then save.");
        }

        private async void DeleteZoneButton_Click(object sender, RoutedEventArgs e)
        {
            var zone = SelectedZone;
            if (zone == null) return;

            bool confirmed = await UiHelpers.ConfirmAsync(XamlRoot, $"Delete {zone.Name}?",
                "Its gates and rules will be removed. People currently located there will show as 'location unknown'.",
                "Delete");
            if (!confirmed) return;

            _data.DeleteZone(zone.Id);
            _selectedZoneId = _data.GetZones().FirstOrDefault()?.Id;
            RefreshTree();
            LoadEditor();
        }

        // --------------------------------------------------------- Rule tester

        private void TestInput_Changed(object sender, SelectionChangedEventArgs e) => UpdateTestResult();

        private void TestTimePicker_Changed(TimePicker sender, TimePickerSelectedValueChangedEventArgs args) => UpdateTestResult();

        private void UpdateTestResult()
        {
            var zone = SelectedZone;
            if (zone == null || TestCategoryBox.SelectedItem is not string category) return;

            var time = TestTimePicker.SelectedTime ?? DateTime.Now.TimeOfDay;
            var (allowed, reason) = Evaluate(zone, category, time);

            var color = UiHelpers.StatusColor(allowed ? "Active" : "Revoked");
            TestResultBorder.Background = UiHelpers.SoftBrush(color);
            TestResultIcon.Glyph = allowed ? "" : "";
            TestResultIcon.Foreground = new SolidColorBrush(color);
            TestResultText.Text = reason;
        }

        /// <summary>Applies the zone's saved rules the same way a gate would.</summary>
        private (bool Allowed, string Reason) Evaluate(Zone zone, string category, TimeSpan time)
        {
            if (!zone.AllowedCategories.Contains(category))
            {
                return (false, $"Denied: {zone.Name} is not open to {category} attendees.");
            }

            if (zone.HasTimeWindow && !zone.IsOpenAt(time))
            {
                return (false, $"Denied: {zone.Name} is only open {Format(zone.OpenFrom!.Value)}–{Format(zone.OpenUntil!.Value)}.");
            }

            int inside = _data.GetOccupancy(zone.Name);
            if (zone.MaxOccupancy > 0 && inside >= zone.MaxOccupancy)
            {
                return (false, $"Denied: {zone.Name} is full ({inside} of {zone.MaxOccupancy}).");
            }

            return (true, $"Allowed: {category} attendees can enter {zone.Name} at {Format(time)}" +
                          (zone.AllowReentry ? ", and may leave and come back." : ". Re-entry is not allowed."));
        }

        private static string Format(TimeSpan time) => DateTime.Today.Add(time).ToString("t");

        private void ShowResult(InfoBarSeverity severity, string title, string message)
        {
            ResultInfoBar.Severity = severity;
            ResultInfoBar.Title = title;
            ResultInfoBar.Message = message;
            ResultInfoBar.IsOpen = true;
        }
    }
}
