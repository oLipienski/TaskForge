using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

namespace AdoMyTasks;

public sealed class AdoException(string message, HttpStatusCode status) : Exception(message)
{
    public HttpStatusCode Status { get; } = status;
}

/// <summary>What a work item type allows: its states, transitions, fields and Activity values.</summary>
public sealed class TypeInfo
{
    public static readonly string[] DefaultActivities =
        ["Deployment", "Design", "Development", "Documentation", "Requirements", "Testing"];

    public static readonly TypeInfo Unknown = new();

    public List<string> States { get; init; } = [];
    public Dictionary<string, List<string>> Transitions { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Reference names of the fields on this type; null when it could not be read.</summary>
    public HashSet<string>? Fields { get; init; }
    public List<string> Activities { get; init; } = [.. DefaultActivities];

    public bool HasField(string referenceName) => Fields is null || Fields.Contains(referenceName);
}

public static class F
{
    public const string Title = "System.Title";
    public const string State = "System.State";
    public const string Type = "System.WorkItemType";
    public const string Project = "System.TeamProject";
    public const string Iteration = "System.IterationPath";
    public const string AssignedTo = "System.AssignedTo";
    public const string Priority = "Microsoft.VSTS.Common.Priority";
    public const string Activity = "Microsoft.VSTS.Common.Activity";
    public const string StoryPoints = "Microsoft.VSTS.Scheduling.StoryPoints";
    public const string Original = "Microsoft.VSTS.Scheduling.OriginalEstimate";
    public const string Remaining = "Microsoft.VSTS.Scheduling.RemainingWork";
    public const string Completed = "Microsoft.VSTS.Scheduling.CompletedWork";

    public static readonly string[] All =
        [Title, State, Type, Project, Iteration, AssignedTo, Priority, Activity, StoryPoints, Original, Remaining, Completed];
}

public sealed class AdoClient : IDisposable
{
    private const string Api = "api-version=7.1";
    private readonly HttpClient _http;
    private readonly ConcurrentDictionary<(string, string), Task<TypeInfo>> _types = new();

    public string Org { get; }

    /// <summary>For testing offline mode ("--offline [seconds]"): requests fail as unreachable until this time.</summary>
    public static DateTime? SimulateOutageUntil { get; set; }

    /// <summary>Throws unless Azure DevOps answers. Used to notice that it is back.</summary>
    public Task ProbeAsync() => SendAsync(HttpMethod.Get, "_apis/projects?$top=1&" + Api);

