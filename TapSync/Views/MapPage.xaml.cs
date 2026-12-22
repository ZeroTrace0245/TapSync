using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Navigation;
using Microsoft.UI.Xaml.Shapes;
using Microsoft.Windows.Storage.Pickers;
using TapSync.Models;
using TapSync.Services;
using Windows.Foundation;
using Windows.UI;

namespace TapSync.Views
{
    /// <summary>One row of the "Zones" list under the plan.</summary>
    public sealed class ZoneRow
    {
        public string Name { get; init; } = "";
        public string CountText { get; init; } = "";
        public string Detail { get; init; } = "";
        public double Percent { get; init; }
        public Brush Brush { get; init; } = new SolidColorBrush(Colors.Gray);
    }

    /// <summary>One row of the "Live gate taps" feed.</summary>
    public sealed class TapRow
    {
        public string Initials { get; init; } = "";
        public string Title { get; init; } = "";
        public string Detail { get; init; } = "";
        public string StatusText { get; init; } = "";
        public string TimeText { get; init; } = "";
        public Brush CategoryBrush { get; init; } = new SolidColorBrush(Colors.Gray);
        public Brush StatusBackground { get; init; } = new SolidColorBrush(Colors.Gray);
        public Brush StatusForeground { get; init; } = new SolidColorBrush(Colors.Gray);
    }

    /// <summary>
    /// Live heatmap: the venue's zones on a floor plan, coloured by how full they are. Who is in
    /// which zone comes from gate taps (NFC can't tell where someone stands, only which gate
    /// they last came through), so this page shows zones, gates and movement between them.
    /// </summary>
    public sealed partial class MapPage : Page
    {
        private const int FeedLength = 12;
        private const int MaxMovingDots = 16;

        private readonly VenueData _data = VenueData.GetInstance();
        private readonly GateSimulationService _simulation = GateSimulationService.Instance;
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly CrowdWatchService _watch = CrowdWatchService.Instance;

        /// <summary>Navigation parameter that opens the page as the full-screen wall display.</summary>
        public const string WallParameter = "wall";

        private readonly Dictionary<string, ZoneVisual> _visuals = new();
        private readonly List<TapRow> _feed = new();
        private DispatcherQueueTimer? _refreshTimer;
        private bool _dirty;
        private bool _editing;
        private string _filter = "All";
        private int _movingDots;
        private string? _loadedPlanPath;
        private int _ticks;
        private bool _wall;
        private DispatcherQueueTimer? _clockTimer;
        private readonly Dictionary<string, InfoBar> _alertBars = new();

        // Replay: while _moment is set, the plan shows that moment instead of now.
        private VenueHistory? _history;
        private VenueMoment? _moment;
        private DateTime _replayTime;
        private DispatcherQueueTimer? _replayTimer;
        private bool _movingSlider;
        private bool Replaying => _moment != null;

        private static readonly Color QuietGateColor = Color.FromArgb(255, 245, 158, 11);
        private static readonly Color GateLightColor = Color.FromArgb(255, 34, 211, 238);

        public MapPage()
        {
            InitializeComponent();
            Loaded += MapPage_Loaded;
            Unloaded += MapPage_Unloaded;
            ActualThemeChanged += (_, _) => { DrawGrid(); RebuildPlan(); };
        }

        // ------------------------------------------------------------ Lifecycle

        private async void MapPage_Loaded(object sender, RoutedEventArgs e)
        {
            _data.GateTapped += Data_GateTapped;
            _data.DataChanged += Data_DataChanged;
            _simulation.RunningChanged += Simulation_RunningChanged;
            _watch.AlertsChanged += Watch_AlertsChanged;
            _watch.GateHealthChanged += Watch_GateHealthChanged;
            _watch.AddViewer();

            _refreshTimer = DispatcherQueue.CreateTimer();
            _refreshTimer.Interval = TimeSpan.FromMilliseconds(500);
            _refreshTimer.Tick += (_, _) =>
            {
                // Numbers follow taps quickly; fill rates and arrows also drift with time, so
                // redraw those every couple of seconds even when nobody tapped.
                if (_dirty || ++_ticks % 4 == 0)
                {
                    RefreshNumbers();
                    DrawFlows();
                }
            };
            _refreshTimer.Start();

            ShowFlowSwitch.IsOn = _settings.Current.HeatmapShowFlow;
            AlertSoundSwitch.IsOn = _settings.Current.HeatmapAlertSound;
            GateQuietBox.Value = _settings.Current.GateQuietMinutes;

            foreach (var tap in _data.RecentTaps.Take(FeedLength).Reverse()) AddToFeed(tap);

            FloorPlanOpacitySlider.Value = _settings.Current.FloorPlanOpacity * 100;
            UpdateSimulationButton();
            RebuildPlan();
            _watch.Check();
            _watch.CheckGates();
            RenderAlerts();
            await LoadFloorPlanAsync();
        }

        private void MapPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _data.GateTapped -= Data_GateTapped;
            _data.DataChanged -= Data_DataChanged;
            _simulation.RunningChanged -= Simulation_RunningChanged;
            _watch.AlertsChanged -= Watch_AlertsChanged;
            _watch.GateHealthChanged -= Watch_GateHealthChanged;
            _watch.RemoveViewer();
            _refreshTimer?.Stop();
            _replayTimer?.Stop();
            _clockTimer?.Stop();
            foreach (var visual in _visuals.Values) visual.Pulse?.Stop();
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            if (e.Parameter as string == WallParameter) ApplyWallMode();
        }

