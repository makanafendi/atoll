using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace Atoll.Controls;

public sealed class StudioFaderSlider : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(double), typeof(StudioFaderSlider),
            new FrameworkPropertyMetadata(0.75, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsMutedProperty =
        DependencyProperty.Register(nameof(IsMuted), typeof(bool), typeof(StudioFaderSlider),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public event EventHandler<double>? UserValueChanged;

    private bool _isDragging;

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

    public StudioFaderSlider()
    {
        Cursor = Cursors.Hand;
        Width = 30;
        Height = 90;
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        var w = ActualWidth > 0 ? ActualWidth : Width;
        var h = ActualHeight > 0 ? ActualHeight : Height;
        var cx = w / 2.0;
        const double padY = 8.0;
        var trackH = Math.Max(10.0, h - padY * 2);

        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h));

        var effectiveVal = IsMuted ? 0.0 : Math.Clamp(Value, 0.0, 1.0);
        var thumbY = padY + (1.0 - effectiveVal) * trackH;

        var dimRailPen = new Pen(new SolidColorBrush(Color.FromRgb(58, 58, 62)), 2.0)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        dimRailPen.Freeze();

        var activeRailPen = new Pen(new SolidColorBrush(Color.FromRgb(242, 242, 246)), 2.2)
        {
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round
        };
        activeRailPen.Freeze();

        dc.DrawLine(dimRailPen, new Point(cx, padY), new Point(cx, padY + trackH));
        if (effectiveVal > 0.01)
            dc.DrawLine(activeRailPen, new Point(cx, thumbY), new Point(cx, padY + trackH));

        const int ticks = 10;
        var litTickPen = new Pen(new SolidColorBrush(Color.FromRgb(218, 218, 224)), 1.3);
        litTickPen.Freeze();
        var dimTickPen = new Pen(new SolidColorBrush(Color.FromRgb(64, 64, 70)), 1.2);
        dimTickPen.Freeze();

        for (int i = 0; i < ticks; i++)
        {
            var fracFromBottom = (double)i / (ticks - 1);
            var y = padY + (1.0 - fracFromBottom) * trackH;
            var pen = fracFromBottom <= effectiveVal + 0.02 && effectiveVal > 0.01 ? litTickPen : dimTickPen;

            dc.DrawLine(pen, new Point(cx - 10.5, y), new Point(cx - 5.5, y));
            dc.DrawLine(pen, new Point(cx + 5.5, y), new Point(cx + 10.5, y));
        }

        var handleBrush = new SolidColorBrush(IsMuted ? Color.FromRgb(120, 120, 128) : Colors.White);
        handleBrush.Freeze();
        dc.DrawRoundedRectangle(handleBrush, null, new Rect(cx - 7.5, thumbY - 1.5, 15.0, 3.0), 1.5, 1.5);
    }

    private void UpdateFromY(double y)
    {
        var h = ActualHeight > 0 ? ActualHeight : Height;
        const double padY = 8.0;
        var trackH = Math.Max(10.0, h - padY * 2);
        var next = Math.Clamp(1.0 - (y - padY) / trackH, 0.0, 1.0);
        if (Math.Abs(next - Value) > 0.004)
        {
            Value = next;
            UserValueChanged?.Invoke(this, next);
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        _isDragging = true;
        CaptureMouse();
        UpdateFromY(e.GetPosition(this).Y);
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (!_isDragging) return;
        UpdateFromY(e.GetPosition(this).Y);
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
        var next = Math.Clamp(Value + (e.Delta > 0 ? 0.05 : -0.05), 0.0, 1.0);
        Value = next;
        UserValueChanged?.Invoke(this, next);
        e.Handled = true;
    }
}
