using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Media;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;
using Atoll.Models;

namespace Atoll.Services;

public sealed class AudioService : IMMNotificationClient, IDisposable
{
    private readonly MMDeviceEnumerator _enumerator = new();
    private MMDevice? _renderDevice;
    private MMDevice? _captureDevice;
    private readonly Dictionary<string, AudioSessionControl> _sessionControls = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<int, ImageSource?> _iconCache = new();
    private readonly object _lock = new();
    private bool _suppressHudUntilNextExternal;
    private bool _callbackRegistered;
    private DateTimeOffset _lastSelfWriteUtc = DateTimeOffset.MinValue;

    public float MasterVolume { get; private set; } = 0.5f;
    public bool IsMasterMuted { get; private set; }
    public string ActiveOutputName { get; private set; } = "Speakers";
    public string ActiveOutputId { get; private set; } = "";

    public float MicVolume { get; private set; } = 0.8f;
    public bool IsMicMuted { get; private set; }
    public string ActiveMicName { get; private set; } = "Microphone";
    public bool HasMicrophone { get; private set; }

    public event EventHandler<(float Volume, bool Muted, bool IsExternal)>? MasterVolumeChanged;
    public event EventHandler? SessionsRefreshed;
    public event EventHandler? DevicesChanged;

    public void Start()
    {
        AttachDevices();
        try
        {
            _enumerator.RegisterEndpointNotificationCallback(this);
            _callbackRegistered = true;
        }
        catch { }
    }

    void IMMNotificationClient.OnDefaultDeviceChanged(DataFlow flow, Role role, string defaultDeviceId)
    {
        if (role != Role.Multimedia && role != Role.Communications) return;
        _ = Task.Run(() =>
        {
            AttachDevices();
            DevicesChanged?.Invoke(this, EventArgs.Empty);
            SessionsRefreshed?.Invoke(this, EventArgs.Empty);
        });
    }

    void IMMNotificationClient.OnDeviceStateChanged(string deviceId, DeviceState newState)
    {
        _ = Task.Run(() =>
        {
            AttachDevices();
            DevicesChanged?.Invoke(this, EventArgs.Empty);
        });
    }

    void IMMNotificationClient.OnDeviceAdded(string pwstrDeviceId) => DevicesChanged?.Invoke(this, EventArgs.Empty);
    void IMMNotificationClient.OnDeviceRemoved(string deviceId) => DevicesChanged?.Invoke(this, EventArgs.Empty);
    void IMMNotificationClient.OnPropertyValueChanged(string pwstrDeviceId, PropertyKey key) { }

    private void AttachDevices()
    {
        lock (_lock)
        {
            DetachDevicesLocked();

            try
            {
                _renderDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                ActiveOutputId = _renderDevice.ID;
                ActiveOutputName = CleanDeviceName(_renderDevice.FriendlyName);
                MasterVolume = _renderDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                IsMasterMuted = _renderDevice.AudioEndpointVolume.Mute;
                _renderDevice.AudioEndpointVolume.OnVolumeNotification += OnMasterVolumeNotification;
            }
            catch
            {
                _renderDevice = null;
            }

            try
            {
                _captureDevice = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                HasMicrophone = true;
                ActiveMicName = CleanDeviceName(_captureDevice.FriendlyName);
                MicVolume = _captureDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                IsMicMuted = _captureDevice.AudioEndpointVolume.Mute;
            }
            catch
            {
                HasMicrophone = false;
                _captureDevice = null;
            }
        }
    }

    private void DetachDevicesLocked()
    {
        if (_renderDevice is not null)
        {
            try { _renderDevice.AudioEndpointVolume.OnVolumeNotification -= OnMasterVolumeNotification; } catch { }
            try { _renderDevice.Dispose(); } catch { }
            _renderDevice = null;
        }
        if (_captureDevice is not null)
        {
            try { _captureDevice.Dispose(); } catch { }
            _captureDevice = null;
        }
    }

