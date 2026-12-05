using System;
using System.Drawing;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal partial class BeatmapPreview
    {
        float _holdShorteningInNoteHeights;
        readonly PointF[] _noteHeadScratch = new PointF[4];

        internal void SetHoldShorteningEffect(bool visible, int value)
        {
            float shortening = visible ? 2f * Math.Max(0, Math.Min(100, value)) / 100f : 0f;
            if (_holdShorteningInNoteHeights == shortening) return;
            _holdShorteningInNoteHeights = shortening;
            FirePreviewLayersChanged();
        }

        float HoldShorteningPixels(float noteHeight)
        {
            return noteHeight * _holdShorteningInNoteHeights;
        }

        static bool ShortenVisualHold(float head, float shortening, ref float tail)
        {
            tail += shortening;
            return shortening == 0 || tail < head;
        }

        internal static PointF[] NoteHeadPolygon(float x, float bottom, float width, float height)
        {
            var points = new PointF[4];
            WriteNoteHeadPolygon(points, x, bottom, width, height);
            return points;
        }
        static void WriteNoteHeadPolygon(PointF[] points, float x, float bottom, float width, float height)
        {
            float inset = width * .15f;
            points[0] = new PointF(x + inset, bottom - height); points[1] = new PointF(x + width - inset, bottom - height);
            points[2] = new PointF(x + width, bottom); points[3] = new PointF(x, bottom);
        }

        internal static bool NoteHeadContains(RectangleF head, PointF point)
        {
            if (head.Width <= 0 || head.Height <= 0 || !head.Contains(point)) return false;
            float inset = head.Width * .15f * (head.Bottom - point.Y) / head.Height;
            return point.X >= head.Left + inset && point.X <= head.Right - inset;
        }

        internal static bool NoteHeadIntersects(RectangleF head, RectangleF area)
        {
            if (head.Width <= 0 || head.Height <= 0 || !head.IntersectsWith(area)) return false;
            float bottom = Math.Min(head.Bottom, area.Bottom);
            float inset = head.Width * .15f * (head.Bottom - bottom) / head.Height;
            return area.Left < head.Right - inset && area.Right > head.Left + inset;
        }

        void DrawNoteHead(Graphics graphics, Brush brush, float x, float bottom, float width, float height)
        {
            WriteNoteHeadPolygon(_noteHeadScratch, x, bottom, width, height);
            graphics.FillPolygon(brush, _noteHeadScratch);
        }

        void DrawGpuNoteHead(GpuPreviewViewport viewport, GpuMeshFrame mesh, float left, float bottom, float width, float height, uint color)
        {
            float inset = width * .15f;
            PointF a = viewport.ClientToRender(new PointF(left + inset, bottom - height));
            PointF b = viewport.ClientToRender(new PointF(left + width - inset, bottom - height));
            PointF c = viewport.ClientToRender(new PointF(left + width, bottom));
            PointF d = viewport.ClientToRender(new PointF(left, bottom));
            mesh.AddTriangle(a.X, a.Y, b.X, b.Y, c.X, c.Y, color);
            mesh.AddTriangle(a.X, a.Y, c.X, c.Y, d.X, d.Y, color);
        }
    }
}
