using System.IO;
using System.Text.Json;

namespace AdoMyTasks;

/// <summary>
/// A note kept for every work item that has been Active: how its worked hours were reached (time
/// inside working hours, less lunch and meetings). Kept in a file in the user's profile and never
/// sent to Azure DevOps.
/// </summary>
public static class Annotations
{
    /// <summary>One saved note. Times are in minutes.</summary>
    public sealed record Entry(string Key, DateTime SavedAt, double InHours, double Lunch, double Meetings, string Text);

    private static Dictionary<string, Entry>? _all;

    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevOpsTaskForge", "annotations.json");

    private static Dictionary<string, Entry> All
    {
        get
        {
            if (_all is not null) return _all;
            try
            {
                if (File.Exists(FilePath))
                    _all = JsonSerializer.Deserialize<Dictionary<string, Entry>>(File.ReadAllText(FilePath));
            }
            catch (Exception)
            {
                // unreadable file: start again rather than fail
            }
            return _all ??= new Dictionary<string, Entry>();
        }
    }

    /// <summary>For tests: forget what is in memory so the file is read again.</summary>
    public static void Reload() => _all = null;

    private static string Id(string org, int id) => $"{org.ToLowerInvariant()}/{id}";

    public static Entry? Get(string org, int id) => All.GetValueOrDefault(Id(org, id));

    /// <summary>
    /// Saves the note for a work item and returns the summary to show, with the note attached.
    /// A finished item keeps meeting time already recorded: published calendars only reach back so
    /// far, so a later reading can find fewer meetings than there were.
    /// </summary>
    public static TimeSummary Record(string org, int id, TimeSummary summary)
    {
        if (!summary.WasEverActive) return summary;

        // Changes when the item is worked on again or the working hours are edited.
        var key = $"{summary.Changes.Count}|{(summary.Changes.Count > 0 ? summary.Changes[^1].When.Ticks : 0)}|{WorkHours.Current.Label}";
        var saved = Get(org, id);
        if (saved is not null && saved.Key == key && !summary.Running &&
            saved.Meetings > summary.Parts.Meetings.TotalMinutes + 0.5)
        {
            var parts = new WorkParts(TimeSpan.FromMinutes(saved.InHours), TimeSpan.FromMinutes(saved.Lunch),
                TimeSpan.FromMinutes(saved.Meetings));
            return summary.With(parts, saved.Text, saved.SavedAt);
        }

        var text = TimeTracking.ComposeBreakdown(summary);
        if (saved is not null && saved.Key == key && saved.Text == text)
            return summary.With(summary.Parts, saved.Text, saved.SavedAt);

        var entry = new Entry(key, DateTime.Now, summary.Parts.InHours.TotalMinutes, summary.Parts.Lunch.TotalMinutes,
            summary.Parts.Meetings.TotalMinutes, text);
        All[Id(org, id)] = entry;
        Save();
        return summary.With(summary.Parts, text, entry.SavedAt);
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(All, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception)
        {
            // the note still shows this session; it is tried again at the next change
        }
    }
}
