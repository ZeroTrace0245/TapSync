using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using TapSync.Services;

namespace TapSync.Views
{
    /// <summary>Settings > Gate readers: turn USB NFC readers on and assign each one to a gate.</summary>
    public sealed partial class GateReaderSettings : UserControl
    {
        private readonly NfcReaderService _readers = NfcReaderService.Instance;
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly VenueData _data = VenueData.GetInstance();
        private bool _loading;

        public GateReaderSettings()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _readers.StateChanged += Readers_StateChanged;
                _loading = true;
                EnabledSwitch.IsOn = _settings.Current.NfcReadersEnabled;
                _loading = false;
                Render();
            };
            Unloaded += (_, _) => _readers.StateChanged -= Readers_StateChanged;
        }

        private void Readers_StateChanged(object? sender, EventArgs e) => Render();

        private void EnabledSwitch_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _settings.UpdateQuietly(s => s.NfcReadersEnabled = EnabledSwitch.IsOn);
            _readers.ApplySettings();
            Render();
        }

        private void Render()
        {
            ReadersPanel.Visibility = EnabledSwitch.IsOn ? Visibility.Visible : Visibility.Collapsed;
            StatusText.Text = _readers.StatusText;

            var last = _readers.LastRead;
            LastReadText.Text = last == null
                ? "None yet. Hold a wristband to a reader to test it."
                : $"{last.Time:T} · chip {last.CardId} on {NfcReaderService.ShortName(last.Reader)}\n{last.Result}";

            // Rebuild the list only when the readers change, so an open drop-down isn't closed.
            var names = _readers.Readers.ToList();
            var shown = ReaderList.Children.OfType<FrameworkElement>().Select(c => c.Tag as string).ToList();
            if (names.SequenceEqual(shown)) return;

            ReaderList.Children.Clear();
            var gates = GateChoices();
            foreach (var reader in names)
            {
                var row = new Grid { Tag = reader, ColumnSpacing = 12 };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                row.Children.Add(new TextBlock { Text = reader, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });

                var box = new ComboBox { MinWidth = 260, PlaceholderText = "Choose its gate" };
                AutomationProperties.SetName(box, $"Gate for {reader}");
                foreach (var (label, value) in gates) box.Items.Add(new ComboBoxItem { Content = label, Tag = value });
                _settings.Current.ReaderGates.TryGetValue(reader, out var assigned);
                box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == assigned);
                box.SelectionChanged += (_, _) =>
                {
                    if (box.SelectedItem is not ComboBoxItem item) return;
                    _settings.UpdateQuietly(s => s.ReaderGates[reader] = (string)item.Tag);
                };
                Grid.SetColumn(box, 1);
                row.Children.Add(box);
                ReaderList.Children.Add(row);
            }
        }

        /// <summary>Every zone gate, as "Gate → Zone", then a way out of the venue.</summary>
        private List<(string Label, string Value)> GateChoices()
        {
            var choices = new List<(string, string)>();
            foreach (var zone in _data.GetZones())
            {
                var gates = zone.Gates.Count > 0 ? zone.Gates : new List<string> { $"{zone.Name} Gate" };
                foreach (var gate in gates) choices.Add(($"{gate} → {zone.Name}", gate));
            }
            choices.Add(("Exit: tapping out of the venue", NfcReaderService.ExitGate));
            return choices;
        }
    }
}
