using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace TapSync.Services
{
    /// <summary>
    /// Shared logic for the built-in browser: the TapSync home page, turning address-bar text
    /// into a URL or a search, and where browsing data is kept.
    /// </summary>
    public static class BrowserService
    {
        /// <summary>
        /// Made-up host name that WebView2 maps to the app's own Web folder, so the home page
        /// loads from disk (works offline, nothing is deployed anywhere).
        /// </summary>
        public const string HomeHost = "tapsync.home";

        /// <summary>Stored in the saved tab list instead of the home page's full address.</summary>
        public const string HomeToken = "tapsync:home";

        /// <summary>The home page files that ship with the app.</summary>
        public static string WebFolder { get; } = Path.Combine(AppContext.BaseDirectory, "Web");

        /// <summary>Cookies, cache and history for the built-in browser, next to TapSync's settings.</summary>
        public static string UserDataFolder { get; } = Path.Combine(AppSettingsService.DataFolder, "WebView2");

        public static IReadOnlyList<(SearchEngine Engine, string Name)> SearchEngines { get; } = new[]
        {
            (SearchEngine.Google, "Google"),
            (SearchEngine.Bing, "Bing"),
            (SearchEngine.DuckDuckGo, "DuckDuckGo"),
            (SearchEngine.Brave, "Brave Search"),
            (SearchEngine.Ecosia, "Ecosia"),
        };

        private static AppSettings Settings => AppSettingsService.Instance.Current;

        public static string EngineName(SearchEngine engine) =>
            SearchEngines.FirstOrDefault(e => e.Engine == engine).Name ?? engine.ToString();

        /// <summary>Where the shop runs until it is deployed: the TapSync.Shop project on this computer.</summary>
        public const string DefaultShopUrl = "https://localhost:7177/";

        /// <summary>The shop address from Settings, or the local one if none is saved.</summary>
        public static string ShopUrl =>
            TryNormalizeAddress(Settings.ShopUrl ?? "", out var url) && url.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                ? url
                : DefaultShopUrl;

        /// <summary>The TapSync home page, told which search engine to name and where the shop is.</summary>
        public static string HomeUrl =>
            $"https://{HomeHost}/index.html?engine={Uri.EscapeDataString(EngineName(Settings.SearchEngine))}" +
            $"&shop={Uri.EscapeDataString(ShopUrl)}";

        public static bool IsHomePage(string? url) =>
            Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
            uri.Host.Equals(HomeHost, StringComparison.OrdinalIgnoreCase);

        public static string SearchUrl(string query)
        {
            var q = Uri.EscapeDataString(query);
            return Settings.SearchEngine switch
            {
                SearchEngine.Bing => $"https://www.bing.com/search?q={q}",
                SearchEngine.DuckDuckGo => $"https://duckduckgo.com/?q={q}",
                SearchEngine.Brave => $"https://search.brave.com/search?q={q}",
                SearchEngine.Ecosia => $"https://www.ecosia.org/search?q={q}",
                _ => $"https://www.google.com/search?q={q}",
            };
        }

        /// <summary>
        /// Turns what the user typed into something to open: an address as-is (adding https://
        /// when it's missing), otherwise a search with the chosen engine.
        /// </summary>
        public static string ResolveInput(string input)
        {
            var text = input.Trim();
            if (text.Length == 0)
            {
                return HomeUrl;
            }

            if (TryNormalizeAddress(text, out var url))
            {
                return url;
            }

            return SearchUrl(text);
        }

        /// <summary>True if the text is a web address; <paramref name="url"/> is then the full URL.</summary>
        public static bool TryNormalizeAddress(string text, out string url)
        {
            url = "";
            text = text.Trim();
            if (text.Length == 0 || text.Any(char.IsWhiteSpace))
            {
                return false;
            }

            if (Uri.TryCreate(text, UriKind.Absolute, out var absolute) &&
                absolute.Scheme is "http" or "https" or "file")
            {
                url = absolute.AbsoluteUri;
                return true;
            }

            // No scheme: decide whether it looks like a host name, e.g. "example.com/page" or "localhost:5000".
            var hostPart = text.Split('/', '?', '#')[0];
            var hostOnly = hostPart.Split(':')[0];
            bool isLocal = hostOnly.Equals("localhost", StringComparison.OrdinalIgnoreCase);
            bool isIp = IPAddress.TryParse(hostOnly, out _) && hostOnly.Count(c => c == '.') == 3;
            var labels = hostOnly.Split('.');
            bool isDomain = labels.Length >= 2 &&
                            labels.All(l => l.Length > 0 && l.All(c => char.IsLetterOrDigit(c) || c == '-')) &&
                            labels[^1].Length >= 2 && labels[^1].All(char.IsLetter);

            if (!isLocal && !isIp && !isDomain)
            {
                return false;
            }

            var candidate = (isLocal || isIp ? "http://" : "https://") + text;
            if (Uri.TryCreate(candidate, UriKind.Absolute, out var parsed))
            {
                url = parsed.AbsoluteUri;
                return true;
            }

            return false;
        }

        /// <summary>The browser engine's version, e.g. "131.0.2903.70", or null if WebView2 isn't installed.</summary>
        public static string? EngineVersion()
        {
            try
            {
                return CoreWebView2Environment.GetAvailableBrowserVersionString();
            }
            catch (Exception)
            {
                return null;
            }
        }

        // ---- Clearing browsing data ----

        /// <summary>Profile of a browser tab that is open now, if any; set by the browser page.</summary>
        internal static CoreWebView2Profile? ActiveProfile { get; set; }

        /// <summary>
        /// Deletes cookies, cache, history and saved site data. Uses the running browser if there
        /// is one, otherwise deletes the data folder (safe because nothing has it open).
        /// </summary>
        public static async Task ClearBrowsingDataAsync()
        {
            if (ActiveProfile is { } profile)
            {
                await profile.ClearBrowsingDataAsync();
                return;
            }

            if (Directory.Exists(UserDataFolder))
            {
                await Task.Run(() => Directory.Delete(UserDataFolder, recursive: true));
            }
        }
    }
}
