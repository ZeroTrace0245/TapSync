using System;
using System.Collections.Generic;
using TapSync.Models;

namespace TapSync.Services
{
    /// <summary>
    /// Where each zone is drawn on the heatmap's floor plan. Layouts you arrange are saved in
    /// settings by zone name; the demo zones have a starting layout; new zones get a free spot.
    /// </summary>
    public static class ZoneLayoutService
    {
        public const double MinSize = 0.08;

        private static readonly Dictionary<string, ZoneLayout> Defaults = new(StringComparer.OrdinalIgnoreCase)
        {
            ["Registration Desk"] = new() { X = 0.03, Y = 0.56, Width = 0.21, Height = 0.38 },
            ["Main Hall"] = new() { X = 0.27, Y = 0.06, Width = 0.45, Height = 0.60 },
            ["VIP Lounge"] = new() { X = 0.75, Y = 0.06, Width = 0.22, Height = 0.36 },
            ["Press Area"] = new() { X = 0.75, Y = 0.47, Width = 0.22, Height = 0.25 },
            ["Backstage"] = new() { X = 0.27, Y = 0.72, Width = 0.45, Height = 0.22 },
        };

        private static AppSettingsService Settings => AppSettingsService.Instance;

        /// <summary>The zone's rectangle; <paramref name="index"/> places zones that have none yet.</summary>
        public static ZoneLayout Get(Zone zone, int index)
        {
            if (Settings.Current.ZoneLayouts.TryGetValue(zone.Name, out var saved)) return Clamp(saved);
            if (Defaults.TryGetValue(zone.Name, out var preset)) return Copy(preset);

            // Stack new zones down the left side.
            int slot = index % 4;
            return new ZoneLayout { X = 0.03, Y = 0.06 + slot * 0.12, Width = 0.20, Height = 0.10 };
        }

        public static void Save(string zoneName, ZoneLayout layout) =>
            Settings.UpdateQuietly(s => s.ZoneLayouts[zoneName] = Clamp(layout));

        public static void ResetAll() => Settings.UpdateQuietly(s => s.ZoneLayouts.Clear());

        public static ZoneLayout Clamp(ZoneLayout l)
        {
            double w = Math.Clamp(l.Width, MinSize, 1);
            double h = Math.Clamp(l.Height, MinSize, 1);
            return new ZoneLayout
            {
                Width = Snap(w),
                Height = Snap(h),
                X = Snap(Math.Clamp(l.X, 0, 1 - w)),
                Y = Snap(Math.Clamp(l.Y, 0, 1 - h)),
            };
        }

        /// <summary>Snap to a 0.5% grid so zones line up neatly.</summary>
        private static double Snap(double v) => Math.Round(v * 200) / 200;

        private static ZoneLayout Copy(ZoneLayout l) => new() { X = l.X, Y = l.Y, Width = l.Width, Height = l.Height };
    }
}
