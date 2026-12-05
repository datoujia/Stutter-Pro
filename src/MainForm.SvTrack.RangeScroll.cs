using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        string _rangeScrollTrack = "";
        int _rangeScrollGrab;

        void PublishTrackDisplayScale(string trackId, TrackScaleUiState state)
        {
            _trackHeaderRevision++;
            SvTrackScale scale;
            if (_trackPositiveScales.ContainsKey(trackId) &&
                TryBuildTrackScale(trackId, state.Auto, state.Log, state.Factor, out scale, state.Pan))
                _preview.SetPatternTrackDisplayScale(trackId, scale);
            InvalidatePattern();
        }

        bool HasTrackRangeScrollbars()
        {
            Dictionary<string, TrackScaleUiState> states;
            BeatmapDoc doc = _owner.SvTrackCurrentBeatmap;
            if (doc != null && _trackScaleStatesByDoc.TryGetValue(doc, out states))
                foreach (TrackScaleUiState state in states.Values)
                    if (!state.Auto && state.Factor < 1) return true;
            return false;
        }

        bool TryGetTrackRangeScrollbar(PatternTrack track, out Rectangle row, out Rectangle rail, out Rectangle thumb)
        {
            row = rail = thumb = Rectangle.Empty;
            if (track == null || track.HeaderTitleRect.IsEmpty) return false;
            TrackScaleUiState state = GetTrackScaleState(_owner.SvTrackCurrentBeatmap, track.TrackId);
            if (state.Auto || state.Factor >= 1) return false;
            double min, max;
            return TryGetTrackScaleExtent(track.TrackId, out min, out max) &&
                SvTrackViewport.TryScrollbar(track.HeaderTitleRect, track.Rect.Bottom, _preview.PreviewLayoutPixel(2),
                    _preview.PreviewLayoutPixel(11), min, max, state.Log, state.Factor, state.Pan, out row, out rail, out thumb);
        }

        void DrawTrackRangeScrollbars(PreviewGeometrySnapshot geometry, Rectangle view, Action<Rectangle, Color> fill)
        {
            foreach (PatternTrack track in geometry.Tracks)
            {
                if (track.Rect.Right - _offset <= view.Left || track.Rect.Left - _offset >= view.Right) continue;
                Rectangle row, rail, thumb;
                if (!TryGetTrackRangeScrollbar(track, out row, out rail, out thumb)) continue;
                row.Offset(-_offset, 0);
                rail.Offset(-_offset, 0);
                thumb.Offset(-_offset, 0);
                if (_selectedTrackIds.Contains(track.TrackId))
                    row.Inflate(-_preview.PreviewLayoutPixel(1), 0);
                fill(Rectangle.Intersect(row, view), BeatmapPreview.PatternStageColor);
                fill(Rectangle.Intersect(rail, view), BeatmapPreview.PatternHiddenTrackColor);
                fill(Rectangle.Intersect(thumb, view), BeatmapPreview.PatternMutedTextColor);
            }
        }

        bool HandleTrackRangeWheel(PreviewGeometrySnapshot geometry, Point point, int delta)
        {
            if (!geometry.PatternRect.Contains(point)) return false;
            Point content = new Point(point.X + _offset, point.Y);
            PatternTrack track = geometry.TrackAtContent(content);
            Rectangle row, rail, thumb;
            if (!TryGetTrackRangeScrollbar(track, out row, out rail, out thumb) || !row.Contains(content)) return false;
            TrackScaleUiState state = GetTrackScaleState(_owner.SvTrackCurrentBeatmap, track.TrackId);
            SetTrackRangePan(track.TrackId, state.Pan - delta / 120.0 * 0.1);
            return true;
        }

        bool HandleTrackRangeDrag(PreviewGeometrySnapshot geometry, PreviewPatternPointerEvent e)
        {
            if (e.Kind == PreviewPatternPointerKind.CaptureChanged || geometry == null)
            {
                _rangeScrollTrack = "";
                return false;
            }
            Point content = new Point(e.Location.X + _offset, e.Location.Y);
            Rectangle row, rail, thumb;
            if (_rangeScrollTrack.Length != 0)
            {
                int index = _preview.PatternBarTrackIndex(geometry, _rangeScrollTrack);
                if ((e.Kind == PreviewPatternPointerKind.Move || e.Kind == PreviewPatternPointerKind.Up) &&
                    index >= 0 && index < geometry.Tracks.Length &&
                    TryGetTrackRangeScrollbar(geometry.Tracks[index], out row, out rail, out thumb))
                    SetTrackRangePan(_rangeScrollTrack, (content.X - _rangeScrollGrab - rail.Left) / (double)(rail.Width - thumb.Width));
                if (e.Kind == PreviewPatternPointerKind.Up) _rangeScrollTrack = "";
                return true;
            }
            if (e.Kind != PreviewPatternPointerKind.Down || e.Buttons != MouseButtons.Left ||
                !geometry.PatternRect.Contains(e.Location) || _draggingBar || _creatingBar || BrushActive || _headerDragActive)
                return false;
            PatternTrack track = geometry.TrackAtContent(content);
            if (!TryGetTrackRangeScrollbar(track, out row, out rail, out thumb) || !row.Contains(content)) return false;
            _rangeScrollTrack = track.TrackId;
            _rangeScrollGrab = thumb.Contains(content) ? content.X - thumb.Left : thumb.Width / 2;
            if (!thumb.Contains(content))
                SetTrackRangePan(track.TrackId, (content.X - _rangeScrollGrab - rail.Left) / (double)(rail.Width - thumb.Width));
            ClearHeaderHoverStateForHost();
            HideTip();
            return true;
        }

        void SetTrackRangePan(string trackId, double value)
        {
            TrackScaleUiState state = GetTrackScaleState(_owner.SvTrackCurrentBeatmap, trackId);
            value = Math.Max(0, Math.Min(1, value));
            if (state.Pan == value) return;
            state.Pan = value;
            PublishTrackDisplayScale(trackId, state);
        }
    }
}
