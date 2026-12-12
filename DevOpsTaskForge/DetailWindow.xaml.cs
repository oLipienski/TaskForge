using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace AdoMyTasks;

/// <summary>Read-only view of one work item: long text fields, discussion, details, development and links.</summary>
public partial class DetailWindow : Window
{
    private static readonly Dictionary<int, DetailWindow> OpenWindows = [];
    private static readonly Brush Muted = Wi.Frozen("#667085");
    private static readonly Brush Accent = Wi.Frozen("#0078D4");
    private static readonly Brush Rule = Wi.Frozen("#E1E4E8");

    private readonly AdoClient _client;
    private readonly int _id;
    private readonly HtmlRenderer _html;
    private readonly StackPanel _timePanel = new();
    private readonly StackPanel _devPanel = new();
    private readonly StackPanel _relatedPanel = new();
    private Section _discussion = new();
    private string _project = "";
    private string _url = "";
    private List<WorkLink> _workLinks = [];
    private List<DevLink> _devLinks = [];
    private bool _loaded;

    /// <summary>Opens the work item, or brings its window to the front if it is already open.</summary>
    public static void Open(AdoClient client, int id)
    {
        if (OpenWindows.TryGetValue(id, out var existing))
        {
            if (existing.WindowState == WindowState.Minimized) existing.WindowState = WindowState.Normal;
            existing.Activate();
            return;
        }
        new DetailWindow(client, id).Show();
    }

    private DetailWindow(AdoClient client, int id)
    {
        InitializeComponent();
        _client = client;
        _id = id;
        _html = new HtmlRenderer(client, OnLink);
        Title = $"Work item {id}";
        OpenWindows[id] = this;
        Closed += (_, _) => OpenWindows.Remove(id);
        Loaded += async (_, _) => await LoadAsync();
    }

    // ---------- loading ----------

    private async Task LoadAsync()
    {
        _loaded = false;
        GraphBtn.IsEnabled = BrowserBtn.IsEnabled = CommentBtn.IsEnabled = EstimateBtn.IsEnabled = false;
        ActiveBtn.IsEnabled = ResolveBtn.IsEnabled = CloseBtn.IsEnabled = false;
        TypeText.Text = $"Loading work item {_id}…";
        HeaderSpinner.Visibility = Visibility.Visible;

        JsonElement item;
        try
        {
            item = await _client.GetWorkItemAsync(_id);
        }
        catch (Exception ex)
        {
            TypeText.Text = $"Work item {_id}";
            TitleText.Text = "Could not open this work item";
            DocViewer.Document = NewDocument();
            DocViewer.Document.Blocks.Add(new Paragraph(new Run(ex.Message)) { Foreground = Wi.Frozen("#C62828") });
            Side.Children.Clear();
            HeaderSpinner.Visibility = Visibility.Collapsed;
            return;
        }

        var fields = item.GetProperty("fields");
        var type = Wi.Str(fields, F.Type);
        var title = Wi.Str(fields, F.Title);
        _project = Wi.Str(fields, F.Project);
        _url = $"https://dev.azure.com/{Uri.EscapeDataString(_client.Org)}/{Uri.EscapeDataString(_project)}/_workitems/edit/{_id}";
        (_workLinks, _devLinks) = Relations.Parse(item, _client.Org, _project);

        Title = $"{type} {_id} – {title}";
        TypeText.Text = $"{type} {_id}";
        TypeStrip.Background = Wi.TypeBrush(type);
        TitleText.Text = title;

        // Left: long text fields, then the discussion.
        var doc = NewDocument();
        AddLongField(doc, item, fields, "Description", "System.Description", always: true);
        AddLongField(doc, item, fields, "Repro steps", "Microsoft.VSTS.TCM.ReproSteps");
        AddLongField(doc, item, fields, "System info", "Microsoft.VSTS.TCM.SystemInfo");
        AddLongField(doc, item, fields, "Acceptance criteria", "Microsoft.VSTS.Common.AcceptanceCriteria");
        doc.Blocks.Add(Heading("Discussion"));
        _discussion = new Section();
        _discussion.Blocks.Add(new BlockUIContainer(Busy.Inline("Loading comments…")));
        doc.Blocks.Add(_discussion);
        DocViewer.Document = doc;

        BuildSide(fields);
        _rev = item.TryGetProperty("rev", out var rev) ? rev.GetInt32() : 0;
        _state = Wi.Str(fields, F.State);
        TypeText.Text = $"{type} {_id} · {_state}";
        try
        {
            UpdateStateButtons(await _client.GetTypeInfoAsync(_project, type));
        }
        catch (Exception)
        {
            UpdateStateButtons(TypeInfo.Unknown);
        }
        _loaded = true;
        GraphBtn.IsEnabled = BrowserBtn.IsEnabled = EstimateBtn.IsEnabled = true;
        UpdateCommentButton();

        try
        {
            await Task.WhenAll(LoadCommentsAsync(), LoadTimeAsync(), LoadRelatedAsync(), LoadDevelopmentAsync());
        }
        finally
        {
            HeaderSpinner.Visibility = Visibility.Collapsed;
        }
    }

