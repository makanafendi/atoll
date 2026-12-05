using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class ClipboardWidget : UserControl, IWidgetEntrance
{
    private const int PageSize = 36;
    private int _visibleLimit = PageSize;
    private readonly ClipboardService _clipboard;
    private readonly Func<bool> _animationsEnabled;
    private string? _justCopiedEntryId;
    private DateTime _justCopiedUntilUtc;

    public event EventHandler? SettingsRequested;

    public ClipboardWidget(ClipboardService clipboard, Func<bool>? animationsEnabled = null)
    {
        InitializeComponent();
        _clipboard = clipboard;
        _animationsEnabled = animationsEnabled ?? NativeMethods.AreWindowsAnimationsEnabled;

        _clipboard.HistoryChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) RebuildGallery(); });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RebuildGallery();
        };

        RebuildGallery();
    }

    public void PlayEntrance()
    {
        if (!_animationsEnabled()) return;
        var cols = new[] { Col0, Col1, Col2 };
        var items = new List<UIElement>();
        for (var row = 0; ; row++)
        {
            var any = false;
            foreach (var col in cols)
            {
                if (row >= col.Children.Count) continue;
                items.Add(col.Children[row]);
                any = true;
            }
            if (!any) break;
        }
        Atoll.Controls.Motion.StaggerIn(items);
    }

    private void RebuildGallery()
    {
        var focused = Keyboard.FocusedElement as Button;
        var focusedEntry = focused?.DataContext as ClipboardEntry;
        var focusedAction = focused?.Tag;
        Col0.Children.Clear();
        Col1.Children.Clear();
        Col2.Children.Clear();

        PauseBtn.Content = _clipboard.IsPaused ? "\uE768" : "\uE769";
        PauseBtn.ToolTip = _clipboard.IsPaused ? "Resume clipboard capture" : "Pause clipboard capture";
        PauseBtn.Foreground = new SolidColorBrush(_clipboard.IsPaused ? Color.FromRgb(255, 159, 10) : Color.FromRgb(176, 176, 188));

        var q = SearchBox.Text?.Trim() ?? "";
        var items = _clipboard.Entries.Where(e =>
            string.IsNullOrEmpty(q) ||
            e.TextContent.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            e.DisplayPreview.Contains(q, StringComparison.OrdinalIgnoreCase)).Take(_visibleLimit + 1).ToList();
        MoreClips.Visibility = items.Count > _visibleLimit ? Visibility.Visible : Visibility.Collapsed;
        if (items.Count > _visibleLimit) items.RemoveAt(_visibleLimit);

        if (items.Count == 0)
        {
            GalleryScroll.Visibility = Visibility.Collapsed;
            EmptyStatePanel.Visibility = Visibility.Visible;
            EmptyTitleText.Text = string.IsNullOrEmpty(q) ? "Clipboard history is empty" : "No matching clips";
            EmptySubtitleText.Text = string.IsNullOrEmpty(q)
                ? "Copy text, links, files, or screenshots and they appear here"
                : $"Nothing matched “{q}”";
            if (focusedEntry is not null) SearchBox.Focus();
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

        Button? restoreFocus = null;
        foreach (var entry in items)
        {
            int targetCol = 0;
            for (int c = 1; c < activeCols; c++)
            {
                if (heights[c] < heights[targetCol]) targetCol = c;
            }

            var card = BuildTile(entry, out var estHeight, focusedAction, out var action);
            cols[targetCol].Children.Add(card);
            heights[targetCol] += estHeight;
            if (entry == focusedEntry)
            {
                restoreFocus = action;
                restoreFocus.Visibility = Visibility.Visible;
            }
        }
        if (focusedEntry is not null) ((UIElement?)restoreFocus ?? SearchBox).Focus();
    }

    private UIElement BuildTile(ClipboardEntry entry, out double estimatedHeight, object? focusedAction, out Button action)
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
            DataContext = entry,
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
            if (preview.Length > 240) preview = preview[..240] + "\u2026";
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

        var delBtn = MakePillIcon("\uE74D", "Delete clip", visible: false, () => _clipboard.DeleteEntry(entry));
        var pinBtn = MakePillIcon("\uE718", entry.IsPinned ? "Unpin clip" : "Pin clip", visible: entry.IsPinned, () => _clipboard.TogglePin(entry), entry.IsPinned);
        actions.Children.Add(delBtn);
        actions.Children.Add(pinBtn);
        root.Children.Add(actions);

        tile.Child = root;

        if (_justCopiedEntryId == entry.Id && DateTime.UtcNow < _justCopiedUntilUtc)
        {
            PulseCopiedOverlay(copiedOverlay);
        }

        void UpdateActions()
        {
            bool active = tile.IsMouseOver || tile.IsKeyboardFocusWithin;
            if (!isImage) tile.Background = active ? cardHover : cardBg;
            tile.BorderBrush = active ? cardBorderHover : cardBorder;
            delBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            pinBtn.Visibility = active || entry.IsPinned ? Visibility.Visible : Visibility.Collapsed;
        }
        tile.MouseEnter += (_, _) => UpdateActions();
        tile.MouseLeave += (_, _) => UpdateActions();
        tile.IsKeyboardFocusWithinChanged += (_, _) => UpdateActions();
        var copyButton = new Button
        {
            Tag = "copy",
            Style = (Style)FindResource("ClipboardTileButton"),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Stretch
        };
        var name = entry.DisplayPreview;
        AutomationProperties.SetName(copyButton, $"Copy {name[..Math.Min(120, name.Length)]}");
        root.Children.Insert(root.Children.IndexOf(copiedOverlay), copyButton);
        copyButton.Click += (_, e) =>
        {
            if (!_clipboard.CopyEntryToClipboard(entry))
            {
                _justCopiedEntryId = null;
                ((TextBlock)copiedOverlay.Child).Text = "Copy failed";
                ((TextBlock)copiedOverlay.Child).SetResourceReference(TextBlock.ForegroundProperty, "AccentAmberBrush");
                PulseCopiedOverlay(copiedOverlay);
                e.Handled = true;
                return;
            }
            ((TextBlock)copiedOverlay.Child).Text = "Copied \u2713";
            ((TextBlock)copiedOverlay.Child).SetResourceReference(TextBlock.ForegroundProperty, "AccentGreenBrush");
            _justCopiedEntryId = entry.Id;
            _justCopiedUntilUtc = DateTime.UtcNow.AddMilliseconds(1150);
            PulseCopiedOverlay(copiedOverlay);
            e.Handled = true;
        };

        action = Equals(focusedAction, delBtn.Tag) ? delBtn : Equals(focusedAction, pinBtn.Tag) ? pinBtn : copyButton;
        return tile;
    }

    private void PulseCopiedOverlay(Border overlay)
    {
        var anim = new DoubleAnimationUsingKeyFrames();
        if (!_animationsEnabled())
        {
            anim.Duration = TimeSpan.FromMilliseconds(1080);
            anim.FillBehavior = FillBehavior.Stop;
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            overlay.BeginAnimation(OpacityProperty, anim);
            return;
        }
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

    private Button MakePillIcon(string glyph, string label, bool visible, Action onClick, bool active = false)
    {
        var button = new Button
        {
            Style = (Style)FindResource("IslandIconButton"),
            Width = 24,
            Height = 24,
            Margin = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(3),
            Tag = glyph,
            Content = glyph,
            ToolTip = label,
            Foreground = active ? Brushes.White : (Brush)FindResource("TextSecondaryBrush"),
            Background = (Brush)FindResource("CardSurfaceBrush"),
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed
        };
        button.Click += (_, _) => onClick();
        return button;
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e)
    {
        _visibleLimit = PageSize;
        RebuildGallery();
        GalleryScroll.ScrollToTop();
    }

    private void OnMoreClips(object sender, RoutedEventArgs e)
    {
        _visibleLimit += PageSize;
        RebuildGallery();
    }

    private void OnPauseClick(object sender, RoutedEventArgs e) => _clipboard.TogglePause();
    private void OnClearClick(object sender, RoutedEventArgs e) => _clipboard.ClearUnpinned();
    private void OnSettingsClick(object sender, RoutedEventArgs e) => SettingsRequested?.Invoke(this, EventArgs.Empty);
}
