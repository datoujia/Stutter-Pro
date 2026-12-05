using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using StutterPro.GpuPreview;

namespace StutterPro
{
    internal enum PreviewControlGlyphKind { Drag, Linear, Log }

    // The same normalized strokes feed GDI and GPU. Hit rectangles stay with
    // their owners; an icon never creates a second interpretation of a button.
    internal static class PreviewControlGlyph
    {
        static readonly PointF[][] Drag = {
            new[] { new PointF(.18f,.27f), new PointF(.82f,.27f) },
            new[] { new PointF(.18f,.50f), new PointF(.82f,.50f) },
            new[] { new PointF(.18f,.73f), new PointF(.82f,.73f) }
        };
        static readonly PointF[][] Linear = { new[] { new PointF(.20f,.76f), new PointF(.80f,.24f) } };
        static readonly PointF[][] Log = { new[] {
            new PointF(.20f,.76f), new PointF(.25f,.53f), new PointF(.34f,.38f),
            new PointF(.47f,.29f), new PointF(.63f,.24f), new PointF(.80f,.21f)
        } };

        internal static RectangleF Fit(RectangleF button, float unit)
        {
            float size = Math.Max(0, Math.Min(14 * unit, Math.Min(button.Width, button.Height) - 2 * unit));
            return new RectangleF(button.X + (button.Width - size) / 2, button.Y + (button.Height - size) / 2, size, size);
        }

        static PointF At(RectangleF rect, PointF point)
        { return new PointF(rect.X + point.X * rect.Width, rect.Y + point.Y * rect.Height); }

        static PointF[][] Paths(PreviewControlGlyphKind kind)
        { return kind == PreviewControlGlyphKind.Drag ? Drag : kind == PreviewControlGlyphKind.Log ? Log : Linear; }

        internal static void Draw(Graphics graphics, RectangleF button, PreviewControlGlyphKind kind, float unit, Color ink)
        {
            RectangleF bounds = Fit(button, unit);
            if (bounds.Width <= 0) return;
            GraphicsState state = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var pen = new Pen(ink, Math.Max(.75f, 1.25f * unit)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    foreach (PointF[] path in Paths(kind))
                        for (int i = 1; i < path.Length; i++)
                            graphics.DrawLine(pen, At(bounds, path[i - 1]), At(bounds, path[i]));
                }
            }
            finally { graphics.Restore(state); }
        }

        internal static void DrawGpu(GpuPreviewViewport viewport, GpuMeshFrame mesh, RectangleF button,
            PreviewControlGlyphKind kind, float unit, Color ink)
        {
            RectangleF bounds = Fit(button, unit);
            if (bounds.Width <= 0) return;
            uint packed = (uint)(ink.R | ink.G << 8 | ink.B << 16 | ink.A << 24);
            float width = Math.Max(.75f, 1.25f * unit) * viewport.TargetHeight / Math.Max(1, viewport.ClientSize.Height);
            foreach (PointF[] path in Paths(kind))
                for (int i = 1; i < path.Length; i++)
                {
                    PointF a = viewport.ClientToRender(At(bounds, path[i - 1]));
                    PointF b = viewport.ClientToRender(At(bounds, path[i]));
                    mesh.AddLine(a.X, a.Y, b.X, b.Y, width, packed);
                }
        }
    }
}
