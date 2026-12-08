using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using Atoll.Models;

namespace Atoll.Services;

public sealed class CalendarService : IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly Regex UrlRegex = new(@"https?://[^\s<>""'\\]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly SettingsService _settings;
    private readonly string _storePath;
    private readonly List<CalendarEventItem> _localEvents = [];
    private Dictionary<string, List<CalendarEventItem>> _feedEvents = [];
    private int _syncGeneration;
    private readonly HashSet<string> _peekedEventIds = [];
    private readonly DispatcherTimer _checkTimer;
    private readonly DispatcherTimer _syncTimer;

    public string LastSyncStatus { get; private set; } = "Local calendar ready";

    public event EventHandler? EventsChanged;
    public event EventHandler<CalendarEventItem>? UpcomingMeetingPeek;

    public CalendarService(SettingsService settings)
    {
        _settings = settings;
        _storePath = Path.Combine(settings.DataDirectory, "calendar.json");
        LoadLocal();

        _checkTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(30)
        };
        _checkTimer.Tick += (_, _) => CheckUpcomingMeetingPeeks();

        _syncTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(15)
        };
        _syncTimer.Tick += (_, _) => _ = SyncFeedsAsync();
    }

    public void Start()
    {
        _checkTimer.Start();
        _syncTimer.Start();
        if (_settings.Current.CalendarIcsUrls.Count > 0)
            _ = SyncFeedsAsync();
    }

    public List<CalendarEventItem> GetUpcomingEvents(int maxDaysAhead = 7)
    {
        var now = DateTimeOffset.Now;
        var horizon = now.Date.AddDays(maxDaysAhead + 1);
        return _localEvents
            .Concat(_feedEvents.Values.SelectMany(events => events))
            .Where(e => e.End >= now.AddMinutes(-5) && e.Start <= horizon)
            .OrderBy(e => e.Start)
            .ToList();
    }

    public CalendarEventItem? GetNextEvent() => GetUpcomingEvents(3).FirstOrDefault();

    public CalendarEventItem AddQuickEvent(string title, DateTimeOffset start, int durationMinutes = 30, string location = "", string meetingUrl = "")
    {
        var ev = new CalendarEventItem
        {
            Title = string.IsNullOrWhiteSpace(title) ? "Reminder" : title.Trim(),
            Start = start,
            End = start.AddMinutes(Math.Clamp(durationMinutes, 5, 480)),
            Location = location.Trim(),
            MeetingUrl = meetingUrl.Trim(),
            Source = "Local",
            IsLocal = true,
            AccentHex = "#0A84FF"
        };
        _localEvents.Add(ev);
        SaveLocal();
        EventsChanged?.Invoke(this, EventArgs.Empty);
        return ev;
    }

    public void DeleteLocalEvent(CalendarEventItem ev)
    {
        if (_localEvents.Remove(ev))
        {
            SaveLocal();
            EventsChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public async Task SyncFeedsAsync()
    {
        var generation = ++_syncGeneration;
        var urls = _settings.Current.CalendarIcsUrls
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToList();

        if (urls.Count == 0)
        {
            _feedEvents.Clear();
            LastSyncStatus = "No .ics feeds configured (local events active)";
            EventsChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        var fetched = new Dictionary<string, List<CalendarEventItem>>();
        int okCount = 0;

        foreach (var rawUrl in urls)
        {
            try
            {
                var url = rawUrl;
                if (url.StartsWith("webcal://", StringComparison.OrdinalIgnoreCase))
                    url = "https://" + url["webcal://".Length..];

                var ics = await Http.GetStringAsync(url);
                if (!ics.TrimStart('\uFEFF').TrimStart().StartsWith("BEGIN:VCALENDAR", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("Expected an iCalendar feed.");
                var host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "ICS";
                fetched[rawUrl] = ParseIcs(ics, host);
                okCount++;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or InvalidDataException or UriFormatException or InvalidOperationException or NotSupportedException)
            {
                if (_feedEvents.TryGetValue(rawUrl, out var previous))
                    fetched[rawUrl] = previous;
            }
            if (generation != _syncGeneration) return;
        }

        _feedEvents = fetched;
        LastSyncStatus = okCount > 0
            ? $"Synced {okCount}/{urls.Count} feed(s) · {DateTime.Now:h:mm tt}"
            : fetched.Count > 0 ? "Refresh failed. Showing the last synced events." : "Could not refresh calendar feeds.";
        EventsChanged?.Invoke(this, EventArgs.Empty);
    }

    private void CheckUpcomingMeetingPeeks()
    {
        if (_localEvents.Count == 0 && _feedEvents.Count == 0) return;
        var peekMins = Math.Clamp(_settings.Current.CalendarPeekMinutesBefore, 1, 60);
        var now = DateTimeOffset.Now;

        foreach (var ev in GetUpcomingEvents(1))
        {
            if (ev.IsAllDay) continue;
            var minsUntil = (ev.Start - now).TotalMinutes;
            if (minsUntil > 0 && minsUntil <= peekMins && _peekedEventIds.Add(ev.Id))
            {
                UpcomingMeetingPeek?.Invoke(this, ev);
                break;
            }
        }
    }

    private static List<CalendarEventItem> ParseIcs(string ics, string source)
    {
        var list = new List<CalendarEventItem>();
        var unfolded = ics.Replace("\r\n ", "").Replace("\r\n\t", "").Replace("\n ", "").Replace("\n\t", "");
        var lines = unfolded.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);

        bool inEvent = false;
        string summary = "", location = "", desc = "", uid = "", urlProp = "";
        DateTimeOffset? dtStart = null, dtEnd = null;
        bool isAllDay = false;

        var windowStart = DateTimeOffset.Now.AddDays(-1);
        var windowEnd = DateTimeOffset.Now.AddDays(14);

        foreach (var line in lines)
        {
            if (line.Equals("BEGIN:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                inEvent = true;
                summary = location = desc = uid = urlProp = "";
                dtStart = dtEnd = null;
                isAllDay = false;
                continue;
            }

            if (line.Equals("END:VEVENT", StringComparison.OrdinalIgnoreCase))
            {
                if (inEvent && dtStart.HasValue && !string.IsNullOrWhiteSpace(summary))
                {
                    var start = dtStart.Value;
                    var end = dtEnd ?? (isAllDay ? start.AddDays(1) : start.AddMinutes(30));
                    if (end >= windowStart && start <= windowEnd)
                    {
                        var joinUrl = ExtractMeetingUrl(urlProp, location, desc);
                        list.Add(new CalendarEventItem
                        {
                            Id = string.IsNullOrEmpty(uid) ? Guid.NewGuid().ToString("N")[..10] : uid,
                            Title = UnescapeIcs(summary),
                            Start = start,
                            End = end,
                            IsAllDay = isAllDay,
                            Location = UnescapeIcs(location),
                            MeetingUrl = joinUrl,
                            Source = source,
                            IsLocal = false,
                            AccentHex = "#5E5CE6"
                        });
                    }
                }
                inEvent = false;
                continue;
            }

            if (!inEvent) continue;
            var colon = line.IndexOf(':');
            if (colon <= 0) continue;

            var keyPart = line[..colon];
            var val = line[(colon + 1)..].Trim();
            var keyName = keyPart.Split(';')[0].ToUpperInvariant();

            switch (keyName)
            {
                case "UID": uid = val; break;
                case "SUMMARY": summary = val; break;
                case "LOCATION": location = val; break;
                case "DESCRIPTION": desc = val; break;
                case "URL": urlProp = val; break;
                case "DTSTART":
                    dtStart = ParseIcsDateTime(keyPart, val, out var allDay);
                    isAllDay = allDay;
                    break;
                case "DTEND":
                    dtEnd = ParseIcsDateTime(keyPart, val, out _);
                    break;
            }
        }

        return list;
    }

    private static DateTimeOffset? ParseIcsDateTime(string keyPart, string val, out bool isAllDay)
    {
        isAllDay = val.Length == 8;
        if (val.Length == 8 && DateTime.TryParseExact(val, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
        {
            isAllDay = true;
            return new DateTimeOffset(d, TimeZoneInfo.Local.GetUtcOffset(d));
        }

        if (val.EndsWith('Z') && DateTime.TryParseExact(val, "yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
        {
            return new DateTimeOffset(utc, TimeSpan.Zero).ToLocalTime();
        }

        if (DateTime.TryParseExact(val, "yyyyMMdd'T'HHmmss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
        {
            var zoneParam = keyPart.Split(';').FirstOrDefault(p => p.StartsWith("TZID=", StringComparison.OrdinalIgnoreCase));
            if (zoneParam is not null && TimeZoneInfo.TryFindSystemTimeZoneById(zoneParam[5..].Trim('"'), out var zone))
                return new DateTimeOffset(local, zone.GetUtcOffset(local)).ToLocalTime();
            return new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));
        }

        return null;
    }

    private static string ExtractMeetingUrl(params string[] fields)
    {
        foreach (var f in fields)
        {
            if (string.IsNullOrWhiteSpace(f)) continue;
            var matches = UrlRegex.Matches(UnescapeIcs(f));
            foreach (Match m in matches)
            {
                var u = m.Value.TrimEnd(')', '.', ',', ';');
                if (u.Contains("meet.google.com", StringComparison.OrdinalIgnoreCase) ||
                    u.Contains("zoom.us", StringComparison.OrdinalIgnoreCase) ||
                    u.Contains("teams.microsoft.com", StringComparison.OrdinalIgnoreCase) ||
                    u.Contains("webex.com", StringComparison.OrdinalIgnoreCase))
                    return u;
            }
        }
        return "";
    }

    private static string UnescapeIcs(string s) =>
        s.Replace("\\n", " ").Replace("\\,", ",").Replace("\\;", ";").Replace("\\\\", "\\");

    private void LoadLocal()
    {
        try
        {
            if (File.Exists(_storePath))
            {
                var loaded = JsonSerializer.Deserialize<List<CalendarEventItem>>(File.ReadAllText(_storePath), JsonOptions);
                if (loaded is not null)
                {
                    _localEvents.Clear();
                    _localEvents.AddRange(loaded);
                }
            }
        }
        catch { }
    }

    private void SaveLocal()
    {
        try { LocalStore.WriteText(_storePath, JsonSerializer.Serialize(_localEvents, JsonOptions)); }
        catch { }
    }

    public void Dispose()
    {
        _syncGeneration++;
        _checkTimer.Stop();
        _syncTimer.Stop();
    }
}
