using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Atoll.Models;

namespace Atoll.Services;

public sealed class SystemStatsService : IDisposable
{
    private const string PersonalizePath = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasCpuBaseline;

    private readonly Queue<double> _cpuHistory = new();
    private readonly Queue<double> _ramHistory = new();

    public bool IsCaffeineActive { get; private set; }
    public IReadOnlyCollection<double> CpuHistory => _cpuHistory;
    public IReadOnlyCollection<double> RamHistory => _ramHistory;

    public event EventHandler<bool>? CaffeineChanged;

    public SystemStatsSnapshot Sample()
    {
        double cpu = SampleCpuPercent();

        double ramUsed = 0, ramTotal = 16, ramPct = 0;
        var mem = new NativeMethods.MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<NativeMethods.MEMORYSTATUSEX>() };
        if (NativeMethods.GlobalMemoryStatusEx(ref mem) && mem.ullTotalPhys > 0)
        {
            const double gb = 1024.0 * 1024.0 * 1024.0;
            ramTotal = mem.ullTotalPhys / gb;
            ramUsed = (mem.ullTotalPhys - mem.ullAvailPhys) / gb;
            ramPct = Math.Clamp(mem.dwMemoryLoad, 0u, 100u);
        }

        bool hasBattery = false;
        int batteryPct = 100;
        bool pluggedIn = true;
        int minutesRem = -1;
        if (NativeMethods.GetSystemPowerStatus(out var pwr))
        {
            hasBattery = (pwr.BatteryFlag & 128) == 0 && pwr.BatteryLifePercent <= 100;
            if (hasBattery)
            {
                batteryPct = pwr.BatteryLifePercent;
                pluggedIn = pwr.ACLineStatus == 1;
                minutesRem = pwr.BatteryLifeTime > 0 ? pwr.BatteryLifeTime / 60 : -1;
            }
        }

        PushHistory(_cpuHistory, cpu);
        PushHistory(_ramHistory, ramPct);

        return new SystemStatsSnapshot(
            cpu,
            ramUsed,
            ramTotal,
            ramPct,
            hasBattery,
            batteryPct,
            pluggedIn,
            minutesRem,
            IsCaffeineActive,
            IsWindowsDarkMode());
    }

    private double SampleCpuPercent()
    {
        if (!NativeMethods.GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasCpuBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasCpuBaseline = true;
            return 0;
        }

        ulong idleDelta = idle - _prevIdle;
        ulong totalDelta = (kernel - _prevKernel) + (user - _prevUser);
        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        if (totalDelta == 0) return 0;
        double busy = (double)(totalDelta - idleDelta) / totalDelta * 100.0;
        return Math.Clamp(busy, 0.0, 100.0);
    }

    private static void PushHistory(Queue<double> q, double val)
    {
        q.Enqueue(val);
        while (q.Count > 24) q.Dequeue();
    }

    public bool ToggleCaffeine()
    {
        IsCaffeineActive = !IsCaffeineActive;
        if (IsCaffeineActive)
        {
            NativeMethods.SetThreadExecutionState(
                NativeMethods.ES_CONTINUOUS | NativeMethods.ES_DISPLAY_REQUIRED | NativeMethods.ES_SYSTEM_REQUIRED);
        }
        else
        {
            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
        }
        CaffeineChanged?.Invoke(this, IsCaffeineActive);
        return IsCaffeineActive;
    }

    public static bool IsWindowsDarkMode()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizePath);
            if (key?.GetValue("AppsUseLightTheme") is int val)
                return val == 0;
        }
        catch { }
        return true;
    }

    public static bool ToggleWindowsDarkMode()
    {
        bool nextDark = !IsWindowsDarkMode();
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizePath, writable: true);
            if (key is not null)
            {
                int lightVal = nextDark ? 0 : 1;
                key.SetValue("AppsUseLightTheme", lightVal, RegistryValueKind.DWord);
                key.SetValue("SystemUsesLightTheme", lightVal, RegistryValueKind.DWord);
                NativeMethods.SendMessageTimeout(
                    NativeMethods.HWND_BROADCAST,
                    NativeMethods.WM_SETTINGCHANGE,
                    UIntPtr.Zero,
                    "ImmersiveColorSet",
                    0x0002,
                    200,
                    out _);
            }
        }
        catch { }
        return nextDark;
    }

    public static void LaunchSnippingTool()
    {
        try { Process.Start(new ProcessStartInfo("ms-screenclip:") { UseShellExecute = true }); }
        catch { }
    }

    public static void OpenBluetoothSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:bluetooth") { UseShellExecute = true }); }
        catch { }
    }

    public static void LockPc()
    {
        try { NativeMethods.LockWorkStation(); }
        catch { }
    }

    public void Dispose()
    {
        if (IsCaffeineActive)
        {
            IsCaffeineActive = false;
            NativeMethods.SetThreadExecutionState(NativeMethods.ES_CONTINUOUS);
        }
    }
}
