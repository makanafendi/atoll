using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Atoll.Models;
using Windows.Media;
using Windows.Media.Control;
using Windows.Storage.Streams;

namespace Atoll.Services;

public sealed class MediaService : IDisposable
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _currentSession;
    private string? _preferredSourceAppId;
    private string _lastTrackKey = "";
    private Color? _heldAccent;
    private ImageSource? _heldThumbnail;
    private bool _disposed;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);

    public MediaTrackInfo Current { get; private set; } = new();
    public event EventHandler<MediaTrackInfo>? StateChanged;
    public event EventHandler<MediaTrackInfo>? TrackChanged;

    public List<(string SourceAppId, string DisplayName, bool IsCurrent, bool IsPlaying)> GetAvailableSessions()
    {
        var list = new List<(string, string, bool, bool)>();
        if (_manager is null) return list;
        try
        {
            var currentId = _currentSession?.SourceAppUserModelId ?? "";
            foreach (var s in _manager.GetSessions())
            {
                var id = s.SourceAppUserModelId ?? "";
                if (string.IsNullOrWhiteSpace(id)) continue;
                var pb = s.GetPlaybackInfo();
                bool playing = pb?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
                list.Add((id, FormatSourceAppName(id), string.Equals(id, currentId, StringComparison.OrdinalIgnoreCase), playing));
            }
        }
        catch { }
        return list;
    }

    public async Task SelectSessionAsync(string sourceAppId)
    {
        if (_manager is null) return;
        _preferredSourceAppId = sourceAppId;
        try
        {
            var match = _manager.GetSessions()
                .FirstOrDefault(s => string.Equals(s.SourceAppUserModelId, sourceAppId, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                AttachToSession(match);
                await RefreshAsync();
            }
        }
        catch { }
    }

    public async Task StartAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            _manager.SessionsChanged += OnSessionsListChanged;
            AttachToSession(_manager.GetCurrentSession());
            await RefreshAsync();
        }
        catch
        {
        }
    }

    private void OnSessionsListChanged(GlobalSystemMediaTransportControlsSessionManager sender, SessionsChangedEventArgs args)
    {
        if (!string.IsNullOrEmpty(_preferredSourceAppId))
        {
            var preferred = sender.GetSessions().FirstOrDefault(s =>
                string.Equals(s.SourceAppUserModelId, _preferredSourceAppId, StringComparison.OrdinalIgnoreCase));
            if (preferred is not null)
            {
                AttachToSession(preferred);
                _ = RefreshAsync();
                return;
            }
            _preferredSourceAppId = null;
        }
        AttachToSession(sender.GetCurrentSession());
        _ = RefreshAsync();
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        _preferredSourceAppId = null;
        AttachToSession(sender.GetCurrentSession());
        _ = RefreshAsync();
    }

    private void AttachToSession(GlobalSystemMediaTransportControlsSession? session)
    {
        if (_currentSession is not null)
        {
            try
            {
                _currentSession.MediaPropertiesChanged -= OnSessionChanged;
                _currentSession.PlaybackInfoChanged -= OnSessionChanged;
                _currentSession.TimelinePropertiesChanged -= OnSessionChanged;
            }
            catch { }
        }

        _currentSession = session;
        if (_currentSession is not null)
        {
            _currentSession.MediaPropertiesChanged += OnSessionChanged;
            _currentSession.PlaybackInfoChanged += OnSessionChanged;
            _currentSession.TimelinePropertiesChanged += OnSessionChanged;
        }
    }

    private void OnSessionChanged(GlobalSystemMediaTransportControlsSession sender, object args)
    {
        _ = RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        await _refreshLock.WaitAsync();
        try
        {
            var session = _currentSession ?? _manager?.GetCurrentSession();
            if (session is null)
            {
                if (!Current.HasSession) return;
                var empty = new MediaTrackInfo();
                Current = empty;
                _lastTrackKey = "";
                _heldAccent = null;
                _heldThumbnail = null;
                StateChanged?.Invoke(this, empty);
                return;
            }

            GlobalSystemMediaTransportControlsSessionMediaProperties? props = null;
            try { props = await session.TryGetMediaPropertiesAsync(); } catch { }

            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var controls = playback?.Controls;

            var rawTitle = props?.Title?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(rawTitle) ||
                string.Equals(rawTitle, "[object Object]", StringComparison.OrdinalIgnoreCase))
            {
                rawTitle = "Music";
            }

            var artist = props?.Artist?.Trim() ?? "";
            if (string.Equals(artist, "[object Object]", StringComparison.OrdinalIgnoreCase))
                artist = "";

            var album = props?.AlbumTitle?.Trim() ?? "";
            var sourceId = session.SourceAppUserModelId ?? "";
            var appDisplay = FormatSourceAppName(sourceId);
            var candidateKey = $"{sourceId}|{rawTitle}|{artist}";
            var sameTrack = !string.IsNullOrEmpty(rawTitle) &&
                            string.Equals(_lastTrackKey, candidateKey, StringComparison.Ordinal);

            ImageSource? thumb = sameTrack ? _heldThumbnail : null;
            Color? accent = sameTrack ? _heldAccent : null;
            if (props?.Thumbnail is not null && (!sameTrack || thumb is null))
            {
                thumb = await LoadThumbnailAsync(props.Thumbnail);
                if (thumb is BitmapSource bmp)
                    accent = ExtractVibrantAccent(bmp);
            }
            if (sameTrack)
            {
                if (_heldAccent.HasValue) accent = _heldAccent;
                else _heldAccent = accent;
                if (_heldThumbnail is null) _heldThumbnail = thumb;
            }
            else
            {
                _heldAccent = accent;
                _heldThumbnail = thumb;
            }

            var repeatMode = playback?.AutoRepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.Track => "Track",
                MediaPlaybackAutoRepeatMode.List => "List",
                _ => "None"
            };

            var info = new MediaTrackInfo
            {
                HasSession = true,
                IsPlaying = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing,
                Title = rawTitle,
                Artist = artist,
                Album = album,
                SourceAppId = sourceId,
                SourceAppDisplayName = appDisplay,
                Position = timeline?.Position ?? TimeSpan.Zero,
                Duration = timeline?.EndTime ?? TimeSpan.Zero,
                CanPlayPause = controls?.IsPlayPauseToggleEnabled == true || controls?.IsPlayEnabled == true || controls?.IsPauseEnabled == true,
                CanNext = controls?.IsNextEnabled == true,
                CanPrevious = controls?.IsPreviousEnabled == true,
                CanSeek = controls?.IsPlaybackPositionEnabled == true,
                IsShuffleEnabled = playback?.IsShuffleActive == true,
                RepeatMode = repeatMode,
                Thumbnail = thumb,
                AccentColor = accent,
                LastPositionUpdateUtc = timeline?.LastUpdatedTime ?? DateTimeOffset.UtcNow
            };

            var prev = Current;
            var isNewTrack = !string.IsNullOrEmpty(info.Title) &&
                             info.HasSession &&
                             !string.Equals(_lastTrackKey, info.TrackKey, StringComparison.Ordinal);

            var positionJumped = Math.Abs((info.Position - prev.EstimatedPosition).TotalSeconds) > 1.5;
            var visualOrControlChanged =
                isNewTrack ||
                prev.HasSession != info.HasSession ||
                prev.IsPlaying != info.IsPlaying ||
                prev.Title != info.Title ||
                prev.Artist != info.Artist ||
                prev.Album != info.Album ||
                prev.SourceAppId != info.SourceAppId ||
                prev.Duration != info.Duration ||
                prev.CanPlayPause != info.CanPlayPause ||
                prev.CanNext != info.CanNext ||
                prev.CanPrevious != info.CanPrevious ||
                prev.CanSeek != info.CanSeek ||
                prev.IsShuffleEnabled != info.IsShuffleEnabled ||
                prev.RepeatMode != info.RepeatMode ||
                !ReferenceEquals(prev.Thumbnail, info.Thumbnail) ||
                positionJumped;

            Current = info;
            if (isNewTrack)
            {
                _lastTrackKey = info.TrackKey;
                TrackChanged?.Invoke(this, info);
            }
            if (visualOrControlChanged)
                StateChanged?.Invoke(this, info);
        }
        catch
        {
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static Color ExtractVibrantAccent(BitmapSource source)
    {
        try
        {
            var converted = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0);
            int w = converted.PixelWidth;
            int h = converted.PixelHeight;
            if (w <= 0 || h <= 0) return Color.FromRgb(124, 109, 248);

            int stride = w * 4;
            var pixels = new byte[h * stride];
            converted.CopyPixels(pixels, stride, 0);

            double sumR = 0, sumG = 0, sumB = 0, weightSum = 0;
            int stepX = Math.Max(1, w / 14);
            int stepY = Math.Max(1, h / 14);

            for (int y = 0; y < h; y += stepY)
            {
                for (int x = 0; x < w; x += stepX)
                {
                    int idx = y * stride + x * 4;
                    byte b = pixels[idx];
                    byte g = pixels[idx + 1];
                    byte r = pixels[idx + 2];

                    int max = Math.Max(r, Math.Max(g, b));
                    int min = Math.Min(r, Math.Min(g, b));
                    double luma = (0.299 * r + 0.587 * g + 0.114 * b) / 255.0;
                    if (luma < 0.12 || luma > 0.92) continue;

                    double sat = max > 0 ? (double)(max - min) / max : 0;
                    double weight = 0.25 + sat * 2.5;
                    sumR += r * weight;
                    sumG += g * weight;
                    sumB += b * weight;
                    weightSum += weight;
                }
            }

            if (weightSum < 0.01) return Color.FromRgb(124, 109, 248);
            return Color.FromRgb(
                (byte)Math.Clamp(sumR / weightSum * 1.15, 50, 245),
                (byte)Math.Clamp(sumG / weightSum * 1.15, 50, 245),
                (byte)Math.Clamp(sumB / weightSum * 1.15, 50, 245));
        }
        catch
        {
            return Color.FromRgb(124, 109, 248);
        }
    }

    private static async Task<ImageSource?> LoadThumbnailAsync(IRandomAccessStreamReference thumbRef)
    {
        try
        {
            using var stream = await thumbRef.OpenReadAsync();
            using var netStream = stream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            ms.Position = 0;

            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 128;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session is null) return;
        try
        {
            await session.TryTogglePlayPauseAsync();
            await Task.Delay(120);
            await RefreshAsync();
        }
        catch { }
    }

    public async Task NextAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session is null) return;
        try { await session.TrySkipNextAsync(); } catch { }
    }

    public async Task PreviousAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session is null) return;
        try { await session.TrySkipPreviousAsync(); } catch { }
    }

    public async Task SeekAsync(TimeSpan position)
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session is null) return;
        try
        {
            var ticks = Math.Max(0, position.Ticks);
            await session.TryChangePlaybackPositionAsync(ticks);
            await Task.Delay(100);
            await RefreshAsync();
        }
        catch { }
    }

    public async Task ToggleShuffleAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session is null) return;
        try
        {
            await session.TryChangeShuffleActiveAsync(!Current.IsShuffleEnabled);
            await RefreshAsync();
        }
        catch { }
    }

    public async Task CycleRepeatAsync()
    {
        var session = _currentSession ?? _manager?.GetCurrentSession();
        if (session is null) return;
        try
        {
            var next = Current.RepeatMode switch
            {
                "None" => MediaPlaybackAutoRepeatMode.List,
                "List" => MediaPlaybackAutoRepeatMode.Track,
                _ => MediaPlaybackAutoRepeatMode.None
            };
            await session.TryChangeAutoRepeatModeAsync(next);
            await RefreshAsync();
        }
        catch { }
    }

    public void FocusSourceApp()
    {
        var appId = Current.SourceAppId;
        if (string.IsNullOrWhiteSpace(appId)) return;

        var hint = FormatSourceAppName(appId).ToLowerInvariant();
        try
        {
            var procs = Process.GetProcesses();
            try
            {
                foreach (var proc in procs)
                {
                    try
                    {
                        if (proc.MainWindowHandle == IntPtr.Zero) continue;
                        var pname = proc.ProcessName.ToLowerInvariant();
                        if (pname.Contains(hint) || hint.Contains(pname) ||
                            appId.Contains(pname, StringComparison.OrdinalIgnoreCase))
                        {
                            NativeMethods.FocusProcessWindow(proc.Id);
                            return;
                        }
                    }
                    catch { }
                }
            }
            finally
            {
                foreach (var proc in procs)
                {
                    try { proc.Dispose(); } catch { }
                }
            }
        }
        catch { }
    }

    public static string FormatSourceAppName(string sourceAppId)
    {
        if (string.IsNullOrWhiteSpace(sourceAppId)) return "Media";
        var cleaned = sourceAppId;
        var bang = cleaned.IndexOf('!');
        if (bang > 0) cleaned = cleaned[..bang];
        if (cleaned.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned[..^4];
        if (cleaned.Contains("Spotify", StringComparison.OrdinalIgnoreCase)) return "Spotify";
        if (cleaned.Contains("Chrome", StringComparison.OrdinalIgnoreCase)) return "Chrome";
        if (cleaned.Contains("msedge", StringComparison.OrdinalIgnoreCase) || cleaned.Contains("Edge", StringComparison.OrdinalIgnoreCase)) return "Edge";
        if (cleaned.Contains("Firefox", StringComparison.OrdinalIgnoreCase)) return "Firefox";
        if (cleaned.Contains("AppleMusic", StringComparison.OrdinalIgnoreCase)) return "Apple Music";
        if (cleaned.Contains("vlc", StringComparison.OrdinalIgnoreCase)) return "VLC";
        var lastDot = cleaned.LastIndexOf('.');
        if (lastDot >= 0 && lastDot < cleaned.Length - 1) cleaned = cleaned[(lastDot + 1)..];
        var lastUnderscore = cleaned.IndexOf('_');
        if (lastUnderscore > 0) cleaned = cleaned[..lastUnderscore];
        return string.IsNullOrWhiteSpace(cleaned) ? "Media" : cleaned;
    }

    public void Dispose()
    {
        _disposed = true;
        AttachToSession(null);
        if (_manager is not null)
        {
            try { _manager.CurrentSessionChanged -= OnCurrentSessionChanged; } catch { }
            try { _manager.SessionsChanged -= OnSessionsListChanged; } catch { }
        }
        _refreshLock.Dispose();
    }
}
