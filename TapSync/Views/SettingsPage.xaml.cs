using System;
using System.IO;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.Windows.Storage.Pickers;
using TapSync.Services;

namespace TapSync.Views
{
    public sealed partial class SettingsPage : Page
    {
        private readonly AppSettingsService _settings = AppSettingsService.Instance;

        // True while controls are being filled from saved settings, so their change events don't save.
        private bool _loading = true;

        public SettingsPage()
        {
            InitializeComponent();
            VersionText.Text = $"Version {typeof(App).Assembly.GetName().Version?.ToString(3) ?? "1.0.0"}";

            WhatIsText.Text = GuideContent.WhatIsTapSync;
            HowItWorksRepeater.ItemsSource = GuideContent.HowItWorks;
            SetupStepsList.ItemsSource = GuideContent.SetupSteps;
            EventDayList.ItemsSource = GuideContent.EventDaySteps;

            Loaded += (_, _) =>
            {
                DemoText.Text = $"TapSync is running with {GuideContent.DemoDataSummary()}. {GuideContent.DemoDataNote}";
                LoadFromSettings();
            };
        }

        private void ReplayTourButton_Click(object sender, RoutedEventArgs e) => App.Shell?.ShowOnboarding();

        // ---- Collapsible guide ----

        private void SetGuideExpanded(bool expanded, bool save)
        {
            GuideBody.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
            GuideChevronRotation.Angle = expanded ? 180 : 0;
            GuideHeader.CornerRadius = expanded ? new CornerRadius(14, 14, 0, 0) : new CornerRadius(14);
            GuideSummaryText.Text = expanded
                ? "What TapSync is, how it works, and how to set up your event"
                : "New here? Open the guide to learn how TapSync works and how to set up your event.";

            var label = expanded ? "Hide guide" : "Show guide";
            ToolTipService.SetToolTip(GuideToggleButton, label);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(GuideToggleButton, label);

            if (save)
            {
                _settings.UpdateQuietly(s => s.SettingsGuideExpanded = expanded);
            }
        }

        private void ToggleGuide() => SetGuideExpanded(GuideBody.Visibility != Visibility.Visible, save: true);

        private void GuideToggleButton_Click(object sender, RoutedEventArgs e) => ToggleGuide();

        private void GuideHeader_Tapped(object sender, Microsoft.UI.Xaml.Input.TappedRoutedEventArgs e)
        {
            // Clicks on the header's own buttons are handled by those buttons.
            for (var d = e.OriginalSource as DependencyObject; d != null && d != GuideHeader; d = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(d))
            {
                if (d is ButtonBase) return;
            }
            ToggleGuide();
        }

