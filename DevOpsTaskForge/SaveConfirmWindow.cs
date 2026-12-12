using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace AdoMyTasks;

/// <summary>Small modal shown before Save: lists every field that is about to be sent to Azure DevOps.</summary>
public static class SaveConfirmWindow
{
    public static bool Confirm(Window owner, IReadOnlyList<WorkItemRow> rows)
    {
        var muted = Wi.Frozen("#667085");
        var list = new StackPanel();
        var total = 0;
        foreach (var row in rows)
        {
            var changes = row.DescribeChanges();
            total += changes.Count;
            list.Children.Add(new TextBlock
            {
                Text = $"{row.Type} {row.Id} – {row.Title}", FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, list.Children.Count == 0 ? 0 : 12, 0, 3),
            });
            foreach (var change in changes)
                list.Children.Add(new TextBlock { Text = "•  " + change, Margin = new Thickness(6, 1, 0, 1), TextWrapping = TextWrapping.Wrap });
        }

        var save = new Button
        {
            Content = "Save", IsDefault = true, MinWidth = 84, Style = (Style)Application.Current.FindResource("PrimaryBtn"),
        };
        var cancel = new Button
        {
            Content = "Cancel", IsCancel = true, MinWidth = 84, Style = (Style)Application.Current.FindResource("Btn"),
        };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0),
        };
        buttons.Children.Add(cancel);
        buttons.Children.Add(save);
        DockPanel.SetDock(buttons, Dock.Bottom);

        var head = new TextBlock
        {
            Text = $"{total} change{(total == 1 ? "" : "s")} to {rows.Count} work item{(rows.Count == 1 ? "" : "s")} will be saved to Azure DevOps:",
            Foreground = muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        };
        DockPanel.SetDock(head, Dock.Top);

        var root = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };
        root.Children.Add(head);
        root.Children.Add(buttons);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });

        var window = new Window
        {
            Style = (Style)Application.Current.FindResource("AppWindow"),
            Title = "Save changes", Owner = owner, Content = root, Width = 480, MaxHeight = 520,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Wi.Frozen("#FFFFFF"), Foreground = Wi.Frozen("#1F2328"),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 13, UseLayoutRounding = true,
        };
        save.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true;
    }
}