    private static FlowDocument NewDocument() => new()
    {
        FontFamily = new FontFamily("Segoe UI"), FontSize = 13.5, PagePadding = new Thickness(20, 16, 20, 20),
        TextAlignment = TextAlignment.Left, LineHeight = 20, Foreground = Wi.Frozen("#1F2328"),
    };

    private void AddLongField(FlowDocument doc, JsonElement item, JsonElement fields, string heading, string field,
        bool always = false)
    {
        var value = Wi.Str(fields, field);
        if (!always && string.IsNullOrWhiteSpace(value)) return;

        doc.Blocks.Add(Heading(heading));
        var section = new Section();
        var isMarkdown = item.TryGetProperty("multilineFieldsFormat", out var formats) &&
                         formats.ValueKind == JsonValueKind.Object && formats.TryGetProperty(field, out var f) &&
                         string.Equals(f.GetString(), "markdown", StringComparison.OrdinalIgnoreCase);
        if (isMarkdown) HtmlRenderer.AppendPlain(section.Blocks, value);
        else _html.Append(section.Blocks, value);
        if (section.Blocks.Count == 0) section.Blocks.Add(Note("Nothing here yet."));
        doc.Blocks.Add(section);
    }

    private static Paragraph Heading(string text) => new(new Run(text))
    {
        FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 8),
        BorderBrush = Rule, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 0, 0, 4),
    };

    private static Paragraph Note(string text) => new(new Run(text)) { Foreground = Muted, Margin = new Thickness(0, 0, 0, 8) };

    private async Task LoadCommentsAsync()
    {
        try
        {
            var result = await _client.GetCommentsAsync(_project, _id);
            _discussion.Blocks.Clear();
            var comments = result.TryGetProperty("comments", out var c) && c.ValueKind == JsonValueKind.Array
                ? c.EnumerateArray().OrderByDescending(x => x.TryGetProperty("createdDate", out var d) ? d.GetString() : "")
                    .ToList()
                : [];

            if (comments.Count == 0)
            {
                _discussion.Blocks.Add(Note("No comments yet."));
                return;
            }

            foreach (var comment in comments)
            {
                var block = new Section
                {
                    BorderBrush = Rule, BorderThickness = new Thickness(2, 0, 0, 0),
                    Padding = new Thickness(12, 0, 0, 0), Margin = new Thickness(0, 0, 0, 14),
                };
                var author = comment.TryGetProperty("createdBy", out var by) ? Wi.Person(by) : "";
                var head = new Paragraph { Margin = new Thickness(0, 0, 0, 4) };
                head.Inlines.Add(new Run(author.Length > 0 ? author : "Unknown") { FontWeight = FontWeights.SemiBold });
                head.Inlines.Add(new Run("   " + Wi.Date(comment, "createdDate")) { Foreground = Muted, FontSize = 12 });
                block.Blocks.Add(head);

                var rendered = comment.TryGetProperty("renderedText", out var rt) && rt.ValueKind == JsonValueKind.String
                    ? rt.GetString() : null;
                var text = !string.IsNullOrWhiteSpace(rendered)
                    ? rendered
                    : comment.TryGetProperty("text", out var t) ? t.GetString() : "";
                _html.Append(block.Blocks, text);
                _discussion.Blocks.Add(block);
            }

            var total = result.TryGetProperty("totalCount", out var tc) && tc.ValueKind == JsonValueKind.Number
                ? tc.GetInt32() : comments.Count;
            if (total > comments.Count)
                _discussion.Blocks.Add(Note($"Showing the newest {comments.Count} of {total} comments."));
        }
        catch (Exception ex)
        {
            _discussion.Blocks.Clear();
            _discussion.Blocks.Add(Note("Could not load the discussion: " + ex.Message));
        }
    }

    // ---------- side panel ----------

    private void BuildSide(JsonElement fields)
    {
        Side.Children.Clear();

        SideHeading("Details", first: true);
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(112) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        var state = Wi.Str(fields, F.State);
        var reason = Wi.Str(fields, "System.Reason");
        void Row(string label, string value, Brush? dot = null)
        {
            if (string.IsNullOrWhiteSpace(value)) return;
            var r = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var l = new TextBlock { Text = label, Foreground = Muted, Margin = new Thickness(0, 0, 8, 7) };
            Grid.SetRow(l, r);
            grid.Children.Add(l);

            var panel = new DockPanel { Margin = new Thickness(0, 0, 0, 7) };
            if (dot != null)
                panel.Children.Add(new System.Windows.Shapes.Ellipse
                {
                    Width = 9, Height = 9, Fill = dot, Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            panel.Children.Add(new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap });
            Grid.SetRow(panel, r);
            Grid.SetColumn(panel, 1);
            grid.Children.Add(panel);
        }

        Row("State", reason.Length > 0 && reason != state ? $"{state}  ({reason})" : state, Wi.StateBrush(state));
        Row("Assigned to", Wi.Person(fields, "System.AssignedTo") is { Length: > 0 } who ? who : "Unassigned");
        Row("Project", _project);
        Row("Area", Wi.Str(fields, "System.AreaPath"));
        Row("Iteration", Wi.Str(fields, F.Iteration));
        Row("Priority", Wi.NumText(fields, F.Priority));
        Row("Severity", Wi.Str(fields, "Microsoft.VSTS.Common.Severity"));
        Row("Activity", Wi.Str(fields, F.Activity));
        Row("Story points", Wi.NumText(fields, F.StoryPoints));
        Row("Original (h)", Wi.NumText(fields, F.Original));
        Row("Remaining (h)", Wi.NumText(fields, F.Remaining));
        Row("Completed (h)", Wi.NumText(fields, F.Completed));
        Row("Tags", Wi.Str(fields, "System.Tags"));
        Row("Created", JoinBy(Wi.Date(fields, "System.CreatedDate"), Wi.Person(fields, "System.CreatedBy")));
        Row("Last changed", JoinBy(Wi.Date(fields, "System.ChangedDate"), Wi.Person(fields, "System.ChangedBy")));
        Side.Children.Add(grid);

        SideHeading("Time tracking");
        _timePanel.Children.Clear();
        _timePanel.Children.Add(Busy.Inline("Loading…"));
        Side.Children.Add(_timePanel);

        SideHeading("Development");
        _devPanel.Children.Clear();
        _devPanel.Children.Add(_devLinks.Count == 0 ? SideNote("No branches, commits or pull requests linked.") : Busy.Inline("Loading…"));
        Side.Children.Add(_devPanel);

        SideHeading("Related work");
        _relatedPanel.Children.Clear();
        _relatedPanel.Children.Add(_workLinks.Count == 0 ? SideNote("No linked work items.") : Busy.Inline("Loading…"));
        Side.Children.Add(_relatedPanel);
    }

    private static string JoinBy(string date, string person) =>
        date.Length > 0 && person.Length > 0 ? $"{date} by {person}" : date + person;

    private void SideHeading(string text, bool first = false) => Side.Children.Add(new TextBlock
    {
        Text = text, FontSize = 14, FontWeight = FontWeights.SemiBold,
        Margin = new Thickness(0, first ? 0 : 18, 0, 10),
    });

    private static TextBlock SideNote(string text) => new() { Text = text, Foreground = Muted, TextWrapping = TextWrapping.Wrap };

    /// <summary>Exact state changes from the revision history, and the time spent in Active.</summary>
    private async Task LoadTimeAsync()
    {
        TimeSummary summary;
        try
        {
            await MeetingCalendar.EnsureLoadedAsync();
            summary = Annotations.Record(_client.Org, _id,
                TimeTracking.Summarise(await _client.GetStateHistoryAsync(_id), DateTime.Now));
        }
        catch (Exception ex)
        {
            _timePanel.Children.Clear();
            _timePanel.Children.Add(SideNote("Could not load the history: " + ex.Message));
            return;
        }

        _timePanel.Children.Clear();
        if (!summary.WasEverActive)
        {
            _timePanel.Children.Add(SideNote("This item has never been Active."));
        }
        else
        {
            var total = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) };
            total.Inlines.Add(new Run(TimeTracking.Hours(summary.ActiveWorking) + " h") { FontSize = 20, FontWeight = FontWeights.SemiBold });
            total.Inlines.Add(new Run("  working time in Active") { Foreground = Muted });
            _timePanel.Children.Add(total);
            // How the figure was reached. A note for the user only: it is not a comment on the work item.
            _timePanel.Children.Add(new Border
            {
                Background = Wi.Frozen("#F5F6F8"), CornerRadius = new CornerRadius(4), Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(0, 4, 0, 6),
                Child = new TextBlock { Text = TimeTracking.BreakdownText(summary), TextWrapping = TextWrapping.Wrap, FontSize = 12.5, LineHeight = 19 },
                ToolTip = "Worked out by this app from the state changes, your working hours and your calendar. It stays in the app and is not posted to Azure DevOps.",
            });
            _timePanel.Children.Add(SideNote(
                (summary.NoteSavedAt is { } at ? $"Annotation saved in the app {at:d MMM yyyy HH:mm}; not posted to Azure DevOps. " : "Not posted to Azure DevOps. ") +
                $"Calendar time in Active: {TimeTracking.Format(summary.ActiveElapsed)}." +
                (summary.Running ? " Active right now, still counting." : "")));
        }

        _timePanel.Children.Add(new TextBlock
        {
            Text = "State changes", Foreground = Muted, FontSize = 12, FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 12, 0, 6),
        });
        for (var i = 0; i < summary.Changes.Count; i++)
        {
            var change = summary.Changes[i];
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var dot = new System.Windows.Shapes.Ellipse
            {
                Width = 9, Height = 9, Fill = Wi.StateBrush(change.To), Margin = new Thickness(0, 4, 8, 0),
                VerticalAlignment = VerticalAlignment.Top,
            };
            DockPanel.SetDock(dot, Dock.Left);
            row.Children.Add(dot);

            var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new Run(change.From.Length == 0 ? $"Created as {change.To}" : $"{change.From} → {change.To}")
            {
                FontWeight = FontWeights.SemiBold,
            });
            text.Inlines.Add(new LineBreak());
            text.Inlines.Add(new Run(change.When.ToString("ddd d MMM yyyy, HH:mm:ss") +
                                     (change.By.Length > 0 ? " · " + change.By : ""))
            {
                Foreground = Muted, FontSize = 12,
            });

            // How long the item then stayed in that state.
            var until = i + 1 < summary.Changes.Count ? summary.Changes[i + 1].When : (DateTime?)null;
            if (until is { } next)
            {
                text.Inlines.Add(new LineBreak());
                text.Inlines.Add(new Run($"stayed {TimeTracking.Format(next - change.When)}" +
                                         (TimeTracking.IsActiveState(change.To)
                                             ? $" ({TimeTracking.Hours(TimeTracking.WorkingTime(change.When, next))} working h)"
                                             : ""))
                {
                    Foreground = Muted, FontSize = 12,
                });
            }
            row.Children.Add(text);
            _timePanel.Children.Add(row);
        }
    }

    private async Task LoadDevelopmentAsync()
    {
        if (_devLinks.Count == 0) return;

        // Titles need the token's Code (Read) scope; without it the links still work, just without names.
        await Task.WhenAll(_devLinks.Select(async link =>
        {
            if (link is { Kind: "Pull request", Key: not null })
            {
                if (await _client.TryGetPullRequestAsync(link.Key) is not { } pr) return;
                var title = pr.TryGetProperty("title", out var t) ? t.GetString() : null;
                if (!string.IsNullOrEmpty(title)) link.Text = $"!{link.Key} {title}";
                var status = pr.TryGetProperty("status", out var s) ? s.GetString() ?? "" : "";
                if (pr.TryGetProperty("isDraft", out var draft) && draft.ValueKind == JsonValueKind.True) status = "draft";
                var repo = pr.TryGetProperty("repository", out var rp) && rp.TryGetProperty("name", out var rn)
                    ? rn.GetString() ?? "" : "";
                link.Detail = string.Join(" · ", new[] { status, repo }.Where(x => x.Length > 0));
            }
            else if (link is { Kind: "Commit", Key: not null, ProjectId: not null, RepoId: not null })
            {
                if (await _client.TryGetCommitAsync(link.ProjectId, link.RepoId, link.Key) is not { } commit) return;
                var message = commit.TryGetProperty("comment", out var m) ? m.GetString() ?? "" : "";
                var firstLine = message.Split('\n')[0].Trim();
                if (firstLine.Length > 0) link.Detail = firstLine;
            }
        }));

        _devPanel.Children.Clear();
        foreach (var link in _devLinks.OrderBy(l => l.Kind))
        {
            var block = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
            block.Inlines.Add(new Run(link.Kind + "  ") { Foreground = Muted, FontSize = 12 });
            if (link.Url is { } url)
            {
                var h = new Hyperlink(new Run(link.Text)) { Foreground = Accent, TextDecorations = null, ToolTip = "Open in browser" };
                h.Click += (_, _) => OpenInBrowser(url);
                block.Inlines.Add(h);
            }
            else block.Inlines.Add(new Run(link.Text));
            if (!string.IsNullOrEmpty(link.Detail))
            {
                block.Inlines.Add(new LineBreak());
                block.Inlines.Add(new Run(link.Detail) { Foreground = Muted, FontSize = 12 });
            }
            _devPanel.Children.Add(block);
        }
    }

    private async Task LoadRelatedAsync()
    {
        if (_workLinks.Count == 0) return;

        var info = new Dictionary<int, JsonElement>();
        try
        {
            foreach (var related in await _client.GetWorkItemsAsync(_workLinks.Select(l => l.TargetId).Distinct().ToList()))
                info[related.GetProperty("id").GetInt32()] = related.GetProperty("fields");
        }
        catch (Exception)
        {
            // fall back to bare IDs
        }

        _relatedPanel.Children.Clear();
        foreach (var group in _workLinks.GroupBy(l => l.Label).OrderBy(g => (int)g.First().Kind))
        {
            _relatedPanel.Children.Add(new TextBlock
            {
                Text = group.Key, Foreground = Muted, FontSize = 12, FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 4, 0, 6),
            });
            foreach (var link in group.OrderBy(l => l.TargetId))
            {
                var target = link.TargetId;
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
                var block = new TextBlock { TextWrapping = TextWrapping.Wrap };
                var h = new Hyperlink { Foreground = Accent, TextDecorations = null, ToolTip = "Open details" };
                h.Click += (_, _) => Open(_client, target);

                if (info.TryGetValue(target, out var f))
                {
                    var strip = new Border
                    {
                        Width = 4, CornerRadius = new CornerRadius(2), Margin = new Thickness(0, 1, 8, 1),
                        Background = Wi.TypeBrush(Wi.Str(f, F.Type)),
                    };
                    DockPanel.SetDock(strip, Dock.Left);
                    row.Children.Add(strip);
                    h.Inlines.Add(new Run($"{target} {Wi.Str(f, F.Title)}"));
                    block.Inlines.Add(h);
                    block.Inlines.Add(new LineBreak());
                    block.Inlines.Add(new Run($"{Wi.Str(f, F.Type)} · {Wi.Str(f, F.State)}") { Foreground = Muted, FontSize = 12 });
                }
                else
                {
                    h.Inlines.Add(new Run($"Work item {target}"));
                    block.Inlines.Add(h);
                }
                row.Children.Add(block);
                _relatedPanel.Children.Add(row);
            }
        }
    }

    // ---------- actions ----------

    [GeneratedRegex(@"/_workitems/edit/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex WorkItemUrl();

    /// <summary>Links to work items in this organisation open inside the app; everything else in the browser.</summary>
    private void OnLink(string url)
    {
        if (_client.IsOwnUrl(url) && WorkItemUrl().Match(url) is { Success: true } m &&
            int.TryParse(m.Groups[1].Value, out var id))
            Open(_client, id);
        else OpenInBrowser(url);
    }

    private static void OpenInBrowser(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp))
            Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true });
    }

    private void Browser_Click(object sender, RoutedEventArgs e) => OpenInBrowser(_url);

    // ---------- state buttons ----------

    private int _rev;
    private string _state = "";

    /// <summary>Each button is offered only when this type of work item allows that move from its current state.</summary>
    private void UpdateStateButtons(TypeInfo info)
    {
        foreach (var button in new[] { ActiveBtn, ResolveBtn, CloseBtn })
        {
            var target = (string)button.Tag;
            var known = info.Transitions.TryGetValue(_state, out var targets);
            var isCurrent = string.Equals(_state, target, StringComparison.OrdinalIgnoreCase);
            var allowed = !isCurrent && (known
                ? targets!.Contains(target, StringComparer.OrdinalIgnoreCase)
                : info.States.Count == 0 || info.States.Contains(target, StringComparer.OrdinalIgnoreCase));
            button.IsEnabled = allowed;
            button.ToolTip = isCurrent ? $"This item is already {target}."
                : allowed ? $"Set the state to {target} and save it to Azure DevOps straight away."
                : info.States.Count > 0 && !info.States.Contains(target, StringComparer.OrdinalIgnoreCase)
                    ? $"This type of work item has no {target} state."
                    : $"This item cannot go from {_state} to {target}.";
        }
    }

    private async void SetState_Click(object sender, RoutedEventArgs e)
    {
        if (!_loaded || sender is not Button { Tag: string target }) return;
        ActiveBtn.IsEnabled = ResolveBtn.IsEnabled = CloseBtn.IsEnabled = false;
        HeaderSpinner.Visibility = Visibility.Visible;
        var patch = System.Text.Json.JsonSerializer.Serialize(new object[]
        {
            new { op = "test", path = "/rev", value = _rev },
            new { op = "add", path = "/fields/" + F.State, value = target },
        });
        try
        {
            var updated = await _client.UpdateWorkItemAsync(_id, patch);
            if (Application.Current.MainWindow is MainWindow main) await main.OnItemChangedExternallyAsync(updated);
        }
        catch (Exception ex)
        {
            var conflict = ex is AdoException { Status: System.Net.HttpStatusCode.Conflict or System.Net.HttpStatusCode.PreconditionFailed };
            MessageBox.Show(this, conflict
                    ? "This item was changed in Azure DevOps after it was opened. It has been reloaded; try again."
                    : "The state was not changed: " + ex.Message,
                "Set state", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        await LoadAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Estimate_Click(object sender, RoutedEventArgs e) =>
        new EstimateWindow(_client, _id, (Application.Current.MainWindow as MainWindow)?.ApplierFor(_id)) { Owner = this }.Show();

    private void Graph_Click(object sender, RoutedEventArgs e) =>
        new GraphWindow(_client, [_id], hops: 2, caption: $"Links around {TypeText.Text}", seedsAreMine: false).Show();

    private void CommentBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCommentButton();

    private void UpdateCommentButton() => CommentBtn.IsEnabled = _loaded && !string.IsNullOrWhiteSpace(CommentBox.Text);

    private async void AddComment_Click(object sender, RoutedEventArgs e)
    {
        var text = CommentBox.Text;
        if (!_loaded || string.IsNullOrWhiteSpace(text)) return;
        CommentBtn.IsEnabled = false;
        CommentBox.IsReadOnly = true;
        var adding = Busy.On(CommentBtn, "Adding…");
        try
        {
            await _client.AddCommentAsync(_project, _id, text);
            CommentBox.Clear();
            await LoadCommentsAsync();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "The comment was not added: " + ex.Message, "Add comment",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            adding.Dispose();
            CommentBox.IsReadOnly = false;
            UpdateCommentButton();
        }
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && !CommentBox.IsKeyboardFocusWithin) Close();
    }
}
