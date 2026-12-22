using System;
using System.Linq;
using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using TapSync.Services;
using Windows.UI;

namespace TapSync.Views
{
    /// <summary>Settings > Alerts to phones.</summary>
    public sealed partial class AlertSettings : UserControl
    {
        private readonly AppSettingsService _settings = AppSettingsService.Instance;
        private readonly NotificationService _notify = NotificationService.Instance;

        public AlertSettings()
        {
            InitializeComponent();
            Loaded += (_, _) =>
            {
                _notify.Sent += Notify_Sent;
                var s = _settings.Current;
                EvacuationCheck.IsChecked = s.NotifyEvacuation;
                ZoneFullCheck.IsChecked = s.NotifyZoneFull;
                FillingFastCheck.IsChecked = s.NotifyFillingFast;
                GateQuietCheck.IsChecked = s.NotifyGateQuiet;
                SmtpHostBox.Text = s.Smtp.Host;
                SmtpPortBox.Value = s.Smtp.Port;
                SmtpSslCheck.IsChecked = s.Smtp.UseSsl;
                SmtpUserBox.Text = s.Smtp.UserName;
                SmtpFromBox.Text = s.Smtp.From;
                SmtpPasswordBox.PlaceholderText = s.Smtp.ProtectedPassword.Length > 0 ? "Saved. Type to change it." : "";
                Render();
            };
            Unloaded += (_, _) => _notify.Sent -= Notify_Sent;
        }

        private void Notify_Sent(object? sender, EventArgs e) => Render();

        private void Render()
        {
            SenderBar.IsOpen = !_notify.IsSender;
            var channels = _settings.Current.AlertChannels;
            NoChannelsText.Visibility = channels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            ChannelList.Children.Clear();
            foreach (var channel in channels) ChannelList.Children.Add(ChannelRow(channel));

            var smtp = _settings.Current.Smtp;
            SmtpSummary.Text = string.IsNullOrWhiteSpace(smtp.Host)
                ? "Not set up. Needed only for email channels."
                : $"{smtp.Host}:{smtp.Port}{(smtp.UserName.Length > 0 ? $" as {smtp.UserName}" : "")}";

            HistoryList.Children.Clear();
            foreach (var r in _notify.History.Take(8))
            {
                var name = channels.FirstOrDefault(c => c.Id == r.ChannelId)?.Name ?? "Removed channel";
                HistoryList.Children.Add(new TextBlock
                {
                    Text = $"{r.Time:T} · {name} · {r.Title} · " + (r.Ok ? "sent" : $"failed: {r.Error}"),
                    Style = (Style)Application.Current.Resources["CaptionSecondaryTextStyle"],
                    Foreground = r.Ok ? (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"] : new SolidColorBrush(Color.FromArgb(255, 220, 50, 40)),
                    TextWrapping = TextWrapping.Wrap
                });
            }
            HistoryCard.Visibility = _notify.History.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        private FrameworkElement ChannelRow(AlertChannel channel)
        {
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var enabled = new ToggleSwitch { IsOn = channel.Enabled, OnContent = "", OffContent = "", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
            AutomationProperties.SetName(enabled, $"Send to {channel.Name}");
            enabled.Toggled += (_, _) => _settings.UpdateQuietly(_ => channel.Enabled = enabled.IsOn);
            row.Children.Add(enabled);

            var last = _notify.History.FirstOrDefault(h => h.ChannelId == channel.Id);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = channel.Name, TextTrimming = TextTrimming.CharacterEllipsis });
            text.Children.Add(new TextBlock
            {
                Text = NotificationService.Describe(channel.Kind) +
                       (last == null ? "" : last.Ok ? $" · last sent {last.Time:t}" : $" · last try failed: {last.Error}"),
                Style = (Style)Application.Current.Resources["CaptionSecondaryTextStyle"],
                Foreground = last is { Ok: false } ? new SolidColorBrush(Color.FromArgb(255, 220, 50, 40)) : (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                TextWrapping = TextWrapping.Wrap
            });
            Grid.SetColumn(text, 1);
            row.Children.Add(text);

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            var test = new Button { Content = "Send test" };
            test.Click += async (_, _) =>
            {
                test.IsEnabled = false;
                test.Content = "Sending…";
                await _notify.SendTestAsync(channel);
                test.Content = "Send test";
                test.IsEnabled = true;
            };
            var remove = new Button { Content = new FontIcon { Glyph = "\uE74D", FontSize = 14 } };
            AutomationProperties.SetName(remove, $"Remove {channel.Name}");
            ToolTipService.SetToolTip(remove, "Remove");
            remove.Click += async (_, _) =>
            {
                if (!await UiHelpers.ConfirmAsync(XamlRoot, $"Remove {channel.Name}?", "Alerts will no longer be sent there.", "Remove")) return;
                _settings.UpdateQuietly(s => s.AlertChannels.Remove(channel));
                Render();
            };
            buttons.Children.Add(test);
            buttons.Children.Add(remove);
            Grid.SetColumn(buttons, 2);
            row.Children.Add(buttons);
            return row;
        }

        private async void AddChannel_Click(object sender, RoutedEventArgs e)
        {
            var kind = new ComboBox { Header = "Send to", HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var (label, value) in new[]
            {
                ("Microsoft Teams channel", AlertChannelKinds.Teams),
                ("Slack channel", AlertChannelKinds.Slack),
                ("Discord channel", AlertChannelKinds.Discord),
                ("Email", AlertChannelKinds.Email),
                ("Other webhook (JSON)", AlertChannelKinds.Webhook),
            })
            {
                kind.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            }
            kind.SelectedIndex = 0;

            var name = new TextBox { Header = "Name", PlaceholderText = "e.g. Duty managers" };
            var target = new TextBox { Header = "Webhook address", TextWrapping = TextWrapping.Wrap };
            var help = new TextBlock { TextWrapping = TextWrapping.Wrap, Style = (Style)Application.Current.Resources["CaptionSecondaryTextStyle"] };
            var error = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(Color.FromArgb(255, 220, 50, 40)), Visibility = Visibility.Collapsed };

            void Explain()
            {
                string k = (string)((ComboBoxItem)kind.SelectedItem).Tag;
                bool email = k == AlertChannelKinds.Email;
                target.Header = email ? "Email addresses" : "Webhook address";
                target.PlaceholderText = email ? "manager@example.com, security@example.com" : "https://…";
                help.Text = k switch
                {
                    AlertChannelKinds.Teams => "In Teams, open the channel's ⋯ menu > Workflows > \"Send webhook alerts to a channel\", finish the steps and copy the address it gives you.",
                    AlertChannelKinds.Slack => "In Slack, create an app with Incoming Webhooks turned on (api.slack.com/apps), add a webhook to the channel and copy its address.",
                    AlertChannelKinds.Discord => "In Discord, open the channel's settings > Integrations > Webhooks > New webhook, then Copy webhook URL.",
                    AlertChannelKinds.Email => "Sent through the email server set up below. Separate addresses with commas. Many phone carriers also turn email into text messages.",
                    _ => "TapSync posts JSON with source, event, level, title, message and time. Use this for paging services or your own tools.",
                };
                if (name.Text.Length == 0 || name.Tag as string == "auto")
                {
                    name.Text = email ? "Email" : ((ComboBoxItem)kind.SelectedItem).Content as string ?? "";
                    name.Tag = "auto";
                }
            }
            kind.SelectionChanged += (_, _) => Explain();
            name.TextChanged += (_, _) => { if (name.FocusState != FocusState.Unfocused) name.Tag = null; };
            Explain();

            var panel = new StackPanel { Spacing = 12, Width = 440 };
            panel.Children.Add(kind);
            panel.Children.Add(help);
            panel.Children.Add(target);
            panel.Children.Add(name);
            panel.Children.Add(error);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Add a place to send alerts", Content = panel,
                PrimaryButtonText = "Add", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary
            };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                string k = (string)((ComboBoxItem)kind.SelectedItem).Tag;
                string problem = Validate(k, target.Text.Trim());
                if (problem.Length > 0)
                {
                    error.Text = problem;
                    error.Visibility = Visibility.Visible;
                    args.Cancel = true;
                }
            };
            if (await UiHelpers.ShowDialogAsync(dialog) != ContentDialogResult.Primary) return;

