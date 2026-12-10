using AdoMyTasks.Theming;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AdoMyTasks;

public enum OptionsResult { Cancelled, Saved, SavedNeedsRestart, ChangeConnection }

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
            return new WorkHours(start, end, dayBoxes.Where(b => b.Value.IsChecked == true).Select(b => b.Key).ToHashSet());
        }

        void Update()
        {
            var hours = Read();
            save.IsEnabled = hours is { IsValid: true };
            summary.Foreground = save.IsEnabled ? muted : Wi.Frozen("#C62828");
            summary.Text = hours switch
            {
                null => "Enter times as hours and minutes, for example 08:30.",
                { Days.Count: 0 } => "Tick at least one working day.",
                { IsValid: false } => "The end time has to be later than the start time.",
                _ => $"{hours.Label}: {hours.HoursPerDay:0.##} h a day, {hours.HoursPerDay * hours.Days.Count:0.##} h a week. " +
                     "Only this time counts in Hours since started, Time tracking and Set hours. Breaks and holidays are not taken off.",
            };
        }

        startBox.TextChanged += (_, _) => Update();
        endBox.TextChanged += (_, _) => Update();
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
        root.Children.Add(days);
        root.Children.Add(summary);
        root.Children.Add(new Border { Height = 1, Background = Wi.Frozen("#E1E4E8"), Margin = new Thickness(0, 18, 0, 16) });
        root.Children.Add(new TextBlock { Text = "Appearance", FontSize = 15, FontWeight = FontWeights.SemiBold });
        root.Children.Add(darkBox);
        root.Children.Add(new Border { Height = 1, Background = Wi.Frozen("#E1E4E8"), Margin = new Thickness(0, 18, 0, 16) });
        root.Children.Add(new TextBlock { Text = "Connection", FontSize = 15, FontWeight = FontWeights.SemiBold });
        root.Children.Add(connectionRow);
        root.Children.Add(buttons);

        var window = new Window
        {
            Title = "Options", Owner = owner, Content = root, Width = 560, SizeToContent = SizeToContent.Height,
            ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false, WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Background = Wi.Frozen("#FFFFFF"), Foreground = Wi.Frozen("#1F2328"), FontFamily = new FontFamily("Segoe UI"), FontSize = 13, UseLayoutRounding = true,
        };
        save.Click += (_, _) =>
        {
            if (Read() is not { IsValid: true } hours) return;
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
        Update();
        window.ShowDialog();
        return result;
    }
}
