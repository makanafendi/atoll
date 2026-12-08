using System.Diagnostics;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;
using Atoll.Views.Widgets;

namespace Atoll.Views;

public enum IslandDisplayMode
{
    Hidden,
    Closed,
    Expanded
}

internal enum TransientBannerKind
{
    None,
    VolumeHud,
    HardwareHud,
    CopiedToast,
    NotificationPeek,
    SongChangePeek,
    MeetingPeek
}

internal enum LiveActivityKind
{
    None,
    ClaudeNeedsInput,
    FocusTimer,
    ClaudeWorking,
    NowPlaying,
    Caffeine
}

public partial class IslandWindow : Window
{
    private const double BaseExpandedWidth = 468;
    private const double BaseExpandedHeightDots = 228;
    private const double BaseExpandedHeightIconStrip = 262;
    private const double FloatingTopGap = 10;
    private static readonly SolidColorBrush AgentWaitingBrush = CreateFrozenBrush(Color.FromRgb(255, 159, 10));
    private static readonly SolidColorBrush AgentLiveBrush = CreateFrozenBrush(Color.FromRgb(48, 209, 88));
    private static readonly SolidColorBrush SplitFocusBorderBrush = CreateFrozenBrush(Color.FromArgb(100, 48, 209, 88));
    private static readonly SolidColorBrush SplitAgentBorderBrush = CreateFrozenBrush(Color.FromArgb(95, 48, 209, 88));
    private static readonly SolidColorBrush SplitCaffeineBrush = CreateFrozenBrush(Color.FromRgb(255, 179, 64));
    private static readonly SolidColorBrush SplitCaffeineBorderBrush = CreateFrozenBrush(Color.FromArgb(95, 255, 179, 64));
    private static readonly SolidColorBrush CalendarBlueBrush = CreateFrozenBrush(Color.FromRgb(90, 200, 250));
    private static readonly SolidColorBrush MenuIconBrush = CreateFrozenBrush(Color.FromRgb(210, 210, 218));
    private static readonly SolidColorBrush MenuSepBrush = CreateFrozenBrush(Color.FromArgb(26, 255, 255, 255));
    private static readonly SolidColorBrush FallbackRimBrush = CreateFrozenBrush(Color.FromArgb(28, 255, 255, 255));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private readonly SettingsService _settings;
    private readonly FullscreenMonitorService _fullscreen;
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly FocusTimerService _focus;
    private readonly NotesService _notes;
    private readonly ClipboardService _clipboard;
    private readonly NotificationService _notifications;
    private readonly ClaudeCodeService _claude;
    private readonly HardwareHudService _hardwareHud;
    private readonly HotkeyService _hotkeys;
    private readonly FileShelfService _fileShelf;
    private readonly CalendarService _calendar;
    private readonly SystemStatsService _systemStats;
    private readonly SoundEffectsService _sounds;

    private readonly Dictionary<WidgetType, UserControl> _widgets = new();
    private ZenOverlayWindow? _zenOverlay;

    private readonly SpringValue _springW = new(164, 560, 30);
    private readonly SpringValue _springH = new(30, 520, 34);
    private readonly SpringValue _springTop = new(0, 440, 36);
    private readonly SpringValue _springFloat = new(0, 380, 33, 0.0015);
    private readonly SpringValue _springRadius = new(14, 460, 33);
    private readonly SpringValue _springEar = new(12, 460, 34);
    private readonly SpringValue _springSplit = new(0, 420, 28, 0.0015);
    private readonly SpringValue _navigationIndex = new(0, 560, 29, 0.0015);

    private readonly Stopwatch _frameClock = Stopwatch.StartNew();
    private double _lastFrameSec;
    private bool _springLoopRunning;
    private double _clipW;
    private double _clipH;
    private double _clipFloat = -1;
    private double _clipRadius = -1;
    private double _clipEar = -1;
    private int _modeAnimToken;
    private const double DotRowHeight = 17;
    private const double StripItemWidth = 34;
    private const double StripItemMargin = 2;
    private List<WidgetType> _navigationWidgets = [];
    private bool _navigationUsesIcons;
    private string _lastClosedViewKey = "";
    private bool _lastClosedHoverControls;

    private bool AreAnimationsActive =>
        _settings.Current.RespectWindowsAnimations && NativeMethods.AreWindowsAnimationsEnabled();

    private readonly DispatcherTimer _closedClockTimer;
    private readonly DispatcherTimer _transientDismissTimer;
    private readonly DispatcherTimer _hoverRevealTimer;
    private readonly DispatcherTimer _hoverExpandTimer;
    private readonly DispatcherTimer _autoRehideTimer;
    private readonly DispatcherTimer _eqAnimTimer;

    private IslandDisplayMode _mode = IslandDisplayMode.Closed;
    private WidgetType _activeWidget;
    private bool _userManuallyHidden;
    private bool _temporarilyRevealedOverFullscreen;
    private bool _isHoveringClosed;
    private DateTime _ignoreDeactivateUntilUtc;
    private TransientBannerKind _transientKind = TransientBannerKind.None;
    private WidgetType? _transientClickTarget;
    private Color? _transientAccentColor;

    private LiveActivityKind _primaryActivity = LiveActivityKind.None;
    private LiveActivityKind _secondaryActivity = LiveActivityKind.None;

    private double _eqSmooth1 = 4, _eqSmooth2 = 8, _eqSmooth3 = 5;

    private bool _isPointerDown;
    private bool _isDragging;
    private bool _dragStartedFromBump;
    private double _pointerDownY;
    private double _dragStartFloat;
    private double _dragStartTop;
    private double _dragStartH;
    private DateTimeOffset _dragStartTime;

    public event EventHandler? SettingsRequested;
    public event EventHandler<string>? SettingsPageRequested;
    public event EventHandler? QuitRequested;
    public event EventHandler<bool>? HiddenStateChanged;

    public bool IsHidden => _mode == IslandDisplayMode.Hidden;

    public IslandWindow(
        SettingsService settings,
        FullscreenMonitorService fullscreen,
        MediaService media,
        AudioService audio,
        FocusTimerService focus,
        NotesService notes,
        ClipboardService clipboard,
        NotificationService notifications,
        ClaudeCodeService claude,
        HardwareHudService hardwareHud,
        HotkeyService hotkeys,
        FileShelfService fileShelf,
        CalendarService calendar,
        SystemStatsService systemStats,
        SoundEffectsService sounds)
    {
        InitializeComponent();
        _settings = settings;
        _fullscreen = fullscreen;
        _media = media;
        _audio = audio;
        _focus = focus;
        _notes = notes;
        _clipboard = clipboard;
        _notifications = notifications;
        _claude = claude;
        _hardwareHud = hardwareHud;
        _hotkeys = hotkeys;
        _fileShelf = fileShelf;
        _calendar = calendar;
        _systemStats = systemStats;
        _sounds = sounds;

        _activeWidget = _settings.Current.LastActiveWidget;

        _closedClockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _closedClockTimer.Tick += (_, _) => UpdateClosedClockText();

        _transientDismissTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _transientDismissTimer.Tick += (_, _) => ClearTransientBanner();

        _hoverRevealTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
        _hoverRevealTimer.Tick += (_, _) =>
        {
            _hoverRevealTimer.Stop();
            if (_mode == IslandDisplayMode.Hidden && _fullscreen.Current.IsCursorAtTopBump && !_fullscreen.Current.IsGameOrVideoActive)
                RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow());
        };

