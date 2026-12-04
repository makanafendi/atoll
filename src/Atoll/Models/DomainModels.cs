using System.Windows.Media;

namespace Atoll.Models;

public sealed class NoteChecklistItem : ObservableObject
{
    private string _text = "";
    private bool _isChecked;

    public string Text
    {
        get => _text;
        set => SetProperty(ref _text, value);
    }

    public bool IsChecked
    {
        get => _isChecked;
        set => SetProperty(ref _isChecked, value);
    }
}

public sealed class NoteItem : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N")[..10];
    private string _title = "Untitled";
    private string _body = "";
    private bool _isChecklist;
    private bool _isPinned;
    private DateTimeOffset _updatedAt = DateTimeOffset.Now;
    private List<NoteChecklistItem> _checklist = [];

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public string Title { get => _title; set => SetProperty(ref _title, value); }
    public string Body { get => _body; set => SetProperty(ref _body, value); }
    public bool IsChecklist { get => _isChecklist; set => SetProperty(ref _isChecklist, value); }
    public bool IsPinned { get => _isPinned; set => SetProperty(ref _isPinned, value); }
    public DateTimeOffset UpdatedAt { get => _updatedAt; set => SetProperty(ref _updatedAt, value); }
    public List<NoteChecklistItem> Checklist { get => _checklist; set => SetProperty(ref _checklist, value); }

    public double ChecklistProgress =>
        Checklist.Count == 0 ? 0 : (double)Checklist.Count(c => c.IsChecked) / Checklist.Count;

    public string RelativeTime => FormatRelativeTime(UpdatedAt);

    public static string FormatRelativeTime(DateTimeOffset dt)
    {
        var span = DateTimeOffset.Now - dt;
        if (span.TotalSeconds < 60) return "just now";
        if (span.TotalMinutes < 60) return $"{(int)span.TotalMinutes}m ago";
        if (span.TotalHours < 24) return $"{(int)span.TotalHours}h ago";
        if (span.TotalDays < 30) return $"{(int)span.TotalDays}d ago";
        return dt.ToString("MMM d");
    }
}

public enum ClipboardItemKind
{
    Text,
    Link,
    Image,
    Files
}

public sealed class ClipboardEntry : ObservableObject
{
    private string _id = Guid.NewGuid().ToString("N")[..10];
    private ClipboardItemKind _kind = ClipboardItemKind.Text;
    private string _textContent = "";
    private string? _imageFilePath;
    private List<string> _filePaths = [];
    private bool _isPinned;
    private DateTimeOffset _copiedAt = DateTimeOffset.Now;
    private string _contentHash = "";

    public string Id { get => _id; set => SetProperty(ref _id, value); }
    public ClipboardItemKind Kind { get => _kind; set => SetProperty(ref _kind, value); }
    public string TextContent { get => _textContent; set => SetProperty(ref _textContent, value); }
    public string? ImageFilePath { get => _imageFilePath; set => SetProperty(ref _imageFilePath, value); }
    public List<string> FilePaths { get => _filePaths; set => SetProperty(ref _filePaths, value); }
    public bool IsPinned { get => _isPinned; set => SetProperty(ref _isPinned, value); }
    public DateTimeOffset CopiedAt { get => _copiedAt; set => SetProperty(ref _copiedAt, value); }
    public string ContentHash { get => _contentHash; set => SetProperty(ref _contentHash, value); }

    public string DisplayPreview => Kind switch
    {
        ClipboardItemKind.Image => "Image",
        ClipboardItemKind.Files => FilePaths.Count > 0
            ? System.IO.Path.GetFileName(FilePaths[0]) + (FilePaths.Count > 1 ? $" (+{FilePaths.Count - 1})" : "")
            : "Files",
        _ => TextContent.Trim()
    };

    public string KindGlyph => Kind switch
    {
        ClipboardItemKind.Link => "\uE71B",
        ClipboardItemKind.Image => "\uEB9F",
        ClipboardItemKind.Files => "\uE8A5",
        _ => "\uE8C8"
    };

    public string RelativeTime => NoteItem.FormatRelativeTime(CopiedAt);
}

