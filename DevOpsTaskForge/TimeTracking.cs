namespace AdoMyTasks;

/// <summary>One state change from a work item's history. <see cref="From"/> is empty for the creation.</summary>
public sealed record StateChange(DateTime When, string From, string To, string By);

public sealed class TimeSummary
{
    public List<StateChange> Changes { get; init; } = [];
    /// <summary>Calendar time spent in an active state, nights and weekends included.</summary>
    public TimeSpan ActiveElapsed { get; init; }
    /// <summary>The part of <see cref="ActiveElapsed"/> that falls inside working hours.</summary>
    public TimeSpan ActiveWorking { get; init; }
    /// <summary>How <see cref="ActiveWorking"/> was arrived at: time inside working hours, and what was taken off.</summary>
    public WorkParts Parts { get; init; }
    public bool WasEverActive { get; init; }
    /// <summary>True when the item is in an active state right now, so the totals are still growing.</summary>
    public bool Running { get; init; }
    /// <summary>The saved annotation for this item (see <see cref="Annotations"/>), when there is one.</summary>
    public string? Note { get; init; }
    public DateTime? NoteSavedAt { get; init; }

    public TimeSummary With(WorkParts parts, string note, DateTime savedAt) => new()
    {
        Changes = Changes, ActiveElapsed = ActiveElapsed, ActiveWorking = parts.Net, Parts = parts,
        WasEverActive = WasEverActive, Running = Running, Note = note, NoteSavedAt = savedAt,
    };
}

/// <summary>Time inside working hours, and the lunch breaks and meetings taken off it. Where a meeting runs over lunch, that part counts as lunch.</summary>
public readonly record struct WorkParts(TimeSpan InHours, TimeSpan Lunch, TimeSpan Meetings)
{
    public TimeSpan Net => InHours - Lunch - Meetings;
    public static WorkParts operator +(WorkParts a, WorkParts b) =>
        new(a.InHours + b.InHours, a.Lunch + b.Lunch, a.Meetings + b.Meetings);
}

public static class TimeTracking
{
    /// <summary>
    /// The sum behind a working-time figure, one line each. Shown only in the app; never sent to Azure DevOps.
    /// </summary>
    public static string BreakdownText(TimeSummary summary) => summary.Note ?? ComposeBreakdown(summary);

    public static string ComposeBreakdown(TimeSummary summary)
    {
        // Two decimals here, so the lines add up exactly.
        static string Exact(TimeSpan t) => t.TotalHours.ToString("0.##", System.Globalization.CultureInfo.CurrentCulture);
        var parts = summary.Parts;
        var lines = new List<string> { $"{Exact(parts.InHours)} h in Active inside working hours ({WorkHours.Current.HoursLabel})" };
        if (WorkHours.Current.LunchMinutes > 0) lines.Add($"− {Exact(parts.Lunch)} h lunch breaks");
        lines.Add(MeetingCalendar.IsConfigured
            ? MeetingCalendar.LastError is null
                ? $"− {Exact(parts.Meetings)} h meetings"
                : "− meetings not taken off: the calendar could not be read"
            : "− meetings not taken off: no calendar link in Options");
        lines.Add($"= {Exact(summary.ActiveWorking)} h worked");
        return string.Join("\n", lines);
    }

    /// <summary>The user's working hours (Options…), used for the "working time" figure. Local time.</summary>
    public static string WorkingHoursLabel =>
        WorkHours.Current.Label + (MeetingCalendar.Busy.Count > 0 ? ", meetings taken off" : "");

    /// <summary>States that count as "being worked on" across the standard process templates.</summary>
    public static bool IsActiveState(string state) => state is "Active" or "In Progress" or "Doing" or "Committed";

    public static TimeSummary Summarise(List<StateChange> changes, DateTime now)
    {
        var ordered = changes.OrderBy(c => c.When).ToList();
        var elapsed = TimeSpan.Zero;
        var parts = new WorkParts();
        var everActive = false;

        for (var i = 0; i < ordered.Count; i++)
        {
            if (!IsActiveState(ordered[i].To)) continue;
            everActive = true;
            var start = ordered[i].When;
            var end = i + 1 < ordered.Count ? ordered[i + 1].When : now;
            if (end <= start) continue;
            elapsed += end - start;
            parts += Breakdown(start, end);
        }

        return new TimeSummary
        {
            Changes = ordered, ActiveElapsed = elapsed, ActiveWorking = parts.Net, Parts = parts, WasEverActive = everActive,
            Running = ordered.Count > 0 && IsActiveState(ordered[^1].To),
        };
    }

