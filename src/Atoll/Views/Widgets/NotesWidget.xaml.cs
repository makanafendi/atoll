using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Atoll.Controls;
using Atoll.Models;
using Atoll.Services;

namespace Atoll.Views.Widgets;

public partial class NotesWidget : UserControl, IWidgetEscapeHandler, IWidgetEntrance
{
    private readonly NotesService _notes;
    private NoteItem? _editingNote;
    private bool _suppressEditorEvents;
    private readonly Func<bool> _animationsEnabled;
    private readonly Dictionary<string, string> _itemDrafts = [];

    public NotesWidget(NotesService notes, Func<bool>? animationsEnabled = null)
    {
        InitializeComponent();
        _notes = notes;
        _animationsEnabled = animationsEnabled ?? NativeMethods.AreWindowsAnimationsEnabled;
        _notes.NotesChanged += (_, _) =>
        {
            SaveFailureBar.Visibility = _notes.HasUnsavedChanges ? Visibility.Visible : Visibility.Collapsed;
            if (IsVisible && _editingNote is null) RebuildCards();
        };

        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible && _editingNote is null) RebuildCards();
        };

        SaveFailureBar.Visibility = _notes.HasUnsavedChanges ? Visibility.Visible : Visibility.Collapsed;
        RebuildCards();
    }

    private void OnRetrySave(object sender, RoutedEventArgs e) => _notes.SortAndSave();

    public bool TryHandleEscape()
    {
        if (EditorView.Visibility == Visibility.Visible)
        {
            ReturnToGallery();
            return true;
        }
        return false;
    }

    public void PlayEntrance()
    {
        if (_editingNote is null && _animationsEnabled())
            Motion.StaggerIn(CardsPanel.Children.Cast<UIElement>());
    }

    private void RebuildCards()
    {
        var focusedNote = CardsPanel.Children.OfType<ContentPresenter>()
            .FirstOrDefault(card => card.IsKeyboardFocusWithin)?.Content as NoteItem;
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
                EmptyNotesSubtitle.Text = "Choose + Note or + Checklist to get started.";
            }
            else
            {
                EmptyNotesTitle.Text = "No matching notes";
                EmptyNotesSubtitle.Text = "Try another title, word, or checklist item.";
            }
            if (focusedNote is not null) SearchBox.Focus();
            return;
        }

        CardsScroll.Visibility = Visibility.Visible;
        EmptyNotesPanel.Visibility = Visibility.Collapsed;

        var template = (DataTemplate)FindResource("NoteCard");
        foreach (var note in items)
            CardsPanel.Children.Add(new ContentPresenter { Content = note, ContentTemplate = template });

        if (focusedNote is not null) FocusShelfCard(focusedNote);
    }

    private void FocusShelfCard(NoteItem note)
    {
        var card = CardsPanel.Children.OfType<ContentPresenter>().FirstOrDefault(c => c.Content == note);
        if (card is null)
        {
            SearchBox.Focus();
            return;
        }
        card.ApplyTemplate();
        if (card.ContentTemplate.FindName("OpenCard", card) is Button open)
        {
            open.Focus();
            open.BringIntoView();
        }
    }

    private void OnOpenCard(object sender, RoutedEventArgs e) => OpenEditor((NoteItem)((Button)sender).DataContext);
    private void OnPinCard(object sender, RoutedEventArgs e) => _notes.TogglePin((NoteItem)((Button)sender).DataContext);
    private void OnDeleteCard(object sender, RoutedEventArgs e)
    {
        var note = (NoteItem)((Button)sender).DataContext;
        _itemDrafts.Remove(note.Id);
        _notes.DeleteNote(note);
    }

    private void OnPreviewLoaded(object sender, RoutedEventArgs e)
    {
        var list = (ItemsControl)sender;
        if (list.DataContext is NoteItem note) list.ItemsSource = note.Checklist.Take(3);
    }

    private void OnPreviewCheck(object sender, RoutedEventArgs e)
    {
        var check = (CheckBox)sender;
        if (check.Tag is not NoteItem note || check.DataContext is not NoteChecklistItem item ||
            item.IsChecked == (check.IsChecked == true)) return;
        item.IsChecked = check.IsChecked == true;
        _notes.UpdateNote(note);
    }

    private void OpenEditor(NoteItem note)
    {
        _editingNote = note;
        _suppressEditorEvents = true;
        EditorTitleBox.Text = note.Title;
        EditorBodyBox.Text = note.Body;
        UpdatePinAction(note);

        EditorBodyBorder.Visibility = note.IsChecklist ? Visibility.Collapsed : Visibility.Visible;
        EditorChecklistGrid.Visibility = note.IsChecklist ? Visibility.Visible : Visibility.Collapsed;
        if (note.IsChecklist)
        {
            NewCheckItemBox.Text = _itemDrafts.GetValueOrDefault(note.Id, "");
            EditorChecklistPanel.Children.Clear();
            foreach (var item in note.Checklist) AddChecklistRow(note, item);
            ChecklistScroll.ScrollToTop();
            UpdateCompletion(note, animate: false);
        }

        _suppressEditorEvents = false;
        GalleryView.Visibility = Visibility.Collapsed;
        EditorView.Visibility = Visibility.Visible;
        Motion.RevealPage(EditorView, EditorShift, forward: true, IsVisible && _animationsEnabled());
        (note.IsChecklist ? NewCheckItemBox : EditorBodyBox).Focus();
    }

    private void ReturnToGallery()
    {
        var note = _editingNote;
        if (note is null) return;
        if (note.IsChecklist && _notes.Notes.Contains(note) && NewCheckItemBox.Text.Length > 0)
            _itemDrafts[note.Id] = NewCheckItemBox.Text;
        else
            _itemDrafts.Remove(note.Id);
        _editingNote = null;
        EditorView.Visibility = Visibility.Collapsed;
        GalleryView.Visibility = Visibility.Visible;
        RebuildCards();
        Motion.RevealPage(GalleryView, ShelfShift, forward: false, IsVisible && _animationsEnabled());
        FocusShelfCard(note);
    }

    private void UpdateCompletion(NoteItem note, bool animate)
    {
        var from = CompletionScale.ScaleX;
        var target = note.ChecklistProgress;
        CompletionText.Text = $"{note.Checklist.Count(item => item.IsChecked)} of {note.Checklist.Count} complete";
        CompletionScale.ScaleX = target;
        var movement = animate && IsVisible && _animationsEnabled()
            ? new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(195))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            } : null;
        CompletionScale.BeginAnimation(ScaleTransform.ScaleXProperty, movement);
    }

    private void AddChecklistRow(NoteItem note, NoteChecklistItem item)
    {
        var row = new Grid { Margin = new Thickness(2, 1, 2, 1), MinHeight = 26 };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new CheckBox
        {
            Style = (Style)FindResource("NoteCheck"),
            IsChecked = item.IsChecked,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(2, 0, 6, 0),
            Cursor = Cursors.Hand
        };
        var text = new TextBox
        {
            Text = item.Text,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CaretBrush = Brushes.White,
            FontSize = 12,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        void StyleItem() => text.SetResourceReference(ForegroundProperty, item.IsChecked ? "TextMutedBrush" : "TextPrimaryBrush");
        StyleItem();
        check.SetBinding(AutomationProperties.NameProperty, new Binding(nameof(item.Text)) { Source = item });
        AutomationProperties.SetName(text, "Checklist item text");
        void ToggleItem(object sender, RoutedEventArgs e)
        {
            item.IsChecked = check.IsChecked == true;
            StyleItem();
            UpdateCompletion(note, animate: true);
            _notes.UpdateNote(note);
        }
        check.Checked += ToggleItem;
        check.Unchecked += ToggleItem;
        text.TextChanged += (_, _) =>
        {
            item.Text = text.Text;
            _notes.UpdateNote(note);
        };

        var remove = new Button
        {
            Style = (Style)FindResource("IslandIconButton"),
            Focusable = true,
            MinWidth = 25,
            Content = "\uE711",
            FontSize = 11,
            ToolTip = "Remove item"
        };
        AutomationProperties.SetName(remove, "Remove item");
        remove.Click += (_, _) =>
        {
            int index = EditorChecklistPanel.Children.IndexOf(row);
            note.Checklist.Remove(item);
            EditorChecklistPanel.Children.Remove(row);
            if (EditorChecklistPanel.Children.Count == 0) NewCheckItemBox.Focus();
            else ((Grid)EditorChecklistPanel.Children[Math.Min(index, EditorChecklistPanel.Children.Count - 1)]).Children[0].Focus();
            UpdateCompletion(note, animate: true);
            _notes.UpdateNote(note);
        };

        row.Children.Add(check);
        Grid.SetColumn(text, 1);
        row.Children.Add(text);
        Grid.SetColumn(remove, 2);
        row.Children.Add(remove);
        EditorChecklistPanel.Children.Add(row);
    }

    private void OnNewTextNoteClick(object sender, RoutedEventArgs e)
    {
        var item = _notes.AddNote("Quick note", "", isChecklist: false);
        OpenEditor(item);
    }

    private void OnNewChecklistClick(object sender, RoutedEventArgs e)
    {
        var item = _notes.AddNote("Checklist", "", isChecklist: true);
        OpenEditor(item);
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
        UpdatePinAction(_editingNote);
    }

    private void UpdatePinAction(NoteItem note)
    {
        var label = note.IsPinned ? "Unpin note" : "Pin note";
        EditorPinBtn.ToolTip = label;
        AutomationProperties.SetName(EditorPinBtn, label);
        EditorPinBtn.SetResourceReference(ForegroundProperty, note.IsPinned ? "AccentBrush" : "TextSecondaryBrush");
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
        var item = new NoteChecklistItem { Text = text };
        _editingNote.Checklist.Add(item);
        NewCheckItemBox.Clear();
        _notes.UpdateNote(_editingNote);
        AddChecklistRow(_editingNote, item);
        UpdateCompletion(_editingNote, animate: true);
        ChecklistScroll.ScrollToEnd();
        NewCheckItemBox.Focus();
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
