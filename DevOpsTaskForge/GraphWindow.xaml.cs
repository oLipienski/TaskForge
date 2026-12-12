using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Path = System.Windows.Shapes.Path;

namespace AdoMyTasks;

/// <summary>Draws work items as boxes and the links between them as arrows.</summary>
public partial class GraphWindow : Window
{
    private static readonly Brush DependencyBrush = Wi.Frozen("#D9480F");
    private static readonly Brush HierarchyBrush = Wi.Frozen("#8C96A3");
    private static readonly Brush OtherBrush = Wi.Frozen("#7C6FDE");
    private static readonly Brush Muted = Wi.Frozen("#667085");
    private static readonly Brush Accent = Wi.Frozen("#0078D4");
    private static readonly Brush SeedFill = Wi.Frozen("#EEF6FF");
    private static readonly Brush NodeBorder = Wi.Frozen("#C9CED6");

    private readonly AdoClient _client;
    private readonly IReadOnlyCollection<int> _seeds;
    private readonly int _hops;
    private readonly bool _seedsAreMine;
    /// <summary>True when the graph is of a hand-picked set: every one is drawn, linked or not.</summary>
    private readonly bool _onlySeeds;
    private readonly List<(GEdge Edge, Path Line, Polygon? Arrow, double Thickness)> _drawn = [];
    private GraphData? _data;
    private Size _size;
    private double _zoom = 1;
    private Point? _panStart;
    private Point _panOrigin;

