using System.Windows;
using System.Windows.Media;

namespace Atoll.Controls;

public sealed class IslandChrome : FrameworkElement
{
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
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(8, 8, 9)), FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty StrokeProperty =
        DependencyProperty.Register(nameof(Stroke), typeof(Brush), typeof(IslandChrome),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)), FrameworkPropertyMetadataOptions.AffectsRender));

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

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (ActualWidth <= 0 || ActualHeight <= 0) return;

        var w = Math.Max(36.0, BodyWidth);
        var h = Math.Max(4.0, BodyHeight);
        var fp = Math.Clamp(FloatProgress, 0.0, 1.0);
        var topY = Math.Max(0.0, TopOffset);
        var cx = ActualWidth / 2.0;
        var x0 = cx - w / 2.0;
        var x1 = cx + w / 2.0;
        var y1 = topY + h;

        var botR = Math.Min(BottomCornerRadius, Math.Min(w / 2.0, h * 0.55));
        var geometry = BuildIslandGeometry(x0, x1, topY, y1, botR, fp, isClosed: true);

        dc.DrawGeometry(Fill, null, geometry);

        if (Stroke is not null && h >= 10)
        {
            var strokeGeom = fp < 0.35
                ? BuildIslandGeometry(x0, x1, topY, y1, botR, fp, isClosed: false)
                : geometry;
            var pen = new Pen(Stroke, 1.0)
            {
                StartLineCap = PenLineCap.Flat,
                EndLineCap = PenLineCap.Flat,
                LineJoin = PenLineJoin.Round
            };
            pen.Freeze();
            dc.DrawGeometry(null, pen, strokeGeom);
        }
    }

    private StreamGeometry BuildIslandGeometry(double x0, double x1, double y0, double y1, double botR, double fp, bool isClosed)
    {
        var h = y1 - y0;
        var w = x1 - x0;
        var geom = new StreamGeometry { FillRule = FillRule.Nonzero };

        using var ctx = geom.Open();

        if (fp >= 0.98)
        {
            var r = Math.Min(botR, Math.Min(w / 2.0, h / 2.0));
            const double k = 0.55228475;
            var rk = r * k;

            ctx.BeginFigure(new Point(x0 + r, y0), true, true);
            ctx.LineTo(new Point(x1 - r, y0), true, false);
            ctx.BezierTo(new Point(x1 - r + rk, y0), new Point(x1, y0 + r - rk), new Point(x1, y0 + r), true, false);
            ctx.LineTo(new Point(x1, y1 - r), true, false);
            ctx.BezierTo(new Point(x1, y1 - r + rk), new Point(x1 - r + rk, y1), new Point(x1 - r, y1), true, false);
            ctx.LineTo(new Point(x0 + r, y1), true, false);
            ctx.BezierTo(new Point(x0 + r - rk, y1), new Point(x0, y1 - r + rk), new Point(x0, y1 - r), true, false);
            ctx.LineTo(new Point(x0, y0 + r), true, false);
            ctx.BezierTo(new Point(x0, y0 + r - rk), new Point(x0 + r - rk, y0), new Point(x0 + r, y0), true, false);
        }
        else
        {
            var ear = Math.Min(EarRadius, Math.Min(h * 0.65, 22.0)) * (1.0 - fp);
            var topConvR = Math.Min(botR, Math.Min(w / 2.0, h / 2.0)) * fp;
            var actualBotR = Math.Min(botR, Math.Min(w / 2.0, Math.Max(2.0, h - Math.Max(ear, topConvR) * 0.45)));
            const double k = 0.55228475;
            var bk = actualBotR * k;

            if (fp < 0.35)
            {
                var ek = ear * 0.58;
                ctx.BeginFigure(new Point(x0 - ear, y0), isClosed, isClosed);
                ctx.BezierTo(
                    new Point(x0 - ear + ek, y0),
                    new Point(x0, y0 + ear - ek),
                    new Point(x0, y0 + ear),
                    true, false);

                ctx.LineTo(new Point(x0, y1 - actualBotR), true, false);
                ctx.BezierTo(
                    new Point(x0, y1 - actualBotR + bk),
                    new Point(x0 + actualBotR - bk, y1),
                    new Point(x0 + actualBotR, y1),
                    true, false);

                ctx.LineTo(new Point(x1 - actualBotR, y1), true, false);
                ctx.BezierTo(
                    new Point(x1 - actualBotR + bk, y1),
                    new Point(x1, y1 - actualBotR + bk),
                    new Point(x1, y1 - actualBotR),
                    true, false);

                ctx.LineTo(new Point(x1, y0 + ear), true, false);
                ctx.BezierTo(
                    new Point(x1, y0 + ear - ek),
                    new Point(x1 + ear - ek, y0),
                    new Point(x1 + ear, y0),
                    true, false);
            }
            else
            {
                var t = (fp - 0.35) / 0.65;
                var tr = Math.Min(actualBotR, h / 2.0) * t;
                var tk = tr * k;
                ctx.BeginFigure(new Point(x0 + tr, y0), true, true);
                ctx.LineTo(new Point(x1 - tr, y0), true, false);
                ctx.BezierTo(new Point(x1 - tr + tk, y0), new Point(x1, y0 + tr - tk), new Point(x1, y0 + tr), true, false);
                ctx.LineTo(new Point(x1, y1 - actualBotR), true, false);
                ctx.BezierTo(new Point(x1, y1 - actualBotR + bk), new Point(x1 - actualBotR + bk, y1), new Point(x1 - actualBotR, y1), true, false);
                ctx.LineTo(new Point(x0 + actualBotR, y1), true, false);
                ctx.BezierTo(new Point(x0 + actualBotR - bk, y1), new Point(x0, y1 - actualBotR + bk), new Point(x0, y1 - actualBotR), true, false);
                ctx.LineTo(new Point(x0, y0 + tr), true, false);
                ctx.BezierTo(new Point(x0, y0 + tr - tk), new Point(x0 + tr - tk, y0), new Point(x0 + tr, y0), true, false);
            }
        }

        geom.Freeze();
        return geom;
    }
}
