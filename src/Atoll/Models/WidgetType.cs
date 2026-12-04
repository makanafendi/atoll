using System.Text.Json.Serialization;

namespace Atoll.Models;

public enum WidgetType
{
    Clock,
    NowPlaying,
    FocusTimer,
    Notes,
    Inbox,
    Clipboard,
    VolumeMixer,
    FileShelf,
    Calendar,
    SystemStats,
    ClaudeCode
}

public enum IslandShape
{
    Notch,
    Floating
}

public enum IslandSizePreset
{
    Compact,
    Standard,
    Spacious
}

public enum IslandThemePreset
{
    Obsidian,
    Graphite,
    FrostedDark,
    MidnightTint
}

public enum FocusMode
{
    Pomodoro,
    Zen,
    Timer,
    Stopwatch
}

public enum AmbientNoiseType
{
    Off,
    White,
    Pink,
    Brown,
    Rain,
    Ocean,
    Fireplace
}

public sealed class WidgetConfig : ObservableObject
{
    private WidgetType _type;
    private bool _enabled = true;

    public WidgetType Type
    {
        get => _type;
        set => SetProperty(ref _type, value);
    }

    public bool Enabled
    {
        get => _enabled;
        set => SetProperty(ref _enabled, value);
    }

    [JsonIgnore]
    public string DisplayName => Type switch
    {
        WidgetType.Clock => "Clock",
        WidgetType.NowPlaying => "Now Playing",
        WidgetType.FocusTimer => "Focus Timer",
        WidgetType.Notes => "Notes",
        WidgetType.Inbox => "Inbox",
        WidgetType.Clipboard => "Clipboard",
        WidgetType.VolumeMixer => "Volume Mixer",
        WidgetType.FileShelf => "File Shelf",
        WidgetType.Calendar => "Calendar",
        WidgetType.SystemStats => "System",
        WidgetType.ClaudeCode => "Agents",
        _ => Type.ToString()
    };

    [JsonIgnore]
    public string Glyph => Type switch
    {
        WidgetType.Clock => "\uE823",
        WidgetType.NowPlaying => "\uE8D6",
        WidgetType.FocusTimer => "\uE916",
        WidgetType.Notes => "\uE70B",
        WidgetType.Inbox => "\uEA8F",
        WidgetType.Clipboard => "\uE77F",
        WidgetType.VolumeMixer => "\uE767",
        WidgetType.FileShelf => "\uE8B7",
        WidgetType.Calendar => "\uE787",
        WidgetType.SystemStats => "\uE9D9",
        WidgetType.ClaudeCode => "\uE756",
        _ => "\uE713"
    };

    [JsonIgnore]
    public string Subtitle => Type switch
    {
        WidgetType.Clock => "Local time and world cities",
        WidgetType.NowPlaying => "Media controls, adaptive glow & app volume",
        WidgetType.FocusTimer => "Pomodoro, Zen soundscapes, timer & stopwatch",
        WidgetType.Notes => "Auto-saving scratchpad & checklists",
        WidgetType.Inbox => "Windows notifications grouped by app",
        WidgetType.Clipboard => "Searchable text & image history",
        WidgetType.VolumeMixer => "Master dial, app faders, and mic",
        WidgetType.FileShelf => "Drag-and-drop staging shelf across apps",
        WidgetType.Calendar => "Today's agenda, calendar feeds, and meeting countdown",
        WidgetType.SystemStats => "Live CPU/RAM sparklines, battery & Caffeine",
        WidgetType.ClaudeCode => "Claude, Codex, Antigravity, Cursor",
        _ => ""
    };
}