    /// <summary>The working time between two local moments: inside working hours, less lunch and meetings.</summary>
    public static TimeSpan WorkingTime(DateTime from, DateTime to) => Breakdown(from, to).Net;

    /// <summary>The same figure as <see cref="WorkingTime"/>, with what was taken off kept apart.</summary>
    public static WorkParts Breakdown(DateTime from, DateTime to)
    {
        TimeSpan inHours = TimeSpan.Zero, lunchOff = TimeSpan.Zero, blockedOff = TimeSpan.Zero;
        for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
        {
            var hours = WorkHours.Current;
            if (!hours.Days.Contains(day.DayOfWeek)) continue;
            var start = day + hours.Start;
            var end = day + hours.End;
            if (from > start) start = from;
            if (to < end) end = to;
            if (end <= start) continue;
            inHours += end - start;

            TimeSpan Inside((DateTime Start, DateTime End) block)
            {
                var blockStart = block.Start > start ? block.Start : start;
                var blockEnd = block.End < end ? block.End : end;
                return blockEnd > blockStart ? blockEnd - blockStart : TimeSpan.Zero;
            }

            // Lunch and meetings inside this stretch; joined first so an overlap counts once.
            var blocked = new List<(DateTime Start, DateTime End)>();
            if (hours.LunchMinutes > 0)
            {
                var lunch = (day + hours.LunchStart, (day + hours.LunchStart).AddMinutes(hours.LunchMinutes));
                blocked.Add(lunch);
                lunchOff += Inside(lunch);
            }
            foreach (var meeting in MeetingCalendar.Busy)
            {
                if (meeting.Start >= end) break; // sorted by start
                if (meeting.End > start) blocked.Add(meeting);
            }
            foreach (var block in MeetingCalendar.Merge(blocked)) blockedOff += Inside(block);
        }
        return new WorkParts(inHours, lunchOff, blockedOff - lunchOff);
    }

    /// <summary>"2d 3h 15m" style; days here are full 24-hour days.</summary>
    public static string Format(TimeSpan t)
    {
        if (t < TimeSpan.FromMinutes(1)) return "under 1m";
        var parts = new List<string>();
        if (t.Days > 0) parts.Add($"{t.Days}d");
        if (t.Hours > 0) parts.Add($"{t.Hours}h");
        if (t.Minutes > 0 && t.Days < 10) parts.Add($"{t.Minutes}m");
        return string.Join(" ", parts);
    }

    public static string Hours(TimeSpan t) =>
        t.TotalHours.ToString("0.#", System.Globalization.CultureInfo.InvariantCulture);
}

/// <summary>Which hours of which days count as working time. Saved per user on this PC.</summary>
public sealed record WorkHours(TimeSpan Start, TimeSpan End, IReadOnlySet<DayOfWeek> Days)
{
    public static readonly DayOfWeek[] WeekOrder =
    [
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday,
        DayOfWeek.Saturday, DayOfWeek.Sunday,
    ];

    public static readonly WorkHours Default = new(TimeSpan.FromHours(9), TimeSpan.FromHours(17),
        new HashSet<DayOfWeek>(WeekOrder.Take(5)));

    public static WorkHours Current => AppOptions.Current.Hours;

    /// <summary>When the daily lunch break starts; it is not counted as working time.</summary>
    public TimeSpan LunchStart { get; init; } = TimeSpan.FromHours(12);
    /// <summary>Length of the lunch break in minutes; 0 for none.</summary>
    public int LunchMinutes { get; init; } = 30;

    private TimeSpan LunchEnd => LunchStart + TimeSpan.FromMinutes(LunchMinutes);

    /// <summary>Working hours in a full day, lunch taken off.</summary>
    public double HoursPerDay => (End - Start).TotalHours - LunchMinutes / 60.0;

    public bool HoursValid => Start >= TimeSpan.Zero && End <= TimeSpan.FromHours(24) && End > Start;
    /// <summary>The lunch break has to sit inside the working day and leave some of it over.</summary>
    public bool LunchValid => LunchMinutes == 0 ||
                              (LunchMinutes > 0 && LunchStart >= Start && LunchEnd <= End && LunchEnd - LunchStart < End - Start);
    public bool IsValid => HoursValid && LunchValid && Days.Count > 0;

    /// <summary>"Mon–Fri 09:00–17:00", or the days listed when they are not one run.</summary>
    public string Label
    {
        get
        {
            var on = WeekOrder.Where(Days.Contains).ToList();
            static string Short(DayOfWeek d) => d.ToString()[..3];
            var first = Array.IndexOf(WeekOrder, on[0]);
            var isRun = on.Count > 1 && on.SequenceEqual(WeekOrder.Skip(first).Take(on.Count));
            var days = isRun ? $"{Short(on[0])}–{Short(on[^1])}" : string.Join(", ", on.Select(Short));
            return $"{days} {Time(Start)}–{Time(End)}" +
                   (LunchMinutes > 0 ? $", lunch {Time(LunchStart)}–{Time(LunchEnd)}" : "");
        }
    }