            var channel = new AlertChannel
            {
                Kind = (string)((ComboBoxItem)kind.SelectedItem).Tag,
                Name = name.Text.Trim().Length > 0 ? name.Text.Trim() : NotificationService.Describe((string)((ComboBoxItem)kind.SelectedItem).Tag),
                ProtectedTarget = NotificationService.Protect(target.Text.Trim())
            };
            _settings.UpdateQuietly(s => s.AlertChannels.Add(channel));
            Render();
        }

        private static string Validate(string kind, string target)
        {
            if (target.Length == 0) return kind == AlertChannelKinds.Email ? "Enter at least one email address." : "Paste the webhook address.";
            if (kind == AlertChannelKinds.Email)
            {
                var bad = target.Split(new[] { ',', ';', ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                                .FirstOrDefault(a => !System.Net.Mail.MailAddress.TryCreate(a, out _));
                return bad == null ? "" : $"\"{bad}\" isn't an email address.";
            }
            if (!Uri.TryCreate(target, UriKind.Absolute, out var uri)) return "That isn't a web address.";
            // Webhook addresses are secrets; don't send them, or the alerts, over plain http except to this PC.
            if (uri.Scheme != Uri.UriSchemeHttps && !uri.IsLoopback) return "Use an https:// address.";
            return "";
        }

        private void What_Click(object sender, RoutedEventArgs e)
        {
            _settings.UpdateQuietly(s =>
            {
                s.NotifyEvacuation = EvacuationCheck.IsChecked == true;
                s.NotifyZoneFull = ZoneFullCheck.IsChecked == true;
                s.NotifyFillingFast = FillingFastCheck.IsChecked == true;
                s.NotifyGateQuiet = GateQuietCheck.IsChecked == true;
            });
        }

        private void SaveSmtp_Click(object sender, RoutedEventArgs e)
        {
            string password = SmtpPasswordBox.Password;
            _settings.UpdateQuietly(s =>
            {
                s.Smtp.Host = SmtpHostBox.Text.Trim();
                s.Smtp.Port = double.IsNaN(SmtpPortBox.Value) ? 587 : (int)SmtpPortBox.Value;
                s.Smtp.UseSsl = SmtpSslCheck.IsChecked == true;
                s.Smtp.UserName = SmtpUserBox.Text.Trim();
                s.Smtp.From = SmtpFromBox.Text.Trim();
                if (password.Length > 0) s.Smtp.ProtectedPassword = NotificationService.Protect(password);
            });
            SmtpPasswordBox.Password = "";
            SmtpPasswordBox.PlaceholderText = _settings.Current.Smtp.ProtectedPassword.Length > 0 ? "Saved. Type to change it." : "";
            SmtpSavedText.Text = $"Saved at {DateTime.Now:t}.";
            Render();
        }
    }
}
