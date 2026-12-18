using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TapSync.Models;
using TapSync.Services;
using Windows.UI;

namespace TapSync.Views
{
    public sealed class CredentialListRow
    {
        public CredentialListRow(Attendee a, Credential? latest)
        {
            Id = a.Id;
            Name = a.FullName;
            Initials = UiHelpers.Initials(a);
            var status = latest?.Status ?? "None";
            CredentialLabel = latest == null ? "No credential" : status == "Active" ? "Active card" : $"Card {status.ToLowerInvariant()}";
            StatusDot = new SolidColorBrush(latest == null ? Colors.Gray : UiHelpers.StatusColor(status));
        }

        public string Id { get; }
        public string Name { get; }
        public string Initials { get; }
        public string CredentialLabel { get; }
        public Brush StatusDot { get; }
    }

    public sealed class HistoryRow
    {
        public HistoryRow(CredentialEvent e)
        {
            Action = e.Action;
            Detail = $"{e.CredentialCode} · {e.Note}";
            Time = UiHelpers.FriendlyTime(e.Time, isUtc: false);
            Glyph = e.Action switch
            {
                "Encoded" => "",
                "Verified" => "",
                "Verify failed" => "",
                "Revoked" => "",
                "Replaced" => "",
                _ => ""
            };
            Fill = UiHelpers.SoftBrush(UiHelpers.StatusColor(e.Action));
        }

        public string Action { get; }
        public string Detail { get; }
        public string Time { get; }
        public string Glyph { get; }
        public Brush Fill { get; }
    }

    public sealed partial class NFCCredentialsPage : Page
    {
        private static readonly TimeSpan TapDelay = TimeSpan.FromSeconds(1.8);

        private readonly MockDataService _data = MockDataService.GetInstance();
        private string? _selectedId;
        private bool _busy;

        public NFCCredentialsPage()
        {
            InitializeComponent();
            Loaded += (_, _) => { _data.DataChanged += Data_Changed; RefreshList(); };
            Unloaded += (_, _) => { _data.DataChanged -= Data_Changed; PulseStoryboard.Stop(); };
        }

        private void Data_Changed(object? sender, EventArgs e)
        {
            RefreshList();
            RefreshDetails();
        }

        private void RefreshList()
        {
            var query = SearchBox.Text.Trim();
            var rows = _data.GetAttendees(_data.GetCurrentEvent().Id)
                .Where(a => query.Length == 0 || a.FullName.Contains(query, StringComparison.OrdinalIgnoreCase))
                .OrderBy(a => a.LastName)
                .Select(a => new CredentialListRow(a, _data.GetLatestCredential(a.Id)))
                .ToList();

            AttendeeList.ItemsSource = rows;
            AttendeeList.SelectedItem = rows.FirstOrDefault(r => r.Id == _selectedId);
        }

        private void SearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args) => RefreshList();

