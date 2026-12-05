using System;
using System.Collections.Generic;
using System.Drawing;

namespace StutterPro
{
    internal partial class BeatmapPreview
    {
        bool _noteAlignmentVisible;
        double _noteAlignmentOpacity = 1;
        int _noteAlignmentRevision;
        readonly Dictionary<int, bool> _noteAlignmentCache = new Dictionary<int, bool>();
        SolidBrush _alignmentHeadBrush, _alignmentTailBrush;
        internal bool NoteAlignmentVisible { get { return _noteAlignmentVisible; } }
        internal double NoteAlignmentOpacity { get { return _noteAlignmentOpacity; } }
        internal void SetNoteAlignmentEffect(bool visible, double opacity)
        {
            opacity = ClampOpacity(opacity);
            if (_noteAlignmentVisible == visible && _noteAlignmentOpacity == opacity) return;
            _noteAlignmentVisible = visible;
            _noteAlignmentOpacity = opacity;
            unchecked { _noteAlignmentRevision++; }
            FirePreviewLayersChanged();
        }

        bool UnalignedEndpoint(double time)
        {
            if (!_notesHeadsVisible || !_noteAlignmentVisible || _noteAlignmentOpacity <= 0) return false;
            PreviewBeatTiming timing = CurrentBeatTiming();
            int ms = OsuChart.TruncateTime(time);
            bool aligned;
            if (!_noteAlignmentCache.TryGetValue(ms, out aligned))
            {
                aligned = timing.IsAligned(ms);
                _noteAlignmentCache[ms] = aligned;
            }
            return !aligned;
        }

        internal Color NoteAlignmentColor(double time, Color normal)
        {
            if (!UnalignedEndpoint(time)) return normal;
            return BlendNoteAlignment(normal, _noteAlignmentOpacity);
        }

        static Color BlendNoteAlignment(Color normal, double opacity)
        {
            // Keep the endpoint's own alpha; the child slider blends its yellow tint.
            return Color.FromArgb(normal.A, (int)Math.Round(normal.R + (255 - normal.R) * opacity),
                (int)Math.Round(normal.G + (255 - normal.G) * opacity), (int)Math.Round(normal.B * (1 - opacity)));
        }

        SolidBrush NoteEndpointBrush(double time, SolidBrush normal, bool tail)
        {
            if (!UnalignedEndpoint(time)) return normal;
            Color color = BlendNoteAlignment(normal.Color, _noteAlignmentOpacity);
            SolidBrush brush = tail ? _alignmentTailBrush : _alignmentHeadBrush;
            if (brush == null || brush.Color != color)
            {
                if (brush != null) brush.Dispose();
                brush = new SolidBrush(color);
                if (tail) _alignmentTailBrush = brush; else _alignmentHeadBrush = brush;
            }
            return brush;
        }

        void DisposeNoteAlignmentResources()
        {
            if (_alignmentHeadBrush != null) { _alignmentHeadBrush.Dispose(); _alignmentHeadBrush = null; }
            if (_alignmentTailBrush != null) { _alignmentTailBrush.Dispose(); _alignmentTailBrush = null; }
        }
    }
}
