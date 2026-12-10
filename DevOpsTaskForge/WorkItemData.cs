using AdoMyTasks.Theming;
using System.Globalization;
using System.Text.Json;
using System.Windows.Media;

namespace AdoMyTasks;

/// <summary>Helpers for reading values out of a work item's JSON.</summary>
public static class Wi
{
    public static string Str(JsonElement fields, string name) =>
        fields.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() ?? "" : "";

    public static double? Num(JsonElement fields, string name) =>
        fields.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetDouble() : null;

    public static string NumText(JsonElement fields, string name) =>
        Num(fields, name)?.ToString("0.##", CultureInfo.InvariantCulture) ?? "";

    /// <summary>Display name of an identity field such as Assigned To.</summary>
    public static string Person(JsonElement fields, string name)
    {
        if (!fields.TryGetProperty(name, out var v)) return "";
        return Person(v);
    }

    public static string Person(JsonElement v)
    {
        if (v.ValueKind == JsonValueKind.Object)
            return v.TryGetProperty("displayName", out var d) ? d.GetString() ?? "" : "";
        if (v.ValueKind != JsonValueKind.String) return "";
        var s = v.GetString() ?? "";
        var lt = s.IndexOf('<');
        return lt > 0 ? s[..lt].Trim() : s;
    }

    public static string Date(JsonElement obj, string name)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String) return "";
        return DateTime.TryParse(v.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d)
            ? d.ToLocalTime().ToString("d MMM yyyy HH:mm")
            : "";
    }

    public static bool IsFinished(string state) =>
        state is "Closed" or "Done" or "Removed" or "Completed" or "Cut";

    public static Brush StateBrush(string state) => Frozen(state switch
    {
        "New" or "To Do" or "Proposed" or "Design" => "#B2B2B2",
        "Resolved" or "Ready" or "In Review" => "#FF9D00",
        "Closed" or "Done" or "Completed" => "#339933",
        "Removed" or "Cut" => "#D0D0D0",
        _ => "#007ACC",
    });

    public static Brush TypeBrush(string type) => Frozen(type switch
    {
        "Bug" => "#CC293D",
        "Task" => "#F2CB1D",
        "User Story" or "Product Backlog Item" or "Requirement" => "#009CCC",
        "Feature" => "#773B93",
        "Epic" => "#FF7B00",
        "Issue" or "Impediment" => "#B4009E",
        "Test Case" or "Test Plan" or "Test Suite" => "#004B50",
        _ => "#8C96A3",
    });

    public static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush(Theme.Map(hex));
        b.Freeze();
        return b;
    }
}

public enum LinkKind { Parent, Child, Predecessor, Successor, Related, Other }

/// <summary>A link from one work item to another.</summary>
public sealed record WorkLink(LinkKind Kind, string Label, int TargetId);

/// <summary>A link to a branch, commit, pull request or build (the "Development" section).</summary>
public sealed class DevLink
{
    public string Kind { get; init; } = "";
    public string Text { get; set; } = "";
    public string? Detail { get; set; }
    public string? Url { get; init; }
    public string? ProjectId { get; init; }
    public string? RepoId { get; init; }
    public string? Key { get; init; }
}

public static class Relations
{
    public static (List<WorkLink> Work, List<DevLink> Dev) Parse(JsonElement item, string org, string project)
    {
        var work = new List<WorkLink>();
        var dev = new List<DevLink>();
        if (!item.TryGetProperty("relations", out var rels) || rels.ValueKind != JsonValueKind.Array)
            return (work, dev);

        foreach (var r in rels.EnumerateArray())
        {
            var rel = r.TryGetProperty("rel", out var rv) ? rv.GetString() ?? "" : "";
            var url = r.TryGetProperty("url", out var uv) ? uv.GetString() ?? "" : "";
            var name = r.TryGetProperty("attributes", out var a) && a.ValueKind == JsonValueKind.Object &&
                       a.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                ? n.GetString() ?? "" : "";

            if (rel == "ArtifactLink")
            {
                if (ParseArtifact(url, name, org, project) is { } d) dev.Add(d);
                continue;
            }
            if (rel is "AttachedFile" or "Hyperlink") continue;

            var slash = url.LastIndexOf('/');
            if (slash < 0 || !url.Contains("/workItems/", StringComparison.OrdinalIgnoreCase) ||
                !int.TryParse(url[(slash + 1)..], out var target)) continue;

            var kind = rel switch
            {
                "System.LinkTypes.Hierarchy-Reverse" => LinkKind.Parent,
                "System.LinkTypes.Hierarchy-Forward" => LinkKind.Child,
                "System.LinkTypes.Dependency-Reverse" => LinkKind.Predecessor,
                "System.LinkTypes.Dependency-Forward" => LinkKind.Successor,
                "System.LinkTypes.Related" => LinkKind.Related,
                _ => LinkKind.Other,
            };
            work.Add(new WorkLink(kind, name.Length > 0 ? name : kind.ToString(), target));
        }
        return (work, dev);
    }

    private static DevLink? ParseArtifact(string url, string name, string org, string project)
    {
        const string prefix = "vstfs:///";
        var decoded = Uri.UnescapeDataString(url);
        if (!decoded.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return null;
        var parts = decoded[prefix.Length..].Split('/', 3);
        if (parts.Length < 3) return null;
        var (tool, type, rest) = (parts[0], parts[1], parts[2]);
        var root = $"https://dev.azure.com/{Uri.EscapeDataString(org)}";

        if (tool.Equals("Git", StringComparison.OrdinalIgnoreCase))
        {
            var p = rest.Split('/', 3);
            if (p.Length < 3) return null;
            var (projectId, repoId, key) = (p[0], p[1], p[2]);
            var repo = $"{root}/{projectId}/_git/{repoId}";
            switch (type.ToLowerInvariant())
            {
                case "pullrequestid":
                    return new DevLink
                    {
                        Kind = "Pull request", Text = "Pull request " + key, Url = $"{repo}/pullrequest/{key}",
                        ProjectId = projectId, RepoId = repoId, Key = key,
                    };
                case "commit":
                    return new DevLink
                    {
                        Kind = "Commit", Text = "Commit " + (key.Length > 8 ? key[..8] : key),
                        Url = $"{repo}/commit/{key}", ProjectId = projectId, RepoId = repoId, Key = key,
                    };
                case "ref":
                    var isTag = key.StartsWith("GT", StringComparison.Ordinal);
                    var refName = key.Length > 2 ? key[2..] : key;
                    return new DevLink
                    {
                        Kind = isTag ? "Tag" : "Branch", Text = refName,
                        Url = $"{repo}?version={(isTag ? "GT" : "GB")}{Uri.EscapeDataString(refName)}",
                    };
            }
        }

        if (tool.Equals("Build", StringComparison.OrdinalIgnoreCase) && int.TryParse(rest, out var buildId))
            return new DevLink
            {
                Kind = name.Length > 0 ? name : "Build", Text = "Build " + buildId,
                Url = $"{root}/{Uri.EscapeDataString(project)}/_build/results?buildId={buildId}",
            };

        // Anything else (GitHub links, releases, wiki pages…): show what it is, without a link.
        return new DevLink { Kind = name.Length > 0 ? name : $"{tool} {type}", Text = name.Length > 0 ? name : type };
    }
}