public sealed class InboxNotification : ObservableObject
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public uint? WindowsNotificationId { get; set; }
    public string AppKey { get; set; } = "system";
    public string AppName { get; set; } = "Windows";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTimeOffset ReceivedAt { get; set; } = DateTimeOffset.Now;
    public string AccentHex { get; set; } = "#4A9EFF";
    public string AppGlyph { get; set; } = "\uEA8F";
    public ImageSource? AppIcon { get; set; }

    public string RelativeTime => NoteItem.FormatRelativeTime(ReceivedAt);
}

public sealed class MediaTrackInfo
{
    public bool HasSession { get; init; }
    public bool IsPlaying { get; init; }
    public string Title { get; init; } = "Nothing playing";
    public string Artist { get; init; } = "";
    public string Album { get; init; } = "";
    public string SourceAppId { get; init; } = "";
    public string SourceAppDisplayName { get; init; } = "";
    public TimeSpan Position { get; init; }
    public TimeSpan Duration { get; init; }
    public bool CanPlayPause { get; init; }
    public bool CanNext { get; init; }
    public bool CanPrevious { get; init; }
    public bool CanSeek { get; init; }
    public bool IsShuffleEnabled { get; init; }
    public string RepeatMode { get; init; } = "None";
    public ImageSource? Thumbnail { get; init; }
    public Color? AccentColor { get; init; }
    public DateTimeOffset LastPositionUpdateUtc { get; init; } = DateTimeOffset.UtcNow;

    public string TrackKey => $"{SourceAppId}|{Title}|{Artist}";

    public TimeSpan EstimatedPosition
    {
        get
        {
            if (!IsPlaying || Duration <= TimeSpan.Zero) return Position;
            var elapsed = DateTimeOffset.UtcNow - LastPositionUpdateUtc;
            var est = Position + elapsed;
            return est > Duration ? Duration : (est < TimeSpan.Zero ? TimeSpan.Zero : est);
        }
    }
}

public sealed class AudioDeviceItem
{
    public string Id { get; init; } = "";
    public string FriendlyName { get; init; } = "Speakers";
    public bool IsDefault { get; init; }
}

public sealed class AudioSessionItem
{
    public string SessionKey { get; init; } = "";
    public int ProcessId { get; init; }
    public string ProcessName { get; init; } = "";
    public string DisplayName { get; init; } = "";
    public bool IsSystemSounds { get; init; }
    public float Volume { get; set; }
    public bool IsMuted { get; set; }
    public ImageSource? Icon { get; init; }
}

public sealed class StopwatchLap
{
    public int Index { get; init; }
    public TimeSpan Split { get; init; }
    public TimeSpan Total { get; init; }
    public string FormattedSplit => FormatHundredths(Split);
    public string FormattedTotal => FormatHundredths(Total);

    public static string FormatHundredths(TimeSpan t) =>
        t.TotalHours >= 1
            ? $"{(int)t.TotalHours}:{t.Minutes:D2}:{t.Seconds:D2}.{t.Milliseconds / 10:D2}"
            : $"{t.Minutes:D2}:{t.Seconds:D2}.{t.Milliseconds / 10:D2}";
}

public enum AgentSessionState
{
    Working,
    NeedsInput,
    Finished,
    Idle
}

public sealed class AgentTodoItem
{
    public string Content { get; set; } = "";
    public string Status { get; set; } = "pending";
    public bool IsDone => string.Equals(Status, "completed", StringComparison.OrdinalIgnoreCase);
    public bool IsInProgress => string.Equals(Status, "in_progress", StringComparison.OrdinalIgnoreCase);
}

public sealed class AgentPendingPrompt
{
    public string RequestId { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Kind { get; set; } = "permission";
    public string ToolName { get; set; } = "";
    public string Summary { get; set; } = "";
    public List<string> Options { get; set; } = [];
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
}

public sealed class AgentSession
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string AgentKind { get; set; } = "Claude Code";
    public string ProjectName { get; set; } = "workspace";
    public string WorkingDirectory { get; set; } = "";
    public string GitBranch { get; set; } = "";
    public string ModelName { get; set; } = "";
    public double ContextPercent { get; set; }
    public AgentSessionState State { get; set; } = AgentSessionState.Working;
    public string LastPrompt { get; set; } = "";
    public string CurrentActivity { get; set; } = "";
    public string LastSummary { get; set; } = "";
    public List<AgentTodoItem> Todos { get; set; } = [];
    public AgentPendingPrompt? PendingPrompt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.Now;
    public bool IsSyntheticDemo { get; set; }

