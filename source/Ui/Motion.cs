using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace PredictiveText.Ui
{
    /// <summary>
    /// The app's few animations, kept short and cheap: a fade and a small rise when something appears (a Settings
    /// page, a welcome step), and a gentle fade-in for windows. Nothing runs once they've settled.
    /// </summary>
    internal static class Motion
    {
        static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

        /// <summary>Fade <paramref name="e"/> in while it rises <paramref name="rise"/> pixels into place.</summary>
        public static void Enter(FrameworkElement e, double rise = 12, int ms = 220)
        {
            var move = new TranslateTransform(0, rise);
            e.RenderTransform = move;
            var time = TimeSpan.FromMilliseconds(ms);
            var fade = new DoubleAnimation(0, 1, time) { EasingFunction = Ease };
            var up = new DoubleAnimation(rise, 0, time) { EasingFunction = Ease };
            // Leave nothing behind once it has arrived (no transform, no running clock).
            up.Completed += delegate { e.RenderTransform = Transform.Identity; };
            e.BeginAnimation(UIElement.OpacityProperty, fade);
            move.BeginAnimation(TranslateTransform.YProperty, up);
        }

        /// <summary>Fade <paramref name="e"/> from <paramref name="from"/> to fully visible.</summary>
        public static void FadeIn(UIElement e, int ms = 260, double from = 0)
        {
            e.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(from, 1, TimeSpan.FromMilliseconds(ms)) { EasingFunction = Ease });
        }
    }
}
