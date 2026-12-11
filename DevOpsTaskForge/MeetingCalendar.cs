using System.Net.Http;
using Ical.Net;
using Ical.Net.CalendarComponents;
using Ical.Net.DataTypes;

namespace AdoMyTasks;

/// <summary>
/// Meeting times read from a published calendar link (an .ics feed, such as the one Outlook on
/// the web gives under "Publish a calendar"). Only start and end times are kept; titles are never
/// stored or shown.
/// </summary>
public static class MeetingCalendar
{
    /// <summary>How far back meetings are read. Outlook decides how much history the link really holds.</summary>
    private static readonly TimeSpan Lookback = TimeSpan.FromDays(730);
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(15);
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    private static List<(DateTime Start, DateTime End)> _busy = [];
    private static DateTime _loadedAt = DateTime.MinValue;
    private static string? _loadedFrom;

    /// <summary>Busy stretches in local time, merged and sorted. Empty when no link is set or it failed.</summary>
    public static IReadOnlyList<(DateTime Start, DateTime End)> Busy => _busy;

    public static bool IsConfigured => CredentialStore.LoadCalendarUrl() is not null;
    /// <summary>Why the last load failed, or null when it worked (or no link is set).</summary>
    public static string? LastError { get; private set; }
    public static DateTime? LoadedAt => _loadedAt == DateTime.MinValue ? null : _loadedAt;

    /// <summary>One line for the Options dialog and tooltips.</summary>
    public static string Status =>
        !IsConfigured ? "No calendar link set, so meetings are not taken off."
        : LastError is not null ? "The calendar could not be read: " + LastError
        : LoadedAt is { } at ? $"{_busy.Count} meeting{(_busy.Count == 1 ? "" : "s")} read from your calendar at {at:HH:mm}."
        : "The calendar has not been read yet.";

    /// <summary>
    /// Makes sure the meetings are loaded and reasonably fresh. Never throws: on failure the old
    /// meetings (if any) stay in use and <see cref="LastError"/> says why.
    /// </summary>
    public static async Task EnsureLoadedAsync(bool force = false)
    {
        var url = CredentialStore.LoadCalendarUrl();
        if (url is null)
        {
            _busy = [];
            _loadedAt = DateTime.MinValue;
            _loadedFrom = null;
            LastError = null;
            return;
        }
        if (!force && url == _loadedFrom && LastError is null && DateTime.Now - _loadedAt < MaxAge) return;

        try
        {
            var busy = await DownloadAsync(url);
            _busy = busy;
            _loadedAt = DateTime.Now;
            _loadedFrom = url;
            LastError = null;
        }
        catch (Exception ex)
        {
            if (url != _loadedFrom) _busy = [];
            LastError = ex.Message;
        }
    }

    /// <summary>Downloads and reads a calendar link. Throws with a readable message when it cannot.</summary>
    public static async Task<List<(DateTime Start, DateTime End)>> DownloadAsync(string url)
    {
        if (!TryNormaliseUrl(url, out var uri))
            throw new InvalidOperationException("That is not a calendar link. It should start with https:// and usually ends in .ics.");

        string text;
        try
        {
            using var response = await Http.GetAsync(uri);
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"The calendar link answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            text = await response.Content.ReadAsStringAsync();
        }
        catch (HttpRequestException ex)
        {
            throw new InvalidOperationException("Could not reach the calendar link: " + ex.Message);
        }
        catch (TaskCanceledException)
        {
            throw new InvalidOperationException("The calendar link did not answer in time.");
        }

        if (!text.Contains("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("The link did not return a calendar. Use the ICS link from \"Publish a calendar\", not the HTML one.");
        return Parse(text, DateTime.Now - Lookback, DateTime.Now.AddDays(1));
    }

    /// <summary>webcal:// is the same thing as https://; anything else that is not https is refused.</summary>
    public static bool TryNormaliseUrl(string text, out Uri uri)
    {
        var t = text.Trim();
        if (t.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase)) t = "https://" + t["webcal://".Length..];
        return Uri.TryCreate(t, UriKind.Absolute, out uri!) && uri.Scheme == Uri.UriSchemeHttps;
    }

    /// <summary>
    /// The busy stretches between two local moments: timed events that show as busy, tentative or out of office.
    /// Left out: all-day events, cancelled ones, and anything marked free or working elsewhere.
    /// </summary>
    public static List<(DateTime Start, DateTime End)> Parse(string ics, DateTime fromLocal, DateTime toLocal)
    {
        Calendar calendar;
        try
        {
            calendar = Calendar.Load(ics) ?? throw new InvalidOperationException("The calendar is empty.");
        }
        catch (Exception ex) when (ex is not InvalidOperationException)
        {
            throw new InvalidOperationException("The calendar could not be understood: " + ex.Message);
        }

        var fromUtc = fromLocal.ToUniversalTime();
        var toUtc = toLocal.ToUniversalTime();
        var found = new List<(DateTime Start, DateTime End)>();
        foreach (var occurrence in calendar.GetOccurrences(new CalDateTime(fromUtc, "UTC"))
                     .TakeWhile(o => o.Period.StartTime.AsUtc < toUtc))
        {
            if (occurrence.Source is not CalendarEvent meeting || !CountsAsBusy(meeting)) continue;
            if (!occurrence.Period.StartTime.HasTime) continue; // all-day
            var start = occurrence.Period.StartTime.AsUtc;
            var end = occurrence.Period.EffectiveEndTime?.AsUtc ?? start;
            if (end <= start || end - start >= TimeSpan.FromHours(24)) continue;
            found.Add((start.ToLocalTime(), end.ToLocalTime()));
        }
        return Merge(found);
    }

    private static bool CountsAsBusy(CalendarEvent meeting)
    {
        if (meeting.IsAllDay) return false;
        if (string.Equals(meeting.Status, "CANCELLED", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(meeting.Transparency, "TRANSPARENT", StringComparison.OrdinalIgnoreCase)) return false;
        // Outlook's own marker is more precise than the standard one: FREE, TENTATIVE, BUSY, OOF, WORKINGELSEWHERE.
        var outlook = meeting.Properties.FirstOrDefault(p =>
            string.Equals(p.Name, "X-MICROSOFT-CDO-BUSYSTATUS", StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
        // Tentative counts: an invitation nobody answered shows as tentative, and is usually still attended.
        return outlook is null || outlook.Equals("BUSY", StringComparison.OrdinalIgnoreCase) ||
               outlook.Equals("TENTATIVE", StringComparison.OrdinalIgnoreCase) ||
               outlook.Equals("OOF", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Sorts the stretches and joins the ones that touch or overlap, so no minute counts twice.</summary>
    public static List<(DateTime Start, DateTime End)> Merge(IEnumerable<(DateTime Start, DateTime End)> stretches)
    {
        var merged = new List<(DateTime Start, DateTime End)>();
        foreach (var s in stretches.Where(s => s.End > s.Start).OrderBy(s => s.Start))
        {
            if (merged.Count > 0 && s.Start <= merged[^1].End)
                merged[^1] = (merged[^1].Start, s.End > merged[^1].End ? s.End : merged[^1].End);
            else
                merged.Add(s);
        }
        return merged;
    }

    /// <summary>For tests and previews: use these stretches as the meetings.</summary>
    public static void Use(List<(DateTime Start, DateTime End)> busy) => _busy = Merge(busy);
}
