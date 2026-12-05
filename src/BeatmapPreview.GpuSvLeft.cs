using System;
using System.Collections.Generic;
using System.Drawing;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        const int MaximumGpuSvSteps = 8192;

        struct GpuSvStep
        {
            internal readonly float X, Bottom, Top;
            internal readonly bool Reset;
            internal GpuSvStep(float x, float bottom, float top, bool reset = false)
            { X = x; Bottom = bottom; Top = top; Reset = reset; }
        }

        List<GpuSvStep> _gpuSvLeftSteps;
        internal long GpuSvLeftProjectionCount { get; private set; }

        void DrawGpuSvLeft(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            if (!LeftSvDrawing || !_has || _chart == null || _tempo.Width < 2 || _tempo.Height < 2) return;
            Rectangle previous = mesh.Clip;
            Rectangle clip = Rectangle.Intersect(previous, GpuRegionRenderClip(viewport, _tempo));
            if (clip.Width <= 0 || clip.Height <= 0) return;
            double from = TimeAtY(_tempo.Bottom), to = TimeAtY(_tempo.Top);
            if (!(to > from)) return;
            EnsureLeftTrackScales();

            bool grouped = _leftSvOpacity < 1;
            if (grouped) mesh.BeginLayer(clip, (float)_leftSvOpacity);
            mesh.SetClip(clip);
            try
            {
                GpuSvLeftProjectionCount++;
                GpuChromeRect(viewport, mesh, _tempo, BackgroundSurfaceColor(CStage));
                GpuChromeBorder(viewport, mesh, _tempo, PreviewLayoutPixel(1f), CStageEdge);
                if (FilterToolActive)
                {
                    DrawGpuRegionGrid(viewport, mesh, _redColumn, from, to);
                    DrawGpuBookmarkLines(viewport, mesh, _greenColumn, from, to);
                }
                else DrawGpuRegionGrid(viewport, mesh, _tempo, from, to);
                if (_gpuSvLeftSteps == null) _gpuSvLeftSteps = new List<GpuSvStep>();

                mesh.SetClip(Rectangle.Intersect(clip, GpuRegionRenderClip(viewport, _redColumn)));
                DrawGpuRedSv(viewport, mesh, from, to);
                mesh.SetClip(Rectangle.Intersect(clip, GpuRegionRenderClip(viewport, _greenColumn)));
                DrawGpuFinalSv(viewport, mesh, text, from, to);
                Rectangle output = ReverseToolActive || FilterToolActive || _filterRanges.Count > 0 ? OutputRangeBody() : Rectangle.Empty;
                if (FilterToolActive)
                {
                    mesh.SetClip(Rectangle.Intersect(clip, GpuRegionRenderClip(viewport, output)));
                    DrawFilterMarkers(output, delegate(RectangleF rect, Color ink) { GpuChromeRect(viewport, mesh, rect, ink); });
                }
                mesh.SetClip(clip);
                DrawGpuSvRanges(viewport, mesh, output, SvRangeTrack.Output);
                DrawGpuLeftTrackChrome(viewport, mesh, text);
            }
            finally
            {
                if (grouped) mesh.EndLayer();
                else mesh.SetClip(previous);
            }
        }

        // Shared by the SV regions. Geometry is still in production client pixels;
        // round each transformed edge once so adjoining columns never overlap.
        static Rectangle GpuRegionRenderClip(GpuPreviewViewport viewport, Rectangle area)
        {
            PointF a = viewport.ClientToRender(new PointF(area.Left, area.Top));
            PointF b = viewport.ClientToRender(new PointF(area.Right, area.Bottom));
            return Rectangle.FromLTRB((int)Math.Round(a.X), (int)Math.Round(a.Y), (int)Math.Round(b.X), (int)Math.Round(b.Y));
        }

        void DrawGpuRedSv(GpuPreviewViewport viewport, GpuMeshFrame mesh, double from, double to)
        {
            Rectangle column = _redColumn;
            List<OsuTimingPoint> reds = _chart.UninheritedPoints;
            if (reds.Count == 0 || column.Width < 4 || column.Height < 4 || mesh.Clip.IsEmpty) return;

            int start = Math.Max(0, GpuRedTimeBound(reds, from, true) - 1);
            int end = GpuRedTimeBound(reds, to, true);
            int stride = GpuSvStepStride(end - start);
            _gpuSvLeftSteps.Clear();
            for (int i = start; i < end;)
            {
                int next = NextGpuSvStep(i, end, stride);
                double redTime = reds[i].TimeExact;
                int nextRed = next < end ? next : i + 1;
                double stop = nextRed < reds.Count ? reds[nextRed].TimeExact : (_last > redTime ? _last : to + 1);
                double visibleStart = Math.Max(from, redTime), visibleEnd = Math.Min(to, stop);
                if (visibleEnd > visibleStart)
                    _gpuSvLeftSteps.Add(new GpuSvStep(LeftTrackX(0, reds[i].Bpm, column), YOf(visibleStart), YOf(visibleEnd)));
                i = next;
            }

            DrawGpuSvFill(viewport, mesh, column.Right, PackGpuColor(WithLayerOpacity(CTempoRed, .20)));
            uint ink = PackGpuColor(CTempoRed);
            DrawGpuSvOutline(viewport, mesh, PreviewLayoutPixel(1.5f), ink);
            for (int i = GpuRedTimeBound(reds, from, false); i < end; i = NextGpuSvStep(i, end, stride))
            {
                float y = YOf(reds[i].TimeExact);
                GpuSvStroke(viewport, mesh, LeftTrackX(0, reds[i].Bpm, column), y, column.Right, y, PreviewLayoutPixel(1f), ink);
            }
            if (LeftReferenceInRange(0, _leftReferenceBpm))
                DrawGpuSvReference(viewport, mesh, LeftTrackX(0, _leftReferenceBpm, column), column.Top, column.Bottom,
                    PackGpuColor(Color.FromArgb(220, CTempoRed)), true);
        }

        void DrawGpuFinalSv(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text, double from, double to)
        {
            Rectangle column = _greenColumn;
            if (column.Width < 2 || column.Height < 2 || mesh.Clip.IsEmpty) return;
            if (_svFinalResult == null)
            {
                if (SvFinalShowsFailureStatus)
                    GpuChromeLabel(viewport, mesh, text, column, L.T("合成失败", "SV error"), 11f, CDisabled, GpuTextStyle.Regular, true);
                return;
            }

            // Production composition already owns a read-only, ordered list with
            // the final event at each exact time. Consume it directly, avoiding a
            // second sort or allocation of synthetic boundary objects per paint.
            IList<CompositeEvent> events = _svFinalPreview.EffectiveEvents;
            int start = GpuFinalTimeBound(events, from), end = GpuFinalTimeBound(events, to);
            int stride = GpuSvStepStride(end - start);
            int x = LeftTrackX(1, start == 0 ? 1 : events[start - 1].Sv, column);
            bool reset = start > 0 && events[start - 1].Kind == CompositeEventKind.BaseRed;
            float y = YOf(from);
            _gpuSvLeftSteps.Clear();
            for (int i = start; i < end; i = NextGpuSvStep(i, end, stride))
            {
                CompositeEvent current = events[i];
                float nextY = YOf(current.TimeMs);
                _gpuSvLeftSteps.Add(new GpuSvStep(x, y, nextY, reset));
                y = nextY;
                x = LeftTrackX(1, current.Sv, column);
                reset = current.Kind == CompositeEventKind.BaseRed;
            }
            _gpuSvLeftSteps.Add(new GpuSvStep(x, y, YOf(to), reset));

            uint ink = PackGpuColor(CTempoGreen);
            DrawGpuSvFill(viewport, mesh, column.Left, PackGpuColor(WithLayerOpacity(CTempoGreen, .20)));
            if (LeftReferenceInRange(1, 1))
                DrawGpuSvReference(viewport, mesh, LeftTrackX(1, 1, column), column.Top + PreviewLayoutPixel(1f),
                    column.Bottom - PreviewLayoutPixel(2f), ink, false);
            DrawGpuSvOutline(viewport, mesh, PreviewLayoutPixel(1.5f), ink);
        }

        void DrawGpuSvFill(GpuPreviewViewport viewport, GpuMeshFrame mesh, int axis, uint ink)
        {
            for (int i = 0; i < _gpuSvLeftSteps.Count; i++)
            {
                GpuSvStep step = _gpuSvLeftSteps[i];
                GpuNoteBox(viewport, mesh, Math.Min(axis, step.X), step.Top, Math.Max(axis, step.X), step.Bottom, ink);
            }
        }

        void DrawGpuSvOutline(GpuPreviewViewport viewport, GpuMeshFrame mesh, float width, uint ink)
        {
            for (int i = 0; i < _gpuSvLeftSteps.Count; i++)
            {
                GpuSvStep step = _gpuSvLeftSteps[i];
                uint stepInk = step.Reset ? PackGpuColor(CTempoRed) : ink;
                if (i > 0)
                {
                    float before = _gpuSvLeftSteps[i - 1].X;
                    float tick = step.Reset && before == step.X ? PreviewLayoutPixel(3f) : 0;
                    GpuSvStroke(viewport, mesh, before - tick, step.Bottom, step.X + tick, step.Bottom, width, stepInk);
                }
                GpuSvStroke(viewport, mesh, step.X, step.Top, step.X, step.Bottom, width, stepInk);
            }
        }

        void DrawGpuSvReference(GpuPreviewViewport viewport, GpuMeshFrame mesh, int x, float top, float bottom, uint ink, bool dot)
        {
            float width = PreviewLayoutPixel(1f), period = (dot ? 6 : 4) * width;
            for (float y = top; y < bottom; y += period)
            {
                GpuSvStroke(viewport, mesh, x, y, x, Math.Min(y + 3 * width, bottom), width, ink);
                if (dot && y + 4 * width < bottom)
                    GpuSvStroke(viewport, mesh, x, y + 4 * width, x, Math.Min(y + 5 * width, bottom), width, ink);
            }
        }

        static void GpuSvStroke(GpuPreviewViewport viewport, GpuMeshFrame mesh, float x0, float y0, float x1, float y1, float width, uint ink)
        {
            float half = width / 2;
            if (x0 != x1) GpuNoteBox(viewport, mesh, Math.Min(x0, x1), y0 - half, Math.Max(x0, x1), y0 + half, ink);
            else if (y0 != y1) GpuNoteBox(viewport, mesh, x0 - half, Math.Min(y0, y1), x0 + half, Math.Max(y0, y1), ink);
        }

        static int GpuRedTimeBound(List<OsuTimingPoint> points, double time, bool afterEqual)
        {
            int lo = 0, hi = points.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                double at = points[mid].TimeExact;
                if (at < time || (afterEqual && at == time)) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        static int GpuFinalTimeBound(IList<CompositeEvent> events, double time)
        {
            int lo = 0, hi = events.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (events[mid].TimeMs <= time) lo = mid + 1; else hi = mid;
            }
            return lo;
        }

        // Normal windows render every event. Exceptionally dense windows sample in
        // source order and always include the last state instead of growing buffers
        // or abandoning the visible end of the curve.
        static int GpuSvStepStride(int count) { return count <= MaximumGpuSvSteps ? 1 : 1 + (count - 1) / MaximumGpuSvSteps; }
        static int NextGpuSvStep(int current, int end, int stride)
        {
            return current >= end - 1 ? end : current + Math.Min(stride, end - 1 - current);
        }
    }
}
