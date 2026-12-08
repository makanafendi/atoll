using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using Atoll.Models;

namespace Atoll.Services;

public sealed class SettingsService
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "Atoll";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public string DataDirectory { get; }
    public string SettingsPath { get; }
    public AppSettings Current { get; private set; }

    public event EventHandler<AppSettings>? SettingsChanged;
    private readonly bool _manageStartup;
    private bool? _lastAppliedStartup;

    public SettingsService() : this(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Atoll"), true)
    { }

    internal SettingsService(string dataDirectory, bool manageStartup)
    {
        _manageStartup = manageStartup;
        DataDirectory = dataDirectory;
        Directory.CreateDirectory(DataDirectory);
        SettingsPath = Path.Combine(DataDirectory, "settings.json");
        Current = Load();
        if (_manageStartup)
        {
            ApplyStartupRegistry(Current.StartWithWindows);
            _lastAppliedStartup = Current.StartWithWindows;
        }
    }

    private AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
                if (loaded is not null)
                {
                    EnsureAllWidgetsPresent(loaded);
                    loaded.CalendarIcsUrls ??= [];
                    loaded.WorldCities ??= [];
                    loaded.WorldCities.RemoveAll(city => city is null || string.IsNullOrWhiteSpace(city.TimeZoneId));
                    if (loaded.WorldCities.Count == 0)
                        loaded.WorldCities = AppSettings.CreateDefaultCities();
                    return loaded;
                }
                return new AppSettings();
            }
        }
        catch
        {
            if (File.Exists(SettingsPath))
                return new AppSettings();
        }

        var defaults = new AppSettings();
        SaveInternal(defaults);
        return defaults;
    }

    private static void EnsureAllWidgetsPresent(AppSettings settings)
    {
        settings.Widgets ??= [];
        var seen = new HashSet<WidgetType>();
        settings.Widgets.RemoveAll(w => w is null || !Enum.IsDefined(w.Type) || !seen.Add(w.Type));
        foreach (WidgetType wt in Enum.GetValues<WidgetType>())
        {
            if (settings.Widgets.All(w => w.Type != wt))
                settings.Widgets.Add(new WidgetConfig { Type = wt, Enabled = true });
        }
    }

    public void Save()
    {
        SaveInternal(Current);
        if (_manageStartup && _lastAppliedStartup != Current.StartWithWindows)
        {
            ApplyStartupRegistry(Current.StartWithWindows);
            _lastAppliedStartup = Current.StartWithWindows;
        }
        SettingsChanged?.Invoke(this, Current);
    }

    public void Update(Action<AppSettings> mutator)
    {
        mutator(Current);
        Save();
    }

    public void UpdateLive(Action<AppSettings> mutator)
    {
        mutator(Current);
        SettingsChanged?.Invoke(this, Current);
    }

    public void ResetToDefaults()
    {
        Current = new AppSettings();
        Save();
    }

    private void SaveInternal(AppSettings settings)
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            LocalStore.WriteText(SettingsPath, JsonSerializer.Serialize(settings, JsonOptions));
        }
        catch
        {
        }
    }

    private static void ApplyStartupRegistry(bool enable)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: true);
            if (key is null) return;

            if (enable)
            {
                var exePath = Environment.ProcessPath;
                if (!string.IsNullOrWhiteSpace(exePath))
                    key.SetValue(RunValueName, $"\"{exePath}\"");
            }
            else
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
            }
        }
        catch
        {
        }
    }
}
