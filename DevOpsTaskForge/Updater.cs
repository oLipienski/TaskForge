using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace AdoMyTasks;

/// <summary>A newer release found on GitHub, with the download that matches this build.</summary>
public sealed record UpdateInfo(Version Version, string AssetName, string DownloadUrl, long Size, string? Sha256, string PageUrl)
{
    /// <summary>What changed in each release newer than this build, newest first (from the releases' notes).</summary>
    public IReadOnlyList<ReleaseNotes> Notes { get; init; } = [];
}

/// <summary>One release's changelog, as written in its notes on GitHub.</summary>
public sealed record ReleaseNotes(Version Version, string Text);

/// <summary>
/// Updates the app from the project's GitHub releases: finds the latest release, downloads the exe
/// that matches this build, swaps it in for the running one and restarts. Sends nothing about the
/// user; the only requests are to GitHub.
/// </summary>
public static class Updater
{
    private const string Repo = "oLipienski/TaskForge";
    public const string ReleasesPage = "https://github.com/" + Repo + "/releases";
    private const string DownloadPrefix = "https://github.com/" + Repo + "/releases/download/";

#if SELF_CONTAINED
    private const bool SelfContained = true;
#else
    private const bool SelfContained = false;
#endif

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("DevOpsTaskForge-updater");
        http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return http;
    }

    public static Version Current { get; } = Normalise(Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0));

    /// <summary>Four numbers always, so 1.1 and 1.1.0.0 compare as equal.</summary>
    public static Version Normalise(Version v) =>
        new(Math.Max(v.Major, 0), Math.Max(v.Minor, 0), Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    /// <summary>The latest release if it is newer than this build, otherwise null. Throws when GitHub cannot be asked.</summary>
    public static async Task<UpdateInfo?> CheckAsync(Version? pretendCurrent = null)
    {
        JsonElement release;
        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            using var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases/latest", cancel.Token);
            if (response.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no releases yet
            if (!response.IsSuccessStatusCode)
                throw new InvalidOperationException($"GitHub answered {(int)response.StatusCode} {response.ReasonPhrase}.");
            using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel.Token));
            release = doc.RootElement.Clone();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            throw new InvalidOperationException("Could not reach GitHub to check for updates: " + ex.Message);
        }

        var tag = release.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
        if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed)) return null;
        var latest = Normalise(parsed);
        if (latest <= (pretendCurrent ?? Current)) return null;

        // The same kind of build as this one: with or without its own copy of .NET.
        if (release.TryGetProperty("assets", out var assets))
            foreach (var asset in assets.EnumerateArray())
            {
                var name = asset.GetProperty("name").GetString() ?? "";
                if (!name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                if (name.Contains("needs-dotnet", StringComparison.OrdinalIgnoreCase) == SelfContained) continue;
                var url = asset.GetProperty("browser_download_url").GetString() ?? "";
                if (!url.StartsWith(DownloadPrefix, StringComparison.Ordinal)) continue;
                var digest = asset.TryGetProperty("digest", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null;
                return new UpdateInfo(latest, name, url, asset.GetProperty("size").GetInt64(),
                    digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..] : null,
                    release.TryGetProperty("html_url", out var page) ? page.GetString() ?? ReleasesPage : ReleasesPage)
                {
                    Notes = await NotesSinceAsync(pretendCurrent ?? Current, latest, release),
                };
            }

        throw new InvalidOperationException($"Version {latest} is out, but it has no download for this kind of build. Get it from {ReleasesPage}.");
    }

    /// <summary>
    /// The changelog of every release after <paramref name="current"/>, newest first. Someone several
    /// versions behind sees all of them. If the list of releases cannot be read, only the latest one's.
    /// </summary>
    private static async Task<IReadOnlyList<ReleaseNotes>> NotesSinceAsync(Version current, Version latest, JsonElement latestRelease)
    {
        var notes = new List<ReleaseNotes>();
        void Add(JsonElement release)
        {
            var tag = release.TryGetProperty("tag_name", out var t) ? t.GetString() ?? "" : "";
            if (!Version.TryParse(tag.TrimStart('v', 'V'), out var parsed)) return;
            var version = Normalise(parsed);
            if (version <= current || version > latest || notes.Any(n => n.Version == version)) return;
            if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) return;
            var text = CleanNotes(release.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() ?? "" : "");
            if (text.Length > 0) notes.Add(new ReleaseNotes(version, text));
        }

        try
        {
            using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            using var response = await Http.GetAsync($"https://api.github.com/repos/{Repo}/releases?per_page=30", cancel.Token);
            if (response.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancel.Token));
                foreach (var release in doc.RootElement.EnumerateArray()) Add(release);
            }
        }
        catch (Exception)
        {
            // the latest release's own notes below are enough to show something
        }
        Add(latestRelease);
        return notes.OrderByDescending(n => n.Version).ToList();
    }

    /// <summary>The "What's changed" part of a release's notes, without the heading and the Downloads section.</summary>
    public static string CleanNotes(string body)
    {
        var lines = body.Replace("\r", "").Split('\n').ToList();
        var downloads = lines.FindIndex(l => l.TrimStart('#', ' ').StartsWith("Downloads", StringComparison.OrdinalIgnoreCase) && l.StartsWith('#'));
        if (downloads >= 0) lines = lines.Take(downloads).ToList();
        lines.RemoveAll(l => l.StartsWith('#') && l.TrimStart('#', ' ').StartsWith("What's changed", StringComparison.OrdinalIgnoreCase));
        return string.Join('\n', lines).Trim();
    }

    /// <summary>Downloads the update, puts it in place of the running exe and starts it. The caller then closes the app.</summary>
    public static async Task InstallAndRestartAsync(UpdateInfo update, IProgress<double>? progress = null)
    {
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("Could not tell where the app is running from.");
        await DownloadAndSwapAsync(update, exe, progress);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = false });
    }

    /// <summary>
    /// Downloads to a file beside <paramref name="exePath"/>, checks it, then swaps: the current exe is
    /// renamed to ".old" (Windows allows that while it runs) and the new one takes its name.
    /// </summary>
    public static async Task DownloadAndSwapAsync(UpdateInfo update, string exePath, IProgress<double>? progress = null)
    {
        if (!update.DownloadUrl.StartsWith(DownloadPrefix, StringComparison.Ordinal))
            throw new InvalidOperationException("The update does not come from the project's GitHub releases.");

        var incoming = exePath + ".new";
        var old = exePath + ".old";
        try
        {
            using (var response = await Http.GetAsync(update.DownloadUrl, HttpCompletionOption.ResponseHeadersRead))
            {
                if (!response.IsSuccessStatusCode)
                    throw new InvalidOperationException($"The download answered {(int)response.StatusCode} {response.ReasonPhrase}.");
                await using var source = await response.Content.ReadAsStreamAsync();
                await using var target = new FileStream(incoming, FileMode.Create, FileAccess.Write, FileShare.None);
                var buffer = new byte[81920];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer)) > 0)
                {
                    await target.WriteAsync(buffer.AsMemory(0, read));
                    done += read;
                    if (update.Size > 0) progress?.Report(Math.Min(1.0, (double)done / update.Size));
                }
            }

            // The file has to be exactly what the release lists before it replaces anything.
            var length = new FileInfo(incoming).Length;
            if (update.Size > 0 && length != update.Size)
                throw new InvalidOperationException("The download is incomplete. Try again.");
            if (update.Sha256 is not null)
            {
                await using var check = File.OpenRead(incoming);
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(check));
                if (!hash.Equals(update.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The download does not match the release's checksum, so it was not installed.");
            }

            if (File.Exists(old)) File.Delete(old);
            File.Move(exePath, old);
            try
            {
                File.Move(incoming, exePath);
            }
            catch
            {
                File.Move(old, exePath); // put the running version back
                throw;
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            TryDelete(incoming);
            throw new InvalidOperationException("The download failed: " + ex.Message);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
        {
            TryDelete(incoming);
            throw new InvalidOperationException(
                $"The app could not replace itself in its folder ({ex.Message}) Download the new version from {ReleasesPage} instead.");
        }
        catch
        {
            TryDelete(incoming);
            throw;
        }
    }

    /// <summary>Removes the previous version left behind by an update. It can stay locked for a moment after the restart.</summary>
    public static async Task CleanUpAsync()
    {
        if (Environment.ProcessPath is not { } exe) return;
        foreach (var leftover in new[] { exe + ".old", exe + ".new" })
            for (var attempt = 0; attempt < 5 && File.Exists(leftover); attempt++)
            {
                if (TryDelete(leftover)) break;
                await Task.Delay(2000);
            }
    }

    private static bool TryDelete(string path)
    {
        try
        {
            File.Delete(path);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
