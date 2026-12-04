using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Atoll.Models;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace Atoll.Services;

public sealed class NotificationService : IDisposable
{
    private readonly SettingsService _settings;
    private readonly List<InboxNotification> _notifications = [];
    private readonly HashSet<uint> _seenWindowsIds = [];
    private readonly object _lock = new();
    private UserNotificationListener? _listener;

    public bool HasPackageIdentity { get; private set; }
    public bool IsWindowsCaptureActive { get; private set; }
    public string CaptureStatusText { get; private set; } = "Local notifications. Connect Windows notifications in Settings to mirror Notification Center.";

    public IReadOnlyList<InboxNotification> Notifications
    {
        get { lock (_lock) return _notifications.ToList(); }
    }

    public event EventHandler? InboxChanged;
    public event EventHandler<InboxNotification>? NotificationArrived;

    public NotificationService(SettingsService settings)
    {
        _settings = settings;
    }

    public async Task StartAsync()
    {
        HasPackageIdentity = NativeMethods.HasPackageIdentity();
        if (!HasPackageIdentity)
        {
            IsWindowsCaptureActive = false;
            CaptureStatusText = "Local notifications. Connect Windows notifications in Settings to mirror Notification Center.";
            return;
        }

        try
        {
            _listener = UserNotificationListener.Current;
            var access = await _listener.RequestAccessAsync();
            if (access == UserNotificationListenerAccessStatus.Allowed)
            {
                IsWindowsCaptureActive = true;
                CaptureStatusText = "Connected to Windows Notification Center";
                _listener.NotificationChanged += OnWindowsNotificationChanged;
                await SyncWindowsNotificationsAsync(raisePeekForNew: false);
            }
            else
            {
                IsWindowsCaptureActive = false;
                CaptureStatusText = $"Windows Notification access: {access} (allow in Windows Settings → Privacy → Notifications)";
            }
        }
        catch (Exception ex)
        {
            IsWindowsCaptureActive = false;
            CaptureStatusText = $"Windows Notification Listener unavailable ({ex.Message})";
        }
    }

    private void OnWindowsNotificationChanged(UserNotificationListener sender, UserNotificationChangedEventArgs args)
    {
        _ = SyncWindowsNotificationsAsync(raisePeekForNew: args.ChangeKind == UserNotificationChangedKind.Added);
    }

    public async Task SyncWindowsNotificationsAsync(bool raisePeekForNew)
    {
        if (_listener is null || !IsWindowsCaptureActive) return;

        try
        {
            var toasts = await _listener.GetNotificationsAsync(NotificationKinds.Toast);
            var newlyAdded = new List<InboxNotification>();

            foreach (var n in toasts)
            {
                if (!_seenWindowsIds.Add(n.Id)) continue;

                var appName = n.AppInfo?.DisplayInfo?.DisplayName ?? "Windows";
                var appId = n.AppInfo?.AppUserModelId ?? appName;
                var binding = n.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric);
                var textElements = binding?.GetTextElements()?.Select(t => t.Text?.Trim()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? [];

                var title = textElements.Count > 0 ? textElements[0]! : appName;
                var body = textElements.Count > 1 ? string.Join(" · ", textElements.Skip(1)) : "";

                ImageSource? logo = null;
                try
                {
                    var logoStreamRef = n.AppInfo?.DisplayInfo?.GetLogo(new Windows.Foundation.Size(48, 48));
                    if (logoStreamRef is not null)
                    {
                        using var stream = await logoStreamRef.OpenReadAsync();
                        using var netStream = stream.AsStreamForRead();
                        using var ms = new MemoryStream();
                        await netStream.CopyToAsync(ms);
                        ms.Position = 0;
                        var bmp = new BitmapImage();
                        bmp.BeginInit();
                        bmp.CacheOption = BitmapCacheOption.OnLoad;
                        bmp.DecodePixelWidth = 48;
                        bmp.StreamSource = ms;
                        bmp.EndInit();
                        bmp.Freeze();
                        logo = bmp;
                    }
                }
                catch { }

                var item = new InboxNotification
                {
                    WindowsNotificationId = n.Id,
                    AppKey = appId.ToLowerInvariant(),
                    AppName = appName,
                    Title = title,
                    Body = body,
                    ReceivedAt = n.CreationTime,
                    AppIcon = logo,
                    AccentHex = PickAccentColor(appName),
                    AppGlyph = PickGlyph(appName)
                };

                lock (_lock)
                {
                    _notifications.Insert(0, item);
                    if (_notifications.Count > 60) _notifications.RemoveAt(_notifications.Count - 1);
                }
                newlyAdded.Add(item);
            }

            if (newlyAdded.Count > 0)
            {
                InboxChanged?.Invoke(this, EventArgs.Empty);
                if (raisePeekForNew && !IsWindowsDoNotDisturbActive())
                {
                    NotificationArrived?.Invoke(this, newlyAdded[0]);
                }
            }
        }
        catch { }
    }

