using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal partial class BeatmapPreview
    {
        bool _backgroundVisible;
        double _backgroundBrightness = 1;
        int _backgroundRevision, _backgroundDecodeCount;
        OsuChart _backgroundCheckedChart;
        string _backgroundPath;
        Bitmap _backgroundBitmap;
        GpuRasterImage _backgroundRaster;
        ImageAttributes _backgroundAttributes;
        internal bool BackgroundImageVisible { get { return _backgroundVisible; } }
        internal double BackgroundBrightness { get { return _backgroundBrightness; } }

        internal void SetBackgroundImageEffect(bool visible, double brightness)
        {
            brightness = ClampOpacity(brightness);
            if (_backgroundVisible == visible && _backgroundBrightness == brightness) return;
            _backgroundVisible = visible; _backgroundBrightness = brightness;
            UpdateBackgroundBrightness();
            EnsureBackgroundImage();
            unchecked { _backgroundRevision++; }
            FirePreviewLayersChanged();
        }

        void UpdateBackgroundBrightness()
        {
            if (_backgroundAttributes != null) _backgroundAttributes.Dispose();
            _backgroundAttributes = new ImageAttributes();
            var matrix = new ColorMatrix();
            matrix.Matrix00 = matrix.Matrix11 = matrix.Matrix22 = (float)_backgroundBrightness;
            _backgroundAttributes.SetColorMatrix(matrix);
        }

        void ReloadBackgroundImage()
        {
            DisposeBackgroundImage();
            _backgroundCheckedChart = null; _backgroundPath = null;
            EnsureBackgroundImage();
            unchecked { _backgroundRevision++; }
        }

        void EnsureBackgroundImage()
        {
            if (!_backgroundVisible || ReferenceEquals(_backgroundCheckedChart, _chart)) return;
            _backgroundCheckedChart = _chart;
            string path = _chart == null ? "" : _chart.BackgroundPath;
            if (string.Equals(path, _backgroundPath, StringComparison.OrdinalIgnoreCase)) return;
            DisposeBackgroundImage(); _backgroundPath = path;
            if (string.IsNullOrEmpty(path)) return;
            try
            {
                string extension = System.IO.Path.GetExtension(path);
                if (!extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                    && !extension.Equals(".png", StringComparison.OrdinalIgnoreCase)) return;
                _backgroundDecodeCount++;
                using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                using (Image original = Image.FromStream(stream, true, true))
                {
                    Size size = LimitBackgroundImageSize(original.Size);
                    int width = size.Width, height = size.Height;
                    _backgroundBitmap = new Bitmap(width, height, PixelFormat.Format32bppArgb);
                    using (Graphics graphics = Graphics.FromImage(_backgroundBitmap))
                    {
                        graphics.Clear(Color.Black); graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(original, new Rectangle(0, 0, width, height));
                    }
                }
                byte[] rgba = new byte[_backgroundBitmap.Width * _backgroundBitmap.Height * 4];
                BitmapData data = _backgroundBitmap.LockBits(new Rectangle(Point.Empty, _backgroundBitmap.Size), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                try
                {
                    int rowSize = _backgroundBitmap.Width * 4;
                    for (int y = 0; y < _backgroundBitmap.Height; y++) Marshal.Copy(IntPtr.Add(data.Scan0, y * data.Stride), rgba, y * rowSize, rowSize);
                }
                finally { _backgroundBitmap.UnlockBits(data); }
                for (int i = 0; i < rgba.Length; i += 4) { byte blue = rgba[i]; rgba[i] = rgba[i + 2]; rgba[i + 2] = blue; }
                _backgroundRaster = new GpuRasterImage(_backgroundBitmap.Width, _backgroundBitmap.Height, rgba);
            }
            catch (Exception) { DisposeBackgroundImage(); }
        }

        internal static Size LimitBackgroundImageSize(Size original)
        {
            double scale = Math.Min(1, Math.Min(4096.0 / Math.Max(original.Width, original.Height),
                Math.Sqrt(8388608.0 / ((double)original.Width * original.Height))));
            return new Size(Math.Max(1, (int)Math.Floor(original.Width * scale)), Math.Max(1, (int)Math.Floor(original.Height * scale)));
        }

        bool BackgroundDrawing { get { EnsureBackgroundImage(); return _backgroundVisible && _backgroundBitmap != null; } }
        internal Color BackgroundSurfaceColor(Color color)
        { return BackgroundDrawing ? Color.FromArgb(Math.Min((int)color.A, 144), color) : color; }

        void DrawPreviewBackground(Graphics graphics)
        {
            if (!BackgroundDrawing || Width <= 0 || Height <= 0) return;
            if (_backgroundAttributes == null) UpdateBackgroundBrightness();
            double scale = Math.Max(Width / (double)_backgroundBitmap.Width, Height / (double)_backgroundBitmap.Height);
            float width = (float)(Width / scale), height = (float)(Height / scale);
            float x = (_backgroundBitmap.Width - width) / 2, y = (_backgroundBitmap.Height - height) / 2;
            graphics.DrawImage(_backgroundBitmap, new Rectangle(0, 0, Width, Height), x, y, width, height, GraphicsUnit.Pixel, _backgroundAttributes);
        }

        void AddGpuBackground(GpuMeshFrame mesh)
        { if (BackgroundDrawing) mesh.AddBackground(_backgroundRaster, (float)_backgroundBrightness); }

        void DisposeBackgroundImage()
        {
            if (_backgroundRaster != null) { _backgroundRaster.Dispose(); _backgroundRaster = null; }
            if (_backgroundBitmap != null) { _backgroundBitmap.Dispose(); _backgroundBitmap = null; }
        }

        void DisposeBackgroundResources()
        {
            DisposeBackgroundImage();
            if (_backgroundAttributes != null) { _backgroundAttributes.Dispose(); _backgroundAttributes = null; }
        }
    }
}
