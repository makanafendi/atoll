using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class ClipboardWidget : UserControl
{
    private readonly ClipboardService _clipboard;
    private string? _justCopiedEntryId;
    private DateTime _justCopiedUntilUtc;

    public event EventHandler? SettingsRequested;

    public ClipboardWidget(ClipboardService clipboard)
    {
        InitializeComponent();
        _clipboard = clipboard;

        _clipboard.HistoryChanged += (_, _) => Dispatcher.BeginInvoke(RebuildGallery);

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RebuildGallery();
        };

        RebuildGallery();
    }

    private void RebuildGallery()
    {
        Col0.Children.Clear();
        Col1.Children.Clear();
        Col2.Children.Clear();

        PauseBtn.Content = _clipboard.IsPaused ? "\uE768" : "\uE769";
        PauseBtn.Foreground = new SolidColorBrush(_clipboard.IsPaused ? Color.FromRgb(255, 159, 10) : Color.FromRgb(176, 176, 188));

        var q = SearchBox.Text?.Trim() ?? "";
        var items = _clipboard.Entries.Where(e =>
            string.IsNullOrEmpty(q) ||
            e.TextContent.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.DisplayPreview.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(36).ToList();

        if (items.Count == 0)
        {
            GalleryScroll.Visibility = Visibility.Collapsed;
            EmptyStatePanel.Visibility = Visibility.Visible;
            EmptyTitleText.Text = string.IsNullOrEmpty(q) ? "Clipboard history is empty" : "No matching clips";
            EmptySubtitleText.Text = string.IsNullOrEmpty(q)
                ? "Copy text, links, files, or screenshots and they appear here"
                : $"Nothing matched “{q}”";
            return;
        }

        GalleryScroll.Visibility = Visibility.Visible;
        EmptyStatePanel.Visibility = Visibility.Collapsed;

        int activeCols = Math.Clamp(items.Count, 1, 3);
        MasonryCol0.Width = new GridLength(1, GridUnitType.Star);
        MasonryCol1.Width = activeCols >= 2 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        MasonryCol2.Width = activeCols >= 3 ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        Col0.Margin = activeCols == 1 ? new Thickness(0) : new Thickness(0, 0, 4, 0);
        Col1.Margin = activeCols == 2 ? new Thickness(4, 0, 0, 0) : new Thickness(3, 0, 3, 0);
        Col2.Margin = new Thickness(4, 0, 0, 0);

        var cols = new[] { Col0, Col1, Col2 };
        var heights = new double[activeCols];

        foreach (var entry in items)
        {
            int targetCol = 0;
            for (int c = 1; c < activeCols; c++)
            {
                if (heights[c] < heights[targetCol]) targetCol = c;
            }

            var card = BuildTile(entry, out var estHeight);
            cols[targetCol].Children.Add(card);
            heights[targetCol] += estHeight;
        }
    }

    private UIElement BuildTile(ClipboardEntry entry, out double estimatedHeight)
    {
        var cardBg = TryFindResource("CardSurfaceBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(24, 24, 28));
        var cardHover = TryFindResource("CardHoverBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(35, 35, 41));
        var cardBorder = TryFindResource("CardBorderBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
        var cardBorderHover = TryFindResource("CardBorderHoverBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        bool isImage = entry.Kind == ClipboardItemKind.Image &&
                       !string.IsNullOrEmpty(entry.ImageFilePath) &&
                       File.Exists(entry.ImageFilePath);

        var tile = new Border
        {
            CornerRadius = new CornerRadius(11),
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 0, 0, 7),
            ClipToBounds = true,
            Cursor = Cursors.Hand
        };

        var root = new Grid();

        if (isImage)
        {
            estimatedHeight = 96;
            tile.Height = 88;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.DecodePixelWidth = 180;
                bmp.UriSource = new Uri(entry.ImageFilePath!);
                bmp.EndInit();
                bmp.Freeze();

                root.Children.Add(new Image
                {
                    Source = bmp,
                    Stretch = Stretch.UniformToFill
                });
            }
            catch { }
        }
        else
        {
            var preview = entry.DisplayPreview;
            estimatedHeight = preview.Length > 80 ? 132 : preview.Length > 40 ? 96 : 72;

            var content = new StackPanel { Margin = new Thickness(10, 8, 10, 8) };
            content.Children.Add(new TextBlock
            {
                Text = preview,
                Foreground = new SolidColorBrush(Color.FromRgb(240, 240, 246)),
                FontSize = 11.5,
                FontWeight = entry.Kind is ClipboardItemKind.Link or ClipboardItemKind.Files ? FontWeights.SemiBold : FontWeights.Normal,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                MaxHeight = 120,
                Margin = new Thickness(0, 0, entry.IsPinned ? 18 : 0, 5)
            });

            var meta = new StackPanel { Orientation = Orientation.Horizontal };
            var kindIcon = SymbolIcon.Create(entry.KindGlyph, 14, new SolidColorBrush(Color.FromRgb(176, 176, 188)));
            kindIcon.Margin = new Thickness(0, 0, 6, 0);
            meta.Children.Add(kindIcon);
            meta.Children.Add(new TextBlock
            {
                Text = entry.RelativeTime,
                Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 154)),
                FontSize = 10
            });
            content.Children.Add(meta);
            root.Children.Add(content);
        }

        var copiedOverlay = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(218, 14, 34, 22)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(110, 48, 209, 88)),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Opacity = 0,
            IsHitTestVisible = false,
            Child = new TextBlock
            {
                Text = "Copied ✓",
                Foreground = new SolidColorBrush(Color.FromRgb(82, 232, 120)),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            }
        };
        root.Children.Add(copiedOverlay);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(4)
        };

        var delBtn = MakePillIcon("\uE74D", visible: false, () => _clipboard.DeleteEntry(entry));
        var pinBtn = MakePillIcon("\uE718", visible: entry.IsPinned, () => _clipboard.TogglePin(entry), entry.IsPinned);
        actions.Children.Add(delBtn);
        actions.Children.Add(pinBtn);
        root.Children.Add(actions);

        tile.Child = root;

        if (_justCopiedEntryId == entry.Id && DateTime.UtcNow < _justCopiedUntilUtc)
        {
            PulseCopiedOverlay(copiedOverlay);
        }

        tile.MouseEnter += (_, _) =>
        {
            if (!isImage) tile.Background = cardHover;
            tile.BorderBrush = cardBorderHover;
            delBtn.Visibility = Visibility.Visible;
            pinBtn.Visibility = Visibility.Visible;
        };
        tile.MouseLeave += (_, _) =>
        {
            if (!isImage) tile.Background = cardBg;
            tile.BorderBrush = cardBorder;
            delBtn.Visibility = Visibility.Collapsed;
            pinBtn.Visibility = entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;
        };
        tile.MouseLeftButtonUp += (_, e) =>
        {
            _justCopiedEntryId = entry.Id;
            _justCopiedUntilUtc = DateTime.UtcNow.AddMilliseconds(1150);
            PulseCopiedOverlay(copiedOverlay);
            _clipboard.CopyEntryToClipboard(entry);
            e.Handled = true;
        };

        return tile;
    }

    private static void PulseCopiedOverlay(Border overlay)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(110)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
        anim.KeyFrames.Add(new LinearDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(780))));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(1080)))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseIn }
        });
        overlay.BeginAnimation(OpacityProperty, anim);
    }

    private static Border MakePillIcon(string glyph, bool visible, Action onClick, bool active = false)
    {
        var b = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(215, 12, 12, 15)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 0, 0),
            Cursor = Cursors.Hand,
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed,
            Child = SymbolIcon.Create(glyph, 13, new SolidColorBrush(active ? Colors.White : Color.FromRgb(220, 220, 228)))
        };
        b.MouseLeftButtonUp += (_, e) =>
        {
            onClick();
            e.Handled = true;
        };
        return b;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RebuildGallery();
    private void OnPauseClick(object sender, RoutedEventArgs e) => _clipboard.TogglePause();
    private void OnClearClick(object sender, RoutedEventArgs e) => _clipboard.ClearUnpinned();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