    public AdoClient(string org, string pat)
    {
        Org = org;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"https://dev.azure.com/{Uri.EscapeDataString(org)}/"),
            Timeout = TimeSpan.FromSeconds(45),
        };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Basic", Convert.ToBase64String(Encoding.ASCII.GetBytes(":" + pat)));
        _http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
    }

    /// <summary>Accepts "myorg", "https://dev.azure.com/myorg/..." or "myorg.visualstudio.com".</summary>
    public static string NormalizeOrg(string input)
    {
        var s = input.Trim().TrimEnd('/');
        var i = s.IndexOf("://", StringComparison.Ordinal);
        if (i >= 0) s = s[(i + 3)..];
        if (s.StartsWith("dev.azure.com/", StringComparison.OrdinalIgnoreCase))
            s = s["dev.azure.com/".Length..];
        var slash = s.IndexOf('/');
        if (slash >= 0) s = s[..slash];
        const string vs = ".visualstudio.com";
        if (s.EndsWith(vs, StringComparison.OrdinalIgnoreCase)) s = s[..^vs.Length];
        return s;
    }

    private async Task<JsonElement> SendAsync(HttpMethod method, string path, string? json = null,
        string contentType = "application/json")
    {
        if (SimulateOutageUntil is { } until && DateTime.Now < until)
            throw new AdoException("Could not reach Azure DevOps: simulated outage.", 0);

        for (var attempt = 0; ; attempt++)
        {
            using var req = new HttpRequestMessage(method, path);
            if (json != null)
            {
                req.Content = new StringContent(json, Encoding.UTF8);
                req.Content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
            }

            HttpResponseMessage resp;
            try
            {
                resp = await _http.SendAsync(req);
            }
            catch (HttpRequestException ex)
            {
                throw new AdoException("Could not reach Azure DevOps: " + ex.Message, 0);
            }
            catch (TaskCanceledException)
            {
                throw new AdoException("Azure DevOps did not respond in time.", 0);
            }

            using (resp)
            {
                var body = await resp.Content.ReadAsStringAsync();
                var code = (int)resp.StatusCode;

                // An invalid or expired token gets 401, or a 203/302 pointing at the sign-in page.
                if (code is 401 or 203 or 302)
                    throw new AdoException(
                        "Azure DevOps rejected the token. It may be wrong, expired, or missing the Work Items (Read & write) scope.",
                        resp.StatusCode);

                JsonElement root;
                try
                {
                    using var doc = JsonDocument.Parse(body);
                    root = doc.RootElement.Clone();
                }
                catch (JsonException)
                {
                    throw new AdoException(
                        code == 404
                            ? $"Organisation \"{Org}\" was not found."
                            : $"Unexpected response from Azure DevOps (HTTP {code}).",
                        resp.StatusCode);
                }

                if (resp.IsSuccessStatusCode) return root;

                var message = root.ValueKind == JsonValueKind.Object &&
                              root.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String
                    ? m.GetString()!
                    : $"Azure DevOps returned HTTP {code}.";

                // Some endpoints only exist as preview versions on older API levels.
                if (attempt == 0 && message.Contains("-preview", StringComparison.OrdinalIgnoreCase) &&
                    path.Contains(Api) && !path.Contains(Api + "-preview"))
                {
                    path = path.Replace(Api, Api + "-preview");
                    continue;
                }

                throw new AdoException(message, resp.StatusCode);
            }
        }
    }

    /// <summary>IDs of work items assigned to the token's owner, most recently changed first.</summary>
    /// <summary>
    /// The most recently changed work items assigned to the signed-in user, or (with
    /// <paramref name="others"/>) those assigned to anyone else or to nobody.
    /// </summary>
    public async Task<List<int>> GetMyWorkItemIdsAsync(bool includeClosed, int top = 1000, bool others = false)
    {
        var where = others
            ? "([System.AssignedTo] <> @Me OR [System.AssignedTo] = '')"
            : "[System.AssignedTo] = @Me";
        if (!includeClosed) where += " AND [System.State] NOT IN ('Closed', 'Removed', 'Done')";
        var wiql = $"SELECT [System.Id] FROM WorkItems WHERE {where} ORDER BY [System.ChangedDate] DESC";

        var result = await SendAsync(HttpMethod.Post, $"_apis/wit/wiql?$top={top}&{Api}",
            JsonSerializer.Serialize(new { query = wiql }));

        var ids = new List<int>();
        if (result.TryGetProperty("workItems", out var items))
            foreach (var item in items.EnumerateArray())
                ids.Add(item.GetProperty("id").GetInt32());
        return ids;
    }

    public async Task<List<JsonElement>> GetWorkItemsAsync(IReadOnlyList<int> ids)
    {
        var byId = new Dictionary<int, JsonElement>();
        foreach (var chunk in ids.Chunk(200))
        {
            JsonElement result;
            try
            {
                result = await SendAsync(HttpMethod.Post, $"_apis/wit/workitemsbatch?{Api}",
                    JsonSerializer.Serialize(new { ids = chunk, fields = F.All, errorPolicy = "Omit" }));
            }
            catch (AdoException ex) when (ex.Status == HttpStatusCode.BadRequest)
            {
                // One of the named fields does not exist in this organisation: ask for everything instead.
                result = await SendAsync(HttpMethod.Post, $"_apis/wit/workitemsbatch?{Api}",
                    JsonSerializer.Serialize(new { ids = chunk, errorPolicy = "Omit" }));
            }

            foreach (var item in result.GetProperty("value").EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out var id))
                    byId[id.GetInt32()] = item;
        }

        return ids.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }

    /// <summary>Work items with all fields and their links. Items that cannot be read are left out.</summary>
    public async Task<List<JsonElement>> GetWorkItemsWithRelationsAsync(IReadOnlyList<int> ids)
    {
        var list = new List<JsonElement>();
        foreach (var chunk in ids.Chunk(200))
        {
            var body = new Dictionary<string, object>
            {
                ["ids"] = chunk, ["$expand"] = "Relations", ["errorPolicy"] = "Omit",
            };
            var result = await SendAsync(HttpMethod.Post, $"_apis/wit/workitemsbatch?{Api}",
                JsonSerializer.Serialize(body));
            foreach (var item in result.GetProperty("value").EnumerateArray())
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("id", out _))
                    list.Add(item);
        }
        return list;
    }

    /// <summary>One work item with every field and link.</summary>
    public Task<JsonElement> GetWorkItemAsync(int id) =>
        SendAsync(HttpMethod.Get, $"_apis/wit/workitems/{id}?$expand=all&{Api}");

    /// <summary>Every state change in the item's revision history, oldest first, in local time.</summary>
    public async Task<List<StateChange>> GetStateHistoryAsync(int id)
    {
        const int page = 200;
        var list = new List<StateChange>();
        for (var skip = 0; ; skip += page)
        {
            var result = await SendAsync(HttpMethod.Get, $"_apis/wit/workItems/{id}/updates?$top={page}&$skip={skip}&{Api}");
            var count = 0;
            if (result.TryGetProperty("value", out var updates) && updates.ValueKind == JsonValueKind.Array)
                foreach (var u in updates.EnumerateArray())
                {
                    count++;
                    if (!u.TryGetProperty("fields", out var fields) || fields.ValueKind != JsonValueKind.Object ||
                        !fields.TryGetProperty("System.State", out var state) ||
                        !state.TryGetProperty("newValue", out var to) || to.ValueKind != JsonValueKind.String)
                        continue;

                    // revisedDate is a placeholder (year 9999) on the latest revision, so prefer ChangedDate.
                    var whenText = fields.TryGetProperty("System.ChangedDate", out var cd) &&
                                   cd.TryGetProperty("newValue", out var cdv) && cdv.ValueKind == JsonValueKind.String
                        ? cdv.GetString()
                        : u.TryGetProperty("revisedDate", out var rd) ? rd.GetString() : null;
                    if (!DateTime.TryParse(whenText, System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.RoundtripKind, out var when) || when.Year > 9000)
                        continue;

                    var by = fields.TryGetProperty("System.ChangedBy", out var cb) && cb.TryGetProperty("newValue", out var cbv)
                        ? Wi.Person(cbv)
                        : u.TryGetProperty("revisedBy", out var rb) ? Wi.Person(rb) : "";
                    var from = state.TryGetProperty("oldValue", out var old) && old.ValueKind == JsonValueKind.String
                        ? old.GetString() ?? "" : "";
                    list.Add(new StateChange(when.ToLocalTime(), from, to.GetString() ?? "", by));
                }
            if (count < page) break;
        }
        return list.OrderBy(c => c.When).ToList();
    }

    private const string CommentsApi = "api-version=7.1-preview.4";

    /// <summary>The newest comments (up to 200) of the discussion.</summary>
    public Task<JsonElement> GetCommentsAsync(string project, int id) =>
        SendAsync(HttpMethod.Get,
            $"{Uri.EscapeDataString(project)}/_apis/wit/workItems/{id}/comments?$top=200&$expand=renderedText&order=desc&{CommentsApi}");

    public Task<JsonElement> AddCommentAsync(string project, int id, string plainText)
    {
        var html = WebUtility.HtmlEncode(plainText.Trim()).Replace("\r\n", "\n").Replace("\n", "<br>");
        return SendAsync(HttpMethod.Post,
            $"{Uri.EscapeDataString(project)}/_apis/wit/workItems/{id}/comments?{CommentsApi}",
            JsonSerializer.Serialize(new { text = html }));
    }

    /// <summary>Pull request details; null when the token lacks the Code (Read) scope or it is gone.</summary>
    public async Task<JsonElement?> TryGetPullRequestAsync(string prId)
    {
        try { return await SendAsync(HttpMethod.Get, $"_apis/git/pullrequests/{Uri.EscapeDataString(prId)}?{Api}"); }
        catch (AdoException) { return null; }
    }

    public async Task<JsonElement?> TryGetCommitAsync(string projectId, string repoId, string sha)
    {
        try
        {
            return await SendAsync(HttpMethod.Get,
                $"{Uri.EscapeDataString(projectId)}/_apis/git/repositories/{Uri.EscapeDataString(repoId)}/commits/{Uri.EscapeDataString(sha)}?{Api}");
        }
        catch (AdoException) { return null; }
    }

    /// <summary>True only for addresses inside this organisation, the only place the token may be sent.</summary>
    public bool IsOwnUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps &&
        u.Host.Equals("dev.azure.com", StringComparison.OrdinalIgnoreCase) &&
        u.AbsolutePath.StartsWith("/" + Uri.EscapeDataString(Org) + "/", StringComparison.OrdinalIgnoreCase);

    /// <summary>Downloads an attachment (such as an image pasted into a description) from this organisation.</summary>
    public async Task<byte[]?> TryGetBytesAsync(string url)
    {
        if (!IsOwnUrl(url)) return null;
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Accept.ParseAdd("*/*");
            using var resp = await _http.SendAsync(req);
            return resp.StatusCode == HttpStatusCode.OK ? await resp.Content.ReadAsByteArrayAsync() : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Sends a JSON Patch document and returns the updated work item.</summary>
    public Task<JsonElement> UpdateWorkItemAsync(int id, string jsonPatch) =>
        SendAsync(HttpMethod.Patch, $"_apis/wit/workitems/{id}?{Api}", jsonPatch, "application/json-patch+json");

    /// <summary>Never throws: falls back to <see cref="TypeInfo.Unknown"/> if the type cannot be read.</summary>
    public Task<TypeInfo> GetTypeInfoAsync(string project, string type) =>
        _types.GetOrAdd((project, type), key => LoadTypeInfoAsync(key.Item1, key.Item2));

    private async Task<TypeInfo> LoadTypeInfoAsync(string project, string type)
    {
        var basePath = $"{Uri.EscapeDataString(project)}/_apis/wit/workitemtypes/{Uri.EscapeDataString(type)}";
        JsonElement def;
        try
        {
            def = await SendAsync(HttpMethod.Get, $"{basePath}?{Api}");
        }
        catch (AdoException)
        {
            return TypeInfo.Unknown;
        }

        var states = new List<string>();
        if (def.TryGetProperty("states", out var st) && st.ValueKind == JsonValueKind.Array)
            foreach (var s in st.EnumerateArray())
                if (s.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                    states.Add(name);

        var transitions = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        if (def.TryGetProperty("transitions", out var tr) && tr.ValueKind == JsonValueKind.Object)
            foreach (var from in tr.EnumerateObject())
            {
                if (from.Name.Length == 0 || from.Value.ValueKind != JsonValueKind.Array) continue;
                var targets = new List<string>();
                foreach (var t in from.Value.EnumerateArray())
                    if (t.TryGetProperty("to", out var to) && to.GetString() is { Length: > 0 } target)
                        targets.Add(target);
                transitions[from.Name] = targets;
            }

        HashSet<string>? fields = null;
        if (def.TryGetProperty("fields", out var fl) && fl.ValueKind == JsonValueKind.Array && fl.GetArrayLength() > 0)
        {
            fields = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var f in fl.EnumerateArray())
                if (f.TryGetProperty("referenceName", out var rn) && rn.GetString() is { } refName)
                    fields.Add(refName);
        }

        var activities = new List<string>(TypeInfo.DefaultActivities);
        if (fields is null || fields.Contains(F.Activity))
        {
            try
            {
                var field = await SendAsync(HttpMethod.Get,
                    $"{basePath}/fields/{F.Activity}?$expand=allowedValues&{Api}");
                if (field.TryGetProperty("allowedValues", out var av) && av.ValueKind == JsonValueKind.Array)
                {
                    var allowed = av.EnumerateArray()
                        .Select(v => v.ValueKind == JsonValueKind.String ? v.GetString() : v.ToString())
                        .Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).ToList();
                    if (allowed.Count > 0) activities = allowed;
                }
            }
            catch (AdoException)
            {
                // keep the defaults
            }
        }

        return new TypeInfo { States = states, Transitions = transitions, Fields = fields, Activities = activities };
    }

    public void Dispose() => _http.Dispose();
}
