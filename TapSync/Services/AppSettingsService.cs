using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TapSync.Services
{
    public enum BackgroundMode
    {
        Mica,
        Acrylic,
        Image
    }

    public enum AppTheme
    {
        System,
        Light,
        Dark
    }

    public sealed class AppSettings
    {
        public AppTheme Theme { get; set; } = AppTheme.System;
        public BackgroundMode BackgroundMode { get; set; } = BackgroundMode.Mica;
        public string? BackgroundImagePath { get; set; }
        public bool BlurEnabled { get; set; } = true;

        /// <summary>How strongly the theme colour is layered over the picture, 0 to 1.</summary>
        public double OverlayOpacity { get; set; } = 0.4;

        /// <summary>False until the welcome tour has been finished or skipped once.</summary>
        public bool HasCompletedOnboarding { get; set; }

        /// <summary>Whether the getting-started guide in Settings is expanded (collapsed by default).</summary>
        public bool SettingsGuideExpanded { get; set; }

        // ---- Built-in browser ----

        /// <summary>Search engine used for anything typed in the address bar that isn't an address.</summary>
        public SearchEngine SearchEngine { get; set; } = SearchEngine.Google;

        /// <summary>What the browser opens the first time it is shown in a session.</summary>
        public BrowserStartup BrowserStartup { get; set; } = BrowserStartup.HomePage;

        /// <summary>The page opened on startup when <see cref="BrowserStartup"/> is CustomPage.</summary>
        public string? BrowserStartupUrl { get; set; }

        public bool BrowserShowHomeButton { get; set; } = true;

        /// <summary>Addresses of the tabs open last time, for "Continue where you left off".</summary>
        public List<string> BrowserLastTabs { get; set; } = new();

        /// <summary>Address the home page's "Visit the TapSync Shop" button opens; null = the local test shop.</summary>
        public string? ShopUrl { get; set; }

        // ---- Live heatmap ----

        /// <summary>Where each zone sits on the floor plan, by zone name.</summary>
        public Dictionary<string, ZoneLayout> ZoneLayouts { get; set; } = new();

        /// <summary>A picture of the venue drawn under the zones; null shows a plain grid.</summary>
        public string? FloorPlanImagePath { get; set; }

        /// <summary>How visible the floor plan picture is, 0 to 1.</summary>
        public double FloorPlanOpacity { get; set; } = 0.6;

        /// <summary>Play a sound when the heatmap raises a crowd alert.</summary>
        public bool HeatmapAlertSound { get; set; } = true;

        /// <summary>Draw arrows on the heatmap showing where people are moving.</summary>
        public bool HeatmapShowFlow { get; set; } = true;

        /// <summary>Warn when a gate has had no taps for this many minutes while others are busy.</summary>
        public int GateQuietMinutes { get; set; } = 15;

        /// <summary>Listen for USB NFC readers (PC/SC) and turn their reads into gate taps.</summary>
        public bool NfcReadersEnabled { get; set; }

        /// <summary>Which gate each NFC reader stands at, by reader name. "@exit" marks an exit reader.</summary>
        public Dictionary<string, string> ReaderGates { get; set; } = new();

        /// <summary>
        /// How this device works with other devices: "Off" (on its own), "Host" (runs the venue
        /// server, and uses it) or "Connect" (uses a venue server somewhere else).
        /// </summary>
        public string VenueMode { get; set; } = VenueModes.Off;

        /// <summary>The port the hosted venue server listens on.</summary>
        public int VenueServerPort { get; set; } = 5180;

        /// <summary>For "Connect": the venue server, e.g. http://192.168.1.20:5180.</summary>
        public string? VenueServerAddress { get; set; }

        /// <summary>For "Connect": the key the venue server shows.</summary>
        public string? VenueKey { get; set; }

        /// <summary>Where alerts go besides the screen: Teams, Slack, Discord, a webhook or email.</summary>
        public List<AlertChannel> AlertChannels { get; set; } = new();

        /// <summary>Send when a zone is nearly full (90%) or full.</summary>
        public bool NotifyZoneFull { get; set; } = true;

        /// <summary>Send when a zone is filling fast. Off by default: it can be chatty.</summary>
        public bool NotifyFillingFast { get; set; }

        /// <summary>Send when a gate has gone quiet (its reader may be unplugged).</summary>
        public bool NotifyGateQuiet { get; set; } = true;

        /// <summary>Send when an evacuation starts or ends.</summary>
        public bool NotifyEvacuation { get; set; } = true;

        /// <summary>The mail server used by email channels.</summary>
        public SmtpSettings Smtp { get; set; } = new();
    }

    /// <summary>
    /// One place alerts are sent. The webhook address or email recipients are kept encrypted for
    /// the current Windows user (a webhook address is as good as a password).
    /// </summary>
    public sealed class AlertChannel
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");

        /// <summary>See <see cref="AlertChannelKinds"/>.</summary>
        public string Kind { get; set; } = AlertChannelKinds.Teams;

        /// <summary>What the user called it, e.g. "Duty manager".</summary>
        public string Name { get; set; } = "";

        /// <summary>The webhook URL or the email addresses, encrypted with Windows DPAPI.</summary>
        public string ProtectedTarget { get; set; } = "";

        public bool Enabled { get; set; } = true;
    }

    public static class AlertChannelKinds
    {
        public const string Teams = "Teams";
        public const string Slack = "Slack";
        public const string Discord = "Discord";
        public const string Webhook = "Webhook";
        public const string Email = "Email";
    }

    public sealed class SmtpSettings
    {
        public string Host { get; set; } = "";
        public int Port { get; set; } = 587;
        public bool UseSsl { get; set; } = true;
        public string UserName { get; set; } = "";

        /// <summary>Encrypted with Windows DPAPI for the current user; never stored as plain text.</summary>
        public string ProtectedPassword { get; set; } = "";

        /// <summary>The sender address; defaults to the user name.</summary>
        public string From { get; set; } = "";
    }

    public static class VenueModes
    {
        public const string Off = "Off";
        public const string Host = "Host";
        public const string Connect = "Connect";
    }

    /// <summary>A zone's rectangle on the floor plan, as fractions (0 to 1) of the plan's width and height.</summary>
    public sealed class ZoneLayout
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Width { get; set; }
        public double Height { get; set; }
    }

    public enum SearchEngine
    {
        Google,
        Bing,
        DuckDuckGo,
        Brave,
        Ecosia
    }

    public enum BrowserStartup
    {
        HomePage,
        RestoreTabs,
        CustomPage
    }

    [JsonSourceGenerationOptions(WriteIndented = true, UseStringEnumConverter = true)]
    [JsonSerializable(typeof(AppSettings))]
    internal sealed partial class AppSettingsJsonContext : JsonSerializerContext
    {
    }

    /// <summary>
    /// Loads and saves user preferences to %LocalAppData%\TapSync\settings.json and
    /// raises <see cref="SettingsChanged"/> so the window can restyle itself live.
    /// </summary>
    public sealed class AppSettingsService
    {
        private static readonly Lazy<AppSettingsService> _instance = new(() => new AppSettingsService());

        public static AppSettingsService Instance => _instance.Value;

        /// <summary>
        /// Where settings and background pictures are kept. Set the TAPSYNC_DATA_DIR environment
        /// variable to use another folder, e.g. to test a first launch without touching real settings.
        /// </summary>
        public static string DataFolder { get; } =
            Environment.GetEnvironmentVariable("TAPSYNC_DATA_DIR") is { Length: > 0 } custom
                ? custom
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TapSync");

        private static string SettingsPath => Path.Combine(DataFolder, "settings.json");
        private static string BackgroundsFolder => Path.Combine(DataFolder, "Backgrounds");

        public static readonly string[] SupportedImageTypes = { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };

        public AppSettings Current { get; }

        public event EventHandler? SettingsChanged;

        private AppSettingsService()
        {
            Current = Load();
        }

        public void Update(Action<AppSettings> change)
        {
            change(Current);
            Current.OverlayOpacity = Math.Clamp(Current.OverlayOpacity, 0, 1);
            Save();
            SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>
        /// Saves a change without raising <see cref="SettingsChanged"/>. For bookkeeping that
        /// doesn't affect how the app looks, such as remembering the browser's open tabs.
        /// </summary>
        public void UpdateQuietly(Action<AppSettings> change)
        {
            change(Current);
            Save();
        }

        /// <summary>
        /// Copies the chosen picture into the app's own folder so the background keeps
        /// working if the original file is moved or deleted. Returns the copy's path.
        /// </summary>
        public string ImportBackgroundImage(string sourcePath)
        {
            Directory.CreateDirectory(BackgroundsFolder);

            var extension = Path.GetExtension(sourcePath).ToLowerInvariant();
            var destination = Path.Combine(BackgroundsFolder, $"background-{DateTime.Now:yyyyMMdd-HHmmss}{extension}");
            File.Copy(sourcePath, destination, overwrite: true);

            DeleteOtherBackgrounds(keep: destination);
            return destination;
        }

        /// <summary>Copies a floor plan picture into the app's folder and returns the copy's path.</summary>
        public string ImportFloorPlanImage(string sourcePath)
        {
            var folder = Path.Combine(DataFolder, "FloorPlans");
            Directory.CreateDirectory(folder);
            var destination = Path.Combine(folder, $"floorplan-{DateTime.Now:yyyyMMdd-HHmmss}{Path.GetExtension(sourcePath).ToLowerInvariant()}");
            File.Copy(sourcePath, destination, overwrite: true);
            foreach (var file in Directory.GetFiles(folder))
            {
                if (string.Equals(file, destination, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
            return destination;
        }

        public void RemoveBackgroundImage()
        {
            Update(s =>
            {
                s.BackgroundImagePath = null;
                if (s.BackgroundMode == BackgroundMode.Image)
                {
                    s.BackgroundMode = BackgroundMode.Mica;
                }
            });
            DeleteOtherBackgrounds(keep: null);
        }

        public bool HasUsableImage =>
            !string.IsNullOrEmpty(Current.BackgroundImagePath) && File.Exists(Current.BackgroundImagePath);

        private static void DeleteOtherBackgrounds(string? keep)
        {
            if (!Directory.Exists(BackgroundsFolder)) return;

            foreach (var file in Directory.GetFiles(BackgroundsFolder))
            {
                if (keep != null && string.Equals(file, keep, StringComparison.OrdinalIgnoreCase)) continue;
                try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    var json = File.ReadAllText(SettingsPath);
                    return JsonSerializer.Deserialize(json, AppSettingsJsonContext.Default.AppSettings) ?? new AppSettings();
                }
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Could not read settings, using defaults: {ex.Message}");
            }

            return new AppSettings();
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(DataFolder);
                File.WriteAllText(SettingsPath, JsonSerializer.Serialize(Current, AppSettingsJsonContext.Default.AppSettings));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Debug.WriteLine($"Could not save settings: {ex.Message}");
            }
        }
    }
}
