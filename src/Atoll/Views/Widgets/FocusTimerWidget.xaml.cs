using System.Windows;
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
    private readonly FocusTimerService _focus;
    private bool _showingLaps;

    public event EventHandler? SettingsRequested;

    public FocusTimerWidget(FocusTimerService focus)
    {
        InitializeComponent();
        _focus = focus;

        IslandInteractionGuard.Attach(NoisePopup);

        _focus.StateChanged += (_, _) => Dispatcher.BeginInvoke(Render);
        _focus.Tick += (_, _) => Dispatcher.BeginInvoke(RenderReadoutOnly);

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

        PhaseBadgePill.Visibility = mode == FocusMode.Pomodoro && _focus.IsBreakPhase ? Visibility.Visible : Visibility.Collapsed;

        bool hasLaps = mode == FocusMode.Stopwatch && _focus.Laps.Count > 0;
        LapsToggleBtn.Visibility = hasLaps ? Visibility.Visible : Visibility.Collapsed;
        LapsToggleText.Text = _showingLaps ? "Back" : $"Laps ({_focus.Laps.Count})";

        if (!hasLaps) _showingLaps = false;
        MainDisplayGrid.Visibility = _showingLaps ? Visibility.Collapsed : Visibility.Visible;
        LapsScroll.Visibility = _showingLaps ? Visibility.Visible : Visibility.Collapsed;

        if (_showingLaps) RebuildLaps();

        StyleTab(TabPomodoro, mode == FocusMode.Pomodoro);
        StyleTab(TabZen, mode == FocusMode.Zen);
        StyleTab(TabTimer, mode == FocusMode.Timer);
        StyleTab(TabStopwatch, mode == FocusMode.Stopwatch);

        FocusPlayPath.Visibility = running ? Visibility.Collapsed : Visibility.Visible;
        FocusPausePath.Visibility = running ? Visibility.Visible : Visibility.Collapsed;

        if (mode == FocusMode.Stopwatch)
        {
            LeftActionBtn.Visibility = running || _focus.Elapsed > TimeSpan.Zero ? Visibility.Visible : Visibility.Hidden;
            LeftActionBtn.Content = running ? "Lap" : "Reset";
            LeftActionBtn.FontFamily = TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI");
            LeftActionBtn.FontSize = 12.5;
            RightActionBtn.Visibility = Visibility.Hidden;
        }
        else if (running || _focus.Elapsed > TimeSpan.Zero)
        {
            LeftActionBtn.Visibility = Visibility.Visible;
            LeftActionBtn.Content = SymbolIcon.Create("\uE72C", 16, new SolidColorBrush(Color.FromRgb(210, 210, 218)));
            LeftActionBtn.FontFamily = TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI");
            LeftActionBtn.FontSize = 14;
            RightActionBtn.Visibility = Visibility.Hidden;
        }
        else
        {
            LeftActionBtn.Visibility = Visibility.Visible;
            LeftActionBtn.Content = "\u2212";
            LeftActionBtn.FontFamily = TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI");
            LeftActionBtn.FontSize = 20;
            RightActionBtn.Visibility = Visibility.Visible;
            RightActionBtn.Content = "+";
            RightActionBtn.FontSize = 20;
        }

        RenderReadoutOnly();
    }

    private void RenderReadoutOnly()
    {
        var mode = _focus.Mode;
        bool showProgress = mode != FocusMode.Stopwatch && (_focus.IsRunning || _focus.Elapsed > TimeSpan.Zero);
        FocusProgressTrack.Visibility = showProgress ? Visibility.Visible : Visibility.Collapsed;
        if (showProgress)
        {
            FocusProgressFill.Width = 168.0 * _focus.Progress;
            FocusProgressFill.Background = new SolidColorBrush(_focus.IsBreakPhase
                ? Color.FromRgb(90, 200, 250)
                : Color.FromRgb(48, 209, 88));
        }

        if (mode == FocusMode.Stopwatch)
        {
            BigNumberText.FontSize = 44;
            BigNumberText.Text = StopwatchLap.FormatHundredths(_focus.Elapsed);
            UnitSuffixText.Visibility = Visibility.Collapsed;
            return;
        }

        if (_focus.IsRunning || _focus.Elapsed > TimeSpan.Zero)
        {
            var rem = _focus.Remaining;
            BigNumberText.FontSize = rem.TotalHours >= 1 ? 40 : 46;
            BigNumberText.Text = rem.TotalHours >= 1
                ? $"{(int)rem.TotalHours}:{rem.Minutes:D2}:{rem.Seconds:D2}"
                : $"{(int)rem.TotalMinutes:D2}:{rem.Seconds:D2}";
            UnitSuffixText.Visibility = Visibility.Collapsed;
        }
        else if (mode == FocusMode.Timer)
        {
            var cfg = _focus.ConfiguredDuration;
            BigNumberText.FontSize = cfg.TotalHours >= 1 ? 42 : 48;
            BigNumberText.Text = cfg.TotalHours >= 1
                ? $"{(int)cfg.TotalHours}:{cfg.Minutes:D2}:{cfg.Seconds:D2}"
                : $"{(int)cfg.TotalMinutes:D2}:{cfg.Seconds:D2}";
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
                Foreground = new SolidColorBrush(Color.FromRgb(158, 158, 170)),
                FontSize = 12
            });

            var split = new TextBlock
            {
                Text = "+" + lap.FormattedSplit,
                Foreground = new SolidColorBrush(Color.FromRgb(198, 198, 210)),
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
        btn.Background = active ? new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)) : Brushes.Transparent;
        btn.BorderBrush = active ? new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)) : Brushes.Transparent;
        btn.Foreground = new SolidColorBrush(active ? Colors.White : Color.FromRgb(154, 154, 168));
        btn.FontWeight = active ? FontWeights.SemiBold : FontWeights.Normal;
    }

    private void OnModeTabClick(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && b.Tag is string tag && Enum.TryParse<FocusMode>(tag, out var mode))
        {
            _showingLaps = false;
            _focus.SelectMode(mode);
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
