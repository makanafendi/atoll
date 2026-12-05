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
            Console.WriteLine("Passed local storage, notes recovery, clipboard and volume accessibility checks.");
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
        using var clipboard = new ClipboardService(settings);
        var original = "  first line\r\n" + new string('x', 16000) + "  ";
        var entry = ClipboardService.CreateTextEntry(original)!;
        string? copied = null;
        int notifications = 0;
        clipboard.ItemCopied += (_, _) => notifications++;
        Require(clipboard.CopyEntryToClipboard(entry, data => copied = data.GetText()) && copied == original,
            "Clipboard text changed during capture or copy.");
        Require(!clipboard.CopyEntryToClipboard(entry, _ => throw new IOException()) && notifications == 1,
            "A failed clipboard write generated a success notification.");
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

    private static void Require(bool result, string message)
    {
        if (!result) throw new InvalidOperationException(message);
    }
}
