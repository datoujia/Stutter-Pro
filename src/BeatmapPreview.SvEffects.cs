using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Windows.Forms;

namespace StutterPro
{
    internal partial class BeatmapPreview
    {
        bool _leftSvVisible = true, _rightSvVisible = true;
        bool _overviewVisible = true;
        double _leftSvOpacity = 1, _rightSvOpacity = 1;
        double _overviewOpacity = 1;
        Bitmap _leftSvSurface, _rightSvSurface, _overviewSurface;
        public bool LeftSvVisible { get { return _leftSvVisible; } set { if (_leftSvVisible == value) return; _leftSvVisible = value; CancelHiddenSvRangeDrag(); RecalcLayout(); FirePreviewLayersChanged(); } }
        public double LeftSvOpacity { get { return _leftSvOpacity; } set { double v = ClampOpacity(value); if (_leftSvOpacity == v) return; _leftSvOpacity = v; CancelHiddenSvRangeDrag(); FirePreviewLayersChanged(); } }
        public bool RightSvVisible { get { return _rightSvVisible; } set { if (_rightSvVisible == value) return; _rightSvVisible = value; SvDisplayChanged(); } }
        public double RightSvOpacity { get { return _rightSvOpacity; } set { double v = ClampOpacity(value); if (_rightSvOpacity == v) return; _rightSvOpacity = v; SvDisplayChanged(); } }
        internal bool LeftSvDrawing { get { return _leftSvVisible && _leftSvOpacity > 0; } }
        // Only this binary boundary changes static pixels. Intermediate opacity stays dynamic.
        internal bool LeftSvStaticCached { get { return _leftSvVisible && _leftSvOpacity >= 1; } }
        internal bool RightSvDrawing { get { return _rightSvVisible && _rightSvOpacity > 0; } }
        bool OverviewDrawing { get { return _overviewVisible && _overviewOpacity > 0; } }

        internal void SetOverviewEffect(bool visible, double opacity)
        {
            opacity = ClampOpacity(opacity);
            if (_overviewVisible == visible && _overviewOpacity == opacity) return;
            _overviewVisible = visible;
            _overviewOpacity = opacity;
            if (!OverviewDrawing && _dragProgress) { _dragProgress = false; Capture = false; }
            RecalcLayout();
            FirePreviewLayersChanged();
        }
        void SvDisplayChanged()
        {
            CancelHiddenSvRangeDrag();
            if (!RightSvDrawing) { ClearPatternTransient(); _patternPointerInside = false; Cursor = Cursors.Default; }
            _patternForceDynamic = true;
            FirePreviewLayersChanged();
        }
        void DisposeSvEffectSurfaces()
        {
            if (_leftSvSurface != null) { _leftSvSurface.Dispose(); _leftSvSurface = null; }
            if (_rightSvSurface != null) { _rightSvSurface.Dispose(); _rightSvSurface = null; }
            if (_overviewSurface != null) { _overviewSurface.Dispose(); _overviewSurface = null; }
        }
        // A reusable surface is needed only for intermediate opacity. Native GDI text
        // shares the original coordinate system; the final copy is restricted to this region.
        // 100% uses the original drawing calls directly; hidden/zero never enters them.
        void DrawSvEffect(Graphics target, Rectangle area, double opacity, ref Bitmap surface, Action<Graphics> draw)
        {
            if (opacity <= 0) return;
            if (opacity >= 1 || area.IsEmpty) { draw(target); return; }
            int w = Math.Max(1, area.Right), h = Math.Max(1, area.Bottom);
            if (surface == null || surface.Width != w || surface.Height != h)
            {
                if (surface != null) surface.Dispose();
                surface = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            }
            using (Graphics layer = Graphics.FromImage(surface))
            {
                layer.SetClip(area);
                using (SolidBrush background = new SolidBrush(BackColor)) layer.FillRectangle(background, area);
                layer.SmoothingMode = SmoothingMode.AntiAlias;
                draw(layer);
            }
            using (ImageAttributes attributes = new ImageAttributes())
            {
                ColorMatrix matrix = new ColorMatrix(); matrix.Matrix33 = (float)opacity;
                attributes.SetColorMatrix(matrix);
                target.DrawImage(surface, area, area.X, area.Y, area.Width, area.Height, GraphicsUnit.Pixel, attributes);
            }
        }
        void DrawLeftSvEffect(Graphics g, double from, double to)
        {
            if (!LeftSvDrawing) return;
            DrawSvEffect(g, _tempo, _leftSvOpacity, ref _leftSvSurface, delegate(Graphics layer) {
                if (!LeftSvStaticCached) DrawTempoStatic(layer);
                Rectangle grid = FilterToolActive ? _redColumn : _tempo;
                if (_currentPaintLines != null) DrawGridLinesArea(layer, grid, _currentPaintLines, GridPens(_beatGridOpacity));
                DrawGdiBookmarkLines(layer, _tempo, from, to);
                DrawNoteLinesArea(layer, grid, from, to);
                DrawNoteTailLinesArea(layer, grid, from, to);
                DrawTempoDynamic(layer);
            });
        }

        void DrawOverviewEffect(Graphics g)
        {
            if (!OverviewDrawing) return;
            DrawSvEffect(g, _progress, _overviewOpacity, ref _overviewSurface, delegate(Graphics layer) {
                if (_overviewOpacity < 1) DrawProgressStatic(layer);
                DrawProgressViewportFill(layer);
                DrawProgressDynamic(layer);
                DrawProgressViewportBorder(layer);
            });
        }
    }
}


