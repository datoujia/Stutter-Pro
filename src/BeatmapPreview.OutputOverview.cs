using System;
using System.Drawing;

namespace StutterPro
{
    internal partial class BeatmapPreview
    {
        int _outputOverviewRevision;
        void InvalidateOutputOverview()
        {
            unchecked { _outputOverviewRevision++; }
            if (!_progress.IsEmpty) Invalidate(_progress);
        }

        void DrawOutputOverviewMarkers(Graphics graphics, Rectangle rect)
        {
            if (_svFinalPreview == null) return;
            foreach (CompositeEvent item in _svFinalPreview.EffectiveEvents)
            {
                if (!item.IsLine) continue;
                float y = ProgressY(item.TimeMs);
                if (y < rect.Top || y >= rect.Bottom) continue;
                graphics.DrawLine(_progressGreenPen, rect.Left + 1, y, rect.Right - 2, y);
            }
        }

        void FillOutputOverviewAlpha(byte[] rows, Rectangle progress)
        {
            if (_svFinalPreview == null) return;
            foreach (CompositeEvent item in _svFinalPreview.EffectiveEvents)
            {
                if (!item.IsLine) continue;
                int row = (int)ProgressY(item.TimeMs) - progress.Top;
                if (row < 0 || row >= rows.Length) continue;
                rows[row] = (byte)(255 - ((255 - rows[row]) * 55 + 127) / 255);
            }
        }
    }
}
