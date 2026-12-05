using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Atoll.Controls;

public static class Motion
{
    public static void RevealPage(UIElement page, TranslateTransform shift, bool forward, bool animate)
    {
        if (!animate)
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            page.BeginAnimation(UIElement.OpacityProperty, null);
            return;
        }

        shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(forward ? 12 : -12, 0,
            TimeSpan.FromMilliseconds(220))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 },
            FillBehavior = FillBehavior.Stop
        });
        page.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.6, 1, TimeSpan.FromMilliseconds(145))
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.Stop
        });
    }

    public static void StaggerIn(IEnumerable<UIElement> items, double stepMs = 26, double maxDelayMs = 200, double distance = 10)
    {
        var fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };
        var slideEase = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.18 };
        var index = 0;

        foreach (var item in items)
        {
            var delay = TimeSpan.FromMilliseconds(Math.Min(index * stepMs, maxDelayMs));
            index++;

            var target = item;
            var shift = new TranslateTransform(0, distance);
            target.RenderTransform = shift;
            target.Opacity = 0;

            var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(240))
            {
                BeginTime = delay,
                EasingFunction = fadeEase
            };
            fade.Completed += (_, _) =>
            {
                target.BeginAnimation(UIElement.OpacityProperty, null);
                target.Opacity = 1;
            };
            target.BeginAnimation(UIElement.OpacityProperty, fade);

            var slide = new DoubleAnimation(distance, 0, TimeSpan.FromMilliseconds(300))
            {
                BeginTime = delay,
                EasingFunction = slideEase
            };
            slide.Completed += (_, _) => target.RenderTransform = Transform.Identity;
            shift.BeginAnimation(TranslateTransform.YProperty, slide);
        }
    }
}
