using System;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using TapSync.Services;
using Windows.System;

namespace TapSync.Views
{
    /// <summary>
    /// One browser tab: toolbar (back, forward, refresh, home, address bar) and a WebView2.
    /// The tab strip itself lives in <see cref="BrowserPage"/>.
    /// </summary>
    public sealed partial class BrowserTabView : UserControl
    {
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly string _initialUrl;
        private bool _isLoading;
        private bool _closed;
        private string _homeUrl;

        /// <summary>Page title for the tab header.</summary>
        public event EventHandler<string>? TitleChanged;

        /// <summary>Site icon for the tab header (null means "use the default icon").</summary>
        public event EventHandler<ImageSource?>? IconChanged;

        /// <summary>The page asked to open a link in a new window; the browser opens it as a tab.</summary>
        public event EventHandler<string>? NewTabRequested;

        /// <summary>The address changed (used to remember open tabs).</summary>
        public event EventHandler? AddressChanged;

        public BrowserTabView(string? url = null)
        {
            InitializeComponent();
            _initialUrl = url ?? BrowserService.HomeUrl;
            _homeUrl = BrowserService.HomeUrl;

            ApplySettings();
            _settings.SettingsChanged += Settings_Changed;
            ActualThemeChanged += (_, _) => ApplyColorScheme();
            Loaded += BrowserTabView_Loaded;
        }

        /// <summary>The current address, or the address it will open once ready.</summary>
        public string CurrentUrl => Web.CoreWebView2?.Source is { Length: > 0 } source ? source : _initialUrl;

        public bool IsHomePage => BrowserService.IsHomePage(CurrentUrl);

        public string Title { get; private set; } = "New tab";

        private async void BrowserTabView_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= BrowserTabView_Loaded;
            ShowAddress(_initialUrl);

            try
            {
                await Web.EnsureCoreWebView2Async();
            }
            catch (Exception ex)
            {
                ShowEngineError(ex);
                return;
            }

            if (_closed) return;

            var core = Web.CoreWebView2;
            core.SetVirtualHostNameToFolderMapping(BrowserService.HomeHost, BrowserService.WebFolder,
                CoreWebView2HostResourceAccessKind.Allow);
            core.Settings.IsStatusBarEnabled = true;

            core.NavigationStarting += Core_NavigationStarting;
            core.NavigationCompleted += Core_NavigationCompleted;
            core.SourceChanged += (_, _) => { ShowAddress(core.Source); AddressChanged?.Invoke(this, EventArgs.Empty); };
            core.HistoryChanged += (_, _) => UpdateButtons();
            core.DocumentTitleChanged += (_, _) => RaiseTitle();
            core.FaviconChanged += async (_, _) => await UpdateIconAsync();
            core.NewWindowRequested += Core_NewWindowRequested;
            core.WebMessageReceived += Core_WebMessageReceived;

            BrowserService.ActiveProfile = core.Profile;
            ApplyColorScheme();
            core.Navigate(_initialUrl);
        }

        // ---- Navigation ----

        public void Navigate(string url)
        {
            if (Web.CoreWebView2 is { } core)
            {
                core.Navigate(url);
            }
        }

        public void GoHome() => Navigate(BrowserService.HomeUrl);

        public void Reload()
        {
            if (Web.CoreWebView2 is { } core)
            {
                core.Reload();
            }
        }

        public void GoBack()
        {
            if (Web.CanGoBack) Web.GoBack();
        }

        public void GoForward()
        {
            if (Web.CanGoForward) Web.GoForward();
        }

        /// <summary>Puts the cursor in the address bar with its text selected (Ctrl+L).</summary>
        public void FocusAddressBar()
        {
            AddressBox.Focus(FocusState.Keyboard);
            AddressBox.SelectAll();
        }

        /// <summary>Releases the browser engine when the tab closes.</summary>
        public void Close()
        {
            _closed = true;
            _settings.SettingsChanged -= Settings_Changed;
            if (Web.CoreWebView2 is { } core && ReferenceEquals(BrowserService.ActiveProfile, core.Profile))
            {
                BrowserService.ActiveProfile = null;
            }
            Web.Close();
        }

        private void Core_NavigationStarting(CoreWebView2 sender, CoreWebView2NavigationStartingEventArgs args)
        {
            SetLoading(true);
        }

        private async void Core_NavigationCompleted(CoreWebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
        {
            SetLoading(false);
            UpdateButtons();
            RaiseTitle();
            await UpdateIconAsync();
        }

        private void Core_NewWindowRequested(CoreWebView2 sender, CoreWebView2NewWindowRequestedEventArgs args)
        {
            // Open pop-ups and target=_blank links as tabs instead of separate windows.
            args.Handled = true;
            NewTabRequested?.Invoke(this, args.Uri);
        }

        /// <summary>Messages from the TapSync home page: searches and shortcuts into the app.</summary>
        private void Core_WebMessageReceived(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            // Only trust our own page; any other site could post messages too.
            if (!BrowserService.IsHomePage(args.Source)) return;

            try
            {
                using var doc = JsonDocument.Parse(args.WebMessageAsJson);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;

                switch (type)
                {
                    case "search" when root.TryGetProperty("query", out var q) && q.GetString() is { Length: > 0 } query:
                        Navigate(BrowserService.ResolveInput(query));
                        break;
                    case "open-page" when root.TryGetProperty("page", out var p) && p.GetString() is { Length: > 0 } page:
                        App.Shell?.NavigateTo(page);
                        break;
                }
            }
            catch (JsonException)
            {
                // Ignore malformed messages.
            }
        }

        // ---- Toolbar ----

        private void BackButton_Click(object sender, RoutedEventArgs e) => GoBack();

        private void ForwardButton_Click(object sender, RoutedEventArgs e) => GoForward();

        private void HomeButton_Click(object sender, RoutedEventArgs e) => GoHome();

        private void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            if (_isLoading)
            {
                Web.CoreWebView2?.Stop();
                SetLoading(false);
            }
            else
            {
                Reload();
            }
        }

