using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Atoll.Models;

namespace Atoll.Services;

public sealed class FileShelfService
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly string _storePath;
    private readonly List<ShelfFileItem> _items = [];

    public IReadOnlyList<ShelfFileItem> Items => _items;
    public event EventHandler? ShelfChanged;

    public FileShelfService(SettingsService settings)
    {
        _storePath = Path.Combine(settings.DataDirectory, "shelf.json");
        Load();
    }

    public int AddPaths(IEnumerable<string> paths)
    {
        int added = 0;
        foreach (var raw in paths)
        {
            var path = raw?.Trim();
            if (string.IsNullOrEmpty(path)) continue;
            bool isFile = File.Exists(path);
            bool isDir = !isFile && Directory.Exists(path);
            if (!isFile && !isDir) continue;

            if (_items.Any(i => string.Equals(i.FullPath, path, StringComparison.OrdinalIgnoreCase)))
                continue;

            long size = 0;
            if (isFile)
            {
                try { size = new FileInfo(path).Length; } catch { }
            }

            _items.Insert(0, new ShelfFileItem
            {
                FullPath = path,
                FileName = Path.GetFileName(path.TrimEnd('\\', '/')),
                IsDirectory = isDir,
                SizeBytes = size,
                AddedAt = DateTimeOffset.Now,
                Icon = isFile ? NativeMethods.ExtractFileOrFolderIcon(path) : null
            });
            added++;
        }

        if (added > 0)
        {
            while (_items.Count > 24) _items.RemoveAt(_items.Count - 1);
            Save();
            ShelfChanged?.Invoke(this, EventArgs.Empty);
        }
        return added;
    }

    public void Remove(ShelfFileItem item)
    {
        if (_items.Remove(item))
        {
            Save();
            ShelfChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Clear()
    {
        if (_items.Count == 0) return;
        _items.Clear();
        Save();
        ShelfChanged?.Invoke(this, EventArgs.Empty);
    }

    public void RevealInExplorer(ShelfFileItem item)
    {
        try
        {
            if (File.Exists(item.FullPath) || Directory.Exists(item.FullPath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{item.FullPath}\"") { UseShellExecute = true });
            }
        }
        catch { }
    }

    private void Load()
    {
        try
        {
            if (!File.Exists(_storePath)) return;
            var loaded = JsonSerializer.Deserialize<List<ShelfFileItem>>(File.ReadAllText(_storePath), JsonOptions);
            if (loaded is null) return;

            _items.Clear();
            foreach (var item in loaded)
            {
                if (File.Exists(item.FullPath) || Directory.Exists(item.FullPath))
                {
                    if (!item.IsDirectory)
                        item.Icon = NativeMethods.ExtractFileOrFolderIcon(item.FullPath);
                    _items.Add(item);
                }
            }
        }
        catch { }
    }

    private void Save()
    {
        try { LocalStore.WriteText(_storePath, JsonSerializer.Serialize(_items, JsonOptions)); }
        catch { }
    }
}