    public GraphWindow(AdoClient client, IReadOnlyCollection<int> seeds, int hops, string caption, bool seedsAreMine,
        bool onlySeeds = false)
    {
        InitializeComponent();
        _client = client;
        _seeds = seeds;
        _hops = hops;
        _seedsAreMine = seedsAreMine;
        _onlySeeds = onlySeeds;
        CaptionText.Text = caption;
        Title = "Dependency graph – " + caption;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        StatusText.Text = "Loading links…";
        GraphCanvas.Children.Clear();
        EmptyText.Visibility = Visibility.Collapsed;
        BusyOverlay.Child = Busy.Pill("Loading links…");
        BusyOverlay.Visibility = Visibility.Visible;
        try
        {
            _data = await GraphData.LoadAsync(_client, _seeds, _hops);
        }
        catch (Exception ex)
        {
            _data = null;
            StatusText.Text = "";
            ShowEmpty("Could not load the links: " + ex.Message);
            return;
        }
        finally
        {
            BusyOverlay.Child = null;
            BusyOverlay.Visibility = Visibility.Collapsed;
        }
        Redraw();
        _ = Dispatcher.BeginInvoke(new Action(Fit), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void ShowEmpty(string message)
    {
        EmptyText.Text = message;
        EmptyText.Visibility = Visibility.Visible;
    }

    // ---------- drawing ----------

    private void Redraw()
    {
        if (_data is null) return;
        GraphCanvas.Children.Clear();
        _drawn.Clear();
        EmptyText.Visibility = Visibility.Collapsed;

        var edges = _data.Edges.Where(e => e.Kind switch
        {
            EdgeKind.Dependency => ShowDependency.IsChecked == true,
            EdgeKind.Hierarchy => ShowHierarchy.IsChecked == true,
            _ => ShowOther.IsChecked == true,
        }).ToList();

        // Only items that take part in a visible link are drawn (plus the item the graph is about).
        var shown = edges.SelectMany(e => new[] { e.From, e.To }).ToHashSet();
        if (_seeds.Count == 1 || _onlySeeds) shown.UnionWith(_seeds.Where(_data.Nodes.ContainsKey));
        var nodes = _data.Nodes.Values.Where(n => shown.Contains(n.Id)).ToList();

        _size = GraphLayout.Arrange(nodes, edges);
        GraphCanvas.Width = _size.Width;
        GraphCanvas.Height = _size.Height;

        foreach (var edge in edges) DrawEdge(edge, _data.Nodes[edge.From], _data.Nodes[edge.To]);
        foreach (var node in nodes) DrawNode(node);

        var unlinked = _data.Nodes.Values.Count(n => n.IsSeed && !shown.Contains(n.Id));
        var status = $"{nodes.Count} work item{(nodes.Count == 1 ? "" : "s")}, {edges.Count} link{(edges.Count == 1 ? "" : "s")}";
        if (_seedsAreMine) status += " · blue outline = assigned to you";
        if (unlinked > 0) status += $" · {unlinked} without links not shown";
        if (_data.Truncated) status += " · too many linked items, some were left out";
        if (_onlySeeds && edges.Count == 0) status += " · the selected items are not linked to each other";
        StatusText.Text = status + " · click a box for details, drag to pan, Ctrl+wheel to zoom";

        if (nodes.Count == 0)
            ShowEmpty(_data.Edges.Count == 0
                ? "None of these work items are linked to other work items."
                : "No links of the selected kinds. Tick another link type above.");
    }

    private void DrawEdge(GEdge edge, GNode from, GNode to)
    {
        const double w = GraphLayout.NodeWidth, h = GraphLayout.NodeHeight;
        var directed = edge.Kind != EdgeKind.Other;
        var dir = to.X >= from.X ? 1 : -1;
        var start = new Point(dir > 0 ? from.X + w : from.X, from.Y + h / 2);
        var tip = new Point(dir > 0 ? to.X : to.X + w, to.Y + h / 2);
        if (Math.Abs(to.X - from.X) < 1) // same column: loop out to the right and back
        {
            start = new Point(from.X + w, from.Y + h / 2);
            tip = new Point(to.X + w, to.Y + h / 2);
        }
        var sameColumn = Math.Abs(to.X - from.X) < 1;
        var end = directed ? new Point(tip.X - (sameColumn ? -8 : dir * 8), tip.Y) : tip;
        var bend = Math.Max(40, Math.Abs(end.X - start.X) / 2);
        var c1 = new Point(start.X + (sameColumn ? bend : dir * bend), start.Y);
        var c2 = new Point(end.X + (sameColumn ? bend : -dir * bend), end.Y);

        var (brush, thickness) = edge.Kind switch
        {
            EdgeKind.Dependency => (DependencyBrush, 2.0),
            EdgeKind.Hierarchy => (HierarchyBrush, 1.3),
            _ => (OtherBrush, 1.5),
        };

        var figure = new PathFigure { StartPoint = start, IsFilled = false };
        figure.Segments.Add(new BezierSegment(c1, c2, end, true));
        var geometry = new PathGeometry([figure]);
        geometry.Freeze();
        var tooltip = $"{edge.Label}: {from.Id} → {to.Id}";
        var line = new Path
        {
            Data = geometry, Stroke = brush, StrokeThickness = thickness, ToolTip = tooltip,
            StrokeDashArray = edge.Kind == EdgeKind.Other ? [3, 2.5] : null,
        };
        GraphCanvas.Children.Add(line);

        Polygon? arrow = null;
        if (directed)
        {
            var back = sameColumn ? 9 : -dir * 9;
            arrow = new Polygon
            {
                Fill = brush, ToolTip = tooltip,
                Points = [tip, new Point(tip.X + back, tip.Y - 4.5), new Point(tip.X + back, tip.Y + 4.5)],
            };
            GraphCanvas.Children.Add(arrow);
        }
        _drawn.Add((edge, line, arrow, thickness));
    }

    private void DrawNode(GNode node)
    {
        var header = new DockPanel();
        var state = new StackPanel { Orientation = Orientation.Horizontal };
        state.Children.Add(new Ellipse
        {
            Width = 8, Height = 8, Fill = Wi.StateBrush(node.State), Margin = new Thickness(0, 1, 5, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });
        state.Children.Add(new TextBlock { Text = node.State, FontSize = 11.5, Foreground = Muted });
        DockPanel.SetDock(state, Dock.Right);
        header.Children.Add(state);
        header.Children.Add(new TextBlock
        {
            Text = $"{node.Type} {node.Id}", FontSize = 11.5, Foreground = Muted,
            TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 8, 0),
        });

        var content = new StackPanel { Margin = new Thickness(9, 6, 9, 6) };
        content.Children.Add(header);
        content.Children.Add(new TextBlock
        {
            Text = node.Title, FontSize = 12.5, TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34, LineHeight = 17,
            Margin = new Thickness(0, 3, 0, 0), FontWeight = node.IsSeed ? FontWeights.SemiBold : FontWeights.Normal,
        });

        var layout = new DockPanel();
        var strip = new Border { Width = 5, Background = Wi.TypeBrush(node.Type), CornerRadius = new CornerRadius(5, 0, 0, 5) };
        DockPanel.SetDock(strip, Dock.Left);
        layout.Children.Add(strip);
        layout.Children.Add(content);

        var box = new Border
        {
            Width = GraphLayout.NodeWidth, Height = GraphLayout.NodeHeight, CornerRadius = new CornerRadius(6),
            Background = node.IsSeed ? SeedFill : Wi.Frozen("#FFFFFF"),
            BorderBrush = node.IsSeed ? Accent : NodeBorder,
            BorderThickness = new Thickness(node.IsSeed ? 2 : 1),
            Child = layout, Cursor = Cursors.Hand, SnapsToDevicePixels = true,
            Opacity = Wi.IsFinished(node.State) ? 0.6 : 1,
            ToolTip = $"{node.Type} {node.Id}: {node.Title}\n{node.State}" +
                      (node.AssignedTo.Length > 0 ? " · " + node.AssignedTo : " · Unassigned"),
        };
        Canvas.SetLeft(box, node.X);
        Canvas.SetTop(box, node.Y);

        var pressed = false;
        box.MouseLeftButtonDown += (_, e) =>
        {
            pressed = true;
            e.Handled = true; // do not start panning
        };
        box.MouseLeftButtonUp += (_, e) =>
        {
            if (!pressed) return;
            pressed = false;
            e.Handled = true;
            DetailWindow.Open(_client, node.Id);
        };
        box.MouseEnter += (_, _) => Highlight(node.Id);
        box.MouseLeave += (_, _) =>
        {
            pressed = false;
            Highlight(null);
        };
        GraphCanvas.Children.Add(box);
    }

    /// <summary>Emphasises the links of one item and fades the rest; null restores everything.</summary>
    private void Highlight(int? id)
    {
        foreach (var (edge, line, arrow, thickness) in _drawn)
        {
            var touches = id is null || edge.From == id || edge.To == id;
            line.Opacity = touches ? 1 : 0.15;
            line.StrokeThickness = id != null && touches ? thickness + 1 : thickness;
            if (arrow != null) arrow.Opacity = touches ? 1 : 0.15;
        }
    }

    // ---------- zoom and pan ----------

    private void SetZoom(double zoom)
    {
        _zoom = Math.Clamp(zoom, 0.15, 2.5);
        GraphCanvas.LayoutTransform = new ScaleTransform(_zoom, _zoom);
    }

    private void Fit()
    {
        if (_size.Width <= 0 || _size.Height <= 0) return;
        var availableW = Math.Max(100, Scroller.ActualWidth - 80);
        var availableH = Math.Max(100, Scroller.ActualHeight - 80);
        SetZoom(Math.Min(1, Math.Min(availableW / _size.Width, availableH / _size.Height)));
    }

    private void Fit_Click(object sender, RoutedEventArgs e) => Fit();
    private void ZoomIn_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom * 1.2);
    private void ZoomOut_Click(object sender, RoutedEventArgs e) => SetZoom(_zoom / 1.2);
    private void Filter_Click(object sender, RoutedEventArgs e) => Redraw();
    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Scroller_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        SetZoom(_zoom * (e.Delta > 0 ? 1.1 : 1 / 1.1));
    }

    private void Surface_MouseDown(object sender, MouseButtonEventArgs e)
    {
        _panStart = e.GetPosition(Scroller);
        _panOrigin = new Point(Scroller.HorizontalOffset, Scroller.VerticalOffset);
        Surface.CaptureMouse();
    }

    private void Surface_MouseMove(object sender, MouseEventArgs e)
    {
        if (_panStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var now = e.GetPosition(Scroller);
        Scroller.ScrollToHorizontalOffset(_panOrigin.X - (now.X - start.X));
        Scroller.ScrollToVerticalOffset(_panOrigin.Y - (now.Y - start.Y));
    }

    private void Surface_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _panStart = null;
        Surface.ReleaseMouseCapture();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape) Close();
    }
}
