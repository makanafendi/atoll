using System.Runtime.InteropServices;
using System.Windows.Forms;
using System.Windows.Threading;
using Microsoft.Win32;
using Atoll.Models;

namespace Atoll.Services;

public sealed record ScreenEnvironmentState(
    bool IsFullscreen,
    bool IsMaximized,
    bool IsCursorHidden,
    bool IsCursorAtTopBump,
    bool IsGameOrVideoActive);

public sealed class FullscreenMonitorService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _timer;
    private readonly uint _ownPid = (uint)Environment.ProcessId;
    private Screen[] _screens = Screen.AllScreens;
    private ScreenEnvironmentState _last = new(false, false, false, false, false);

    public ScreenEnvironmentState Current => _last;
    public event EventHandler<ScreenEnvironmentState>? StateChanged;

    public FullscreenMonitorService(SettingsService settings)
    {
        _settings = settings;
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(260)
        };
        _timer.Tick += (_, _) => Poll();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        try { _screens = Screen.AllScreens; } catch { }
    }

    public void Start() => _timer.Start();
    public void Stop() => _timer.Stop();

    public Screen GetTargetScreen()
    {
        var screens = _screens;
        if (screens.Length == 0)
        {
            screens = Screen.AllScreens;
            _screens = screens;
        }
        var preferred = _settings.Current.PreferredDisplayDeviceName;
        if (!string.IsNullOrWhiteSpace(preferred))
        {
            var match = screens.FirstOrDefault(s =>
                string.Equals(s.DeviceName, preferred, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return Screen.PrimaryScreen ?? screens[0];
    }

    private void Poll()
    {
        try
        {
            var screen = GetTargetScreen();
            var bounds = screen.Bounds;

            bool isFullscreen = false;
            bool isMaximized = false;
            bool isCursorHidden = NativeMethods.IsCursorHidden();
            bool isD3dFullscreen = false;

            if (NativeMethods.SHQueryUserNotificationState(out var qstate) == 0)
            {
                isD3dFullscreen = qstate == NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_RUNNING_D3D_FULL_SCREEN;
            }

            var fg = NativeMethods.GetForegroundWindow();
            if (fg != IntPtr.Zero && NativeMethods.IsWindowVisible(fg))
            {
                _ = NativeMethods.GetWindowThreadProcessId(fg, out var fgPid);
                if (fgPid != _ownPid)
                {
                    var cls = NativeMethods.GetWindowClassName(fg);
                    if (!IsShellDesktopClass(cls) &&
                        NativeMethods.GetWindowRect(fg, out var rect))
                    {
                        var winCenterX = (rect.Left + rect.Right) / 2;
                        var winCenterY = (rect.Top + rect.Bottom) / 2;
                        if (bounds.Contains(winCenterX, winCenterY))
                        {
                            if (rect.Left <= bounds.Left + 2 &&
                                rect.Top <= bounds.Top + 2 &&
                                rect.Right >= bounds.Right - 2 &&
                                rect.Bottom >= bounds.Bottom - 2)
                            {
                                isFullscreen = true;
                            }

                            var wp = new NativeMethods.WINDOWPLACEMENT { length = Marshal.SizeOf<NativeMethods.WINDOWPLACEMENT>() };
                            if (NativeMethods.GetWindowPlacement(fg, ref wp) &&
                                wp.showCmd == NativeMethods.SW_SHOWMAXIMIZED)
                            {
                                isMaximized = true;
                            }
                        }
                    }
                }
            }

            if (isD3dFullscreen) isFullscreen = true;

            bool isAtTopBump = false;
            if (NativeMethods.GetCursorPos(out var pt))
            {
                var offsetPx = Math.Clamp(_settings.Current.HorizontalOffsetPx, -400, 400);
                var centerX = Math.Clamp(bounds.Left + bounds.Width / 2 + offsetPx, bounds.Left + 80, bounds.Right - 80);
                isAtTopBump = pt.Y >= bounds.Top && pt.Y <= bounds.Top + 8 &&
                              Math.Abs(pt.X - centerX) <= 95;
            }

            bool isGameOrVideo = (isFullscreen && isCursorHidden) || isD3dFullscreen;
            var next = new ScreenEnvironmentState(isFullscreen, isMaximized, isCursorHidden, isAtTopBump, isGameOrVideo);

            if (next != _last)
            {
                _last = next;
                StateChanged?.Invoke(this, next);
            }
        }
        catch
        {
        }
    }

    private static bool IsShellDesktopClass(string cls) =>
        cls is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd" or "Windows.UI.Core.CoreWindow";

    public void Dispose()
    {
        _timer.Stop();
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
    }
}
