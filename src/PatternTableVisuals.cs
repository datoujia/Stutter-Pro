using System;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    // Shared by the pattern and mapping tables, without changing other inline editors.
    internal static class PatternTableVisuals
    {
        internal static readonly TextFormatFlags CenteredText = TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix |
            TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;

        internal static void DrawHeader(Graphics g, Rectangle bounds, string title)
        {
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            using (var brush = new SolidBrush(Ui.CardBg)) g.FillRectangle(brush, bounds);
            // Adjacent cells share one edge rather than drawing a doubled bevel.
            using (var pen = new Pen(Ui.Border))
            {
                g.DrawLine(pen, bounds.Left, bounds.Top, bounds.Right - 1, bounds.Top);
                g.DrawLine(pen, bounds.Left, bounds.Bottom - 1, bounds.Right - 1, bounds.Bottom - 1);
                g.DrawLine(pen, bounds.Right - 1, bounds.Top, bounds.Right - 1, bounds.Bottom - 1);
                if (bounds.Left == 0) g.DrawLine(pen, 0, bounds.Top, 0, bounds.Bottom - 1);
            }
            Rectangle text = Rectangle.Inflate(bounds, -Ui.S(3), -1);
            if (text.Width > 0 && text.Height > 0)
                TextRenderer.DrawText(g, title ?? "", InputStyle.BoxFont, text, Ui.Subtle,
                    CenteredText | TextFormatFlags.EndEllipsis);
        }

        internal static Rectangle NumberArea(Rectangle cell)
        {
            // Keep six length decimals readable at the same 9pt used for exact input.
            int width = Math.Max(cell.Width / 3, Ui.S(64));
            width = Math.Min(width, Math.Max(1, cell.Width - Ui.S(32)));
            return new Rectangle(cell.Left, cell.Top, width, cell.Height);
        }

        internal static Rectangle EditorBounds(Rectangle value)
        {
            int inset = Math.Min(Ui.S(2), Math.Max(0, (value.Width - 1) / 2));
            // This borderless data-cell editor uses the same line box as the painted value.
            int height = Math.Min(InputStyle.BoxHeight, InputStyle.BoxFont.Height + 1);
            height = Math.Max(1, Math.Min(height, value.Height - 2));
            return new Rectangle(value.Left + inset, value.Top + (value.Height - height) / 2,
                Math.Max(1, value.Width - inset * 2), height);
        }

        internal static void DrawNumber(Graphics g, string text, Rectangle value, Color ink)
        {
            TextRenderer.DrawText(g, text ?? "", InputStyle.BoxFont, value, ink, CenteredText);
        }

        internal static void DrawTime(Graphics g, string text, Rectangle cell, Color ink)
        {
            TextRenderer.DrawText(g, text ?? "", InputStyle.BoxFont, cell, ink,
                CenteredText | TextFormatFlags.EndEllipsis);
        }
    }
}
