using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using TapSync.Services;

namespace TapSync.Views
{
    /// <summary>
    /// Built-in web browser with tabs. New tabs open the TapSync home page; what opens on
    /// startup and which search engine is used are chosen in Settings. The page is cached
    /// (NavigationCacheMode=Required) so tabs survive switching to other pages.
    /// </summary>
    public sealed partial class BrowserPage : Page
    {
        private const int MaxHeaderLength = 28;

        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private bool _started;

        public BrowserPage()
        {
            InitializeComponent();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (_started) return;

            _started = true;
            foreach (var url in StartupUrls())
            {
                AddTab(url, select: false);
            }
            Tabs.SelectedIndex = 0;
        }

        /// <summary>What to open the first time the browser is shown, according to Settings.</summary>
        private IEnumerable<string> StartupUrls()
        {
            var s = _settings.Current;
            switch (s.BrowserStartup)
            {
                case BrowserStartup.RestoreTabs when s.BrowserLastTabs.Count > 0:
                    return s.BrowserLastTabs.Select(u => u == BrowserService.HomeToken ? BrowserService.HomeUrl : u);

                case BrowserStartup.CustomPage when !string.IsNullOrWhiteSpace(s.BrowserStartupUrl)
                                                    && BrowserService.TryNormalizeAddress(s.BrowserStartupUrl, out var custom):
                    return new[] { custom };

                default:
                    return new[] { BrowserService.HomeUrl };
            }
        }

        // ---- Tabs ----

        /// <summary>Opens a tab; with no address it opens the TapSync home page.</summary>
        public BrowserTabView AddTab(string? url = null, bool select = true)
        {
            var view = new BrowserTabView(url);

            // Tabs load when first shown, so until then label them with the site's name.
            var header = url == null || BrowserService.IsHomePage(url) ? "TapSync"
                : Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host.Replace("www.", "")
                : url;
            var item = new TabViewItem
            {
                Header = header,
                Content = view,
                IconSource = new FontIconSource { Glyph = "\uE774" },
                // Without these the tab's content is only as tall as the toolbar and the page gets no room.
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
            };
            ToolTipService.SetToolTip(item, header);

            view.TitleChanged += (_, title) =>
            {
                item.Header = title.Length > MaxHeaderLength ? title[..(MaxHeaderLength - 1)] + "…" : title;
                ToolTipService.SetToolTip(item, title);
            };
            view.IconChanged += (_, image) =>
            {
                item.IconSource = image != null
                    ? new ImageIconSource { ImageSource = image }
                    : new FontIconSource { Glyph = "\uE774" };
            };
            view.NewTabRequested += (_, link) => AddTab(link);
            view.AddressChanged += (_, _) => RememberTabs();

            Tabs.TabItems.Add(item);
            if (select)
            {
                Tabs.SelectedItem = item;
            }
            return view;
        }

        private BrowserTabView? CurrentView => (Tabs.SelectedItem as TabViewItem)?.Content as BrowserTabView;

        private void CloseTab(TabViewItem item)
        {
            (item.Content as BrowserTabView)?.Close();
            Tabs.TabItems.Remove(item);

            // Like other browsers' "always one tab": closing the last one opens a fresh home tab.
            if (Tabs.TabItems.Count == 0)
            {
                AddTab();
            }
            RememberTabs();
        }

        private void Tabs_AddTabButtonClick(TabView sender, object args)
        {
            var view = AddTab();
            view.Loaded += (_, _) => view.FocusAddressBar();
        }

        private void Tabs_TabCloseRequested(TabView sender, TabViewTabCloseRequestedEventArgs args) => CloseTab(args.Tab);

        private void Tabs_TabItemsChanged(TabView sender, Windows.Foundation.Collections.IVectorChangedEventArgs args) => RememberTabs();

        /// <summary>Saves the open tabs so "Continue where you left off" can reopen them.</summary>
        private void RememberTabs()
        {
            var urls = Tabs.TabItems
                .OfType<TabViewItem>()
                .Select(i => i.Content as BrowserTabView)
                .Where(v => v != null)
                .Select(v => v!.IsHomePage ? BrowserService.HomeToken : v.CurrentUrl)
                .ToList();

            if (!urls.SequenceEqual(_settings.Current.BrowserLastTabs))
            {
                _settings.UpdateQuietly(s => s.BrowserLastTabs = urls);
            }
        }

        // ---- Keyboard shortcuts ----

        private void NewTab_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            var view = AddTab();
            view.Loaded += (_, _) => view.FocusAddressBar();
            args.Handled = true;
        }

        private void CloseTab_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (Tabs.SelectedItem is TabViewItem item) CloseTab(item);
            args.Handled = true;
        }

        private void FocusAddress_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            CurrentView?.FocusAddressBar();
            args.Handled = true;
        }

        private void Reload_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            CurrentView?.Reload();
            args.Handled = true;
        }

        private void Back_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            CurrentView?.GoBack();
            args.Handled = true;
        }

        private void Forward_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            CurrentView?.GoForward();
            args.Handled = true;
        }

        private void NextTab_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (Tabs.TabItems.Count > 1)
            {
                Tabs.SelectedIndex = (Tabs.SelectedIndex + 1) % Tabs.TabItems.Count;
            }
            args.Handled = true;
        }
    }
}
