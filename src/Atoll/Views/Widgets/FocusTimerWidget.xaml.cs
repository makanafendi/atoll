using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class FocusTimerWidget : UserControl, IWidgetEscapeHandler
{
    private static readonly SolidColorBrush LapLabelBrush = Freeze(Color.FromRgb(158, 158, 170));
    private static readonly SolidColorBrush LapSplitBrush = Freeze(Color.FromRgb(198, 198, 210));
    private static readonly SolidColorBrush TabActiveBg = Freeze(Color.FromArgb(40, 255, 255, 255));
    private static readonly SolidColorBrush TabActiveBorder = Freeze(Color.FromArgb(34, 255, 255, 255));
    private static readonly SolidColorBrush TabIdleFg = Freeze(Color.FromRgb(154, 154, 168));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private readonly FocusTimerService _focus;
    private bool _showingLaps;
    private FocusMode? _displayedMode;
    private bool _displayedLaps;
    private readonly Func<bool> _animationsEnabled;

    public event EventHandler? SettingsRequested;

    public FocusTimerWidget(FocusTimerService focus, Func<bool>? animationsEnabled = null)
    {
        InitializeComponent();
        _focus = focus;
        _animationsEnabled = animationsEnabled ?? NativeMethods.AreWindowsAnimationsEnabled;

        IslandInteractionGuard.Attach(NoisePopup);

        _focus.StateChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });
        _focus.Tick += (_, _) =>
        {
            if (IsVisible && !_showingLaps) RenderReadoutOnly();
        };

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Render();
            else NoisePopup.IsOpen = false;
        };

        Render();
    }

    public bool TryHandleEscape()
    {
        if (NoisePopup.IsOpen)
        {
            NoisePopup.IsOpen = false;
            return true;
        }
        if (_showingLaps)
        {
            _showingLaps = false;
            Render();
            return true;
        }
        return false;
    }

    private void Render()
    {
        var mode = _focus.Mode;
        var running = _focus.IsRunning;

        NoiseBtn.Visibility = mode is FocusMode.Zen or FocusMode.Pomodoro ? Visibility.Visible : Visibility.Collapsed;
        NoiseValueText.Text = _focus.SelectedNoise switch
        {
            AmbientNoiseType.Rain => "Rain",
            AmbientNoiseType.Ocean => "Ocean",
            AmbientNoiseType.Fireplace => "Fireplace",
            AmbientNoiseType.White => "White",
            AmbientNoiseType.Pink => "Pink",
            AmbientNoiseType.Brown => "Brown",
            _ => "Off"
        };

        AutomationProperties.SetName(NoiseBtn, $"Ambient sound, {NoiseValueText.Text}");
        PhaseBadgeText.Visibility = mode == FocusMode.Pomodoro && _focus.IsBreakPhase ? Visibility.Visible : Visibility.Collapsed;

        bool hasLaps = mode == FocusMode.Stopwatch && _focus.Laps.Count > 0;
        LapsToggleBtn.Visibility = hasLaps ? Visibility.Visible : Visibility.Collapsed;
        if (!hasLaps) _showingLaps = false;
        LapsToggleText.Text = _showingLaps ? "Back to time" : $"Laps ({_focus.Laps.Count})";
        AutomationProperties.SetName(LapsToggleBtn, LapsToggleText.Text);
        MainDisplayGrid.Visibility = _showingLaps ? Visibility.Collapsed : Visibility.Visible;
        LapsScroll.Visibility = _showingLaps ? Visibility.Visible : Visibility.Collapsed;
        if (_showingLaps) RebuildLaps();

        if (_displayedMode != mode || _displayedLaps != _showingLaps)
        {
            bool forward = _displayedMode == mode ? _showingLaps : mode > _displayedMode.GetValueOrDefault();
            Motion.RevealPage(TimerPage, PageShift, forward, _displayedMode.HasValue && IsVisible && _animationsEnabled());
            StyleTab(TabPomodoro, mode == FocusMode.Pomodoro);
            StyleTab(TabZen, mode == FocusMode.Zen);
            StyleTab(TabTimer, mode == FocusMode.Timer);
            StyleTab(TabStopwatch, mode == FocusMode.Stopwatch);
            _displayedMode = mode;
            _displayedLaps = _showingLaps;
        }

        RunLabel.Text = running ? "Pause" : _focus.Elapsed > TimeSpan.Zero ? "Resume" : "Start";
        RunGlyph.Glyph = running ? "\uE769" : "\uE768";
        AutomationProperties.SetName(StartStopBtn, $"{RunLabel.Text} {mode}");
        FocusProgressFill.Background = _focus.IsBreakPhase ? Brushes.LightSkyBlue : (Brush)FindResource("AccentGreenBrush");

        if (mode == FocusMode.Stopwatch)
        {
            LeftActionBtn.Visibility = running || _focus.Elapsed > TimeSpan.Zero ? Visibility.Visible : Visibility.Hidden;
            LeftActionBtn.Content = running ? "Lap" : "Reset";
            LeftActionBtn.ToolTip = running ? "Record lap" : "Reset stopwatch";
            LeftActionBtn.FontSize = 12.5;
            RightActionBtn.Visibility = Visibility.Hidden;
        }
        else if (running || _focus.Elapsed > TimeSpan.Zero)
        {
            LeftActionBtn.Visibility = Visibility.Visible;
            LeftActionBtn.Content = "Reset";
            LeftActionBtn.ToolTip = "Reset timer";
            LeftActionBtn.FontSize = 12.5;
            RightActionBtn.Visibility = Visibility.Hidden;
        }
        else
        {
            LeftActionBtn.Visibility = Visibility.Visible;
            LeftActionBtn.Content = "\u2212";
            LeftActionBtn.FontSize = 20;
            RightActionBtn.Visibility = Visibility.Visible;
            var step = mode == FocusMode.Timer ? "1 minute" : "5 minutes";
            var fineStep = mode == FocusMode.Timer ? "10 seconds" : "1 minute";
            LeftActionBtn.ToolTip = $"Subtract {step} (Shift for {fineStep})";
            RightActionBtn.ToolTip = $"Add {step} (Shift for {fineStep})";
        }

        AutomationProperties.SetName(LeftActionBtn, (string)LeftActionBtn.ToolTip);
        AutomationProperties.SetName(RightActionBtn, RightActionBtn.ToolTip as string ?? "Increase duration");
        RenderReadoutOnly();
    }

    private void RenderReadoutOnly()
    {
        var mode = _focus.Mode;
        bool showProgress = mode != FocusMode.Stopwatch && (_focus.IsRunning || _focus.Elapsed > TimeSpan.Zero);
        FocusProgressTrack.Visibility = showProgress ? Visibility.Visible : Visibility.Hidden;
        ProgressScale.ScaleX = showProgress ? _focus.Progress : 0;

        if (mode == FocusMode.Stopwatch)
        {
            BigNumberText.FontSize = 44;
            BigNumberText.Text = StopwatchLap.FormatHundredths(_focus.Elapsed);
            UnitSuffixText.Visibility = Visibility.Collapsed;
            return;
        }

        if (showProgress || mode == FocusMode.Timer)
        {
            var duration = showProgress ? _focus.Remaining : _focus.ConfiguredDuration;
            BigNumberText.FontSize = duration.TotalHours >= 1 ? 40 : 46;
            BigNumberText.Text = FocusTimerService.FormatCountdown(duration);
            UnitSuffixText.Visibility = Visibility.Collapsed;
        }
        else
        {
            var totalMin = (int)Math.Round(_focus.ConfiguredDuration.TotalMinutes);
            if (totalMin >= 60)
            {
                var h = totalMin / 60;
                var m = totalMin % 60;
                BigNumberText.FontSize = 44;
                BigNumberText.Text = m == 0 ? $"{h}" : $"{h}:{m:D2}";
                UnitSuffixText.Text = m == 0 ? "hr" : "h";
                UnitSuffixText.Visibility = Visibility.Visible;
            }
            else
            {
                BigNumberText.FontSize = 50;
                BigNumberText.Text = $"{totalMin}";
                UnitSuffixText.Text = "min";
                UnitSuffixText.Visibility = Visibility.Visible;
            }
        }
    }

    private void RebuildLaps()
    {
        LapsListPanel.Children.Clear();
        foreach (var lap in _focus.Laps)
        {
            var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            row.Children.Add(new TextBlock
            {
                Text = $"Lap {lap.Index}",
                Foreground = LapLabelBrush,
                FontSize = 12
            });

            var split = new TextBlock
            {
                Text = "+" + lap.FormattedSplit,
                Foreground = LapSplitBrush,
                FontSize = 12,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Typography.SetNumeralAlignment(split, FontNumeralAlignment.Tabular);
            Grid.SetColumn(split, 1);
            row.Children.Add(split);

            var total = new TextBlock
            {
                Text = lap.FormattedTotal,
                Foreground = Brushes.White,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold
            };
            Typography.SetNumeralAlignment(total, FontNumeralAlignment.Tabular);
            Grid.SetColumn(total, 2);
            row.Children.Add(total);

            LapsListPanel.Children.Add(row);
        }
    }

    private static void StyleTab(Button btn, bool active)
    {
        AutomationProperties.SetItemStatus(btn, active ? "Selected" : "");
        btn.Background = active ? TabActiveBg : Brushes.Transparent;
        btn.BorderBrush = active ? TabActiveBorder : Brushes.Transparent;
        btn.Foreground = active ? Brushes.White : TabIdleFg;
        btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void OnModeTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string tag && Enum.TryParse<FocusMode>(tag, out var mode))
        {
            _showingLaps = false;
            if (_focus.Mode == mode) Render();
            else _focus.SelectMode(mode);
        }
    }

    private void OnStartStopClick(object sender, RoutedEventArgs e) => _focus.ToggleStartPause();

    private void OnLeftActionClick(object sender, RoutedEventArgs e)
    {
        if (_focus.Mode == FocusMode.Stopwatch)
        {
            if (_focus.IsRunning) _focus.RecordLap();
            else _focus.StopAndReset();
            return;
        }

        if (_focus.IsRunning || _focus.Elapsed > TimeSpan.Zero)
        {
            _focus.StopAndReset();
            return;
        }

        var step = GetAdjustStep();
        _focus.AdjustDuration(-step);
    }

    private void OnRightActionClick(object sender, RoutedEventArgs e)
    {
        if (_focus.IsRunning || _focus.Mode == FocusMode.Stopwatch) return;
        _focus.AdjustDuration(GetAdjustStep());
    }

    private TimeSpan GetAdjustStep()
    {
        bool shift = Keyboard.Modifiers.HasFlag(ModifierKeys.Shift);
        if (_focus.Mode == FocusMode.Timer)
            return shift ? TimeSpan.FromSeconds(10) : TimeSpan.FromMinutes(1);
        return shift ? TimeSpan.FromMinutes(1) : TimeSpan.FromMinutes(5);
    }

    private void OnNoiseClick(object sender, RoutedEventArgs e) => NoisePopup.IsOpen = true;

    private void OnSelectNoise(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string tag && Enum.TryParse<AmbientNoiseType>(tag, out var noise))
        {
            _focus.SetNoise(noise);
            NoisePopup.IsOpen = false;
        }
    }

    private void OnLapsToggleClick(object sender, RoutedEventArgs e)
    {
        _showingLaps = !_showingLaps;
        Render();
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
        => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