    public string StateLabel => State switch
    {
        AgentSessionState.NeedsInput => "Needs you",
        AgentSessionState.Working => "Working",
        AgentSessionState.Finished => "Finished",
        _ => "Idle"
    };

    public string StateColorHex => State switch
    {
        AgentSessionState.NeedsInput => "#FF9F0A",
        AgentSessionState.Working => "#30D158",
        AgentSessionState.Finished => "#8E8E93",
        _ => "#636366"
    };

    public string RelativeTime => NoteItem.FormatRelativeTime(UpdatedAt);
}

public sealed class AgentAccountUsage
{
    public string AccountLabel { get; set; } = "";
    public string PlanTier { get; set; } = "Local logs";
    public double FiveHourPercent { get; set; }
    public string FiveHourResetLabel { get; set; } = "Today";
    public double WeeklyPercent { get; set; }
    public string WeeklyResetLabel { get; set; } = "7 days";
    public long TokensToday { get; set; }
    public long TokensWeek { get; set; }
    public int SessionsToday { get; set; }
    public int SessionsWeek { get; set; }
}

public sealed class UsageAllowance
{
    public string Label { get; init; } = "";
    public double RemainingPercent { get; init; }
}

public sealed class MeasuredAgentUsage
{
    public string Name { get; init; } = "";
    public IReadOnlyList<UsageAllowance> Allowances { get; init; } = [];
}

public sealed class ShelfFileItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string FullPath { get; set; } = "";
    public string FileName { get; set; } = "";
    public bool IsDirectory { get; set; }
    public long SizeBytes { get; set; }
    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;
    [System.Text.Json.Serialization.JsonIgnore]
    public ImageSource? Icon { get; set; }

    public string FormattedSize
    {
        get
        {
            if (IsDirectory) return "Folder";
            if (SizeBytes < 1024) return $"{SizeBytes} B";
            if (SizeBytes < 1024 * 1024) return $"{SizeBytes / 1024.0:0.#} KB";
            if (SizeBytes < 1024L * 1024 * 1024) return $"{SizeBytes / (1024.0 * 1024):0.#} MB";
            return $"{SizeBytes / (1024.0 * 1024 * 1024):0.##} GB";
        }
    }
}

public sealed class CalendarEventItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string Title { get; set; } = "";
    public DateTimeOffset Start { get; set; }
    public DateTimeOffset End { get; set; }
    public bool IsAllDay { get; set; }
    public string Location { get; set; } = "";
    public string MeetingUrl { get; set; } = "";
    public string Source { get; set; } = "Local";
    public bool IsLocal { get; set; } = true;
    public string AccentHex { get; set; } = "#0A84FF";

    public bool IsHappeningNow => DateTimeOffset.Now >= Start && DateTimeOffset.Now <= End;
    public bool IsPast => DateTimeOffset.Now > End;

    public string TimeRangeText => IsAllDay
        ? "All day"
        : $"{Start.ToLocalTime():h:mm tt} - {End.ToLocalTime():h:mm tt}".ToUpperInvariant();

    public string CountdownLabel
    {
        get
        {
            var now = DateTimeOffset.Now;
            if (IsAllDay) return "Today";
            if (now >= Start && now <= End)
            {
                var left = (int)Math.Ceiling((End - now).TotalMinutes);
                return left <= 1 ? "Now · ending" : $"Now · {left}m left";
            }
            var until = Start - now;
            if (until.TotalMinutes < 1) return "Starting now";
            if (until.TotalMinutes < 60) return $"in {(int)Math.Ceiling(until.TotalMinutes)}m";
            if (until.TotalHours < 24) return $"in {(int)until.TotalHours}h {until.Minutes}m";
            return Start.ToLocalTime().ToString("ddd, MMM d");
        }
    }
}

public sealed record SystemStatsSnapshot(
    double CpuPercent,
    double RamUsedGb,
    double RamTotalGb,
    double RamPercent,
    bool HasBattery,
    int BatteryPercent,
    bool IsPluggedIn,
    int BatteryMinutesRemaining,
    bool IsCaffeineActive,
    bool IsWindowsDarkMode);

public enum HardwareHudKind
{
    Brightness,
    BatteryCharging,
    BatteryLow,
    CapsLock,
    MicMute
}

public sealed record HardwareHudEvent(
    HardwareHudKind Kind,
    string Title,
    string ValueText,
    double? Progress01 = null,
    string AccentHex = "#FFFFFF");
