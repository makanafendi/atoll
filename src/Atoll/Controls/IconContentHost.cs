using System.Windows;
using System.Windows.Media;

namespace Atoll.Controls;

public sealed class IconContentHost : FrameworkElement
{
    public static readonly DependencyProperty ContentProperty =
        DependencyProperty.Register(
            nameof(Content),
            typeof(object),
            typeof(IconContentHost),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, OnContentChanged));

    public static readonly DependencyProperty ForegroundProperty =
        DependencyProperty.Register(
            nameof(Foreground),
            typeof(Brush),
            typeof(IconContentHost),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, OnForegroundChanged));

    private UIElement? _child;

    public object? Content
    {
        get => GetValue(ContentProperty);
        set => SetValue(ContentProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    protected override int VisualChildrenCount => _child is null ? 0 : 1;

    protected override Visual GetVisualChild(int index)
    {
        if (_child is null || index != 0)
            throw new ArgumentOutOfRangeException(nameof(index));
        return _child;
    }

    protected override Size MeasureOverride(Size available)
    {
        if (_child is null)
            return new Size(0, 0);

        _child.Measure(available);
        return _child.DesiredSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _child?.Arrange(new Rect(finalSize));
        return finalSize;
    }

    private static void OnContentChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is IconContentHost host)
            host.Rebuild(e.NewValue);
    }

    private static void OnForegroundChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is IconContentHost host && host._child is SymbolIcon icon)
            icon.Foreground = e.NewValue as Brush;
    }

    private void Rebuild(object? content)
    {
        if (_child is not null)
        {
            RemoveVisualChild(_child);
            _child = null;
        }

        switch (content)
        {
            case UIElement element:
                _child = element;
                break;
            case string glyph when glyph.Length > 0:
                _child = new SymbolIcon
                {
                    Glyph = glyph,
                    Foreground = Foreground
                };
                break;
            default:
                break;
        }

        if (_child is not null)
            AddVisualChild(_child);

        InvalidateMeasure();
        InvalidateVisual();
    }
}
