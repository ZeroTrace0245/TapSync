using System;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Animation;
using TapSync.Models;
using TapSync.Services;

namespace TapSync.Views
{
    /// <summary>
    /// Shown across the top of every TapSync window while an evacuation is on. It follows the
    /// event's evacuation state, which the venue server shares, so starting an evacuation on one
    /// device shows it on all of them, the wall display included.
    /// </summary>
    public sealed partial class EvacuationBanner : UserControl
    {
        private readonly VenueData _data = VenueData.GetInstance();
        private readonly DispatcherQueueTimer _clock;
        private Storyboard? _pulse;

        /// <summary>For the wall display: bigger text and no buttons.</summary>
        public bool IsWall { get; set; }

        public EvacuationBanner()
        {
            InitializeComponent();
            _clock = DispatcherQueue.GetForCurrentThread().CreateTimer();
            _clock.Interval = TimeSpan.FromSeconds(1);
            _clock.Tick += (_, _) => Update();

            Loaded += (_, _) =>
            {
                _data.DataChanged += Data_Changed;
                if (IsWall)
                {
                    Actions.Visibility = Visibility.Collapsed;
                    TitleText.FontSize = 40;
                    MessageText.FontSize = 28;
                    DetailText.FontSize = 22;
                    Icon.FontSize = 48;
                }
                Update();
            };
            Unloaded += (_, _) =>
            {
                _data.DataChanged -= Data_Changed;
                _clock.Stop();
                _pulse?.Stop();
            };
        }

        private void Data_Changed(object? sender, EventArgs e) => DispatcherQueue.TryEnqueue(Update);

        private void Update()
        {
            var ev = _data.GetCurrentEvent();
            if (ev.EvacuationStartedAt is not DateTime started)
            {
                Visibility = Visibility.Collapsed;
                _clock.Stop();
                _pulse?.Stop();
                _pulse = null;
                return;
            }

            Visibility = Visibility.Visible;
            if (!_clock.IsRunning) _clock.Start();
            StartPulse();

            MessageText.Text = ev.EvacuationMessage ?? "";
            MessageText.Visibility = string.IsNullOrEmpty(ev.EvacuationMessage) ? Visibility.Collapsed : Visibility.Visible;

            var elapsed = DateTime.UtcNow - started;
            int inside = 0, unaccounted = 0;
            foreach (var person in _data.GetPeopleInside())
            {
                inside++;
                if (_data.GetRollCallStatus(person.Id) != RollCallStatus.AccountedFor) unaccounted++;
            }
            int left = _data.CountLeftSinceEvacuation();

            DetailText.Text = $"Started {started.ToLocalTime():t} · {Elapsed(elapsed)} ago · " +
                              $"{unaccounted} of {inside} inside not yet accounted for · {left} tapped out since" +
                              (IsWall ? "" : ". All gates are turning people away.");
        }

        private static string Elapsed(TimeSpan t) =>
            t.TotalHours >= 1 ? $"{(int)t.TotalHours} h {t.Minutes} min" : $"{(int)t.TotalMinutes}:{t.Seconds:00}";

        /// <summary>The warning icon breathes, so the bar catches the eye.</summary>
        private void StartPulse()
        {
            if (_pulse != null) return;
            var animation = new DoubleAnimation
            {
                From = 1, To = 0.25, Duration = TimeSpan.FromMilliseconds(700),
                AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever
            };
            Storyboard.SetTarget(animation, Icon);
            Storyboard.SetTargetProperty(animation, "Opacity");
            _pulse = new Storyboard();
            _pulse.Children.Add(animation);
            _pulse.Begin();
        }

        private void OpenRollCall_Click(object sender, RoutedEventArgs e) => App.Shell?.NavigateTo("RollCall");

        private async void End_Click(object sender, RoutedEventArgs e)
        {
            if (!await UiHelpers.ConfirmAsync(XamlRoot, "End the evacuation?",
                    "The banner goes away on every device and the zones the evacuation closed let people in again. " +
                    "Zones that were already on hold stay on hold.", "End evacuation")) return;
            _data.EndEvacuation();
        }
    }
}