    private void OnMasterVolumeNotification(AudioVolumeNotificationData data)
    {
        var isExternal = !_suppressHudUntilNextExternal &&
                         (DateTimeOffset.UtcNow - _lastSelfWriteUtc).TotalMilliseconds > 280;
        _suppressHudUntilNextExternal = false;

        MasterVolume = data.MasterVolume;
        IsMasterMuted = data.Muted;
        MasterVolumeChanged?.Invoke(this, (data.MasterVolume, data.Muted, isExternal));
    }

    public void SetMasterVolume(float scalar)
    {
        lock (_lock)
        {
            if (_renderDevice is null) return;
            try
            {
                var clamped = Math.Clamp(scalar, 0f, 1f);
                _lastSelfWriteUtc = DateTimeOffset.UtcNow;
                _suppressHudUntilNextExternal = true;
                _renderDevice.AudioEndpointVolume.MasterVolumeLevelScalar = clamped;
                if (clamped > 0.01f && _renderDevice.AudioEndpointVolume.Mute)
                    _renderDevice.AudioEndpointVolume.Mute = false;
                MasterVolume = clamped;
                IsMasterMuted = _renderDevice.AudioEndpointVolume.Mute;
            }
            catch { }
        }
    }

    public void ToggleMasterMute()
    {
        lock (_lock)
        {
            if (_renderDevice is null) return;
            try
            {
                _lastSelfWriteUtc = DateTimeOffset.UtcNow;
                _suppressHudUntilNextExternal = true;
                var next = !_renderDevice.AudioEndpointVolume.Mute;
                _renderDevice.AudioEndpointVolume.Mute = next;
                IsMasterMuted = next;
            }
            catch { }
        }
    }

    public void SetMicVolume(float scalar)
    {
        lock (_lock)
        {
            if (_captureDevice is null) return;
            try
            {
                var clamped = Math.Clamp(scalar, 0f, 1f);
                _captureDevice.AudioEndpointVolume.MasterVolumeLevelScalar = clamped;
                if (clamped > 0.01f && _captureDevice.AudioEndpointVolume.Mute)
                    _captureDevice.AudioEndpointVolume.Mute = false;
                MicVolume = clamped;
                IsMicMuted = _captureDevice.AudioEndpointVolume.Mute;
            }
            catch { }
        }
    }

    public bool ToggleMicMute()
    {
        lock (_lock)
        {
            if (_captureDevice is null) return IsMicMuted;
            try
            {
                var next = !_captureDevice.AudioEndpointVolume.Mute;
                _captureDevice.AudioEndpointVolume.Mute = next;
                IsMicMuted = next;
                return next;
            }
            catch { return IsMicMuted; }
        }
    }

    public (float Left, float Mid, float Right) GetLiveAudioPeaks()
    {
        try
        {
            var dev = _renderDevice;
            if (dev is null || IsMasterMuted) return (0f, 0f, 0f);
            var meter = dev.AudioMeterInformation;
            var master = meter.MasterPeakValue;
            if (meter.PeakValues.Count >= 2)
            {
                var l = meter.PeakValues[0];
                var r = meter.PeakValues[1];
                return (l, master, r);
            }
            return (master * 0.85f, master, master * 0.9f);
        }
        catch
        {
            return (0f, 0f, 0f);
        }
    }

