using System.Runtime.InteropServices;
using System.Windows.Threading;
using Microsoft.Win32;
using Atoll.Models;

namespace Atoll.Services;

public sealed class HardwareHudService : IDisposable
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint FILE_SHARE_READ = 1;
    private const uint FILE_SHARE_WRITE = 2;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS = 0x00230498;

    private readonly SettingsService _settings;
    private readonly DispatcherTimer _pollTimer;

    private bool _lastCapsLock;
    private bool _lastPluggedIn;
    private int _lastBatteryPercent = -1;
    private bool _warned20;
    private bool _warned10;
    private bool _brightnessSupported = true;
    private int _lastBrightness = -1;
    private int _pollCounter;

    public event EventHandler<HardwareHudEvent>? HudTriggered;

    public HardwareHudService(SettingsService settings)
    {
        _settings = settings;
        _pollTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(300)
        };
        _pollTimer.Tick += (_, _) => Poll();
    }

    public void Start()
    {
        _lastCapsLock = NativeMethods.IsCapsLockOn();
        if (NativeMethods.GetSystemPowerStatus(out var pwr))
        {
            _lastPluggedIn = pwr.ACLineStatus == 1;
            _lastBatteryPercent = pwr.BatteryLifePercent <= 100 ? pwr.BatteryLifePercent : -1;
        }
        _lastBrightness = TryQueryLcdBrightness() ?? -1;
        if (_lastBrightness < 0) _brightnessSupported = false;

        SystemEvents.PowerModeChanged += OnPowerModeChanged;
        _pollTimer.Start();
    }

    private void OnPowerModeChanged(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.StatusChange)
            CheckPowerState();
    }

    private void Poll()
    {
        _pollCounter++;

        if (_settings.Current.ShowCapsLockHudOnIsland)
        {
            var caps = NativeMethods.IsCapsLockOn();
            if (caps != _lastCapsLock)
            {
                _lastCapsLock = caps;
                HudTriggered?.Invoke(this, new HardwareHudEvent(
                    HardwareHudKind.CapsLock,
                    "Caps Lock",
                    caps ? "ON" : "OFF",
                    null,
                    caps ? "#30D158" : "#9A9AA2"));
            }
        }

        if (_brightnessSupported && _settings.Current.ShowBrightnessHudOnIsland)
        {
            var curr = TryQueryLcdBrightness();
            if (curr is null)
            {
                _brightnessSupported = false;
            }
            else if (_lastBrightness >= 0 && Math.Abs(curr.Value - _lastBrightness) >= 1)
            {
                _lastBrightness = curr.Value;
                HudTriggered?.Invoke(this, new HardwareHudEvent(
                    HardwareHudKind.Brightness,
                    "Brightness",
                    $"{curr.Value}%",
                    curr.Value / 100.0,
                    "#FFD60A"));
            }
            else
            {
                _lastBrightness = curr.Value;
            }
        }

        if (_pollCounter % 16 == 0)
            CheckPowerState();
    }

    private void CheckPowerState()
    {
        if (!_settings.Current.ShowBatteryHudOnIsland) return;
        if (!NativeMethods.GetSystemPowerStatus(out var pwr)) return;
        if ((pwr.BatteryFlag & 128) != 0 || pwr.BatteryLifePercent > 100) return;

        bool pluggedIn = pwr.ACLineStatus == 1;
        int pct = pwr.BatteryLifePercent;

        if (pluggedIn != _lastPluggedIn)
        {
            _lastPluggedIn = pluggedIn;
            if (pluggedIn)
            {
                _warned20 = false;
                _warned10 = false;
                HudTriggered?.Invoke(this, new HardwareHudEvent(
                    HardwareHudKind.BatteryCharging,
                    "Charging",
                    $"{pct}%",
                    pct / 100.0,
                    "#30D158"));
            }
        }

        if (!pluggedIn)
        {
            if (pct <= 10 && !_warned10)
            {
                _warned10 = true;
                _warned20 = true;
                HudTriggered?.Invoke(this, new HardwareHudEvent(
                    HardwareHudKind.BatteryLow,
                    "Low battery",
                    $"{pct}%",
                    pct / 100.0,
                    "#FF453A"));
            }
            else if (pct <= 20 && pct > 10 && !_warned20)
            {
                _warned20 = true;
                HudTriggered?.Invoke(this, new HardwareHudEvent(
                    HardwareHudKind.BatteryLow,
                    "Battery low",
                    $"{pct}%",
                    pct / 100.0,
                    "#FF9F0A"));
            }
        }

        _lastBatteryPercent = pct;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DISPLAY_BRIGHTNESS
    {
        public byte ucDisplayPolicy;
        public byte ucACBrightness;
        public byte ucDCBrightness;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateFile(
        string lpFileName, uint dwDesiredAccess, uint dwShareMode, IntPtr lpSecurityAttributes,
        uint dwCreationDisposition, uint dwFlagsAndAttributes, IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        IntPtr hDevice, uint dwIoControlCode, IntPtr lpInBuffer, uint nInBufferSize,
        out DISPLAY_BRIGHTNESS lpOutBuffer, uint nOutBufferSize, out uint lpBytesReturned, IntPtr lpOverlapped);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static int? TryQueryLcdBrightness()
    {
        var handle = CreateFile(@"\\.\LCD", GENERIC_READ, FILE_SHARE_READ | FILE_SHARE_WRITE,
            IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
        if (handle == IntPtr.Zero || handle == new IntPtr(-1))
            return null;

        try
        {
            if (DeviceIoControl(handle, IOCTL_VIDEO_QUERY_DISPLAY_BRIGHTNESS,
                    IntPtr.Zero, 0, out var db, (uint)Marshal.SizeOf<DISPLAY_BRIGHTNESS>(), out _, IntPtr.Zero))
            {
                bool onAc = NativeMethods.GetSystemPowerStatus(out var pwr) && pwr.ACLineStatus == 1;
                return onAc ? db.ucACBrightness : db.ucDCBrightness;
            }
            return null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    public void Dispose()
    {
        _pollTimer.Stop();
        SystemEvents.PowerModeChanged -= OnPowerModeChanged;
    }
}
