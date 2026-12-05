using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        struct FilterTimingMarker
        {
            internal double Time;
            internal bool Red, Green;
        }

        static readonly Color ReverseRangeInk = Color.FromArgb(255, 122, 182);
        static readonly Color FilterRangeInk = Color.FromArgb(135, 207, 255);
        static readonly FilterTimingMarker[] NoFilterMarkers = new FilterTimingMarker[0];
        OsuChart _markerChart;
        CompositeResult _markerOutput;
        FilterTimingMarker[] _filterMarkers;

        void InvalidateFilterTimingMarkers()
        {
            _markerChart = null;
            _markerOutput = null;
            _filterMarkers = null;
        }

        FilterTimingMarker[] GetFilterTimingMarkers()
        {
            if (_chart == null) return NoFilterMarkers;
            if (_filterMarkers != null && ReferenceEquals(_markerChart, _chart) && ReferenceEquals(_markerOutput, _svFinalResult))
                return _filterMarkers;
            _markerChart = _chart;
            _markerOutput = _svFinalResult;
            IList<OsuTimingPoint> reds = PreviewDistanceMap.ExactRedOrder(_chart.UninheritedPoints);
            IList<CompositeEvent> output = _svFinalResult == null ? null : _svFinalResult.EffectiveEvents;
            var markers = new List<FilterTimingMarker>();
            int r = 0, g = 0, greenCount = output == null ? 0 : output.Count;
            while (r < reds.Count || g < greenCount)
            {
                while (g < greenCount && !output[g].IsLine) g++;
                if (r >= reds.Count && g >= greenCount) break;
                double redTime = r < reds.Count ? reds[r].TimeExact : double.PositiveInfinity;
                double greenTime = g < greenCount ? output[g].TimeMs : double.PositiveInfinity;
                double time = Math.Min(redTime, greenTime);
                markers.Add(new FilterTimingMarker { Time = time, Red = redTime == time, Green = greenTime == time });
                while (r < reds.Count && reds[r].TimeExact == time) r++;
                while (g < greenCount && output[g].TimeMs == time) g++;
            }
            _filterMarkers = markers.ToArray();
            return _filterMarkers;
        }

        static int FilterMarkerBound(FilterTimingMarker[] markers, double time)
        {
            int lo = 0, hi = markers.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (markers[mid].Time < time) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        void DrawFilterMarkers(Rectangle body, Action<RectangleF, Color> fill)
        {
            if (body.Width < 2 || body.Height < 2) return;
            FilterTimingMarker[] markers = GetFilterTimingMarkers();
            int start = FilterMarkerBound(markers, TimeAtY(body.Bottom + 1));
            int end = FilterMarkerBound(markers, TimeAtY(body.Top - 1));
            int stride = GpuSvStepStride(end - start);
            float width = SubdivisionLineWidthPx, half = width / 2;
            for (int i = start; i < end; i = NextGpuSvStep(i, end, stride))
            {
                FilterTimingMarker marker = markers[i];
                float y = (float)Math.Round(YOf(marker.Time)) + PreviewLayoutPixel(.5f);
                if (marker.Red)
                    fill(new RectangleF(body.Left, y - (marker.Green ? width : half), body.Width, width), CTempoRed);
                if (marker.Green)
                    fill(new RectangleF(body.Left, y - (marker.Red ? 0 : half), body.Width, width), CTempoGreen);
            }
        }

        void DrawSvRanges(Rectangle body, SvRangeTrack track, Action<RectangleF, Color> fill, Action<float, float, float, Color> dot)
        {
            if (body.Width < 2 || body.Height < 2) return;
            RangeDrag drag = _svRangeDrag;
            bool draft = drag != null && drag.Moved && drag.Track == track;
            if (draft) ProjectSvRangeDrag(drag);
            double visibleStart = TimeAtY(body.Bottom), visibleEnd = TimeAtY(body.Top);
            if (track == SvRangeTrack.Output)
            {
                int lo = 0, hi = _filterRanges.Count;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (_filterRanges[mid].EndMs < visibleStart) lo = mid + 1; else hi = mid;
                }
                for (int i = lo; i < _filterRanges.Count && _filterRanges[i].StartMs <= visibleEnd; i++)
                {
                    SvFilterData filter = _filterRanges[i];
                    if ((draft && FilterToolActive && drag.Id == filter.Id) || _svRangeEditorId == filter.Id) continue;
                    PaintSvRange(body, filter.StartMs, filter.EndMs, FilterRangeInk, FilterToolActive ? 1 : .70,
                        FilterToolActive && filter.Id == _selectedFilterRange, fill, dot);
                }
                if (FilterToolActive && _svRangeEditorId.Length > 0 && (!draft || drag.Id != _svRangeEditorId))
                    PaintSvRange(body, _svRangeEditorStart, _svRangeEditorEnd, FilterRangeInk, 1, true, fill, dot);
            }
            if (ReverseToolActive)
            {
                foreach (ReverseRange range in _reverseRanges)
                {
                    if (range.Track != track || (draft && drag.Id == range.Id)) continue;
                    double start = range.Start, end = range.End;
                    ReadRangeDraft(range.Id, ref start, ref end);
                    if (end < visibleStart || start > visibleEnd) continue;
                    PaintSvRange(body, start, end, ReverseRangeInk, 1, range.Id == _selectedReverseRange, fill, dot);
                }
            }
            if (draft)
                PaintSvRange(body, drag.Start, drag.End, FilterToolActive ? FilterRangeInk : ReverseRangeInk, 1, true, fill, dot);
        }

        void PaintSvRange(Rectangle body, double start, double end, Color ink, double opacity, bool selected,
            Action<RectangleF, Color> fill, Action<float, float, float, Color> dot)
        {
            if (!(end > start)) return;
            float top = YOf(end), bottom = YOf(start), width = PreviewLayoutPixel(1f);
            float visibleTop = Math.Max(body.Top, top), visibleBottom = Math.Min(body.Bottom, bottom);
            if (visibleBottom <= visibleTop) return;
            float left = body.Left + width, right = body.Right - width;
            if (right <= left) return;
            fill(RectangleF.FromLTRB(left, visibleTop, right, visibleBottom), WithLayerOpacity(ink, .25 * opacity));
            Color stroke = WithLayerOpacity(ink, opacity);
            fill(RectangleF.FromLTRB(left, visibleTop, left + width, visibleBottom), stroke);
            fill(RectangleF.FromLTRB(right - width, visibleTop, right, visibleBottom), stroke);
            if (top >= body.Top) fill(new RectangleF(left, top, right - left, width), stroke);
            if (bottom < body.Bottom) fill(new RectangleF(left, bottom - width, right - left, width), stroke);
            if (!selected) return;
            float center = (left + right) / 2, radius = PreviewLayoutPixel(4f);
            if (top >= body.Top) dot(center, top, radius, stroke);
            if (bottom < body.Bottom) dot(center, bottom, radius, stroke);
        }

        internal void DrawGdiSvRanges(Graphics g, Rectangle body, SvRangeTrack track)
        {
            if (body.IsEmpty || (track == SvRangeTrack.Osu && !ReverseToolActive) ||
                (!ReverseToolActive && !FilterToolActive && _filterRanges.Count == 0)) return;
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(body, CombineMode.Intersect);
                using (var brush = new SolidBrush(Color.White))
                {
                    DrawSvRanges(body, track, delegate(RectangleF rect, Color color) { brush.Color = color; g.FillRectangle(brush, rect); },
                        delegate(float x, float y, float radius, Color color)
                        { brush.Color = color; g.FillEllipse(brush, x - radius, y - radius, radius * 2, radius * 2); });
                }
            }
            finally { g.Restore(state); }
        }

        void DrawGdiOutputRangeTools(Graphics g)
        {
            if (!ReverseToolActive && !FilterToolActive && _filterRanges.Count == 0) return;
            Rectangle output = OutputRangeBody();
            if (FilterToolActive && !output.IsEmpty)
                using (var brush = new SolidBrush(Color.White))
                {
                    GraphicsState state = g.Save();
                    try
                    {
                        g.SetClip(output, CombineMode.Intersect);
                        DrawFilterMarkers(output, delegate(RectangleF rect, Color ink) { brush.Color = ink; g.FillRectangle(brush, rect); });
                    }
                    finally { g.Restore(state); }
                }
            DrawGdiSvRanges(g, output, SvRangeTrack.Output);
        }

        internal void DrawGpuSvRanges(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle body, SvRangeTrack track)
        {
            if (body.IsEmpty || (track == SvRangeTrack.Osu && !ReverseToolActive) ||
                (!ReverseToolActive && !FilterToolActive && _filterRanges.Count == 0)) return;
            Rectangle clip = mesh.Clip;
            mesh.SetClip(Rectangle.Intersect(clip, GpuRegionRenderClip(viewport, body)));
            try
            {
                DrawSvRanges(body, track, delegate(RectangleF rect, Color color) { GpuChromeRect(viewport, mesh, rect, color); },
                    delegate(float x, float y, float radius, Color color) { GpuChromeDot(viewport, mesh, x, y, radius, color); });
            }
            finally { mesh.SetClip(clip); }
        }
    }
}
