using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace TapSync.Views
{
    /// <summary>
    /// A full-screen heatmap for a big screen in the control room: just the plan, the alerts and
    /// the headline numbers, in large type. It opens on a second screen when there is one.
    /// Esc or the close button in the corner closes it.
    /// </summary>
    public sealed class WallDisplayWindow : Window
    {
        private static WallDisplayWindow? _current;

        public static bool IsOpen => _current != null;

        /// <summary>Opens the wall display, or brings it to the front if it's already open.</summary>
        public static void Open()
        {
            if (_current != null)
            {
                _current.Activate();
                return;
            }
            _current = new WallDisplayWindow();
            _current.Activate();
        }

        public static void CloseCurrent() => _current?.Close();

        private WallDisplayWindow()
        {
            Title = "TapSync wall display";
            AppWindow.SetIcon("AppIcon.ico");

            // Dark reads best from across a room, whatever the app's own theme is.
            var frame = new Frame
            {
                RequestedTheme = ElementTheme.Dark,
                Background = new SolidColorBrush(Color.FromArgb(255, 11, 17, 32)),
            };
            Content = frame;
            frame.Navigate(typeof(MapPage), MapPage.WallParameter);

            MoveToOtherScreen();
            AppWindow.SetPresenter(AppWindowPresenterKind.FullScreen);
            Closed += (_, _) => _current = null;
        }

        /// <summary>Put the window on a screen the main window isn't on, if there is one.</summary>
        private void MoveToOtherScreen()
        {
            try
            {
                var main = App.Shell?.AppWindow;
                if (main == null) return;

                var mainDisplay = DisplayArea.GetFromWindowId(main.Id, DisplayAreaFallback.Nearest);
                var other = DisplayArea.FindAll().FirstOrDefault(d => d.DisplayId.Value != mainDisplay.DisplayId.Value);
                var target = other ?? mainDisplay;
                AppWindow.MoveAndResize(target.WorkArea);
            }
            catch (System.Exception ex)
            {
                // Not worth failing over: it opens full screen where Windows puts it.
                System.Diagnostics.Debug.WriteLine($"Couldn't choose a screen for the wall display: {ex.Message}");
            }
        }
    }
}
