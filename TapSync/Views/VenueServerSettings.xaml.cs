using System;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using TapSync.Services;
using Windows.ApplicationModel.DataTransfer;

namespace TapSync.Views
{
    /// <summary>Settings > Venue server: work alone, host the venue server on this PC, or connect to one.</summary>
    public sealed partial class VenueServerSettings : UserControl
    {
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly VenueSyncService _sync = VenueSyncService.Instance;
        private bool _loading = true;

        public VenueServerSettings()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _sync.StateChanged += Sync_StateChanged;
                Load();
            };
            Unloaded += (_, _) => _sync.StateChanged -= Sync_StateChanged;
        }

        private void Load()
        {
            _loading = true;
            var s = _settings.Current;
            ModeComboBox.SelectedItem = ModeComboBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == s.VenueMode)
                                        ?? ModeComboBox.Items[0];
            PortBox.Value = s.VenueServerPort;
            AddressBox.Text = s.VenueServerAddress ?? "";
            KeyBox.Password = s.VenueKey ?? "";
            DataFolderText.Text = VenueSyncService.HostedDataFolder;
            _loading = false;
            ShowMode();
            ShowStatus();
        }

        private string Mode => (ModeComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? VenueModes.Off;

        private void ShowMode()
        {
            HostPanel.Visibility = Mode == VenueModes.Host ? Visibility.Visible : Visibility.Collapsed;
            ConnectPanel.Visibility = Mode == VenueModes.Connect ? Visibility.Visible : Visibility.Collapsed;
        }

        private void Sync_StateChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(ShowStatus);

        private void ShowStatus()
        {
            var state = _sync.State;
            StatusBar.IsOpen = state != VenueSyncState.Off || Mode != VenueModes.Off;
            StatusBar.Message = state == VenueSyncState.Off && Mode == VenueModes.Connect
                ? "Enter the venue server's address and key, then Connect."
                : _sync.StatusText;
            StatusBar.Severity = state switch
            {
                VenueSyncState.Connected => InfoBarSeverity.Success,
                VenueSyncState.Offline => InfoBarSeverity.Warning,
                VenueSyncState.Refused => InfoBarSeverity.Error,
                _ => InfoBarSeverity.Informational,
            };
            StatusBar.Title = state switch
            {
                VenueSyncState.Connected => "In sync",
                VenueSyncState.Connecting => "Connecting",
                VenueSyncState.Offline => "Working offline",
                VenueSyncState.Refused => "Not connected",
                _ => "",
            };

            var server = _sync.HostedServer;
            if (server != null)
            {
                AddressList.ItemsSource = server.Addresses.ToList();
                KeyText.Text = server.Key;
                var devices = server.Host.Devices.Values.OrderBy(d => d.ConnectedAt)
                                    .Select(d => $"{d.Name} · {d.Address} · since {d.ConnectedAt:t}").ToList();
                DevicesTitle.Text = $"Connected devices ({devices.Count})";
                DeviceList.ItemsSource = devices;
            }
            else
            {
                AddressList.ItemsSource = Array.Empty<string>();
                KeyText.Text = "Shown once the server is running";
                DevicesTitle.Text = "Connected devices";
                DeviceList.ItemsSource = Array.Empty<string>();
            }
        }

        // ------------------------------------------------------------ Choices

        private async void ModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading) return;
            ShowMode();

            string mode = Mode;
            if (mode == _settings.Current.VenueMode) return;

            if (mode != VenueModes.Off && _settings.Current.VenueMode == VenueModes.Off &&
                !await UiHelpers.ConfirmAsync(XamlRoot, "Use the venue server's data?",
                    "Once connected, this device shows the venue server's copy of the event instead of what's on it now. " +
                    "Anything you changed here first (new attendees, check-ins) is sent to the server before that.",
                    "Continue"))
            {
                _loading = true;
                ModeComboBox.SelectedIndex = 0;
                _loading = false;
                ShowMode();
                return;
            }

            _settings.UpdateQuietly(s => s.VenueMode = mode);
            // Hosting and Off take effect now. Connecting uses the saved address if there is one,
            // otherwise it waits for the Connect button.
            await _sync.ApplySettingsAsync();
            ShowStatus();
        }

        private async void Connect_Click(object sender, RoutedEventArgs e)
        {
            var address = AddressBox.Text.Trim();
            if (address.Length == 0)
            {
                AddressBox.Focus(FocusState.Programmatic);
                return;
            }
            _settings.UpdateQuietly(s =>
            {
                s.VenueServerAddress = address;
                s.VenueKey = KeyBox.Password.Trim();
            });
            await _sync.ApplySettingsAsync();
        }

        private void PortBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (_loading) return;
            ApplyPortButton.IsEnabled = !double.IsNaN(sender.Value) && (int)sender.Value != _settings.Current.VenueServerPort;
        }

        private async void ApplyPort_Click(object sender, RoutedEventArgs e)
        {
            if (double.IsNaN(PortBox.Value)) return;
            int port = (int)PortBox.Value;
            _settings.UpdateQuietly(s => s.VenueServerPort = port);
            ApplyPortButton.IsEnabled = false;
            await _sync.ApplySettingsAsync();
        }

        private async void NewKey_Click(object sender, RoutedEventArgs e)
        {
            if (!await UiHelpers.ConfirmAsync(XamlRoot, "Make a new venue key?",
                    "Every other device is disconnected and has to enter the new key to connect again.", "Make new key")) return;
            _sync.CreateNewKey();
        }

        // ------------------------------------------------------------ Copy and open

        private void CopyAddress_Click(object sender, RoutedEventArgs e)
        {
            if ((sender as Button)?.Tag is string address) Copy(address);
        }

        private void CopyKey_Click(object sender, RoutedEventArgs e)
        {
            if (_sync.HostedServer?.Key is { } key) Copy(key);
        }

        private static void Copy(string text)
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
        }

        private async void OpenStatusPage_Click(object sender, RoutedEventArgs e)
        {
            if (_sync.HostedServer is { } server)
            {
                await Windows.System.Launcher.LaunchUriAsync(new Uri(server.LocalAddress));
            }
        }

        private async void OpenDataFolder_Click(object sender, RoutedEventArgs e)
        {
            System.IO.Directory.CreateDirectory(VenueSyncService.HostedDataFolder);
            await Windows.System.Launcher.LaunchFolderPathAsync(VenueSyncService.HostedDataFolder);
        }
    }
}
