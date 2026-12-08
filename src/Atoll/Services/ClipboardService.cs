using System.Collections.Specialized;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using Atoll.Models;

namespace Atoll.Services;

public sealed class ClipboardService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly SettingsService _settings;
    private readonly string _storePath;
    private readonly string _imagesDir;
    private readonly List<ClipboardEntry> _entries = [];
    private readonly object _saveLock = new();
    private Task _pendingSave = Task.CompletedTask;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private uint? _lastCapturedSequence;

    public IReadOnlyList<ClipboardEntry> Entries => _entries;
    public bool IsPaused => !_settings.Current.ClipboardCaptureEnabled;

    public event EventHandler? HistoryChanged;
    public event EventHandler<ClipboardEntry>? ItemCopied;

    public ClipboardService(SettingsService settings)
    {
        _settings = settings;
        _storePath = Path.Combine(settings.DataDirectory, "clipboard.json");
        _imagesDir = Path.Combine(settings.DataDirectory, "clip-images");
        Directory.CreateDirectory(_imagesDir);
        Load();
    }

    public void AttachToWindow(Window window)
    {
        var helper = new WindowInteropHelper(window);
        _hwnd = helper.Handle;
        if (_hwnd == IntPtr.Zero) return;

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        NativeMethods.AddClipboardFormatListener(_hwnd);

        if (!IsPaused && _entries.Count == 0)
        {
            Application.Current?.Dispatcher.BeginInvoke(
                System.Windows.Threading.DispatcherPriority.Background,
                () => CaptureCurrentClipboard(silent: true));
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_CLIPBOARDUPDATE)
        {
            if (!IsPaused)
            {
                Application.Current?.Dispatcher.BeginInvoke(
                    System.Windows.Threading.DispatcherPriority.Background,
                    () => CaptureCurrentClipboard(silent: false));
            }
        }
        return IntPtr.Zero;
    }

    private void CaptureCurrentClipboard(bool silent = false)
    {
        if (IsPaused) return;
        var sequence = NativeMethods.GetClipboardSequenceNumber();
        if (sequence != 0 && sequence == _lastCapturedSequence) return;

        try
        {
            ClipboardEntry? entry = null;

            if (Clipboard.ContainsImage())
            {
                var img = Clipboard.GetImage();
                if (img is not null)
                {
                    entry = SaveImageEntry(img);
                }
            }
            else if (Clipboard.ContainsFileDropList())
            {
                var files = Clipboard.GetFileDropList();
                var list = new List<string>();
                foreach (var f in files)
                    if (!string.IsNullOrWhiteSpace(f)) list.Add(f);

                if (list.Count > 0)
                {
                    var hash = ComputeSha256("FILES:" + string.Join("|", list));
                    entry = new ClipboardEntry
                    {
                        Kind = ClipboardItemKind.Files,
                        FilePaths = list,
                        TextContent = string.Join(", ", list.Select(Path.GetFileName)),
                        ContentHash = hash,
                        CopiedAt = DateTimeOffset.Now
                    };
                }
            }
            else if (Clipboard.ContainsText())
            {
                entry = CreateTextEntry(Clipboard.GetText());
            }

            if (entry is null) return;
            _lastCapturedSequence = sequence;

            var existing = _entries.FirstOrDefault(e => e.ContentHash == entry.ContentHash);
            if (existing is not null)
            {
                existing.CopiedAt = DateTimeOffset.Now;
                if (entry.Kind is ClipboardItemKind.Text or ClipboardItemKind.Link)
                    existing.TextContent = entry.TextContent;
                if (!string.IsNullOrEmpty(entry.ImageFilePath) &&
                    entry.ImageFilePath != existing.ImageFilePath &&
                    File.Exists(entry.ImageFilePath))
                {
                    try { File.Delete(entry.ImageFilePath); } catch { }
                }
                SortEntries();
                Save();
                HistoryChanged?.Invoke(this, EventArgs.Empty);
                if (!silent) ItemCopied?.Invoke(this, existing);
                return;
            }

            _entries.Insert(0, entry);
            TrimToLimit();
            SortEntries();
            Save();
            HistoryChanged?.Invoke(this, EventArgs.Empty);
            if (!silent) ItemCopied?.Invoke(this, entry);
        }
        catch
        {
        }
    }

    private ClipboardEntry? SaveImageEntry(BitmapSource source)
    {
        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(source));
            using var ms = new MemoryStream();
            encoder.Save(ms);
            var bytes = ms.ToArray();
            if (bytes.Length == 0) return null;

            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var fileName = $"{hash[..16]}.png";
            var fullPath = Path.Combine(_imagesDir, fileName);
            if (!File.Exists(fullPath))
                File.WriteAllBytes(fullPath, bytes);

            return new ClipboardEntry
            {
                Kind = ClipboardItemKind.Image,
                ImageFilePath = fullPath,
                TextContent = $"{source.PixelWidth}×{source.PixelHeight} image",
                ContentHash = hash,
                CopiedAt = DateTimeOffset.Now
            };
        }
        catch
        {
            return null;
        }
    }

    internal static ClipboardEntry? CreateTextEntry(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        return new ClipboardEntry
        {
            Kind = LooksLikeUrl(text.Trim()) ? ClipboardItemKind.Link : ClipboardItemKind.Text,
            TextContent = text,
            ContentHash = ComputeSha256("TXT:" + text),
            CopiedAt = DateTimeOffset.Now
        };
    }

    public bool CopyEntryToClipboard(ClipboardEntry entry) =>
        CopyEntryToClipboard(entry, data => Clipboard.SetDataObject(data, true));

    internal bool CopyEntryToClipboard(ClipboardEntry entry, Action<DataObject> publish)
    {
        try
        {
            var data = new DataObject();
            switch (entry.Kind)
            {
                case ClipboardItemKind.Image:
                    if (string.IsNullOrEmpty(entry.ImageFilePath) || !File.Exists(entry.ImageFilePath)) return false;
                    var bmp = new BitmapImage();
                    bmp.BeginInit();
                    bmp.CacheOption = BitmapCacheOption.OnLoad;
                    bmp.UriSource = new Uri(entry.ImageFilePath);
                    bmp.EndInit();
                    bmp.Freeze();
                    data.SetImage(bmp);
                    break;

                case ClipboardItemKind.Files:
                    var col = new StringCollection();
                    foreach (var fp in entry.FilePaths)
                        if (File.Exists(fp) || Directory.Exists(fp)) col.Add(fp);
                    if (col.Count == 0) return false;
                    data.SetFileDropList(col);
                    break;

                default:
                    data.SetText(entry.TextContent);
                    break;
            }

            publish(data);
            _lastCapturedSequence = NativeMethods.GetClipboardSequenceNumber();
        }
        catch
        {
            return false;
        }
        entry.CopiedAt = DateTimeOffset.Now;
        SortEntries();
        Save();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
        ItemCopied?.Invoke(this, entry);
        return true;
    }

    public void TogglePause()
    {
        _settings.Current.ClipboardCaptureEnabled = IsPaused;
        _settings.Save();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void TogglePin(ClipboardEntry entry)
    {
        entry.IsPinned = !entry.IsPinned;
        SortEntries();
        Save();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void DeleteEntry(ClipboardEntry entry)
    {
        _entries.Remove(entry);
        CleanupImageIfUnused(entry);
        Save();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearUnpinned()
    {
        var toRemove = _entries.Where(e => !e.IsPinned).ToList();
        foreach (var item in toRemove)
        {
            _entries.Remove(item);
            CleanupImageIfUnused(item);
        }
        Save();
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private void TrimToLimit()
    {
        var max = Math.Clamp(_settings.Current.MaxClipboardItems, 10, 200);
        while (_entries.Count > max)
        {
            var oldestUnpinned = _entries.LastOrDefault(e => !e.IsPinned);
            if (oldestUnpinned is null) break;
            _entries.Remove(oldestUnpinned);
            CleanupImageIfUnused(oldestUnpinned);
        }
    }

    private void CleanupImageIfUnused(ClipboardEntry entry)
    {
        if (entry.Kind != ClipboardItemKind.Image || string.IsNullOrEmpty(entry.ImageFilePath)) return;
        try
        {
            var image = Path.GetFullPath(entry.ImageFilePath);
            if (!string.Equals(Path.GetDirectoryName(image), _imagesDir, StringComparison.OrdinalIgnoreCase)) return;
            if (_entries.Any(e => string.Equals(e.ImageFilePath, image, StringComparison.OrdinalIgnoreCase))) return;
            File.Delete(image);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }

    private void SortEntries()
    {
        _entries.Sort((a, b) =>
        {
            if (a.IsPinned != b.IsPinned) return a.IsPinned ? -1 : 1;
            return b.CopiedAt.CompareTo(a.CopiedAt);
        });
    }

    private void Load()
    {
        try
        {
            if (File.Exists(_storePath))
            {
                var loaded = JsonSerializer.Deserialize<List<ClipboardEntry>>(File.ReadAllText(_storePath), JsonOptions);
                if (loaded is not null)
                {
                    _entries.Clear();
                    foreach (var entry in loaded)
                    {
                        if (entry is null || !Enum.IsDefined(entry.Kind)) continue;
                        if (entry.Kind == ClipboardItemKind.Image && !File.Exists(entry.ImageFilePath)) continue;
                        entry.TextContent ??= "";
                        entry.FilePaths ??= [];
                        entry.FilePaths.RemoveAll(string.IsNullOrWhiteSpace);
                        _entries.Add(entry);
                    }
                    SortEntries();
                }
            }
        }
        catch { }
    }

    private void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(_entries, JsonOptions);
            lock (_saveLock)
            {
                _pendingSave = _pendingSave.ContinueWith(_ =>
                {
                    try { LocalStore.WriteText(_storePath, json); }
                    catch { }
                }, TaskScheduler.Default);
            }
        }
        catch { }
    }

    private static bool LooksLikeUrl(string text)
    {
        if (text.Contains('\n') || text.Contains(' ')) return false;
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return true;
        return text.Length < 120 && text.Contains('.') &&
               (text.EndsWith(".com", StringComparison.OrdinalIgnoreCase) ||
                text.EndsWith(".dev", StringComparison.OrdinalIgnoreCase) ||
                text.EndsWith(".io", StringComparison.OrdinalIgnoreCase) ||
                text.EndsWith(".org", StringComparison.OrdinalIgnoreCase) ||
                text.Contains(".com/", StringComparison.OrdinalIgnoreCase));
    }

    private static string ComputeSha256(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public void Dispose()
    {
        if (_hwnd != IntPtr.Zero)
        {
            try { NativeMethods.RemoveClipboardFormatListener(_hwnd); } catch { }
        }
        _hwndSource?.RemoveHook(WndProc);
        Task pending;
        lock (_saveLock) pending = _pendingSave;
        try { pending.Wait(TimeSpan.FromSeconds(2)); } catch { }
    }
}
