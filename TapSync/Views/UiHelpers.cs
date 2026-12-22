using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TapSync.Models;
using TapSync.Services;
using Windows.UI;

namespace TapSync.Views
{
    /// <summary>Colours, labels and dialogs shared by several pages.</summary>
    public static class UiHelpers
    {
        public static Color CategoryColor(string category) => category switch
        {
            "VIP" => Color.FromArgb(255, 255, 193, 7),
            "Staff" => Color.FromArgb(255, 76, 175, 80),
            "Press" => Color.FromArgb(255, 244, 67, 54),
            _ => Color.FromArgb(255, 33, 150, 243)
        };

        public static Brush CategoryBrush(string category) => new SolidColorBrush(CategoryColor(category));

        /// <summary>Soft translucent fill so badges read well on light, dark and picture backgrounds.</summary>
        public static Brush SoftBrush(Color color) => new SolidColorBrush(Color.FromArgb(56, color.R, color.G, color.B));

        public static Color StatusColor(string status) => status switch
        {
            "CheckedIn" or "Active" or "Verified" or "Encoded" or "AccountedFor" => Color.FromArgb(255, 16, 156, 16),
            "Departed" or "Replaced" => Color.FromArgb(255, 128, 128, 128),
            "Revoked" or "Verify failed" or "Missing" => Color.FromArgb(255, 220, 50, 40),
            _ => Color.FromArgb(255, 0, 120, 212)
        };

        public static string StatusText(string status) => status switch
        {
            "CheckedIn" => "Checked in",
            "AccountedFor" => "Accounted for",
            _ => status
        };

        public static string Initials(Attendee a) =>
            $"{a.FirstName.FirstOrDefault()}{a.LastName.FirstOrDefault()}".ToUpperInvariant();

        public static string FriendlyTime(DateTime? utcOrLocal, bool isUtc = true)
        {
            if (utcOrLocal == null) return "—";
            var local = isUtc ? utcOrLocal.Value.ToLocalTime() : utcOrLocal.Value;
            return local.Date == DateTime.Today ? $"Today {local:t}" : $"{local:d MMM}, {local:t}";
        }

        private static bool _dialogOpen;

        /// <summary>
        /// Shows a dialog unless one is already open. WinUI allows only one at a time and throws
        /// otherwise, which would close the app, for example on a quick double-tap of a button.
        /// A dialog that can't be shown counts as cancelled.
        /// </summary>
        public static async Task<ContentDialogResult> ShowDialogAsync(ContentDialog dialog)
        {
            if (_dialogOpen) return ContentDialogResult.None;
            _dialogOpen = true;
            try
            {
                return await dialog.ShowAsync();
            }
            catch (System.Runtime.InteropServices.COMException ex)
            {
                System.Diagnostics.Debug.WriteLine($"Couldn't show \"{dialog.Title}\": {ex.Message}");
                return ContentDialogResult.None;
            }
            finally
            {
                _dialogOpen = false;
            }
        }

        public static async Task<bool> ConfirmAsync(XamlRoot root, string title, string message, string confirmText)
        {
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap },
                PrimaryButtonText = confirmText,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Close,
                RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default
            };
            return await ShowDialogAsync(dialog) == ContentDialogResult.Primary;
        }

        /// <summary>Asks for a short line of text, e.g. a revocation reason. Returns null if cancelled.</summary>
        public static async Task<string?> PromptAsync(XamlRoot root, string title, string label, string confirmText, string initial = "")
        {
            var box = new TextBox { Header = label, Text = initial, PlaceholderText = label };
            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = title,
                Content = box,
                PrimaryButtonText = confirmText,
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default
            };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                if (string.IsNullOrWhiteSpace(box.Text))
                {
                    args.Cancel = true;
                    box.Focus(FocusState.Programmatic);
                }
            };
            return await ShowDialogAsync(dialog) == ContentDialogResult.Primary ? box.Text.Trim() : null;
        }

        /// <summary>
        /// Shows the add/edit attendee form. With an existing attendee the fields are filled in and
        /// saved back to it; otherwise a new Attendee is returned. Returns null if cancelled.
        /// </summary>
        public static async Task<Attendee?> EditAttendeeAsync(XamlRoot root, Attendee? existing)
        {
            var data = VenueData.GetInstance();

            var first = new TextBox { Header = "First name", Text = existing?.FirstName ?? "" };
            var last = new TextBox { Header = "Last name", Text = existing?.LastName ?? "" };
            var email = new TextBox { Header = "Email", Text = existing?.Email ?? "", InputScope = new Microsoft.UI.Xaml.Input.InputScope { Names = { new Microsoft.UI.Xaml.Input.InputScopeName(Microsoft.UI.Xaml.Input.InputScopeNameValue.EmailSmtpAddress) } } };
            var category = new ComboBox { Header = "Category", ItemsSource = VenueData.Categories, SelectedItem = existing?.Category ?? "General", HorizontalAlignment = HorizontalAlignment.Stretch };
            var status = new ComboBox
            {
                Header = "Status",
                ItemsSource = VenueData.CheckInStatuses.Select(StatusText).ToList(),
                SelectedIndex = Math.Max(0, Array.IndexOf(VenueData.CheckInStatuses, existing?.CheckInStatus ?? "Registered")),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var error = new TextBlock { Foreground = new SolidColorBrush(StatusColor("Revoked")), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };

            var names = new Grid { ColumnSpacing = 12 };
            names.ColumnDefinitions.Add(new ColumnDefinition());
            names.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(last, 1);
            names.Children.Add(first);
            names.Children.Add(last);

            var options = new Grid { ColumnSpacing = 12 };
            options.ColumnDefinitions.Add(new ColumnDefinition());
            options.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(status, 1);
            options.Children.Add(category);
            options.Children.Add(status);

            var form = new StackPanel { Spacing = 12, MinWidth = 380 };
            form.Children.Add(names);
            form.Children.Add(email);
            form.Children.Add(options);
            form.Children.Add(error);

            var dialog = new ContentDialog
            {
                XamlRoot = root,
                Title = existing == null ? "Add attendee" : "Edit attendee",
                Content = form,
                PrimaryButtonText = existing == null ? "Add" : "Save",
                CloseButtonText = "Cancel",
                DefaultButton = ContentDialogButton.Primary,
                RequestedTheme = (root.Content as FrameworkElement)?.ActualTheme ?? ElementTheme.Default
            };

            dialog.PrimaryButtonClick += (_, args) =>
            {
                string? problem =
                    string.IsNullOrWhiteSpace(first.Text) || string.IsNullOrWhiteSpace(last.Text) ? "Enter a first and last name." :
                    !email.Text.Contains('@') || email.Text.Trim().Contains(' ') ? "Enter a valid email address." :
                    data.EmailInUse(email.Text, existing?.Id) ? "Another attendee already uses this email." :
                    null;

                error.Text = problem ?? "";
                error.Visibility = problem == null ? Visibility.Collapsed : Visibility.Visible;
                args.Cancel = problem != null;
            };

            if (await ShowDialogAsync(dialog) != ContentDialogResult.Primary) return null;

            var target = existing ?? new Attendee();
            target.FirstName = first.Text.Trim();
            target.LastName = last.Text.Trim();
            target.Email = email.Text.Trim();
            target.Category = (string)category.SelectedItem;
            target.CheckInStatus = VenueData.CheckInStatuses[status.SelectedIndex];
            if (target.CheckInStatus == "Registered") target.CheckInTime = null;
            return target;
        }
    }
}
