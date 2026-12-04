using System.Windows;
using System.Windows.Interop;

namespace Atoll.Services;

public enum GlobalHotkeyAction
{
    ToggleIsland = 9001,
    OpenClipboard = 9002,
    OpenNotes = 9003,
    ToggleMicMute = 9004,
    ToggleFocusTimer = 9005
}

public sealed class HotkeyService : IDisposable
{
    private readonly SettingsService _settings;
    private HwndSource? _hwndSource;
    private IntPtr _hwnd;
    private bool _registered;

    public event EventHandler<GlobalHotkeyAction>? HotkeyPressed;

    public HotkeyService(SettingsService settings)
    {
        _settings = settings;
        _settings.SettingsChanged += (_, _) =>
        {
            Application.Current?.Dispatcher.BeginInvoke(SyncRegistration);
        };
    }

    public void AttachToWindow(Window window)
    {
        _hwnd = new WindowInteropHelper(window).Handle;
        if (_hwnd == IntPtr.Zero) return;

        _hwndSource = HwndSource.FromHwnd(_hwnd);
        _hwndSource?.AddHook(WndProc);
        SyncRegistration();
    }

    private void SyncRegistration()
    {
        if (_hwnd == IntPtr.Zero) return;

        if (_settings.Current.EnableGlobalHotkeys && !_registered)
        {
            uint mods = NativeMethods.MOD_CONTROL | NativeMethods.MOD_ALT | NativeMethods.MOD_NOREPEAT;
            NativeMethods.RegisterHotKey(_hwnd, (int)GlobalHotkeyAction.ToggleIsland, mods, 0x20);
            NativeMethods.RegisterHotKey(_hwnd, (int)GlobalHotkeyAction.OpenClipboard, mods, 0x56);
            NativeMethods.RegisterHotKey(_hwnd, (int)GlobalHotkeyAction.OpenNotes, mods, 0x4E);
            NativeMethods.RegisterHotKey(_hwnd, (int)GlobalHotkeyAction.ToggleMicMute, mods, 0x4D);
            NativeMethods.RegisterHotKey(_hwnd, (int)GlobalHotkeyAction.ToggleFocusTimer, mods, 0x46);
            _registered = true;
        }
        else if (!_settings.Current.EnableGlobalHotkeys && _registered)
        {
            UnregisterAll();
        }
    }

    private void UnregisterAll()
    {
        if (_hwnd == IntPtr.Zero || !_registered) return;
        foreach (GlobalHotkeyAction id in Enum.GetValues<GlobalHotkeyAction>())
            NativeMethods.UnregisterHotKey(_hwnd, (int)id);
        _registered = false;
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == NativeMethods.WM_HOTKEY)
        {
            var id = wParam.ToInt32();
            if (Enum.IsDefined(typeof(GlobalHotkeyAction), id))
            {
                HotkeyPressed?.Invoke(this, (GlobalHotkeyAction)id);
                handled = true;
            }
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        UnregisterAll();
        _hwndSource?.RemoveHook(WndProc);
    }
}
