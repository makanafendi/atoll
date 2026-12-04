using System.IO;
using System.Text.Json;
using Atoll.Models;

namespace Atoll.Services;

public sealed class NotesService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storePath;
    private readonly List<NoteItem> _notes = [];

    public IReadOnlyList<NoteItem> Notes => _notes;
    public event EventHandler? NotesChanged;

    public NotesService(SettingsService settings)
    {
        _storePath = Path.Combine(settings.DataDirectory, "notes.json");
        Load();
    }

    public NoteItem AddNote(string title = "New note", string body = "", bool isChecklist = false)
    {
        var item = new NoteItem
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Untitled" : title.Trim(),
            Body = body,
            IsChecklist = isChecklist,
            Checklist = isChecklist ? [new NoteChecklistItem { Text = "First item" }] : [],
            UpdatedAt = DateTimeOffset.Now
        };
        _notes.Insert(0, item);
        SortAndSave();
        return item;
    }

    public void UpdateNote(NoteItem item)
    {
        item.UpdatedAt = DateTimeOffset.Now;
        SortAndSave();
    }

    public void TogglePin(NoteItem item)
    {
        item.IsPinned = !item.IsPinned;
        SortAndSave();
    }

    public void DeleteNote(NoteItem item)
    {
        _notes.Remove(item);
        SortAndSave();
    }

    public void SortAndSave()
    {
        _notes.Sort((a, b) =>
        {
            if (a.IsPinned != b.IsPinned) return a.IsPinned ? -1 : 1;
            return b.UpdatedAt.CompareTo(a.UpdatedAt);
        });
        Save();
        NotesChanged?.Invoke(this, EventArgs.Empty);
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_storePath))
            {
                var loaded = JsonSerializer.Deserialize<List<NoteItem>>(File.ReadAllText(_storePath), JsonOptions);
                if (loaded is not null)
                {
                    _notes.Clear();
                    _notes.AddRange(loaded);
                }
                return;
            }
        }
        catch
        {
            if (File.Exists(_storePath))
                return;
        }

        _notes.AddRange(
        [
            new NoteItem
            {
                Title = "Quick checklist",
                IsChecklist = true,
                IsPinned = true,
                UpdatedAt = DateTimeOffset.Now.AddMinutes(-12),
                Checklist =
                [
                    new NoteChecklistItem { Text = "Try scrolling widgets", IsChecked = true },
                    new NoteChecklistItem { Text = "Drag island up to hide", IsChecked = false },
                    new NoteChecklistItem { Text = "Drag notch down to float", IsChecked = false }
                ]
            },
            new NoteItem
            {
                Title = "Scratchpad",
                Body = "Click any card to edit.\nEverything auto-saves locally on your PC.",
                UpdatedAt = DateTimeOffset.Now.AddHours(-1)
            }
        ]);
        Save();
    }

    private void Save()
    {
        try { LocalStore.WriteText(_storePath, JsonSerializer.Serialize(_notes, JsonOptions)); }
        catch { }
    }
}
