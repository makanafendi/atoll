using System.Windows;
using System.Windows.Media;

namespace Atoll.Controls;

public sealed class IslandChrome : FrameworkElement
{
    private static readonly SolidColorBrush DefaultFill = CreateFrozenBrush(Color.FromRgb(8, 8, 9));
    private static readonly SolidColorBrush DefaultStroke = CreateFrozenBrush(Color.FromArgb(26, 255, 255, 255));

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    public static readonly DependencyProperty BodyWidthProperty =
        DependencyProperty.Register(nameof(BodyWidth), typeof(double), typeof(IslandChrome),
            new FrameworkPropertyMetadata(164.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BodyHeightProperty =
        DependencyProperty.Register(nameof(BodyHeight), typeof(double), typeof(IslandChrome),
            new FrameworkPropertyMetadata(30.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TopOffsetProperty =
        DependencyProperty.Register(nameof(TopOffset), typeof(double), typeof(IslandChrome),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FloatProgressProperty =
        DependencyProperty.Register(nameof(FloatProgress), typeof(double), typeof(IslandChrome),
            new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty BottomCornerRadiusProperty =
        DependencyProperty.Register(nameof(BottomCornerRadius), typeof(double), typeof(IslandChrome),
            new FrameworkPropertyMetadata(14.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty EarRadiusProperty =
        DependencyProperty.Register(nameof(EarRadius), typeof(double), typeof(IslandChrome),
            new FrameworkPropertyMetadata(12.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty FillProperty =
        DependencyProperty.Register(nameof(Fill), typeof(Brush), typeof(IslandChrome),
            new FrameworkPropertyMetadata(DefaultFill, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(IslandChrome),
            new FrameworkPropertyMetadata(DefaultStroke, FrameworkPropertyMetadataOptions.AffectsRender));

    private Brush? _cachedStroke;
    private Pen? _cachedPen;
    private StreamGeometry? _cachedBodyGeometry;
    private double _bgX0, _bgW, _bgY0, _bgH, _bgFp, _bgBottom, _bgEar, _bgTop;
    private StreamGeometry? _cachedClipGeometry;
    private double _cgW, _cgH, _cgFp, _cgBottom, _cgEar;

    public double BodyWidth { get => (double)GetValue(BodyWidthProperty); set => SetValue(BodyWidthProperty, value); }
    public double BodyHeight { get => (double)GetValue(BodyHeightProperty); set => SetValue(BodyHeightProperty, value); }
    public double TopOffset { get => (double)GetValue(TopOffsetProperty); set => SetValue(TopOffsetProperty, value); }
    public double FloatProgress { get => (double)GetValue(FloatProgressProperty); set => SetValue(FloatProgressProperty, value); }
    public double BottomCornerRadius { get => (double)GetValue(BottomCornerRadiusProperty); set => SetValue(BottomCornerRadiusProperty, value); }
    public double EarRadius { get => (double)GetValue(EarRadiusProperty); set => SetValue(EarRadiusProperty, value); }
    public Brush Fill { get => (Brush)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush Stroke { get => (Brush)GetValue(StrokeProperty); set => SetValue(StrokeProperty, value); }

    public Rect CurrentBodyBounds
    {
        get
        {
            var cx = ActualWidth / 2.0;
            var w = Math.Max(40, BodyWidth);
            var h = Math.Max(4, BodyHeight);
            return new Rect(cx - w / 2.0, Math.Max(0, TopOffset), w, h);
        }
    }

    public Geometry BuildContentClipGeometry()
    {
        var w = Math.Max(36.0, BodyWidth);
        var h = Math.Max(4.0, BodyHeight);
        var fp = Math.Clamp(FloatProgress, 0.0, 1.0);
        if (_cachedClipGeometry is not null &&
            Math.Abs(_cgW - w) < 0.01 &&
            Math.Abs(_cgH - h) < 0.01 &&
            Math.Abs(_cgFp - fp) < 0.001 &&
            Math.Abs(_cgBottom - BottomCornerRadius) < 0.01 &&
            Math.Abs(_cgEar - EarRadius) < 0.01)
        {
            return _cachedClipGeometry;
        }

        _cgW = w;
        _cgH = h;
        _cgFp = fp;
        _cgBottom = BottomCornerRadius;
        _cgEar = EarRadius;
        _cachedClipGeometry = BuildIslandGeometry(0.5, w - 0.5, 0.5, h - 0.5, fp, out _, clipToBody: true);
        return _cachedClipGeometry;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var w = Math.Max(36.0, BodyWidth);
        var h = Math.Max(4.0, BodyHeight);
        var fp = Math.Clamp(FloatProgress, 0.0, 1.0);
        var x0 = (ActualWidth - w) / 2;
        var y0 = Math.Max(0, TopOffset);

        if (_cachedBodyGeometry is null ||
            Math.Abs(_bgX0 - x0) > 0.01 ||
            Math.Abs(_bgW - w) > 0.01 ||
            Math.Abs(_bgY0 - y0) > 0.01 ||
            Math.Abs(_bgH - h) > 0.01 ||
            Math.Abs(_bgFp - fp) > 0.001 ||
            Math.Abs(_bgBottom - BottomCornerRadius) > 0.01 ||
            Math.Abs(_bgEar - EarRadius) > 0.01)
        {
            _bgX0 = x0;
            _bgW = w;
            _bgY0 = y0;
            _bgH = h;
            _bgFp = fp;
            _bgBottom = BottomCornerRadius;
            _bgEar = EarRadius;
            _cachedBodyGeometry = BuildIslandGeometry(x0, x0 + w, y0, y0 + h, fp, out _bgTop);
        }

        Pen? pen = null;
        if (Stroke is Brush stroke && h >= 10)
        {
            if (!ReferenceEquals(_cachedStroke, stroke) || _cachedPen is null)
            {
                _cachedStroke = stroke;
                var nextPen = new Pen(stroke, 1.0);
                if (nextPen.CanFreeze) nextPen.Freeze();
                _cachedPen = nextPen;
            }
            pen = _cachedPen;
        }

        dc.DrawGeometry(Fill, pen, _cachedBodyGeometry);

        if (pen is not null && fp > 0)
        {
            dc.PushOpacity(fp);
            dc.DrawLine(pen, new Point(x0 + _bgTop, y0), new Point(x0 + w - _bgTop, y0));
            dc.Pop();
        }
    }

    private StreamGeometry BuildIslandGeometry(double x0, double x1, double y0, double y1,
        double progress, out double top, bool clipToBody = false)
    {
        var h = y1 - y0;
        var halfWidth = (x1 - x0) / 2;
        var pillRadius = Math.Min(BottomCornerRadius, Math.Min(halfWidth, h / 2));
        var ear = Math.Min(EarRadius, Math.Min(h * 0.65, 22.0));
        top = -ear + (ear + pillRadius) * progress;
        var bottom = Math.Min(BottomCornerRadius, Math.Min(halfWidth, h - Math.Abs(top)));
        if (clipToBody) top = Math.Max(0, top);

        const double k = 0.55228475;
        var depth = Math.Abs(top);
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(x0 + top, y0), true, false);
            ctx.BezierTo(new Point(x0 + top * (1 - k), y0), new Point(x0, y0 + depth * (1 - k)), new Point(x0, y0 + depth), true, true);
            ctx.LineTo(new Point(x0, y1 - bottom), true, true);
            ctx.BezierTo(new Point(x0, y1 - bottom * (1 - k)), new Point(x0 + bottom * (1 - k), y1), new Point(x0 + bottom, y1), true, true);
            ctx.LineTo(new Point(x1 - bottom, y1), true, true);
            ctx.BezierTo(new Point(x1 - bottom * (1 - k), y1), new Point(x1, y1 - bottom * (1 - k)), new Point(x1, y1 - bottom), true, true);
            ctx.LineTo(new Point(x1, y0 + depth), true, true);
            ctx.BezierTo(new Point(x1, y0 + depth * (1 - k)), new Point(x1 - top * (1 - k), y0), new Point(x1 - top, y0), true, true);
        }
        geometry.Freeze();
        return geometry;
    }
}
