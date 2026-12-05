using System;
using System.Collections.Generic;
using System.Drawing;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        const int MaximumGpuGridLines = 8192;
        const int MaximumGpuFrameNotes = 8192;
        const int MaximumGpuTailDots = 8192;
        int _gpuGridGeneration = -1, _gpuGridDivisor;
        double _gpuGridFrom, _gpuGridTo, _gpuMinBeatLength;
        List<GridLine> _gpuGrid;
        int _gpuHoldGeneration = -1, _gpuHoldLeaf;
        int[] _gpuHoldIndices, _gpuHoldMaxEnd;

        internal int GpuGridCacheBuildCount { get; private set; }

        void DrawGpuNoteStage(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            if (_stage.Width < 2 || StageGeometryTooSmall) return;
            PointF start = viewport.ClientToRender(new PointF(_stage.Left, _stage.Top));
            PointF end = viewport.ClientToRender(new PointF(_stage.Right, _stage.Bottom));
            mesh.SetClip((int)Math.Round(start.X), (int)Math.Round(start.Y), (int)Math.Round(end.X), (int)Math.Round(end.Y));

            float left = _stage.Left, top = _stage.Top, right = _stage.Right, bottom = _stage.Bottom;
            float edge = PreviewLayoutPixel(1f);
            GpuNoteBox(viewport, mesh, left, top, right, bottom, PackGpuColor(BackgroundSurfaceColor(CStage)));
            GpuNoteBox(viewport, mesh, left, _judgeY, right, bottom, PackGpuColor(CPastShade));
            // As in the GDI stage, the judge is behind grid lines and Notes. Its top
            // touches the grid line's bottom edge, leaving the Note head above it.
            GpuNoteBox(viewport, mesh, left + edge, JudgeLineTop, right - edge,
                JudgeLineTop + JudgeLineThickness, PackGpuColor(CJudge));

            DrawGpuRegionGrid(viewport, mesh, _stage, TimeAtY(bottom), TimeAtY(top));
            DrawGpuHitObjects(viewport, mesh);
            DrawAverageSpeedGpu(viewport, mesh, text);
            DrawNoteEditorOverlayGpu(viewport, mesh);
            Rectangle cover = BottomCoverBounds();
            if (!cover.IsEmpty)
                GpuNoteBox(viewport, mesh, cover.Left, cover.Top, cover.Right, cover.Bottom, PackGpuColor(_bottomCoverColor));

            uint border = PackGpuColor(CStageEdge);
            GpuNoteBox(viewport, mesh, left, top, right, top + edge, border);
            GpuNoteBox(viewport, mesh, left, bottom - edge, right, bottom, border);
            GpuNoteBox(viewport, mesh, left, top + edge, left + edge, bottom - edge, border);
            GpuNoteBox(viewport, mesh, right - edge, top + edge, right, bottom - edge, border);
            mesh.ResetClip();
        }

        // The caller sets the mesh clip to the destination region. All regions use
        // the same judge-time mapping, grid cache, and marker visibility/opacity.
        void DrawGpuRegionGrid(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle area, double from, double to)
        {
            if (StageGeometryTooSmall || area.Width < 2 || area.Height < 2 || !(to > from)) return;
            DrawGpuBeatGrid(viewport, mesh, area, from - 1, to + 1);
            DrawGpuBookmarkLines(viewport, mesh, area, from, to);
            if (!_noteLinesVisible || _noteLinesOpacity <= 0) return;
            EnsureNoteLines();
            DrawGpuNoteMarkers(viewport, mesh, area, _noteLines, from, to, _noteLinesOpacity, false);
            if (_noteTailLinesVisible && _noteTailLinesOpacity > 0)
            {
                EnsureNoteTailLines();
                DrawGpuNoteMarkers(viewport, mesh, area, _noteTailLines, from, to, _noteTailLinesOpacity, true);
            }
        }

        void DrawGpuBeatGrid(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle area, double from, double to)
        {
            if (!_beatGridVisible || _beatGridOpacity <= 0) return;
            if (_gpuGridGeneration != _chartGeneration)
            {
                _gpuGridGeneration = _chartGeneration;
                _gpuGrid = null;
                _gpuMinBeatLength = double.PositiveInfinity;
                foreach (OsuTimingPoint red in _chart.UninheritedPoints)
                    if (red.BeatLength > 0.0001 && red.BeatLength < _gpuMinBeatLength) _gpuMinBeatLength = red.BeatLength;
            }
            if (double.IsInfinity(_gpuMinBeatLength)) return;

            int divisor = PaintDivisor();
            // A conservative bound includes segment restarts and the production
            // builder's edge expansion. For pathological charts use whole beats,
            // then omit the grid if even the whole beats exceed the budget.
            int budget = MaximumGpuGridLines - _chart.UninheritedPoints.Count;
            if (budget <= 0) return;
            double span = to - from;
            double maxSpan = GridDensityStep(divisor, _gpuMinBeatLength) * budget - 8;
            if (span > maxSpan)
            {
                if (divisor != 0) divisor = 1;
                maxSpan = GridDensityStep(divisor, _gpuMinBeatLength) * budget - 8;
                if (span > maxSpan) return;
            }
            if (_gpuGrid == null || _gpuGridDivisor != divisor || from < _gpuGridFrom || to > _gpuGridTo)
            {
                double margin = Math.Min(span, (maxSpan - span) / 2);
                _gpuGridFrom = from - margin;
                _gpuGridTo = to + margin;
                _gpuGridDivisor = divisor;
                _gpuGrid = BuildGridLines(_gpuGridFrom, _gpuGridTo, divisor);
                GpuGridCacheBuildCount++;
            }

            int lo = 0, hi = _gpuGrid.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (_gpuGrid[mid].Time < from - 2) lo = mid + 1; else hi = mid;
            }
            float left = area.Left + PreviewLayoutPixel(1f), right = area.Right - PreviewLayoutPixel(2f);
            for (int i = lo; i < _gpuGrid.Count && i - lo < MaximumGpuGridLines; i++)
            {
                GridLine line = _gpuGrid[i];
                if (line.Time > to + 2) break;
                float y = YOf(line.Time);
                if (y < area.Top - 1 || y > area.Bottom + 1) continue;
                float width = GridRenderWidth(line.Kind);
                y = (float)Math.Round(y) + PreviewLayoutPixel(0.5f);
                uint ink = PackGpuColor(WithLayerOpacity(ColorForGridLine(line.Kind, line.Denom), _beatGridOpacity));
                GpuNoteBox(viewport, mesh, left, y - width / 2, right, y + width / 2, ink);
            }
        }

        void DrawGpuNoteMarkers(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle area, List<NoteLineInfo> lines,
            double from, double to, double opacity, bool dotted)
        {
            int alpha = NoteLineAlphaFor(opacity);
            if (alpha == 0) return;
            uint ink = PackGpuColor(Color.FromArgb(alpha, dotted ? CNoteTailLine : CNoteLine));
            float left = area.Left + PreviewLayoutPixel(1f), right = area.Right - PreviewLayoutPixel(2f);
            int lo = 0, hi = lines.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (lines[mid].Time < from - 2) lo = mid + 1; else hi = mid;
            }
            int dots = MaximumGpuTailDots;
            for (int i = lo; i < lines.Count && i - lo < MaximumGpuFrameNotes; i++)
            {
                NoteLineInfo line = lines[i];
                if (line.Time > to + 2) break;
                float y = YOf(line.Time);
                if (y < area.Top - 1 || y > area.Bottom + 1) continue;
                float width = PreviewLayoutPixel((float)Math.Max(1, Math.Min(16, line.Count)));
                if (!dotted)
                    GpuNoteBox(viewport, mesh, left, y - width / 2, right, y + width / 2, ink);
                else
                {
                    for (float x = left; x < right && dots > 0; x += 2 * width, dots--)
                        GpuNoteBox(viewport, mesh, x, y - width / 2, Math.Min(right, x + width), y + width / 2, ink);
                    if (dots == 0) break;
                }
            }
        }

        struct GpuNotePaint
        {
            internal GpuPreviewViewport Viewport;
            internal GpuMeshFrame Mesh;
            internal float Lane, Height, HalfGrid, HoldShortening;
            internal uint Head, Body, Tail;
            internal int Remaining;
        }

        void DrawGpuHitObjects(GpuPreviewViewport viewport, GpuMeshFrame mesh)
        {
            if (!_notesHeadsVisible) return;
            float height = NoteDrawHeight;
            var paint = new GpuNotePaint { Viewport = viewport, Mesh = mesh, Lane = _stage.Width / (float)Math.Max(1, _keys),
                Height = height, HalfGrid = SubdivisionLineWidthPx / 2, HoldShortening = HoldShorteningPixels(height),
                Remaining = MaximumGpuFrameNotes,
                Head = PackGpuColor(WithLayerOpacity(CNote, _notesHeadsOpacity)),
                Body = _holdBodiesVisible ? PackGpuColor(WithLayerOpacity(CLnBody, _holdBodiesOpacity)) : 0,
                Tail = _holdTailsVisible ? PackGpuColor(WithLayerOpacity(CNote, _holdTailsOpacity)) : 0 };
            if (((paint.Head | paint.Body | paint.Tail) >> 24) == 0) return;

            List<OsuHitObject> notes = _chart.HitObjects;
            double from = TimeAtY(_stage.Bottom + paint.Height + paint.HalfGrid);
            double to = TimeAtY(_stage.Top);
            int lo = 0, hi = notes.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (notes[mid].Time < from) lo = mid + 1; else hi = mid;
            }
            if (lo > 0 && ((paint.Body | paint.Tail) >> 24) != 0)
            {
                EnsureGpuHoldIndex(notes);
                if (_gpuHoldIndices.Length != 0)
                    DrawPriorGpuHolds(notes, 1, 0, _gpuHoldLeaf, lo, from, ref paint);
            }
            for (int i = lo; i < notes.Count && notes[i].Time <= to && paint.Remaining > 0; i++, paint.Remaining--)
                DrawGpuNote(notes[i], true, ref paint);
        }

        // Only LN indices are cached. A max-tail tree can skip notes arbitrarily
        // far before the viewport even if one unusually long LN is still active.
        void EnsureGpuHoldIndex(List<OsuHitObject> notes)
        {
            if (_gpuHoldGeneration == _chartGeneration) return;
            var holds = new List<int>();
            for (int i = 0; i < notes.Count; i++)
                if (notes[i].EndTime > notes[i].Time) holds.Add(i);
            _gpuHoldIndices = holds.ToArray();
            _gpuHoldLeaf = 1;
            while (_gpuHoldLeaf < _gpuHoldIndices.Length) _gpuHoldLeaf *= 2;
            _gpuHoldMaxEnd = new int[_gpuHoldLeaf * 2];
            for (int i = 0; i < _gpuHoldIndices.Length; i++) _gpuHoldMaxEnd[_gpuHoldLeaf + i] = notes[_gpuHoldIndices[i]].EndTime;
            for (int i = _gpuHoldLeaf - 1; i > 0; i--) _gpuHoldMaxEnd[i] = Math.Max(_gpuHoldMaxEnd[i * 2], _gpuHoldMaxEnd[i * 2 + 1]);
            _gpuHoldGeneration = _chartGeneration;
        }

        void DrawPriorGpuHolds(List<OsuHitObject> notes, int node, int first, int end, int headStart,
            double from, ref GpuNotePaint paint)
        {
            if (paint.Remaining <= 0 || first >= _gpuHoldIndices.Length || _gpuHoldIndices[first] >= headStart || _gpuHoldMaxEnd[node] < from) return;
            if (end - first == 1)
            {
                DrawGpuNote(notes[_gpuHoldIndices[first]], false, ref paint);
                paint.Remaining--;
                return;
            }
            int middle = first + (end - first) / 2;
            DrawPriorGpuHolds(notes, node * 2, first, middle, headStart, from, ref paint);
            DrawPriorGpuHolds(notes, node * 2 + 1, middle, end, headStart, from, ref paint);
        }

        void DrawGpuNote(OsuHitObject note, bool drawHead, ref GpuNotePaint paint)
        {
            float left = _stage.Left + note.Column * paint.Lane, right = left + paint.Lane;
            float head = YOf(note.Time) - paint.HalfGrid;
            bool hold = note.EndTime > note.Time;
            float tail = hold ? YOf(note.EndTime) - paint.HalfGrid : head;
            bool drawHold = hold && ShortenVisualHold(head, paint.HoldShortening, ref tail);
            if (drawHold && (paint.Body >> 24) != 0)
                GpuNoteBox(paint.Viewport, paint.Mesh, left, tail, right,
                    Math.Max(head, tail + PreviewLayoutPixel(1f)), paint.Body);
            if (drawHead && (paint.Head >> 24) != 0)
                DrawGpuNoteHead(paint.Viewport, paint.Mesh, left, head, paint.Lane, paint.Height,
                    PackGpuColor(NoteAlignmentColor(note.Time, WithLayerOpacity(CNote, _notesHeadsOpacity))));
            if (drawHold && (paint.Tail >> 24) != 0)
            {
                // Same three vertices as LnTailTriangle without allocating an array per LN.
                PointF a = paint.Viewport.ClientToRender(new PointF(left, tail));
                PointF b = paint.Viewport.ClientToRender(new PointF(right, tail));
                PointF c = paint.Viewport.ClientToRender(new PointF(left + paint.Lane / 2, tail - paint.Height));
                paint.Mesh.AddTriangle(a.X, a.Y, b.X, b.Y, c.X, c.Y,
                    PackGpuColor(NoteAlignmentColor(note.EndTime, WithLayerOpacity(CNote, _holdTailsOpacity))));
            }
        }

        static void GpuNoteBox(GpuPreviewViewport viewport, GpuMeshFrame mesh, float left, float top, float right, float bottom, uint ink)
        {
            PointF a = viewport.ClientToRender(new PointF(left, top));
            PointF b = viewport.ClientToRender(new PointF(right, bottom));
            mesh.AddRect(a.X, a.Y, b.X, b.Y, ink);
        }
    }
}
