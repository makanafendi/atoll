using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Atoll.Controls;

public sealed class RollingDigitText : StackPanel
{
    public static readonly DependencyProperty TextProperty =
        DependencyProperty.Register(nameof(Text), typeof(string), typeof(RollingDigitText),
            new PropertyMetadata("", OnTextChanged));

    public static readonly DependencyProperty DigitFontSizeProperty =
        DependencyProperty.Register(nameof(DigitFontSize), typeof(double), typeof(RollingDigitText),
            new PropertyMetadata(52.0, OnStyleChanged));

    public static readonly DependencyProperty DigitFontWeightProperty =
        DependencyProperty.Register(nameof(DigitFontWeight), typeof(FontWeight), typeof(RollingDigitText),
            new PropertyMetadata(FontWeights.Light, OnStyleChanged));

    public static readonly DependencyProperty DigitForegroundProperty =
        DependencyProperty.Register(nameof(DigitForeground), typeof(Brush), typeof(RollingDigitText),
            new PropertyMetadata(Brushes.White, OnStyleChanged));

    public static readonly DependencyProperty AnimateChangesProperty =
        DependencyProperty.Register(nameof(AnimateChanges), typeof(bool), typeof(RollingDigitText),
            new PropertyMetadata(true));

    private string _previous = "";

    public string Text { get => (string)GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public double DigitFontSize { get => (double)GetValue(DigitFontSizeProperty); set => SetValue(DigitFontSizeProperty, value); }
    public FontWeight DigitFontWeight { get => (FontWeight)GetValue(DigitFontWeightProperty); set => SetValue(DigitFontWeightProperty, value); }
    public Brush DigitForeground { get => (Brush)GetValue(DigitForegroundProperty); set => SetValue(DigitForegroundProperty, value); }
    public bool AnimateChanges { get => (bool)GetValue(AnimateChangesProperty); set => SetValue(AnimateChangesProperty, value); }

    public RollingDigitText()
    {
        Orientation = Orientation.Horizontal;
        ClipToBounds = true;
    }

    private static void OnStyleChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RollingDigitText ctrl)
        {
            ctrl.Children.Clear();
            ctrl.Rebuild(ctrl.Text, animate: false);
        }
    }

    private static void OnTextChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is RollingDigitText ctrl)
        {
            var next = e.NewValue as string ?? "";
            ctrl.Rebuild(next, animate: ctrl.AnimateChanges && !string.IsNullOrEmpty(ctrl._previous));
            ctrl._previous = next;
        }
    }

    private void Rebuild(string next, bool animate)
    {
        var fontFamily = TryFindResource("DisplayFont") as FontFamily ?? new FontFamily("Segoe UI Variable Display, Segoe UI");

        if (Children.Count != next.Length)
        {
            Children.Clear();
            foreach (var ch in next)
            {
                Children.Add(CreateCharBlock(ch, fontFamily));
            }
            return;
        }

        for (int i = 0; i < next.Length; i++)
        {
            if (Children[i] is not TextBlock tb) continue;
            var ch = next[i].ToString();
            if (tb.Text == ch) continue;

            tb.Text = ch;
            if (animate)
            {
                var tt = tb.RenderTransform as TranslateTransform ?? new TranslateTransform();
                tb.RenderTransform = tt;

                var slide = new DoubleAnimation(-10, 0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                var fade = new DoubleAnimation(0.15, 1.0, TimeSpan.FromMilliseconds(220))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                };
                tt.BeginAnimation(TranslateTransform.YProperty, slide);
                tb.BeginAnimation(OpacityProperty, fade);
            }
        }
    }

    private TextBlock CreateCharBlock(char ch, FontFamily fontFamily)
    {
        var tb = new TextBlock
        {
            Text = ch.ToString(),
            FontFamily = fontFamily,
            FontSize = DigitFontSize,
            FontWeight = DigitFontWeight,
            Foreground = DigitForeground,
            RenderTransform = new TranslateTransform(),
            VerticalAlignment = VerticalAlignment.Center,
            Padding = new Thickness(0.5, 3, 0.5, 4)
        };
        Typography.SetNumeralAlignment(tb, FontNumeralAlignment.Tabular);
        return tb;
    }
}
