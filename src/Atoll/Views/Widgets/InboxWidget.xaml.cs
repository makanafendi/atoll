using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class InboxWidget : UserControl, IWidgetEntrance
{
    private static readonly SolidColorBrush PillIdleBg = Freeze(Color.FromRgb(25, 25, 30));
    private static readonly SolidColorBrush PillActiveFg = Freeze(Color.FromRgb(12, 12, 14));
    private static readonly SolidColorBrush BadgeBg = Freeze(Color.FromArgb(42, 255, 255, 255));
    private static readonly SolidColorBrush TitleBrush = Freeze(Color.FromRgb(245, 245, 247));
    private static readonly SolidColorBrush BodyBrush = Freeze(Color.FromRgb(166, 166, 178));
    private static readonly SolidColorBrush TimeBrush = Freeze(Color.FromRgb(146, 146, 158));
    private static readonly SolidColorBrush DismissBg = Freeze(Color.FromRgb(34, 34, 40));
    private static readonly SolidColorBrush DismissBorder = Freeze(Color.FromArgb(32, 255, 255, 255));
    private static readonly SolidColorBrush RowHoverBg = Freeze(Color.FromArgb(22, 255, 255, 255));
    private static readonly SolidColorBrush FallbackBorder = Freeze(Color.FromArgb(26, 255, 255, 255));
    private static readonly SolidColorBrush FallbackAccent = Freeze(Color.FromRgb(90, 200, 250));

    private static SolidColorBrush Freeze(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

    private readonly NotificationService _notifications;
    private string? _selectedAppKey;

    public event EventHandler? SettingsRequested;

    public InboxWidget(NotificationService notifications)
    {
        InitializeComponent();
        _notifications = notifications;
        _notifications.InboxChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Render();
        };

        Render();
    }

    public void PlayEntrance() =>
        Atoll.Controls.Motion.StaggerIn(NotificationsPanel.Children.Cast<UIElement>().ToList(), stepMs: 22);

    private void Render()
    {
        var all = _notifications.Notifications;
        var iconFont = TryFindResource("IconFont") as FontFamily ?? new FontFamily("Segoe Fluent Icons");

        AppFilterPanel.Children.Clear();
        AppFilterPanel.Children.Add(BuildFilterPill(null, "All", "\uEA8F", null, "#FFFFFF", iconFont));

        var groups = all.GroupBy(n => n.AppKey).Take(7).ToList();
        if (_selectedAppKey is not null && groups.All(g => g.Key != _selectedAppKey))
            _selectedAppKey = null;

        foreach (var grp in groups)
        {
            var first = grp.First();
            AppFilterPanel.Children.Add(BuildFilterPill(
                grp.Key,
                first.AppName,
                first.AppGlyph,
                first.AppIcon,
                first.AccentHex,
                iconFont));
        }

        var filtered = string.IsNullOrEmpty(_selectedAppKey)
            ? all
            : all.Where(n => n.AppKey == _selectedAppKey).ToList();

        NotificationsPanel.Children.Clear();
        if (filtered.Count == 0)
        {
            EmptyStatePanel.Visibility = Visibility.Visible;
            StatusHintText.Text = _notifications.CaptureStatusText;
            EnableWinCaptureBtn.Visibility = _notifications.IsWindowsCaptureActive ? Visibility.Collapsed : Visibility.Visible;
            return;
        }

        EmptyStatePanel.Visibility = Visibility.Collapsed;
        foreach (var item in filtered.Take(25))
        {
            NotificationsPanel.Children.Add(BuildNotificationRow(item, iconFont));
        }
    }

    private UIElement BuildFilterPill(string? appKey, string tooltip, string glyph, ImageSource? icon, string accentHex, FontFamily iconFont)
    {
        bool active = _selectedAppKey == appKey;
        var cardBorder = TryFindResource("CardBorderBrush") as Brush ?? FallbackBorder;
        var pill = new Border
        {
            Width = 32,
            Height = 32,
            CornerRadius = new CornerRadius(9),
            Margin = new Thickness(0, 0, 5, 0),
            Cursor = Cursors.Hand,
            ToolTip = tooltip,
            BorderBrush = active ? Brushes.Transparent : cardBorder,
            BorderThickness = new Thickness(1),
            Background = active ? Brushes.White : PillIdleBg
        };

        if (icon is not null)
        {
            pill.Child = new Image
            {
                Source = icon,
                Width = 18,
                Height = 18,
                Stretch = Stretch.Uniform
            };
        }
        else
        {
            var fg = active
                ? PillActiveFg
                : (appKey is null ? Brushes.White : BrushFromHex(accentHex));

            pill.Child = SymbolIcon.Create(glyph, 16, fg);
        }

        pill.MouseLeftButtonUp += (_, e) =>
        {
            _selectedAppKey = appKey;
            Render();
            e.Handled = true;
        };
        return pill;
    }

    private UIElement BuildNotificationRow(InboxNotification item, FontFamily iconFont)
    {
        var rowBorder = new Border
        {
            CornerRadius = new CornerRadius(9),
            Background = Brushes.Transparent,
            Padding = new Thickness(6, 6, 6, 6),
            Margin = new Thickness(0, 0, 0, 2)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(7),
            Background = BadgeBg,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center
        };
        if (item.AppIcon is not null)
        {
            badge.Child = new Image { Source = item.AppIcon, Width = 18, Height = 18, Stretch = Stretch.Uniform };
        }
        else
        {
            badge.Child = SymbolIcon.Create(item.AppGlyph, 15, BrushFromHex(item.AccentHex));
        }
        grid.Children.Add(badge);

        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0) };
        textStack.Children.Add(new TextBlock
        {
            Text = item.Title,
            Foreground = TitleBrush,
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.WordEllipsis,
            TextWrapping = TextWrapping.Wrap,
            MaxHeight = 36
        });
        if (!string.IsNullOrWhiteSpace(item.Body))
        {
            textStack.Children.Add(new TextBlock
            {
                Text = item.Body,
                Foreground = BodyBrush,
                FontSize = 11.5,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                MaxHeight = 34
            });
        }
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        var rightGrid = new Grid { VerticalAlignment = VerticalAlignment.Center };
        var timeText = new TextBlock
        {
            Text = item.RelativeTime,
            Foreground = TimeBrush,
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center
        };
        var dismissBtn = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(11),
            Background = DismissBg,
            BorderBrush = DismissBorder,
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Visibility = Visibility.Collapsed,
            ToolTip = "Dismiss",
            Child = SymbolIcon.Create("\uE711", 13, Brushes.White)
        };
        dismissBtn.MouseLeftButtonUp += (_, e) =>
        {
            _notifications.Dismiss(item);
            e.Handled = true;
        };

        rightGrid.Children.Add(timeText);
        rightGrid.Children.Add(dismissBtn);
        Grid.SetColumn(rightGrid, 2);
        grid.Children.Add(rightGrid);

        rowBorder.Child = grid;
        rowBorder.MouseEnter += (_, _) =>
        {
            rowBorder.Background = RowHoverBg;
            timeText.Visibility = Visibility.Collapsed;
            dismissBtn.Visibility = Visibility.Visible;
        };
        rowBorder.MouseLeave += (_, _) =>
        {
            rowBorder.Background = Brushes.Transparent;
            timeText.Visibility = Visibility.Visible;
            dismissBtn.Visibility = Visibility.Collapsed;
        };

        return rowBorder;
    }

    private static SolidColorBrush BrushFromHex(string hex)
    {
        try { return Freeze((Color)ColorConverter.ConvertFromString(hex)); }
        catch { return FallbackAccent; }
    }

    private void OnClearClick(object sender, RoutedEventArgs e) => _notifications.ClearAll(_selectedAppKey);
    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);

    private void OnSendTestClick(object sender, RoutedEventArgs e)
    {
        var samples = new (string App, string Title, string Body)[]
        {
            ("Outlook", "Weekly report", "Your numbers for this week are in"),
            ("Teams", "Priya Sharma", "Can you review the deck before 3?"),
            ("Messages", "Ana", "Lunch at 12:30?"),
            ("Chrome", "Download complete", "Atoll-release.zip")
        };
        var pick = samples[Random.Shared.Next(samples.Length)];
        _notifications.PushLocalNotification(pick.App, pick.Title, pick.Body, peek: true);
    }
}