    public List<AudioDeviceItem> GetOutputDevices()
    {
        var list = new List<AudioDeviceItem>();
        try
        {
            string defaultId = "";
            try
            {
                using var def = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                defaultId = def.ID;
            }
            catch { }

            foreach (var dev in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
            {
                list.Add(new AudioDeviceItem
                {
                    Id = dev.ID,
                    FriendlyName = CleanDeviceName(dev.FriendlyName),
                    IsDefault = string.Equals(dev.ID, defaultId, StringComparison.OrdinalIgnoreCase)
                });
                dev.Dispose();
            }
        }
        catch { }
        return list;
    }

    public bool SetDefaultOutputDevice(string deviceId)
    {
        try
        {
            var policy = (IPolicyConfig)new PolicyConfigClient();
            policy.SetDefaultEndpoint(deviceId, ERole.eConsole);
            policy.SetDefaultEndpoint(deviceId, ERole.eMultimedia);
            policy.SetDefaultEndpoint(deviceId, ERole.eCommunications);
            AttachDevices();
            SessionsRefreshed?.Invoke(this, EventArgs.Empty);
            return true;
        }
        catch
        {
            return false;
        }
    }

    public List<AudioSessionItem> GetActiveSessions()
    {
        var results = new List<AudioSessionItem>();
        lock (_lock)
        {
            if (_renderDevice is null) AttachDevices();
            if (_renderDevice is null) return results;

            try
            {
                MasterVolume = _renderDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                IsMasterMuted = _renderDevice.AudioEndpointVolume.Mute;
                if (_captureDevice is not null)
                {
                    MicVolume = _captureDevice.AudioEndpointVolume.MasterVolumeLevelScalar;
                    IsMicMuted = _captureDevice.AudioEndpointVolume.Mute;
                }

                DisposeSessionControlsLocked();
                var mgr = _renderDevice.AudioSessionManager;
                mgr.RefreshSessions();
                var sessions = mgr.Sessions;
                var seenKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

                for (int i = 0; i < sessions.Count; i++)
                {
                    var ctrl = sessions[i];
                    if (ctrl.State == NAudio.CoreAudioApi.Interfaces.AudioSessionState.AudioSessionStateExpired)
                    {
                        try { ctrl.Dispose(); } catch { }
                        continue;
                    }

                    var isSys = ctrl.IsSystemSoundsSession;
                    var pid = (int)ctrl.GetProcessID;

                    string procName = isSys ? "System Sounds" : "";
                    string displayName = isSys ? "System Sounds" : ctrl.DisplayName;
                    ImageSource? icon = null;

                    if (!isSys && pid > 0)
                    {
                        try
                        {
                            using var p = Process.GetProcessById(pid);
                            procName = p.ProcessName;
                            if (string.IsNullOrWhiteSpace(displayName) || displayName.StartsWith('@'))
                                displayName = BeautifyProcessName(procName);
                        }
                        catch
                        {
                            try { ctrl.Dispose(); } catch { }
                            continue;
                        }

                        if (!_iconCache.TryGetValue(pid, out icon))
                        {
                            if (_iconCache.Count > 64) _iconCache.Clear();
                            icon = NativeMethods.ExtractAppIconForProcess(pid);
                            _iconCache[pid] = icon;
                        }
                    }

                    var key = isSys ? "__system__" : procName.ToLowerInvariant();
                    if (string.IsNullOrWhiteSpace(key)) key = $"pid_{pid}";

                    if (!seenKeys.Add(key))
                    {
                        _sessionControls[$"{key}#{i}"] = ctrl;
                        continue;
                    }

                    _sessionControls[key] = ctrl;
                    results.Add(new AudioSessionItem
                    {
                        SessionKey = key,
                        ProcessId = pid,
                        ProcessName = procName,
                        DisplayName = string.IsNullOrWhiteSpace(displayName) ? procName : displayName,
                        IsSystemSounds = isSys,
                        Volume = ctrl.SimpleAudioVolume.Volume,
                        IsMuted = ctrl.SimpleAudioVolume.Mute,
                        Icon = icon
                    });
                }
            }
            catch { }
        }

        results.Sort((a, b) =>
        {
            if (a.IsSystemSounds && !b.IsSystemSounds) return -1;
            if (!a.IsSystemSounds && b.IsSystemSounds) return 1;
            return string.Compare(a.DisplayName, b.DisplayName, StringComparison.OrdinalIgnoreCase);
        });
        return results;
    }

    public void SetSessionVolume(string sessionKey, float volume)
    {
        lock (_lock)
        {
            var clamped = Math.Clamp(volume, 0f, 1f);
            foreach (var kv in _sessionControls)
            {
                if (string.Equals(kv.Key, sessionKey, StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.StartsWith(sessionKey + "#", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        kv.Value.SimpleAudioVolume.Volume = clamped;
                        if (clamped > 0.01f && kv.Value.SimpleAudioVolume.Mute)
                            kv.Value.SimpleAudioVolume.Mute = false;
                    }
                    catch { }
                }
            }
        }
    }

    public bool ToggleSessionMute(string sessionKey)
    {
        lock (_lock)
        {
            bool newMute = false;
            bool decided = false;
            foreach (var kv in _sessionControls)
            {
                if (string.Equals(kv.Key, sessionKey, StringComparison.OrdinalIgnoreCase) ||
                    kv.Key.StartsWith(sessionKey + "#", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        if (!decided)
                        {
                            newMute = !kv.Value.SimpleAudioVolume.Mute;
                            decided = true;
                        }
                        kv.Value.SimpleAudioVolume.Mute = newMute;
                    }
                    catch { }
                }
            }
            return newMute;
        }
    }

    public AudioSessionItem? FindSessionForMediaApp(string sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId)) return null;
        var sessions = GetActiveSessions();
        var hint = MediaService.FormatSourceAppName(sourceAppId).ToLowerInvariant();
        return sessions.FirstOrDefault(s =>
            !s.IsSystemSounds &&
            (s.ProcessName.Contains(hint, StringComparison.OrdinalIgnoreCase) ||
             s.DisplayName.Contains(hint, StringComparison.OrdinalIgnoreCase) ||
             sourceAppId.Contains(s.ProcessName, StringComparison.OrdinalIgnoreCase)));
    }