        private void AttendeeList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (AttendeeList.SelectedItem is CredentialListRow row && row.Id != _selectedId)
            {
                _selectedId = row.Id;
                SetReaderState(ReaderState.Idle, "Reader ready", "Choose an action, then tap the card on the reader.");
                RefreshDetails();
            }
        }

        private void RefreshDetails()
        {
            var attendee = _selectedId == null ? null : _data.GetAttendee(_selectedId);
            NoSelectionPanel.Visibility = attendee == null ? Visibility.Visible : Visibility.Collapsed;
            DetailsPanel.Visibility = attendee == null ? Visibility.Collapsed : Visibility.Visible;
            if (attendee == null) return;

            ProfilePicture.Initials = UiHelpers.Initials(attendee);
            ProfileName.Text = attendee.FullName;
            ProfileEmail.Text = attendee.Email;
            ProfileCategory.Text = attendee.Category;
            ProfileCategoryBadge.Background = UiHelpers.SoftBrush(UiHelpers.CategoryColor(attendee.Category));

            var latest = _data.GetLatestCredential(attendee.Id);
            var active = _data.GetActiveCredential(attendee.Id);
            CredentialCodeText.Text = latest?.CredentialCode ?? "None";
            CredentialStatusText.Text = latest?.Status ?? "No card issued";
            CredentialStatusBadge.Background = UiHelpers.SoftBrush(latest == null ? Colors.Gray : UiHelpers.StatusColor(latest.Status));
            CredentialIssuedText.Text = latest == null ? "" :
                latest.Status == "Active"
                    ? $"Issued {UiHelpers.FriendlyTime(latest.IssuedAt)}"
                    : $"{latest.Status} {UiHelpers.FriendlyTime(latest.RevokedAt)}" +
                      (string.IsNullOrEmpty(latest.RevocationReason) ? "" : $" · {latest.RevocationReason}");

            EncodeButton.IsEnabled = !_busy && active == null;
            VerifyButton.IsEnabled = !_busy && latest != null;
            ReplaceButton.IsEnabled = !_busy;
            RevokeButton.IsEnabled = !_busy && active != null;

            HistoryList.ItemsSource = _data.GetCredentialHistory(attendee.Id).Select(e => new HistoryRow(e)).ToList();
        }

        // -------------------------------------------------------------- Actions

        private async void EncodeButton_Click(object sender, RoutedEventArgs e)
        {
            await RunReaderActionAsync("Tap a blank card on the reader…", () =>
            {
                var credential = _data.EncodeCredential(_selectedId!);
                SetReaderState(ReaderState.Success, "Card encoded", $"New credential {credential.CredentialCode} is active.");
            });
        }

        private async void VerifyButton_Click(object sender, RoutedEventArgs e)
        {
            var latest = _data.GetLatestCredential(_selectedId!);
            if (latest == null) return;

            await RunReaderActionAsync("Tap the card to verify it…", () =>
            {
                var (valid, _, message) = _data.VerifyCredential(latest.CredentialCode);
                SetReaderState(valid ? ReaderState.Success : ReaderState.Error, valid ? "Valid card" : "Card not valid", message);
            });
        }

        private async void ReplaceButton_Click(object sender, RoutedEventArgs e)
        {
            var reason = await UiHelpers.PromptAsync(XamlRoot, "Replace card",
                "Reason (e.g. lost, damaged, upgrade)", "Continue", "Damaged");
            if (reason == null) return;

            await RunReaderActionAsync("Tap the new blank card on the reader…", () =>
            {
                var credential = _data.ReplaceCredential(_selectedId!, reason);
                SetReaderState(ReaderState.Success, "Card replaced",
                    $"Old card disabled. New credential {credential.CredentialCode} is active.");
            });
        }

        private async void RevokeButton_Click(object sender, RoutedEventArgs e)
        {
            var attendee = _data.GetAttendee(_selectedId!);
            if (attendee == null) return;

            var reason = await UiHelpers.PromptAsync(XamlRoot, $"Revoke {attendee.FullName}'s card",
                "Reason (e.g. lost, stolen, removed from event)", "Continue", "Lost");
            if (reason == null) return;

            bool confirmed = await UiHelpers.ConfirmAsync(XamlRoot, "Revoke this card?",
                "The card will stop opening gates immediately. Revoking can't be undone; issue a replacement if they need access again.",
                "Revoke");
            if (!confirmed) return;

            try
            {
                _data.RevokeCredential(attendee.Id, reason);
                SetReaderState(ReaderState.Error, "Card revoked", $"Reason: {reason}. This card will be refused at every gate.");
            }
            catch (InvalidOperationException ex)
            {
                SetReaderState(ReaderState.Error, "Couldn't revoke", ex.Message);
            }
        }

        /// <summary>Shows the pulsing "tap card" state, waits for the (simulated) tap, then runs the action.</summary>
        private async Task RunReaderActionAsync(string prompt, Action action)
        {
            if (_selectedId == null || _busy) return;

            _busy = true;
            RefreshDetails();
            SetReaderState(ReaderState.Waiting, "Waiting for card", prompt);

            await Task.Delay(TapDelay);

            try
            {
                action();
            }
            catch (InvalidOperationException ex)
            {
                SetReaderState(ReaderState.Error, "Couldn't complete", ex.Message);
            }
            finally
            {
                _busy = false;
                RefreshDetails();
            }
        }

        private enum ReaderState { Idle, Waiting, Success, Error }

        private void SetReaderState(ReaderState state, string title, string message)
        {
            ReaderTitle.Text = title;
            ReaderMessage.Text = message;

            if (state == ReaderState.Waiting) PulseStoryboard.Begin();
            else PulseStoryboard.Stop();

            ReaderIcon.Glyph = state switch
            {
                ReaderState.Success => "",
                ReaderState.Error => "",
                _ => ""
            };

            ReaderCircle.Background = state switch
            {
                ReaderState.Success => new SolidColorBrush(UiHelpers.StatusColor("Active")),
                ReaderState.Error => new SolidColorBrush(UiHelpers.StatusColor("Revoked")),
                _ => (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"]
            };
        }
    }
}
