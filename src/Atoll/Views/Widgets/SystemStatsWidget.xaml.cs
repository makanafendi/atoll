using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class SystemStatsWidget : UserControl
{
    private static readonly Color CpuColor = Color.FromRgb(90, 200, 250);
    private static readonly Color RamColor = Color.FromRgb(48, 209, 88);
    private static readonly SolidColorBrush CpuLineBrush = Freeze(CpuColor);
    private static readonly SolidColorBrush RamLineBrush = Freeze(RamColor);
    private static readonly LinearGradientBrush CpuFillBrush = FreezeGradient(CpuColor);
    private static readonly LinearGradientBrush RamFillBrush = FreezeGradient(RamColor);
    private static readonly SolidColorBrush BatteryPluggedBrush = Freeze(Color.FromRgb(48, 209, 88));
    private static readonly SolidColorBrush BatteryLowBrush = Freeze(Color.FromRgb(255, 159, 10));
    private static readonly SolidColorBrush BatteryNormalBrush = Freeze(Color.FromRgb(215, 215, 224));
    private static readonly SolidColorBrush BatteryAcBrush = Freeze(Color.FromRgb(158, 158, 170));
    private static readonly SolidColorBrush CaffeineActiveBg = Freeze(Color.FromArgb(62, 255, 159, 10));
    private static readonly SolidColorBrush CaffeineActiveBorder = Freeze(Color.FromArgb(115, 255, 159, 10));
    private static readonly SolidColorBrush CaffeineActiveFg = Freeze(Color.FromRgb(255, 202, 102));
    private static readonly SolidColorBrush CaffeineIdleFg = Freeze(Color.FromRgb(216, 216, 228));
    private static readonly SolidColorBrush FallbackCardBg = Freeze(Color.FromRgb(24, 24, 28));
    private static readonly SolidColorBrush FallbackCardBorder = Freeze(Color.FromArgb(26, 255, 255, 255));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    private static LinearGradientBrush FreezeGradient(Color c)
    {
        var g = new LinearGradientBrush(Color.FromArgb(72, c.R, c.G, c.B), Color.FromArgb(4, c.R, c.G, c.B), 90);
        g.Freeze();
        return g;
    }

    private readonly SystemStatsService _stats;
    private readonly DispatcherTimer _timer;

    public SystemStatsWidget(SystemStatsService stats)
    {
        InitializeComponent();
        _stats = stats;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Refresh();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                Refresh();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        };
    }

    public void Refresh()
    {
        var snap = _stats.Sample();
        CpuPercentText.Text = $"{(int)Math.Round(snap.CpuPercent)}%";
        RamValueText.Text = $"{snap.RamUsedGb:0.0} / {snap.RamTotalGb:0} GB";

        if (snap.HasBattery)
        {
            BatteryGlyph.Glyph = snap.IsPluggedIn ? "\uE83E" : "\uE83F";
            BatteryGlyph.Foreground = snap.IsPluggedIn
                ? BatteryPluggedBrush
                : (snap.BatteryPercent <= 20 ? BatteryLowBrush : BatteryNormalBrush);
            var timeStr = !snap.IsPluggedIn && snap.BatteryMinutesRemaining > 0
                ? $" · {snap.BatteryMinutesRemaining / 60}h {snap.BatteryMinutesRemaining % 60}m"
                : (snap.IsPluggedIn ? " · Charging" : "");
            BatteryStatusText.Text = $"{snap.BatteryPercent}%{timeStr}";
        }
        else
        {
            BatteryGlyph.Glyph = "\uE945";
            BatteryGlyph.Foreground = BatteryAcBrush;
            BatteryStatusText.Text = "AC Power";
        }

        if (snap.IsCaffeineActive)
        {
            CaffeineBtn.Background = CaffeineActiveBg;
            CaffeineBtn.BorderBrush = CaffeineActiveBorder;
            CaffeineBtn.Foreground = CaffeineActiveFg;
            CaffeineLabel.Text = "Awake ON";
        }
        else
        {
            CaffeineBtn.Background = TryFindResource("CardSurfaceBrush") as Brush ?? FallbackCardBg;
            CaffeineBtn.BorderBrush = TryFindResource("CardBorderBrush") as Brush ?? FallbackCardBorder;
            CaffeineBtn.Foreground = CaffeineIdleFg;
            CaffeineLabel.Text = "Awake";
        }

        ThemeToggleLabel.Text = snap.IsWindowsDarkMode ? "Dark" : "Light";

        DrawSparkline(CpuSparkCanvas, _stats.CpuHistory, CpuLineBrush, CpuFillBrush);
        DrawSparkline(RamSparkCanvas, _stats.RamHistory, RamLineBrush, RamFillBrush);
    }

    private void OnSparkCanvasSizeChanged(object sender, SizeChangedEventArgs e)
    {
        DrawSparkline(CpuSparkCanvas, _stats.CpuHistory, CpuLineBrush, CpuFillBrush);
        DrawSparkline(RamSparkCanvas, _stats.RamHistory, RamLineBrush, RamFillBrush);
    }

    private static void DrawSparkline(Canvas canvas, IReadOnlyCollection<double> samples, Brush stroke, Brush fill)
    {
        canvas.Children.Clear();
        double w = canvas.ActualWidth > 10 ? canvas.ActualWidth : 158;
        double h = canvas.ActualHeight > 10 ? canvas.ActualHeight : 36;
        if (samples.Count == 0) return;

        var vals = samples.ToArray();
        int count = vals.Length;
        double step = count > 1 ? w / (count - 1) : w;

        var linePts = new PointCollection(count);
        var areaPts = new PointCollection(count + 2) { new Point(0, h) };

        for (int i = 0; i < count; i++)
        {
            double x = count == 1 ? w : i * step;
            double y = h - Math.Clamp(vals[i], 2, 100) / 100.0 * (h - 4) - 2;
            linePts.Add(new Point(x, y));
            areaPts.Add(new Point(x, y));
        }
        areaPts.Add(new Point(count == 1 ? w : (count - 1) * step, h));

        canvas.Children.Add(new Polygon
        {
            Points = areaPts,
            Fill = fill
        });

        canvas.Children.Add(new Polyline
        {
            Points = linePts,
            Stroke = stroke,
            StrokeThickness = 1.7,
            StrokeLineJoin = PenLineJoin.Round
        });
    }

    private void OnCaffeineClick(object sender, RoutedEventArgs e)
    {
        _stats.ToggleCaffeine();
        Refresh();
    }

    private void OnThemeToggleClick(object sender, RoutedEventArgs e)
    {
        SystemStatsService.ToggleWindowsDarkMode();
        Refresh();
    }

    private void OnSnipClick(object sender, RoutedEventArgs e) => SystemStatsService.LaunchSnippingTool();
    private void OnBluetoothClick(object sender, RoutedEventArgs e) => SystemStatsService.OpenBluetoothSettings();
    private void OnLockClick(object sender, RoutedEventArgs e) => SystemStatsService.LockPc();
}
