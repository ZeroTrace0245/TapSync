using System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace TapSync.Views
{
    /// <summary>
    /// The first-run welcome tour. Raises <see cref="Closed"/> when the user finishes, skips,
    /// or jumps to a page; the argument is that page's navigation tag, or null.
    /// </summary>
    public sealed partial class OnboardingView : UserControl
    {
        private const int StepCount = 5;
        private int _step;

        public event EventHandler<string?>? Closed;

        public string WhatIsTapSync => GuideContent.WhatIsTapSync;

        public OnboardingView()
        {
            InitializeComponent();
            HowItWorksList.ItemsSource = GuideContent.HowItWorks;
            SetupList.ItemsSource = GuideContent.SetupSteps;
            EventDayList.ItemsSource = GuideContent.EventDaySteps;
        }

        /// <summary>Starts the tour from the first step.</summary>
        public void Start()
        {
            DemoSummaryText.Text = $"TapSync has loaded {GuideContent.DemoDataSummary()}. {GuideContent.DemoDataNote}";
            ShowStep(0, animate: false);
            NextButton.Focus(FocusState.Programmatic);
        }

        private void ShowStep(int step, bool animate = true)
        {
            _step = Math.Clamp(step, 0, StepCount - 1);

            var panels = new[] { Step0, Step1, Step2, Step3, Step4 };
            for (int i = 0; i < panels.Length; i++)
            {
                panels[i].Visibility = i == _step ? Visibility.Visible : Visibility.Collapsed;
            }

            bool last = _step == StepCount - 1;
            StepLabel.Text = $"Step {_step + 1} of {StepCount}";
            BackButton.Visibility = _step == 0 ? Visibility.Collapsed : Visibility.Visible;
            NextButton.Content = _step == 0 ? "Show me around" : last ? "Get started" : "Next";
            SkipButton.Visibility = last ? Visibility.Collapsed : Visibility.Visible;

            if (Pips.SelectedPageIndex != _step)
            {
                Pips.SelectedPageIndex = _step;
            }

            if (animate)
            {
                StepEnterStoryboard.Begin();
            }
        }

        private void NextButton_Click(object sender, RoutedEventArgs e)
        {
            if (_step == StepCount - 1)
            {
                Closed?.Invoke(this, "Dashboard");
            }
            else
            {
                ShowStep(_step + 1);
            }
        }

        private void BackButton_Click(object sender, RoutedEventArgs e) => ShowStep(_step - 1);

        private void SkipButton_Click(object sender, RoutedEventArgs e) => Closed?.Invoke(this, null);

        private void Pips_SelectedIndexChanged(PipsPager sender, PipsPagerSelectedIndexChangedEventArgs args)
        {
            if (sender.SelectedPageIndex != _step)
            {
                ShowStep(sender.SelectedPageIndex);
            }
        }

        private void UserControl_KeyDown(object sender, KeyRoutedEventArgs e)
        {
            switch (e.Key)
            {
                case VirtualKey.Escape:
                    Closed?.Invoke(this, null);
                    e.Handled = true;
                    break;
                case VirtualKey.Right:
                    if (_step < StepCount - 1) ShowStep(_step + 1);
                    e.Handled = true;
                    break;
                case VirtualKey.Left:
                    ShowStep(_step - 1);
                    e.Handled = true;
                    break;
            }
        }
    }
}
