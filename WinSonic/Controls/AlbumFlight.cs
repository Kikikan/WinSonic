using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using Windows.Foundation;
using WinSonic.Model.Api;

namespace WinSonic.Controls
{
    /// <summary>An album on a page, as far as it moves to another page.</summary>
    /// <param name="Cover">Shows the image as large as fits into a square.</param>
    /// <param name="Info">Contains <paramref name="Title"/> and <paramref name="Artist"/>. Null if only the cover is shown.</param>
    /// <param name="Hidden">What to hide besides the texts while copies of the album are on their way here.</param>
    internal sealed record AlbumParts(ApiObject Album, FrameworkElement Cover, double CornerRadius, ImageSource? Image,
        FrameworkElement? Info, TextBlock? Title, TextBlock? Artist, UIElement[] Hidden);

    /// <summary>The albums of a list on a page.</summary>
    /// <param name="Viewport">The part of the page they can be seen in.</param>
    /// <param name="Rest">What fades in while albums arrive.</param>
    internal sealed record AlbumsView(FrameworkElement Viewport, IReadOnlyList<AlbumParts> Albums, UIElement[] Rest);

    /// <summary>
    /// Moves the covers, titles and artists of albums between the home page, the full lists and the album's own page. Like
    /// <see cref="PlayerFlight"/>, it moves copies over the whole window and is only decoration: the page is in its final
    /// state before it starts, and <see cref="Stop"/> shows it at any moment.
    /// </summary>
    public sealed partial class AlbumFlight : UserControl
    {
        /// <param name="Info">Null if there are no texts.</param>
        internal sealed record Place(AlbumParts Parts, Rect Cover, Rect? Info);
        /// <summary>Where the visible albums of a page are.</summary>
        internal sealed record Places(Rect Viewport, Dictionary<(Model.Server, string), Place> Albums);

        private readonly Canvas stage = new() { Visibility = Visibility.Collapsed };
        // Ends an animation whose end isn't reported, as when the window is hidden meanwhile.
        private readonly DispatcherTimer timeout = new() { Interval = Motion.Duration * 3 };
        private readonly List<UIElement> hidden = [];
        private readonly List<Visual> fading = [];
        // Counts animations, so that the end of a stopped one doesn't end the next.
        private int version;

        public AlbumFlight()
        {
            Content = stage;
            IsHitTestVisible = false;
            IsTabStop = false;
            timeout.Tick += (_, _) => Stop();
        }

        /// <summary>Where the albums are that can be seen, or null if there is nothing to animate.</summary>
        internal Places? Measure(AlbumsView? view)
        {
            if (view == null || !Motion.IsPossible || GetPlace(view.Viewport) is not Rect viewport)
            {
                return null;
            }
            Dictionary<(Model.Server, string), Place> albums = [];
            foreach (var album in view.Albums)
            {
                if (GetPlace(album.Cover) is not Rect cover)
                {
                    continue; // Such as an image that isn't loaded yet.
                }
                var info = GetPlace(album.Info);
                if (Math.Max(cover.Bottom, info?.Bottom ?? 0) > viewport.Top && Math.Min(cover.Top, info?.Top ?? cover.Top) < viewport.Bottom)
                {
                    albums.TryAdd(Key(album), new(album, Square(cover), info));
                }
            }
            return albums.Count > 0 ? new(viewport, albums) : null;
        }

        /// <summary>The square around an image that isn't one, which is what the tiles show it in.</summary>
        private static Rect Square(Rect rect)
        {
            double side = Math.Max(rect.Width, rect.Height);
            return new(rect.X - (side - rect.Width) / 2, rect.Y - (side - rect.Height) / 2, side, side);
        }

