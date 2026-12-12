using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AdoMyTasks;

/// <summary>
/// Asked once, the first time the app is used: the published calendar link, with how to get it.
/// The same setting stays available under Options → Meetings.
/// </summary>
public static class CalendarPromptWindow
{
    private const string OutlookSettings = "https://outlook.office.com/calendar/options/calendar/SharedCalendars";

    /// <summary>True when a link was saved.</summary>
    public static bool Show(Window owner)
    {
        var muted = Wi.Frozen("#667085");
        var saved = false;

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock { Text = "Take meetings off your worked hours?", FontSize = 17, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock
        {
            Text = "The app works out how long you worked on each task. Give it a link to your calendar and time spent in " +
                   "meetings (including Teams meetings) is not counted. This is optional, and you can set it later under Options.",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 12),
        });

        var steps = new[]
        {
            "Open Outlook on the web and go to Settings → Calendar → Shared calendars.",
            "Under \"Publish a calendar\", pick your calendar and \"Can view when I'm busy\", then click Publish.",
            "Copy the ICS link (not the HTML one).",
            "Paste it below and click Save link.",
        };
        for (var i = 0; i < steps.Length; i++)
        {
            var step = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
            var number = new TextBlock { Text = $"{i + 1}.", Width = 22, FontWeight = FontWeights.SemiBold };
            DockPanel.SetDock(number, Dock.Left);
            step.Children.Add(number);
            step.Children.Add(new TextBlock { Text = steps[i], TextWrapping = TextWrapping.Wrap });
            root.Children.Add(step);
        }

        var open = new Button
        {
            Content = "Open Outlook's calendar sharing settings", Style = (Style)Application.Current.FindResource("Btn"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(22, 4, 0, 0), Padding = new Thickness(10, 4, 10, 4),
            ToolTip = OutlookSettings,
        };
        open.Click += (_, _) =>
        {
            try
            {
                Process.Start(new ProcessStartInfo(OutlookSettings) { UseShellExecute = true });
            }
            catch (Exception)
            {
                // no browser: the steps above still say where to go
            }
        };
        root.Children.Add(open);

        root.Children.Add(new TextBlock { Text = "Calendar link (ICS)", Foreground = muted, Margin = new Thickness(0, 16, 0, 0) });
        var linkBox = new TextBox
        {
            Padding = new Thickness(6, 5, 6, 5), BorderBrush = Wi.Frozen("#C9CED6"), Margin = new Thickness(0, 6, 0, 0),
        };
        root.Children.Add(linkBox);
        var status = new TextBlock
        {
            Text = "Only meeting start and end times are used. The link is kept in Windows Credential Manager; " +
                   "anyone holding it can see your calendar, so don't share it.",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0),
        };
        root.Children.Add(status);

        var save = new Button
        {
            Content = "Save link", IsDefault = true, MinWidth = 96, IsEnabled = false,
            Style = (Style)Application.Current.FindResource("PrimaryBtn"),
        };
        var skip = new Button
        {
            Content = "Skip", IsCancel = true, MinWidth = 84, Style = (Style)Application.Current.FindResource("Btn"),
            ToolTip = "You will not be asked again. The link can be added under Options → Meetings.",
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0),
        };
        buttons.Children.Add(skip);
        buttons.Children.Add(save);
        root.Children.Add(buttons);

        var window = new Window
        {
            Style = (Style)Application.Current.FindResource("AppWindow"),
            Title = "Meetings", Owner = owner, Content = root, Width = 560, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Wi.Frozen("#FFFFFF"), Foreground = Wi.Frozen("#1F2328"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13,
            UseLayoutRounding = true,
        };

        linkBox.TextChanged += (_, _) => save.IsEnabled = linkBox.Text.Trim().Length > 0;
        save.Click += async (_, _) =>
        {
            save.IsEnabled = false;
            status.Foreground = muted;
            status.Text = "Checking the calendar link…";
            using var checking = Busy.On(save, "Checking…");
            try
            {
                if (!MeetingCalendar.TryNormaliseUrl(linkBox.Text, out var uri))
                    throw new InvalidOperationException("That is not a calendar link. It should start with https:// and usually ends in .ics.");
                await MeetingCalendar.DownloadAsync(uri.AbsoluteUri);
                CredentialStore.SaveCalendarUrl(uri.AbsoluteUri);
                await MeetingCalendar.EnsureLoadedAsync(force: true);
                saved = true;
                window.DialogResult = true;
            }
            catch (Exception ex)
            {
                status.Foreground = Wi.Frozen("#C62828");
                status.Text = ex.Message;
                save.IsEnabled = true;
            }
        };

        window.ShowDialog();
        return saved;
    }
}
