using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Reflection;
using System.Text.Json;
using Atoll.Models;

namespace Atoll.Services;

public sealed record AppUpdate(string Version, string ZipUrl, IReadOnlyList<string> Notes);

public static class UpdateService
{
    private static readonly SemaphoreSlim CheckGate = new(1, 1);

    public static IReadOnlyList<string> SessionNotes { get; private set; } = [];
    public static AppUpdate? Available { get; private set; }
    public static event EventHandler? AvailableChanged;

    public const string GitHubRepo = "makanafendi/atoll";

    public static string CurrentVersion =>
        Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";

    public static async Task<AppUpdate?> CheckForUpdateAsync()
    {
        if (string.IsNullOrWhiteSpace(GitHubRepo)) return Available;
        await CheckGate.WaitAsync();
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Atoll");
            http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            var json = await http.GetStringAsync($"https://api.github.com/repos/{GitHubRepo}/releases/latest");
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            var tag = root.TryGetProperty("tag_name", out var tagEl) ? tagEl.GetString() : null;
            if (string.IsNullOrWhiteSpace(tag) || !IsNewer(tag, CurrentVersion))
                return Available;

            string? zipUrl = null;
            if (root.TryGetProperty("assets", out var assets))
            {
                foreach (var asset in assets.EnumerateArray())
                {
                    var name = asset.GetProperty("name").GetString() ?? "";
                    if (!name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) continue;
                    if (name.Contains("win-x64", StringComparison.OrdinalIgnoreCase) || zipUrl is null)
                        zipUrl = asset.GetProperty("browser_download_url").GetString();
                }
            }
            if (string.IsNullOrWhiteSpace(zipUrl)) return Available;

            var version = tag.Trim().TrimStart('v', 'V');
            if (string.Equals(Available?.Version, version, StringComparison.OrdinalIgnoreCase))
                return Available;

            var notes = new List<string>();
            if (root.TryGetProperty("body", out var body) && body.GetString() is string text)
            {
                notes.AddRange(text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(line => line.TrimStart('-', '*', ' ').Trim())
                    .Where(line => line.Length > 0)
                    .Take(4));
            }

            Available = new AppUpdate(version, zipUrl, notes);
            AvailableChanged?.Invoke(null, EventArgs.Empty);
            return Available;
        }
        catch
        {
            return Available;
        }
        finally
        {
            CheckGate.Release();
        }
    }

    public static async Task<bool> DownloadAndApplyAsync()
    {
        var update = Available;
        if (update is null) return false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Atoll");
            var work = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Atoll", "updates", "github");
            Directory.CreateDirectory(work);
            var zipPath = Path.Combine(work, "Atoll.zip");
            var package = Path.Combine(work, "package");
            if (Directory.Exists(package)) Directory.Delete(package, true);
            await using (var stream = await http.GetStreamAsync(update.ZipUrl))
            await using (var file = File.Create(zipPath))
                await stream.CopyToAsync(file);
            ZipFile.ExtractToDirectory(zipPath, package);
            return TryLaunchReplace(package, update.Notes);
        }
        catch
        {
            return false;
        }
    }

    public static bool TryApplyPendingUpdate()
    {
        try
        {
            var installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var manifestPath = FindManifest(installDir);
            if (manifestPath is null) return false;

            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = doc.RootElement;
            var version = root.TryGetProperty("version", out var v) ? v.GetString() : null;
            if (string.IsNullOrWhiteSpace(version) || !IsNewer(version, CurrentVersion))
                return false;

            var package = root.TryGetProperty("package", out var p) && p.GetString() is string rel && rel.Length > 0
                ? Path.GetFullPath(Path.Combine(Path.GetDirectoryName(manifestPath)!, rel))
                : Path.Combine(Path.GetDirectoryName(manifestPath)!, "package");
            if (!Directory.Exists(package)) return false;

            var notes = root.TryGetProperty("notes", out var notesEl) && notesEl.ValueKind == JsonValueKind.Array
                ? notesEl.EnumerateArray().Select(n => n.GetString() ?? "").Where(s => s.Length > 0).ToList()
                : [];
            return TryLaunchReplace(package, notes);
        }
        catch
        {
            return false;
        }
    }

    public static void RememberVersion(SettingsService settings)
    {
        var current = CurrentVersion;
        var previous = settings.Current.LastSeenVersion;
        var notes = new List<string>();
        if (!string.IsNullOrWhiteSpace(previous) && !string.Equals(previous, current, StringComparison.OrdinalIgnoreCase))
            notes.AddRange(ReadNotes(AppContext.BaseDirectory));

        var pendingFile = Path.Combine(AppContext.BaseDirectory, "pending-notes.txt");
        if (File.Exists(pendingFile))
        {
            notes.AddRange(File.ReadAllText(pendingFile).Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
            try { File.Delete(pendingFile); } catch { }
        }

        SessionNotes = notes.Distinct(StringComparer.OrdinalIgnoreCase).Take(4).ToList();
        if (!string.Equals(previous, current, StringComparison.OrdinalIgnoreCase))
            settings.Update(s => s.LastSeenVersion = current);
    }

    private static string? FindManifest(string installDir)
    {
        var beside = Path.Combine(installDir, "updates", "manifest.json");
        if (File.Exists(beside)) return beside;
        var local = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Atoll", "updates", "manifest.json");
        return File.Exists(local) ? local : null;
    }

    public static IReadOnlyList<string> ReadNotes(string directory)
    {
        try
        {
            var path = Path.Combine(directory, "changes.json");
            if (!File.Exists(path)) return [];
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            if (!doc.RootElement.TryGetProperty("notes", out var notes) || notes.ValueKind != JsonValueKind.Array)
                return [];
            return notes.EnumerateArray().Select(n => n.GetString() ?? "").Where(s => s.Length > 0).Take(4).ToList();
        }
        catch
        {
            return [];
        }
    }

    private static bool TryLaunchReplace(string package, IReadOnlyList<string> notes)
    {
        var installDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var exe = Environment.ProcessPath ?? Path.Combine(installDir, "Atoll.exe");
        var script = Path.Combine(Path.GetTempPath(), "atoll-update.ps1");
        File.WriteAllText(Path.Combine(installDir, "pending-notes.txt"), string.Join("|", notes));
        File.WriteAllText(script, $$"""
            $ErrorActionPreference = 'SilentlyContinue'
            Wait-Process -Id {{Environment.ProcessId}} -Timeout 40
            Copy-Item -LiteralPath '{{package}}\*' -Destination '{{installDir}}' -Recurse -Force
            Start-Process -FilePath '{{exe}}'
            """);
        Process.Start(new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\"",
            UseShellExecute = false,
            CreateNoWindow = true
        });
        return true;
    }

    private static bool IsNewer(string candidate, string current)
    {
        if (!Version.TryParse(Normalize(candidate), out var next)) return false;
        if (!Version.TryParse(Normalize(current), out var now)) return true;
        return next > now;
    }

    private static string Normalize(string version)
    {
        version = version.Trim().TrimStart('v', 'V');
        var parts = version.Split('.', StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? version : version + ".0";
    }
}
