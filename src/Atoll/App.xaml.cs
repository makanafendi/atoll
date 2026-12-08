using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;
using Atoll.Views;

namespace Atoll;

public partial class App : Application
{
    private string _mutexName = "Local\\Atoll_SingleInstance_Mutex";
    private string _activateEventName = "Local\\Atoll_Activate_Event";

    private Mutex? _singleInstanceMutex;
    private EventWaitHandle? _activateEvent;
    private CancellationTokenSource? _activateCts;

    private SettingsService? _settings;
    private FullscreenMonitorService? _fullscreen;
    private MediaService? _media;
    private AudioService? _audio;
    private AmbientNoiseService? _ambientNoise;
    private FocusTimerService? _focus;
    private NotesService? _notes;
    private ClipboardService? _clipboard;
    private NotificationService? _notifications;
    private ClaudeCodeService? _claude;
    private LocalHookServer? _hookServer;
    private HardwareHudService? _hardwareHud;
    private HotkeyService? _hotkeys;
    private FileShelfService? _fileShelf;
    private CalendarService? _calendar;
    private SystemStatsService? _systemStats;
    private SoundEffectsService? _sounds;
    private TrayService? _tray;
    private IslandWindow? _islandWindow;
    private SettingsWindow? _settingsWindow;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var desktopScope = NativeMethods.GetCurrentDesktopName();
        _mutexName = $"Local\\Atoll_SingleInstance_Mutex_{desktopScope}";
        _activateEventName = $"Local\\Atoll_Activate_Event_{desktopScope}";

