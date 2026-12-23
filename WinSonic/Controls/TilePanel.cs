using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Linq;
using Windows.Foundation;

namespace WinSonic.Controls
{
    /// <summary>Lays its children out in a fixed number of equally wide columns, however wide it is.</summary>
    public sealed partial class TilePanel : Panel
    {
        private int _columns = 1;
        private double _spacing;
        private double _maxTileWidth = double.PositiveInfinity;

        public int Columns { get => _columns; set { _columns = Math.Max(1, value); InvalidateMeasure(); } }
        public double Spacing { get => _spacing; set { _spacing = value; InvalidateMeasure(); } }

        /// <summary>Tiles don't get wider than this; wider columns leave room between them.</summary>
        public double MaxTileWidth
        {
            get => _maxTileWidth;
            set
            {
                if (_maxTileWidth != value)
                {
                    _maxTileWidth = value;
                    InvalidateMeasure();
                }
            }
        }

        private double GetColumnWidth(double width) => Math.Max(0, (width - Spacing * (Columns - 1)) / Columns);

        protected override Size MeasureOverride(Size availableSize)
        {
            double width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
            var tile = new Size(Math.Min(GetColumnWidth(width), MaxTileWidth), double.PositiveInfinity);
            foreach (var child in Children)
            {
                child.Measure(tile);
            }
            var rows = Children.Chunk(Columns).ToList();
            return new Size(width, rows.Sum(row => row.Max(c => c.DesiredSize.Height)) + Spacing * Math.Max(0, rows.Count - 1));
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double column = GetColumnWidth(finalSize.Width);
            double y = 0;
            foreach (var row in Children.Chunk(Columns))
            {
                double height = row.Max(c => c.DesiredSize.Height);
                for (int i = 0; i < row.Length; i++)
                {
                    row[i].Arrange(new Rect(i * (column + Spacing), y, Math.Min(column, MaxTileWidth), height));
                }
                y += height + Spacing;
            }
            return finalSize;
        }
    }

    /// <summary>
    /// As high as it is wide. Covers keep their place with it while they load, and when they aren't square.
    /// </summary>
    public sealed partial class SquarePanel : Panel
    {
        protected override Size MeasureOverride(Size availableSize)
        {
            double side = Math.Min(availableSize.Width, availableSize.Height);
            var square = double.IsInfinity(side) ? new Size(0, 0) : new Size(side, side);
            foreach (var child in Children)
            {
                child.Measure(square);
            }
            return square;
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            double side = Math.Min(finalSize.Width, finalSize.Height);
            foreach (var child in Children)
            {
                child.Arrange(new Rect(0, 0, side, side));
            }
            return finalSize;
        }
    }
}
