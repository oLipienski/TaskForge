using System.Globalization;
using System.Text.Json;
using System.Windows;

namespace AdoMyTasks;

/// <summary>Asks Claude for an hours estimate for one work item and offers to use it as Original (h).</summary>
public partial class EstimateWindow : Window
{
    private readonly AdoClient _client;
    private readonly int _id;
    private readonly EstimateTarget? _target;
    private readonly CancellationTokenSource _cancel = new();
    private string? _prompt;
    private HoursEstimate? _estimate;

    /// <param name="target">Where accepted values go; null when the item is not in the list.</param>
    public EstimateWindow(AdoClient client, int id, EstimateTarget? target)
    {
        InitializeComponent();
        _client = client;
        _id = id;
        _target = target;
        TypeText.Text = $"Work item {id}";
        Title = $"Estimate – {id}";
        if (target is null)
        {
            ApplyBtn.Visibility = Visibility.Collapsed;
        }
        Loaded += async (_, _) => await RunAsync();
        Closed += (_, _) => _cancel.Cancel();
    }

    private static string H(double hours) => hours.ToString("0.#", CultureInfo.InvariantCulture);

    private async Task RunAsync()
    {
        BusyPanel.Visibility = Visibility.Visible;
        ResultPanel.Visibility = ErrorText.Visibility = Visibility.Collapsed;
        ApplyBtn.IsEnabled = AgainBtn.IsEnabled = false;
        FootText.Text = "";

        try
        {
            // Gather the work item once; "Estimate again" reuses it.
            if (_prompt is null)
            {
                BusyText.Text = "Reading the work item…";
                var item = await _client.GetWorkItemAsync(_id);
                var fields = item.GetProperty("fields");
                var project = Wi.Str(fields, F.Project);
                TypeText.Text = $"{Wi.Str(fields, F.Type)} {_id}";
                TitleText.Text = Wi.Str(fields, F.Title);

                string? parentTitle = null;
                var (links, _) = Relations.Parse(item, _client.Org, project);
                if (links.FirstOrDefault(l => l.Kind == LinkKind.Parent) is { } parent)
                {
                    var parents = await _client.GetWorkItemsAsync([parent.TargetId]);
                    if (parents.Count > 0)
                    {
                        var pf = parents[0].GetProperty("fields");
                        parentTitle = $"{Wi.Str(pf, F.Type)}: {Wi.Str(pf, F.Title)}";
                    }
                }

                var comments = new List<(string, string, string)>();
                try
                {
                    var result = await _client.GetCommentsAsync(project, _id);
                    if (result.TryGetProperty("comments", out var c) && c.ValueKind == JsonValueKind.Array)
                        foreach (var comment in c.EnumerateArray().Reverse()) // oldest first
                            comments.Add((
                                comment.TryGetProperty("createdBy", out var by) ? Wi.Person(by) : "",
                                Wi.Date(comment, "createdDate"),
                                comment.TryGetProperty("text", out var t) ? t.GetString() ?? "" : ""));
                }
                catch (AdoException)
                {
                    // the estimate still works without the discussion
                }

                _prompt = ClaudeEstimator.Describe(item, parentTitle, comments);
            }

            BusyText.Text = $"Claude is estimating, using {ClaudeEstimator.SourceDescription}… this can take up to a minute.";
            _estimate = await ClaudeEstimator.EstimateAsync(_prompt, _cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return; // window closed
        }
        catch (Exception ex)
        {
            BusyPanel.Visibility = Visibility.Collapsed;
            ErrorText.Text = ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            AgainBtn.IsEnabled = true;
            return;
        }

        var e = _estimate;
        HoursBox.Text = H(e.Hours);
        PointsBox.Text = H(e.StoryPoints);
        RangeText.Text = $"Claude's estimate: {H(e.Hours)} h (likely {H(e.Low)}–{H(e.High)} h), {H(e.StoryPoints)} points · {e.Confidence} confidence";
        // Say which of the two numbers this type of work item can actually store.
        TargetText.Text = _target switch
        {
            null => "",
            { CanSetHours: true, CanSetPoints: true } => "Both numbers can be edited here before you use them.",
            { CanSetHours: true } => "This work item type has no Story points field, so only the hours will be used.",
            _ => "This work item type has no Original (h) field, so only the story points will be used.",
        };
        HoursBox.Opacity = _target is { CanSetHours: false } ? 0.55 : 1;
        PointsBox.Opacity = _target is { CanSetPoints: false } ? 0.55 : 1;
        ReasonText.Text = e.Reasoning;
        AssumeList.ItemsSource = e.Assumptions;
        AssumeHead.Visibility = AssumeList.Visibility = e.Assumptions.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        FootText.Text = "Estimated by Claude from the title, description, acceptance criteria and discussion, " +
                        "which were sent to Claude. It is a starting point, not a commitment." +
                        (_target is null ? " Open the item from your own list to put the numbers into its fields." : "");

        BusyPanel.Visibility = Visibility.Collapsed;
        ResultPanel.Visibility = Visibility.Visible;
        AgainBtn.IsEnabled = true;
        UpdateApply();
    }

    /// <summary>Empty means "leave that field alone"; otherwise a number, with "," or "." as the decimal mark.</summary>
    private static bool TryRead(string text, out double? value)
    {
        value = null;
        var t = text.Trim();
        if (t.Length == 0) return true;
        if (double.TryParse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) &&
            d >= 0 && double.IsFinite(d))
        {
            value = d;
            return true;
        }
        return false;
    }

    private void UpdateApply()
    {
        var hoursOk = TryRead(HoursBox.Text, out var hours);
        var pointsOk = TryRead(PointsBox.Text, out var points);
        HoursBox.BorderBrush = hoursOk ? Wi.Frozen("#C9CED6") : Wi.Frozen("#C62828");
        PointsBox.BorderBrush = pointsOk ? Wi.Frozen("#C9CED6") : Wi.Frozen("#C62828");
        var somethingToSet = _target is not null &&
                             ((hours is not null && _target.CanSetHours) || (points is not null && _target.CanSetPoints));
        ApplyBtn.IsEnabled = _estimate is not null && hoursOk && pointsOk && somethingToSet;
    }

    private void Value_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        if (IsLoaded) UpdateApply();
    }

    private void Value_GotFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e) =>
        (sender as System.Windows.Controls.TextBox)?.SelectAll();

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (_estimate is null || _target is null) return;
        if (!TryRead(HoursBox.Text, out var hours) || !TryRead(PointsBox.Text, out var points)) return;
        _target.Apply(_target.CanSetHours ? hours : null, _target.CanSetPoints ? points : null);
        Close();
    }

    private async void Again_Click(object sender, RoutedEventArgs e) => await RunAsync();

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