        _singleInstanceMutex = new Mutex(true, _mutexName, out bool isNewInstance);
        if (!isNewInstance)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting(_activateEventName, out var existingEv))
                {
                    existingEv.Set();
                    existingEv.Dispose();
                }
            }
            catch { }
            Shutdown();
            return;
        }

        StartActivationListener();

        DispatcherUnhandledException += (_, ex) =>
        {
            LogError("DispatcherUnhandledException", ex.Exception);
            ex.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, ex) =>
        {
            if (ex.ExceptionObject is Exception err) LogError("UnhandledException", err);
        };

        _settings = new SettingsService();
        if (UpdateService.TryApplyPendingUpdate())
        {
            Shutdown();
            return;
        }
        UpdateService.RememberVersion(_settings);
        ThemeManager.Apply(_settings.Current.Theme);

        _fullscreen = new FullscreenMonitorService(_settings);
        _media = new MediaService();
        _audio = new AudioService();
        _ambientNoise = new AmbientNoiseService();
        _focus = new FocusTimerService(_settings, _ambientNoise);
        _notes = new NotesService(_settings);
        _clipboard = new ClipboardService(_settings);
        _notifications = new NotificationService(_settings);
        _claude = new ClaudeCodeService(_settings);
        _hookServer = new LocalHookServer(_settings, _claude, _notifications);
        _hardwareHud = new HardwareHudService(_settings);
        _hotkeys = new HotkeyService(_settings);
        _fileShelf = new FileShelfService(_settings);
        _calendar = new CalendarService(_settings);
        _systemStats = new SystemStatsService();
        _sounds = new SoundEffectsService(_settings);
        _tray = new TrayService();

        _islandWindow = new IslandWindow(
            _settings,
            _fullscreen,
            _media,
            _audio,
            _focus,
            _notes,
            _clipboard,
            _notifications,
            _claude,
            _hardwareHud,
            _hotkeys,
            _fileShelf,
            _calendar,
            _systemStats,
            _sounds);

        _islandWindow.SettingsRequested += (_, _) => OpenSettingsWindow();
        _islandWindow.SettingsPageRequested += (_, page) => OpenSettingsWindow(page);
        _islandWindow.QuitRequested += (_, _) => QuitApp();
        _islandWindow.HiddenStateChanged += (_, hidden) => _tray.UpdateHiddenState(hidden);

        _tray.OpenIslandRequested += (_, _) => Dispatcher.Invoke(() => _islandWindow.OpenExpanded());
        _tray.ToggleHideRequested += (_, _) => Dispatcher.Invoke(() => _islandWindow.ToggleManualHide());
        _tray.ToggleShapeRequested += (_, _) => Dispatcher.Invoke(() => _islandWindow.ToggleShape());
        _tray.OpenSettingsRequested += (_, _) => Dispatcher.Invoke(() => OpenSettingsWindow());
        _tray.SendTestNotificationRequested += (_, _) => Dispatcher.Invoke(() =>
            _notifications.PushLocalNotification("Atoll", "Hello from Atoll", "Atoll is live."));
        _tray.QuitRequested += (_, _) => Dispatcher.Invoke(QuitApp);

        _islandWindow.Show();

        _audio.Start();
        _fullscreen.Start();
        _hardwareHud.Start();
        _calendar.Start();
        _claude.Start();
        _hookServer.Start();
        await _media.StartAsync();
        await _notifications.StartAsync();

        HandleStartupArgs(e.Args);
        var captureOnly = e.Args.Any(a =>
            a.StartsWith("--render-audit", StringComparison.OrdinalIgnoreCase) ||
            a.StartsWith("--preview-update", StringComparison.OrdinalIgnoreCase));
        if (!captureOnly)
        {
            UpdateService.AvailableChanged += (_, _) => Dispatcher.BeginInvoke(() =>
            {
                if (UpdateService.Available is not { } update) return;
                _notifications.PushLocalNotification(
                    "Atoll",
                    $"Atoll {update.Version} is ready",
                    "Open Settings and choose Update.");
            });
            _ = UpdateService.CheckForUpdateAsync();
        }
    }

    private void StartActivationListener()
    {
        try
        {
            _activateEvent = new EventWaitHandle(false, EventResetMode.AutoReset, _activateEventName);
            _activateCts = new CancellationTokenSource();
            var ct = _activateCts.Token;

            _ = Task.Run(() =>
            {
                var handles = new WaitHandle[] { _activateEvent, ct.WaitHandle };
                while (!ct.IsCancellationRequested)
                {
                    int idx = WaitHandle.WaitAny(handles);
                    if (idx == 0)
                    {
                        Dispatcher.BeginInvoke(() => _islandWindow?.OpenExpanded());
                    }
                    else
                    {
                        break;
                    }
                }
            }, ct);
        }
        catch { }
    }

    private void HandleStartupArgs(string[] args)
    {
        if (args.Length == 0 || _islandWindow is null || _settings is null) return;

        bool openExpanded = false;
        WidgetType? widget = null;
        bool openSettings = false;

        foreach (var raw in args)
        {
            var arg = raw.Trim();
            if (arg.StartsWith("--render-audit=", StringComparison.OrdinalIgnoreCase))
            {
                var dir = arg["--render-audit=".Length..].Trim('"');
                _ = RunVisualAuditAsync(dir);
                return;
            }
            if (arg.StartsWith("--preview-update=", StringComparison.OrdinalIgnoreCase))
            {
                var path = arg["--preview-update=".Length..].Trim('"');
                _ = PreviewUpdateButtonAsync(path);
                return;
            }
            if (arg.Equals("--open", StringComparison.OrdinalIgnoreCase)) openExpanded = true;
            else if (arg.Equals("--settings", StringComparison.OrdinalIgnoreCase)) openSettings = true;
            else if (arg.Equals("--floating", StringComparison.OrdinalIgnoreCase))
                _settings.Update(s => s.Shape = IslandShape.Floating);
            else if (arg.Equals("--notch", StringComparison.OrdinalIgnoreCase))
                _settings.Update(s => s.Shape = IslandShape.Notch);
            else if (arg.StartsWith("--widget=", StringComparison.OrdinalIgnoreCase))
            {
                var val = arg["--widget=".Length..];
                if (Enum.TryParse<WidgetType>(val, ignoreCase: true, out var parsed))
                {
                    widget = parsed;
                    openExpanded = true;
                }
            }
            else if (arg.Equals("--demo-claude", StringComparison.OrdinalIgnoreCase))
            {
                _claude?.TriggerDemoSession();
                widget = WidgetType.ClaudeCode;
                openExpanded = true;
            }
        }

        if (openExpanded) _islandWindow.OpenExpanded(widget);
        if (openSettings) OpenSettingsWindow();
    }

    private void OpenSettingsWindow(string? initialPage = null)
    {
        if (_settings is null || _fullscreen is null || _notifications is null || _claude is null || _hookServer is null || _calendar is null || _sounds is null)
            return;

        if (_settingsWindow is not null && _settingsWindow.IsLoaded)
        {
            if (!string.IsNullOrWhiteSpace(initialPage))
                _settingsWindow.NavigateTo(initialPage);
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, _fullscreen, _notifications, _claude, _hookServer, _calendar, _sounds);
        if (!string.IsNullOrWhiteSpace(initialPage))
            _settingsWindow.NavigateTo(initialPage);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
        _settingsWindow.Activate();
    }

    public void RestartForUpdate() => QuitApp();

    private void QuitApp()
    {
        _activateCts?.Cancel();
        try { _activateEvent?.Dispose(); } catch { }
        try { _settingsWindow?.Close(); } catch { }
        try { _islandWindow?.CleanupOnShutdown(); } catch { }
        try { _islandWindow?.Close(); } catch { }

        _hotkeys?.Dispose();
        _hardwareHud?.Dispose();
        _calendar?.Dispose();
        _systemStats?.Dispose();
        _hookServer?.Dispose();
        _claude?.Dispose();
        _notifications?.Dispose();
        _clipboard?.Dispose();
        _focus?.Dispose();
        _ambientNoise?.Dispose();
        _sounds?.Dispose();
        _audio?.Dispose();
        _media?.Dispose();
        _fullscreen?.Dispose();
        _tray?.Dispose();
        _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();

        Shutdown();
    }

    private async Task PreviewUpdateButtonAsync(string path)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            OpenSettingsWindow();
            await Task.Delay(400);
            if (_settingsWindow is null) return;
            _settingsWindow.ShowUpdatePreview("1.0.0");
            await SaveVisualAsync(_settingsWindow, path, Color.FromRgb(12, 12, 15));
        }
        catch (Exception ex)
        {
            LogError("PreviewUpdateButtonAsync", ex);
        }
        finally
        {
            QuitApp();
        }
    }

    private async Task RunVisualAuditAsync(string outDir)
    {
        try
        {
            Directory.CreateDirectory(outDir);
            await Task.Delay(350);

            var proc = Process.GetCurrentProcess();
            proc.Refresh();
            var idlePrivateMb = Math.Round(proc.PrivateMemorySize64 / (1024.0 * 1024.0), 1);

            var origShape = _settings!.Current.Shape;
            var origSize = _settings.Current.SizePreset;
            var origZenDim = _settings.Current.ZenDimScreen;
            var origNoise = _focus!.SelectedNoise;
            var origAlertChime = _settings.Current.EnableAlertChime;
            var origCities = _settings.Current.WorldCities.ToList();

            _settings.Current.ZenDimScreen = false;
            _settings.Current.EnableAlertChime = false;
            _focus.SetNoise(AmbientNoiseType.Off);

            _settings.Current.WorldCities = [new WorldCityConfig { DisplayName = "Manila", TimeZoneId = TimeZoneInfo.Local.Id, IsLocal = true }];
            _islandWindow!.AuditShowExpandedWidget(WidgetType.Clock, IslandShape.Notch, IslandSizePreset.Standard);
            if (_islandWindow.FindName("ActiveWidgetPresenter") is System.Windows.Controls.ContentControl cc1 && cc1.Content is Views.Widgets.ClockWidget cw1)
                cw1.Refresh();
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-clock-single.png"), Color.FromRgb(230, 230, 233));

            _settings.Current.WorldCities =
            [
                new WorldCityConfig { DisplayName = "Manila", TimeZoneId = TimeZoneInfo.Local.Id, IsLocal = true },
                new WorldCityConfig { DisplayName = "London", TimeZoneId = "GMT Standard Time", IsLocal = false },
                new WorldCityConfig { DisplayName = "Tokyo", TimeZoneId = "Tokyo Standard Time", IsLocal = false }
            ];
            if (_islandWindow.FindName("ActiveWidgetPresenter") is System.Windows.Controls.ContentControl cc2 && cc2.Content is Views.Widgets.ClockWidget cw2)
                cw2.Refresh();
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-clock-multi.png"), Color.FromRgb(230, 230, 233));
            _settings.Current.WorldCities = origCities;

            _islandWindow.AuditShowExpandedWidget(WidgetType.NowPlaying, IslandShape.Notch, IslandSizePreset.Standard);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-nowplaying.png"), Color.FromRgb(230, 230, 233));

            _focus.SelectMode(FocusMode.Pomodoro);
            _focus.Start();
            await Task.Delay(350);
            _islandWindow.AuditShowExpandedWidget(WidgetType.FocusTimer, IslandShape.Notch, IslandSizePreset.Standard);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-focus-running.png"), Color.FromRgb(230, 230, 233));

            var demoSession = _claude!.TriggerDemoSession();
            _islandWindow.AuditShowClosed(simulateHover: false);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-split-bubble.png"), Color.FromRgb(230, 230, 233));
            _claude.DismissSession(demoSession);
            _focus.StopAndReset();

            _islandWindow.AuditShowExpandedWidget(WidgetType.VolumeMixer, IslandShape.Notch, IslandSizePreset.Standard);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-volume-mixer.png"), Color.FromRgb(230, 230, 233));

            _islandWindow.AuditShowExpandedWidget(WidgetType.Notes, IslandShape.Notch, IslandSizePreset.Standard);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-notes.png"), Color.FromRgb(230, 230, 233));

            _islandWindow.AuditShowExpandedWidget(WidgetType.Clipboard, IslandShape.Notch, IslandSizePreset.Standard);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-clipboard.png"), Color.FromRgb(230, 230, 233));

            _islandWindow.AuditShowExpandedWidget(WidgetType.SystemStats, IslandShape.Notch, IslandSizePreset.Standard);
            await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-systemstats.png"), Color.FromRgb(230, 230, 233));

            _settings.Current.SizePreset = origSize;
            _settings.Current.Shape = origShape;
            OpenSettingsWindow();
            await Task.Delay(250);
            if (_settingsWindow is not null)
            {
                _settingsWindow.AuditSelectTab(0);
                await SaveVisualAsync(_settingsWindow, Path.Combine(outDir, "v31-settings-appearance.png"), Color.FromRgb(12, 12, 15));
                _settingsWindow.AuditSelectTab(1);
                await SaveVisualAsync(_settingsWindow, Path.Combine(outDir, "v31-settings-interactions.png"), Color.FromRgb(12, 12, 15));
                _settingsWindow.AuditSelectTab(2);
                await SaveVisualAsync(_settingsWindow, Path.Combine(outDir, "v31-settings-widgets.png"), Color.FromRgb(12, 12, 15));
                _settingsWindow.AuditSelectTab(3);
                await SaveVisualAsync(_settingsWindow, Path.Combine(outDir, "v31-settings-clock.png"), Color.FromRgb(12, 12, 15));
                _settingsWindow.AuditSelectTab(4);
                await SaveVisualAsync(_settingsWindow, Path.Combine(outDir, "v31-settings-sounds.png"), Color.FromRgb(12, 12, 15));
                _settingsWindow.AuditSelectTab(5);
                await SaveVisualAsync(_settingsWindow, Path.Combine(outDir, "v31-settings-integrations.png"), Color.FromRgb(12, 12, 15));
                _settingsWindow.Close();

                _islandWindow.AuditShowExpandedWidget(WidgetType.Inbox, IslandShape.Notch, IslandSizePreset.Standard);
                await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-inbox.png"), Color.FromRgb(230, 230, 233));
                _islandWindow.AuditShowExpandedWidget(WidgetType.Calendar, IslandShape.Notch, IslandSizePreset.Standard);
                await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-calendar.png"), Color.FromRgb(230, 230, 233));
                _islandWindow.AuditShowExpandedWidget(WidgetType.FileShelf, IslandShape.Notch, IslandSizePreset.Standard);
                await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-fileshelf.png"), Color.FromRgb(230, 230, 233));
                _islandWindow.AuditShowExpandedWidget(WidgetType.ClaudeCode, IslandShape.Notch, IslandSizePreset.Standard);
                await SaveVisualAsync(_islandWindow, Path.Combine(outDir, "v31-claude.png"), Color.FromRgb(230, 230, 233));
            }

            _settings.Current.WorldCities = origCities;
            _focus.SetNoise(origNoise);
            _settings.Current.ZenDimScreen = origZenDim;
            _settings.Current.EnableAlertChime = origAlertChime;
            _settings.Save();

            proc.Refresh();
            var finalPrivateMb = Math.Round(proc.PrivateMemorySize64 / (1024.0 * 1024.0), 1);
            File.WriteAllText(Path.Combine(outDir, "metrics.txt"),
                $"IdlePrivateMB={idlePrivateMb}\nAfterAuditPrivateMB={finalPrivateMb}\nHookServerRunning={_hookServer?.IsRunning}\n");
        }
        catch (Exception ex)
        {
            LogError("RunVisualAuditAsync", ex);
        }
        finally
        {
            QuitApp();
        }
    }

    private static async Task SaveVisualAsync(Window win, string path, Color backdrop)
    {
        await win.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.Render);
        await Task.Delay(140);
        win.UpdateLayout();

        var w = Math.Max(1, (int)Math.Ceiling(win.ActualWidth > 0 ? win.ActualWidth : win.Width));
        var h = Math.Max(1, (int)Math.Ceiling(win.ActualHeight > 0 ? win.ActualHeight : win.Height));

        var dv = new DrawingVisual();
        using (var dc = dv.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(backdrop), null, new Rect(0, 0, w, h));
            dc.DrawRectangle(new VisualBrush(win.Content as Visual ?? win) { Stretch = Stretch.None }, null, new Rect(0, 0, w, h));
        }

        var rtb = new RenderTargetBitmap(w * 2, h * 2, 192, 192, PixelFormats.Pbgra32);
        rtb.Render(dv);

        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        using var fs = File.Create(path);
        enc.Save(fs);
    }

    private void LogError(string source, Exception ex)
    {
        try
        {
            var dir = _settings?.DataDirectory ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Atoll");
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "atoll.log"),
                $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] {source}: {ex}\r\n\r\n");
        }
        catch { }
    }
}
