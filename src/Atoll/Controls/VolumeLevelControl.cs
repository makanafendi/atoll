using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Media;

namespace Atoll.Controls;

public abstract class VolumeLevelControl : FrameworkElement
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(double), typeof(VolumeLevelControl),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender, OnValueChanged));

    public static readonly DependencyProperty IsMutedProperty = DependencyProperty.Register(
        nameof(IsMuted), typeof(bool), typeof(VolumeLevelControl),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

    public double Value
    {
        get => (double)GetValue(ValueProperty);
        set => SetValue(ValueProperty, Math.Clamp(value, 0, 1));
    }

    public bool IsMuted
    {
        get => (bool)GetValue(IsMutedProperty);
        set => SetValue(IsMutedProperty, value);
    }

    public event EventHandler<double>? UserValueChanged;

    protected VolumeLevelControl()
    {
        Focusable = true;
        Cursor = Cursors.Hand;
        IsKeyboardFocusedChanged += (_, _) => InvalidateVisual();
    }

    protected void SetUserValue(double value)
    {
        var next = Math.Clamp(value, 0, 1);
        SetCurrentValue(ValueProperty, next);
        UserValueChanged?.Invoke(this, next);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        double? value = e.Key switch
        {
            Key.Up or Key.Right => Value + 0.01,
            Key.Down or Key.Left => Value - 0.01,
            Key.PageUp => Value + 0.1,
            Key.PageDown => Value - 0.1,
            Key.Home => 0,
            Key.End => 1,
            _ => null
        };
        if (value.HasValue && Keyboard.Modifiers == ModifierKeys.None)
        {
            SetUserValue(value.Value);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        if (IsKeyboardFocused && ActualWidth >= 2 && ActualHeight >= 2)
            dc.DrawRoundedRectangle(null, new Pen(SystemColors.HighlightBrush, 1),
                new Rect(1, 1, ActualWidth - 2, ActualHeight - 2), 5, 5);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new LevelPeer(this);

    private static void OnValueChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (UIElementAutomationPeer.FromElement((VolumeLevelControl)sender) is LevelPeer peer)
            peer.RaisePropertyChangedEvent(RangeValuePatternIdentifiers.ValueProperty,
                (double)e.OldValue * 100, (double)e.NewValue * 100);
    }

    private sealed class LevelPeer(VolumeLevelControl control) : FrameworkElementAutomationPeer(control), IRangeValueProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override string GetClassNameCore() => control.GetType().Name;
        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.RangeValue ? this : base.GetPattern(pattern);
        public double Minimum => 0;
        public double Maximum => 100;
        public double SmallChange => 1;
        public double LargeChange => 10;
        public double Value => control.Value * 100;
        public bool IsReadOnly => false;
        public void SetValue(double value)
        {
            if (!control.IsEnabled) throw new ElementNotEnabledException();
            if (!double.IsFinite(value) || value < Minimum || value > Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            control.SetUserValue(value / 100);
        }
    }
}