        private async void ExternalButton_Click(object sender, RoutedEventArgs e)
        {
            // The home page only exists inside TapSync, so there's nothing to hand over.
            if (IsHomePage) return;

            if (Uri.TryCreate(CurrentUrl, UriKind.Absolute, out var uri))
            {
                await Launcher.LaunchUriAsync(uri);
            }
        }

        private void AddressBox_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            if (e.Key == VirtualKey.Enter)
            {
                Navigate(BrowserService.ResolveInput(AddressBox.Text));
                Web.Focus(FocusState.Programmatic);
                e.Handled = true;
            }
            else if (e.Key == VirtualKey.Escape)
            {
                ShowAddress(CurrentUrl);
                Web.Focus(FocusState.Programmatic);
                e.Handled = true;
            }
        }

        private void AddressBox_GotFocus(object sender, RoutedEventArgs e)
        {
            AddressBox.SelectAll();
            AddressIcon.Glyph = "\uE721"; // search
        }

        private void AddressBox_LostFocus(object sender, RoutedEventArgs e) => ShowAddress(CurrentUrl);

        // ---- Display ----

        private void ShowAddress(string? url)
        {
            if (AddressBox.FocusState != FocusState.Unfocused) return; // don't overwrite while typing

            bool home = BrowserService.IsHomePage(url);
            AddressBox.Text = home ? "" : url ?? "";
            AddressBox.PlaceholderText = $"Search with {BrowserService.EngineName(_settings.Current.SearchEngine)} or enter an address";

            bool secure = url?.StartsWith("https://", StringComparison.OrdinalIgnoreCase) == true;
            AddressIcon.Glyph = home ? "\uE721" : secure ? "\uE72E" : "\uE774"; // search / lock / globe
            ExternalButton.IsEnabled = !home;
        }

        private void SetLoading(bool loading)
        {
            _isLoading = loading;
            LoadingBar.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
            RefreshIcon.Glyph = loading ? "\uE711" : "\uE72C";
            ToolTipService.SetToolTip(RefreshButton, loading ? "Stop" : "Refresh (F5)");
            AutomationProperties.SetName(RefreshButton, loading ? "Stop" : "Refresh");
        }

        private void UpdateButtons()
        {
            BackButton.IsEnabled = Web.CanGoBack;
            ForwardButton.IsEnabled = Web.CanGoForward;
        }

        private void RaiseTitle()
        {
            var core = Web.CoreWebView2;
            if (core == null) return;

            Title = IsHomePage ? "TapSync"
                : !string.IsNullOrWhiteSpace(core.DocumentTitle) ? core.DocumentTitle
                : core.Source;
            TitleChanged?.Invoke(this, Title);
        }

        private async Task UpdateIconAsync()
        {
            var core = Web.CoreWebView2;
            if (core == null) return;

            if (IsHomePage)
            {
                IconChanged?.Invoke(this, new SvgImageSource(new Uri("ms-appx:///Web/logo.svg")));
                return;
            }

            try
            {
                using var stream = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                if (stream == null || stream.Size == 0)
                {
                    IconChanged?.Invoke(this, null);
                    return;
                }

                var bitmap = new BitmapImage();
                await bitmap.SetSourceAsync(stream);
                IconChanged?.Invoke(this, bitmap);
            }
            catch (Exception)
            {
                IconChanged?.Invoke(this, null);
            }
        }

        private void ShowEngineError(Exception ex)
        {
            Web.Visibility = Visibility.Collapsed;
            EngineErrorPanel.Visibility = Visibility.Visible;
            EngineErrorText.Text =
                "TapSync's browser uses Microsoft Edge WebView2, which is built into Windows 11. " +
                "If it's missing, install the WebView2 Runtime from Microsoft and restart TapSync.\n\n" + ex.Message;
            Title = "Browser unavailable";
            TitleChanged?.Invoke(this, Title);
        }

        // ---- Settings ----

        private void Settings_Changed(object? sender, EventArgs e)
        {
            ApplySettings();

            // The home page shows the search engine's name and links to the shop, so reload it if either changed.
            var homeUrl = BrowserService.HomeUrl;
            if (homeUrl != _homeUrl)
            {
                _homeUrl = homeUrl;
                if (IsHomePage && Web.CoreWebView2 != null) GoHome();
            }
        }

        private void ApplySettings()
        {
            HomeButton.Visibility = _settings.Current.BrowserShowHomeButton ? Visibility.Visible : Visibility.Collapsed;
            ShowAddress(Web.CoreWebView2?.Source ?? _initialUrl);
        }

        /// <summary>Makes web pages that support dark mode follow the app's theme.</summary>
        private void ApplyColorScheme()
        {
            if (Web.CoreWebView2 is { } core)
            {
                core.Profile.PreferredColorScheme = ActualTheme == ElementTheme.Dark
                    ? CoreWebView2PreferredColorScheme.Dark
                    : CoreWebView2PreferredColorScheme.Light;
            }
        }
    }
}
