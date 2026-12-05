using System.Drawing;
using System.Drawing.Drawing2D;

namespace StutterPro
{
    // A small outline icon, not a font character. GDI and the GPU coverage atlas
    // both rasterize this path at their final pixel size.
    internal static class BookmarkGlyph
    {
        internal static readonly System.Action<Graphics, RectangleF>[] Coverage = {
            DrawPrevious, DrawAdd, DrawRemove, DrawNext
        };

        static void DrawPrevious(Graphics graphics, RectangleF bounds) { Draw(graphics, bounds, 0, false, Color.White); }
        static void DrawAdd(Graphics graphics, RectangleF bounds) { Draw(graphics, bounds, 1, false, Color.White); }
        static void DrawRemove(Graphics graphics, RectangleF bounds) { Draw(graphics, bounds, 1, true, Color.White); }
        static void DrawNext(Graphics graphics, RectangleF bounds) { Draw(graphics, bounds, 2, false, Color.White); }

        internal static void Draw(Graphics graphics, RectangleF button, int action, bool remove, Color ink)
        {
            float unit = System.Math.Min(button.Width, button.Height) / 24f;
            if (unit <= 0) return;
            float left = button.Left + (button.Width - 24 * unit) / 2;
            float top = button.Top + (button.Height - 24 * unit) / 2;
            GraphicsState state = graphics.Save();
            try
            {
                graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var path = new GraphicsPath())
                using (var pen = new Pen(ink, System.Math.Max(.8f, 1.5f * unit)))
                {
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    if (action != 1)
                    {
                        float side = action == 0 ? 14 : 10;
                        float point = action == 0 ? 9 : 15;
                        path.AddLines(new[] { At(left, top, unit, side, 7), At(left, top, unit, point, 12),
                            At(left, top, unit, side, 17) });
                    }
                    else
                    {
                        path.AddPolygon(new[] { At(left, top, unit, 7, 5), At(left, top, unit, 17, 5),
                            At(left, top, unit, 17, 19), At(left, top, unit, 12, 15.5f), At(left, top, unit, 7, 19) });
                        path.StartFigure();
                        path.AddLine(At(left, top, unit, 9.5f, 10), At(left, top, unit, 14.5f, 10));
                        if (!remove)
                        {
                            path.StartFigure();
                            path.AddLine(At(left, top, unit, 12, 7.5f), At(left, top, unit, 12, 12.5f));
                        }
                    }
                    graphics.DrawPath(pen, path);
                }
            }
            finally { graphics.Restore(state); }
        }

        static PointF At(float left, float top, float unit, float x, float y)
        { return new PointF(left + x * unit, top + y * unit); }
    }
}