    /// <summary>The days and hours only, without the lunch break.</summary>
    public string HoursLabel
    {
        get
        {
            var label = Label;
            var cut = label.IndexOf(", lunch", StringComparison.Ordinal);
            return cut < 0 ? label : label[..cut];
        }
    }

    public static string Time(TimeSpan t) => $"{(int)t.TotalHours:00}:{t.Minutes:00}";

    /// <summary>Reads "9", "9:30", "09.30" or "0930"; 24:00 is allowed as an end of day.</summary>
    public static bool TryParseTime(string text, out TimeSpan time)
    {
        time = default;
        var t = text.Trim().Replace('.', ':').Replace(',', ':');
        if (!t.Contains(':') && t.Length is 3 or 4 && t.All(char.IsDigit)) t = t[..^2] + ":" + t[^2..];
        var parts = t.Split(':');
        if (parts.Length is < 1 or > 2 || !int.TryParse(parts[0], out var h)) return false;
        var m = 0;
        if (parts.Length == 2 && !int.TryParse(parts[1], out m)) return false;
        if (h < 0 || m < 0 || m > 59 || h > 24 || (h == 24 && m > 0)) return false;
        time = new TimeSpan(h, m, 0);
        return true;
    }
}

/// <summary>The user's options, kept in a small file in their profile.</summary>
public sealed class AppOptions
{
    public WorkHours Hours { get; private set; } = WorkHours.Default;
    public bool Dark { get; private set; }
    /// <summary>True once the first-start question about the calendar link has been shown.</summary>
    public bool CalendarAsked { get; private set; }

    private static AppOptions? _current;
    public static AppOptions Current => _current ??= Load();

    private static string FilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevOpsTaskForge", "options.json");

    private sealed record Stored(string? Start, string? End, string[]? Days, bool Dark, string? Lunch = null, int? LunchMinutes = null,
        bool CalendarAsked = false);

    private static AppOptions Load()
    {
        var options = new AppOptions();
        try
        {
            if (!System.IO.File.Exists(FilePath)) return options;
            var stored = System.Text.Json.JsonSerializer.Deserialize<Stored>(System.IO.File.ReadAllText(FilePath));
            if (stored is null) return options;
            options.Dark = stored.Dark;
            options.CalendarAsked = stored.CalendarAsked;
            if (WorkHours.TryParseTime(stored.Start ?? "", out var start) && WorkHours.TryParseTime(stored.End ?? "", out var end))
            {
                var days = (stored.Days ?? []).Select(d => Enum.TryParse<DayOfWeek>(d, out var day) ? day : (DayOfWeek?)null)
                    .Where(d => d != null).Select(d => d!.Value).ToHashSet();
                var loaded = new WorkHours(start, end, days);
                // Options saved before the lunch break existed get the default: 30 minutes at 12:00.
                if (stored.LunchMinutes is { } minutes && WorkHours.TryParseTime(stored.Lunch ?? "", out var lunch))
                    loaded = loaded with { LunchStart = lunch, LunchMinutes = minutes };
                if (!loaded.LunchValid) loaded = loaded with { LunchMinutes = 0 };
                if (loaded.IsValid) options.Hours = loaded;
            }
        }
        catch (Exception)
        {
            // unreadable file: start with the defaults rather than fail to start
        }
        return options;
    }

    /// <summary>Working hours apply at once; dark mode applies the next time the app starts.</summary>
    public void Save(WorkHours hours, bool dark)
    {
        Hours = hours;
        Dark = dark;
        System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FilePath)!);
        System.IO.File.WriteAllText(FilePath, System.Text.Json.JsonSerializer.Serialize(new Stored(
            WorkHours.Time(hours.Start), WorkHours.Time(hours.End),
            WorkHours.WeekOrder.Where(hours.Days.Contains).Select(d => d.ToString()).ToArray(), dark,
            WorkHours.Time(hours.LunchStart), hours.LunchMinutes, CalendarAsked)));
    }

    /// <summary>Remembers that the calendar question was shown, so it is asked only once.</summary>
    public void MarkCalendarAsked()
    {
        if (CalendarAsked) return;
        CalendarAsked = true;
        try
        {
            Save(Hours, Dark);
        }
        catch (Exception)
        {
            // not saved: the question may come once more
        }
    }
}
