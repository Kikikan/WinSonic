using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Numerics;
using Windows.Foundation;
using WinSonic.Player;

namespace WinSonic.Controls
{
    /// <summary>What the player card and the player bar have in common, so that one can turn into the other.</summary>
    /// <param name="Cover">Null where it isn't shown, like <paramref name="Text"/>.</param>
    /// <param name="Text">The title and artist.</param>
    /// <param name="Rest">Everything else, which fades in.</param>
    internal sealed record PlayerParts(FrameworkElement Outline, double CornerRadius, FrameworkElement? Cover, FrameworkElement? Text,
        UIElement[] Rest);

    /// <summary>
    /// Turns the home page's player card into the player bar and back. Copies of the background, the cover and the text
    /// move over the whole window, because a page's frame would cut off anything that leaves it. It is only
    /// decoration: the real players are in their final state before it starts, and <see cref="Stop"/> shows them at
    /// any moment.
    /// </summary>
    public sealed partial class PlayerFlight : UserControl
    {
        private static readonly TimeSpan Duration = Motion.Duration;
        private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(200);

        private sealed record Places(Rect Outline, double CornerRadius, Rect? Cover, Rect? Text);

        // Ends an animation whose end isn't reported, as when the window is hidden meanwhile.
        private readonly DispatcherTimer timeout = new() { Interval = Duration * 3 };
        private readonly List<FrameworkElement> hidden = [];
        private readonly List<Visual> fading = [];
        private Places? from;
        // Counts animations, so that the end of a stopped one doesn't end the next.
        private int version;
        private Action? slideEnd;

        public PlayerFlight()
        {
            InitializeComponent();
            timeout.Tick += (_, _) => Stop();
        }

        /// <summary>Whether <see cref="Prepare"/> found a player to start from that hasn't started yet.</summary>
        public bool IsPrepared => from != null;

        /// <summary>Call before the page changes: ends what is still moving and remembers where the visible player is.</summary>
        internal void Prepare(PlayerParts? visible)
        {
            Stop();
            from = visible != null && Motion.IsPossible ? Measure(visible) : null;
        }

        /// <summary>Call once the other player is visible and laid out. Does nothing without a player to start from.</summary>
        /// <param name="coverArrives">Another animation brings the cover to its place.</param>
        internal void Start(PlayerParts to, ImageSource? cover, NowPlayingInfo? info, bool coverArrives = false)
        {
            var start = from;
            from = null;
            if (start == null || Measure(to) is not Places end)
            {
                return;
            }
            try
            {
                Fly(start, end, to, cover, info, coverArrives);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Player animation failed: {ex.Message}");
                Stop();
            }
        }

        /// <summary>Shows the final state now.</summary>
        public void Stop()
        {
            version++;
            timeout.Stop();
            from = null;
            Stage.Visibility = Visibility.Collapsed;
            ElementCompositionPreview.SetElementChildVisual(Rectangle, null);
            CoverImage.Source = null;
            foreach (var element in hidden)
            {
                element.Opacity = 1;
            }
            hidden.Clear();
            foreach (var visual in fading)
            {
                visual.StopAnimation("Opacity");
                visual.Opacity = 1;
            }
            fading.Clear();
            var end = slideEnd;
            slideEnd = null;
            end?.Invoke();
        }

