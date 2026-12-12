using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace AdoMyTasks;

/// <summary>A small turning ring shown while the app waits for something.</summary>
public sealed class Spinner : Grid
{
    private readonly RotateTransform _turn = new();
    private double _size;
    private Brush? _stroke;

    public Spinner() : this(16) { }

    public Spinner(double size, Brush? stroke = null)
    {
        _stroke = stroke;
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Center;
        Build(size);
        IsVisibleChanged += (_, _) => Animate();
    }

    /// <summary>Diameter in pixels (settable from XAML).</summary>
    public double Size { get => _size; set => Build(value); }

    private void Build(double size)
    {
        _size = size;
        Width = Height = size;
        var stroke = _stroke ?? Wi.Frozen("#0078D4");
        var thickness = Math.Max(2, size / 8);
        var radius = (size - thickness) / 2;
        var centre = size / 2;
        Children.Clear();
        Children.Add(new Ellipse { Stroke = stroke, StrokeThickness = thickness, Opacity = 0.25 });
        Children.Add(new Path
        {
            Width = size, Height = size, Stroke = stroke, StrokeThickness = thickness,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round,
            Data = new PathGeometry([new PathFigure(new Point(centre, thickness / 2),
                [new ArcSegment(new Point(size - thickness / 2, centre), new Size(radius, radius), 0, false, SweepDirection.Clockwise, true)],
                false)]),
            RenderTransformOrigin = new Point(0.5, 0.5), RenderTransform = _turn,
        });
    }

    private void Animate() => _turn.BeginAnimation(RotateTransform.AngleProperty, IsVisible
        ? new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever }
        : null);
}

/// <summary>Ready-made "busy" pieces: a spinner with a text beside it.</summary>
public static class Busy
{
    /// <summary>Spinner and muted text on one line, for a section that is still loading.</summary>
    public static StackPanel Inline(string text, double size = 13, Brush? colour = null, bool muted = true)
    {
        var label = new TextBlock { Text = text, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (muted) label.Foreground = Wi.Frozen("#667085");
        return new StackPanel { Orientation = Orientation.Horizontal, Children = { new Spinner(size, colour), label } };
    }

    /// <summary>A small card with a spinner, centred over the area that is loading.</summary>
    public static Border Pill(string text) => new()
    {
        Background = Wi.Frozen("#FFFFFF"), BorderBrush = Wi.Frozen("#C9CED6"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(8), Padding = new Thickness(16, 10, 18, 10),
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        Child = Inline(text, 16, muted: false),
    };

    /// <summary>Shows a spinner in a button until the returned object is disposed.</summary>
    public static IDisposable On(Button button, string text)
    {
        var content = button.Content;
        button.Content = Inline(text, 12, button.Foreground, muted: false);
        return new Restore(() => button.Content = content);
    }

    private sealed class Restore(Action undo) : IDisposable
    {
        public void Dispose() => undo();
    }
}
