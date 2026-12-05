using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        internal const float PreviewTextPixels = 11;
        internal const float PreviewClockPixels = 22;
        Font _previewLabelFont;
        float _previewTextPixels, _previewClockPixels;

        internal Font PreviewLabelFont { get { EnsurePlaybackFonts(); return _previewLabelFont; } }
        internal Font PreviewNumberFont { get { EnsurePlaybackFonts(); return _playbackSmallFont; } }

        float PreviewFontPixels(float designPixels)
        {
            GpuPreviewViewport viewport;
            if (!GpuPreviewViewport.TryCreate(ClientSize, out viewport)) return Math.Max(1, PreviewLayoutPixel(designPixels));
            return GpuTextAtlas.PixelSize(designPixels, viewport.TargetHeight) *
                viewport.ClientSize.Height / (float)viewport.TargetHeight;
        }

        internal void DrawPreviewText(Graphics graphics, string value, Rectangle area, Color ink,
            bool numeric, StringAlignment alignment)
        {
            if (area.Width <= 0 || area.Height <= 0 || string.IsNullOrEmpty(value)) return;
            GraphicsState state = graphics.Save();
            try
            {
                graphics.SetClip(area, CombineMode.Intersect);
                graphics.TextRenderingHint = TextRenderingHint.AntiAlias;
                using (var format = new StringFormat(StringFormat.GenericTypographic))
                using (var brush = new SolidBrush(ink))
                {
                    format.FormatFlags |= StringFormatFlags.NoWrap;
                    format.Trimming = StringTrimming.EllipsisCharacter;
                    format.Alignment = alignment;
                    format.LineAlignment = StringAlignment.Center;
                    graphics.DrawString(value, numeric ? PreviewNumberFont : PreviewLabelFont, brush, area, format);
                }
            }
            finally { graphics.Restore(state); }
        }
    }
}
