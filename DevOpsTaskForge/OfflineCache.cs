using System.IO;
using System.Text.Json;

namespace AdoMyTasks;

/// <summary>
/// The last list that loaded from Azure DevOps, kept in %APPDATA%\DevOpsTaskForge\offline so it can be
/// shown, read-only, when Azure DevOps cannot be reached. One file per organisation and list.
/// </summary>
public static class OfflineCache
{
    public sealed class TypeDto
    {
        public string Project { get; set; } = "";
        public string Type { get; set; } = "";
        public List<string> States { get; set; } = [];
        public Dictionary<string, List<string>> Transitions { get; set; } = [];
        public List<string>? Fields { get; set; }
        public List<string> Activities { get; set; } = [];
    }

    public sealed class Snapshot
    {
        public DateTime SavedAt { get; set; }
        public bool IncludesClosed { get; set; }
        public bool Truncated { get; set; }
        public List<JsonElement> Items { get; set; } = [];
        public List<TypeDto> Types { get; set; } = [];

        public TypeInfo TypeFor(string project, string type)
        {
            var t = Types.FirstOrDefault(x => x.Project == project && x.Type == type);
            if (t is null) return TypeInfo.Unknown;
            return new TypeInfo
            {
                States = t.States,
                Transitions = new Dictionary<string, List<string>>(t.Transitions, StringComparer.OrdinalIgnoreCase),
                Fields = t.Fields is null ? null : new HashSet<string>(t.Fields, StringComparer.OrdinalIgnoreCase),
                Activities = t.Activities,
            };
        }
    }

    public static string Folder { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevOpsTaskForge", "offline");

    private static string FileFor(string org, bool others)
    {
        var safe = string.Concat(org.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '_'));
        return Path.Combine(Folder, $"{safe}-{(others ? "others" : "mine")}.json");
    }

    /// <summary>Never throws: a list that cannot be saved only means no offline copy.</summary>
    public static void Save(string org, bool others, bool includesClosed, bool truncated,
        IReadOnlyList<JsonElement> items, IEnumerable<(string Project, string Type, TypeInfo Info)> types)
    {
        try
        {
            var snapshot = new Snapshot
            {
                SavedAt = DateTime.Now,
                IncludesClosed = includesClosed,
                Truncated = truncated,
                Items = [.. items],
                Types = [.. types.Select(t => new TypeDto
                {
                    Project = t.Project, Type = t.Type, States = t.Info.States,
                    Transitions = new Dictionary<string, List<string>>(t.Info.Transitions),
                    Fields = t.Info.Fields?.ToList(), Activities = t.Info.Activities,
                })],
            };
            Directory.CreateDirectory(Folder);
            var file = FileFor(org, others);
            File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(snapshot));
            File.Move(file + ".tmp", file, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
        }
    }

    public static Snapshot? Load(string org, bool others)
    {
        try
        {
            var file = FileFor(org, others);
            return File.Exists(file) ? JsonSerializer.Deserialize<Snapshot>(File.ReadAllText(file)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