        /// <summary>
        /// Redraw the zones only when the zones themselves changed (added, removed, renamed, new
        /// gates). People coming and going, such as adding the demo crowd, only changes the numbers,
        /// so the zones on screen stay put and a click on one is never lost mid-redraw.
        /// </summary>
        private void Data_DataChanged(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsLoaded) return;
            if (ZoneSignature() != _zoneSignature) RebuildPlan();
            else RefreshNumbers();
            RenderAlerts(); // a zone may have been held or resumed, here or on another device
        });

        private string _zoneSignature = "";

        private string ZoneSignature() =>
            string.Join("|", _data.GetZones().Select(z => $"{z.Id}:{z.Name}:{string.Join(",", z.Gates)}"));

        private void Data_GateTapped(object? sender, GateTap tap)
        {
            _dirty = true;
            AddToFeed(tap);
            AnimateTap(tap);
        }

        // ------------------------------------------------------------ Plan size and grid

        private void PlanHost_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            // Keep the plan roughly 2:1 so a floor plan picture isn't squashed. The wall display
            // instead gives the plan all the height the screen has left.
            if (!_wall)
            {
                double wanted = Math.Clamp(e.NewSize.Width * 0.5, 360, 620);
                if (Math.Abs(PlanHost.Height - wanted) > 1)
                {
                    PlanHost.Height = wanted;
                    return;
                }
            }

            DrawGrid();
            foreach (var visual in _visuals.Values) PositionZone(visual);
            DrawFlows();
        }

        private double PlanWidth => PlanCanvas.ActualWidth;
        private double PlanHeight => PlanCanvas.ActualHeight;
        private bool Dark => ActualTheme == ElementTheme.Dark;

        /// <summary>A faint blueprint grid, shown when there is no floor plan picture.</summary>
        private void DrawGrid()
        {
            GridCanvas.Children.Clear();
            if (FloorPlanImage.Visibility == Visibility.Visible || PlanWidth <= 0) return;

            var faint = new SolidColorBrush(Dark ? Color.FromArgb(18, 255, 255, 255) : Color.FromArgb(22, 0, 0, 60));
            var strong = new SolidColorBrush(Dark ? Color.FromArgb(34, 255, 255, 255) : Color.FromArgb(40, 0, 0, 60));
            for (int i = 1; i < 20; i++)
            {
                var brush = i % 5 == 0 ? strong : faint;
                double x = PlanWidth * i / 20, y = PlanHeight * i / 20;
                GridCanvas.Children.Add(new Line { X1 = x, Y1 = 0, X2 = x, Y2 = PlanHeight, Stroke = brush, StrokeThickness = 1 });
                GridCanvas.Children.Add(new Line { X1 = 0, Y1 = y, X2 = PlanWidth, Y2 = y, Stroke = brush, StrokeThickness = 1 });
            }
        }

        // ------------------------------------------------------------ Zones on the plan

        private sealed class ZoneVisual
        {
            public required Zone Zone;
            public required ZoneLayout Layout;
            public required Grid Root;
            public required Rectangle Area;
            public required Rectangle Glow;
            public required TextBlock NameText;
            public required TextBlock CountText;
            public required TextBlock DetailText;
            public required Border Bar;
            public required Border BarFill;
            public required Border ResizeHandle;
            public required Border HoldBadge;
            public readonly Dictionary<string, (Border Pill, SolidColorBrush Brush, Ellipse Light)> Gates = new();
            public Storyboard? Pulse;
            public Color BaseGateColor;
        }

        private void RebuildPlan()
        {
            foreach (var visual in _visuals.Values) visual.Pulse?.Stop();
            _visuals.Clear();
            PlanCanvas.Children.Clear();
            _movingDots = 0;

            var zones = _data.GetZones();
            _zoneSignature = ZoneSignature();
            NoZonesPanel.Visibility = zones.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            for (int i = 0; i < zones.Count; i++)
            {
                var visual = CreateZone(zones[i], ZoneLayoutService.Get(zones[i], i));
                _visuals[zones[i].Name] = visual;
                PositionZone(visual);
            }

            RefreshNumbers();
        }

        private ZoneVisual CreateZone(Zone zone, ZoneLayout layout)
        {
            var root = new Grid { Tag = zone.Name };
            AutomationProperties.SetName(root, zone.Name);

            var glow = new Rectangle
            {
                RadiusX = 16, RadiusY = 16, Margin = new Thickness(-5),
                Stroke = new SolidColorBrush(Color.FromArgb(255, 239, 68, 68)), StrokeThickness = 3, Opacity = 0,
                IsHitTestVisible = false
            };
            var area = new Rectangle { RadiusX = 14, RadiusY = 14, StrokeThickness = 2 };

            var name = new TextBlock { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush(1) };
            var count = new TextBlock { FontSize = 22, FontWeight = FontWeights.Bold, Foreground = TextBrush(1) };
            var detail = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = TextBrush(0.75) };
            var barFill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left };
            var bar = new Border
            {
                Height = 6, CornerRadius = new CornerRadius(3), VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(12, 0, 12, 12),
                Background = new SolidColorBrush(Dark ? Color.FromArgb(40, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)),
                Child = barFill
            };

            var text = new StackPanel { Margin = new Thickness(12, 10, 12, 0), Spacing = 0, IsHitTestVisible = false };
            text.Children.Add(name);
            text.Children.Add(count);
            text.Children.Add(detail);

            var handle = new Border
            {
                Width = 18, Height = 18, CornerRadius = new CornerRadius(5),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -4, -4),
                Background = new SolidColorBrush(Color.FromArgb(255, 79, 70, 229)),
                BorderBrush = new SolidColorBrush(Colors.White), BorderThickness = new Thickness(2),
                Visibility = _editing ? Visibility.Visible : Visibility.Collapsed,
                ManipulationMode = ManipulationModes.TranslateX | ManipulationModes.TranslateY
            };
            ToolTipService.SetToolTip(handle, "Drag to resize");

            // "On hold" tag in the corner while entries are stopped.
            var holdLabel = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            holdLabel.Children.Add(new FontIcon { Glyph = "\uE769", FontSize = 10, Foreground = new SolidColorBrush(Colors.Black) });
            holdLabel.Children.Add(new TextBlock { Text = "On hold", FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = new SolidColorBrush(Colors.Black) });
            var holdBadge = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11)), CornerRadius = new CornerRadius(8),
                Padding = new Thickness(7, 2, 8, 3), Margin = new Thickness(0, 8, 8, 0),
                HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = holdLabel, Visibility = Visibility.Collapsed, IsHitTestVisible = false
            };

            root.Children.Add(glow);
            root.Children.Add(area);
            root.Children.Add(text);
            root.Children.Add(bar);
            root.Children.Add(holdBadge);
            root.Children.Add(handle);
            Canvas.SetZIndex(root, 1);
            PlanCanvas.Children.Add(root);

            var visual = new ZoneVisual
            {
                Zone = zone, Layout = layout, Root = root, Area = area, Glow = glow,
                NameText = name, CountText = count, DetailText = detail, Bar = bar, BarFill = barFill, ResizeHandle = handle, HoldBadge = holdBadge,
                BaseGateColor = Dark ? Color.FromArgb(235, 30, 41, 59) : Color.FromArgb(240, 255, 255, 255)
            };
            name.Text = zone.Name;

            // Gate markers sit on the zone's bottom edge.
            var gateNames = zone.Gates.Count > 0 ? zone.Gates : new List<string> { $"{zone.Name} Gate" };
            foreach (var gate in gateNames)
            {
                var brush = new SolidColorBrush(visual.BaseGateColor);
                var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
                // The little light on a reader.
                var light = new Ellipse { Width = 6, Height = 6, Fill = new SolidColorBrush(GateLightColor), VerticalAlignment = VerticalAlignment.Center };
                label.Children.Add(light);
                label.Children.Add(new TextBlock { Text = gate, FontSize = 10, Foreground = TextBrush(0.9) });
                var pill = new Border
                {
                    Background = brush, CornerRadius = new CornerRadius(9), Padding = new Thickness(7, 2, 8, 2),
                    BorderThickness = new Thickness(1),
                    BorderBrush = new SolidColorBrush(Dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0)),
                    Child = label, IsHitTestVisible = false
                };
                Canvas.SetZIndex(pill, 5);
                PlanCanvas.Children.Add(pill);
                visual.Gates[gate] = (pill, brush, light);
            }

            root.Tapped += (_, e) => { if (!_editing) ShowPeopleInside(visual); e.Handled = true; };
            root.ManipulationDelta += (_, e) => MoveZone(visual, e);
            root.ManipulationCompleted += (_, _) => ZoneLayoutService.Save(zone.Name, visual.Layout);
            handle.ManipulationDelta += (_, e) => ResizeZone(visual, e);
            handle.ManipulationCompleted += (_, e) => { ZoneLayoutService.Save(zone.Name, visual.Layout); e.Handled = true; };
            ApplyEditMode(visual);
            return visual;
        }

        private void PositionZone(ZoneVisual v)
        {
            if (PlanWidth <= 0 || PlanHeight <= 0) return;

            var r = ZoneRect(v);
            Canvas.SetLeft(v.Root, r.X);
            Canvas.SetTop(v.Root, r.Y);
            v.Root.Width = r.Width;
            v.Root.Height = r.Height;
            v.DetailText.Visibility = r.Height < 104 ? Visibility.Collapsed : Visibility.Visible;
            // Bigger zones (and the wall display) get bigger type, so it reads from a distance.
            v.NameText.FontSize = Math.Clamp(r.Height / 11, 14, 26);
            v.CountText.FontSize = r.Height < 90 || r.Width < 140 ? 16 : Math.Clamp(r.Height / 6, 22, 48);
            v.DetailText.FontSize = Math.Clamp(r.Height / 17, 12, 18);
            UpdateBar(v);

            int n = v.Gates.Count, i = 0;
            foreach (var (pill, _, _) in v.Gates.Values)
            {
                pill.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                double x = r.X + r.Width * (i + 1) / (n + 1) - pill.DesiredSize.Width / 2;
                Canvas.SetLeft(pill, Math.Clamp(x, 0, Math.Max(0, PlanWidth - pill.DesiredSize.Width)));
                Canvas.SetTop(pill, r.Y + r.Height - pill.DesiredSize.Height / 2);
                i++;
            }
        }

        private Rect ZoneRect(ZoneVisual v) =>
            new(v.Layout.X * PlanWidth, v.Layout.Y * PlanHeight, v.Layout.Width * PlanWidth, v.Layout.Height * PlanHeight);

        private static Point Center(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);

        // ------------------------------------------------------------ Colours and numbers

        private void RefreshNumbers()
        {
            _dirty = false;
            var byZone = PeopleByZone();
            var now = Replaying ? _replayTime.ToLocalTime().TimeOfDay : DateTime.Now.TimeOfDay;
            int busiestCount = Math.Max(1, byZone.Count == 0 ? 1 : byZone.Values.Max(l => l.Count));
            var rows = new List<ZoneRow>();
            (string Name, double Ratio)? busiest = null;
            int nearlyFull = 0;

            foreach (var v in _visuals.Values)
            {
                var zone = v.Zone;
                var people = byZone.TryGetValue(zone.Name, out var list) ? list : new List<Attendee>();
                int total = people.Count;
                int shown = _filter == "All" ? total : people.Count(a => a.Category == _filter);
                bool open = !zone.HasTimeWindow || zone.IsOpenAt(now);
                bool held = !Replaying && zone.EntriesHeld; // holds aren't kept in the log
                var trend = Replaying ? default : _watch.GetTrend(zone);
                string trendText = TrendText(zone, trend);
                double ratio = zone.MaxOccupancy > 0 ? (double)total / zone.MaxOccupancy : (double)total / busiestCount * 0.6;
                var heat = HeatColor(ratio);

                // The plan
                if (open || total > 0)
                {
                    byte alpha = (byte)(Dark ? 60 + 130 * Math.Min(1, ratio) : 50 + 120 * Math.Min(1, ratio));
                    v.Area.Fill = new SolidColorBrush(Color.FromArgb(alpha, heat.R, heat.G, heat.B));
                    v.Area.Stroke = new SolidColorBrush(heat);
                    v.Area.StrokeDashArray = null;
                }
                if (!open)
                {
                    if (total == 0) v.Area.Fill = new SolidColorBrush(Color.FromArgb(28, 128, 128, 128));
                    v.Area.Stroke = new SolidColorBrush(Color.FromArgb(160, 128, 128, 128));
                    v.Area.StrokeDashArray = new DoubleCollection { 4, 3 };
                }
                if (held)
                {
                    v.Area.Stroke = new SolidColorBrush(Color.FromArgb(255, 245, 158, 11));
                    v.Area.StrokeDashArray = new DoubleCollection { 6, 3 };
                }
                v.HoldBadge.Visibility = held ? Visibility.Visible : Visibility.Collapsed;

                v.CountText.Text = _filter == "All"
                    ? (zone.MaxOccupancy > 0 ? $"{total} / {zone.MaxOccupancy}" : $"{total}")
                    : $"{shown} {_filter}";
                v.DetailText.Text = !open
                    ? $"Closed · opens {VenueData.FormatTime(zone.OpenFrom!.Value)}"
                    : _filter != "All"
                        ? $"{total} inside in total"
                        : held
                            ? $"Entries on hold · {(zone.MaxOccupancy > 0 ? $"{ratio:P0} full" : $"{total} inside")}"
                            : (zone.MaxOccupancy > 0 ? $"{ratio:P0} full" : "No limit set") + (trendText.Length > 0 ? $" · {trendText}" : "");
                v.BarFill.Background = new SolidColorBrush(open ? heat : Color.FromArgb(160, 128, 128, 128));
                v.Bar.Tag = zone.MaxOccupancy > 0 ? Math.Min(1, ratio) : 0.0;
                v.Bar.Visibility = zone.MaxOccupancy > 0 ? Visibility.Visible : Visibility.Collapsed;
                UpdateBar(v);
                SetPulse(v, open && !held && zone.MaxOccupancy > 0 && ratio >= 0.9);

                // The list and the stats
                if (zone.MaxOccupancy > 0 && ratio >= 0.8) nearlyFull++;
                if (zone.MaxOccupancy > 0 && (busiest == null || ratio > busiest.Value.Ratio)) busiest = (zone.Name, ratio);

                rows.Add(new ZoneRow
                {
                    Name = zone.Name,
                    CountText = zone.MaxOccupancy > 0 ? $"{total} / {zone.MaxOccupancy}" : $"{total}",
                    Percent = zone.MaxOccupancy > 0 ? Math.Min(100, ratio * 100) : 0,
                    Brush = new SolidColorBrush(open ? heat : Colors.Gray),
                    Detail = !open
                        ? $"Closed until {VenueData.FormatTime(zone.OpenFrom!.Value)} · {string.Join(", ", zone.AllowedCategories)}"
                        : $"{(held ? "Entries on hold · " : "")}{(zone.MaxOccupancy > 0 ? $"{ratio:P0} full" : "No limit")} · " +
                          $"{(trendText.Length > 0 && !held ? trendText + " · " : "")}{CategoryBreakdown(people)}"
                });
            }

            ZoneList.ItemsSource = rows;

            int inside = byZone.Values.Sum(l => l.Count);
            InsideText.Text = inside.ToString("N0");
            int capacity = _visuals.Values.Sum(v => v.Zone.MaxOccupancy);
            InsideDetail.Text = capacity > 0 ? $"of {capacity:N0} zone places" : "";
            BusiestText.Text = busiest?.Name ?? "–";
            BusiestDetail.Text = busiest != null ? $"{busiest.Value.Ratio:P0} full" : "";
            NearlyFullText.Text = nearlyFull.ToString();
            var since = DateTime.UtcNow.AddMinutes(-10);
            DeniedText.Text = _moment != null
                ? _moment.TurnedAway.ToString()
                : _data.GetAccessLogs(_data.GetCurrentEvent().Id)
                       .Count(l => l.Status == "Denied" && l.AccessTime >= since).ToString();

            UpdateCrowdButton();
            UpdateHoldBars();
            UpdateGateLights();
        }

        /// <summary>Who is in each zone: right now, or at the replay's moment.</summary>
        private Dictionary<string, List<Attendee>> PeopleByZone()
        {
            if (_moment == null) return _data.GetPeopleByZone();
            var byId = _data.GetAllAttendees().ToDictionary(a => a.Id);
            return _moment.PeopleByZone.ToDictionary(
                p => p.Key,
                p => p.Value.Select(id => byId.TryGetValue(id, out var a) ? a : RemovedGuest).ToList());
        }

        /// <summary>Stands in for someone who was there at the time but has since been removed.</summary>
        private static readonly Attendee RemovedGuest = new() { Id = "", FirstName = "Removed", LastName = "guest", Category = "General" };

        /// <summary>"full in about 4 minutes", "+6 a minute", "emptying, 3 a minute", or nothing when steady.</summary>
        private static string TrendText(Zone zone, ZoneTrend trend)
        {
            if (trend.PerMinute is not double rate) return "";
            if (trend.MinutesToFull is double already && already <= 0.05) return ""; // full now: the count says so
            if (trend.MinutesToFull is double m && m <= 30) return $"full in {CrowdWatchService.FormatMinutes(m)}";
            if (rate >= 1) return $"+{rate:0} a minute";
            if (rate <= -1) return $"emptying, {-rate:0} a minute";
            return "steady";
        }

        private static string CategoryBreakdown(List<Attendee> people)
        {
            if (people.Count == 0) return "empty";
            return string.Join(", ", people.GroupBy(p => p.Category)
                                           .OrderByDescending(g => g.Count())
                                           .Select(g => $"{g.Count()} {g.Key}"));
        }

        private static void UpdateBar(ZoneVisual v)
        {
            double fraction = v.Bar.Tag is double f ? f : 0;
            v.BarFill.Width = Math.Max(0, (v.Root.Width - 24) * fraction);
        }

        /// <summary>Green when quiet, through yellow and orange, to red when full.</summary>
        private static Color HeatColor(double ratio)
        {
            (double At, Color Color)[] stops =
            {
                (0.0, Color.FromArgb(255, 34, 197, 94)),
                (0.55, Color.FromArgb(255, 234, 179, 8)),
                (0.8, Color.FromArgb(255, 249, 115, 22)),
                (1.0, Color.FromArgb(255, 239, 68, 68)),
            };
            ratio = Math.Clamp(ratio, 0, 1);
            for (int i = 1; i < stops.Length; i++)
            {
                if (ratio <= stops[i].At)
                {
                    var (a, ca) = stops[i - 1];
                    var (b, cb) = stops[i];
                    double t = (ratio - a) / (b - a);
                    return Color.FromArgb(255, Lerp(ca.R, cb.R, t), Lerp(ca.G, cb.G, t), Lerp(ca.B, cb.B, t));
                }
            }
            return stops[^1].Color;
        }

        private static byte Lerp(byte a, byte b, double t) => (byte)Math.Round(a + (b - a) * t);

        /// <summary>A red outline that breathes while a zone is 90% full or more.</summary>
        private static void SetPulse(ZoneVisual v, bool on)
        {
            if (on && v.Pulse == null)
            {
                var animation = new DoubleAnimation
                {
                    From = 0.15, To = 1, Duration = TimeSpan.FromMilliseconds(800),
                    AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut }
                };
                Storyboard.SetTarget(animation, v.Glow);
                Storyboard.SetTargetProperty(animation, "Opacity");
                v.Pulse = new Storyboard();
                v.Pulse.Children.Add(animation);
                v.Pulse.Begin();
            }
            else if (!on && v.Pulse != null)
            {
                v.Pulse.Stop();
                v.Pulse = null;
                v.Glow.Opacity = 0;
            }
        }

        private SolidColorBrush TextBrush(double opacity)
        {
            var c = Dark ? Colors.White : Color.FromArgb(255, 15, 23, 42);
            return new SolidColorBrush(Color.FromArgb((byte)(255 * opacity), c.R, c.G, c.B));
        }

        // ------------------------------------------------------------ Tap animations

        private void AnimateTap(GateTap tap)
        {
            if (Replaying) return;
            var zoneName = tap.Kind == GateTapKind.Left ? tap.FromZone : tap.ToZone;
            if (zoneName == null || !_visuals.TryGetValue(zoneName, out var target)) return;

            // Flash the gate: green for in or out, red for turned away.
            if (target.Gates.TryGetValue(tap.Gate, out var gate))
            {
                var flash = tap.Kind == GateTapKind.Denied ? Color.FromArgb(255, 239, 68, 68) : Color.FromArgb(255, 34, 197, 94);
                var animation = new ColorAnimation
                {
                    From = flash, To = target.BaseGateColor, Duration = TimeSpan.FromMilliseconds(900),
                    EnableDependentAnimation = true
                };
                Storyboard.SetTarget(animation, gate.Brush);
                Storyboard.SetTargetProperty(animation, "Color");
                var story = new Storyboard();
                story.Children.Add(animation);
                story.Begin();
            }

            // A dot travelling from where they were to where they went.
            if (tap.Kind != GateTapKind.Entered || _movingDots >= MaxMovingDots || PlanWidth <= 0) return;
            if (_filter != "All" && tap.Attendee.Category != _filter) return;

            var to = ZoneRect(target);
            Point start;
            if (tap.FromZone != null && _visuals.TryGetValue(tap.FromZone, out var from))
            {
                start = Center(ZoneRect(from));
            }
            else
            {
                // Arriving from outside: come in through the gate.
                var g = gate.Pill;
                start = g != null
                    ? new Point(Canvas.GetLeft(g) + g.ActualWidth / 2, Canvas.GetTop(g) + 40)
                    : new Point(Center(to).X, PlanHeight);
            }
            var end = new Point(to.X + to.Width * (0.25 + Random.Shared.NextDouble() * 0.5),
                                to.Y + to.Height * (0.3 + Random.Shared.NextDouble() * 0.45));
            MoveDot(start, end, UiHelpers.CategoryColor(tap.Attendee.Category));
        }

        private void MoveDot(Point start, Point end, Color color)
        {
            var move = new TranslateTransform { X = start.X - 6, Y = start.Y - 6 };
            var dot = new Ellipse
            {
                Width = 12, Height = 12, Fill = new SolidColorBrush(color),
                Stroke = new SolidColorBrush(Colors.White), StrokeThickness = 2,
                RenderTransform = move, IsHitTestVisible = false
            };
            Canvas.SetZIndex(dot, 10);
            PlanCanvas.Children.Add(dot);
            _movingDots++;

            var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
            var travel = TimeSpan.FromMilliseconds(900);
            var story = new Storyboard();
            story.Children.Add(Animate(move, "X", end.X - 6, travel, ease));
            story.Children.Add(Animate(move, "Y", end.Y - 6, travel, ease));
            var fade = new DoubleAnimation { From = 1, To = 0, BeginTime = travel, Duration = TimeSpan.FromMilliseconds(500) };
            Storyboard.SetTarget(fade, dot);
            Storyboard.SetTargetProperty(fade, "Opacity");
            story.Children.Add(fade);
            story.Completed += (_, _) =>
            {
                PlanCanvas.Children.Remove(dot);
                _movingDots = Math.Max(0, _movingDots - 1);
            };
            story.Begin();
        }

        private static DoubleAnimation Animate(DependencyObject target, string property, double to, TimeSpan duration, EasingFunctionBase ease)
        {
            var animation = new DoubleAnimation { To = to, Duration = duration, EasingFunction = ease };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            return animation;
        }

        // ------------------------------------------------------------ Who is inside

        private void ShowPeopleInside(ZoneVisual v)
        {
            // The zone may have just been redrawn (it's no longer on screen) or the page is closing.
            if (!IsLoaded || v.Root.XamlRoot == null || !_visuals.TryGetValue(v.Zone.Name, out var current) || current != v) return;

            var people = PeopleByZone().TryGetValue(v.Zone.Name, out var list) ? list : new List<Attendee>();
            if (_filter != "All") people = people.Where(p => p.Category == _filter).ToList();

            var panel = new StackPanel { Width = 280, Spacing = 10 };
            panel.Children.Add(new TextBlock
            {
                Text = Replaying ? $"{v.Zone.Name} at {_replayTime.ToLocalTime():t}" : v.Zone.Name,
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
            });
            panel.Children.Add(new TextBlock
            {
                Text = people.Count == 0 ? (Replaying ? "Nobody inside then." : "Nobody inside right now.") : $"{people.Count} inside · {CategoryBreakdown(people)}",
                Style = (Style)Application.Current.Resources["CaptionSecondaryTextStyle"], TextWrapping = TextWrapping.Wrap
            });

            var names = new StackPanel { Spacing = 6 };
            foreach (var person in people.OrderBy(p => p.Category).ThenBy(p => p.FullName).Take(200))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
                row.Children.Add(new Ellipse { Width = 8, Height = 8, Fill = UiHelpers.CategoryBrush(person.Category), VerticalAlignment = VerticalAlignment.Center });
                row.Children.Add(new TextBlock { Text = person.FullName });
                row.Children.Add(new TextBlock { Text = person.Category, Style = (Style)Application.Current.Resources["CaptionSecondaryTextStyle"], VerticalAlignment = VerticalAlignment.Center });
                names.Children.Add(row);
            }
            if (people.Count > 0)
            {
                panel.Children.Add(new ScrollViewer { MaxHeight = 260, Content = names });
            }

            // Not FlyoutPlacementMode.Auto: WinUI rejects it here with "The parameter is incorrect".
            // Right still moves to another side when there's no room.
            var flyout = new Flyout { Content = panel, Placement = FlyoutPlacementMode.Right };

            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12 };
            var hold = new Button { Content = v.Zone.EntriesHeld ? "Resume entries" : "Hold entries" };
            ToolTipService.SetToolTip(hold, v.Zone.EntriesHeld
                ? "Let people into this zone again"
                : "Stop new people coming in: its gates turn everyone away until you resume. People inside can still leave.");
            hold.Click += (_, _) =>
            {
                flyout.Hide();
                _data.SetEntriesHeld(v.Zone, !v.Zone.EntriesHeld);
            };
            if (!Replaying) actions.Children.Add(hold);
            var rollCall = new HyperlinkButton { Content = "Open roll call", VerticalAlignment = VerticalAlignment.Center };
            rollCall.Click += (_, _) => App.Shell?.NavigateTo("RollCall");
            actions.Children.Add(rollCall);
            panel.Children.Add(actions);

            try
            {
                flyout.ShowAt(v.Root);
            }
            catch (ArgumentException ex)
            {
                // WinUI refuses to show a flyout on an element that is leaving the screen; skip it.
                System.Diagnostics.Debug.WriteLine($"Couldn't show people in {v.Zone.Name}: {ex.Message}");
            }
        }

        private void OpenAccessRules_Click(object sender, RoutedEventArgs e) => App.Shell?.NavigateTo("AccessRules");

        // ------------------------------------------------------------ Editing the layout

        private void EditLayout_Changed(object sender, RoutedEventArgs e)
        {
            _editing = EditLayoutToggle.IsChecked == true;
            EditHint.IsOpen = _editing;
            foreach (var visual in _visuals.Values) ApplyEditMode(visual);
            DrawFlows(); // arrows get in the way while dragging zones
        }

        private void ApplyEditMode(ZoneVisual v)
        {
            v.Root.ManipulationMode = _editing
                ? ManipulationModes.TranslateX | ManipulationModes.TranslateY
                : ManipulationModes.System;
            v.ResizeHandle.Visibility = _editing ? Visibility.Visible : Visibility.Collapsed;
            v.Area.StrokeThickness = _editing ? 3 : 2;
        }

        private void MoveZone(ZoneVisual v, ManipulationDeltaRoutedEventArgs e)
        {
            if (!_editing || PlanWidth <= 0) return;
            var l = v.Layout;
            l.X = Math.Clamp(l.X + e.Delta.Translation.X / PlanWidth, 0, 1 - l.Width);
            l.Y = Math.Clamp(l.Y + e.Delta.Translation.Y / PlanHeight, 0, 1 - l.Height);
            PositionZone(v);
            DrawFlows();
        }

        private void ResizeZone(ZoneVisual v, ManipulationDeltaRoutedEventArgs e)
        {
            e.Handled = true;
            if (!_editing || PlanWidth <= 0) return;
            var l = v.Layout;
            l.Width = Math.Clamp(l.Width + e.Delta.Translation.X / PlanWidth, ZoneLayoutService.MinSize, 1 - l.X);
            l.Height = Math.Clamp(l.Height + e.Delta.Translation.Y / PlanHeight, ZoneLayoutService.MinSize, 1 - l.Y);
            PositionZone(v);
            DrawFlows();
        }

        private async void ResetLayout_Click(object sender, RoutedEventArgs e)
        {
            if (!await UiHelpers.ConfirmAsync(XamlRoot, "Reset zone layout?",
                    "Every zone goes back to its starting place and size on the floor plan.", "Reset")) return;
            ZoneLayoutService.ResetAll();
            RebuildPlan();
            DrawFlows();
        }

        // ------------------------------------------------------------ Floor plan picture

        private async System.Threading.Tasks.Task LoadFloorPlanAsync()
        {
            var path = _settings.Current.FloorPlanImagePath;
            if (path != _loadedPlanPath)
            {
                FloorPlanImage.Source = await ImageLoader.LoadAsync(path, 1920);
                _loadedPlanPath = FloorPlanImage.Source != null ? path : null;
            }

            bool hasPicture = FloorPlanImage.Source != null;
            FloorPlanImage.Visibility = hasPicture ? Visibility.Visible : Visibility.Collapsed;
            FloorPlanImage.Opacity = _settings.Current.FloorPlanOpacity;
            RemoveFloorPlanButton.IsEnabled = hasPicture;
            FloorPlanOpacitySlider.IsEnabled = hasPicture;
            DrawGrid();
        }

        private async void ChooseFloorPlan_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                var picker = new FileOpenPicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
                {
                    SuggestedStartLocation = PickerLocationId.PicturesLibrary,
                    ViewMode = PickerViewMode.Thumbnail,
                    CommitButtonText = "Use as floor plan"
                };
                foreach (var type in AppSettingsService.SupportedImageTypes) picker.FileTypeFilter.Add(type);

                var result = await picker.PickSingleFileAsync();
                if (result == null) return;

                if (await ImageLoader.LoadAsync(result.Path, 64) == null)
                {
                    await UiHelpers.ConfirmAsync(XamlRoot, "Can't use that file", "That file couldn't be opened as a picture. Try a JPG or PNG.", "OK");
                    return;
                }

                var copy = _settings.ImportFloorPlanImage(result.Path);
                _settings.UpdateQuietly(s => s.FloorPlanImagePath = copy);
                await LoadFloorPlanAsync();
            }
            catch (Exception ex)
            {
                await UiHelpers.ConfirmAsync(XamlRoot, "Couldn't add the floor plan", ex.Message, "OK");
            }
        }

        private async void RemoveFloorPlan_Click(object sender, RoutedEventArgs e)
        {
            _settings.UpdateQuietly(s => s.FloorPlanImagePath = null);
            await LoadFloorPlanAsync();
        }

        private void FloorPlanOpacity_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (!IsLoaded) return;
            FloorPlanImage.Opacity = e.NewValue / 100;
            _settings.UpdateQuietly(s => s.FloorPlanOpacity = e.NewValue / 100);
        }

        // ------------------------------------------------------------ Toolbar

        private void SimulationButton_Click(object sender, RoutedEventArgs e)
        {
            if (_simulation.IsRunning)
            {
                _simulation.Stop();
                return;
            }

            // An empty venue makes a dull heatmap: bring a crowd along the first time.
            if (_data.DemoCrowdCount == 0) _data.AddDemoCrowd(260);
            _simulation.Start();
        }

        private void Simulation_RunningChanged(object? sender, EventArgs e) => UpdateSimulationButton();

        private void UpdateSimulationButton()
        {
            bool running = _simulation.IsRunning;
            SimulationIcon.Glyph = running ? "\uE769" : "\uE768";
            SimulationText.Text = running ? "Pause simulation" : "Simulate gate taps";
            FeedSubtitle.Text = running ? "Simulated taps, newest first." : "Every wristband tap, newest first.";
        }

        private async void CrowdButton_Click(object sender, RoutedEventArgs e)
        {
            if (_data.DemoCrowdCount > 0)
            {
                if (!await UiHelpers.ConfirmAsync(XamlRoot, "Remove the demo crowd?",
                        $"This removes the {_data.DemoCrowdCount} made-up guests from Registration, the heatmap and roll call. Your own attendees stay.",
                        "Remove")) return;
                _simulation.Stop();
                _data.RemoveDemoCrowd();
                _feed.Clear();
                FeedList.ItemsSource = null;
                FeedEmptyText.Visibility = Visibility.Visible;
            }
            else
            {
                _data.AddDemoCrowd(260);
            }
        }

        private void UpdateCrowdButton()
        {
            bool hasCrowd = _data.DemoCrowdCount > 0;
            CrowdIcon.Glyph = hasCrowd ? "\uE74D" : "\uE716";
            CrowdText.Text = hasCrowd ? "Remove demo crowd" : "Add demo crowd";
            ToolTipService.SetToolTip(CrowdButton, hasCrowd
                ? "Remove the made-up guests"
                : "Add 260 made-up guests so there's a crowd to watch. They also appear in Registration and Roll Call.");
        }

        private void CategoryFilter_Changed(object sender, SelectionChangedEventArgs e)
        {
            _filter = (CategoryFilterComboBox.SelectedItem as ComboBoxItem)?.Tag as string ?? "All";
            if (IsLoaded) RefreshNumbers();
        }

        // ------------------------------------------------------------ Live feed

        private void AddToFeed(GateTap tap)
        {
            var (status, color) = tap.Kind switch
            {
                GateTapKind.Entered => ("In", Color.FromArgb(255, 16, 156, 16)),
                GateTapKind.Left => ("Out", Color.FromArgb(255, 100, 116, 139)),
                _ => ("Denied", Color.FromArgb(255, 220, 50, 40)),
            };

            string title = tap.Kind switch
            {
                GateTapKind.Entered when tap.FromZone != null => $"{tap.Attendee.FullName}: {tap.FromZone} → {tap.ToZone}",
                GateTapKind.Entered => $"{tap.Attendee.FullName} arrived in {tap.ToZone}",
                GateTapKind.Left => $"{tap.Attendee.FullName} left the venue",
                _ => $"{tap.Attendee.FullName} tried {tap.ToZone}",
            };

            _feed.Insert(0, new TapRow
            {
                Initials = UiHelpers.Initials(tap.Attendee),
                Title = title,
                Detail = tap.Kind == GateTapKind.Denied ? $"{tap.Gate} · {tap.Reason}" : $"{tap.Gate} · {tap.Attendee.Category}",
                StatusText = status,
                TimeText = tap.Time.ToString("T"),
                CategoryBrush = UiHelpers.CategoryBrush(tap.Attendee.Category),
                StatusBackground = UiHelpers.SoftBrush(color),
                StatusForeground = new SolidColorBrush(color),
            });
            if (_feed.Count > FeedLength) _feed.RemoveAt(_feed.Count - 1);

            FeedList.ItemsSource = null;
            FeedList.ItemsSource = _feed;
            FeedEmptyText.Visibility = Visibility.Collapsed;
        }

        // ------------------------------------------------------------ Movement arrows

        /// <summary>
        /// Arrows between zones, thicker for more people, from gate taps in the last 10 minutes.
        /// Two-way traffic gets two arrows side by side.
        /// </summary>
        private void DrawFlows()
        {
            FlowCanvas.Children.Clear();
            bool show = _settings.Current.HeatmapShowFlow;
            FlowLegend.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show || PlanWidth <= 0 || _editing) return;

            var source = _moment != null
                ? _moment.Flows.Select(f => new ZoneFlow(f.From, f.To, f.Count)).ToList()
                : _watch.GetFlows();
            var flows = source
                              .Where(f => f.Count >= 2 && _visuals.ContainsKey(f.From) && _visuals.ContainsKey(f.To))
                              .Take(8)
                              .ToList();
            if (flows.Count == 0) return;

            int busiest = flows.Max(f => f.Count);
            var ink = Dark ? Color.FromArgb(215, 226, 232, 240) : Color.FromArgb(200, 30, 41, 59);
            var labelBack = Dark ? Color.FromArgb(230, 15, 23, 42) : Color.FromArgb(235, 255, 255, 255);

            foreach (var flow in flows)
            {
                var a = ZoneRect(_visuals[flow.From]);
                var b = ZoneRect(_visuals[flow.To]);
                Point ca = Center(a), cb = Center(b);
                double dx = cb.X - ca.X, dy = cb.Y - ca.Y, length = Math.Sqrt(dx * dx + dy * dy);
                if (length < 1) continue;
                double ux = dx / length, uy = dy / length;

                // Start and finish at the zones' edges, nudged sideways if traffic goes both ways.
                bool twoWay = flows.Any(f => f.From == flow.To && f.To == flow.From);
                double side = twoWay ? 8 : 0;
                double startT = EdgeDistance(a, ux, uy), endT = EdgeDistance(b, ux, uy);
                double gap = length - startT - endT;
                double inset = gap < 60 ? Math.Min(40, (60 - gap) / 2 + 10) : -6;
                var start = new Point(ca.X + ux * (startT - inset) - uy * side, ca.Y + uy * (startT - inset) + ux * side);
                var end = new Point(cb.X - ux * (endT - inset) - uy * side, cb.Y - uy * (endT - inset) + ux * side);
                if ((end.X - start.X) * ux + (end.Y - start.Y) * uy < 24) continue;

                double thickness = 2 + 6.0 * flow.Count / busiest;
                double head = 8 + thickness;
                var brush = new SolidColorBrush(ink);
                var shaftEnd = new Point(end.X - ux * head * 0.8, end.Y - uy * head * 0.8);
                FlowCanvas.Children.Add(new Line
                {
                    X1 = start.X, Y1 = start.Y, X2 = shaftEnd.X, Y2 = shaftEnd.Y,
                    Stroke = brush, StrokeThickness = thickness,
                    StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Flat
                });

                double wing = head * 0.6;
                FlowCanvas.Children.Add(new Polygon
                {
                    Fill = brush,
                    Points = new PointCollection
                    {
                        end,
                        new Point(end.X - ux * head - uy * wing, end.Y - uy * head + ux * wing),
                        new Point(end.X - ux * head + uy * wing, end.Y - uy * head - ux * wing),
                    }
                });

                // How many, halfway along.
                var label = new Border
                {
                    Background = new SolidColorBrush(labelBack), CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(6, 1, 6, 2), BorderBrush = brush, BorderThickness = new Thickness(1),
                    Child = new TextBlock { Text = flow.Count.ToString(), FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = TextBrush(1) }
                };
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, (start.X + end.X) / 2 - label.DesiredSize.Width / 2);
                Canvas.SetTop(label, (start.Y + end.Y) / 2 - label.DesiredSize.Height / 2);
                FlowCanvas.Children.Add(label);
            }
        }

        /// <summary>How far from a rectangle's centre, going in direction (ux, uy), its edge is.</summary>
        private static double EdgeDistance(Rect r, double ux, double uy)
        {
            double tx = Math.Abs(ux) < 1e-6 ? double.MaxValue : r.Width / 2 / Math.Abs(ux);
            double ty = Math.Abs(uy) < 1e-6 ? double.MaxValue : r.Height / 2 / Math.Abs(uy);
            return Math.Min(tx, ty);
        }

        private void ShowFlow_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            _settings.UpdateQuietly(s => s.HeatmapShowFlow = ShowFlowSwitch.IsOn);
            DrawFlows();
        }

        private void AlertSound_Toggled(object sender, RoutedEventArgs e)
        {
            if (!IsLoaded) return;
            _settings.UpdateQuietly(s => s.HeatmapAlertSound = AlertSoundSwitch.IsOn);
        }

        // ------------------------------------------------------------ Crowd alerts

        private void Watch_AlertsChanged(object? sender, EventArgs e) => RenderAlerts();

        private void Watch_GateHealthChanged(object? sender, EventArgs e)
        {
            RenderAlerts();
            UpdateGateLights();
        }

        /// <summary>Quiet gates get an amber light and outline on the plan.</summary>
        private void UpdateGateLights()
        {
            var quiet = Replaying ? new HashSet<string>() : _watch.QuietGates.Select(q => q.Gate).ToHashSet();
            foreach (var v in _visuals.Values)
            {
                foreach (var (gate, (pill, _, light)) in v.Gates)
                {
                    bool isQuiet = quiet.Contains(gate);
                    if (light.Fill is SolidColorBrush lb) lb.Color = isQuiet ? QuietGateColor : GateLightColor;
                    pill.BorderBrush = new SolidColorBrush(isQuiet ? QuietGateColor
                        : Dark ? Color.FromArgb(60, 255, 255, 255) : Color.FromArgb(40, 0, 0, 0));
                    pill.BorderThickness = new Thickness(isQuiet ? 2 : 1);
                }
            }
        }

        private void GateQuiet_Changed(NumberBox sender, NumberBoxValueChangedEventArgs args)
        {
            if (!IsLoaded || double.IsNaN(args.NewValue)) return;
            int minutes = (int)Math.Clamp(Math.Round(args.NewValue), 1, 240);
            _settings.UpdateQuietly(s => s.GateQuietMinutes = minutes);
            _watch.CheckGates();
        }

        /// <summary>
        /// One bar per zone that needs attention, with a button to hold entries, then one per zone
        /// that's on hold, with a button to let people in again. Bars are updated in place so
        /// they don't flicker as the numbers change.
        /// </summary>
        private void RenderAlerts()
        {
            AlertsPanel.Visibility = Replaying ? Visibility.Collapsed : Visibility.Visible;
            var zones = _data.GetZones().ToDictionary(z => z.Name);
            var wanted = new List<string>();

            foreach (var alert in _watch.ActiveAlerts)
            {
                if (!zones.TryGetValue(alert.ZoneName, out var zone)) continue;
                string key = "alert:" + zone.Name;
                wanted.Add(key);

                if (!_alertBars.TryGetValue(key, out var bar))
                {
                    var holdButton = new Button { Content = "Hold entries" };
                    ToolTipService.SetToolTip(holdButton, "Stop new people coming in: its gates turn everyone away until you resume. People inside can still leave.");
                    holdButton.Click += (_, _) => _data.SetEntriesHeld(zone, true);
                    bar = new InfoBar { IsOpen = true, IsClosable = true, ActionButton = holdButton };
                    bar.CloseButtonClick += (_, _) => _watch.Dismiss(zone.Name);
                    _alertBars[key] = bar;
                }
                bar.Severity = alert.Level >= ZoneAlertLevel.NearlyFull ? InfoBarSeverity.Error : InfoBarSeverity.Warning;
                bar.Title = alert.Title;
                bar.Message = alert.Message;
                bar.IsOpen = true;
            }

            // During an evacuation every zone is on hold; the evacuation banner says so once.
            foreach (var zone in zones.Values.Where(z => z.EntriesHeld && !_data.IsEvacuating))
            {
                string key = "hold:" + zone.Name;
                wanted.Add(key);

                if (!_alertBars.TryGetValue(key, out var bar))
                {
                    var resume = new Button { Content = "Resume entries" };
                    resume.Click += (_, _) => _data.SetEntriesHeld(zone, false);
                    bar = new InfoBar
                    {
                        IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational,
                        Title = $"Entries to {zone.Name} are on hold", ActionButton = resume
                    };
                    _alertBars[key] = bar;
                }
            }

            foreach (var quiet in _watch.QuietGates)
            {
                string key = "gate:" + quiet.Gate;
                wanted.Add(key);

                if (!_alertBars.TryGetValue(key, out var bar))
                {
                    string gate = quiet.Gate;
                    bar = new InfoBar { IsOpen = true, IsClosable = true, Severity = InfoBarSeverity.Warning };
                    bar.CloseButtonClick += (_, _) => _watch.DismissGate(gate);
                    _alertBars[key] = bar;
                }
                bar.Title = $"{quiet.Gate} has gone quiet";
                bar.Message = (quiet.NeverTapped
                                  ? $"No taps since TapSync started {CrowdWatchService.FormatMinutes(quiet.QuietMinutes)} ago"
                                  : $"No taps for {CrowdWatchService.FormatMinutes(quiet.QuietMinutes)}") +
                              $" while other gates are busy. Check that its reader at {quiet.Zone} is plugged in and working.";
            }

            foreach (var key in _alertBars.Keys.Except(wanted).ToList()) _alertBars.Remove(key);

            var current = AlertsPanel.Children.Cast<InfoBar>().ToList();
            var desired = wanted.Select(k => _alertBars[k]).ToList();
            if (!current.SequenceEqual(desired))
            {
                AlertsPanel.Children.Clear();
                foreach (var bar in desired) AlertsPanel.Children.Add(bar);
            }
            UpdateHoldBars();
        }

        /// <summary>Keeps the "on hold" bars' head counts current.</summary>
        private void UpdateHoldBars()
        {
            var byZone = _data.GetPeopleByZone();
            foreach (var zone in _data.GetZones().Where(z => z.EntriesHeld))
            {
                if (!_alertBars.TryGetValue("hold:" + zone.Name, out var bar)) continue;
                int inside = byZone.TryGetValue(zone.Name, out var list) ? list.Count : 0;
                bar.Message = "Its gates turn new arrivals away. " +
                              (zone.MaxOccupancy > 0 ? $"{inside} of {zone.MaxOccupancy} inside now." : $"{inside} inside now.");
            }
        }

        // ------------------------------------------------------------ Replay

        private void StartReplay_Click(object sender, RoutedEventArgs e)
        {
            var history = new VenueHistory(_data);
            if (history.IsEmpty)
            {
                ShowHistoryMessage(InfoBarSeverity.Informational, "Nothing to replay yet",
                    "Replays are built from gate taps. Once the gates have had some taps, you can drag back through them here.");
                return;
            }

            HistoryInfoBar.IsOpen = false;
            _history = history;
            ReplayStartText.Text = history.From.ToLocalTime().ToString("t");
            ReplayEndText.Text = history.To.ToLocalTime().ToString("t");
            ReplayBar.Visibility = Visibility.Visible;
            HeaderText.Text = "Replay";
            SetReplayTime(history.To);
            RenderAlerts();
        }

        private void StopReplay_Click(object sender, RoutedEventArgs e) => StopReplay();

        private void StopReplay()
        {
            _replayTimer?.Stop();
            ReplayPlayIcon.Glyph = "\uE768";
            _history = null;
            _moment = null;
            ReplayBar.Visibility = Visibility.Collapsed;
            HeaderText.Text = "Live Heatmap";
            SubtitleText.Text = "How full each zone is right now, worked out from gate taps.";
            RefreshNumbers();
            DrawFlows();
            RenderAlerts();
        }

        /// <summary>Shows the plan as it was at <paramref name="utc"/>.</summary>
        private void SetReplayTime(DateTime utc)
        {
            if (_history == null) return;
            if (utc < _history.From) utc = _history.From;
            if (utc > _history.To) utc = _history.To;
            _replayTime = utc;
            _moment = _history.At(utc);

            var local = utc.ToLocalTime();
            ReplayTimeText.Text = local.ToString("T");
            SubtitleText.Text = $"How full each zone was at {local:t}, rebuilt from gate taps. Press Esc or Back to live to return.";

            double span = (_history.To - _history.From).TotalSeconds;
            _movingSlider = true;
            ReplaySlider.Value = span <= 0 ? ReplaySlider.Maximum : (utc - _history.From).TotalSeconds / span * ReplaySlider.Maximum;
            _movingSlider = false;

            RefreshNumbers();
            DrawFlows();
        }

        private void ReplaySlider_Changed(object sender, RangeBaseValueChangedEventArgs e)
        {
            if (_movingSlider || _history == null) return;
            var span = _history.To - _history.From;
            SetReplayTime(_history.From + span * (e.NewValue / ReplaySlider.Maximum));
        }

        private void ReplayPlay_Click(object sender, RoutedEventArgs e)
        {
            if (_history == null) return;
            if (_replayTimer?.IsRunning == true)
            {
                _replayTimer.Stop();
                ReplayPlayIcon.Glyph = "\uE768";
                AutomationProperties.SetName(ReplayPlayButton, "Play replay");
                return;
            }

            if (_replayTime >= _history.To) SetReplayTime(_history.From); // play again from the start
            if (_replayTimer == null)
            {
                _replayTimer = DispatcherQueue.CreateTimer();
                _replayTimer.Interval = TimeSpan.FromMilliseconds(100);
                _replayTimer.Tick += (_, _) => ReplayTick();
            }
            _replayTimer.Start();
            ReplayPlayIcon.Glyph = "\uE769";
            AutomationProperties.SetName(ReplayPlayButton, "Pause replay");
        }

        private void ReplayTick()
        {
            if (_history == null) return;
            double speed = double.TryParse((ReplaySpeedComboBox.SelectedItem as ComboBoxItem)?.Tag as string, out var s) ? s : 60;
            SetReplayTime(_replayTime.AddSeconds(0.1 * speed));
            if (_replayTime >= _history.To)
            {
                _replayTimer!.Stop();
                ReplayPlayIcon.Glyph = "\uE768";
                AutomationProperties.SetName(ReplayPlayButton, "Play replay");
            }
        }

        // ------------------------------------------------------------ Peak report

        private async void ExportReport_Click(object sender, RoutedEventArgs e)
        {
            var history = new VenueHistory(_data);
            if (history.IsEmpty)
            {
                ShowHistoryMessage(InfoBarSeverity.Informational, "Nothing to report yet",
                    "The peak report is worked out from gate taps. Once the gates have had some taps, export it again.");
                return;
            }

            try
            {
                string name = string.Concat(_data.GetCurrentEvent().Name.Split(System.IO.Path.GetInvalidFileNameChars())).Trim();
                var picker = new FileSavePicker(XamlRoot.ContentIslandEnvironment.AppWindowId)
                {
                    SuggestedStartLocation = PickerLocationId.DocumentsLibrary,
                    SuggestedFileName = $"{(name.Length > 0 ? name : "TapSync")} peak report {DateTime.Now:yyyy-MM-dd}",
                    CommitButtonText = "Export"
                };
                picker.FileTypeChoices.Add("CSV (opens in Excel)", new List<string> { ".csv" });

                var file = await picker.PickSaveFileAsync();
                if (file == null) return;

                var reports = history.Report(_data.GetZones());
                CsvService.ExportPeakReport(reports, file.Path);

                var busiest = reports.Where(r => r.Limit > 0 && r.PeakTime != null)
                                     .OrderByDescending(r => (double)r.PeakInside / r.Limit)
                                     .FirstOrDefault();
                string summary = $"{reports.Count} zones, from {history.TapCount:N0} gate taps between " +
                                 $"{history.From.ToLocalTime():t} and {history.To.ToLocalTime():t}.";
                if (busiest != null)
                {
                    summary += $" Busiest: {busiest.Zone}, {busiest.PeakInside} of {busiest.Limit} at {busiest.PeakTime!.Value.ToLocalTime():t}.";
                }

                var open = new Button { Content = "Open" };
                string path = file.Path;
                open.Click += (_, _) =>
                {
                    try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true }); }
                    catch (Exception ex) { ShowHistoryMessage(InfoBarSeverity.Error, "Couldn't open the report", ex.Message); }
                };
                ShowHistoryMessage(InfoBarSeverity.Success, "Peak report saved", summary, open);
            }
            catch (Exception ex)
            {
                ShowHistoryMessage(InfoBarSeverity.Error, "Couldn't save the peak report", ex.Message);
            }
        }

        private void ShowHistoryMessage(InfoBarSeverity severity, string title, string message, ButtonBase? action = null)
        {
            HistoryInfoBar.Severity = severity;
            HistoryInfoBar.Title = title;
            HistoryInfoBar.Message = message;
            HistoryInfoBar.ActionButton = action;
            HistoryInfoBar.IsOpen = true;
        }

        // ------------------------------------------------------------ Wall display

        private void WallDisplay_Click(object sender, RoutedEventArgs e) => WallDisplayWindow.Open();

        private void CloseWall_Click(object sender, RoutedEventArgs e) => WallDisplayWindow.CloseCurrent();

        private void Escape_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
        {
            if (Replaying && !_wall)
            {
                args.Handled = true;
                StopReplay();
                return;
            }
            if (!_wall) return;
            args.Handled = true;
            WallDisplayWindow.CloseCurrent();
        }

        /// <summary>
        /// The big-screen version: no toolbar or lists, the event name and a clock on top, and the
        /// plan stretched to fill the rest of the screen.
        /// </summary>
        private void ApplyWallMode()
        {
            _wall = true;
            Toolbar.Visibility = Visibility.Collapsed;
            ListsGrid.Visibility = Visibility.Collapsed;
            WallClockPanel.Visibility = Visibility.Visible;
            WallEvacuationHost.Visibility = Visibility.Visible;
            HeaderText.Text = _data.GetCurrentEvent().Name;
            SubtitleText.Text = "Live Heatmap · how full each zone is right now";
            PageStack.MaxWidth = double.PositiveInfinity;
            PageScroller.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;

            WallClockText.Text = DateTime.Now.ToString("t");
            _clockTimer = DispatcherQueue.CreateTimer();
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += (_, _) => WallClockText.Text = DateTime.Now.ToString("t");
            _clockTimer.Start();

            SizeChanged += (_, _) => FitPlanToScreen();
            AlertsPanel.SizeChanged += (_, _) => FitPlanToScreen();
            StatsGrid.SizeChanged += (_, _) => FitPlanToScreen();
        }

        private void FitPlanToScreen()
        {
            if (!_wall || PlanHost.XamlRoot == null) return;
            double top = PlanHost.TransformToVisual(this).TransformPoint(new Point(0, 0)).Y;
            double wanted = Math.Max(320, ActualHeight - top - 28);
            if (Math.Abs(PlanHost.Height - wanted) > 1) PlanHost.Height = wanted;
        }
    }
}
