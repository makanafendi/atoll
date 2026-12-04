namespace Atoll.Models;

public sealed class WorldCityConfig
{
    public string DisplayName { get; set; } = "Local";
    public string TimeZoneId { get; set; } = TimeZoneInfo.Local.Id;
    public bool IsLocal { get; set; }
}

public sealed class AppSettings
{
    public IslandShape Shape { get; set; } = IslandShape.Notch;
    public IslandSizePreset SizePreset { get; set; } = IslandSizePreset.Standard;
    public int HorizontalOffsetPx { get; set; } = 0;
    public IslandThemePreset Theme { get; set; } = IslandThemePreset.Obsidian;
    public bool AllowDragShapeSwitch { get; set; } = true;
    public bool RespectWindowsAnimations { get; set; } = true;
    public bool EnableAdaptiveMediaGlow { get; set; } = true;
    public bool EnableContextualRimGlow { get; set; } = true;
    public bool EnableSplitLiveBubble { get; set; } = true;
    public bool EnableClosedHoverControls { get; set; } = true;
    public bool ShowBottomIconStrip { get; set; } = false;

    public bool EnableTimerChime { get; set; } = true;
    public bool EnableAlertChime { get; set; } = true;
    public bool EnableTactileUiTicks { get; set; } = true;

    public bool HoverToExpand { get; set; } = false;
    public int HoverToExpandDelayMs { get; set; } = 340;
    public bool EnableGlobalHotkeys { get; set; } = true;

    public string PreferredDisplayDeviceName { get; set; } = "";

    public bool HideOverFullscreen { get; set; } = true;
    public bool HideOverMaximized { get; set; } = false;
    public bool HideWhenNothingActive { get; set; } = false;
    public bool SuppressPeeksOverGames { get; set; } = true;
    public bool HoverBumpToShow { get; set; } = true;
    public int HoverBumpDelayMs { get; set; } = 220;
    public bool AutoRehideAfterReveal { get; set; } = true;
    public int AutoRehideDelaySeconds { get; set; } = 5;

    public bool ShowTimeOnClosedIsland { get; set; } = true;
    public bool ShowVolumeHudOnIsland { get; set; } = true;
    public bool ShowBrightnessHudOnIsland { get; set; } = true;
    public bool ShowBatteryHudOnIsland { get; set; } = true;
    public bool ShowCapsLockHudOnIsland { get; set; } = true;
    public bool ShowMicHudOnIsland { get; set; } = true;
    public bool ShowCopiedToastOnIsland { get; set; } = true;
    public bool SongsPopOutOnlyOnChange { get; set; } = false;
    public bool PeekIncomingNotifications { get; set; } = true;

    public bool Use24HourClock { get; set; } = false;
    public List<WorldCityConfig> WorldCities { get; set; } = CreateDefaultCities();

    public int PomodoroMinutes { get; set; } = 25;
    public int ShortBreakMinutes { get; set; } = 5;
    public int ZenMinutes { get; set; } = 25;
    public int CustomTimerSeconds { get; set; } = 600;
    public AmbientNoiseType ZenDefaultNoise { get; set; } = AmbientNoiseType.Rain;
    public double AmbientNoiseVolume { get; set; } = 0.30;
    public bool ZenDimScreen { get; set; } = true;
    public double ZenDimOpacity { get; set; } = 0.45;
    public bool ZenGrayscaleTint { get; set; } = true;

    public bool ClipboardCaptureEnabled { get; set; } = true;
    public int MaxClipboardItems { get; set; } = 60;

    public List<string> CalendarIcsUrls { get; set; } = [];
    public int CalendarPeekMinutesBefore { get; set; } = 10;

    public bool ClaudeCodeEnabled { get; set; } = true;
    public bool ShowClaudeUsageTab { get; set; } = true;
    public int LocalHookPort { get; set; } = 47892;
    public string LastSeenVersion { get; set; } = "";

    public bool StartWithWindows { get; set; } = false;
    public WidgetType LastActiveWidget { get; set; } = WidgetType.Clock;

    public List<WidgetConfig> Widgets { get; set; } = CreateDefaultWidgets();

    public static List<WidgetConfig> CreateDefaultWidgets() =>
    [
        new() { Type = WidgetType.Clock, Enabled = true },
        new() { Type = WidgetType.NowPlaying, Enabled = true },
        new() { Type = WidgetType.FocusTimer, Enabled = true },
        new() { Type = WidgetType.Notes, Enabled = true },
        new() { Type = WidgetType.Inbox, Enabled = true },
        new() { Type = WidgetType.Clipboard, Enabled = true },
        new() { Type = WidgetType.VolumeMixer, Enabled = true },
        new() { Type = WidgetType.FileShelf, Enabled = true },
        new() { Type = WidgetType.Calendar, Enabled = true },
        new() { Type = WidgetType.SystemStats, Enabled = true },
        new() { Type = WidgetType.ClaudeCode, Enabled = true }
    ];

    public static List<WorldCityConfig> CreateDefaultCities()
    {
        var localTz = TimeZoneInfo.Local;
        var localCity = InferLocalCityName(localTz);
        var list = new List<WorldCityConfig>
        {
            new() { DisplayName = localCity, TimeZoneId = localTz.Id, IsLocal = true }
        };

        var defaults = new (string Name, string TzId)[]
        {
            ("London", "GMT Standard Time"),
            ("New York", "Eastern Standard Time"),
            ("Tokyo", "Tokyo Standard Time"),
            ("San Francisco", "Pacific Standard Time")
        };

        foreach (var (name, tzId) in defaults)
        {
            if (list.Count >= 4) break;
            if (string.Equals(tzId, localTz.Id, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                _ = TimeZoneInfo.FindSystemTimeZoneById(tzId);
                list.Add(new WorldCityConfig { DisplayName = name, TimeZoneId = tzId, IsLocal = false });
            }
            catch
            {
            }
        }
        return list;
    }

    public static string InferLocalCityName(TimeZoneInfo tz)
    {
        var id = tz.Id;
        if (id.Contains("Singapore", StringComparison.OrdinalIgnoreCase) || id.Contains("Taipei", StringComparison.OrdinalIgnoreCase))
        {
            var region = System.Globalization.RegionInfo.CurrentRegion;
            if (region.TwoLetterISORegionName == "PH") return "Manila";
            if (region.TwoLetterISORegionName == "SG") return "Singapore";
            if (region.TwoLetterISORegionName == "TW") return "Taipei";
            if (region.TwoLetterISORegionName == "MY") return "Kuala Lumpur";
            if (region.TwoLetterISORegionName == "HK") return "Hong Kong";
        }
        if (id.Contains("Tokyo", StringComparison.OrdinalIgnoreCase)) return "Tokyo";
        if (id.Contains("Eastern", StringComparison.OrdinalIgnoreCase)) return "New York";
        if (id.Contains("Pacific", StringComparison.OrdinalIgnoreCase)) return "Los Angeles";
        if (id.Contains("Central European", StringComparison.OrdinalIgnoreCase)) return "Berlin";
        if (id.Contains("GMT", StringComparison.OrdinalIgnoreCase)) return "London";

        var parts = tz.DisplayName.Split(')', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 1)
        {
            var firstCity = parts[1].Trim().Split(',', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
            if (!string.IsNullOrWhiteSpace(firstCity) && firstCity.Length <= 18)
                return firstCity;
        }
        return "Local";
    }

    public List<WidgetType> GetEnabledWidgets()
    {
        var enabled = Widgets.Where(w => w.Enabled).Select(w => w.Type).ToList();
        return enabled.Count > 0 ? enabled : [WidgetType.Clock];
    }
}