        private Rect? GetPlace(FrameworkElement? element) => element is { ActualWidth: > 0, ActualHeight: > 0 }
            ? element.TransformToVisual(this).TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight))
            : null;

        private static (Model.Server, string) Key(AlbumParts album) => (album.Album.Server, album.Album.Id);

        /// <summary>Moves the albums that both pages show. Call it once the new page is laid out.</summary>
        /// <returns>False if there were none, for example because the new page doesn't have its albums yet.</returns>
        internal bool Start(Places start, AlbumsView? to)
        {
            Stop();
            if (Measure(to) is not Places end)
            {
                return false;
            }
            List<AlbumParts> albums = [.. to!.Albums.Where(a => start.Albums.ContainsKey(Key(a)) && end.Albums.ContainsKey(Key(a)))];
            if (albums.Count == 0)
            {
                return false;
            }
            try
            {
                Fly(start, end, albums, to.Rest);
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Album animation failed: {ex.Message}");
                Stop();
            }
            return true;
        }

        /// <summary>Shows the final state now.</summary>
        public void Stop()
        {
            version++;
            timeout.Stop();
            stage.Visibility = Visibility.Collapsed;
            stage.Children.Clear();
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
        }

        private void Fly(Places start, Places end, List<AlbumParts> albums, UIElement[] rest)
        {
            var stageVisual = ElementCompositionPreview.GetElementVisual(stage);
            var compositor = stageVisual.Compositor;
            var easing = Motion.CreateEasing(compositor);
            stage.Visibility = Visibility.Visible;
            var batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);

            // Pages cut off what is scrolled out of them, and so does this, on the way from one page's edges to the other's.
            // Otherwise a cover at the bottom would lie over the player bar and lose its lower part on arrival.
            var clip = compositor.CreateInsetClip();
            stageVisual.Clip = clip;
            clip.StartAnimation("TopInset", Change(start.Viewport.Top, end.Viewport.Top));
            clip.StartAnimation("BottomInset", Change(Math.Max(0, ActualHeight - start.Viewport.Bottom), Math.Max(0, ActualHeight - end.Viewport.Bottom)));

            foreach (var album in albums)
            {
                Place first = start.Albums[Key(album)], last = end.Albums[Key(album)];

                // Drawn at the larger size, so that it is only ever scaled down.
                double side = Math.Max(first.Cover.Width, last.Cover.Width);
                var cover = new Grid { Width = side, Height = side, CornerRadius = new(album.CornerRadius * side / last.Cover.Width) };
                cover.Children.Add(new Image { Source = album.Image, Stretch = Stretch.Uniform });
                stage.Children.Add(cover);
                var visual = Motion.Movable(cover);
                visual.StartAnimation("Translation", Move(Position(first.Cover), Position(last.Cover)));
                visual.StartAnimation("Scale", Move(Uniform(first.Cover.Width / side), Uniform(last.Cover.Width / side)));

                foreach (var element in album.Hidden)
                {
                    Hide(element);
                }
                if (first.Info is Rect firstInfo && last.Info is Rect lastInfo)
                {
                    if (first.Parts.Title?.FontSize == album.Title?.FontSize)
                    {
                        AddInfo(album, Math.Min(firstInfo.Width, lastInfo.Width), firstInfo, lastInfo);
                    }
                    else
                    {
                        // Text isn't scaled. Instead one size turns into the other on the way.
                        AddInfo(first.Parts, firstInfo.Width, firstInfo, lastInfo).StartAnimation("Opacity", Change(1, 0));
                        AddInfo(album, lastInfo.Width, firstInfo, lastInfo).StartAnimation("Opacity", Change(0, 1));
                    }
                    Hide(album.Info!);
                }
                else if (first.Info is Rect left)
                {
                    AddInfo(first.Parts, left.Width, left, left).StartAnimation("Opacity", Change(1, 0));
                }
                else if (album.Info != null)
                {
                    FadeIn(album.Info);
                }
            }
            foreach (var element in rest)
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

            Visual AddInfo(AlbumParts parts, double width, Rect from, Rect to)
            {
                // Rounded up: a fraction of a pixel too little would shorten a title that fits.
                var info = new StackPanel { Width = Math.Ceiling(width) + 1 };
                info.Children.Add(Copy(parts.Title!));
                info.Children.Add(Copy(parts.Artist!));
                stage.Children.Add(info);
                var visual = Motion.Movable(info);
                visual.StartAnimation("Translation", Move(Position(from), Position(to)));
                return visual;
            }

            void Hide(UIElement element)
            {
                element.Opacity = 0;
                hidden.Add(element);
            }

            void FadeIn(UIElement element)
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                fading.Add(visual);
                visual.StartAnimation("Opacity", Change(0, 1));
            }

            ScalarKeyFrameAnimation Change(double from, double to)
            {
                var animation = compositor.CreateScalarKeyFrameAnimation();
                animation.InsertKeyFrame(0, (float)from);
                animation.InsertKeyFrame(1, (float)to, easing);
                animation.Duration = Motion.Duration;
                return animation;
            }

            Vector3KeyFrameAnimation Move(Vector3 from, Vector3 to)
            {
                var animation = compositor.CreateVector3KeyFrameAnimation();
                animation.InsertKeyFrame(0, from);
                animation.InsertKeyFrame(1, to, easing);
                animation.Duration = Motion.Duration;
                return animation;
            }
        }

        /// <summary>Looks like the text it turns into, so that nothing changes on arrival.</summary>
        private static TextBlock Copy(TextBlock text)
        {
            var copy = new TextBlock
            {
                Text = text.Text,
                Margin = text.Margin,
                FontFamily = text.FontFamily,
                FontSize = text.FontSize,
                FontWeight = text.FontWeight,
                Foreground = text.Foreground,
                LineHeight = text.LineHeight,
                LineStackingStrategy = text.LineStackingStrategy,
                TextLineBounds = text.TextLineBounds,
                TextTrimming = TextTrimming.CharacterEllipsis,
            };
            AutomationProperties.SetAccessibilityView(copy, AccessibilityView.Raw);
            return copy;
        }

        private static Vector3 Position(Rect rect) => new((float)rect.X, (float)rect.Y, 0);

        private static Vector3 Uniform(double scale) => new((float)scale, (float)scale, 1);

        /// <summary>Finds a named element of an item's template.</summary>
        internal static T? Find<T>(DependencyObject? root, string name) where T : FrameworkElement
        {
            for (int i = 0; root != null && i < VisualTreeHelper.GetChildrenCount(root); i++)
            {
                var child = VisualTreeHelper.GetChild(root, i);
                if (child is T element && element.Name == name)
                {
                    return element;
                }
                if (Find<T>(child, name) is T found)
                {
                    return found;
                }
            }
            return null;
        }
    }
}
