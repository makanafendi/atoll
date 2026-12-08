using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class NowPlayingWidget : UserControl, IWidgetEscapeHandler
{
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly SettingsService _settings;
    private readonly DispatcherTimer _progressTimer;
    private bool _isSeeking;
    private bool _isSeekHover;
    private bool _isDraggingAppVol;
    private AudioSessionItem? _matchedAppSession;
    private string? _matchedSourceAppId;
    private Color? _lastGlowColor;

    private static readonly SolidColorBrush SessionPlayingBrush = Freeze(Color.FromRgb(48, 209, 88));
    private static readonly SolidColorBrush SessionPausedBrush = Freeze(Color.FromRgb(142, 142, 154));
    private static readonly SolidColorBrush ControlDimBrush = Freeze(Color.FromRgb(138, 138, 152));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public NowPlayingWidget(MediaService media, AudioService audio, SettingsService settings)
    {
        InitializeComponent();
        _media = media;
        _audio = audio;
        _settings = settings;

        IslandInteractionGuard.Attach(SessionPopup);

        _progressTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _progressTimer.Tick += (_, _) => UpdateProgressBarOnly();

        _media.StateChanged += (_, info) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(info); });
        _audio.SessionsRefreshed += (_, _) => _matchedSourceAppId = null;
        _settings.SettingsChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;
            UpdateAdaptiveGlow(_media.Current.Thumbnail, _media.Current.AccentColor, force: true);
            RefreshMarquee();
        });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                _ = _media.RefreshAsync();
                Render(_media.Current);
                _progressTimer.Start();
            }
            else
            {
                _progressTimer.Stop();
                StopMarquee();
                SessionPopup.IsOpen = false;
            }
        };

        Render(_media.Current);
    }

    public bool TryHandleEscape()
    {
        if (SessionPopup.IsOpen)
        {
            SessionPopup.IsOpen = false;
            return true;
        }
        return false;
    }

    private void Render(MediaTrackInfo info)
    {
        var nextTitle = info.HasSession ? info.Title : "Nothing playing";
        if (TitleText.Text != nextTitle)
        {
            TitleText.Text = nextTitle;
            if (AnimationsEnabled)
            {
                TitleViewport.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RefreshMarquee);
        }

        ArtistText.Text = info.HasSession
            ? (string.IsNullOrWhiteSpace(info.Artist) ? info.SourceAppDisplayName : info.Artist)
            : "Play audio in Spotify, Chrome, or any Windows app";

        if (!ReferenceEquals(AlbumArtImage.Source, info.Thumbnail))
        {
            var hadArt = AlbumArtImage.Source is not null;
            AlbumArtImage.Source = info.Thumbnail;
            if (hadArt && info.Thumbnail is not null && AnimationsEnabled)
            {
                AlbumArtImage.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(300))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }
        }
        FallbackArtGlyph.Visibility = info.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;
        UpdateAdaptiveGlow(info.Thumbnail, info.AccentColor, force: false);

        var sessions = _media.GetAvailableSessions();
        if (info.HasSession || sessions.Count > 0)
        {
            SessionSwitcherBtn.Visibility = Visibility.Visible;
            SessionNameText.Text = string.IsNullOrWhiteSpace(info.SourceAppDisplayName) ? "Media" : info.SourceAppDisplayName;
            SessionDot.Fill = info.IsPlaying ? SessionPlayingBrush : SessionPausedBrush;
            SessionChevron.Visibility = sessions.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            SessionSwitcherBtn.ToolTip = sessions.Count > 1
                ? $"Switch player ({sessions.Count} active)"
                : $"Playing from {SessionNameText.Text}";
        }
        else
        {
            SessionSwitcherBtn.Visibility = Visibility.Collapsed;
        }

        PlayIconPath.Visibility = info.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
        PauseIconPath.Visibility = info.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
        ShuffleBtn.Foreground = info.IsShuffleEnabled ? Brushes.White : ControlDimBrush;
        RepeatBtn.Content = info.RepeatMode == "Track" ? "\uE8ED" : "\uE8EE";
        RepeatBtn.Foreground = info.RepeatMode != "None" ? Brushes.White : ControlDimBrush;

        GoToAppBtn.ToolTip = info.HasSession ? $"Open {info.SourceAppDisplayName}" : "Open media app";
        GoToAppBtn.IsEnabled = info.HasSession;

        if (!info.HasSession)
        {
            _matchedAppSession = null;
            _matchedSourceAppId = null;
        }
        else if (!string.Equals(_matchedSourceAppId, info.SourceAppId, StringComparison.OrdinalIgnoreCase))
        {
            _matchedSourceAppId = info.SourceAppId;
            _matchedAppSession = _audio.FindSessionForMediaApp(info.SourceAppId);
        }
        UpdateAppVolumeVisuals();
        UpdateProgressBarOnly();
    }

    private void OnSessionSwitcherClick(object sender, RoutedEventArgs e)
    {
        SessionListPanel.Children.Clear();
        var sessions = _media.GetAvailableSessions();

        if (sessions.Count == 0)
        {
            SessionListPanel.Children.Add(new TextBlock
            {
                Text = "No active media players",
                Foreground = new SolidColorBrush(Color.FromRgb(146, 146, 158)),
                FontSize = 11.5,
                Margin = new Thickness(10, 6, 10, 6)
            });
        }
        else
        {
            foreach (var s in sessions)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                row.Children.Add(new Ellipse
                {
                    Width = 5.5,
                    Height = 5.5,
                    Fill = new SolidColorBrush(s.IsPlaying ? Color.FromRgb(48, 209, 88) : Color.FromRgb(126, 126, 138)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 8, 0)
                });
                row.Children.Add(new TextBlock
                {
                    Text = s.DisplayName,
                    Foreground = new SolidColorBrush(s.IsCurrent ? Colors.White : Color.FromRgb(190, 190, 202)),
                    FontWeight = s.IsCurrent ? FontWeights.SemiBold : FontWeights.Normal,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                });

                var btn = new Button
                {
                    Style = TryFindResource("IslandGhostButton") as Style,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(10, 6, 10, 6),
                    Background = s.IsCurrent ? new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)) : Brushes.Transparent,
                    Content = row
                };
                var appId = s.SourceAppId;
                btn.Click += (_, _) =>
                {
                    SessionPopup.IsOpen = false;
                    _ = _media.SelectSessionAsync(appId);
                };
                SessionListPanel.Children.Add(btn);
            }
        }

        SessionPopup.IsOpen = true;
    }

    private void UpdateAdaptiveGlow(ImageSource? thumb, Color? precomputedAccent, bool force)
    {
        if (!_settings.Current.EnableAdaptiveMediaGlow || (precomputedAccent is null && thumb is not BitmapSource))
        {
            _lastGlowColor = null;
            AmbientGlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
            return;
        }

        var vibrant = precomputedAccent ?? ExtractVibrantAccent((BitmapSource)thumb!);
        if (!force && _lastGlowColor is Color held && held == vibrant) return;
        _lastGlowColor = vibrant;

        GlowStopInner.Color = Color.FromArgb(64, vibrant.R, vibrant.G, vibrant.B);
        if (AmbientGlowLayer.Opacity < 0.5)
            AmbientGlowLayer.BeginAnimation(OpacityProperty, new DoubleAnimation(0.85, TimeSpan.FromMilliseconds(420)));
        else
        {
            AmbientGlowLayer.BeginAnimation(OpacityProperty, null);
            AmbientGlowLayer.Opacity = 0.85;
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
            byte ar = (byte)Math.Clamp(sumR / weightSum * 1.12, 40, 245);
            byte ag = (byte)Math.Clamp(sumG / weightSum * 1.12, 40, 245);
            byte ab = (byte)Math.Clamp(sumB / weightSum * 1.12, 40, 245);
            return Color.FromRgb(ar, ag, ab);
        }
        catch
        {
            return Color.FromRgb(124, 109, 248);
        }
    }

    private void OnTitleViewportSizeChanged(object sender, SizeChangedEventArgs e) => RefreshMarquee();

    private bool AnimationsEnabled => _settings.Current.RespectWindowsAnimations && NativeMethods.AreWindowsAnimationsEnabled();

    private void StopMarquee()
    {
        TitleMarqueeTransform.BeginAnimation(TranslateTransform.XProperty, null);
        TitleMarqueeTransform.X = 0;
    }

    private void RefreshMarquee()
    {
        StopMarquee();
        if (!IsVisible || !AnimationsEnabled) return;
        double viewportW = TitleViewport.ActualWidth;
        double textW = TitleText.ActualWidth;
        if (viewportW <= 10 || textW <= viewportW + 4) return;

        double overflow = textW - viewportW + 12;
        double slideSec = Math.Clamp(overflow / 28.0, 2.5, 9.0);

        var anim = new DoubleAnimationUsingKeyFrames { RepeatBehavior = RepeatBehavior.Forever };
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(1.8 + slideSec))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.2 + slideSec))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(3.2 + slideSec * 1.6))));
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(4.6 + slideSec * 1.6))));
        TitleMarqueeTransform.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void UpdateProgressBarOnly()
    {
        if (_isSeeking) return;
        var info = _media.Current;
        if (!info.HasSession || info.Duration <= TimeSpan.Zero)
        {
            ElapsedText.Text = "0:00";
            RemainingText.Text = "-0:00";
            SeekFillBar.Width = 0;
            SeekThumb.Margin = new Thickness(0);
            return;
        }

        var pos = info.EstimatedPosition;
        var rem = info.Duration - pos;
        if (rem < TimeSpan.Zero) rem = TimeSpan.Zero;

        ElapsedText.Text = FormatTime(pos);
        RemainingText.Text = "-" + FormatTime(rem);

        var trackW = SeekTrackHitArea.ActualWidth;
        if (trackW > 0)
        {
            var ratio = Math.Clamp(pos.TotalSeconds / info.Duration.TotalSeconds, 0.0, 1.0);
            PositionSeekVisuals(trackW * ratio, trackW);
        }
    }

    private void PositionSeekVisuals(double fillW, double trackW)
    {
        SeekFillBar.Width = fillW;
        double thumbX = Math.Clamp(fillW - 5, 0, Math.Max(0, trackW - 10));
        SeekThumb.Margin = new Thickness(thumbX, 0, 0, 0);
    }

    private void UpdateSeekHoverState()
    {
        bool active = (_isSeekHover || _isSeeking) && _media.Current.HasSession && _media.Current.Duration > TimeSpan.Zero;
        double targetH = active ? 5.0 : 4.0;
        var dur = TimeSpan.FromMilliseconds(120);
        SeekTrackBg.BeginAnimation(HeightProperty, new DoubleAnimation(targetH, dur));
        SeekFillBar.BeginAnimation(HeightProperty, new DoubleAnimation(targetH, dur));
        SeekThumb.BeginAnimation(OpacityProperty, new DoubleAnimation(active ? 1.0 : 0.0, dur));
    }

    private static string FormatTime(TimeSpan ts) =>
        ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours}:{ts.Minutes:D2}:{ts.Seconds:D2}"
            : $"{ts.Minutes}:{ts.Seconds:D2}";

    private void OnSeekMouseEnter(object sender, MouseEventArgs e)
    {
        _isSeekHover = true;
        UpdateSeekHoverState();
    }

    private void OnSeekMouseLeave(object sender, MouseEventArgs e)
    {
        _isSeekHover = false;
        UpdateSeekHoverState();
    }

    private void OnSeekMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (!_media.Current.HasSession || _media.Current.Duration <= TimeSpan.Zero) return;
        _isSeeking = true;
        SeekTrackHitArea.CaptureMouse();
        UpdateSeekHoverState();
        PreviewSeekAt(e.GetPosition(SeekTrackHitArea).X);
        e.Handled = true;
    }

    private void OnSeekMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isSeeking) return;
        PreviewSeekAt(e.GetPosition(SeekTrackHitArea).X);
        e.Handled = true;
    }

    private void OnSeekMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isSeeking) return;
        _isSeeking = false;
        SeekTrackHitArea.ReleaseMouseCapture();
        UpdateSeekHoverState();
        var ratio = Math.Clamp(e.GetPosition(SeekTrackHitArea).X / Math.Max(1, SeekTrackHitArea.ActualWidth), 0.0, 1.0);
        var target = TimeSpan.FromSeconds(_media.Current.Duration.TotalSeconds * ratio);
        _ = _media.SeekAsync(target);
        e.Handled = true;
    }

    private void PreviewSeekAt(double x)
    {
        var w = Math.Max(1, SeekTrackHitArea.ActualWidth);
        var ratio = Math.Clamp(x / w, 0.0, 1.0);
        PositionSeekVisuals(w * ratio, w);
        var pos = TimeSpan.FromSeconds(_media.Current.Duration.TotalSeconds * ratio);
        var rem = _media.Current.Duration - pos;
        ElapsedText.Text = FormatTime(pos);
        RemainingText.Text = "-" + FormatTime(rem);
    }

    private void OnSpeakerAreaEnter(object sender, MouseEventArgs e)
    {
        if (_media.Current.HasSession)
            _matchedAppSession = _audio.FindSessionForMediaApp(_media.Current.SourceAppId);
        UpdateAppVolumeVisuals();
        AnimateAppVolumeSlider(open: true);
    }

    private void OnSpeakerAreaLeave(object sender, MouseEventArgs e)
    {
        if (_isDraggingAppVol) return;
        AnimateAppVolumeSlider(open: false);
    }

    private void AnimateAppVolumeSlider(bool open)
    {
        var dur = TimeSpan.FromMilliseconds(180);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        AppVolumeSliderPanel.BeginAnimation(WidthProperty, new DoubleAnimation(open ? 70 : 0, dur) { EasingFunction = ease });
        AppVolumeSliderPanel.BeginAnimation(OpacityProperty, new DoubleAnimation(open ? 1 : 0, dur) { EasingFunction = ease });
    }

    private void UpdateAppVolumeVisuals()
    {
        var vol = _matchedAppSession?.Volume ?? _audio.MasterVolume;
        var muted = _matchedAppSession?.IsMuted ?? _audio.IsMasterMuted;
        AppMuteBtn.Content = muted || vol < 0.01f ? "\uE74F" : "\uE767";
        AppVolFill.Width = Math.Clamp(muted ? 0 : vol, 0, 1) * 66.0;
    }

    private void OnAppMuteClick(object sender, RoutedEventArgs e)
    {
        if (_matchedAppSession is not null)
            _matchedAppSession.IsMuted = _audio.ToggleSessionMute(_matchedAppSession.SessionKey);
        else
            _audio.ToggleMasterMute();
        UpdateAppVolumeVisuals();
    }

    private void OnAppVolMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isDraggingAppVol = true;
        AppVolumeTrack.CaptureMouse();
        ApplyAppVolumeAt(e.GetPosition(AppVolumeTrack).X);
        e.Handled = true;
    }

    private void OnAppVolMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isDraggingAppVol) return;
        ApplyAppVolumeAt(e.GetPosition(AppVolumeTrack).X);
        e.Handled = true;
    }

    private void OnAppVolMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isDraggingAppVol) return;
        _isDraggingAppVol = false;
        AppVolumeTrack.ReleaseMouseCapture();
        if (!SpeakerHoverZone.IsMouseOver) AnimateAppVolumeSlider(false);
        e.Handled = true;
    }

    private void ApplyAppVolumeAt(double x)
    {
        var level = (float)Math.Clamp(x / 66.0, 0.0, 1.0);
        if (_matchedAppSession is not null)
        {
            _matchedAppSession.Volume = level;
            _matchedAppSession.IsMuted = false;
            _audio.SetSessionVolume(_matchedAppSession.SessionKey, level);
        }
        else
        {
            _audio.SetMasterVolume(level);
        }
        UpdateAppVolumeVisuals();
    }

    private void OnPlayPauseClick(object sender, RoutedEventArgs e) => _ = _media.TogglePlayPauseAsync();
    private void OnPrevClick(object sender, RoutedEventArgs e) => _ = _media.PreviousAsync();
    private void OnNextClick(object sender, RoutedEventArgs e) => _ = _media.NextAsync();
    private void OnShuffleClick(object sender, RoutedEventArgs e) => _ = _media.ToggleShuffleAsync();
    private void OnRepeatClick(object sender, RoutedEventArgs e) => _ = _media.CycleRepeatAsync();
    private void OnGoToAppClick(object sender, RoutedEventArgs e) => _media.FocusSourceApp();
}