        private Places? Measure(PlayerParts parts)
        {
            return Place(parts.Outline) is Rect outline ? new(outline, parts.CornerRadius, Place(parts.Cover), Place(parts.Text)) : null;

            Rect? Place(FrameworkElement? element) => element is { ActualWidth: > 0, ActualHeight: > 0 }
                ? element.TransformToVisual(this).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight))
                : null;
        }

        private void Fly(Places start, Places end, PlayerParts to, ImageSource? cover, NowPlayingInfo? info, bool coverArrives)
        {
            var compositor = ElementCompositionPreview.GetElementVisual(this).Compositor;
            var easing = Motion.CreateEasing(compositor);
            Stage.Visibility = Visibility.Visible;
            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

            // Composition's own shape: animating a XAML element's size would lay it out anew for every frame.
            var shape = compositor.CreateRoundedRectangleGeometry();
            var sprite = compositor.CreateSpriteShape(shape);
            sprite.FillBrush = compositor.CreateColorBrush(((SolidColorBrush)Rectangle.Background).Color);
            var rectangle = compositor.CreateShapeVisual();
            rectangle.Size = new Vector2((float)ActualWidth, (float)ActualHeight);
            rectangle.Shapes.Add(sprite);
            ElementCompositionPreview.SetElementChildVisual(Rectangle, rectangle);
            shape.StartAnimation("Offset", Move(Position(start.Outline), Position(end.Outline)));
            shape.StartAnimation("Size", Move(Size(start.Outline), Size(end.Outline)));
            shape.StartAnimation("CornerRadius", Move(new Vector2((float)start.CornerRadius), new Vector2((float)end.CornerRadius)));
            // It is opaque and on top, so it gives way to what fades in below.
            rectangle.StartAnimation("Opacity", Fade(1, 0));

            bool coverFlies = start.Cover != null && end.Cover != null;
            CoverCopy.Visibility = coverFlies ? Visibility.Visible : Visibility.Collapsed;
            if (start.Cover is Rect coverStart && end.Cover is Rect coverEnd)
            {
                // Drawn at the larger size, so that it is only ever scaled down.
                double side = Math.Max(coverStart.Width, coverEnd.Width);
                CoverCopy.Width = CoverCopy.Height = side;
                CoverImage.Source = cover;
                var visual = Motion.Movable(CoverCopy);
                visual.StartAnimation("Translation", Move3(Position(coverStart), Position(coverEnd)));
                visual.StartAnimation("Scale", Move3(new Vector2((float)(coverStart.Width / side)), new Vector2((float)(coverEnd.Width / side)), z: 1));
                Hide(to.Cover!);
            }
            else if (to.Cover != null && !coverArrives)
            {
                FadeIn(to.Cover);
            }

            bool textFlies = start.Text != null && end.Text != null;
            TextCopy.Visibility = textFlies ? Visibility.Visible : Visibility.Collapsed;
            if (start.Text is Rect textStart && end.Text is Rect textEnd)
            {
                TitleText.Text = info?.Title ?? "";
                SubtitleText.Text = info?.Subtitle ?? "";
                // Rounded up: a fraction of a pixel too little would shorten a title that fits.
                TextCopy.Width = Math.Ceiling(Math.Min(textStart.Width, textEnd.Width)) + 1;
                Motion.Movable(TextCopy).StartAnimation("Translation", Move3(Position(textStart), Position(textEnd)));
                Hide(to.Text!);
            }
            else if (to.Text != null)
            {
                FadeIn(to.Text);
            }

            foreach (var element in to.Rest)
            {
                FadeIn(element);
            }
            batch.End();
            int current = version;
            batch.Completed += (_, _) =>
            {
                if (current == version)
                {
                    Stop();
                }
            };
            timeout.Start();

            void Hide(FrameworkElement element)
            {
                element.Opacity = 0;
                hidden.Add(element);
            }

            void FadeIn(UIElement element)
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                fading.Add(visual);
                visual.StartAnimation("Opacity", Fade(0, 1));
            }

            // Changes in the second half.
            ScalarKeyFrameAnimation Fade(float first, float last)
            {
                var animation = compositor.CreateScalarKeyFrameAnimation();
                animation.InsertKeyFrame(0, first);
                animation.InsertKeyFrame(0.5f, first);
                animation.InsertKeyFrame(1, last, compositor.CreateLinearEasingFunction());
                animation.Duration = Duration;
                return animation;
            }

            Vector2KeyFrameAnimation Move(Vector2 first, Vector2 last)
            {
                var animation = compositor.CreateVector2KeyFrameAnimation();
                animation.InsertKeyFrame(0, first);
                animation.InsertKeyFrame(1, last, easing);
                animation.Duration = Duration;
                return animation;
            }

            Vector3KeyFrameAnimation Move3(Vector2 first, Vector2 last, float z = 0)
            {
                var animation = compositor.CreateVector3KeyFrameAnimation();
                animation.InsertKeyFrame(0, new Vector3(first, z));
                animation.InsertKeyFrame(1, new Vector3(last, z), easing);
                animation.Duration = Duration;
                return animation;
            }
        }

        /// <summary>Lets a bar that just became visible come up from the bottom of the window.</summary>
        public void SlideIn(FrameworkElement bar) => Slide(bar, enter: true, null);

        /// <summary>Lets the bar go down, and then calls <paramref name="end"/>, which has to hide it.</summary>
        public void SlideOut(FrameworkElement bar, Action end) => Slide(bar, enter: false, end);

        private void Slide(FrameworkElement bar, bool enter, Action? end)
        {
            Stop();
            if (!Motion.IsPossible)
            {
                end?.Invoke();
                return;
            }
            slideEnd = () =>
            {
                end?.Invoke();
                var slid = ElementCompositionPreview.GetElementVisual(bar);
                slid.StopAnimation("Translation");
                slid.Properties.InsertVector3("Translation", Vector3.Zero);
            };
            try
            {
                var visual = Motion.Movable(bar);
                var compositor = visual.Compositor;
                var outside = new Vector3(0, (float)bar.ActualHeight, 0);
                var animation = compositor.CreateVector3KeyFrameAnimation();
                animation.InsertKeyFrame(0, enter ? outside : Vector3.Zero);
                animation.InsertKeyFrame(1, enter ? Vector3.Zero : outside, enter
                    ? compositor.CreateCubicBezierEasingFunction(new Vector2(0, 0), new Vector2(0, 1))
                    : compositor.CreateCubicBezierEasingFunction(new Vector2(1, 0), new Vector2(1, 1)));
                animation.Duration = SlideDuration;
                var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
                visual.StartAnimation("Translation", animation);
                batch.End();
                int current = version;
                batch.Completed += (_, _) =>
                {
                    if (current == version)
                    {
                        Stop();
                    }
                };
                timeout.Start();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Player animation failed: {ex.Message}");
                Stop();
            }
        }

        private static Vector2 Position(Rect rect) => new((float)rect.X, (float)rect.Y);

        private static Vector2 Size(Rect rect) => new((float)rect.Width, (float)rect.Height);
    }
}
