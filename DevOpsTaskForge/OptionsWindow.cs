using AdoMyTasks.Theming;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AdoMyTasks;

public enum OptionsResult { Cancelled, Saved, SavedNeedsRestart, ChangeConnection, CheckForUpdates }

/// <summary>Options: the working hours used to work out time spent, plus a way to the connection settings.</summary>
public static class OptionsWindow
{
    public static OptionsResult Show(Window owner, string connectionStatus, Brush connectionDot)
    {
        var muted = Wi.Frozen("#667085");
        var current = WorkHours.Current;
        var result = OptionsResult.Cancelled;

        TextBox TimeBox(TimeSpan value) => new()
        {
            Text = WorkHours.Time(value), Width = 70, Padding = new Thickness(6, 5, 6, 5), MaxLength = 5,
            BorderBrush = Wi.Frozen("#C9CED6"), VerticalAlignment = VerticalAlignment.Center,
        };
        var startBox = TimeBox(current.Start);
        var endBox = TimeBox(current.End);

        var times = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        times.Children.Add(new TextBlock { Text = "From", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        times.Children.Add(startBox);
        times.Children.Add(new TextBlock { Text = "to", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 8, 0) });
        times.Children.Add(endBox);

        var lunchBox = TimeBox(current.LunchStart);
        var lunchMinutesBox = new TextBox
        {
            Text = current.LunchMinutes.ToString(), Width = 52, Padding = new Thickness(6, 5, 6, 5), MaxLength = 3,
            BorderBrush = Wi.Frozen("#C9CED6"), VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Length of the lunch break in minutes. 0 means no break.",
        };
        var lunch = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0) };
        lunch.Children.Add(new TextBlock { Text = "Lunch break", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
        lunch.Children.Add(lunchMinutesBox);
        lunch.Children.Add(new TextBlock { Text = "minutes, starting at", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) });
        lunch.Children.Add(lunchBox);

        var days = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
        var dayBoxes = WorkHours.WeekOrder.ToDictionary(d => d, d => new CheckBox
        {
            Content = d.ToString()[..3], IsChecked = current.Days.Contains(d), Margin = new Thickness(0, 0, 14, 0), MinWidth = 0,
        });
        foreach (var box in dayBoxes.Values) days.Children.Add(box);

        var summary = new TextBlock { Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 0) };

        var save = new Button
        {
            Content = "Save", IsDefault = true, MinWidth = 84, Style = (Style)Application.Current.FindResource("PrimaryBtn"),
        };
        var cancel = new Button
        {
            Content = "Cancel", IsCancel = true, MinWidth = 84, Style = (Style)Application.Current.FindResource("Btn"),
        };

