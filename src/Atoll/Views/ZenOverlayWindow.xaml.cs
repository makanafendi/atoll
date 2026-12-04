using System.Windows;
using System.Windows.Forms;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Atoll.Services;

namespace Atoll.Views;

public partial class ZenOverlayWindow : Window
{
    public ZenOverlayWindow()
    {
        InitializeComponent();
        SourceInitialized += (_, _) =>
        {
            NativeMethods.ApplyToolWindowStyle(this, noActivate: true, clickThrough: true);
        };
    }

    public void ShowVeil(Screen screen, double opacity, bool grayscaleTint)
    {
        PositionOnScreen(screen);
        Veil.Background = new SolidColorBrush(grayscaleTint
            ? Color.FromRgb(14, 15, 18)
            : Color.FromRgb(4, 4, 6));

        if (!IsVisible) Show();
        Veil.BeginAnimation(OpacityProperty, new DoubleAnimation(Math.Clamp(opacity, 0.1, 0.78), TimeSpan.FromMilliseconds(550))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        });
    }

    public void HideVeil()
    {
        if (!IsVisible) return;
        var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(350))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
        };
        anim.Completed += (_, _) =>
        {
            if (Veil.Opacity < 0.02) Hide();
        };
        Veil.BeginAnimation(OpacityProperty, anim);
    }

    private void PositionOnScreen(Screen screen)
    {
        var source = PresentationSource.FromVisual(this);
        double scaleX = source?.CompositionTarget?.TransformToDevice.M11 ?? 1.0;
        double scaleY = source?.CompositionTarget?.TransformToDevice.M22 ?? 1.0;

        Left = screen.Bounds.Left / scaleX;
        Top = screen.Bounds.Top / scaleY;
        Width = screen.Bounds.Width / scaleX;
        Height = screen.Bounds.Height / scaleY;
    }
}
