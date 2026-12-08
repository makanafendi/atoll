using System.IO;
using System.Text.Json;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.RegressionChecks;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        var directory = Directory.CreateTempSubdirectory("atoll-regression-");
        try
        {
            var settings = new SettingsService(directory.FullName, manageStartup: false);
            ConcurrentWrites(directory.FullName);
            RecoverNotes(settings);
            ClipboardRoundTrip(settings);
            VolumeAutomation(new RotaryVolumeDial());
            VolumeAutomation(new StudioFaderSlider());
            AgentHookGatingAndScanning(directory.FullName, settings);
            LiveSettingsUpdate(settings);
            Console.WriteLine("Passed local storage, notes recovery, clipboard, volume accessibility, agent hook, and settings checks.");
        }
        finally
        {
            directory.Delete(recursive: true);
        }
    }

    private static void ConcurrentWrites(string directory)
    {
        var path = Path.Combine(directory, "parallel.json");
        Parallel.For(0, 80, index => LocalStore.WriteText(path, JsonSerializer.Serialize(new { index })));
        using var saved = JsonDocument.Parse(File.ReadAllText(path));
        Require(saved.RootElement.GetProperty("index").GetInt32() is >= 0 and < 80, "Incomplete JSON after overlapping saves.");
        Require(!Directory.EnumerateFiles(directory, "*.tmp").Any(), "A temporary save was left behind.");
    }

    private static void RecoverNotes(SettingsService settings)
    {
        var path = Path.Combine(settings.DataDirectory, "notes.json");
        File.WriteAllText(path, "interrupted JSON");
        var notes = new NotesService(settings);
        var note = notes.AddNote("Example");
        var backup = Directory.EnumerateFiles(settings.DataDirectory, "notes.json.*.bak").Single();
        Require(File.ReadAllText(backup) == "interrupted JSON", "The unreadable store was lost.");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            note.Body = "pending edit";
            notes.UpdateNote(note);
            Require(notes.HasUnsavedChanges, "A failed save was reported as successful.");
        }
        notes.SortAndSave();
        Require(!notes.HasUnsavedChanges && new NotesService(settings).Notes.Single().Body == note.Body,
            "Retry failed to persist the pending edit.");
    }

    private static void ClipboardRoundTrip(SettingsService settings)
    {
        var original = "  first line\r\n" + new string('x', 16000) + "  ";
        var entry = ClipboardService.CreateTextEntry(original)!;
        using (var clipboard = new ClipboardService(settings))
        {
            string? copied = null;
            int notifications = 0;
            clipboard.ItemCopied += (_, _) => notifications++;
            Require(clipboard.CopyEntryToClipboard(entry, data => copied = data.GetText()) && copied == original,
                "Clipboard text changed during capture or copy.");
            Require(!clipboard.CopyEntryToClipboard(entry, _ => throw new IOException()) && notifications == 1,
                "A failed clipboard write generated a success notification.");
        }
        using var reloaded = new ClipboardService(settings);
        Require(reloaded.Entries.Count == 0 || reloaded.Entries[0].TextContent == original,
            "Clipboard persistence flush on dispose did not preserve state.");
    }

    private static void VolumeAutomation(VolumeLevelControl control)
    {
        var peer = UIElementAutomationPeer.CreatePeerForElement(control)!;
        var range = (IRangeValueProvider)peer.GetPattern(PatternInterface.RangeValue)!;
        double? applied = null;
        control.UserValueChanged += (_, value) => applied = value;
        range.SetValue(72);
        Require(control.Focusable && range.Value == 72 && applied == 0.72, "Volume automation did not apply the requested percentage.");
        control.Value = 0.5;
        Require(applied == 0.72 && range.Value == 50, "A device refresh was sent back as user input.");
    }

    private static void AgentHookGatingAndScanning(string root, SettingsService settings)
    {
        var fakeProfile = Path.Combine(root, "profile");
        var agyDir = Path.Combine(fakeProfile, ".gemini", "antigravity", "conversations");
        var codexDir = Path.Combine(fakeProfile, ".codex", "sessions");
        var cursorDir = Path.Combine(fakeProfile, ".cursor", "projects");
        Directory.CreateDirectory(agyDir);
        Directory.CreateDirectory(codexDir);
        Directory.CreateDirectory(cursorDir);
        File.WriteAllText(Path.Combine(agyDir, "conv-1.db"), "sqlite");
        File.WriteAllText(Path.Combine(codexDir, "sess-1.jsonl"), "{}");
        File.WriteAllText(Path.Combine(cursorDir, "proj-1.jsonl"), "{}");

        using var service = new ClaudeCodeService(settings, fakeProfile);
        service.ScanAllAgents(forceFileScan: true);
        Require(service.Sessions.Count == 0 && service.PrimaryAttentionSession is null,
            "Uninstalled agents were scanned or surfaced as active sessions.");

        var (installed, _) = service.InstallHooks(CodingAgent.Antigravity);
        Require(installed && service.AreHooksInstalled(CodingAgent.Antigravity),
            "Failed to install Antigravity hooks in isolated profile.");

        service.ScanAllAgents(forceFileScan: true);
        Require(service.Sessions.Count == 1, "Installed Antigravity file scan did not record recent history.");
        var scanned = service.Sessions[0];
        Require(scanned.State == AgentSessionState.Finished &&
                scanned.CurrentActivity == "Recent" &&
                scanned.ProjectName == "Local session" &&
                service.PrimaryAttentionSession is null,
            "Installed Antigravity file scan falsely marked a conversation file as Working/Live.");

        var liveTask = service.HandleGenericAgentEventAsync(new System.Text.Json.Nodes.JsonObject
        {
            ["agent"] = "Antigravity",
            ["sessionId"] = "Antigravity-atoll",
            ["project"] = "atoll",
            ["state"] = "working",
            ["activity"] = "Running build"
        }, waitForDecision: false, CancellationToken.None);
        liveTask.GetAwaiter().GetResult();
        Require(service.PrimaryAttentionSession?.Id == "Antigravity-atoll",
            "Live hook event did not activate PrimaryAttentionSession.");

        var (removed, _) = service.UninstallHooks(CodingAgent.Antigravity);
        Require(removed && !service.AreHooksInstalled(CodingAgent.Antigravity),
            "Failed to uninstall Antigravity hooks.");
        Require(service.Sessions.Count == 0 && service.PrimaryAttentionSession is null,
            "Uninstalling Antigravity hooks did not clear its sessions.");

        var demo = service.TriggerDemoSession();
        service.ScanAllAgents(forceFileScan: true);
        Require(service.Sessions.Any(s => s.Id == demo.Id && s.State == AgentSessionState.NeedsInput),
            "Synthetic demo session was cleared by background scan.");
    }

    private static void LiveSettingsUpdate(SettingsService settings)
    {
        var initialJson = File.ReadAllText(settings.SettingsPath);
        int notified = 0;
        settings.SettingsChanged += (_, _) => notified++;
        settings.UpdateLive(s => s.HorizontalOffsetPx = 42);
        Require(notified == 1 && settings.Current.HorizontalOffsetPx == 42,
            "UpdateLive did not notify listeners immediately.");
        Require(File.ReadAllText(settings.SettingsPath) == initialJson,
            "UpdateLive unexpectedly wrote settings.json to disk.");
        settings.Save();
        Require(new SettingsService(settings.DataDirectory, manageStartup: false).Current.HorizontalOffsetPx == 42,
            "Save did not persist the live settings change.");
    }

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
