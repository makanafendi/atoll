using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Atoll.Controls;

public sealed class SymbolIcon : FrameworkElement
{
    private static readonly Typeface IconTypeface = new(
        new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"),
        FontStyles.Normal,
        FontWeights.Normal,
        FontStretches.Normal);

    public static readonly DependencyProperty GlyphProperty =
        DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(SymbolIcon),
            new FrameworkPropertyMetadata("", FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IconSizeProperty =
        DependencyProperty.Register(nameof(IconSize), typeof(double), typeof(SymbolIcon),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty ForegroundProperty =
        DependencyProperty.Register(nameof(Foreground), typeof(Brush), typeof(SymbolIcon),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public string Glyph
    {
        get => (string)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    public double IconSize
    {
        get => (double)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public Brush? Foreground
    {
        get => (Brush?)GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public SymbolIcon()
    {
        IsHitTestVisible = false;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
    }

    public static SymbolIcon Create(string glyph, double size, Brush? foreground = null) =>
        new()
        {
            Glyph = glyph,
            IconSize = size,
            Foreground = foreground
        };

    protected override Geometry? GetLayoutClip(Size layoutSlotSize) => null;

    protected override void OnVisualParentChanged(DependencyObject oldParent)
    {
        base.OnVisualParentChanged(oldParent);
        if (IconSize <= 0)
            InvalidateMeasure();
    }

    protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.Property == TextElement.ForegroundProperty && Foreground is null)
            InvalidateVisual();
    }

    protected override Size MeasureOverride(Size available)
    {
        var side = ResolveOuter();
        var w = double.IsInfinity(available.Width) ? side : Math.Min(side, Math.Max(0, available.Width));
        var h = double.IsInfinity(available.Height) ? side : Math.Min(side, Math.Max(0, available.Height));
        return new Size(w, h);
    }

    protected override void OnRender(DrawingContext dc)
    {
        var glyph = Glyph;
        if (string.IsNullOrEmpty(glyph) || ActualWidth < 1 || ActualHeight < 1)
            return;

        var brush = Foreground ?? TextElement.GetForeground(this) ?? Brushes.White;
        var box = Math.Min(ActualWidth, ActualHeight);
        var fontSize = Math.Max(8, box * 0.76);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var text = new FormattedText(
            glyph,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            IconTypeface,
            fontSize,
            brush,
            dpi);

        var inkLeft = -text.OverhangLeading;
        var inkRight = text.Width + text.OverhangTrailing;
        var inkBottom = text.Height + Math.Max(0, text.OverhangAfter);
        var inkW = Math.Max(1, inkRight - inkLeft);
        var inkH = Math.Max(1, inkBottom);
        var x = (ActualWidth - inkW) / 2 - inkLeft;
        var y = (ActualHeight - inkH) / 2;
        dc.DrawText(text, new Point(x, y));
    }

    private double ResolveOuter()
    {
        if (IconSize > 0)
            return IconSize;

        for (DependencyObject? node = VisualTreeHelper.GetParent(this); node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is Control control && control.FontSize > 0)
                return Math.Max(14, control.FontSize * 1.28);
        }

        return 18;
    }
}
