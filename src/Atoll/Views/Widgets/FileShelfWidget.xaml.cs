using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class FileShelfWidget : UserControl, IWidgetEntrance
{
    private readonly FileShelfService _shelf;
    private Point _dragStart;
    private ShelfFileItem? _dragCandidate;

    public FileShelfWidget(FileShelfService shelf)
    {
        InitializeComponent();
        _shelf = shelf;
        _shelf.ShelfChanged += (_, _) => Dispatcher.BeginInvoke(() => { if (IsVisible) Render(); });

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Render();
        };
        Render();
    }

    public void PlayEntrance() =>
        Atoll.Controls.Motion.StaggerIn(FilesPanel.Children.Cast<UIElement>().ToList());

    private void Render()
    {
        var items = _shelf.Items;
        CountBadgeText.Text = items.Count > 0 ? $"{items.Count} ready · drag out" : "";
        ClearShelfBtn.Visibility = items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (items.Count == 0)
        {
            EmptyDropZone.Visibility = Visibility.Visible;
            FilesScroll.Visibility = Visibility.Collapsed;
            return;
        }

        EmptyDropZone.Visibility = Visibility.Collapsed;
        FilesScroll.Visibility = Visibility.Visible;
        FilesPanel.Children.Clear();

        var cardBg = TryFindResource("CardSurfaceBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(24, 24, 28));
        var cardHover = TryFindResource("CardHoverBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(35, 35, 41));
        var cardBorder = TryFindResource("CardBorderBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
        var cardBorderHover = TryFindResource("CardBorderHoverBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        foreach (var item in items)
        {
            var tile = new Border
            {
                Width = 108,
                Height = 110,
                CornerRadius = new CornerRadius(12),
                Background = cardBg,
                BorderBrush = cardBorder,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(9, 10, 9, 8),
                Margin = new Thickness(0, 0, 8, 0),
                Cursor = Cursors.Hand,
                ToolTip = $"{item.FullPath}\nDrag out into any app • Double-click to show in Explorer"
            };

            var root = new Grid();
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            FrameworkElement iconEl;
            if (item.Icon is not null)
            {
                iconEl = new Image
                {
                    Source = item.Icon,
                    Width = 34,
                    Height = 34,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
            }
            else
            {
                iconEl = SymbolIcon.Create(
                    item.IsDirectory ? "\uE8B7" : "\uE8A5",
                    32,
                    new SolidColorBrush(item.IsDirectory ? Color.FromRgb(255, 200, 85) : Color.FromRgb(190, 206, 232)));
            }
            root.Children.Add(iconEl);

            var nameTb = new TextBlock
            {
                Text = item.FileName,
                Foreground = new SolidColorBrush(Color.FromRgb(242, 242, 246)),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                TextTrimming = TextTrimming.WordEllipsis,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                MaxHeight = 32,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 1)
            };
            Grid.SetRow(nameTb, 1);
            root.Children.Add(nameTb);

            var sizeTb = new TextBlock
            {
                Text = item.FormattedSize,
                Foreground = new SolidColorBrush(Color.FromRgb(148, 148, 160)),
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            Grid.SetRow(sizeTb, 2);
            root.Children.Add(sizeTb);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, -4, -3, 0),
                Visibility = Visibility.Collapsed
            };
            var revealBtn = MakeCornerBtn("\uE8DA", "Reveal in Explorer", () => _shelf.RevealInExplorer(item));
            var rmBtn = MakeCornerBtn("\uE711", "Remove from shelf", () => _shelf.Remove(item));
            actions.Children.Add(revealBtn);
            actions.Children.Add(rmBtn);
            root.Children.Add(actions);

            tile.Child = root;
            tile.MouseEnter += (_, _) =>
            {
                tile.Background = cardHover;
                tile.BorderBrush = cardBorderHover;
                actions.Visibility = Visibility.Visible;
            };
            tile.MouseLeave += (_, _) =>
            {
                tile.Background = cardBg;
                tile.BorderBrush = cardBorder;
                actions.Visibility = Visibility.Collapsed;
            };
            tile.MouseLeftButtonDown += (_, e) =>
            {
                if (e.ClickCount == 2)
                {
                    _shelf.RevealInExplorer(item);
                    e.Handled = true;
                    return;
                }
                _dragStart = e.GetPosition(this);
                _dragCandidate = item;
                e.Handled = true;
            };
            tile.MouseMove += (_, e) =>
            {
                if (e.LeftButton != MouseButtonState.Pressed || _dragCandidate != item) return;
                var pos = e.GetPosition(this);
                if (Math.Abs(pos.X - _dragStart.X) > 6 || Math.Abs(pos.Y - _dragStart.Y) > 6)
                {
                    _dragCandidate = null;
                    var data = new DataObject();
                    var col = new StringCollection { item.FullPath };
                    data.SetFileDropList(col);
                    DragDrop.DoDragDrop(tile, data, DragDropEffects.Copy | DragDropEffects.Move);
                }
            };
            tile.MouseLeftButtonUp += (_, _) => _dragCandidate = null;

            FilesPanel.Children.Add(tile);
        }
    }

    private static Border MakeCornerBtn(string glyph, string tip, Action click)
    {
        var b = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(220, 12, 12, 15)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 0, 0),
            Cursor = Cursors.Hand,
            ToolTip = tip,
            Child = SymbolIcon.Create(glyph, 13, Brushes.White)
        };
        b.MouseLeftButtonDown += (_, e) => e.Handled = true;
        b.MouseLeftButtonUp += (_, e) =>
        {
            click();
            e.Handled = true;
        };
        return b;
    }

    private void OnZoneDragEnter(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.Copy;
            EmptyDropZone.BorderBrush = new SolidColorBrush(Color.FromRgb(90, 200, 250));
            EmptyDropZone.Background = new SolidColorBrush(Color.FromArgb(34, 90, 200, 250));
        }
        else
        {
            e.Effects = DragDropEffects.None;
        }
        e.Handled = true;
    }

    private void OnZoneDragLeave(object sender, DragEventArgs e)
    {
        EmptyDropZone.BorderBrush = new SolidColorBrush(Color.FromArgb(44, 255, 255, 255));
        EmptyDropZone.Background = new SolidColorBrush(Color.FromArgb(16, 255, 255, 255));
    }

    private void OnZoneDrop(object sender, DragEventArgs e)
    {
        OnZoneDragLeave(sender, e);
        if (e.Data.GetDataPresent(DataFormats.FileDrop) &&
            e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _shelf.AddPaths(files);
        }
        e.Handled = true;
    }

    private void OnBrowseAddClick(object sender, RoutedEventArgs e) => BrowseAddFiles();
    private void OnBrowseAddMouseUp(object sender, MouseButtonEventArgs e) => BrowseAddFiles();

    private void BrowseAddFiles()
    {
        IslandInteractionGuard.Begin(this);
        try
        {
            var dlg = new OpenFileDialog { Multiselect = true, Title = "Add files to Atoll" };
            if (dlg.ShowDialog() == true && dlg.FileNames.Length > 0)
                _shelf.AddPaths(dlg.FileNames);
        }
        finally
        {
            IslandInteractionGuard.End(this);
        }
    }

    private void OnClearClick(object sender, RoutedEventArgs e) => _shelf.Clear();

    private void OnShelfWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.55);
            e.Handled = true;
        }
    }
}
