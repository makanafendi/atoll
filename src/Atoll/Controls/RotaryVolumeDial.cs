using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Atoll.Controls;

public sealed class RotaryVolumeDial : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(RotaryVolumeDial),
            new FrameworkPropertyMetadata(0.7, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    public static readonly DependencyProperty IsMutedProperty =
        DependencyProperty.Register(nameof(IsMuted), typeof(bool), typeof(RotaryVolumeDial),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public event EventHandler<double>? UserValueChanged;

    private bool _isDragging;
    private Point _dragStart;
    private double _dragStartValue;

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, Math.Clamp(value, 0.0, 1.0));
    }

    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public RotaryVolumeDial()
    {
        Cursor = Cursors.Hand;
        Width = 96;
        Height = 96;
    }

    private static void OnValueChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RotaryVolumeDial dial) dial.InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth > 0 ? ActualWidth : Width;
        var h = ActualHeight > 0 ? ActualHeight : Height;
        var cx = w / 2.0;
        var cy = h / 2.0;
        var outerR = Math.Min(w, h) / 2.0 - 2.0;
        var tickInnerR = outerR - 6.0;
        var knobR = tickInnerR - 5.5;

        dc.DrawEllipse(Brushes.Transparent, null, new Point(cx, cy), outerR + 2, outerR + 2);

        const int tickCount = 29;
        const double startDeg = 135.0;
        const double sweepDeg = 270.0;
        var effectiveVal = IsMuted ? 0.0 : Math.Clamp(Value, 0.0, 1.0);
        var litCount = (int)Math.Round(effectiveVal * (tickCount - 1));

        var activePen = new Pen(new SolidColorBrush(Color.FromRgb(242, 242, 245)), 1.7)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        activePen.Freeze();

        var dimPen = new Pen(new SolidColorBrush(Color.FromRgb(56, 56, 60)), 1.5)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dimPen.Freeze();

        for (int i = 0; i < tickCount; i++)
        {
            var frac = (double)i / (tickCount - 1);
            var deg = startDeg + frac * sweepDeg;
            var rad = deg * Math.PI / 180.0;
            var cos = Math.Cos(rad);
            var sin = Math.Sin(rad);
            var p1 = new Point(cx + cos * tickInnerR, cy + sin * tickInnerR);
            var p2 = new Point(cx + cos * outerR, cy + sin * outerR);
            dc.DrawLine(i <= litCount && effectiveVal > 0.005 ? activePen : dimPen, p1, p2);
        }

        var knobBrush = new RadialGradientBrush(
            Color.FromRgb(42, 42, 46),
            Color.FromRgb(26, 26, 29))
        {
            GradientOrigin = new Point(0.35, 0.25),
            Center = new Point(0.5, 0.5)
        };
        knobBrush.Freeze();

        var rimPen = new Pen(new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)), 1.0);
        rimPen.Freeze();
        dc.DrawEllipse(knobBrush, rimPen, new Point(cx, cy), knobR, knobR);

        var needleDeg = startDeg + Math.Clamp(Value, 0.0, 1.0) * sweepDeg;
        var needleRad = needleDeg * Math.PI / 180.0;
        var nCos = Math.Cos(needleRad);
        var nSin = Math.Sin(needleRad);
        var needlePen = new Pen(
            new SolidColorBrush(IsMuted ? Color.FromRgb(110, 110, 118) : Color.FromRgb(245, 245, 248)),
            2.4)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        needlePen.Freeze();

        dc.DrawLine(
            needlePen,
            new Point(cx + nCos * (knobR * 0.42), cy + nSin * (knobR * 0.42)),
            new Point(cx + nCos * (knobR - 4.5), cy + nSin * (knobR - 4.5)));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _isDragging = true;
        _dragStart = e.GetPosition(this);
        _dragStartValue = Value;
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging) return;
        var pos = e.GetPosition(this);
        var deltaY = _dragStart.Y - pos.Y;
        var deltaX = (pos.X - _dragStart.X) * 0.35;
        var next = Math.Clamp(_dragStartValue + (deltaY + deltaX) / 110.0, 0.0, 1.0);
        if (Math.Abs(next - Value) > 0.004)
        {
            Value = next;
            UserValueChanged?.Invoke(this, next);
        }
        e.Handled = true;
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (_isDragging)
        {
            _isDragging = false;
            ReleaseMouseCapture();
            e.Handled = true;
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        var step = e.Delta > 0 ? 0.04 : -0.04;
        var next = Math.Clamp(Value + step, 0.0, 1.0);
        Value = next;
        UserValueChanged?.Invoke(this, next);
        e.Handled = true;
    }
}
