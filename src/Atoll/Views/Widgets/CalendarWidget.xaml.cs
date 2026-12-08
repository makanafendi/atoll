using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class CalendarWidget : UserControl, IWidgetEscapeHandler, IWidgetEntrance
{
    private static readonly SolidColorBrush FallbackCardBg = Freeze(Color.FromRgb(24, 24, 28));
    private static readonly SolidColorBrush FallbackCardBorder = Freeze(Color.FromArgb(26, 255, 255, 255));
    private static readonly SolidColorBrush TitleSubtleBrush = Freeze(Color.FromRgb(228, 228, 236));
    private static readonly SolidColorBrush SubtitleBrush = Freeze(Color.FromRgb(154, 154, 166));
    private static readonly SolidColorBrush HappeningNowBrush = Freeze(Color.FromRgb(48, 209, 88));
    private static readonly SolidColorBrush CountdownBrush = Freeze(Color.FromRgb(172, 172, 184));
    private static readonly SolidColorBrush RowHoverBg = Freeze(Color.FromArgb(16, 255, 255, 255));
    private static readonly SolidColorBrush OffsetSelBg = Freeze(Color.FromRgb(242, 242, 247));
    private static readonly SolidColorBrush OffsetIdleBg = Freeze(Color.FromArgb(24, 255, 255, 255));
    private static readonly SolidColorBrush OffsetSelFg = Freeze(Color.FromRgb(10, 10, 12));
    private static readonly SolidColorBrush OffsetIdleFg = Freeze(Color.FromRgb(204, 204, 214));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private readonly CalendarService _calendar;
    private int _selectedOffsetMinutes = 30;

    public event EventHandler? SettingsRequested;

    public CalendarWidget(CalendarService calendar)
    {
        InitializeComponent();
        _calendar = calendar;
        _calendar.EventsChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Render();
        };

        UpdateOffsetButtons();
        Render();
    }

    public bool TryHandleEscape()
    {
        if (QuickAddView.Visibility == Visibility.Visible)
        {
            QuickAddView.Visibility = Visibility.Collapsed;
            AgendaView.Visibility = Visibility.Visible;
            return true;
        }
        return false;
    }

    public void PlayEntrance() =>
        Atoll.Controls.Motion.StaggerIn(EventsStack.Children.Cast<UIElement>().ToList(), stepMs: 24);

    private void Render()
    {
        TodaySubtitleText.Text = DateTime.Now.ToString("ddd, MMM d");
        var events = _calendar.GetUpcomingEvents(7);
        EventsStack.Children.Clear();

        if (events.Count == 0)
        {
            EmptyCalendarPanel.Visibility = Visibility.Visible;
            return;
        }

        EmptyCalendarPanel.Visibility = Visibility.Collapsed;
        var cardBg = TryFindResource("CardSurfaceBrush") as Brush ?? FallbackCardBg;
        var cardBorder = TryFindResource("CardBorderBrush") as Brush ?? FallbackCardBorder;

        for (int i = 0; i < Math.Min(events.Count, 6); i++)
        {
            var ev = events[i];
            bool isHero = i == 0;

            var card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = isHero ? cardBg : Brushes.Transparent,
                BorderBrush = isHero ? cardBorder : Brushes.Transparent,
                BorderThickness = new Thickness(isHero ? 1 : 0),
                Padding = new Thickness(10, isHero ? 8 : 5, 10, isHero ? 8 : 5),
                Margin = new Thickness(0, 0, 0, isHero ? 6 : 2)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(8) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var barBrush = ev.IsHappeningNow ? HappeningNowBrush : Freeze(ParseColor(ev.AccentHex));
            grid.Children.Add(new Border
            {
                Width = 3,
                CornerRadius = new CornerRadius(1.5),
                Background = barBrush,
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 2, 0, 2)
            });

            var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) };
            info.Children.Add(new TextBlock
            {
                Text = ev.Title,
                Foreground = isHero ? Brushes.White : TitleSubtleBrush,
                FontSize = isHero ? 13 : 12,
                FontWeight = isHero ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.WordEllipsis
            });
            info.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(ev.Location) ? ev.TimeRangeText : $"{ev.TimeRangeText} · {ev.Location}",
                Foreground = SubtitleBrush,
                FontSize = 10.5,
                TextTrimming = TextTrimming.WordEllipsis
            });
            Grid.SetColumn(info, 1);
            grid.Children.Add(info);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            right.Children.Add(new TextBlock
            {
                Text = ev.CountdownLabel,
                Foreground = ev.IsHappeningNow ? HappeningNowBrush : CountdownBrush,
                FontSize = 11,
                FontWeight = isHero ? FontWeights.SemiBold : FontWeights.Normal,
                VerticalAlignment = VerticalAlignment.Center
            });

            if (!string.IsNullOrWhiteSpace(ev.MeetingUrl))
            {
                var joinBtn = new Button
                {
                    Style = TryFindResource("IslandPrimaryButton") as Style,
                    Content = "Join",
                    Padding = new Thickness(9, 2.5, 9, 2.5),
                    FontSize = 10.5,
                    Margin = new Thickness(7, 0, 0, 0)
                };
                joinBtn.Click += (_, _) =>
                {
                    try { Process.Start(new ProcessStartInfo(ev.MeetingUrl) { UseShellExecute = true }); } catch { }
                };
                right.Children.Add(joinBtn);
            }
            else if (ev.IsLocal)
            {
                var delBtn = new Button
                {
                    Style = TryFindResource("IslandIconButton") as Style,
                    Content = "\uE711",
                    FontSize = 9.5,
                    Margin = new Thickness(4, 0, 0, 0),
                    ToolTip = "Remove event"
                };
                delBtn.Click += (_, _) => _calendar.DeleteLocalEvent(ev);
                right.Children.Add(delBtn);
            }

            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            card.Child = grid;
            if (!isHero)
            {
                card.MouseEnter += (_, _) => card.Background = RowHoverBg;
                card.MouseLeave += (_, _) => card.Background = Brushes.Transparent;
            }
            EventsStack.Children.Add(card);
        }
    }

    private void UpdateOffsetButtons()
    {
        foreach (var btn in new[] { Offset15Btn, Offset30Btn, Offset60Btn, Offset120Btn })
        {
            bool sel = btn.Tag?.ToString() == _selectedOffsetMinutes.ToString();
            btn.Background = sel ? OffsetSelBg : OffsetIdleBg;
            btn.Foreground = sel ? OffsetSelFg : OffsetIdleFg;
            btn.FontWeight = sel ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    private void OnToggleAddClick(object sender, RoutedEventArgs e)
    {
        bool opening = QuickAddView.Visibility != Visibility.Visible;
        QuickAddView.Visibility = opening ? Visibility.Visible : Visibility.Collapsed;
        AgendaView.Visibility = opening ? Visibility.Collapsed : Visibility.Visible;
        if (opening)
        {
            EventTitleBox.Clear();
            EventTitleBox.Focus();
        }
    }

    private void OnCancelAddClick(object sender, RoutedEventArgs e)
    {
        QuickAddView.Visibility = Visibility.Collapsed;
        AgendaView.Visibility = Visibility.Visible;
    }

    private void OnSelectOffset(object sender, RoutedEventArgs e)
    {
        if (sender is Button b && int.TryParse(b.Tag?.ToString(), out var mins))
        {
            _selectedOffsetMinutes = mins;
            UpdateOffsetButtons();
        }
    }

    private void OnSaveEventClick(object sender, RoutedEventArgs e)
    {
        var title = EventTitleBox.Text?.Trim();
        if (string.IsNullOrWhiteSpace(title)) title = "Quick meeting";
        _calendar.AddQuickEvent(title, DateTimeOffset.Now.AddMinutes(_selectedOffsetMinutes), 30);
        QuickAddView.Visibility = Visibility.Collapsed;
        AgendaView.Visibility = Visibility.Visible;
        Render();
    }

    private void OnSyncClick(object sender, RoutedEventArgs e) => _ = _calendar.SyncFeedsAsync();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private static Color ParseColor(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); }
        catch { return Color.FromRgb(10, 132, 255); }
    }
}
