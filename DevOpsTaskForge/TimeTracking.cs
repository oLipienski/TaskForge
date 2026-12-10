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
    public bool WasEverActive { get; init; }
    /// <summary>True when the item is in an active state right now, so the totals are still growing.</summary>
    public bool Running { get; init; }
}

public static class TimeTracking
{
    /// <summary>The user's working hours (Options…), used for the "working time" figure. Local time.</summary>
    public static string WorkingHoursLabel => WorkHours.Current.Label;

    /// <summary>States that count as "being worked on" across the standard process templates.</summary>
    public static bool IsActiveState(string state) => state is "Active" or "In Progress" or "Doing" or "Committed";

    public static TimeSummary Summarise(List<StateChange> changes, DateTime now)
    {
        var ordered = changes.OrderBy(c => c.When).ToList();
        TimeSpan elapsed = TimeSpan.Zero, working = TimeSpan.Zero;
        var everActive = false;

        for (var i = 0; i < ordered.Count; i++)
        {
            if (!IsActiveState(ordered[i].To)) continue;
            everActive = true;
            var start = ordered[i].When;
            var end = i + 1 < ordered.Count ? ordered[i + 1].When : now;
            if (end <= start) continue;
            elapsed += end - start;
            working += WorkingTime(start, end);
        }

        return new TimeSummary
        {
            Changes = ordered, ActiveElapsed = elapsed, ActiveWorking = working, WasEverActive = everActive,
            Running = ordered.Count > 0 && IsActiveState(ordered[^1].To),
        };
    }

    /// <summary>The time between two local moments that falls on weekdays inside working hours.</summary>
    public static TimeSpan WorkingTime(DateTime from, DateTime to)
    {
        var total = TimeSpan.Zero;
        for (var day = from.Date; day <= to.Date; day = day.AddDays(1))
        {
            var hours = WorkHours.Current;
            if (!hours.Days.Contains(day.DayOfWeek)) continue;
            var start = day + hours.Start;
            var end = day + hours.End;
            if (from > start) start = from;
            if (to < end) end = to;
            if (end > start) total += end - start;
        }
        return total;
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

    public double HoursPerDay => (End - Start).TotalHours;
    public bool IsValid => Start >= TimeSpan.Zero && End <= TimeSpan.FromHours(24) && End > Start && Days.Count > 0;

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
            return $"{days} {Time(Start)}–{Time(End)}";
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

    private static AppOptions? _current;
    public static AppOptions Current => _current ??= Load();

    private static string FilePath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevOpsTaskForge", "options.json");

    private sealed record Stored(string? Start, string? End, string[]? Days, bool Dark);

    private static AppOptions Load()
    {
        var options = new AppOptions();
        try
        {
            if (!System.IO.File.Exists(FilePath)) return options;
            var stored = System.Text.Json.JsonSerializer.Deserialize<Stored>(System.IO.File.ReadAllText(FilePath));
            if (stored is null) return options;
            options.Dark = stored.Dark;
            if (WorkHours.TryParseTime(stored.Start ?? "", out var start) && WorkHours.TryParseTime(stored.End ?? "", out var end))
            {
                var days = (stored.Days ?? []).Select(d => Enum.TryParse<DayOfWeek>(d, out var day) ? day : (DayOfWeek?)null)
                    .Where(d => d != null).Select(d => d!.Value).ToHashSet();
                var loaded = new WorkHours(start, end, days);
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
            WorkHours.WeekOrder.Where(hours.Days.Contains).Select(d => d.ToString()).ToArray(), dark)));
    }
}
