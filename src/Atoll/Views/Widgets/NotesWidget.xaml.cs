using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class NotesWidget : UserControl, IWidgetEscapeHandler
{
    private readonly NotesService _notes;
    private NoteItem? _editingNote;
    private bool _suppressEditorEvents;

    public NotesWidget(NotesService notes)
    {
        InitializeComponent();
        _notes = notes;
        _notes.NotesChanged += (_, _) => Dispatcher.BeginInvoke(RebuildCards);

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) RebuildCards();
        };

        RebuildCards();
    }

    public bool TryHandleEscape()
    {
        if (EditorView.Visibility == Visibility.Visible)
        {
            ReturnToGallery();
            return true;
        }
        return false;
    }

    private void RebuildCards()
    {
        CardsPanel.Children.Clear();
        var query = SearchBox.Text?.Trim() ?? "";
        var items = _notes.Notes.Where(n =>
            string.IsNullOrEmpty(query) ||
            n.Title.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            n.Body.Contains(query, StringComparison.OrdinalIgnoreCase) ||
            n.Checklist.Any(c => c.Text.Contains(query, StringComparison.OrdinalIgnoreCase))).ToList();

        if (items.Count == 0)
        {
            CardsScroll.Visibility = Visibility.Collapsed;
            EmptyNotesPanel.Visibility = Visibility.Visible;
            if (string.IsNullOrEmpty(query))
            {
                EmptyNotesTitle.Text = "No notes yet";
                EmptyNotesSubtitle.Text = "Capture a quick thought or checklist right from the island";
                EmptyNotesActions.Visibility = Visibility.Visible;
            }
            else
            {
                EmptyNotesTitle.Text = "No matching notes";
                EmptyNotesSubtitle.Text = $"Nothing matched “{query}”";
                EmptyNotesActions.Visibility = Visibility.Collapsed;
            }
            return;
        }

        CardsScroll.Visibility = Visibility.Visible;
        EmptyNotesPanel.Visibility = Visibility.Collapsed;

        foreach (var note in items)
        {
            CardsPanel.Children.Add(BuildNoteCard(note));
        }
    }

    private UIElement BuildNoteCard(NoteItem note)
    {
        var cardBg = TryFindResource("CardSurfaceBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(24, 24, 28));
        var cardHover = TryFindResource("CardHoverBrush") as Brush ?? new SolidColorBrush(Color.FromRgb(35, 35, 41));
        var cardBorder = TryFindResource("CardBorderBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
        var cardBorderHover = TryFindResource("CardBorderHoverBrush") as Brush ?? new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
        var card = new Border
        {
            Width = 130,
            Height = 114,
            CornerRadius = new CornerRadius(12),
            Background = cardBg,
            BorderBrush = cardBorder,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(10, 9, 10, 8),
            Margin = new Thickness(0, 0, 8, 0),
            Cursor = Cursors.Hand
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var restingTitleMargin = note.IsPinned ? new Thickness(0, 0, 24, 4) : new Thickness(0, 0, 0, 4);
        var title = new TextBlock
        {
            Text = note.Title,
            Foreground = new SolidColorBrush(Color.FromRgb(245, 245, 247)),
            FontSize = 12.5,
            FontWeight = FontWeights.SemiBold,
            TextTrimming = TextTrimming.WordEllipsis,
            Margin = restingTitleMargin,
            ToolTip = note.Title
        };
        root.Children.Add(title);

        if (note.IsChecklist)
        {
            var stack = new StackPanel { ClipToBounds = true };
            foreach (var item in note.Checklist.Take(3))
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1.5, 0, 1.5) };
                var check = SymbolIcon.Create(
                    item.IsChecked ? "\uE73A" : "\uE739",
                    14,
                    new SolidColorBrush(item.IsChecked ? Color.FromRgb(225, 225, 232) : Color.FromRgb(168, 168, 178)));
                check.Margin = new Thickness(0, 0, 6, 0);
                var lbl = new TextBlock
                {
                    Text = item.Text,
                    Foreground = new SolidColorBrush(item.IsChecked ? Color.FromRgb(146, 146, 158) : Color.FromRgb(204, 204, 214)),
                    FontSize = 11,
                    TextTrimming = TextTrimming.WordEllipsis,
                    MaxWidth = 96
                };
                row.Children.Add(check);
                row.Children.Add(lbl);
                row.MouseLeftButtonUp += (_, e) =>
                {
                    item.IsChecked = !item.IsChecked;
                    _notes.UpdateNote(note);
                    e.Handled = true;
                };
                stack.Children.Add(row);
            }
            Grid.SetRow(stack, 1);
            root.Children.Add(stack);
        }
        else
        {
            var body = new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(note.Body) ? "Empty note" : note.Body.Replace("\r\n", "\n"),
                Foreground = new SolidColorBrush(Color.FromRgb(166, 166, 178)),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.WordEllipsis,
                MaxHeight = 64
            };
            Grid.SetRow(body, 1);
            root.Children.Add(body);
        }

        var footer = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        if (note.IsChecklist && note.Checklist.Count > 0)
        {
            var track = new Border
            {
                Width = 34,
                Height = 3.5,
                CornerRadius = new CornerRadius(1.75),
                Background = new SolidColorBrush(Color.FromRgb(64, 64, 72)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 6, 0)
            };
            track.Child = new Border
            {
                Width = 34 * note.ChecklistProgress,
                Height = 3.5,
                CornerRadius = new CornerRadius(1.75),
                Background = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            footer.Children.Add(track);
        }

        footer.Children.Add(new TextBlock
        {
            Text = note.RelativeTime,
            Foreground = new SolidColorBrush(Color.FromRgb(142, 142, 154)),
            FontSize = 10.5
        });
        Grid.SetRow(footer, 2);
        root.Children.Add(footer);

        var actionBar = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, -3, -3, 0)
        };

        var delBadge = CreateCornerAction("\uE74D", visible: false, () => _notes.DeleteNote(note));
        var pinBadge = CreateCornerAction("\uE718", visible: note.IsPinned, () => _notes.TogglePin(note), highlight: note.IsPinned);
        actionBar.Children.Add(delBadge);
        actionBar.Children.Add(pinBadge);
        Grid.SetRowSpan(actionBar, 2);
        root.Children.Add(actionBar);

        card.Child = root;
        card.MouseEnter += (_, _) =>
        {
            card.Background = cardHover;
            card.BorderBrush = cardBorderHover;
            title.Margin = new Thickness(0, 0, 44, 4);
            delBadge.Visibility = Visibility.Visible;
            pinBadge.Visibility = Visibility.Visible;
        };
        card.MouseLeave += (_, _) =>
        {
            card.Background = cardBg;
            card.BorderBrush = cardBorder;
            title.Margin = restingTitleMargin;
            delBadge.Visibility = Visibility.Collapsed;
            pinBadge.Visibility = note.IsPinned ? Visibility.Visible : Visibility.Collapsed;
        };
        card.MouseLeftButtonUp += (_, e) =>
        {
            OpenEditor(note);
            e.Handled = true;
        };

        return card;
    }

    private static Border CreateCornerAction(string glyph, bool visible, Action onClick, bool highlight = false)
    {
        var b = new Border
        {
            Width = 24,
            Height = 24,
            CornerRadius = new CornerRadius(11),
            Background = new SolidColorBrush(Color.FromArgb(220, 14, 14, 17)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(3, 0, 0, 0),
            Cursor = Cursors.Hand,
            Visibility = visible ? Visibility.Visible : Visibility.Collapsed,
            Child = SymbolIcon.Create(glyph, 14, new SolidColorBrush(highlight ? Colors.White : Color.FromRgb(220, 220, 228)))
        };
        b.MouseLeftButtonUp += (_, e) =>
        {
            onClick();
            e.Handled = true;
        };
        return b;
    }

    private void OpenEditor(NoteItem note)
    {
        _editingNote = note;
        _suppressEditorEvents = true;
        EditorTitleBox.Text = note.Title;
        EditorBodyBox.Text = note.Body;
        EditorPinBtn.Foreground = new SolidColorBrush(note.IsPinned ? Colors.White : Color.FromRgb(152, 152, 164));

        EditorBodyBorder.Visibility = note.IsChecklist ? Visibility.Collapsed : Visibility.Visible;
        EditorChecklistGrid.Visibility = note.IsChecklist ? Visibility.Visible : Visibility.Collapsed;
        if (note.IsChecklist) RebuildChecklistEditor();

        _suppressEditorEvents = false;
        GalleryView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
    }

    private void ReturnToGallery()
    {
        _editingNote = null;
        EditorView.Visibility = Visibility.Collapsed;
        GalleryView.Visibility = Visibility.Visible;
        RebuildCards();
    }

    private void RebuildChecklistEditor()
    {
        EditorChecklistPanel.Children.Clear();
        if (_editingNote is null) return;

        var iconFont = TryFindResource("IconFont") as FontFamily ?? new FontFamily("Segoe Fluent Icons");
        foreach (var item in _editingNote.Checklist.ToList())
        {
            var row = new Grid { Margin = new Thickness(2, 2, 2, 2) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var checkBtn = new Button
            {
                Style = TryFindResource("IslandIconButton") as Style,
                Content = item.IsChecked ? "\uE73A" : "\uE739",
                FontFamily = iconFont,
                FontSize = 13,
                Foreground = new SolidColorBrush(item.IsChecked ? Colors.White : Color.FromRgb(148, 148, 160)),
                Padding = new Thickness(4, 2, 6, 2)
            };
            checkBtn.Click += (_, _) =>
            {
                item.IsChecked = !item.IsChecked;
                _notes.UpdateNote(_editingNote);
                RebuildChecklistEditor();
            };

            var tb = new TextBox
            {
                Text = item.Text,
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = new SolidColorBrush(item.IsChecked ? Color.FromRgb(144, 144, 154) : Color.FromRgb(238, 238, 244)),
                CaretBrush = Brushes.White,
                FontSize = 12,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            tb.TextChanged += (_, _) =>
            {
                item.Text = tb.Text;
                _notes.UpdateNote(_editingNote);
            };
            Grid.SetColumn(tb, 1);

            var rmBtn = new Button
            {
                Style = TryFindResource("IslandIconButton") as Style,
                Content = "\uE711",
                FontSize = 10,
                Padding = new Thickness(4)
            };
            rmBtn.Click += (_, _) =>
            {
                _editingNote.Checklist.Remove(item);
                _notes.UpdateNote(_editingNote);
                RebuildChecklistEditor();
            };
            Grid.SetColumn(rmBtn, 2);

            row.Children.Add(checkBtn);
            row.Children.Add(tb);
            row.Children.Add(rmBtn);
            EditorChecklistPanel.Children.Add(row);
        }
    }

    private void OnNewTextNoteClick(object sender, RoutedEventArgs e)
    {
        var item = _notes.AddNote("Quick note", "", isChecklist: false);
        OpenEditor(item);
        EditorBodyBox.Focus();
    }

    private void OnNewChecklistClick(object sender, RoutedEventArgs e)
    {
        var item = _notes.AddNote("Checklist", "", isChecklist: true);
        OpenEditor(item);
        NewCheckItemBox.Focus();
    }

    private void OnBackToGalleryClick(object sender, RoutedEventArgs e) => ReturnToGallery();

    private void OnEditorTitleChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditorEvents || _editingNote is null) return;
        _editingNote.Title = string.IsNullOrWhiteSpace(EditorTitleBox.Text) ? "Untitled" : EditorTitleBox.Text;
        _notes.UpdateNote(_editingNote);
    }

    private void OnEditorBodyChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressEditorEvents || _editingNote is null) return;
        _editingNote.Body = EditorBodyBox.Text;
        _notes.UpdateNote(_editingNote);
    }

    private void OnEditorPinClick(object sender, RoutedEventArgs e)
    {
        if (_editingNote is null) return;
        _notes.TogglePin(_editingNote);
        EditorPinBtn.Foreground = new SolidColorBrush(_editingNote.IsPinned ? Colors.White : Color.FromRgb(152, 152, 164));
    }

    private void OnEditorDeleteClick(object sender, RoutedEventArgs e)
    {
        if (_editingNote is null) return;
        _notes.DeleteNote(_editingNote);
        ReturnToGallery();
    }

    private void OnNewCheckItemKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            AddNewCheckItem();
            e.Handled = true;
        }
    }

    private void OnAddCheckItemClick(object sender, RoutedEventArgs e) => AddNewCheckItem();

    private void AddNewCheckItem()
    {
        if (_editingNote is null) return;
        var text = NewCheckItemBox.Text?.Trim();
        if (string.IsNullOrEmpty(text)) return;
        _editingNote.Checklist.Add(new NoteChecklistItem { Text = text });
        NewCheckItemBox.Clear();
        _notes.UpdateNote(_editingNote);
        RebuildChecklistEditor();
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => RebuildCards();

    private void OnShelfMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv && sv.ScrollableWidth > 0)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta * 0.55);
            e.Handled = true;
        }
    }
}
