using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class ClockWidget : UserControl
{
    private static readonly SolidColorBrush SelectedRowBg = Freeze(Color.FromArgb(24, 255, 255, 255));
    private static readonly SolidColorBrush HoverRowBg = Freeze(Color.FromArgb(14, 255, 255, 255));
    private static readonly SolidColorBrush SelectedDotBrush = Freeze(Color.FromRgb(235, 235, 242));
    private static readonly SolidColorBrush SelectedLabelBrush = Freeze(Color.FromRgb(245, 245, 247));
    private static readonly SolidColorBrush IdleLabelBrush = Freeze(Color.FromRgb(152, 152, 166));
    private static readonly SolidColorBrush HoverLabelBrush = Freeze(Color.FromRgb(225, 225, 234));
    private static readonly SolidColorBrush SelectedTimeBrush = Freeze(Color.FromRgb(186, 186, 198));
    private static readonly SolidColorBrush IdleTimeBrush = Freeze(Color.FromRgb(126, 126, 140));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private readonly SettingsService _settings;
    private readonly DispatcherTimer _timer;
    private readonly List<(WorldCityConfig City, TextBlock TimeLabel)> _miniCityTimes = [];
    private int _selectedCityIndex;

    public event EventHandler? SettingsRequested;

    public ClockWidget(SettingsService settings)
    {
        InitializeComponent();
        _settings = settings;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => UpdateClockDisplay();

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible)
            {
                RebuildCities();
                UpdateClockDisplay();
                _timer.Start();
            }
            else
            {
                _timer.Stop();
            }
        };

        _settings.SettingsChanged += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (!IsVisible) return;
            RebuildCities();
            UpdateClockDisplay();
        });

        RebuildCities();
        UpdateClockDisplay();
    }

    public void Refresh()
    {
        RebuildCities();
        UpdateClockDisplay();
    }

    private void RebuildCities()
    {
        CitiesPanel.Children.Clear();
        _miniCityTimes.Clear();

        var cities = _settings.Current.WorldCities;
        if (cities.Count == 0) return;
        if (_selectedCityIndex >= cities.Count) _selectedCityIndex = 0;

        bool multiCity = cities.Count > 1;
        RightCityColumn.Width = multiCity ? new GridLength(168) : new GridLength(0);
        CitiesColumnBorder.Visibility = multiCity ? Visibility.Visible : Visibility.Collapsed;
        SingleCityActions.Visibility = multiCity ? Visibility.Collapsed : Visibility.Visible;

        var align = multiCity ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        PrimaryClockStack.HorizontalAlignment = align;
        DateText.HorizontalAlignment = align;
        TimeRowPanel.HorizontalAlignment = align;
        ZoneSubtitleText.HorizontalAlignment = align;
        PrimaryClockStack.Margin = multiCity ? new Thickness(0) : new Thickness(0, 0, 0, 10);

        if (!multiCity) return;

        for (int i = 0; i < Math.Min(cities.Count, 5); i++)
        {
            var idx = i;
            var city = cities[i];
            var isSelected = idx == _selectedCityIndex;

            var rowBorder = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = isSelected ? SelectedRowBg : Brushes.Transparent,
                Padding = new Thickness(6, 4, 6, 4),
                Margin = new Thickness(0, 1.5, 0, 1.5),
                Cursor = Cursors.Hand
            };

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            if (isSelected)
            {
                var dot = new Ellipse
                {
                    Width = 4.5,
                    Height = 4.5,
                    Fill = SelectedDotBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                row.Children.Add(dot);
            }

            var label = new TextBlock
            {
                Text = city.DisplayName,
                Foreground = isSelected ? SelectedLabelBrush : IdleLabelBrush,
                FontWeight = isSelected ? FontWeights.SemiBold : FontWeights.Normal,
                FontSize = 12,
                TextTrimming = TextTrimming.WordEllipsis,
                TextWrapping = TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = city.DisplayName
            };
            Grid.SetColumn(label, 1);
            row.Children.Add(label);

            var miniTime = new TextBlock
            {
                Text = "",
                Foreground = isSelected ? SelectedTimeBrush : IdleTimeBrush,
                FontSize = 10.5,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 0, 0, 0)
            };
            Typography.SetNumeralAlignment(miniTime, FontNumeralAlignment.Tabular);
            Grid.SetColumn(miniTime, 2);
            row.Children.Add(miniTime);
            _miniCityTimes.Add((city, miniTime));

            rowBorder.Child = row;
            rowBorder.MouseEnter += (_, _) =>
            {
                if (!isSelected)
                {
                    rowBorder.Background = HoverRowBg;
                    label.Foreground = HoverLabelBrush;
                }
            };
            rowBorder.MouseLeave += (_, _) =>
            {
                if (!isSelected)
                {
                    rowBorder.Background = Brushes.Transparent;
                    label.Foreground = IdleLabelBrush;
                }
            };
            rowBorder.MouseLeftButtonUp += (_, e) =>
            {
                _selectedCityIndex = idx;
                RebuildCities();
                UpdateClockDisplay();
                e.Handled = true;
            };

            CitiesPanel.Children.Add(rowBorder);
        }
    }

    private void UpdateClockDisplay()
    {
        var cities = _settings.Current.WorldCities;
        var city = cities.Count > 0 ? cities[Math.Clamp(_selectedCityIndex, 0, cities.Count - 1)] : new WorldCityConfig();
        var tz = ResolveTimeZone(city);
        var now = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, tz);
        var use24 = _settings.Current.Use24HourClock;

        DateText.Text = now.ToString("dddd, MMMM d");
        TimeDisplay.AnimateChanges = _settings.Current.RespectWindowsAnimations && NativeMethods.AreWindowsAnimationsEnabled();
        TimeDisplay.Text = use24 ? now.ToString("HH:mm") : now.ToString("h:mm");
        MeridiemText.Text = use24 ? "" : now.ToString("tt").ToUpperInvariant();
        MeridiemText.Visibility = use24 ? Visibility.Collapsed : Visibility.Visible;

        var offset = tz.GetUtcOffset(now);
        var sign = offset >= TimeSpan.Zero ? "+" : "-";
        var abs = offset.Duration();
        var utcLabel = abs.Minutes == 0
            ? $"UTC{sign}{abs.Hours}"
            : $"UTC{sign}{abs.Hours}:{abs.Minutes:D2}";
        ZoneSubtitleText.Text = $"{city.DisplayName}, {utcLabel}";

        foreach (var (c, miniLabel) in _miniCityTimes)
        {
            var cNow = TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, ResolveTimeZone(c));
            miniLabel.Text = use24 ? cNow.ToString("HH:mm") : cNow.ToString("h:mm");
        }
    }

    private static TimeZoneInfo ResolveTimeZone(WorldCityConfig city)
    {
        try
        {
            return city.IsLocal ? TimeZoneInfo.Local : TimeZoneInfo.FindSystemTimeZoneById(city.TimeZoneId);
        }
        catch
        {
            return TimeZoneInfo.Local;
        }
    }

    private void OnSettingsClick(object sender, RoutedEventArgs e)
        => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
