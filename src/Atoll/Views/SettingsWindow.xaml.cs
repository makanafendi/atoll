using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Forms;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Atoll.Assets;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;
using Button = System.Windows.Controls.Button;
using CheckBox = System.Windows.Controls.CheckBox;
using Cursors = System.Windows.Input.Cursors;
using DataObject = System.Windows.DataObject;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using Orientation = System.Windows.Controls.Orientation;

namespace Atoll.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsService _settings;
    private readonly FullscreenMonitorService _fullscreen;
    private readonly NotificationService _notifications;
    private readonly ClaudeCodeService _claude;
    private readonly LocalHookServer _hookServer;
    private readonly CalendarService _calendar;
    private readonly SoundEffectsService _sounds;
    private readonly DispatcherTimer _sliderSaveTimer;
    private bool _hasPendingSliderSave;
    private bool _loading = true;
    private Point _widgetDragStart;
    private int _draggedWidgetIdx = -1;

    private static readonly (string City, string TzId)[] PopularCities =
    [
        ("Manila", "Singapore Standard Time"),
        ("Singapore", "Singapore Standard Time"),
        ("Tokyo", "Tokyo Standard Time"),
        ("Seoul", "Korea Standard Time"),
        ("Sydney", "AUS Eastern Standard Time"),
        ("London", "GMT Standard Time"),
        ("Paris", "Romance Standard Time"),
        ("Berlin", "W. Europe Standard Time"),
        ("Dubai", "Arabian Standard Time"),
        ("New York", "Eastern Standard Time"),
        ("Chicago", "Central Standard Time"),
        ("San Francisco", "Pacific Standard Time"),
        ("Los Angeles", "Pacific Standard Time"),
        ("Toronto", "Eastern Standard Time"),
        ("São Paulo", "E. South America Standard Time"),
        ("Mumbai", "India Standard Time")
    ];

    public SettingsWindow(
        SettingsService settings,
        FullscreenMonitorService fullscreen,
        NotificationService notifications,
        ClaudeCodeService claude,
        LocalHookServer hookServer,
        CalendarService calendar,
        SoundEffectsService sounds)
    {
        InitializeComponent();
        Icon = AtollIcon.CreateWindowIcon();
        SourceInitialized += (_, _) => NativeMethods.EnableDarkTitleBar(this);
        Loaded += (_, _) => PlayOpenAnimation();
        _settings = settings;
        _fullscreen = fullscreen;
        _notifications = notifications;
        _claude = claude;
        _hookServer = hookServer;
        _calendar = calendar;
        _sounds = sounds;

        Title = $"Atoll {UpdateService.CurrentVersion}";
        var workArea = SystemParameters.WorkArea;
        if (workArea.Height > 0)
            Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 48));
        if (workArea.Width > 0)
            Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 48));

        _sliderSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _sliderSaveTimer.Tick += (_, _) => FlushPendingSliderSave();

        UpdateService.AvailableChanged += OnUpdateAvailable;
        Closed += (_, _) =>
        {
            UpdateService.AvailableChanged -= OnUpdateAvailable;
            FlushPendingSliderSave();
        };
        RefreshUpdateButton();
        _claude.RepairAgentHooks();
        _ = UpdateService.CheckForUpdateAsync();
        PopulateFields();
        SwitchPage("Appearance");
        _loading = false;
    }

    private void PlayOpenAnimation()
    {
        if (Content is not UIElement root) return;
        if (!_settings.Current.RespectWindowsAnimations || !NativeMethods.AreWindowsAnimationsEnabled()) return;

        var shift = new TranslateTransform(0, 14);
        root.RenderTransform = shift;
        root.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(260))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        shift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14.0, 0.0, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.2 }
        });
    }

    internal void ShowUpdatePreview(string version)
    {
        UpdateAvailableButton.Visibility = Visibility.Visible;
        UpdateAvailableButton.IsEnabled = true;
        UpdateAvailableText.Text = $"Update to {version}";
    }

    internal void AuditSelectTab(int index)
    {
        var tags = new[] { "Appearance", "Interactions", "Widgets", "ClockFocus", "Sounds", "Integrations" };
        if (index >= 0 && index < tags.Length)
        {
            SwitchPage(tags[index]);
            ContentScroller.ScrollToTop();
        }
    }

    private void PopulateFields()
    {
        _loading = true;
        var s = _settings.Current;

        UpdateAppearancePickerStates();

        HorizOffsetSlider.Value = Math.Clamp(s.HorizontalOffsetPx, -300, 300);
        HorizOffsetText.Text = $"{s.HorizontalOffsetPx} px";

        DisplayCombo.Items.Clear();
        DisplayCombo.Items.Add(new ComboBoxItem { Content = "Primary display (automatic)", Tag = "" });
        int selDisplay = 0;
        var screens = Screen.AllScreens;
        for (int i = 0; i < screens.Length; i++)
        {
            var sc = screens[i];
            var lbl = sc.Primary
                ? $"Display {i + 1}, {sc.Bounds.Width}×{sc.Bounds.Height}, primary"
                : $"Display {i + 1}, {sc.Bounds.Width}×{sc.Bounds.Height}";
            DisplayCombo.Items.Add(new ComboBoxItem { Content = lbl, Tag = sc.DeviceName });
            if (string.Equals(sc.DeviceName, s.PreferredDisplayDeviceName, StringComparison.OrdinalIgnoreCase))
                selDisplay = i + 1;
        }
        DisplayCombo.SelectedIndex = selDisplay;

        DragSwitchCheck.IsChecked = s.AllowDragShapeSwitch;
        SplitBubbleCheck.IsChecked = s.EnableSplitLiveBubble;
        ClosedHoverControlsCheck.IsChecked = s.EnableClosedHoverControls;
        ContextualRimGlowCheck.IsChecked = s.EnableContextualRimGlow;
        AdaptiveGlowCheck.IsChecked = s.EnableAdaptiveMediaGlow;
        StartWithWindowsCheck.IsChecked = s.StartWithWindows;
        RespectAnimCheck.IsChecked = s.RespectWindowsAnimations;
        TimerChimeCheck.IsChecked = s.EnableTimerChime;
        AlertChimeCheck.IsChecked = s.EnableAlertChime;
        TactileTicksCheck.IsChecked = s.EnableTactileUiTicks;

        ClosedTimeCheck.IsChecked = s.ShowTimeOnClosedIsland;
        VolumeHudCheck.IsChecked = s.ShowVolumeHudOnIsland;
        BrightnessHudCheck.IsChecked = s.ShowBrightnessHudOnIsland;
        BatteryHudCheck.IsChecked = s.ShowBatteryHudOnIsland;
        CapsLockHudCheck.IsChecked = s.ShowCapsLockHudOnIsland;
        MicHudCheck.IsChecked = s.ShowMicHudOnIsland;
        CopiedToastCheck.IsChecked = s.ShowCopiedToastOnIsland;
        SongsChangeOnlyCheck.IsChecked = s.SongsPopOutOnlyOnChange;
        PeekNotifCheck.IsChecked = s.PeekIncomingNotifications;

        HoverExpandCheck.IsChecked = s.HoverToExpand;
        GlobalHotkeysCheck.IsChecked = s.EnableGlobalHotkeys;
        HideFullscreenCheck.IsChecked = s.HideOverFullscreen;
        HideMaximizedCheck.IsChecked = s.HideOverMaximized;
        HideIdleCheck.IsChecked = s.HideWhenNothingActive;
        SuppressGamesCheck.IsChecked = s.SuppressPeeksOverGames;
        HoverBumpCheck.IsChecked = s.HoverBumpToShow;
        AutoRehideCheck.IsChecked = s.AutoRehideAfterReveal;
        RehideDelaySlider.Value = Math.Clamp(s.AutoRehideDelaySeconds, 1, 30);
        RehideDelayText.Text = $"{s.AutoRehideDelaySeconds}s";

        Use24HourCheck.IsChecked = s.Use24HourClock;
        ZenDimCheck.IsChecked = s.ZenDimScreen;
        ZenGrayCheck.IsChecked = s.ZenGrayscaleTint;
        ZenOpacitySlider.Value = Math.Clamp(s.ZenDimOpacity, 0.15, 0.72);
        ZenOpacityText.Text = $"{(int)Math.Round(s.ZenDimOpacity * 100)}%";
        NoiseVolSlider.Value = Math.Clamp(s.AmbientNoiseVolume, 0.05, 0.85);
        NoiseVolText.Text = $"{(int)Math.Round(s.AmbientNoiseVolume * 100)}%";

        AddCityCombo.Items.Clear();
        foreach (var (city, tz) in PopularCities)
            AddCityCombo.Items.Add(new ComboBoxItem { Content = city, Tag = tz });
        AddCityCombo.SelectedIndex = 0;

        RebuildWidgetsOrderList();
        RebuildCitiesList();
        RebuildIcsFeedsList();
        RefreshIntegrationPanels();
        _loading = false;
    }

    private void UpdateAppearancePickerStates()
    {
        var s = _settings.Current;

        StylePickerCard(ShapeNotchBtn, s.Shape == IslandShape.Notch);
        StylePickerCard(ShapeFloatingBtn, s.Shape == IslandShape.Floating);

        StylePickerCard(ThemeObsidianBtn, s.Theme == IslandThemePreset.Obsidian);
        StylePickerCard(ThemeGraphiteBtn, s.Theme == IslandThemePreset.Graphite);
        StylePickerCard(ThemeFrostedBtn, s.Theme == IslandThemePreset.FrostedDark);
        StylePickerCard(ThemeMidnightBtn, s.Theme == IslandThemePreset.MidnightTint);

        StyleSegmentedOption(SizeCompactBtn, s.SizePreset == IslandSizePreset.Compact);
        StyleSegmentedOption(SizeStandardBtn, s.SizePreset == IslandSizePreset.Standard);
        StyleSegmentedOption(SizeSpaciousBtn, s.SizePreset == IslandSizePreset.Spacious);

        StyleSegmentedOption(NavStyleDotsBtn, !s.ShowBottomIconStrip);
        StyleSegmentedOption(NavStyleStripBtn, s.ShowBottomIconStrip);
    }

    private static readonly SolidColorBrush PickerSelectedBg = Freeze(Color.FromRgb(30, 30, 38));
    private static readonly SolidColorBrush PickerIdleBg = Freeze(Color.FromRgb(22, 22, 28));
    private static readonly SolidColorBrush PickerSelectedBorder = Freeze(Color.FromRgb(235, 235, 244));
    private static readonly SolidColorBrush PickerIdleBorder = Freeze(Color.FromArgb(30, 255, 255, 255));
    private static readonly SolidColorBrush SegSelectedBg = Freeze(Color.FromArgb(42, 255, 255, 255));
    private static readonly SolidColorBrush SegSelectedBorder = Freeze(Color.FromArgb(34, 255, 255, 255));
    private static readonly SolidColorBrush SegIdleFg = Freeze(Color.FromRgb(154, 154, 168));
    private static readonly SolidColorBrush DragGripBrush = Freeze(Color.FromRgb(128, 128, 140));
    private static readonly SolidColorBrush RowSubBrush = Freeze(Color.FromRgb(158, 158, 170));
    private static readonly SolidColorBrush RowHoverBrush = Freeze(Color.FromArgb(18, 255, 255, 255));
    private static readonly SolidColorBrush DropHighlightBrush = Freeze(Color.FromRgb(90, 200, 250));
    private static readonly SolidColorBrush FeedUrlBrush = Freeze(Color.FromRgb(185, 200, 224));
    private static readonly SolidColorBrush StatusGreenBrush = Freeze(Color.FromRgb(48, 209, 88));
    private static readonly SolidColorBrush StatusRedBrush = Freeze(Color.FromRgb(255, 69, 58));
    private static readonly SolidColorBrush StatusMutedBrush = Freeze(Color.FromRgb(168, 168, 180));
    private static readonly SolidColorBrush AgentIdleDotBrush = Freeze(Color.FromRgb(120, 120, 132));
    private static readonly SolidColorBrush DangerBgBrush = Freeze(Color.FromArgb(0x26, 0xFF, 0x45, 0x3A));
    private static readonly SolidColorBrush DangerBorderBrush = Freeze(Color.FromArgb(0x52, 0xFF, 0x45, 0x3A));
    private static readonly SolidColorBrush DangerFgBrush = Freeze(Color.FromRgb(0xFF, 0x80, 0x78));

    private static void StylePickerCard(Button btn, bool selected)
    {
        btn.Background = selected ? PickerSelectedBg : PickerIdleBg;
        btn.BorderBrush = selected ? PickerSelectedBorder : PickerIdleBorder;
        btn.BorderThickness = new Thickness(selected ? 1.5 : 1);
    }

    private static void StyleSegmentedOption(Button btn, bool selected)
    {
        btn.Background = selected ? SegSelectedBg : Brushes.Transparent;
        btn.BorderBrush = selected ? SegSelectedBorder : Brushes.Transparent;
        btn.Foreground = selected ? Brushes.White : SegIdleFg;
        btn.FontWeight = selected ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void RebuildWidgetsOrderList()
    {
        WidgetsOrderPanel.Children.Clear();
        var list = _settings.Current.Widgets;

        for (int i = 0; i < list.Count; i++)
        {
            var idx = i;
            var cfg = list[i];

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 7, 8, 7),
                Margin = new Thickness(0, 1, 0, 1),
                AllowDrop = true,
                Cursor = Cursors.SizeNS
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = "⠿",
                FontSize = 16,
                Padding = new Thickness(0, 1, 2, 1),
                Foreground = DragGripBrush,
                VerticalAlignment = VerticalAlignment.Center
            });

            var glyphTb = SymbolIcon.Create(cfg.Glyph, 18, Brushes.White);
            Grid.SetColumn(glyphTb, 1);
            row.Children.Add(glyphTb);

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            info.Children.Add(new TextBlock { Text = cfg.DisplayName, Foreground = Brushes.White, FontSize = 13, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
            info.Children.Add(new TextBlock
            {
                Text = cfg.Subtitle,
                Foreground = RowSubBrush,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 1, 12, 0)
            });
            Grid.SetColumn(info, 2);
            row.Children.Add(info);

            var controls = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            var upBtn = new Button { Style = TryFindResource("IslandIconButton") as Style, Content = "\uE70E", IsEnabled = idx > 0, ToolTip = "Move up", Margin = new Thickness(0, 0, 2, 0) };
            upBtn.Click += (_, _) =>
            {
                (list[idx - 1], list[idx]) = (list[idx], list[idx - 1]);
                _settings.Save();
                RebuildWidgetsOrderList();
            };

            var downBtn = new Button { Style = TryFindResource("IslandIconButton") as Style, Content = "\uE70D", IsEnabled = idx < list.Count - 1, ToolTip = "Move down", Margin = new Thickness(0, 0, 10, 0) };
            downBtn.Click += (_, _) =>
            {
                (list[idx + 1], list[idx]) = (list[idx], list[idx + 1]);
                _settings.Save();
                RebuildWidgetsOrderList();
            };

            var toggle = new CheckBox
            {
                Style = TryFindResource("DarkCheckBox") as Style,
                IsChecked = cfg.Enabled,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0)
            };
            toggle.Click += (_, _) =>
            {
                cfg.Enabled = toggle.IsChecked == true;
                if (_settings.Current.Widgets.All(w => !w.Enabled))
                {
                    cfg.Enabled = true;
                    toggle.IsChecked = true;
                }
                _settings.Save();
            };

            controls.Children.Add(upBtn);
            controls.Children.Add(downBtn);
            controls.Children.Add(toggle);
            Grid.SetColumn(controls, 3);
            row.Children.Add(controls);

            rowBorder.Child = row;
            rowBorder.MouseEnter += (_, _) => rowBorder.Background = RowHoverBrush;
            rowBorder.MouseLeave += (_, _) => rowBorder.Background = Brushes.Transparent;
            rowBorder.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (e.OriginalSource is DependencyObject d && IsButtonOrToggle(d)) return;
                _widgetDragStart = e.GetPosition(this);
                _draggedWidgetIdx = idx;
            };
            rowBorder.PreviewMouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _draggedWidgetIdx != idx) return;
                var pos = e.GetPosition(this);
                if (Math.Abs(pos.Y - _widgetDragStart.Y) > 6)
                {
                    DragDrop.DoDragDrop(rowBorder, new DataObject("AtollWidgetIdx", idx), DragDropEffects.Move);
                    _draggedWidgetIdx = -1;
                }
            };
            rowBorder.DragEnter += (_, e) =>
            {
                if (e.Data.GetDataPresent("AtollWidgetIdx"))
                    rowBorder.BorderBrush = DropHighlightBrush;
            };
            rowBorder.DragLeave += (_, _) => rowBorder.BorderBrush = Brushes.Transparent;
            rowBorder.Drop += (_, e) =>
            {
                rowBorder.BorderBrush = Brushes.Transparent;
                if (e.Data.GetDataPresent("AtollWidgetIdx") && e.Data.GetData("AtollWidgetIdx") is int fromIdx && fromIdx != idx)
                {
                    var moved = list[fromIdx];
                    list.RemoveAt(fromIdx);
                    list.Insert(idx, moved);
                    _settings.Save();
                    RebuildWidgetsOrderList();
                }
            };

            WidgetsOrderPanel.Children.Add(rowBorder);
        }
    }

    private static bool IsButtonOrToggle(DependencyObject d)
    {
        while (d is not null)
        {
            if (d is Button or CheckBox) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    private static string FormatCityLabel(WorldCityConfig city)
    {
        if (city.IsLocal) return $"{city.DisplayName} (Local)";
        try
        {
            var tz = TimeZoneInfo.FindSystemTimeZoneById(city.TimeZoneId);
            var offset = tz.GetUtcOffset(DateTimeOffset.UtcNow);
            var sign = offset >= TimeSpan.Zero ? "+" : "-";
            var abs = offset.Duration();
            var utc = abs.Minutes == 0
                ? $"UTC{sign}{abs.Hours}"
                : $"UTC{sign}{abs.Hours}:{abs.Minutes:D2}";
            return $"{city.DisplayName}, {utc}";
        }
        catch
        {
            return city.DisplayName;
        }
    }

    private void RebuildCitiesList()
    {
        CitiesListPanel.Children.Clear();
        var cities = _settings.Current.WorldCities;
        foreach (var city in cities.ToList())
        {
            var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = FormatCityLabel(city),
                Foreground = CityLabelBrush,
                FontSize = 12.5,
                TextWrapping = TextWrapping.Wrap,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            });

            if (!city.IsLocal)
            {
                var rm = new Button { Style = TryFindResource("IslandGhostButton") as Style, Content = "Remove", Padding = new Thickness(8, 2, 8, 2) };
                rm.Click += (_, _) =>
                {
                    cities.Remove(city);
                    _settings.Save();
                    RebuildCitiesList();
                };
                Grid.SetColumn(rm, 1);
                row.Children.Add(rm);
            }

            CitiesListPanel.Children.Add(row);
        }
    }

    private void RebuildIcsFeedsList()
    {
        IcsFeedsPanel.Children.Clear();
        CalendarSyncStatusText.Text = _calendar.LastSyncStatus;
        var feeds = _settings.Current.CalendarIcsUrls;
        foreach (var url in feeds.ToList())
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = url,
                Foreground = FeedUrlBrush,
                FontSize = 11.5,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });

            var rm = new Button { Style = TryFindResource("IslandGhostButton") as Style, Content = "Remove", Padding = new Thickness(8, 2, 8, 2) };
            rm.Click += (_, _) =>
            {
                feeds.Remove(url);
                _settings.Save();
                _ = _calendar.SyncFeedsAsync();
                RebuildIcsFeedsList();
            };
            Grid.SetColumn(rm, 1);
            row.Children.Add(rm);
            IcsFeedsPanel.Children.Add(row);
        }
    }

    private void RefreshIntegrationPanels()
    {
        InboxStatusDetail.Text = _notifications.CaptureStatusText;
        CalendarSyncStatusText.Text = _calendar.LastSyncStatus;
        RebuildAgentRows();
    }

    private void RebuildAgentRows()
    {
        AgentsHookPanel.Children.Clear();
        foreach (var agent in CodingAgents.All)
        {
            var installed = _claude.AreHooksInstalled(agent);
            var row = new Grid { Margin = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new System.Windows.Shapes.Ellipse
            {
                Width = 7,
                Height = 7,
                Fill = installed ? StatusGreenBrush : AgentIdleDotBrush,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left
            });

            var name = new TextBlock
            {
                Text = CodingAgents.Display(agent),
                Foreground = Brushes.White,
                FontSize = 13,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 8, 0)
            };
            Grid.SetColumn(name, 1);
            row.Children.Add(name);

            var btn = new Button
            {
                Style = TryFindResource(installed ? "IslandGhostButton" : "IslandPrimaryButton") as Style,
                Content = installed ? "Remove" : "Install",
                Padding = new Thickness(12, 4, 12, 4),
                VerticalAlignment = VerticalAlignment.Center
            };
            if (installed)
            {
                btn.Background = DangerBgBrush;
                btn.BorderBrush = DangerBorderBrush;
                btn.BorderThickness = new Thickness(1);
                btn.Foreground = DangerFgBrush;
            }
            var captured = agent;
            var wasInstalled = installed;
            btn.Click += (_, _) =>
            {
                var (ok, msg) = wasInstalled ? _claude.UninstallHooks(captured) : _claude.InstallHooks(captured);
                ClaudeActionResultText.Text = msg;
                ClaudeActionResultText.Foreground = ok ? StatusGreenBrush : StatusRedBrush;
                RebuildAgentRows();
            };
            Grid.SetColumn(btn, 2);
            row.Children.Add(btn);
            AgentsHookPanel.Children.Add(row);
        }
    }

    public void NavigateTo(string pageTag)
    {
        if (string.Equals(pageTag, "Integrations", StringComparison.Ordinal))
            RefreshIntegrationPanels();
        SwitchPage(pageTag);
    }

    private void SwitchPage(string tag, bool animate = false)
    {
        PageAppearance.Visibility = tag == "Appearance" ? Visibility.Visible : Visibility.Collapsed;
        PageInteractions.Visibility = tag == "Interactions" ? Visibility.Visible : Visibility.Collapsed;
        PageWidgets.Visibility = tag == "Widgets" ? Visibility.Visible : Visibility.Collapsed;
        PageClockFocus.Visibility = tag == "ClockFocus" ? Visibility.Visible : Visibility.Collapsed;
        PageSounds.Visibility = tag == "Sounds" ? Visibility.Visible : Visibility.Collapsed;
        PageIntegrations.Visibility = tag == "Integrations" ? Visibility.Visible : Visibility.Collapsed;

        HighlightNav(NavAppearance, tag == "Appearance");
        HighlightNav(NavInteractions, tag == "Interactions");
        HighlightNav(NavWidgets, tag == "Widgets");
        HighlightNav(NavClockFocus, tag == "ClockFocus");
        HighlightNav(NavSounds, tag == "Sounds");
        HighlightNav(NavIntegrations, tag == "Integrations");

        if (animate && _settings.Current.RespectWindowsAnimations && NativeMethods.AreWindowsAnimationsEnabled())
        {
            var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            SettingsPagesHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = ease });
            SettingsPageShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(8.0, 0.0, TimeSpan.FromMilliseconds(195)) { EasingFunction = ease });
        }
        else
        {
            SettingsPagesHost.BeginAnimation(OpacityProperty, null);
            SettingsPageShift.BeginAnimation(TranslateTransform.YProperty, null);
            SettingsPagesHost.Opacity = 1.0;
            SettingsPageShift.Y = 0;
        }
    }

    private static readonly SolidColorBrush CityLabelBrush = Freeze(Color.FromRgb(224, 224, 232));
    private static readonly SolidColorBrush NavActiveBackground = Freeze(Color.FromArgb(26, 255, 255, 255));
    private static readonly SolidColorBrush NavActiveBorder = Freeze(Color.FromArgb(30, 255, 255, 255));
    private static readonly SolidColorBrush NavActiveForeground = Freeze(Colors.White);
    private static readonly SolidColorBrush NavIdleForeground = Freeze(Color.FromRgb(162, 162, 176));

    private static SolidColorBrush Freeze(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static void HighlightNav(Button btn, bool active)
    {
        btn.Background = active ? NavActiveBackground : Brushes.Transparent;
        btn.BorderBrush = active ? NavActiveBorder : Brushes.Transparent;
        btn.Foreground = active ? NavActiveForeground : NavIdleForeground;
        btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void OnNavClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string tag)
        {
            SwitchPage(tag, animate: true);
            ContentScroller.ScrollToTop();
            if (tag == "Integrations")
                RefreshIntegrationPanels();
        }
    }

    private void OnPickShapeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string t && Enum.TryParse<IslandShape>(t, out var shape))
        {
            _settings.Update(s => s.Shape = shape);
            UpdateAppearancePickerStates();
        }
    }

    private void OnPickThemeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string t && Enum.TryParse<IslandThemePreset>(t, out var preset))
        {
            ThemeManager.Apply(preset);
            _settings.Update(s => s.Theme = preset);
            UpdateAppearancePickerStates();
        }
    }

    private void OnPickSizeClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string t && Enum.TryParse<IslandSizePreset>(t, out var preset))
        {
            _settings.Update(s => s.SizePreset = preset);
            UpdateAppearancePickerStates();
        }
    }

    private void OnPickNavStyleClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string t)
        {
            bool strip = t == "Strip";
            _settings.Update(s => s.ShowBottomIconStrip = strip);
            UpdateAppearancePickerStates();
        }
    }

    private void ScheduleSliderSave(Action<AppSettings> mutator)
    {
        _settings.UpdateLive(mutator);
        _hasPendingSliderSave = true;
        _sliderSaveTimer.Stop();
        _sliderSaveTimer.Start();
    }

    private void FlushPendingSliderSave()
    {
        _sliderSaveTimer.Stop();
        if (!_hasPendingSliderSave) return;
        _hasPendingSliderSave = false;
        _settings.Save();
    }

    private void OnHorizOffsetChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || HorizOffsetText is null) return;
        var px = (int)Math.Round(e.NewValue);
        HorizOffsetText.Text = $"{px} px";
        ScheduleSliderSave(s => s.HorizontalOffsetPx = px);
    }

    private void OnResetOffsetClick(object sender, RoutedEventArgs e)
    {
        _loading = true;
        HorizOffsetSlider.Value = 0;
        _loading = false;
        HorizOffsetText.Text = "0 px";
        _hasPendingSliderSave = false;
        _sliderSaveTimer.Stop();
        _settings.Update(s => s.HorizontalOffsetPx = 0);
    }

    private void OnTestBellClick(object sender, RoutedEventArgs e) => _sounds.PlayZenBell(forcePreview: true);
    private void OnTestPingClick(object sender, RoutedEventArgs e) => _sounds.PlayAlertPing(forcePreview: true);
    private void OnTestTickClick(object sender, RoutedEventArgs e) => _sounds.PlayTactileTick(forcePreview: true);

    private void OnDisplayChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_loading) return;
        if (DisplayCombo.SelectedItem is ComboBoxItem ci && ci.Tag is string dev)
            _settings.Update(s => s.PreferredDisplayDeviceName = dev);
    }

    private void OnGeneralCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Update(s =>
        {
            s.AllowDragShapeSwitch = DragSwitchCheck.IsChecked == true;
            s.EnableSplitLiveBubble = SplitBubbleCheck.IsChecked == true;
            s.EnableClosedHoverControls = ClosedHoverControlsCheck.IsChecked == true;
            s.EnableContextualRimGlow = ContextualRimGlowCheck.IsChecked == true;
            s.EnableAdaptiveMediaGlow = AdaptiveGlowCheck.IsChecked == true;
            s.StartWithWindows = StartWithWindowsCheck.IsChecked == true;
            s.RespectWindowsAnimations = RespectAnimCheck.IsChecked == true;
            s.EnableTimerChime = TimerChimeCheck.IsChecked == true;
            s.EnableAlertChime = AlertChimeCheck.IsChecked == true;
            s.EnableTactileUiTicks = TactileTicksCheck.IsChecked == true;
            s.ShowTimeOnClosedIsland = ClosedTimeCheck.IsChecked == true;
            s.ShowVolumeHudOnIsland = VolumeHudCheck.IsChecked == true;
            s.ShowBrightnessHudOnIsland = BrightnessHudCheck.IsChecked == true;
            s.ShowBatteryHudOnIsland = BatteryHudCheck.IsChecked == true;
            s.ShowCapsLockHudOnIsland = CapsLockHudCheck.IsChecked == true;
            s.ShowMicHudOnIsland = MicHudCheck.IsChecked == true;
            s.ShowCopiedToastOnIsland = CopiedToastCheck.IsChecked == true;
            s.SongsPopOutOnlyOnChange = SongsChangeOnlyCheck.IsChecked == true;
            s.PeekIncomingNotifications = PeekNotifCheck.IsChecked == true;
        });
    }

    private void OnBehaviorCheckChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Update(s =>
        {
            s.HoverToExpand = HoverExpandCheck.IsChecked == true;
            s.EnableGlobalHotkeys = GlobalHotkeysCheck.IsChecked == true;
            s.HideOverFullscreen = HideFullscreenCheck.IsChecked == true;
            s.HideOverMaximized = HideMaximizedCheck.IsChecked == true;
            s.HideWhenNothingActive = HideIdleCheck.IsChecked == true;
            s.SuppressPeeksOverGames = SuppressGamesCheck.IsChecked == true;
            s.HoverBumpToShow = HoverBumpCheck.IsChecked == true;
            s.AutoRehideAfterReveal = AutoRehideCheck.IsChecked == true;
        });
    }

    private void OnRehideSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || RehideDelayText is null) return;
        var sec = (int)Math.Round(e.NewValue);
        RehideDelayText.Text = $"{sec}s";
        ScheduleSliderSave(s => s.AutoRehideDelaySeconds = sec);
    }

    private void OnClockFocusChanged(object sender, RoutedEventArgs e)
    {
        if (_loading) return;
        _settings.Update(s =>
        {
            s.Use24HourClock = Use24HourCheck.IsChecked == true;
            s.ZenDimScreen = ZenDimCheck.IsChecked == true;
            s.ZenGrayscaleTint = ZenGrayCheck.IsChecked == true;
        });
    }

    private void OnZenSliderChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || ZenOpacityText is null) return;
        ZenOpacityText.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
        ScheduleSliderSave(s => s.ZenDimOpacity = e.NewValue);
    }

    private void OnNoiseVolChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_loading || NoiseVolText is null) return;
        NoiseVolText.Text = $"{(int)Math.Round(e.NewValue * 100)}%";
        ScheduleSliderSave(s => s.AmbientNoiseVolume = e.NewValue);
    }

    private void OnAddCityClick(object sender, RoutedEventArgs e)
    {
        if (AddCityCombo.SelectedItem is not ComboBoxItem ci || ci.Tag is not string tz) return;
        var name = ci.Content?.ToString() ?? "City";
        if (_settings.Current.WorldCities.Any(c => string.Equals(c.DisplayName, name, StringComparison.OrdinalIgnoreCase)))
            return;
        _settings.Current.WorldCities.Add(new WorldCityConfig { DisplayName = name, TimeZoneId = tz, IsLocal = false });
        _settings.Save();
        RebuildCitiesList();
    }

    private async void OnAddIcsFeedClick(object sender, RoutedEventArgs e)
    {
        var url = IcsUrlBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!_settings.Current.CalendarIcsUrls.Contains(url, StringComparer.OrdinalIgnoreCase))
        {
            _settings.Current.CalendarIcsUrls.Add(url);
            _settings.Save();
        }
        IcsUrlBox.Clear();
        RebuildIcsFeedsList();
        await _calendar.SyncFeedsAsync();
        CalendarSyncStatusText.Text = _calendar.LastSyncStatus;
    }

    private async void OnSyncIcsClick(object sender, RoutedEventArgs e)
    {
        CalendarSyncStatusText.Text = "Syncing feeds…";
        await _calendar.SyncFeedsAsync();
        CalendarSyncStatusText.Text = _calendar.LastSyncStatus;
    }

    private void OnUpdateAvailable(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(RefreshUpdateButton);

    private void RefreshUpdateButton()
    {
        if (UpdateService.Available is { } update)
        {
            UpdateAvailableButton.Visibility = Visibility.Visible;
            UpdateAvailableButton.IsEnabled = true;
            UpdateAvailableText.Text = $"Update to {update.Version}";
        }
        else
        {
            UpdateAvailableButton.Visibility = Visibility.Collapsed;
        }
    }

    private async void OnUpdateClick(object sender, RoutedEventArgs e)
    {
        if (UpdateService.Available is null) return;
        UpdateAvailableButton.IsEnabled = false;
        UpdateAvailableText.Text = "Downloading update";
        var ok = await UpdateService.DownloadAndApplyAsync();
        if (!ok)
        {
            RefreshUpdateButton();
            UpdateAvailableText.Text = "Update failed. Try again";
            return;
        }

        if (System.Windows.Application.Current is App app)
            app.RestartForUpdate();
    }

    private void OnSendTestNotificationClick(object sender, RoutedEventArgs e)
    {
        _notifications.PushLocalNotification("Outlook", "Meeting in 10 minutes", "Product sync with design team", peek: true);
        SparseActionStatus.Text = "Test notification sent.";
        SparseActionStatus.Foreground = StatusGreenBrush;
    }

    private async void OnRegisterSparseClick(object sender, RoutedEventArgs e)
    {
        SparseActionStatus.Text = "Connecting Windows notifications.";
        SparseActionStatus.Foreground = StatusMutedBrush;
        try
        {
            var script = Path.Combine(AppContext.BaseDirectory, "sparse", "Register-SparsePackage.ps1");
            if (!File.Exists(script))
            {
                ShowSparseResult(false, "Notification package is missing from this install.");
                return;
            }

            var location = AppContext.BaseDirectory.TrimEnd('\\', '/');
            var (code, detail) = await Task.Run(() => RunPackageScript(script, location));
            if (code == 0)
                ShowSparseResult(true, "Windows notifications connected. Restart Atoll and allow access if asked.");
            else
                ShowSparseResult(false, ShortPackageError(detail));
        }
        catch (Exception ex)
        {
            ShowSparseResult(false, ShortPackageError(ex.Message));
        }
    }

    private static (int Code, string Detail) RunPackageScript(string script, string location)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powershell.exe",
            Arguments = $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" -ExternalLocation \"{location}\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        using var proc = Process.Start(psi);
        if (proc is null) return (-1, "Could not start Windows package registration.");

        var output = new StringBuilder();
        var error = new StringBuilder();
        proc.OutputDataReceived += (_, args) => { if (args.Data is not null) output.AppendLine(args.Data); };
        proc.ErrorDataReceived += (_, args) => { if (args.Data is not null) error.AppendLine(args.Data); };
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        if (!proc.WaitForExit(90000))
            return (-1, "Registration is still running. Turn on Developer Mode, then try again.");
        var detail = error.Length > 0 ? error.ToString() : output.ToString();
        return (proc.ExitCode, detail);
    }

    private void ShowSparseResult(bool ok, string message)
    {
        SparseActionStatus.Text = message;
        SparseActionStatus.Foreground = ok ? StatusGreenBrush : StatusRedBrush;
    }

    private static string ShortPackageError(string detail)
    {
        if (detail.Contains("already installed", StringComparison.OrdinalIgnoreCase) ||
            detail.Contains("0x80073CFB", StringComparison.OrdinalIgnoreCase))
            return "That notification package was already registered. Click Register again.";

        var line = detail.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => !l.StartsWith("At ", StringComparison.Ordinal) &&
                                 !l.StartsWith("+", StringComparison.Ordinal) &&
                                 !l.StartsWith("CategoryInfo", StringComparison.OrdinalIgnoreCase) &&
                                 !l.StartsWith("FullyQualifiedErrorId", StringComparison.OrdinalIgnoreCase));
        if (string.IsNullOrWhiteSpace(line))
            return "Registration failed. Turn on Developer Mode, then try again.";
        return line.Length > 180 ? line[..180] : line;
    }

    private void OnResetDefaultsClick(object sender, RoutedEventArgs e)
    {
        _settings.ResetToDefaults();
        ThemeManager.Apply(_settings.Current.Theme);
        PopulateFields();
        ResetFeedbackText.Text = "Settings restored. Notes, clipboard, and calendar were kept.";
        ResetFeedbackText.Visibility = Visibility.Visible;
    }
}