    public InboxNotification PushLocalNotification(string appName, string title, string body, bool peek = true)
    {
        var cleanApp = string.IsNullOrWhiteSpace(appName) ? "Atoll" : appName.Trim();
        var item = new InboxNotification
        {
            AppKey = cleanApp.ToLowerInvariant(),
            AppName = cleanApp,
            Title = string.IsNullOrWhiteSpace(title) ? cleanApp : title.Trim(),
            Body = body?.Trim() ?? "",
            ReceivedAt = DateTimeOffset.Now,
            AccentHex = PickAccentColor(cleanApp),
            AppGlyph = PickGlyph(cleanApp)
        };

        lock (_lock)
        {
            _notifications.Insert(0, item);
            if (_notifications.Count > 60) _notifications.RemoveAt(_notifications.Count - 1);
        }

        InboxChanged?.Invoke(this, EventArgs.Empty);
        if (peek && _settings.Current.PeekIncomingNotifications && !IsWindowsDoNotDisturbActive())
        {
            NotificationArrived?.Invoke(this, item);
        }
        return item;
    }

    public void Dismiss(InboxNotification item)
    {
        lock (_lock) _notifications.Remove(item);
        if (item.WindowsNotificationId is uint wid && _listener is not null && IsWindowsCaptureActive)
        {
            try { _listener.RemoveNotification(wid); } catch { }
        }
        InboxChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearAll(string? appKeyFilter = null)
    {
        List<InboxNotification> removed;
        lock (_lock)
        {
            if (string.IsNullOrEmpty(appKeyFilter))
            {
                removed = _notifications.ToList();
                _notifications.Clear();
            }
            else
            {
                removed = _notifications.Where(n => n.AppKey == appKeyFilter).ToList();
                _notifications.RemoveAll(n => n.AppKey == appKeyFilter);
            }
        }

        if (_listener is not null && IsWindowsCaptureActive)
        {
            foreach (var r in removed)
            {
                if (r.WindowsNotificationId is uint wid)
                {
                    try { _listener.RemoveNotification(wid); } catch { }
                }
            }
        }

        InboxChanged?.Invoke(this, EventArgs.Empty);
    }

    public static bool IsWindowsDoNotDisturbActive()
    {
        try
        {
            if (NativeMethods.SHQueryUserNotificationState(out var state) == 0)
            {
                return state is NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_QUIET_TIME
                    or NativeMethods.QUERY_USER_NOTIFICATION_STATE.QUNS_PRESENTATION_MODE;
            }
        }
        catch { }
        return false;
    }

    private static string PickAccentColor(string app)
    {
        var lower = app.ToLowerInvariant();
        if (lower.Contains("mail") || lower.Contains("outlook")) return "#0A84FF";
        if (lower.Contains("teams") || lower.Contains("discord")) return "#6E56CF";
        if (lower.Contains("slack") || lower.Contains("whatsapp") || lower.Contains("message")) return "#30D158";
        if (lower.Contains("chrome") || lower.Contains("edge")) return "#FF9F0A";
        if (lower.Contains("claude") || lower.Contains("code")) return "#D97757";
        return "#5AC8FA";
    }

    private static string PickGlyph(string app)
    {
        var lower = app.ToLowerInvariant();
        if (lower.Contains("mail") || lower.Contains("outlook")) return "\uE715";
        if (lower.Contains("teams") || lower.Contains("discord") || lower.Contains("slack") || lower.Contains("message")) return "\uE8BD";
        if (lower.Contains("phone")) return "\uE8EA";
        if (lower.Contains("chrome") || lower.Contains("edge")) return "\uE774";
        if (lower.Contains("claude") || lower.Contains("terminal") || lower.Contains("code")) return "\uE756";
        return "\uEA8F";
    }

    public void Dispose()
    {
        if (_listener is not null)
        {
            try { _listener.NotificationChanged -= OnWindowsNotificationChanged; } catch { }
        }
    }
}