        WorkHours? Read()
        {
            if (!WorkHours.TryParseTime(startBox.Text, out var start) || !WorkHours.TryParseTime(endBox.Text, out var end))
                return null;
            if (!int.TryParse(lunchMinutesBox.Text.Trim(), out var minutes) || minutes < 0) return null;
            var lunchStart = current.LunchStart;
            if (minutes > 0 && !WorkHours.TryParseTime(lunchBox.Text, out lunchStart)) return null;
            return new WorkHours(start, end, dayBoxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).ToHashSet())
            {
                LunchStart = lunchStart, LunchMinutes = minutes,
            };
        }

        void Update()
        {
            var hours = Read();
            save.IsEnabled = hours is { IsValid: true };
            summary.Foreground = save.IsEnabled ? muted : Wi.Frozen("#C62828");
            summary.Text = hours switch
            {
                null => "Enter times as hours and minutes, for example 08:30, and the lunch break as whole minutes.",
                { Days.Count: 0 } => "Tick at least one working day.",
                { HoursValid: false } => "The end time has to be later than the start time.",
                { LunchValid: false } => "The lunch break has to fall inside the working day.",
                _ => $"{hours.Label}: {hours.HoursPerDay:0.##} h a day, {hours.HoursPerDay * hours.Days.Count:0.##} h a week. " +
                     "Only this time counts in Hours since started, Time tracking and Set hours. Holidays are not taken off.",
            };
        }

        startBox.TextChanged += (_, _) => Update();
        endBox.TextChanged += (_, _) => Update();
        lunchBox.TextChanged += (_, _) => Update();
        lunchMinutesBox.TextChanged += (_, _) => Update();
        foreach (var box in dayBoxes.Values) box.Click += (_, _) => Update();

        var darkBox = new CheckBox
        {
            Content = "Dark mode", IsChecked = AppOptions.Current.Dark, Margin = new Thickness(0, 8, 0, 0),
            ToolTip = "The app restarts to switch between light and dark.",
        };

        var connection = new Button
        {
            Content = "Change connection…", Style = (Style)Application.Current.FindResource("Btn"), Margin = new Thickness(0),
            ToolTip = "Organisation, Azure DevOps token and Claude API key",
        };
        var connectionRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(connection, Dock.Right);
        connectionRow.Children.Add(connection);
        var dot = new System.Windows.Shapes.Ellipse
        {
            Width = 8, Height = 8, Fill = connectionDot, Margin = new Thickness(0, 1, 8, 0), VerticalAlignment = VerticalAlignment.Center,
        };
        DockPanel.SetDock(dot, Dock.Left);
        connectionRow.Children.Add(dot);
        connectionRow.Children.Add(new TextBlock
        {
            Text = connectionStatus, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 0, 10, 0),
        });

        var checkUpdates = new Button
        {
            Content = "Check for updates", Style = (Style)Application.Current.FindResource("Btn"), Margin = new Thickness(0),
            ToolTip = "Looks for a newer release on GitHub. The app also checks each time it starts.",
        };
        var versionRow = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(checkUpdates, Dock.Right);
        versionRow.Children.Add(checkUpdates);
        versionRow.Children.Add(new TextBlock { Text = $"Version {Updater.Current}", VerticalAlignment = VerticalAlignment.Center });

        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0),
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);

        var root = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(new TextBlock { Text = "Working hours", FontSize = 15, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock
        {
            Text = "Used to work out how much working time a task spent in Active.", Foreground = muted,
            TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0),
        });
        root.Children.Add(times);
        root.Children.Add(lunch);
        root.Children.Add(days);
        root.Children.Add(summary);
        root.Children.Add(new Border { Height = 1, Background = Wi.Frozen("#E1E4E8"), Margin = new Thickness(0, 18, 0, 16) });
        // Meetings: a published calendar link. The saved link is never shown again, only replaced or removed.
        var removeLink = false;
        var linkBox = new TextBox
        {
            Padding = new Thickness(6, 5, 6, 5), BorderBrush = Wi.Frozen("#C9CED6"), Margin = new Thickness(0, 8, 0, 0),
            ToolTip = "In Outlook on the web: Settings → Calendar → Shared calendars → Publish a calendar, then copy the ICS link. " +
                      "\"Can view when I'm busy\" is enough.",
        };
        var linkStatus = new TextBlock { Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var removeLinkBtn = new Button
        {
            Content = "Remove link", Style = (Style)Application.Current.FindResource("Btn"), Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(10, 4, 10, 4), HorizontalAlignment = HorizontalAlignment.Left,
            Visibility = MeetingCalendar.IsConfigured ? Visibility.Visible : Visibility.Collapsed,
        };
        void ShowLinkStatus() => linkStatus.Text = removeLink
            ? "The link will be removed when you save. Meetings will no longer be taken off."
            : MeetingCalendar.IsConfigured
                ? "A calendar link is saved. " + MeetingCalendar.Status + " Paste a new link above to replace it."
                : "Paste the ICS link of your published calendar to take meetings off the working time. " +
                  "Meetings that show as busy or tentative count, accepted or not; all-day, free and cancelled ones do not.";
        ShowLinkStatus();
        removeLinkBtn.Click += (_, _) =>
        {
            removeLink = true;
            linkBox.Text = "";
            removeLinkBtn.Visibility = Visibility.Collapsed;
            ShowLinkStatus();
        };
        linkBox.TextChanged += (_, _) =>
        {
            if (linkBox.Text.Trim().Length == 0) return;
            removeLink = false;
            linkStatus.Foreground = muted;
            linkStatus.Text = "The link is checked when you save.";
        };

        root.Children.Add(new TextBlock { Text = "Meetings", FontSize = 15, FontWeight = FontWeights.SemiBold });
        root.Children.Add(new TextBlock
        {
            Text = "Calendar link (ICS)", Foreground = muted, Margin = new Thickness(0, 8, 0, 0),
        });
        root.Children.Add(linkBox);
        root.Children.Add(linkStatus);
        root.Children.Add(removeLinkBtn);
        root.Children.Add(new Border { Height = 1, Background = Wi.Frozen("#E1E4E8"), Margin = new Thickness(0, 18, 0, 16) });
        root.Children.Add(new TextBlock { Text = "Appearance", FontSize = 15, FontWeight = FontWeights.SemiBold });
        root.Children.Add(darkBox);
        root.Children.Add(new Border { Height = 1, Background = Wi.Frozen("#E1E4E8"), Margin = new Thickness(0, 18, 0, 16) });
        root.Children.Add(new TextBlock { Text = "Connection", FontSize = 15, FontWeight = FontWeights.SemiBold });
        root.Children.Add(connectionRow);
        root.Children.Add(versionRow);
        root.Children.Add(buttons);

        var window = new Window
        {
            Style = (Style)Application.Current.FindResource("AppWindow"),
            Title = "Options", Owner = owner, Content = root, Width = 560, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Wi.Frozen("#FFFFFF"), Foreground = Wi.Frozen("#1F2328"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, UseLayoutRounding = true,
        };
        save.Click += async (_, _) =>
        {
            if (Read() is not { IsValid: true } hours) return;

            // A new calendar link is tried before anything is saved, so a bad one never replaces a good one.
            var newLink = linkBox.Text.Trim();
            if (newLink.Length > 0)
            {
                save.IsEnabled = false;
                linkStatus.Foreground = muted;
                linkStatus.Text = "Checking the calendar link…";
                using var checking = Busy.On(save, "Checking…");
                try
                {
                    if (!MeetingCalendar.TryNormaliseUrl(newLink, out var uri))
                        throw new InvalidOperationException("That is not a calendar link. It should start with https:// and usually ends in .ics.");
                    await MeetingCalendar.DownloadAsync(uri.AbsoluteUri);
                    CredentialStore.SaveCalendarUrl(uri.AbsoluteUri);
                }
                catch (Exception ex)
                {
                    linkStatus.Foreground = Wi.Frozen("#C62828");
                    linkStatus.Text = ex.Message;
                    save.IsEnabled = true;
                    return;
                }
            }
            else if (removeLink)
            {
                CredentialStore.DeleteCalendarUrl();
            }
            await MeetingCalendar.EnsureLoadedAsync(force: true);

            var dark = darkBox.IsChecked == true;
            var themeChanged = dark != Theme.IsDark;
            try
            {
                AppOptions.Current.Save(hours, dark);
            }
            catch (Exception ex)
            {
                MessageBox.Show(window, "The options are in use now but could not be saved for next time: " + ex.Message,
                    "Options", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
            result = themeChanged ? OptionsResult.SavedNeedsRestart : OptionsResult.Saved;
            window.DialogResult = true;
        };
        connection.Click += (_, _) =>
        {
            result = OptionsResult.ChangeConnection;
            window.DialogResult = false;
        };
        checkUpdates.Click += (_, _) =>
        {
            result = OptionsResult.CheckForUpdates;
            window.DialogResult = false;
        };
        Update();
        window.ShowDialog();
        return result;
    }
}
