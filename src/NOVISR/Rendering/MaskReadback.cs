using System;
using System.Text;
using UnityEngine;

#if NOVISR_DEV
namespace NOVISR.Rendering
{
    /// <summary>
    /// CPU copy of the VISR mask, produced only for manual diagnostics. It offers
    /// point sampling plus a full-image histogram and per-category bounds, which
    /// makes it possible to answer "does the mask contain this category at all"
    /// without depending on viewport / Y-flip conventions.
    /// </summary>
    internal sealed class MaskReadback
    {
        private readonly Color32[] _pixels;
        private int[] _histogram;
        private int[] _minX;
        private int[] _minY;
        private int[] _maxX;
        private int[] _maxY;

        internal int Width { get; }
        internal int Height { get; }

        internal MaskReadback(int width, int height, Color32[] pixels)
        {
            Width = width;
            Height = height;
            _pixels = pixels;
        }

        internal int Sample(Vector2 uv)
        {
            int x = Mathf.Clamp((int)(uv.x * (Width - 1)), 0, Width - 1);
            int y = Mathf.Clamp((int)(uv.y * (Height - 1)), 0, Height - 1);
            int index = y * Width + x;
            if (index < 0 || index >= _pixels.Length)
                return -1;

            return _pixels[index].r;
        }

        internal int Count(int category)
        {
            EnsureStatistics();
            return category >= 0 && category < _histogram.Length ? _histogram[category] : 0;
        }

        internal string FormatHistogram()
        {
            EnsureStatistics();
            StringBuilder builder = new StringBuilder(128);
            for (int i = 0; i < _histogram.Length; i++)
            {
                if (_histogram[i] <= 0)
                    continue;
                if (builder.Length > 0)
                    builder.Append(' ');
                builder.Append(i).Append('=').Append(_histogram[i]);
            }

            return builder.Length > 0 ? builder.ToString() : "empty";
        }

        internal string FormatBounds(int category)
        {
            EnsureStatistics();
            if (category < 0 || category >= _histogram.Length || _histogram[category] <= 0)
                return "none";

            return string.Format(
                "cat{0} n={1} x=[{2}..{3}] y=[{4}..{5}]",
                category, _histogram[category],
                _minX[category], _maxX[category],
                _minY[category], _maxY[category]);
        }

        private void EnsureStatistics()
        {
            if (_histogram != null)
                return;

            _histogram = new int[256];
            _minX = new int[256];
            _minY = new int[256];
            _maxX = new int[256];
            _maxY = new int[256];

            for (int i = 0; i < 256; i++)
            {
                _minX[i] = int.MaxValue;
                _minY[i] = int.MaxValue;
                _maxX[i] = -1;
                _maxY[i] = -1;
            }

            for (int y = 0; y < Height; y++)
            {
                int row = y * Width;
                for (int x = 0; x < Width; x++)
                {
                    int value = _pixels[row + x].r;
                    _histogram[value]++;
                    if (x < _minX[value])
                        _minX[value] = x;
                    if (x > _maxX[value])
                        _maxX[value] = x;
                    if (y < _minY[value])
                        _minY[value] = y;
                    if (y > _maxY[value])
                        _maxY[value] = y;
                }
            }
        }
    }
}

#endif