        _hoverExpandTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(340) };
        _hoverExpandTimer.Tick += (_, _) =>
        {
            _hoverExpandTimer.Stop();
            if (_mode == IslandDisplayMode.Closed && _isHoveringClosed && _settings.Current.HoverToExpand && !_isPointerDown)
                OpenExpanded();
        };

        _autoRehideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        _autoRehideTimer.Tick += (_, _) =>
        {
            _autoRehideTimer.Stop();
            if (_temporarilyRevealedOverFullscreen && _mode == IslandDisplayMode.Closed && !IsMouseOver && ShouldAutoHideNow())
            {
                _temporarilyRevealedOverFullscreen = false;
                SetMode(IslandDisplayMode.Hidden);
            }
        };

        _eqAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _eqAnimTimer.Tick += (_, _) => AnimateEqualizerStep();

        WireServiceEvents();
        SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

        SourceInitialized += OnWindowSourceInitialized;
        Deactivated += OnWindowDeactivated;
        Loaded += (_, _) =>
        {
            PositionOnTargetMonitor();
            ApplyThemeAndSettings(snap: true);
            RefreshClosedPillContent();
            SnapAllSpringsToTarget();
            _closedClockTimer.Start();
        };
    }

    private void OnWindowSourceInitialized(object? sender, EventArgs e)
    {
        NativeMethods.ApplyToolWindowStyle(this, noActivate: true);
        _clipboard.AttachToWindow(this);
        _hotkeys.AttachToWindow(this);
        PositionOnTargetMonitor();
    }

    private void WireServiceEvents()
    {
        _settings.SettingsChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            PositionOnTargetMonitor();
            ApplyThemeAndSettings(snap: false);
            EvaluateAutoHide();
            RefreshClosedPillContent();
            RebuildWidgetNavigation();
        });

        _fullscreen.StateChanged += (_, env) => Dispatcher.BeginInvoke(() => HandleScreenEnvironmentChanged(env));

        _media.StateChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RefreshClosedPillContent();
            UpdateContextualRimGlow();
            EvaluateAutoHide();
        });

        _media.TrackChanged += (_, track) => Dispatcher.BeginInvoke(() =>
        {
            if (_settings.Current.SongsPopOutOnlyOnChange && _mode != IslandDisplayMode.Expanded)
                ShowSongChangePeek(track);
            else
                RefreshClosedPillContent();
            UpdateContextualRimGlow();
        });

        _audio.MasterVolumeChanged += (_, data) => Dispatcher.BeginInvoke(() =>
        {
            if (data.IsExternal && _settings.Current.ShowVolumeHudOnIsland && _mode != IslandDisplayMode.Expanded)
                ShowVolumeHud(data.Volume, data.Muted);
        });

        _hardwareHud.HudTriggered += (_, ev) => Dispatcher.BeginInvoke(() =>
        {
            if (_mode != IslandDisplayMode.Expanded)
                ShowHardwareHud(ev);
        });

        _hotkeys.HotkeyPressed += (_, action) => Dispatcher.BeginInvoke(() => HandleGlobalHotkey(action));

        _calendar.UpcomingMeetingPeek += (_, ev) => Dispatcher.BeginInvoke(() =>
        {
            if (_mode != IslandDisplayMode.Expanded)
                ShowMeetingPeek(ev);
        });

        _systemStats.CaffeineChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RefreshClosedPillContent();
            UpdateContextualRimGlow();
            EvaluateAutoHide();
        });

        _focus.StateChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            UpdateZenOverlay();
            RefreshClosedPillContent();
            UpdateContextualRimGlow();
            EvaluateAutoHide();
        });

        _focus.Tick += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_mode == IslandDisplayMode.Closed && _focus.IsRunning)
            {
                var txt = _focus.FormatClosedPillText();
                if (ClosedFocusTimeText.Text != txt)
                    ClosedFocusTimeText.Text = txt;
                if (_secondaryActivity == LiveActivityKind.FocusTimer && SplitBubbleText.Text != txt)
                    SplitBubbleText.Text = txt;
            }
        });

        _focus.SessionCompleted += (_, message) => Dispatcher.BeginInvoke(() =>
        {
            UpdateZenOverlay();
            _sounds.PlayZenBell();
            _notifications.PushLocalNotification("Focus Timer", "Focus Timer", message, peek: true);
        });

        _clipboard.ItemCopied += (_, entry) => Dispatcher.BeginInvoke(() =>
        {
            if (_settings.Current.ShowCopiedToastOnIsland && _mode != IslandDisplayMode.Expanded)
                ShowCopiedToast(entry);
        });

        _notifications.NotificationArrived += (_, notif) => Dispatcher.BeginInvoke(() =>
        {
            _sounds.PlayAlertPing();
            if (_mode != IslandDisplayMode.Expanded)
                ShowNotificationPeek(notif);
        });

        _claude.SessionsChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            RefreshClosedPillContent();
            UpdateContextualRimGlow();
            EvaluateAutoHide();
        });

        _claude.AttentionRequested += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            _sounds.PlayAlertPing();
            if (_mode == IslandDisplayMode.Hidden && !(_fullscreen.Current.IsGameOrVideoActive && _settings.Current.SuppressPeeksOverGames))
                RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow());
            RefreshClosedPillContent();
            UpdateContextualRimGlow();
        });
    }

    private void HandleGlobalHotkey(GlobalHotkeyAction action)
    {
        switch (action)
        {
            case GlobalHotkeyAction.ToggleIsland:
                if (_mode == IslandDisplayMode.Expanded) CollapseToClosed();
                else OpenExpanded();
                break;

            case GlobalHotkeyAction.OpenClipboard:
                OpenExpanded(WidgetType.Clipboard);
                break;

            case GlobalHotkeyAction.OpenNotes:
                OpenExpanded(WidgetType.Notes);
                break;

            case GlobalHotkeyAction.ToggleMicMute:
                var muted = _audio.ToggleMicMute();
                if (_settings.Current.ShowMicHudOnIsland && _mode != IslandDisplayMode.Expanded)
                {
                    ShowHardwareHud(new HardwareHudEvent(
                        HardwareHudKind.MicMute,
                        "Microphone",
                        muted ? "Muted" : "Live",
                        null,
                        muted ? "#FF453A" : "#30D158"));
                }
                break;

            case GlobalHotkeyAction.ToggleFocusTimer:
                _focus.ToggleStartPause();
                break;
        }
    }

    public void OpenExpanded(WidgetType? specificWidget = null)
    {
        _hoverExpandTimer.Stop();
        _isHoveringClosed = false;
        _userManuallyHidden = false;
        _temporarilyRevealedOverFullscreen = ShouldAutoHideNow();
        ClearTransientBanner(recomputeLayout: false);

        var target = specificWidget ?? PickSmartDefaultWidget();
        SelectWidget(target, animate: _mode == IslandDisplayMode.Expanded);
        SetMode(IslandDisplayMode.Expanded);

        NativeMethods.ApplyToolWindowStyle(this, noActivate: false);
        NativeMethods.EnsureTopmost(this);
        _ignoreDeactivateUntilUtc = DateTime.UtcNow.AddMilliseconds(350);
        Activate();
    }

    public void CollapseToClosed()
    {
        if (_mode != IslandDisplayMode.Expanded) return;
        SetMode(IslandDisplayMode.Closed);
        NativeMethods.ApplyToolWindowStyle(this, noActivate: true);
        ScheduleAutoRehideIfNeeded();
    }

    public void ToggleManualHide()
    {
        if (_mode == IslandDisplayMode.Hidden)
        {
            _userManuallyHidden = false;
            SetMode(IslandDisplayMode.Closed);
        }
        else
        {
            _userManuallyHidden = true;
            _temporarilyRevealedOverFullscreen = false;
            SetMode(IslandDisplayMode.Hidden);
        }
    }

    public void ToggleShape()
    {
        _settings.Update(s =>
        {
            s.Shape = s.Shape == IslandShape.Notch ? IslandShape.Floating : IslandShape.Notch;
        });
    }

    public void PositionOnTargetMonitor()
    {
        var screen = _fullscreen.GetTargetScreen();
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        var monLeft = screen.Bounds.Left / scaleX;
        var monTop = screen.Bounds.Top / scaleY;
        var monW = screen.Bounds.Width / scaleX;

        var offset = Math.Clamp(_settings.Current.HorizontalOffsetPx, -400, 400);
        var desiredLeft = monLeft + (monW - Width) / 2.0 + offset;
        var minLeft = monLeft - 60;
        var maxLeft = monLeft + monW - Width + 60;

        Left = Math.Round(Math.Clamp(desiredLeft, minLeft, maxLeft));
        Top = Math.Round(monTop);
    }

    public void CleanupOnShutdown()
    {
        SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged;
        StopSpringLoop();
        _closedClockTimer.Stop();
        _transientDismissTimer.Stop();
        _hoverRevealTimer.Stop();
        _hoverExpandTimer.Stop();
        _autoRehideTimer.Stop();
        _eqAnimTimer.Stop();
        _zenOverlay?.Close();
    }

    private void OnDisplaySettingsChanged(object? sender, EventArgs e)
    {
        Dispatcher.BeginInvoke(() =>
        {
            PositionOnTargetMonitor();
            UpdateZenOverlay();
        });
    }

    internal void AuditShowClosed(bool simulateHover = false)
    {
        ClearTransientBanner(recomputeLayout: false);
        _isHoveringClosed = simulateHover;
        SetMode(IslandDisplayMode.Closed);
        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        SnapAllSpringsToTarget();
    }

    internal void AuditShowHardwareHud(HardwareHudEvent ev)
    {
        _isHoveringClosed = false;
        SetMode(IslandDisplayMode.Closed);
        ShowHardwareHud(ev);
        SnapAllSpringsToTarget();
    }

    internal void AuditShowExpandedWidget(WidgetType wt, IslandShape shape = IslandShape.Notch, IslandSizePreset? sizeOverride = null)
    {
        _isHoveringClosed = false;
        _settings.Current.Shape = shape;
        if (sizeOverride.HasValue) _settings.Current.SizePreset = sizeOverride.Value;
        ClearTransientBanner(recomputeLayout: false);
        SelectWidget(wt, animate: false);
        SetMode(IslandDisplayMode.Expanded);
        ApplySizeScale();
        ExpandedView.BeginAnimation(OpacityProperty, null);
        ExpandedMotionScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
        ExpandedMotionScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        ExpandedMotionShift.BeginAnimation(TranslateTransform.YProperty, null);
        ExpandedView.Opacity = 1.0;
        ExpandedMotionScale.ScaleX = 1.0;
        ExpandedMotionScale.ScaleY = 1.0;
        ExpandedMotionShift.Y = 0;
        ClosedPillView.Visibility = Visibility.Collapsed;
        UpdateContextualRimGlow();
        SnapAllSpringsToTarget();
    }

    private double GetSizeScale() => _settings.Current.SizePreset switch
    {
        IslandSizePreset.Compact => 0.90,
        IslandSizePreset.Spacious => 1.10,
        _ => 1.00
    };

    private void ApplySizeScale()
    {
        var s = GetSizeScale();
        ExpandedContentScale.ScaleX = s;
        ExpandedContentScale.ScaleY = s;
    }

    private void SetMode(IslandDisplayMode next)
    {
        if (_mode == next)
        {
            UpdateSpringTargets();
            return;
        }

        _mode = next;
        var token = ++_modeAnimToken;
        var hidden = next == IslandDisplayMode.Hidden;
        var expanded = next == IslandDisplayMode.Expanded;
        var animate = !hidden && AreAnimationsActive;
        var enteringExpanded = expanded && ExpandedView.Visibility != Visibility.Visible;

        HiddenStateChanged?.Invoke(this, hidden);
        HiddenBumpHitZone.Visibility = hidden ? Visibility.Visible : Visibility.Collapsed;
        if (next == IslandDisplayMode.Closed)
            RefreshClosedPillContent(animateSwap: false);
        else
            _eqAnimTimer.Stop();

        _springW.Damping = expanded ? 25 : 30;
        _springH.Damping = expanded ? 28 : 34;
        TransitionPane(ClosedPillView, ClosedPillScale, ClosedPillShift,
            show: next == IslandDisplayMode.Closed, animate, token, offset: 3);
        TransitionPane(ExpandedView, ExpandedMotionScale, ExpandedMotionShift,
            show: expanded, animate, token, offset: -6);

        if (expanded)
        {
            RebuildWidgetNavigation(animateIndicator: false);
            if (enteringExpanded && animate) PlayWidgetEntrance();
        }

        UpdateContextualRimGlow();
        UpdateSpringTargets();
        IslandShadow.ShadowDepth = expanded ? 10.0 : 5.0;
        NativeMethods.EnsureTopmost(this);
    }

    private void ApplyThemeAndSettings(bool snap)
    {
        ThemeManager.Apply(_settings.Current.Theme);
        ApplySizeScale();
        UpdateContextualRimGlow();
        UpdateZenOverlay();
        UpdateSpringTargets();
        if (snap) SnapAllSpringsToTarget();
    }

    private void UpdateContextualRimGlow()
    {
        if (NativeMethods.IsBatterySaverOn())
        {
            IslandShadow.Opacity = 0.0;
            Chrome.Stroke = TryFindResource("IslandRimBrush") as Brush ?? FallbackRimBrush;
            return;
        }

        Color? accent = null;
        var waitingOnAgent = IsWidgetEnabled(WidgetType.ClaudeCode) && _claude.PrimaryAttentionSession?.PendingPrompt is not null;

        if (_settings.Current.EnableContextualRimGlow && _mode != IslandDisplayMode.Hidden)
        {
            if (_transientKind != TransientBannerKind.None && _transientAccentColor.HasValue)
                accent = _transientAccentColor.Value;
            else if (waitingOnAgent)
                accent = Color.FromRgb(255, 159, 10);
            else if (_focus.IsRunning && IsWidgetEnabled(WidgetType.FocusTimer))
                accent = Color.FromRgb(48, 209, 88);
            else if (_media.Current.HasSession && _media.Current.IsPlaying && IsWidgetEnabled(WidgetType.NowPlaying))
                accent = _media.Current.AccentColor ?? Color.FromRgb(124, 109, 248);
            else if (_systemStats.IsCaffeineActive && IsWidgetEnabled(WidgetType.SystemStats))
                accent = Color.FromRgb(255, 179, 64);
        }

        if (accent is Color c)
        {
            var edge = CreateFrozenBrush(Color.FromArgb(waitingOnAgent ? (byte)170 : (byte)110, c.R, c.G, c.B));
            Chrome.Stroke = edge;
            IslandShadow.Color = c;
            IslandShadow.BlurRadius = waitingOnAgent ? 32 : 28;
            IslandShadow.Opacity = waitingOnAgent ? 0.56 : 0.50;
        }
        else
        {
            Chrome.Stroke = TryFindResource("IslandRimBrush") as Brush ?? FallbackRimBrush;
            IslandShadow.Color = Colors.Black;
            IslandShadow.BlurRadius = 26;
            IslandShadow.Opacity = 0.48;
        }
    }

    private void UpdateSpringTargets()
    {
        bool isFloating = _settings.Current.Shape == IslandShape.Floating;
        double floatGoal = isFloating ? 1.0 : 0.0;
        double scale = GetSizeScale();

        bool showSplit = _mode == IslandDisplayMode.Closed &&
                         _transientKind == TransientBannerKind.None &&
                         _settings.Current.EnableSplitLiveBubble &&
                         _secondaryActivity != LiveActivityKind.None;

        if (_mode == IslandDisplayMode.Hidden)
        {
            _springW.Target = 84;
            _springH.Target = 0;
            _springTop.Target = 0;
            _springFloat.Target = 0;
            _springRadius.Target = 4;
            _springEar.Target = 0;
            _springSplit.Target = 0;
        }
        else if (_mode == IslandDisplayMode.Expanded)
        {
            var baseH = _settings.Current.ShowBottomIconStrip && _settings.Current.GetEnabledWidgets().Count > 1 ? BaseExpandedHeightIconStrip : BaseExpandedHeightDots;
            _springW.Target = BaseExpandedWidth * scale;
            _springH.Target = baseH * scale;
            _springTop.Target = isFloating ? FloatingTopGap : 0;
            _springFloat.Target = floatGoal;
            _springRadius.Target = 26 * scale;
            _springEar.Target = isFloating ? 0 : 18 * scale;
            _springSplit.Target = 0;
        }
        else
        {
            var (cw, ch) = MeasureClosedPillSize();
            cw *= Math.Clamp(scale, 0.92, 1.08);
            ch *= Math.Clamp(scale, 0.94, 1.08);

            if (_isHoveringClosed && !_isDragging)
            {
                cw += GetClosedHoverExtraWidth();
                ch += 2.5;
            }

            if (_isPointerDown && !_isDragging && !_dragStartedFromBump)
            {
                cw *= 0.97;
                ch *= 0.93;
            }

            _springW.Target = cw;
            _springH.Target = ch;
            _springTop.Target = isFloating ? FloatingTopGap : 0;
            _springFloat.Target = floatGoal;
            _springRadius.Target = isFloating ? ch / 2.0 : Math.Min(15, ch * 0.52);
            _springEar.Target = isFloating ? 0 : 12;
            _springSplit.Target = showSplit ? 1.0 : 0.0;
        }

        if (!_settings.Current.RespectWindowsAnimations || !NativeMethods.AreWindowsAnimationsEnabled())
            SnapAllSpringsToTarget();
        else
            StartSpringLoop();
    }

    private double GetClosedHoverExtraWidth()
    {
        if (!_settings.Current.EnableClosedHoverControls || _settings.Current.HoverToExpand || _transientKind != TransientBannerKind.None)
            return 10;

        return _primaryActivity switch
        {
            LiveActivityKind.NowPlaying => 46,
            LiveActivityKind.FocusTimer => 40,
            LiveActivityKind.ClaudeNeedsInput => 58,
            _ => 10
        };
    }

    private (double Width, double Height) MeasureClosedPillSize()
    {
        return _transientKind switch
        {
            TransientBannerKind.VolumeHud => (248, 36),
            TransientBannerKind.HardwareHud => (240, 36),
            TransientBannerKind.CopiedToast => (210, 36),
            TransientBannerKind.NotificationPeek => (320, 52),
            TransientBannerKind.SongChangePeek => (308, 52),
            TransientBannerKind.MeetingPeek => (316, 52),
            _ => MeasurePrimaryActivityPillSize()
        };
    }

    private (double Width, double Height) MeasurePrimaryActivityPillSize()
    {
        return _primaryActivity switch
        {
            LiveActivityKind.ClaudeNeedsInput => (258, 36),
            LiveActivityKind.FocusTimer => (210, 36),
            LiveActivityKind.ClaudeWorking => (236, 36),
            LiveActivityKind.NowPlaying => (246, 36),
            LiveActivityKind.Caffeine => (188, 34),
            _ => _settings.Current.ShowTimeOnClosedIsland ? (164, 34) : (146, 32)
        };
    }

    private void StartSpringLoop()
    {
        if (_springLoopRunning) return;
        _springLoopRunning = true;
        _lastFrameSec = _frameClock.Elapsed.TotalSeconds;
        CompositionTarget.Rendering += OnSpringFrame;
    }

    private void StopSpringLoop()
    {
        if (!_springLoopRunning) return;
        _springLoopRunning = false;
        CompositionTarget.Rendering -= OnSpringFrame;
    }

    private void OnSpringFrame(object? sender, EventArgs e)
    {
        var now = _frameClock.Elapsed.TotalSeconds;
        var dt = now - _lastFrameSec;
        _lastFrameSec = now;

        bool moving = false;
        moving |= _springW.Step(dt);
        moving |= _springH.Step(dt);
        moving |= _springTop.Step(dt);
        moving |= _springFloat.Step(dt);
        moving |= _springRadius.Step(dt);
        moving |= _springEar.Step(dt);
        moving |= _springSplit.Step(dt);
        moving |= _navigationIndex.Step(dt);

        ApplySpringValuesToVisuals();
        if (!moving) StopSpringLoop();
    }

    private void SnapAllSpringsToTarget()
    {
        StopSpringLoop();
        _springW.Snap(_springW.Target);
        _springH.Snap(_springH.Target);
        _springTop.Snap(_springTop.Target);
        _springFloat.Snap(_springFloat.Target);
        _springRadius.Snap(_springRadius.Target);
        _springEar.Snap(_springEar.Target);
        _springSplit.Snap(_springSplit.Target);
        _navigationIndex.Snap(_navigationIndex.Target);
        ApplySpringValuesToVisuals();
    }

    private void ApplySpringValuesToVisuals()
    {
        var h = Math.Max(0, _springH.Value);
        var w = Math.Max(40, _springW.Value);
        var top = Math.Max(0, _springTop.Value);

        Chrome.Visibility = h < 1.5 ? Visibility.Collapsed : Visibility.Visible;
        Chrome.BodyWidth = w;
        Chrome.BodyHeight = Math.Max(2, h);
        Chrome.TopOffset = top;
        Chrome.FloatProgress = Math.Clamp(_springFloat.Value, 0, 1);
        Chrome.BottomCornerRadius = Math.Max(2, _springRadius.Value);
        Chrome.EarRadius = Math.Max(0, _springEar.Value);

        ContentHost.Width = w;
        ContentHost.Height = Math.Max(0, h);
        ContentHost.Margin = new Thickness(0, top, 0, 0);
        ContentHost.Visibility = h < 10 ? Visibility.Collapsed : Visibility.Visible;
        if (h >= 10 &&
            (Math.Abs(_clipW - w) > 0.05 ||
             Math.Abs(_clipH - h) > 0.05 ||
             Math.Abs(_clipFloat - Chrome.FloatProgress) > 0.002 ||
             Math.Abs(_clipRadius - Chrome.BottomCornerRadius) > 0.05 ||
             Math.Abs(_clipEar - Chrome.EarRadius) > 0.05))
        {
            _clipW = w;
            _clipH = h;
            _clipFloat = Chrome.FloatProgress;
            _clipRadius = Chrome.BottomCornerRadius;
            _clipEar = Chrome.EarRadius;
            ContentHost.Clip = Chrome.BuildContentClipGeometry();
        }

        var sp = Math.Clamp(_springSplit.Value, 0.0, 1.15);
        if (sp < 0.03)
        {
            SplitBubbleBorder.Visibility = Visibility.Collapsed;
            SplitBubbleBorder.Opacity = 0;
        }
        else
        {
            SplitBubbleBorder.Visibility = Visibility.Visible;
            SplitBubbleBorder.Opacity = Math.Clamp(sp * 1.2, 0, 1);
            var bubbleH = Math.Clamp(h - 2, 28, 36);
            SplitBubbleBorder.Height = bubbleH;
            SplitBubbleBorder.CornerRadius = new CornerRadius(bubbleH / 2.0);

            var cx = (ActualWidth > 0 ? ActualWidth : Width) / 2.0;
            var earClearance = _springEar.Value > 2 ? 15.0 : 8.0;
            var startX = cx + w / 2.0 - 24.0;
            var targetX = cx + w / 2.0 + earClearance;
            var left = startX + (targetX - startX) * sp;
            var bubbleTop = _settings.Current.Shape == IslandShape.Floating
                ? top + (h - bubbleH) / 2.0
                : Math.Max(3.0, top + (h - bubbleH) / 2.0);

            Canvas.SetLeft(SplitBubbleBorder, left);
            Canvas.SetTop(SplitBubbleBorder, bubbleTop);
        }

        PositionNavigationIndicator();
    }

    private void PlayWidgetEntrance()
    {
        if (ActiveWidgetPresenter.Content is IWidgetEntrance entrance && AreAnimationsActive)
            entrance.PlayEntrance();
    }

    private void TransitionPane(UIElement pane, ScaleTransform scale, TranslateTransform shift,
        bool show, bool animate, int token, double offset)
    {
        var visible = pane.Visibility == Visibility.Visible;
        pane.IsHitTestVisible = show;
        if (!show && !visible) return;

        var opacity = show ? 1.0 : 0.0;
        var size = show ? 1.0 : 0.97;
        var y = show ? 0.0 : offset;
        var fromOpacity = visible ? pane.Opacity : 0.0;
        var fromScale = visible ? scale.ScaleX : 0.97;
        var fromY = visible ? shift.Y : offset;

        pane.Visibility = show || animate ? Visibility.Visible : Visibility.Collapsed;
        pane.Opacity = opacity;
        scale.ScaleX = scale.ScaleY = size;
        shift.Y = y;

        if (!animate)
        {
            pane.BeginAnimation(OpacityProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            shift.BeginAnimation(TranslateTransform.YProperty, null);
            return;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        DoubleAnimation Tween(double from, double to, int ms) =>
            new(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };

        var fade = Tween(fromOpacity, opacity, show ? 160 : 95);
        if (!show)
            fade.Completed += (_, _) =>
            {
                if (token == _modeAnimToken) pane.Visibility = Visibility.Collapsed;
            };

        pane.BeginAnimation(OpacityProperty, fade);
        var resize = Tween(fromScale, size, show ? 200 : 95);
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, resize);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, resize);
        shift.BeginAnimation(TranslateTransform.YProperty, Tween(fromY, y, show ? 180 : 95));
    }

    private List<LiveActivityKind> GetOrderedLiveActivities()
    {
        var list = new List<LiveActivityKind>();
        var agentsEnabled = IsWidgetEnabled(WidgetType.ClaudeCode);
        var cs = agentsEnabled ? _claude.PrimaryAttentionSession : null;
        if (cs is not null && cs.PendingPrompt is not null)
            list.Add(LiveActivityKind.ClaudeNeedsInput);
        if (IsWidgetEnabled(WidgetType.NowPlaying) && _media.Current.HasSession && _media.Current.IsPlaying && !_settings.Current.SongsPopOutOnlyOnChange)
            list.Add(LiveActivityKind.NowPlaying);
        if (IsWidgetEnabled(WidgetType.FocusTimer) && _focus.IsRunning)
            list.Add(LiveActivityKind.FocusTimer);
        if (cs is not null && cs.PendingPrompt is null && cs.State == AgentSessionState.Working && DateTimeOffset.Now - cs.UpdatedAt < TimeSpan.FromSeconds(30))
            list.Add(LiveActivityKind.ClaudeWorking);
        if (IsWidgetEnabled(WidgetType.SystemStats) && _systemStats.IsCaffeineActive)
            list.Add(LiveActivityKind.Caffeine);
        return list;
    }

    private void RefreshClosedPillContent(bool animateSwap = true)
    {
        ClosedClockText.Visibility = Visibility.Collapsed;
        ClosedMediaView.Visibility = Visibility.Collapsed;
        ClosedFocusView.Visibility = Visibility.Collapsed;
        ClosedClaudeView.Visibility = Visibility.Collapsed;
        ClosedCaffeineView.Visibility = Visibility.Collapsed;
        ClosedVolumeHudView.Visibility = Visibility.Collapsed;
        ClosedHardwareHudView.Visibility = Visibility.Collapsed;
        ClosedCopiedView.Visibility = Visibility.Collapsed;
        ClosedPeekView.Visibility = Visibility.Collapsed;
        _eqAnimTimer.Stop();

        var active = GetOrderedLiveActivities();
        _primaryActivity = active.Count > 0 ? active[0] : LiveActivityKind.None;
        _secondaryActivity = _settings.Current.EnableSplitLiveBubble && active.Count > 1 ? active[1] : LiveActivityKind.None;

        if (_transientKind != TransientBannerKind.None)
        {
            switch (_transientKind)
            {
                case TransientBannerKind.VolumeHud: ClosedVolumeHudView.Visibility = Visibility.Visible; break;
                case TransientBannerKind.HardwareHud: ClosedHardwareHudView.Visibility = Visibility.Visible; break;
                case TransientBannerKind.CopiedToast: ClosedCopiedView.Visibility = Visibility.Visible; break;
                case TransientBannerKind.NotificationPeek:
                case TransientBannerKind.SongChangePeek:
                case TransientBannerKind.MeetingPeek: ClosedPeekView.Visibility = Visibility.Visible; break;
            }
            AnimateClosedContentSwap($"T:{_transientKind}", animateSwap);
            _lastClosedHoverControls = false;
            if (_mode == IslandDisplayMode.Closed) UpdateSpringTargets();
            return;
        }

        bool showHoverControls = _isHoveringClosed && _settings.Current.EnableClosedHoverControls && !_settings.Current.HoverToExpand;
        bool revealHover = showHoverControls && !_lastClosedHoverControls && AreAnimationsActive;
        _lastClosedHoverControls = showHoverControls;

        switch (_primaryActivity)
        {
            case LiveActivityKind.ClaudeNeedsInput:
                {
                    var cs = _claude.PrimaryAttentionSession!;
                    ClosedClaudeView.Visibility = Visibility.Visible;
                    ClosedClaudeDot.Fill = AgentWaitingBrush;
                    ClosedClaudeText.Text = showHoverControls ? cs.ProjectName : $"{CodingAgents.Short(cs.AgentKind)} needs you";
                    ClosedClaudeBadge.Text = "Respond";
                    ClosedClaudeBadge.Foreground = AgentWaitingBrush;
                    ClosedClaudeBadge.Visibility = showHoverControls ? Visibility.Collapsed : Visibility.Visible;
                    ClosedClaudeHoverControls.Visibility = showHoverControls ? Visibility.Visible : Visibility.Collapsed;
                    if (revealHover) FadeInElement(ClosedClaudeHoverControls, 140);
                    break;
                }

            case LiveActivityKind.NowPlaying:
                {
                    ClosedMediaView.Visibility = Visibility.Visible;
                    ClosedMediaArt.Source = _media.Current.Thumbnail;
                    ClosedMediaTitle.Text = _media.Current.Title;
                    var music = _media.Current.AccentColor ?? Color.FromRgb(124, 109, 248);
                    var musicBrush = new SolidColorBrush(Color.FromArgb(230, music.R, music.G, music.B));
                    musicBrush.Freeze();
                    EqBar1.Background = musicBrush;
                    EqBar2.Background = musicBrush;
                    EqBar3.Background = musicBrush;
                    ClosedPlayGlyph.Visibility = _media.Current.IsPlaying ? Visibility.Collapsed : Visibility.Visible;
                    ClosedPauseGlyph.Visibility = _media.Current.IsPlaying ? Visibility.Visible : Visibility.Collapsed;
                    EqBarsPanel.Visibility = showHoverControls ? Visibility.Collapsed : Visibility.Visible;
                    ClosedMediaHoverControls.Visibility = showHoverControls ? Visibility.Visible : Visibility.Collapsed;
                    if (revealHover) FadeInElement(ClosedMediaHoverControls, 140);
                    if (_mode == IslandDisplayMode.Closed && !showHoverControls) _eqAnimTimer.Start();
                    break;
                }

            case LiveActivityKind.FocusTimer:
                {
                    ClosedFocusView.Visibility = Visibility.Visible;
                    ClosedFocusModeText.Text = _focus.Mode.ToString();
                    ClosedFocusTimeText.Text = _focus.FormatClosedPillText();
                    ClosedFocusToggleGlyph.Glyph = _focus.IsRunning ? "\uE769" : "\uE768";
                    ClosedFocusHoverControls.Visibility = showHoverControls ? Visibility.Visible : Visibility.Collapsed;
                    if (revealHover) FadeInElement(ClosedFocusHoverControls, 140);
                    break;
                }

            case LiveActivityKind.ClaudeWorking:
                {
                    var cs = _claude.PrimaryAttentionSession!;
                    ClosedClaudeView.Visibility = Visibility.Visible;
                    ClosedClaudeDot.Fill = AgentLiveBrush;
                    ClosedClaudeText.Text = $"{CodingAgents.Short(cs.AgentKind)} working";
                    ClosedClaudeBadge.Text = "Live";
                    ClosedClaudeBadge.Foreground = AgentLiveBrush;
                    ClosedClaudeBadge.Visibility = Visibility.Visible;
                    ClosedClaudeHoverControls.Visibility = Visibility.Collapsed;
                    break;
                }

            case LiveActivityKind.Caffeine:
                {
                    ClosedCaffeineView.Visibility = Visibility.Visible;
                    break;
                }

            default:
                {
                    if (_settings.Current.ShowTimeOnClosedIsland)
                    {
                        ClosedClockText.Visibility = Visibility.Visible;
                        UpdateClosedClockText();
                    }
                    break;
                }
        }

        AnimateClosedContentSwap($"A:{_primaryActivity}", animateSwap);
        PopulateSplitBubble(_secondaryActivity);

        if (_mode == IslandDisplayMode.Closed)
            UpdateSpringTargets();
    }

    private void AnimateClosedContentSwap(string viewKey, bool animateSwap)
    {
        if (string.Equals(_lastClosedViewKey, viewKey, StringComparison.Ordinal))
            return;
        var hadPrevious = _lastClosedViewKey.Length > 0;
        _lastClosedViewKey = viewKey;

        if (!animateSwap || !hadPrevious || _mode != IslandDisplayMode.Closed || !AreAnimationsActive)
            return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        ClosedPillView.BeginAnimation(OpacityProperty, new DoubleAnimation(0.25, 1.0, TimeSpan.FromMilliseconds(155)) { EasingFunction = ease });
        ClosedPillShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(4.0, 0.0, TimeSpan.FromMilliseconds(165)) { EasingFunction = ease });
    }

    private static void FadeInElement(UIElement el, double ms)
    {
        el.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(ms))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    private void PopulateSplitBubble(LiveActivityKind kind)
    {
        SplitBubbleArtBox.Visibility = Visibility.Collapsed;
        SplitBubbleDot.Visibility = Visibility.Collapsed;
        SplitBubbleGlyph.Visibility = Visibility.Collapsed;

        switch (kind)
        {
            case LiveActivityKind.FocusTimer:
                SplitBubbleGlyph.Visibility = Visibility.Visible;
                SplitBubbleGlyph.Glyph = "\uE916";
                SplitBubbleGlyph.Foreground = AgentLiveBrush;
                SplitBubbleText.Text = _focus.FormatClosedPillText();
                SplitBubbleBorder.BorderBrush = SplitFocusBorderBrush;
                SplitBubbleShadow.Color = Color.FromRgb(48, 209, 88);
                SplitBubbleBorder.ToolTip = $"{_focus.Mode} timer. Click to open Focus Timer";
                break;

            case LiveActivityKind.NowPlaying:
                SplitBubbleArtBox.Visibility = Visibility.Visible;
                SplitBubbleArt.Source = _media.Current.Thumbnail;
                SplitBubbleText.Text = "Playing";
                var mc = _media.Current.AccentColor ?? Color.FromRgb(124, 109, 248);
                SplitBubbleBorder.BorderBrush = CreateFrozenBrush(Color.FromArgb(105, mc.R, mc.G, mc.B));
                SplitBubbleShadow.Color = mc;
                SplitBubbleBorder.ToolTip = $"{_media.Current.Title}. Click to open Now Playing";
                break;

            case LiveActivityKind.ClaudeWorking:
                SplitBubbleDot.Visibility = Visibility.Visible;
                SplitBubbleDot.Fill = AgentLiveBrush;
                SplitBubbleText.Text = CodingAgents.Short(_claude.PrimaryAttentionSession?.AgentKind);
                SplitBubbleBorder.BorderBrush = SplitAgentBorderBrush;
                SplitBubbleShadow.Color = Color.FromRgb(48, 209, 88);
                SplitBubbleBorder.ToolTip = $"{CodingAgents.Short(_claude.PrimaryAttentionSession?.AgentKind)} working. Click to inspect";
                break;

            case LiveActivityKind.Caffeine:
                SplitBubbleGlyph.Visibility = Visibility.Visible;
                SplitBubbleGlyph.Glyph = "\uE706";
                SplitBubbleGlyph.Foreground = SplitCaffeineBrush;
                SplitBubbleText.Text = "Awake";
                SplitBubbleBorder.BorderBrush = SplitCaffeineBorderBrush;
                SplitBubbleShadow.Color = Color.FromRgb(255, 179, 64);
                SplitBubbleBorder.ToolTip = "Caffeine is on. Click to open System";
                break;
        }
    }

    private void OnSplitBubbleClick(object sender, MouseButtonEventArgs e)
    {
        var target = _secondaryActivity switch
        {
            LiveActivityKind.FocusTimer => WidgetType.FocusTimer,
            LiveActivityKind.NowPlaying => WidgetType.NowPlaying,
            LiveActivityKind.ClaudeWorking or LiveActivityKind.ClaudeNeedsInput => WidgetType.ClaudeCode,
            LiveActivityKind.Caffeine => WidgetType.SystemStats,
            _ => WidgetType.Clock
        };
        OpenExpanded(target);
        e.Handled = true;
    }

    private void OnInlineControlMouseDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = false;
    }

    private void OnClosedMediaPrevClick(object sender, RoutedEventArgs e)
    {
        _sounds.PlayTactileTick();
        _ = _media.PreviousAsync();
        e.Handled = true;
    }

    private void OnClosedMediaPlayPauseClick(object sender, RoutedEventArgs e)
    {
        _sounds.PlayTactileTick();
        _ = _media.TogglePlayPauseAsync();
        e.Handled = true;
    }

    private void OnClosedMediaNextClick(object sender, RoutedEventArgs e)
    {
        _sounds.PlayTactileTick();
        _ = _media.NextAsync();
        e.Handled = true;
    }

    private void OnClosedFocusToggleClick(object sender, RoutedEventArgs e)
    {
        _sounds.PlayTactileTick();
        _focus.ToggleStartPause();
        e.Handled = true;
    }

    private void OnClosedFocusResetClick(object sender, RoutedEventArgs e)
    {
        _sounds.PlayTactileTick();
        _focus.StopAndReset();
        e.Handled = true;
    }

    private void OnClosedClaudeAllowClick(object sender, RoutedEventArgs e)
    {
        if (_claude.PrimaryAttentionSession is AgentSession s)
        {
            _sounds.PlayTactileTick();
            _claude.SubmitDecision(s, "allow");
        }
        e.Handled = true;
    }

    private void OnClosedClaudeDenyClick(object sender, RoutedEventArgs e)
    {
        if (_claude.PrimaryAttentionSession is AgentSession s)
        {
            _sounds.PlayTactileTick();
            _claude.SubmitDecision(s, "deny");
        }
        e.Handled = true;
    }

    private void UpdateClosedClockText()
    {
        var now = DateTime.Now;
        ClosedClockText.Text = _settings.Current.Use24HourClock
            ? now.ToString("HH:mm")
            : now.ToString("h:mm tt").ToUpperInvariant();
    }

    private void AnimateEqualizerStep()
    {
        var (l, m, r) = _audio.GetLiveAudioPeaks();
        double t1 = l > 0.004f ? 3.0 + Math.Sqrt(Math.Clamp(l * 1.45, 0, 1)) * 10.0 : 3.2;
        double t2 = m > 0.004f ? 3.5 + Math.Sqrt(Math.Clamp(m * 1.65, 0, 1)) * 9.5 : 4.2;
        double t3 = r > 0.004f ? 3.0 + Math.Sqrt(Math.Clamp(r * 1.45, 0, 1)) * 10.0 : 3.2;

        _eqSmooth1 = _eqSmooth1 * 0.62 + t1 * 0.38;
        _eqSmooth2 = _eqSmooth2 * 0.62 + t2 * 0.38;
        _eqSmooth3 = _eqSmooth3 * 0.62 + t3 * 0.38;

        var s1 = Math.Clamp(_eqSmooth1, 2.5, 13.0) / 13.0;
        var s2 = Math.Clamp(_eqSmooth2, 2.5, 13.0) / 13.0;
        var s3 = Math.Clamp(_eqSmooth3, 2.5, 13.0) / 13.0;
        if (Math.Abs(EqBar1Scale.ScaleY - s1) > 0.015) EqBar1Scale.ScaleY = s1;
        if (Math.Abs(EqBar2Scale.ScaleY - s2) > 0.015) EqBar2Scale.ScaleY = s2;
        if (Math.Abs(EqBar3Scale.ScaleY - s3) > 0.015) EqBar3Scale.ScaleY = s3;
    }

    private void ShowVolumeHud(float volume, bool muted)
    {
        if (_mode == IslandDisplayMode.Hidden)
        {
            if (_fullscreen.Current.IsGameOrVideoActive && _settings.Current.SuppressPeeksOverGames) return;
            RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow(), autoDismissTransient: true);
        }

        _transientKind = TransientBannerKind.VolumeHud;
        _transientClickTarget = WidgetType.VolumeMixer;
        _transientAccentColor = muted ? Color.FromRgb(255, 69, 58) : Color.FromRgb(220, 220, 232);
        VolumeHudIcon.Glyph = muted || volume < 0.01f ? "\uE74F" : "\uE767";
        VolumeHudValueText.Text = muted ? "Muted" : $"{(int)Math.Round(volume * 100)}";
        var targetVolW = muted ? 0 : Math.Clamp(volume, 0, 1) * 140.0;
        if (AreAnimationsActive)
        {
            VolumeHudFill.BeginAnimation(WidthProperty, new DoubleAnimation(targetVolW, TimeSpan.FromMilliseconds(95))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });
        }
        else
        {
            VolumeHudFill.BeginAnimation(WidthProperty, null);
            VolumeHudFill.Width = targetVolW;
        }

        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        RestartTransientTimer(2.1);
    }

    private void ShowHardwareHud(HardwareHudEvent ev)
    {
        if (_mode == IslandDisplayMode.Hidden)
        {
            if (_fullscreen.Current.IsGameOrVideoActive && _settings.Current.SuppressPeeksOverGames) return;
            RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow(), autoDismissTransient: true);
        }

        _transientKind = TransientBannerKind.HardwareHud;
        _transientClickTarget = ev.Kind == HardwareHudKind.MicMute ? WidgetType.VolumeMixer : WidgetType.SystemStats;

        var accent = ParseBrush(ev.AccentHex);
        _transientAccentColor = accent.Color;
        HwHudIcon.Foreground = accent;
        HwHudIcon.Glyph = ev.Kind switch
        {
            HardwareHudKind.Brightness => "\uE706",
            HardwareHudKind.BatteryCharging => "\uE83E",
            HardwareHudKind.BatteryLow => "\uE850",
            HardwareHudKind.CapsLock => "\uE765",
            HardwareHudKind.MicMute => ev.ValueText == "Muted" ? "\uEC54" : "\uE720",
            _ => "\uE946"
        };

        if (ev.Progress01 is double p)
        {
            HwHudBarTrack.Visibility = Visibility.Visible;
            HwHudTitleText.Visibility = Visibility.Collapsed;
            HwHudBarFill.Background = accent;
            var targetBarW = Math.Clamp(p, 0, 1) * 124.0;
            if (AreAnimationsActive)
            {
                HwHudBarFill.BeginAnimation(WidthProperty, new DoubleAnimation(targetBarW, TimeSpan.FromMilliseconds(95))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            }
            else
            {
                HwHudBarFill.BeginAnimation(WidthProperty, null);
                HwHudBarFill.Width = targetBarW;
            }
        }
        else
        {
            HwHudBarTrack.Visibility = Visibility.Collapsed;
            HwHudTitleText.Visibility = Visibility.Visible;
            HwHudTitleText.Text = ev.Title;
        }

        HwHudValueText.Text = ev.ValueText;
        HwHudValueText.Foreground = accent;

        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        RestartTransientTimer(ev.Kind == HardwareHudKind.BatteryLow ? 3.5 : 2.1);
    }

    private void ShowCopiedToast(ClipboardEntry entry)
    {
        if (_mode == IslandDisplayMode.Hidden && _fullscreen.Current.IsGameOrVideoActive && _settings.Current.SuppressPeeksOverGames)
            return;

        if (_mode == IslandDisplayMode.Hidden)
            RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow(), autoDismissTransient: true);

        _transientKind = TransientBannerKind.CopiedToast;
        _transientClickTarget = WidgetType.Clipboard;
        _transientAccentColor = Color.FromRgb(48, 209, 88);
        CopiedPreviewText.Text = entry.Kind == ClipboardItemKind.Image ? "Image" : entry.DisplayPreview;

        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        RestartTransientTimer(2.2);
    }

    private void ShowNotificationPeek(InboxNotification notif)
    {
        if (_fullscreen.Current.IsGameOrVideoActive && _settings.Current.SuppressPeeksOverGames)
            return;

        if (_mode == IslandDisplayMode.Hidden)
            RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow(), autoDismissTransient: true);

        _transientKind = TransientBannerKind.NotificationPeek;
        _transientClickTarget = WidgetType.Inbox;
        _transientAccentColor = ParseBrush(notif.AccentHex).Color;
        PeekTitleText.Text = notif.Title;
        PeekBodyText.Text = string.IsNullOrWhiteSpace(notif.Body) ? notif.AppName : notif.Body;
        PeekImage.Source = notif.AppIcon;
        PeekGlyph.Glyph = notif.AppGlyph;
        PeekGlyph.Foreground = Brushes.White;
        PeekGlyph.Visibility = notif.AppIcon is null ? Visibility.Visible : Visibility.Collapsed;

        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        RestartTransientTimer(4.0);
    }

    private void ShowSongChangePeek(MediaTrackInfo track)
    {
        if (_mode == IslandDisplayMode.Hidden)
            RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow(), autoDismissTransient: true);

        _transientKind = TransientBannerKind.SongChangePeek;
        _transientClickTarget = WidgetType.NowPlaying;
        _transientAccentColor = track.AccentColor ?? Color.FromRgb(124, 109, 248);
        PeekTitleText.Text = track.Title;
        PeekBodyText.Text = string.IsNullOrWhiteSpace(track.Artist) ? track.SourceAppDisplayName : track.Artist;
        PeekImage.Source = track.Thumbnail;
        PeekGlyph.Glyph = "\uE8D6";
        PeekGlyph.Foreground = Brushes.White;
        PeekGlyph.Visibility = track.Thumbnail is null ? Visibility.Visible : Visibility.Collapsed;

        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        RestartTransientTimer(3.5);
    }

    private void ShowMeetingPeek(CalendarEventItem ev)
    {
        if (_fullscreen.Current.IsGameOrVideoActive && _settings.Current.SuppressPeeksOverGames)
            return;
        if (_mode == IslandDisplayMode.Hidden)
            RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow(), autoDismissTransient: true);

        _sounds.PlayAlertPing();
        _transientKind = TransientBannerKind.MeetingPeek;
        _transientClickTarget = WidgetType.Calendar;
        _transientAccentColor = Color.FromRgb(90, 200, 250);
        PeekTitleText.Text = ev.Title;
        PeekBodyText.Text = $"{ev.CountdownLabel} · {ev.TimeRangeText}";
        PeekImage.Source = null;
        PeekGlyph.Glyph = "\uE787";
        PeekGlyph.Foreground = CalendarBlueBrush;
        PeekGlyph.Visibility = Visibility.Visible;

        RefreshClosedPillContent();
        UpdateContextualRimGlow();
        RestartTransientTimer(5.0);
    }

    private void RestartTransientTimer(double seconds)
    {
        _transientDismissTimer.Stop();
        _transientDismissTimer.Interval = TimeSpan.FromSeconds(seconds);
        _transientDismissTimer.Start();
    }

    private void ClearTransientBanner(bool recomputeLayout = true)
    {
        _transientDismissTimer.Stop();
        if (_transientKind == TransientBannerKind.None) return;
        _transientKind = TransientBannerKind.None;
        _transientClickTarget = null;
        _transientAccentColor = null;

        if (!recomputeLayout) return;

        if (_temporarilyRevealedOverFullscreen && _mode == IslandDisplayMode.Closed && !IsMouseOver && ShouldAutoHideNow())
        {
            _temporarilyRevealedOverFullscreen = false;
            SetMode(IslandDisplayMode.Hidden);
        }
        else
        {
            RefreshClosedPillContent();
            UpdateContextualRimGlow();
            EvaluateAutoHide();
        }
    }

    private bool HasOngoingLiveActivity() =>
        GetOrderedLiveActivities().Count > 0 || _transientKind != TransientBannerKind.None;

    private bool ShouldAutoHideNow()
    {
        if (_userManuallyHidden) return true;
        var env = _fullscreen.Current;
        if (_settings.Current.HideOverFullscreen && env.IsFullscreen) return true;
        if (_settings.Current.HideOverMaximized && env.IsMaximized) return true;
        if (_settings.Current.HideWhenNothingActive && !HasOngoingLiveActivity()) return true;
        return false;
    }

    private void EvaluateAutoHide()
    {
        if (_mode == IslandDisplayMode.Expanded) return;

        if (ShouldAutoHideNow())
        {
            if (!_temporarilyRevealedOverFullscreen && _transientKind == TransientBannerKind.None && _mode != IslandDisplayMode.Hidden)
                SetMode(IslandDisplayMode.Hidden);
        }
        else
        {
            _temporarilyRevealedOverFullscreen = false;
            if (_mode == IslandDisplayMode.Hidden)
                SetMode(IslandDisplayMode.Closed);
        }
    }

    private void HandleScreenEnvironmentChanged(ScreenEnvironmentState env)
    {
        if (_mode == IslandDisplayMode.Hidden)
        {
            var targetBumpOpacity = env.IsCursorAtTopBump ? 0.92 : 0.01;
            HiddenBumpVisual.BeginAnimation(OpacityProperty, new DoubleAnimation(targetBumpOpacity, TimeSpan.FromMilliseconds(140)));

            if (env.IsCursorAtTopBump && _settings.Current.HoverBumpToShow && !env.IsGameOrVideoActive)
            {
                _hoverRevealTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(60, _settings.Current.HoverBumpDelayMs));
                _hoverRevealTimer.Start();
            }
            else
            {
                _hoverRevealTimer.Stop();
            }
        }

        EvaluateAutoHide();
    }

    private void RevealFromHidden(bool temporaryOverFullscreen, bool autoDismissTransient = false)
    {
        _userManuallyHidden = false;
        _temporarilyRevealedOverFullscreen = temporaryOverFullscreen;
        SetMode(IslandDisplayMode.Closed);
        if (!autoDismissTransient) ScheduleAutoRehideIfNeeded();
    }

    private void ScheduleAutoRehideIfNeeded()
    {
        _autoRehideTimer.Stop();
        if (_temporarilyRevealedOverFullscreen && _settings.Current.AutoRehideAfterReveal)
        {
            _autoRehideTimer.Interval = TimeSpan.FromSeconds(Math.Clamp(_settings.Current.AutoRehideDelaySeconds, 1, 60));
            _autoRehideTimer.Start();
        }
    }

    private void UpdateZenOverlay()
    {
        if (_focus.IsZenDimActive)
        {
            _zenOverlay ??= new ZenOverlayWindow();
            _zenOverlay.ShowVeil(_fullscreen.GetTargetScreen(), _settings.Current.ZenDimOpacity, _settings.Current.ZenGrayscaleTint);
            NativeMethods.EnsureTopmost(this);
        }
        else
        {
            _zenOverlay?.HideVeil();
        }
    }

    private WidgetType PickSmartDefaultWidget()
    {
        if (_transientClickTarget is WidgetType t && IsWidgetEnabled(t)) return t;
        return _primaryActivity switch
        {
            LiveActivityKind.ClaudeNeedsInput or LiveActivityKind.ClaudeWorking when IsWidgetEnabled(WidgetType.ClaudeCode) => WidgetType.ClaudeCode,
            LiveActivityKind.NowPlaying when IsWidgetEnabled(WidgetType.NowPlaying) => WidgetType.NowPlaying,
            LiveActivityKind.FocusTimer when IsWidgetEnabled(WidgetType.FocusTimer) => WidgetType.FocusTimer,
            LiveActivityKind.Caffeine when IsWidgetEnabled(WidgetType.SystemStats) => WidgetType.SystemStats,
            _ => IsWidgetEnabled(_activeWidget) ? _activeWidget : _settings.Current.GetEnabledWidgets()[0]
        };
    }

    private bool IsWidgetEnabled(WidgetType wt) =>
        _settings.Current.GetEnabledWidgets().Contains(wt);

    private UserControl GetOrCreateWidget(WidgetType wt)
    {
        if (_widgets.TryGetValue(wt, out var existing))
            return existing;

        UserControl created = wt switch
        {
            WidgetType.Clock => CreateClockWidget(),
            WidgetType.NowPlaying => new NowPlayingWidget(_media, _audio, _settings),
            WidgetType.FocusTimer => CreateFocusWidget(),
            WidgetType.Notes => new NotesWidget(_notes, () => AreAnimationsActive),
            WidgetType.Inbox => CreateInboxWidget(),
            WidgetType.Clipboard => CreateClipboardWidget(),
            WidgetType.VolumeMixer => new VolumeMixerWidget(_audio, _sounds),
            WidgetType.FileShelf => new FileShelfWidget(_fileShelf),
            WidgetType.Calendar => CreateCalendarWidget(),
            WidgetType.SystemStats => new SystemStatsWidget(_systemStats),
            WidgetType.ClaudeCode => CreateClaudeWidget(),
            _ => CreateClockWidget()
        };
        _widgets[wt] = created;
        return created;
    }

    private ClockWidget CreateClockWidget()
    {
        var w = new ClockWidget(_settings);
        w.SettingsRequested += (_, _) => OpenSettings("ClockFocus");
        return w;
    }

    private FocusTimerWidget CreateFocusWidget()
    {
        var w = new FocusTimerWidget(_focus, () => AreAnimationsActive);
        w.SettingsRequested += (_, _) => OpenSettings("ClockFocus");
        return w;
    }

    private InboxWidget CreateInboxWidget()
    {
        var w = new InboxWidget(_notifications);
        w.SettingsRequested += (_, _) => OpenSettings("Integrations");
        return w;
    }

    private ClipboardWidget CreateClipboardWidget()
    {
        var w = new ClipboardWidget(_clipboard, () => AreAnimationsActive);
        w.SettingsRequested += (_, _) => OpenSettings("Interactions");
        return w;
    }

    private CalendarWidget CreateCalendarWidget()
    {
        var w = new CalendarWidget(_calendar);
        w.SettingsRequested += (_, _) => OpenSettings("ClockFocus");
        return w;
    }

    private ClaudeCodeWidget CreateClaudeWidget()
    {
        var w = new ClaudeCodeWidget(_claude, _settings);
        w.SettingsRequested += (_, _) => OpenSettings("Integrations");
        return w;
    }

    private void SelectWidget(WidgetType wt, bool animate, int directionHint = 0)
    {
        var enabled = _settings.Current.GetEnabledWidgets();
        if (!enabled.Contains(wt)) wt = enabled[0];

        int prevIdx = enabled.IndexOf(_activeWidget);
        int nextIdx = enabled.IndexOf(wt);
        bool changed = _activeWidget != wt;
        _activeWidget = wt;
        _settings.Current.LastActiveWidget = wt;

        if (animate && changed)
        {
            _sounds.PlayTactileTick();
            ShowWidgetSwitchPill(wt);
        }

        var view = GetOrCreateWidget(wt);
        bool doAnim = animate && changed && AreAnimationsActive;

        if (doAnim)
        {
            int dir = directionHint != 0
                ? Math.Sign(directionHint)
                : (prevIdx >= 0 && nextIdx >= 0 && nextIdx != prevIdx ? Math.Sign(nextIdx - prevIdx) : 1);

            ActiveWidgetPresenter.Effect = null;
            ActiveWidgetPresenter.Opacity = 1.0;
            ActiveWidgetPresenter.Content = view;

            var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
            ActiveWidgetPresenter.BeginAnimation(OpacityProperty, new DoubleAnimation(0.45, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = easeOut, FillBehavior = FillBehavior.Stop });
            var rebound = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.75 };
            WidgetSlideTransform.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dir * 24.0, 0.0, TimeSpan.FromMilliseconds(285)) { EasingFunction = rebound, FillBehavior = FillBehavior.Stop });
            PlayWidgetEntrance();
        }
        else
        {
            ActiveWidgetPresenter.Effect = null;
            ActiveWidgetPresenter.BeginAnimation(OpacityProperty, null);
            WidgetSlideTransform.BeginAnimation(TranslateTransform.XProperty, null);
            ActiveWidgetPresenter.Content = view;
            ActiveWidgetPresenter.Opacity = 1.0;
            WidgetSlideTransform.X = 0;
        }

        RebuildWidgetNavigation(animateIndicator: animate);
    }

    private void ShowWidgetSwitchPill(WidgetType wt)
    {
        var cfg = new WidgetConfig { Type = wt };
        SwitchPillGlyph.Glyph = cfg.Glyph;
        SwitchPillText.Text = cfg.DisplayName;

        if (!AreAnimationsActive)
        {
            SwitchPillShift.BeginAnimation(TranslateTransform.YProperty, null);
            var label = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
            label.KeyFrames.Add(new DiscreteDoubleKeyFrame(0.96, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            label.Duration = TimeSpan.FromMilliseconds(680);
            SwitchPillBorder.BeginAnimation(OpacityProperty, label);
            return;
        }

        var easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
        var easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };

        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(SwitchPillBorder.Opacity, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0.96, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110))) { EasingFunction = easeOut });
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0.96, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(680))));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(920))) { EasingFunction = easeIn });
        SwitchPillBorder.BeginAnimation(OpacityProperty, anim);

        var shiftAnim = new DoubleAnimationUsingKeyFrames();
        var fromY = SwitchPillBorder.Opacity > 0.01 ? SwitchPillShift.Y : -4.0;
        shiftAnim.KeyFrames.Add(new LinearDoubleKeyFrame(fromY, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        shiftAnim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.25 } });
        shiftAnim.KeyFrames.Add(new LinearDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(680))));
        shiftAnim.KeyFrames.Add(new EasingDoubleKeyFrame(-4.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(920))) { EasingFunction = easeIn });
        SwitchPillShift.BeginAnimation(TranslateTransform.YProperty, shiftAnim);
    }

    private void CycleWidget(int delta)
    {
        var enabled = _settings.Current.GetEnabledWidgets();
        if (enabled.Count <= 1) return;
        var idx = enabled.IndexOf(_activeWidget);
        if (idx < 0) idx = 0;
        var nextIdx = (idx + delta + enabled.Count) % enabled.Count;
        SelectWidget(enabled[nextIdx], animate: true, directionHint: delta);
    }

    private void RebuildWidgetNavigation(bool animateIndicator = true)
    {
        var enabled = _settings.Current.GetEnabledWidgets();
        bool useIconStrip = _settings.Current.ShowBottomIconStrip;

        int selected = enabled.IndexOf(_activeWidget);
        if (selected < 0)
        {
            SelectWidget(enabled[0], animate: false);
            return;
        }

        bool hasChoices = enabled.Count > 1;
        var panel = useIconStrip ? BottomIconStripPanel : WidgetDotsPanel;
        bool focusInNavigation = BottomIconStripPanel.IsKeyboardFocusWithin || WidgetDotsPanel.IsKeyboardFocusWithin;
        DotsColDef.Width = new GridLength(hasChoices && !useIconStrip ? 27 : 0);
        WidgetDotRail.Visibility = hasChoices && !useIconStrip ? Visibility.Visible : Visibility.Collapsed;
        BottomIconStripBar.Visibility = hasChoices && useIconStrip ? Visibility.Visible : Visibility.Collapsed;

        bool rebuild = _navigationUsesIcons != useIconStrip || !_navigationWidgets.SequenceEqual(enabled);
        if (rebuild)
        {
            _navigationWidgets = enabled;
            _navigationUsesIcons = useIconStrip;
            WidgetDotsPanel.Children.Clear();
            BottomIconStripPanel.Children.Clear();
            if (hasChoices)
                foreach (var widget in enabled)
                    panel.Children.Add(CreateNavigationChoice(widget, useIconStrip));
        }

        if (!hasChoices) return;

        for (int i = 0; i < enabled.Count; i++)
        {
            var button = (RadioButton)panel.Children[i];
            button.IsChecked = i == selected;
            button.IsTabStop = i == selected;
            if (i == selected && focusInNavigation) button.Focus();
        }

        if (rebuild || !animateIndicator || !AreAnimationsActive)
        {
            _navigationIndex.Snap(selected);
            PositionNavigationIndicator();
        }
        else if (_navigationIndex.Target != selected)
        {
            _navigationIndex.Target = selected;
            StartSpringLoop();
        }
    }

    private RadioButton CreateNavigationChoice(WidgetType widget, bool useIcon)
    {
        var config = new WidgetConfig { Type = widget };
        var choice = new RadioButton
        {
            Style = (Style)FindResource("WidgetNavigationChoice"),
            Width = useIcon ? StripItemWidth : 24,
            Height = useIcon ? 28 : DotRowHeight,
            Margin = useIcon ? new Thickness(StripItemMargin, 0, StripItemMargin, 0) : new Thickness(0),
            ToolTip = config.DisplayName,
            Content = useIcon ? SymbolIcon.Create(config.Glyph, 16) : new Border
            {
                Width = 4,
                Height = 4,
                CornerRadius = new CornerRadius(2),
                Background = (Brush)FindResource("TextMutedBrush")
            }
        };
        AutomationProperties.SetName(choice, config.DisplayName);
        choice.Checked += (_, _) =>
        {
            if (_activeWidget != widget) SelectWidget(widget, animate: true);
        };
        return choice;
    }

    private void PositionNavigationIndicator()
    {
        if (_navigationWidgets.Count <= 1) return;

        var index = Math.Clamp(_navigationIndex.Value, -0.1, _navigationWidgets.Count - 0.9);
        if (_navigationUsesIcons)
            BottomStripIndicatorX.X = StripItemMargin + index * (StripItemWidth + 2 * StripItemMargin);
        else
            DotIndicatorShift.Y = index * DotRowHeight;
    }

    private void OnWindowDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            if (_mode != IslandDisplayMode.Expanded || _activeWidget != WidgetType.FileShelf)
                OpenExpanded(WidgetType.FileShelf);
        }
    }

    private void OnWindowDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _fileShelf.AddPaths(files);
            if (_mode != IslandDisplayMode.Expanded || _activeWidget != WidgetType.FileShelf)
                OpenExpanded(WidgetType.FileShelf);
            e.Handled = true;
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (_mode != IslandDisplayMode.Expanded) return;

        if (e.Key == Key.Escape)
        {
            if (ActiveWidgetPresenter.Content is IWidgetEscapeHandler escHandler && escHandler.TryHandleEscape())
            {
                e.Handled = true;
                return;
            }
            CollapseToClosed();
            e.Handled = true;
            return;
        }

        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (Keyboard.FocusedElement is TextBoxBase or PasswordBox or RangeBase or Selector
            or RotaryVolumeDial or StudioFaderSlider) return;

        if (e.Key is Key.Right or Key.Down)
        {
            CycleWidget(1);
            e.Handled = true;
        }
        else if (e.Key is Key.Left or Key.Up)
        {
            CycleWidget(-1);
            e.Handled = true;
        }
        else if (e.Key >= Key.D1 && e.Key <= Key.D9)
        {
            int idx = e.Key - Key.D1;
            var enabled = _settings.Current.GetEnabledWidgets();
            if (idx < enabled.Count)
            {
                SelectWidget(enabled[idx], animate: true);
                e.Handled = true;
            }
        }
    }

    private void OnBumpMouseDown(object sender, MouseButtonEventArgs e)
    {
        _isPointerDown = true;
        _isDragging = false;
        _dragStartedFromBump = true;
        _pointerDownY = e.GetPosition(this).Y;
        _dragStartFloat = _springFloat.Value;
        _dragStartTop = 0;
        _dragStartH = 0;
        _dragStartTime = DateTimeOffset.UtcNow;
        HiddenBumpHitZone.CaptureMouse();
        e.Handled = true;
    }

    private void OnIslandMouseDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveDescendant(e.OriginalSource as DependencyObject))
            return;

        _hoverExpandTimer.Stop();
        _isPointerDown = true;
        _isDragging = false;
        _dragStartedFromBump = false;
        _pointerDownY = e.GetPosition(this).Y;
        _dragStartFloat = _springFloat.Value;
        _dragStartTop = _springTop.Value;
        _dragStartH = _springH.Value;
        _dragStartTime = DateTimeOffset.UtcNow;
        Chrome.CaptureMouse();
        if (_mode == IslandDisplayMode.Closed) UpdateSpringTargets();
        e.Handled = true;
    }

    private void OnIslandMouseMove(object sender, MouseEventArgs e)
    {
        if (!_isPointerDown) return;
        var dy = e.GetPosition(this).Y - _pointerDownY;

        if (!_isDragging && Math.Abs(dy) > 7)
            _isDragging = true;

        if (!_isDragging) return;
        StopSpringLoop();

        if (_dragStartedFromBump)
        {
            var pull = Math.Clamp(dy, 0, 44);
            _springW.Snap(110 + pull * 1.4);
            _springH.Snap(Math.Min(32, pull * 0.85));
            _springTop.Snap(_settings.Current.Shape == IslandShape.Floating ? pull * 0.22 : 0);
            _springFloat.Snap(_settings.Current.Shape == IslandShape.Floating ? Math.Clamp(pull / 36.0, 0, 1) : 0);
            _springRadius.Snap(14);
            _springEar.Snap(_settings.Current.Shape == IslandShape.Floating ? 0 : 11);
            ApplySpringValuesToVisuals();
            return;
        }

        ApplyIslandDrag(dy);
    }

    private void ApplyIslandDrag(double dy)
    {
        double top = _dragStartTop;
        double height = _dragStartH;
        double progress = _dragStartFloat;
        bool canSwitch = _settings.Current.AllowDragShapeSwitch;

        if (dy < 0)
        {
            var dockDistance = canSwitch && _settings.Current.Shape == IslandShape.Floating ? 22.0 : 0.0;
            var dock = dockDistance > 0 ? Math.Min(1, -dy / dockDistance) : 0;
            var shrink = Math.Clamp((-dy - dockDistance) / 60.0, 0, 0.88);
            height = Math.Max(6, height * (1 - shrink));
            top *= (1 - dock) * (1 - shrink);
            progress *= (1 - dock) * (1 - shrink);
        }
        else if (canSwitch)
        {
            top = Math.Min(22, top + dy * 0.35);
            if (_settings.Current.Shape == IslandShape.Notch)
                progress += (1 - progress) * Math.Min(1, dy / 42);
        }

        _springTop.Snap(top);
        _springH.Snap(height);
        _springFloat.Snap(progress);
        ApplySpringValuesToVisuals();
    }

    private void OnIslandLostCapture(object sender, MouseEventArgs e)
    {
        if (!_isPointerDown) return;
        _isPointerDown = false;
        _isDragging = false;
        UpdateSpringTargets();
    }

    private void OnIslandMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (!_isPointerDown) return;
        _isPointerDown = false;
        Chrome.ReleaseMouseCapture();
        HiddenBumpHitZone.ReleaseMouseCapture();

        var dy = e.GetPosition(this).Y - _pointerDownY;
        var elapsedSec = Math.Max(0.05, (DateTimeOffset.UtcNow - _dragStartTime).TotalSeconds);
        var velocityY = dy / elapsedSec;

        if (!_isDragging)
        {
            if (_dragStartedFromBump)
                RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow());
            else if (_mode == IslandDisplayMode.Closed)
                OpenExpanded();
            return;
        }

        _isDragging = false;

        if (_dragStartedFromBump)
        {
            if (dy > 16 || velocityY > 180)
                RevealFromHidden(temporaryOverFullscreen: ShouldAutoHideNow());
            else
                SetMode(IslandDisplayMode.Hidden);
            return;
        }

        if (dy < -36 || velocityY < -320)
        {
            _userManuallyHidden = true;
            _temporarilyRevealedOverFullscreen = false;
            SetMode(IslandDisplayMode.Hidden);
            return;
        }

        if (_settings.Current.AllowDragShapeSwitch)
        {
            if (_settings.Current.Shape == IslandShape.Notch && (dy > 28 || velocityY > 260))
            {
                _settings.Update(s => s.Shape = IslandShape.Floating);
                return;
            }
            if (_settings.Current.Shape == IslandShape.Floating && dy < -12 && dy >= -36)
            {
                _settings.Update(s => s.Shape = IslandShape.Notch);
                return;
            }
        }

        UpdateSpringTargets();
        if (AreAnimationsActive)
        {
            var kick = Math.Clamp(velocityY * 0.35, -240, 240);
            _springH.Impulse(kick);
            _springTop.Impulse(kick * 0.25);
        }
    }

    private void OnIslandMouseEnter(object sender, MouseEventArgs e)
    {
        _autoRehideTimer.Stop();
        if (_mode == IslandDisplayMode.Closed && !_isHoveringClosed)
        {
            _isHoveringClosed = true;
            RefreshClosedPillContent();

            if (_settings.Current.HoverToExpand)
            {
                _hoverExpandTimer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_settings.Current.HoverToExpandDelayMs, 120, 1200));
                _hoverExpandTimer.Start();
            }
        }
    }

    private void OnSplitBubbleMouseEnter(object sender, MouseEventArgs e)
    {
        _autoRehideTimer.Stop();
        var dur = TimeSpan.FromMilliseconds(130);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SplitBubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.04, dur) { EasingFunction = ease });
        SplitBubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.04, dur) { EasingFunction = ease });
    }

    private void OnSplitBubbleMouseLeave(object sender, MouseEventArgs e)
    {
        var dur = TimeSpan.FromMilliseconds(130);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        SplitBubbleScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        SplitBubbleScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        if (!ContentHost.IsMouseOver && !Chrome.IsMouseOver && _mode == IslandDisplayMode.Closed)
            ScheduleAutoRehideIfNeeded();
    }

    private void OnIslandMouseLeave(object sender, MouseEventArgs e)
    {
        if (ContentHost.IsMouseOver || Chrome.IsMouseOver)
            return;

        _hoverExpandTimer.Stop();
        if (_isHoveringClosed)
        {
            _isHoveringClosed = false;
            if (_mode == IslandDisplayMode.Closed) RefreshClosedPillContent();
        }
        if (_mode == IslandDisplayMode.Closed && !SplitBubbleBorder.IsMouseOver)
            ScheduleAutoRehideIfNeeded();
    }

    private void OnIslandMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (_mode != IslandDisplayMode.Expanded) return;
        if (e.Handled) return;
        if (IsScrollableOrDialDescendant(e.OriginalSource as DependencyObject)) return;

        CycleWidget(e.Delta < 0 ? 1 : -1);
        e.Handled = true;
    }

    private void OnIslandRightClick(object sender, MouseButtonEventArgs e)
    {
        var menu = new ContextMenu { Style = TryFindResource("IslandContextMenu") as Style };
        var itemStyle = TryFindResource("IslandMenuItem") as Style;
        menu.Items.Add(MakeMenuItem(
            _mode == IslandDisplayMode.Hidden ? "Show island" : "Hide for now",
            "\uED1A", itemStyle, ToggleManualHide));

        menu.Items.Add(MakeMenuItem(
            _settings.Current.Shape == IslandShape.Notch ? "Switch to Floating" : "Switch to Notch",
            "\uE740", itemStyle, ToggleShape));

        menu.Items.Add(MakeMenuItem(
            "File Drop Shelf",
            "\uE8B7", itemStyle, () => OpenExpanded(WidgetType.FileShelf)));

        menu.Items.Add(MakeMenuItem(
            "Notifications (Inbox)",
            "\uEA8F", itemStyle, () => OpenExpanded(WidgetType.Inbox)));

        menu.Items.Add(MakeMenuItem(
            "Settings",
            "\uE713", itemStyle, () => OpenSettings()));

        menu.Items.Add(new Separator { Background = MenuSepBrush, Margin = new Thickness(6, 3, 6, 3) });

        menu.Items.Add(MakeMenuItem(
            "Quit Atoll",
            "\uE7E8", itemStyle, () => QuitRequested?.Invoke(this, EventArgs.Empty)));

        menu.Opened += (_, _) => IslandInteractionGuard.Begin(menu);
        menu.Closed += (_, _) => IslandInteractionGuard.End(menu);
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static MenuItem MakeMenuItem(string header, string glyph, Style? style, Action onClick)
    {
        var mi = new MenuItem
        {
            Header = header,
            Style = style,
            Icon = SymbolIcon.Create(glyph, 16, MenuIconBrush)
        };
        mi.Click += (_, _) => onClick();
        return mi;
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_mode == IslandDisplayMode.Expanded &&
            !IslandInteractionGuard.IsActive &&
            DateTime.UtcNow >= _ignoreDeactivateUntilUtc)
        {
            CollapseToClosed();
        }
    }

    private void OpenSettings(string? page = null)
    {
        CollapseToClosed();
        if (string.IsNullOrWhiteSpace(page))
            SettingsRequested?.Invoke(this, EventArgs.Empty);
        else
            SettingsPageRequested?.Invoke(this, page);
    }

    private static SolidColorBrush ParseBrush(string hex)
    {
        try { return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return Brushes.White; }
    }

    private static bool IsInteractiveDescendant(DependencyObject? obj)
    {
        while (obj is not null)
        {
            if (obj is ButtonBase or TextBoxBase or RotaryVolumeDial or StudioFaderSlider or RangeBase or Selector)
                return true;
            if (obj is FrameworkElement fe && (fe.Cursor == Cursors.Hand || fe.Name == "SeekTrackHitArea" || fe.Name == "AppVolumeTrack"))
                return true;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return false;
    }

    private static bool IsScrollableOrDialDescendant(DependencyObject? obj)
    {
        while (obj is not null)
        {
            if (obj is RotaryVolumeDial or StudioFaderSlider)
                return true;
            if (obj is ScrollViewer sv && (sv.ScrollableHeight > 2 || sv.ScrollableWidth > 2))
                return true;
            obj = VisualTreeHelper.GetParent(obj);
        }
        return false;
    }
}
