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

        /// <summary>The element's visual, with a Translation, which layout doesn't overwrite as it does the offset.</summary>
        public static Visual Movable(UIElement element)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            return ElementCompositionPreview.GetElementVisual(element);
        }
    }
}