        private void GuideHeader_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) =>
            // A faint grey works on both light and dark themes.
            GuideHeader.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Windows.UI.Color.FromArgb(0x18, 0x80, 0x80, 0x80));

        private void GuideHeader_PointerExited(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e) =>
            GuideHeader.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);

        private void LoadFromSettings()
        {
            _loading = true;
            var s = _settings.Current;

            SelectByTag(ThemeComboBox, s.Theme.ToString());
            SelectByTag(BackgroundModeComboBox, s.BackgroundMode.ToString());
            BlurToggle.IsOn = s.BlurEnabled;
            TintSlider.Value = Math.Round(s.OverlayOpacity * 100);
            TintValueText.Text = $"{TintSlider.Value:0}%";

            UpdatePictureOptions();
            _ = RefreshPreviewAsync();
            SetGuideExpanded(s.SettingsGuideExpanded, save: false);

            // Browser
            if (SearchEngineComboBox.Items.Count == 0)
            {
                foreach (var (engine, name) in BrowserService.SearchEngines)
                {
                    SearchEngineComboBox.Items.Add(new ComboBoxItem { Content = name, Tag = engine.ToString() });
                }
            }
            SelectByTag(SearchEngineComboBox, s.SearchEngine.ToString());
            SelectByTag(StartupComboBox, s.BrowserStartup.ToString());
            StartupUrlBox.Text = s.BrowserStartupUrl ?? "";
            StartupUrlPanel.Visibility = s.BrowserStartup == BrowserStartup.CustomPage ? Visibility.Visible : Visibility.Collapsed;
            HomeButtonToggle.IsOn = s.BrowserShowHomeButton;
            ShopUrlBox.Text = BrowserService.ShopUrl;
            EngineVersionText.Text = BrowserService.EngineVersion() is { } version ? $"Version {version}" : "Not installed";

            _loading = false;
        }

        // ---- Browser ----

        private void SearchEngineComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !Enum.TryParse(SelectedTag(SearchEngineComboBox), out SearchEngine engine)) return;
            _settings.Update(s => s.SearchEngine = engine);
        }

        private void StartupComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !Enum.TryParse(SelectedTag(StartupComboBox), out BrowserStartup startup)) return;

            StartupUrlPanel.Visibility = startup == BrowserStartup.CustomPage ? Visibility.Visible : Visibility.Collapsed;
            _settings.Update(s => s.BrowserStartup = startup);
            if (startup == BrowserStartup.CustomPage && string.IsNullOrWhiteSpace(StartupUrlBox.Text))
            {
                StartupUrlBox.Focus(FocusState.Programmatic);
            }
        }

        private void StartupUrlBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                SaveStartupUrl();
                e.Handled = true;
            }
        }

        private void SaveStartupUrl_Click(object sender, RoutedEventArgs e) => SaveStartupUrl();

        private void SaveStartupUrl()
        {
            if (!BrowserService.TryNormalizeAddress(StartupUrlBox.Text, out var url))
            {
                ShowBrowserMessage(InfoBarSeverity.Warning, "That doesn't look like a web address. Try something like www.example.com.");
                return;
            }

            StartupUrlBox.Text = url;
            _settings.Update(s => s.BrowserStartupUrl = url);
            ShowBrowserMessage(InfoBarSeverity.Success, "Start page saved. It opens the next time TapSync starts.");
        }

        private void ShopUrlBox_KeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
        {
            if (e.Key == Windows.System.VirtualKey.Enter)
            {
                SaveShopUrl();
                e.Handled = true;
            }
        }

        private void SaveShopUrl_Click(object sender, RoutedEventArgs e) => SaveShopUrl();

        private void SaveShopUrl()
        {
            if (!BrowserService.TryNormalizeAddress(ShopUrlBox.Text, out var url) ||
                !url.StartsWith("http", StringComparison.OrdinalIgnoreCase))
            {
                ShowBrowserMessage(InfoBarSeverity.Warning, "That doesn't look like a web address. Try something like https://shop.example.com.");
                return;
            }

            ShopUrlBox.Text = url;
            _settings.Update(s => s.ShopUrl = url == BrowserService.DefaultShopUrl ? null : url);
            ShowBrowserMessage(InfoBarSeverity.Success, "Shop address saved. The home page's Shop buttons now open it.");
        }

        private void ResetShopUrl_Click(object sender, RoutedEventArgs e)
        {
            _settings.Update(s => s.ShopUrl = null);
            ShopUrlBox.Text = BrowserService.DefaultShopUrl;
            ShowBrowserMessage(InfoBarSeverity.Success, "The Shop buttons open the shop on this computer again.");
        }

        private void HomeButtonToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _settings.Update(s => s.BrowserShowHomeButton = HomeButtonToggle.IsOn);
        }

        private async void ClearDataButton_Click(object sender, RoutedEventArgs e)
        {
            var confirmed = await UiHelpers.ConfirmAsync(XamlRoot,
                "Clear browsing data?",
                "This signs you out of websites and deletes cookies, cached files and history from TapSync's browser. It can't be undone.",
                "Clear data");
            if (!confirmed) return;

            ClearDataButton.IsEnabled = false;
            try
            {
                await BrowserService.ClearBrowsingDataAsync();
                ShowBrowserMessage(InfoBarSeverity.Success, "Browsing data cleared.");
            }
            catch (Exception ex)
            {
                ShowBrowserMessage(InfoBarSeverity.Error, $"Couldn't clear browsing data: {ex.Message}");
            }
            finally
            {
                ClearDataButton.IsEnabled = true;
            }
        }

        private void ShowBrowserMessage(InfoBarSeverity severity, string message)
        {
            BrowserInfoBar.Severity = severity;
            BrowserInfoBar.Message = message;
            BrowserInfoBar.IsOpen = true;
        }

        private static void SelectByTag(ComboBox comboBox, string tag)
        {
            comboBox.SelectedItem = comboBox.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(i => (string)i.Tag == tag) ?? comboBox.Items.FirstOrDefault();
        }

        private static string? SelectedTag(ComboBox comboBox) => (comboBox.SelectedItem as ComboBoxItem)?.Tag as string;

        private void UpdatePictureOptions()
        {
            PictureOptionsPanel.Visibility = _settings.Current.BackgroundMode == BackgroundMode.Image
                ? Visibility.Visible
                : Visibility.Collapsed;

            bool hasImage = _settings.HasUsableImage;
            RemoveImageButton.IsEnabled = hasImage;
            BlurToggle.IsEnabled = hasImage;
            TintSlider.IsEnabled = hasImage;
            ImageNameText.Text = hasImage
                ? Path.GetFileName(_settings.Current.BackgroundImagePath)
                : "No picture selected. Choose one to use it as the background.";
        }

        private async System.Threading.Tasks.Task RefreshPreviewAsync()
        {
            var bitmap = _settings.HasUsableImage
                ? await ImageLoader.LoadAsync(_settings.Current.BackgroundImagePath, decodePixelWidth: 320)
                : null;

            PreviewImage.Source = bitmap;
            PreviewPlaceholderIcon.Visibility = bitmap == null ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !Enum.TryParse(SelectedTag(ThemeComboBox), out AppTheme theme)) return;
            _settings.Update(s => s.Theme = theme);
        }

        private void BackgroundModeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_loading || !Enum.TryParse(SelectedTag(BackgroundModeComboBox), out BackgroundMode mode)) return;
            _settings.Update(s => s.BackgroundMode = mode);
            UpdatePictureOptions();
        }

        private async void BrowseButton_Click(object sender, RoutedEventArgs e)
        {
            ErrorInfoBar.IsOpen = false;

            try
            {
                var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
                {
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                    ViewMode = PickerViewMode.Thumbnail,
                    CommitButtonText = "Use as background"
                };
                foreach (var type in AppSettingsService.SupportedImageTypes)
                {
                    picker.FileTypeFilter.Add(type);
                }

                var result = await picker.PickSingleFileAsync();
                if (result == null) return; // cancelled

                // Make sure it is really a picture before saving it.
                if (await ImageLoader.LoadAsync(result.Path, decodePixelWidth: 64) == null)
                {
                    ShowError("That file couldn't be opened as a picture. Try a JPG or PNG.");
                    return;
                }

                var copy = _settings.ImportBackgroundImage(result.Path);
                _settings.Update(s =>
                {
                    s.BackgroundImagePath = copy;
                    s.BackgroundMode = BackgroundMode.Image;
                });

                UpdatePictureOptions();
                await RefreshPreviewAsync();
            }
            catch (Exception ex)
            {
                ShowError($"Couldn't set the background picture: {ex.Message}");
            }
        }

        private async void RemoveImageButton_Click(object sender, RoutedEventArgs e)
        {
            _settings.RemoveBackgroundImage();
            LoadFromSettings();
            await RefreshPreviewAsync();
        }

        private void BlurToggle_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loading) return;
            _settings.Update(s => s.BlurEnabled = BlurToggle.IsOn);
        }

        private void TintSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (TintValueText != null)
            {
                TintValueText.Text = $"{e.NewValue:0}%";
            }

            if (_loading) return;
            _settings.Update(s => s.OverlayOpacity = e.NewValue / 100.0);
        }

        private void ShowError(string message)
        {
            ErrorInfoBar.Message = message;
            ErrorInfoBar.IsOpen = true;
        }
    }
}
