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
    /// <summary>An album, or something else with a page of its own, as far as it moves to another page.</summary>
    /// <param name="Album">What it is, to find it on the other page.</param>
    /// <param name="Cover">Shows the image as large as fits into a square. Null if there is none, as for a genre.</param>
    /// <param name="Info">Contains <paramref name="Title"/> and <paramref name="Artist"/>, or is the title. Null if only the
    /// cover is shown.</param>
    /// <param name="Hidden">What to hide besides the texts while copies of the album are on their way here.</param>
    /// <param name="Tile">All of the album, to move it as a whole. Nothing between it and the viewport may cut it off.</param>
    /// <param name="Card">What the texts lie on. It turns into the place of the texts on the other page.</param>
    internal sealed record AlbumParts(object Album, FrameworkElement? Cover, double CornerRadius, ImageSource? Image,
        FrameworkElement? Info, TextBlock? Title, TextBlock? Artist, UIElement[] Hidden,
        FrameworkElement? Tile = null, Grid? Card = null);

    /// <summary>The albums of a list on a page.</summary>
    /// <param name="Viewport">The part of the page they can be seen in.</param>
    /// <param name="Rest">What fades in while albums arrive.</param>
    internal sealed record AlbumsView(FrameworkElement Viewport, IReadOnlyList<AlbumParts> Albums, UIElement[] Rest);

    /// <summary>A page with something that moves to and from other pages.</summary>
    internal interface IFlightPage
    {
        /// <param name="other">The page that is about to be opened, or was open before.</param>
        AlbumsView? GetView(Type other);
    }

    /// <summary>What happens to the albums that only one of two pages shows.</summary>
    internal enum OtherAlbums
    {
        Ignore,
        /// <summary>The new page's come up from below and grow.</summary>
        Enter,
        /// <summary>
        /// The old page's shrink and go down: the inverse of <see cref="Enter"/>. The new page only appears once they are gone.
        /// </summary>
        Leave,
    }

    /// <summary>
    /// Moves the covers, titles and artists of albums between the home page, the full lists and the album's own page, and
    /// likewise artists, genres, playlists and the playing song. Like
    /// <see cref="PlayerFlight"/>, it moves copies over the whole window and is only decoration: the page is in its final
    /// state before it starts, and <see cref="Stop"/> shows it at any moment.
    /// </summary>
    public sealed partial class AlbumFlight : UserControl
    {
        /// <param name="Cover">Null if there is none, like <paramref name="Info"/> and <paramref name="Card"/>.</param>
        internal sealed record Place(AlbumParts Parts, Rect? Cover, Rect? Info, Rect? Card)
        {
            public Rect Bounds
            {
                get
                {
                    var bounds = Cover ?? Info!.Value;
                    if (Info is Rect info)
                    {
                        bounds.Union(info);
                    }
                    return bounds;
                }
            }
        }
        /// <summary>Where the visible albums of a page are.</summary>
        internal sealed record Places(Rect Viewport, Dictionary<object, Place> Albums);

        private readonly Canvas stage = new() { Visibility = Visibility.Collapsed };
        // Ends an animation whose end isn't reported, as when the window is hidden meanwhile.
        private readonly DispatcherTimer timeout = new() { Interval = Motion.Duration * 3 };
        private readonly List<UIElement> hidden = [];
        private readonly List<Visual> fading = [];
        private readonly List<Visual> entering = [];
        // When the albums that leave are gone, and the new page starts to appear. They have come most of the way by then.
        private const float LeavingEnd = 0.4f;
        // How far the albums in entering come up.
        private double enteringDistance;
        // How large albums are, compared to their final size, when they start to enter.
        private const double EnteringScale = 0.8;
        // Counts animations, so that the end of a stopped one doesn't end the next.
        private int version;

        public AlbumFlight()
        {
            Content = stage;
            IsHitTestVisible = false;
            IsTabStop = false;
            timeout.Tick += (_, _) => EndFlight();
        }

        /// <summary>Where the albums are that can be seen, or null if there is nothing to animate.</summary>
        internal Places? Measure(AlbumsView? view)
        {
            if (view == null || !Motion.IsPossible || GetPlace(view.Viewport) is not Rect viewport)
            {
                return null;
            }
            Dictionary<object, Place> albums = [];
            foreach (var album in view.Albums)
            {
                var cover = GetPlace(album.Cover);
                var info = GetTextPlace(album.Info);
                if (cover == null && (album.Cover != null || info == null))
                {
                    continue; // Such as an image that isn't loaded yet.
                }
                var place = new Place(album, cover is Rect image ? Square(image) : null, info, GetPlace(album.Card));
                if (place.Bounds.Bottom > viewport.Top && place.Bounds.Top < viewport.Bottom)
                {
                    albums.TryAdd(Key(album), place);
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

        /// <summary>Without the padding, which the copies don't have.</summary>
        private Rect? GetTextPlace(FrameworkElement? element) => GetPlace(element) is not Rect place ? null
            : element is not TextBlock { Padding: var padding } ? place
            : new(place.X + padding.Left, place.Y + padding.Top, Math.Max(0, place.Width - padding.Left - padding.Right),
                Math.Max(0, place.Height - padding.Top - padding.Bottom));

        // With the type, because on some servers an artist and an album can have the same id.
        private static object Key(AlbumParts album) =>
            album.Album is ApiObject item ? (item.GetType(), item.Server, item.Id) : album.Album;

        /// <summary>Moves the albums that both pages show, and lets the others enter or leave. Call it once the new page is laid out.</summary>
        /// <returns>False if there was nothing to move, for example because the new page doesn't have its albums yet.</returns>
        internal bool Start(Places start, AlbumsView? to, OtherAlbums others)
        {
            Stop();
            if (Measure(to) is not Places end)
            {
                return false;
            }
            List<AlbumParts> albums = [.. to!.Albums.Where(a => start.Albums.ContainsKey(Key(a)) && end.Albums.ContainsKey(Key(a)))];
            var moved = albums.Select(Key).ToHashSet();
            List<Place> leaving = others == OtherAlbums.Leave ? [.. start.Albums.Where(a => !moved.Contains(a.Key)).Select(a => a.Value)] : [];
            if (albums.Count == 0 && leaving.Count == 0)
            {
                return false;
            }
            try
            {
                Fly(start, end, albums, leaving, to.Rest, others == OtherAlbums.Leave ? LeavingEnd : 0);
                if (others == OtherAlbums.Enter)
                {
                    Enter(to, album => !moved.Contains(Key(album)));
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Album animation failed: {ex.Message}");
                Stop();
            }
            return true;
        }

        /// <summary>
        /// Lets albums of a page come up from below, as one block, while each of them grows. These are the page's own elements
        /// and not copies, so that images may still load meanwhile. The page has to be laid out.
        /// </summary>
        internal void Enter(AlbumsView view, Func<AlbumParts, bool> isNew)
        {
            if (!Motion.IsPossible || GetPlace(view.Viewport) is not Rect viewport)
            {
                return;
            }
            List<(FrameworkElement Element, Rect Place)> tiles = [];
            foreach (var element in view.Albums.Where(isNew).Select(a => a.Tile).OfType<FrameworkElement>())
            {
                if (GetPlace(element) is Rect place && place.Bottom > viewport.Top && place.Top < viewport.Bottom)
                {
                    tiles.Add((element, place));
                }
            }
            if (tiles.Count == 0)
            {
                return;
            }
            // Albums from the server follow the ones that were there already as far, or else the rows would run into each other.
            double distance = viewport.Bottom - tiles.Min(t => t.Place.Top);
            enteringDistance = entering.Count > 0 ? Math.Max(enteringDistance, distance) : distance;
            var below = new Vector3(0, (float)enteringDistance, 0);
            foreach (var (element, place) in tiles)
            {
                var visual = Motion.Movable(element);
                entering.Add(visual);
                visual.CenterPoint = new((float)place.Width / 2, (float)place.Height / 2, 0);
                visual.StartAnimation("Translation", Move(visual.Compositor, below, Vector3.Zero));
                visual.StartAnimation("Scale", Move(visual.Compositor, Uniform(EnteringScale), Vector3.One));
            }
        }

        /// <summary>Shows the final state now.</summary>
        public void Stop()
        {
            EndFlight();
            foreach (var visual in entering)
            {
                visual.StopAnimation("Translation");
                visual.StopAnimation("Scale");
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
                visual.Scale = Vector3.One;
            }
            entering.Clear();
        }

        /// <summary>Removes the copies. Albums that enter carry on: they may have started later, and end by themselves.</summary>
        private void EndFlight()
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

        /// <param name="restStart">When <paramref name="rest"/> starts to fade in, from 0 to 1.</param>
        private void Fly(Places start, Places end, List<AlbumParts> albums, List<Place> leaving, UIElement[] rest, float restStart)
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

            // Below the albums that move to the new page.
            if (leaving.Count > 0)
            {
                double bottom = Math.Max(start.Viewport.Bottom, end.Viewport.Bottom);
                var below = new Vector3(0, (float)(bottom - leaving.Min(p => p.Bounds.Top)), 0);
                foreach (var place in leaving)
                {
                    AddLeaving(place, below);
                }
            }

            foreach (var album in albums)
            {
                Place first = start.Albums[Key(album)], last = end.Albums[Key(album)];

                if ((first.Parts.Card ?? album.Card) is Grid card)
                {
                    AddCard(card, first.Card ?? first.Bounds, last.Card ?? last.Bounds, appears: album.Card != null);
                }
                if (first.Cover is Rect firstCover && last.Cover is Rect lastCover)
                {
                    // Drawn at the larger size, so that it is only ever scaled down.
                    double side = Math.Max(firstCover.Width, lastCover.Width);
                    var cover = new Grid { Width = side, Height = side, CornerRadius = new(album.CornerRadius * side / lastCover.Width) };
                    cover.Children.Add(new Image { Source = album.Image, Stretch = Stretch.Uniform });
                    stage.Children.Add(cover);
                    var visual = Motion.Movable(cover);
                    visual.StartAnimation("Translation", Move(Position(firstCover), Position(lastCover)));
                    visual.StartAnimation("Scale", Move(Uniform(firstCover.Width / side), Uniform(lastCover.Width / side)));
                }
                foreach (var element in album.Hidden)
                {
                    if (first.Cover == null && last.Cover != null)
                    {
                        FadeIn(element);
                    }
                    else
                    {
                        Hide(element);
                    }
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
                FadeIn(element, restStart);
            }
            batch.End();
            int current = version;
            batch.Completed += (_, _) =>
            {
                if (current == version)
                {
                    EndFlight();
                }
            };
            timeout.Start();

            void AddLeaving(Place place, Vector3 below)
            {
                var bounds = place.Bounds;
                var tile = new Canvas { Width = bounds.Width, Height = bounds.Height };
                if (place.Cover is Rect image)
                {
                    var cover = new Grid { Width = image.Width, Height = image.Height, CornerRadius = new(place.Parts.CornerRadius) };
                    cover.Children.Add(new Image { Source = place.Parts.Image, Stretch = Stretch.Uniform });
                    Add(cover, image);
                }
                if (place.Info is Rect info)
                {
                    Add(CopyInfo(place.Parts, info.Width), info);
                }
                stage.Children.Add(tile);
                var visual = Motion.Movable(tile);
                visual.CenterPoint = new((float)bounds.Width / 2, (float)bounds.Height / 2, 0);
                visual.StartAnimation("Translation", Move(Position(bounds), Position(bounds) + below));
                visual.StartAnimation("Scale", Move(Vector3.One, Uniform(EnteringScale)));
                var fade = compositor.CreateScalarKeyFrameAnimation();
                fade.InsertKeyFrame(0, 1);
                fade.InsertKeyFrame(LeavingEnd, 0, compositor.CreateLinearEasingFunction());
                fade.InsertKeyFrame(1, 0);
                fade.Duration = Motion.Duration;
                visual.StartAnimation("Opacity", fade);

                void Add(FrameworkElement element, Rect rect)
                {
                    Canvas.SetLeft(element, rect.X - bounds.X);
                    Canvas.SetTop(element, rect.Y - bounds.Y);
                    tile.Children.Add(element);
                }
            }

            void AddCard(Grid card, Rect from, Rect to, bool appears)
            {
                // Composition's own shape, as in PlayerFlight: scaling a copy would distort its corners.
                var shape = compositor.CreateRoundedRectangleGeometry();
                shape.CornerRadius = new((float)card.CornerRadius.TopLeft);
                var sprite = compositor.CreateSpriteShape(shape);
                sprite.FillBrush = Brush(card.Background);
                sprite.StrokeBrush = Brush(card.BorderBrush);
                sprite.StrokeThickness = (float)card.BorderThickness.Left;
                var visual = compositor.CreateShapeVisual();
                visual.Size = new((float)ActualWidth, (float)ActualHeight);
                visual.Shapes.Add(sprite);
                var host = new Border();
                stage.Children.Add(host);
                ElementCompositionPreview.SetElementChildVisual(host, visual);
                shape.StartAnimation("Offset", Move2(new((float)from.X, (float)from.Y), new((float)to.X, (float)to.Y)));
                shape.StartAnimation("Size", Move2(new((float)from.Width, (float)from.Height), new((float)to.Width, (float)to.Height)));
                visual.StartAnimation("Opacity", appears ? Change(0, 1) : Change(1, 0));

                CompositionBrush? Brush(Microsoft.UI.Xaml.Media.Brush? brush) =>
                    brush is SolidColorBrush solid ? compositor.CreateColorBrush(solid.Color) : null;

                Vector2KeyFrameAnimation Move2(Vector2 first, Vector2 last)
                {
                    var animation = compositor.CreateVector2KeyFrameAnimation();
                    animation.InsertKeyFrame(0, first);
                    animation.InsertKeyFrame(1, last, easing);
                    animation.Duration = Motion.Duration;
                    return animation;
                }
            }

            Visual AddInfo(AlbumParts parts, double width, Rect from, Rect to)
            {
                var info = CopyInfo(parts, width);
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

            void FadeIn(UIElement element, float begin = 0)
            {
                var visual = ElementCompositionPreview.GetElementVisual(element);
                fading.Add(visual);
                var animation = Change(0, 1);
                if (begin > 0)
                {
                    animation.InsertKeyFrame(begin, 0);
                }
                visual.StartAnimation("Opacity", animation);
            }

            ScalarKeyFrameAnimation Change(double from, double to)
            {
                var animation = compositor.CreateScalarKeyFrameAnimation();
                animation.InsertKeyFrame(0, (float)from);
                animation.InsertKeyFrame(1, (float)to, easing);
                animation.Duration = Motion.Duration;
                return animation;
            }

            Vector3KeyFrameAnimation Move(Vector3 from, Vector3 to) => AlbumFlight.Move(compositor, from, to);
        }

        private static Vector3KeyFrameAnimation Move(Compositor compositor, Vector3 from, Vector3 to)
        {
            var animation = compositor.CreateVector3KeyFrameAnimation();
            animation.InsertKeyFrame(0, from);
            animation.InsertKeyFrame(1, to, Motion.CreateEasing(compositor));
            animation.Duration = Motion.Duration;
            return animation;
        }

        private static StackPanel CopyInfo(AlbumParts parts, double width)
        {
            // Rounded up: a fraction of a pixel too little would shorten a title that fits.
            var info = new StackPanel { Width = Math.Ceiling(width) + 1 };
            info.Children.Add(Copy(parts.Title!));
            if (parts.Artist != null)
            {
                info.Children.Add(Copy(parts.Artist));
            }
            return info;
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
                TextWrapping = text.TextWrapping,
                TextAlignment = text.TextAlignment,
                HorizontalAlignment = text.HorizontalAlignment,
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