    private static string CleanDeviceName(string friendly)
    {
        var idx = friendly.IndexOf('(');
        var clean = idx > 0 ? friendly[..idx].Trim() : friendly.Trim();
        return string.IsNullOrWhiteSpace(clean) ? "Speakers" : clean;
    }

    private static string BeautifyProcessName(string proc)
    {
        if (string.Equals(proc, "msedge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (string.Equals(proc, "chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (string.Equals(proc, "spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (string.Equals(proc, "discord", StringComparison.OrdinalIgnoreCase)) return "Discord";
        if (string.Equals(proc, "firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        return proc.Length > 1 ? char.ToUpperInvariant(proc[0]) + proc[1..] : proc;
    }

    private void DisposeSessionControlsLocked()
    {
        foreach (var ctrl in _sessionControls.Values)
        {
            try { ctrl.Dispose(); } catch { }
        }
        _sessionControls.Clear();
    }

    public void Dispose()
    {
        lock (_lock)
        {
            if (_callbackRegistered)
            {
                try { _enumerator.UnregisterEndpointNotificationCallback(this); } catch { }
                _callbackRegistered = false;
            }
            DetachDevicesLocked();
            DisposeSessionControlsLocked();
            _enumerator.Dispose();
        }
    }

    private enum ERole
    {
        eConsole = 0,
        eMultimedia = 1,
        eCommunications = 2
    }

    [ComImport, Guid("870af99c-171d-4f9e-af0d-e63df40c2bc9")]
    private class PolicyConfigClient { }

    [Guid("f8679f50-850a-41cf-9c72-430f290290c8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        int GetDeviceFormat(string pszDeviceName, bool bDefault, IntPtr ppFormat);
        int ResetDeviceFormat(string pszDeviceName);
        int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr mixFormat);
        int GetProcessingPeriod(string pszDeviceName, bool bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        int GetShareMode(string pszDeviceName, IntPtr pMode);
        int SetShareMode(string pszDeviceName, IntPtr mode);
        int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        int SetDefaultEndpoint([MarshalAs(UnmanagedType.LPWStr)] string pszDeviceName, ERole role);
        int SetEndpointVisibility(string pszDeviceName, bool bVisible);
    }
}
