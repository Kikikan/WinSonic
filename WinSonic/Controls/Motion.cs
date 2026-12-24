using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Hosting;
using System;
using System.Numerics;
using Windows.UI.ViewManagement;

namespace WinSonic.Controls
{
    /// <summary>What the animations between pages share, so that everything on the move moves alike.</summary>
    internal static class Motion
    {
        private static readonly UISettings Settings = new();

        public static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(300);

        /// <summary>Windows' animations are on, and there is a window to see them in.</summary>
        public static bool IsPossible => Settings.AnimationsEnabled && App.Current.Window?.AppWindow.IsVisible == true;

        public static CompositionEasingFunction CreateEasing(Compositor compositor) =>
            compositor.CreateCubicBezierEasingFunction(new Vector2(0.2f, 0.7f), new Vector2(0.2f, 1));

        /// <summary>Fades in an element that just became visible, and moves it to its place from the side.</summary>
        /// <param name="offset">How far to the right of its place it starts. Negative for the left.</param>
        public static void Enter(UIElement element, float offset = 0)
        {
            if (!IsPossible)
            {
                return;
            }
            var visual = Movable(element);
            var compositor = visual.Compositor;
            var easing = CreateEasing(compositor);
            var fade = compositor.CreateScalarKeyFrameAnimation();
            fade.InsertKeyFrame(0, 0);
            fade.InsertKeyFrame(1, 1, easing);
            fade.Duration = Duration;
            visual.StartAnimation("Opacity", fade);
            var move = compositor.CreateVector3KeyFrameAnimation();
            move.InsertKeyFrame(0, new Vector3(offset, 0, 0));
            move.InsertKeyFrame(1, Vector3.Zero, easing);
            move.Duration = Duration;
            visual.StartAnimation("Translation", move);
        }

        /// <summary>How far tabs move, whose content is on the same page.</summary>
        public const float TabOffset = 120;

        /// <summary>The element's visual, with a Translation, which layout doesn't overwrite as it does the offset.</summary>
        public static Visual Movable(UIElement element)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            return ElementCompositionPreview.GetElementVisual(element);
        }
    }
}
