using System.IO;
using System.Text.Json;

namespace AdoMyTasks;

/// <summary>
/// How the list was last left: which list, the sort column and direction, and the filters. Kept in
/// %APPDATA%\DevOpsTaskForge\view.json so the next start looks the same. New installs sort by ID, newest first.
/// </summary>
public sealed class ViewState
{
    public string SortBy { get; set; } = "Id";
    public bool SortDescending { get; set; } = true;
    public bool Others { get; set; }
    public bool ShowClosed { get; set; }
    public bool GroupBySprint { get; set; }
    public string? Project { get; set; }
    public string? State { get; set; }
    public string? Type { get; set; }
    public string? Assignee { get; set; }

    public static string FilePath { get; set; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DevOpsTaskForge", "view.json");

    public static ViewState Load()
    {
        try
        {
            if (File.Exists(FilePath) && JsonSerializer.Deserialize<ViewState>(File.ReadAllText(FilePath)) is { } state)
            {
                if (string.IsNullOrWhiteSpace(state.SortBy)) (state.SortBy, state.SortDescending) = ("Id", true);
                return state;
            }
        }
        catch (Exception)
        {
            // unreadable file: start with the defaults
        }
        return new ViewState();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this));
        }
        catch (Exception)
        {
            // not being able to remember the view must never get in the way of using the list
        }
    }
}
