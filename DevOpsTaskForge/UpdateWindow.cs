using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AdoMyTasks;

/// <summary>The update question: what is new in the version on offer, and whether to install it now.</summary>
public static class UpdateWindow
{
    public static bool Confirm(Window owner, UpdateInfo update, Version current, bool unsavedChanges)
    {
        var muted = Wi.Frozen("#667085");
        var megabytes = update.Size / 1024.0 / 1024.0;

        var head = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };
        head.Children.Add(new TextBlock { Text = $"Version {update.Version} is available", FontSize = 17, FontWeight = FontWeights.SemiBold });
        head.Children.Add(new TextBlock { Text = $"You have {current}.", Foreground = muted, Margin = new Thickness(0, 3, 0, 0) });
        DockPanel.SetDock(head, Dock.Top);

        var notes = new StackPanel();
        var several = update.Notes.Count > 1;
        foreach (var release in update.Notes)
        {
            if (several)
                notes.Children.Add(new TextBlock
                {
                    Text = $"Version {release.Version}", FontSize = 14, FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, notes.Children.Count == 0 ? 0 : 16, 0, 2),
                });
            AddMarkdown(notes, release.Text, muted);
        }
        if (notes.Children.Count == 0)
            notes.Children.Add(new TextBlock { Text = "No changelog was published for this version.", Foreground = muted, TextWrapping = TextWrapping.Wrap });

        var notesBox = new Border
        {
            Background = Wi.Frozen("#F5F6F8"), CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 6, 12),
            Child = new ScrollViewer
            {
                Content = new Border { Child = notes, Padding = new Thickness(0, 0, 10, 0) },
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 340,
            },
        };

        var foot = new TextBlock
        {
            Text = $"Updating downloads {megabytes:0.#} MB from GitHub and restarts the app." +
                   (unsavedChanges ? " Your unsaved changes will be lost." : ""),
            Foreground = unsavedChanges ? Wi.Frozen("#C62828") : muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 14, 0, 0),
        };
        DockPanel.SetDock(foot, Dock.Bottom);

        var install = new Button { Content = "Update and restart", IsDefault = true, Style = (Style)Application.Current.FindResource("PrimaryBtn") };
        var later = new Button { Content = "Not now", IsCancel = true, MinWidth = 84, Style = (Style)Application.Current.FindResource("Btn") };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) };
        buttons.Children.Add(later);
        buttons.Children.Add(install);
        DockPanel.SetDock(buttons, Dock.Bottom);

        var root = new DockPanel { Margin = new Thickness(22, 16, 22, 18) };
        root.Children.Add(head);
        root.Children.Add(buttons);
        root.Children.Add(foot);
        root.Children.Add(notesBox);

        var window = new Window
        {
            Style = (Style)Application.Current.FindResource("AppWindow"),
            Title = "Update", Owner = owner, Content = root, Width = 560,
            SizeToContent = SizeToContent.Height, ResizeMode = ResizeMode.NoResize, ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Wi.Frozen("#FFFFFF"), Foreground = Wi.Frozen("#1F2328"),
            FontFamily = new FontFamily("Segoe UI"), FontSize = 13, UseLayoutRounding = true,
        };
        install.Click += (_, _) => window.DialogResult = true;
        return window.ShowDialog() == true;
    }

    /// <summary>The little Markdown the changelog uses: "###" headings, "-" bullets, **bold** and `code`.</summary>
    private static void AddMarkdown(StackPanel panel, string text, Brush muted)
    {
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith('#'))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = line.TrimStart('#', ' '), FontWeight = FontWeights.SemiBold, Foreground = muted,
                    Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 10, 0, 4),
                });
                continue;
            }

            var bullet = line.StartsWith("- ") || line.StartsWith("* ");
            var body = new TextBlock { TextWrapping = TextWrapping.Wrap };
            AddInlines(body, bullet ? line[2..] : line);
            if (!bullet)
            {
                body.Margin = new Thickness(0, 2, 0, 4);
                panel.Children.Add(body);
                continue;
            }
            var row = new DockPanel { Margin = new Thickness(2, 2, 0, 3) };
            var dot = new TextBlock { Text = "•", Width = 14, Foreground = muted };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);
            row.Children.Add(body);
            panel.Children.Add(row);
        }
    }

    private static void AddInlines(TextBlock block, string text)
    {
        // Split on ** and `; odd pieces are inside the markers.
        var bold = text.Split("**");
        for (var b = 0; b < bold.Length; b++)
        {
            var code = bold[b].Split('`');
            for (var c = 0; c < code.Length; c++)
            {
                if (code[c].Length == 0) continue;
                var run = new Run(code[c]);
                if (b % 2 == 1) run.FontWeight = FontWeights.SemiBold;
                if (c % 2 == 1) run.FontFamily = new FontFamily("Consolas");
                block.Inlines.Add(run);
            }
        }
    }
}
