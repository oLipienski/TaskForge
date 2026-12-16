using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace AdoMyTasks;

public abstract class Observable : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected void Raise([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>An editable optional number (hours or points). Accepts "," or "." as the decimal separator.</summary>
public sealed class NumField : Observable
{
    private double? _original;
    private string _text = "";

    public string Text
    {
        get => _text;
        set
        {
            value ??= "";
            if (_text == value) return;
            _text = value;
            Raise();
            Raise(nameof(IsValid));
            Raise(nameof(IsDirty));
        }
    }

    public bool TryGet(out double? value)
    {
        value = null;
        var t = _text.Trim();
        if (t.Length == 0) return true;
        if (double.TryParse(t.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var d) && d >= 0 && double.IsFinite(d))
        {
            value = d;
            return true;
        }
        return false;
    }

    public bool IsValid => TryGet(out _);
    public double? Value => TryGet(out var v) ? v : null;
    public double? Original => _original;

    public bool IsDirty
    {
        get
        {
            if (!TryGet(out var v)) return true;
            if (v is null || _original is null) return v.HasValue != _original.HasValue;
            return Math.Abs(v.Value - _original.Value) > 1e-9;
        }
    }

    public void Reset(double? original)
    {
        _original = original;
        _text = original?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";
        Raise(nameof(Text));
        Raise(nameof(IsValid));
        Raise(nameof(IsDirty));
    }
}

public sealed class WorkItemRow : Observable
{
    private static readonly string[] FallbackStates = ["New", "Active", "Resolved", "Closed"];

    private readonly string _org;
    private string _state = "", _originalState = "";
    private int? _priority, _originalPriority;
    private string _activity = "", _originalActivity = "";
    private string? _error;
    private List<string> _stateOptions = [];
    private List<string> _activityOptions = [];

    public WorkItemRow(string org, JsonElement item, TypeInfo info)
    {
        _org = org;
        foreach (var f in new[] { StoryPoints, OriginalEstimate, RemainingWork, CompletedWork })
            f.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(NumField.IsDirty) or nameof(NumField.IsValid)) RaiseStatus();
            };
        Apply(item, info);
    }

    /// <summary>False for rows shown from the offline copy: they cannot be changed.</summary>
    public bool Editable { get; init; } = true;
    public bool ReadOnly => !Editable;

    private string? _savedHours, _savedHoursTip;

    /// <summary>Offline: show the hours from the saved annotation, since the history cannot be read.</summary>
    public void ShowSavedHours(Annotations.Entry entry)
    {
        _savedHours = TimeTracking.Hours(TimeSpan.FromHours(Math.Max(0, entry.InHours - entry.Lunch - entry.Meetings)));
        _savedHoursTip = entry.Text + $"\n\nFrom the annotation saved {entry.SavedAt:d MMM HH:mm}; not updated while offline.";
        Raise(nameof(ActiveText));
        Raise(nameof(ActiveTip));
    }

    public int Id { get; private set; }
    public int Rev { get; private set; }
    public string Title { get; private set; } = "";
    public string Type { get; private set; } = "";
    public string Project { get; private set; } = "";
    public string Iteration { get; private set; } = "";

    /// <summary>The iteration as a group heading: "Project › Sprint 3", or "Project › no sprint" for the backlog.</summary>
    public string Sprint => Iteration.Length == 0 || Iteration == Project
        ? $"{Project} › no sprint"
        : Iteration.Replace("\\", " › ");
    /// <summary>Display name of the assignee; empty when nobody is assigned.</summary>
    public string AssignedTo { get; private set; } = "";
    public string AssignedToText => AssignedTo.Length > 0 ? AssignedTo : "Unassigned";
    public string Url => $"https://dev.azure.com/{Uri.EscapeDataString(_org)}/{Uri.EscapeDataString(Project)}/_workitems/edit/{Id}";

    public static int[] PriorityOptions { get; } = [1, 2, 3, 4];
    public List<string> StateOptions => _stateOptions;
    public List<string> ActivityOptions => _activityOptions;

    public bool HasPriority { get; private set; }
    public bool HasActivity { get; private set; }
    public bool HasStoryPoints { get; private set; }
    public bool HasOriginal { get; private set; }
    public bool HasRemaining { get; private set; }
    public bool HasCompleted { get; private set; }

    public NumField StoryPoints { get; } = new();
    public NumField OriginalEstimate { get; } = new();
    public NumField RemainingWork { get; } = new();
    public NumField CompletedWork { get; } = new();

    // Combo boxes briefly push null while a row is being (re)bound; ignore those writes.
    public string State
    {
        get => _state;
        set
        {
            if (string.IsNullOrEmpty(value) || _state == value) return;
            _state = value;
            Raise();
            RaiseStatus();
        }
    }

    public int? Priority
    {
        get => _priority;
        set
        {
            if (value is null || _priority == value) return;
            _priority = value;
            Raise();
            RaiseStatus();
        }
    }

    /// <summary>Empty string means "no activity".</summary>
    public string Activity
    {
        get => _activity;
        set
        {
            if (value is null || _activity == value) return;
            _activity = value;
            Raise();
            RaiseStatus();
        }
    }

    public string? Error
    {
        get => _error;
        set
        {
            if (_error == value) return;
            _error = value;
            Raise();
            Raise(nameof(HasError));
            Raise(nameof(Marker));
            Raise(nameof(MarkerTip));
        }
    }

    public bool HasError => _error != null;

    private TimeSummary? _time;

    /// <summary>Time spent in Active, worked out from the state history; null until it has been loaded.</summary>
    public TimeSummary? Time
    {
        get => _time;
        set
        {
            _time = value;
            Raise();
            Raise(nameof(ActiveHours));
            Raise(nameof(ActiveText));
            Raise(nameof(ActiveTip));
            Raise(nameof(CanSetHours));
            Raise(nameof(SetHoursTip));
        }
    }

    /// <summary>The Estimate button is offered when the item can store hours or story points.</summary>
    public bool CanEstimate => Editable && (HasOriginal || HasStoryPoints);

    public string EstimateTip =>
        "Ask Claude to estimate hours and story points for this item. Sends its title, description and discussion to Claude." +
        (HasOriginal ? $"\nOriginal estimate now: {(OriginalEstimate.Text.Trim().Length > 0 ? OriginalEstimate.Text.Trim() + " h" : "not set")}" : "");

    /// <summary>What Save would send for this row, one line per changed field.</summary>
    public List<string> DescribeChanges()
    {
        static string Show(string? v) => string.IsNullOrWhiteSpace(v) ? "(empty)" : v.Trim();
        static string N(double? v) => v?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

        var list = new List<string>();
        if (_state != _originalState) list.Add($"State: {Show(_originalState)} → {Show(_state)}");
        if (HasPriority && _priority != _originalPriority)
            list.Add($"Priority: {Show(_originalPriority?.ToString())} → {Show(_priority?.ToString())}");
        if (HasActivity && _activity != _originalActivity)
            list.Add($"Activity: {Show(_originalActivity)} → {Show(_activity)}");

        void Num(bool has, NumField f, string label)
        {
            if (has && f.IsDirty) list.Add($"{label}: {Show(N(f.Original))} → {Show(N(f.Value))}");
        }

        Num(HasStoryPoints, StoryPoints, "Story points");
        Num(HasOriginal, OriginalEstimate, "Original (h)");
        Num(HasRemaining, RemainingWork, "Remaining (h)");
        Num(HasCompleted, CompletedWork, "Completed (h)");
        return list;
    }

    /// <summary>
    /// Reloads the row after the item was changed elsewhere (for example from the detail window),
    /// keeping any unsaved planning or effort edits. A pending state edit is dropped: the state was
    /// just set explicitly.
    /// </summary>
    public void ApplyKeepingEdits(JsonElement item, TypeInfo info)
    {
        var priority = HasPriority && _priority != _originalPriority ? _priority : null;
        var activity = HasActivity && _activity != _originalActivity ? _activity : null;
        var texts = new[] { StoryPoints, OriginalEstimate, RemainingWork, CompletedWork }
            .Select(f => f.IsDirty ? f.Text : null).ToArray();

        Apply(item, info);

        if (priority != null) _priority = priority;
        if (activity != null) _activity = activity;
        var fields = new[] { StoryPoints, OriginalEstimate, RemainingWork, CompletedWork };
        for (var i = 0; i < fields.Length; i++)
            if (texts[i] != null) fields[i].Text = texts[i]!;
        Raise(string.Empty);
    }

    /// <summary>True when there is an estimate and this type of work item has a Completed Work field.</summary>
    public bool CanSetHours => Editable && HasCompleted && ActiveHours != null;

    public string? SetHoursTip => CanSetHours
        ? $"Set Completed (h) to {TimeTracking.Hours(_time!.ActiveWorking)}, the working time this item was Active, " +
          "and Remaining (h) to the original estimate minus that time " +
          "(without an original estimate: the current remaining + completed, minus that time). " +
          "You can still edit both numbers; nothing is sent until you press Save."
        : null;

    /// <summary>
    /// Puts the working time in Active into Completed (h) and what is then left into Remaining (h),
    /// both as unsaved edits. What is left is the original estimate minus the time spent; a task with
    /// no original estimate uses its saved Remaining + Completed as the total instead. Never below zero.
    /// Returns how Remaining was worked out, or null when it was left alone.
    /// </summary>
    public string? UseActiveAsCompleted()
    {
        if (!CanSetHours) return null;
        CompletedWork.Text = TimeTracking.Hours(_time!.ActiveWorking);
        if (!HasRemaining || CompletedWork.Value is not { } spent) return null;

        double total;
        string basis;
        if (HasOriginal && OriginalEstimate.IsValid && OriginalEstimate.Value is { } original)
        {
            total = original;
            basis = $"original estimate {Num(original)}";
        }
        else if (RemainingWork.Original is { } savedRemaining)
        {
            // Based on the saved values, not the edited ones, so pressing the button twice gives the same answer.
            total = savedRemaining + (CompletedWork.Original ?? 0);
            basis = $"no original estimate, so previous remaining + completed = {Num(total)}";
        }
        else
        {
            return null;
        }

        RemainingWork.Text = Num(Math.Max(0, Math.Round(total - spent, 1)));
        return basis;

        static string Num(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    }

    /// <summary>The sum behind Hours since started, or null when there is none. Local only.</summary>
    public string? TimeBreakdown => _time is { WasEverActive: true } ? TimeTracking.BreakdownText(_time) : null;

    public double? ActiveHours => _time is { WasEverActive: true } ? _time.ActiveWorking.TotalHours : null;

    public string ActiveText => _time switch
    {
        null => _savedHours ?? "",
        { WasEverActive: false } => "–",
        _ => TimeTracking.Hours(_time.ActiveWorking) + (_time.Running ? " ▸" : ""),
    };

    public string? ActiveTip => _time switch
    {
        null => _savedHoursTip,
        { WasEverActive: false } => "This item has never been Active.",
        _ => TimeTracking.BreakdownText(_time) + "\n" +
             (_time.NoteSavedAt is { } at ? $"Annotation saved in the app {at:d MMM yyyy HH:mm}, not posted to Azure DevOps\n" : "") + "\n" +
             $"Calendar time in Active: {TimeTracking.Format(_time.ActiveElapsed)}" +
             (_time.Running ? "\n▸ Active right now, still counting" : "") +
             "\nOpen the item to see each state change.",
    };

    public bool IsValid =>
        (!HasStoryPoints || StoryPoints.IsValid) && (!HasOriginal || OriginalEstimate.IsValid) &&
        (!HasRemaining || RemainingWork.IsValid) && (!HasCompleted || CompletedWork.IsValid);

    public bool IsDirty =>
        _state != _originalState ||
        (HasPriority && _priority != _originalPriority) ||
        (HasActivity && _activity != _originalActivity) ||
        (HasStoryPoints && StoryPoints.IsDirty) || (HasOriginal && OriginalEstimate.IsDirty) ||
        (HasRemaining && RemainingWork.IsDirty) || (HasCompleted && CompletedWork.IsDirty);

    public string Marker => HasError ? "⚠" : IsDirty ? "●" : "";
    public string? MarkerTip => HasError ? _error : IsDirty ? "Unsaved changes" : null;

    private void RaiseStatus()
    {
        Raise(nameof(IsDirty));
        Raise(nameof(IsValid));
        Raise(nameof(Marker));
        Raise(nameof(MarkerTip));
    }

    /// <summary>Loads (or reloads after a save) the values Azure DevOps returned for this item.</summary>
    public void Apply(JsonElement item, TypeInfo info)
    {
        Id = item.GetProperty("id").GetInt32();
        Rev = item.TryGetProperty("rev", out var rev) ? rev.GetInt32() : 0;
        var fields = item.GetProperty("fields");

        Title = Str(fields, F.Title);
        Type = Str(fields, F.Type);
        Project = Str(fields, F.Project);
        Iteration = Str(fields, F.Iteration);
        AssignedTo = Wi.Person(fields, F.AssignedTo);

        HasPriority = info.HasField(F.Priority);
        HasActivity = info.HasField(F.Activity);
        HasStoryPoints = info.HasField(F.StoryPoints);
        HasOriginal = info.HasField(F.Original);
        HasRemaining = info.HasField(F.Remaining);
        HasCompleted = info.HasField(F.Completed);

        _originalState = _state = Str(fields, F.State);
        _originalPriority = _priority = Num(fields, F.Priority) is { } p ? (int)p : null;
        _originalActivity = _activity = Str(fields, F.Activity);

        // Offer the current state plus the states this type allows moving to from it.
        var options = new List<string> { _originalState };
        if (info.Transitions.TryGetValue(_originalState, out var targets)) options.AddRange(targets);
        else options.AddRange(info.States.Count > 0 ? info.States : FallbackStates);
        var order = info.States.Count > 0 ? info.States : [.. FallbackStates];
        _stateOptions = options.Where(s => s.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(s => order.FindIndex(o => string.Equals(o, s, StringComparison.OrdinalIgnoreCase)) is var i and >= 0
                ? i : int.MaxValue)
            .ToList();

        var activities = new List<string> { "" };
        activities.AddRange(info.Activities);
        if (_activity.Length > 0 && !activities.Contains(_activity)) activities.Add(_activity);
        _activityOptions = activities;

        StoryPoints.Reset(Num(fields, F.StoryPoints));
        OriginalEstimate.Reset(Num(fields, F.Original));
        RemainingWork.Reset(Num(fields, F.Remaining));
        CompletedWork.Reset(Num(fields, F.Completed));

        _error = null;
        Raise(string.Empty); // refresh every binding on this row
    }

    public void Discard()
    {
        _state = _originalState;
        _priority = _originalPriority;
        _activity = _originalActivity;
        StoryPoints.Reset(StoryPoints.Original);
        OriginalEstimate.Reset(OriginalEstimate.Original);
        RemainingWork.Reset(RemainingWork.Original);
        CompletedWork.Reset(CompletedWork.Original);
        _error = null;
        Raise(string.Empty);
    }

    /// <summary>JSON Patch with only the changed fields, guarded by the revision we loaded.</summary>
    public string BuildPatch()
    {
        var ops = new List<object> { new { op = "test", path = "/rev", value = Rev } };

        void Set(string field, object? value, bool hadValue)
        {
            if (value != null) ops.Add(new { op = "add", path = "/fields/" + field, value });
            else if (hadValue) ops.Add(new { op = "remove", path = "/fields/" + field });
        }

        if (_state != _originalState) Set(F.State, _state, true);
        if (HasPriority && _priority != _originalPriority) Set(F.Priority, _priority, _originalPriority != null);
        if (HasActivity && _activity != _originalActivity)
            Set(F.Activity, _activity.Length > 0 ? _activity : null, _originalActivity.Length > 0);

        void SetNum(bool has, NumField f, string field)
        {
            if (has && f.IsDirty) Set(field, f.Value, f.Original != null);
        }

        SetNum(HasStoryPoints, StoryPoints, F.StoryPoints);
        SetNum(HasOriginal, OriginalEstimate, F.Original);
        SetNum(HasRemaining, RemainingWork, F.Remaining);
        SetNum(HasCompleted, CompletedWork, F.Completed);

        return JsonSerializer.Serialize(ops);
    }

    public bool Matches(string search) =>
        Title.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        Id.ToString().Contains(search) ||
        Type.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        Project.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        State.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        Iteration.Contains(search, StringComparison.CurrentCultureIgnoreCase) ||
        AssignedTo.Contains(search, StringComparison.CurrentCultureIgnoreCase);

    private static string Str(JsonElement fields, string name) =>
        fields.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    private static double? Num(JsonElement fields, string name) =>
        fields.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;
}
