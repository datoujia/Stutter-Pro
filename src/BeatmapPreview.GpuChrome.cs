using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using StutterPro.GpuPreview;

namespace StutterPro
{
    partial class BeatmapPreview
    {
        const float GpuChromeSmallText = PreviewTextPixels, GpuChromeTinyText = PreviewTextPixels, GpuChromeTimeText = PreviewTextPixels;
        static readonly Color GpuChromeSliderTick = Color.FromArgb(74, 84, 99);
        static readonly Color GpuChromeSliderEdge = Color.FromArgb(110, 120, 134);
        static readonly PointF[] GpuChromeCircle = GpuChromeUnitCircle();

        struct GpuChromeOverviewRun
        {
            internal RectangleF Bounds;
            internal uint Ink;
        }

        readonly List<GpuChromeOverviewRun> _gpuChromeOverview = new List<GpuChromeOverviewRun>();
        int _gpuChromeOverviewGeneration = -1;
        int _gpuChromeOverviewEnd, _gpuChromeOverviewTimingCount, _gpuChromeOverviewRedCount;
        int _gpuChromeOverviewDistanceRevision;
        int _gpuChromeOverviewOutputRevision = -1;
        double _gpuChromeOverviewBase;
        Rectangle _gpuChromeOverviewRect;
        Size _gpuChromeOverviewClient, _gpuChromeOverviewTarget;
        int _gpuChromeTitleGeneration = -1, _gpuChromeDivisor, _gpuChromeSpeedStep = -1;
        string _gpuChromeTitle, _gpuChromeDivisorText, _gpuChromeSpeedText;

        void DrawGpuChrome(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            DrawGpuChromeOverview(viewport, mesh);
            DrawGpuChromeHeader(viewport, mesh, text);
            DrawGpuChromeAxis(viewport, mesh, text);
        }

        void DrawGpuChromeOverview(GpuPreviewViewport viewport, GpuMeshFrame mesh)
        {
            Rectangle progress = _progress;
            if (!OverviewDrawing || progress.Width < 2 || progress.Height < 2) return;
            Rectangle previous = mesh.Clip;
            Rectangle clip = Rectangle.Intersect(previous, GpuChromeClip(GpuChromeToRender(viewport, progress)));
            mesh.SetClip(clip);
            bool grouped = _overviewOpacity < 1;
            if (grouped) mesh.BeginLayer(clip, (float)_overviewOpacity);
            try
            {
                GpuChromeRect(viewport, mesh, progress, BackgroundSurfaceColor(CStage));
                GpuChromeBorder(viewport, mesh, progress, 1, CStageEdge);
                if (!_has || _chart == null) return;

                Rectangle window = CalcProgressViewportRect();
                GpuChromeRect(viewport, mesh, window, CProgressViewportFill);
                BuildGpuChromeOverviewIfNeeded(viewport, progress);
                for (int i = 0; i < _gpuChromeOverview.Count; i++)
                {
                    GpuChromeOverviewRun run = _gpuChromeOverview[i];
                    mesh.AddRect(run.Bounds.Left, run.Bounds.Top, run.Bounds.Right, run.Bounds.Bottom, run.Ink);
                }
                GpuChromeBorder(viewport, mesh, window, Math.Max(2f, PreviewLayoutPixel(3f)), CLineMeasure);
            }
            finally
            {
                if (grouped) mesh.EndLayer();
                mesh.SetClip(previous);
            }
        }

        void BuildGpuChromeOverviewIfNeeded(GpuPreviewViewport viewport, Rectangle progress)
        {
            int end = TimelineEndMs;
            int timingCount = _chart.TimingPoints.Count;
            List<OsuTimingPoint> reds = _chart.UninheritedPoints;
            int redCount = reds.Count;
            Size target = new Size(viewport.TargetWidth, viewport.TargetHeight);
            if (_gpuChromeOverviewGeneration == _chartGeneration && _gpuChromeOverviewEnd == end &&
                _gpuChromeOverviewBase == _baseBpm && _gpuChromeOverviewRect == progress &&
                _gpuChromeOverviewDistanceRevision == _distanceRevision &&
                _gpuChromeOverviewOutputRevision == _outputOverviewRevision &&
                _gpuChromeOverviewClient == viewport.ClientSize && _gpuChromeOverviewTarget == target &&
                _gpuChromeOverviewTimingCount == timingCount && _gpuChromeOverviewRedCount == redCount) return;

            _gpuChromeOverview.Clear();
            int rows = progress.Height;
            var greenAlpha = new byte[rows];
            FillOutputOverviewAlpha(greenAlpha, progress);
            for (int first = 0; first < rows;)
            {
                byte alpha = greenAlpha[first];
                int last = first + 1;
                while (last < rows && greenAlpha[last] == alpha) last++;
                if (alpha != 0) AddGpuChromeOverviewRun(viewport, progress.Left + 1, progress.Top + first,
                    progress.Right - 1, progress.Top + last, Color.FromArgb(alpha, CTempoGreen));
                first = last;
            }

            if (redCount > 0) BuildGpuChromeRedOverview(viewport, progress, reds, end);
            _gpuChromeOverviewGeneration = _chartGeneration;
            _gpuChromeOverviewEnd = end;
            _gpuChromeOverviewBase = _baseBpm;
            _gpuChromeOverviewRect = progress;
            _gpuChromeOverviewClient = viewport.ClientSize;
            _gpuChromeOverviewTarget = target;
            _gpuChromeOverviewTimingCount = timingCount;
            _gpuChromeOverviewRedCount = redCount;
            _gpuChromeOverviewDistanceRevision = _distanceRevision;
            _gpuChromeOverviewOutputRevision = _outputOverviewRevision;
        }

        void BuildGpuChromeRedOverview(GpuPreviewViewport viewport, Rectangle progress, List<OsuTimingPoint> reds, int timelineEnd)
        {
            var leftByRow = new int[progress.Height];
            var rightByRow = new int[progress.Height];
            double end = timelineEnd > 0 ? timelineEnd : Math.Max(1, _chart.LastTime);
            // Fetch once because automatic base and maximum BPM each traverse the red list.
            double baseBpm = EffectiveBaseBpm, maxBpm = MaxRedBpm;
            double logRange = maxBpm > 2 * baseBpm ? Math.Log(maxBpm / baseBpm) : 0;
            int previousX = 0, previousY = -1;
            for (int i = 0; i < reds.Count; i++)
            {
                double start = reds[i].TimeExact;
                double stop = i + 1 < reds.Count ? reds[i + 1].TimeExact : end;
                start = Math.Max(0, start);
                stop = Math.Min(end, stop);
                if (!(stop > start)) continue;
                int x = GpuChromeBpmX(progress, reds[i].Bpm, baseBpm, logRange);
                int y0 = (int)ProgressY(start) - progress.Top, y1 = (int)ProgressY(stop) - progress.Top;
                if (previousY >= 0) GpuChromeRedRows(leftByRow, rightByRow, previousX, previousY, x, y0);
                GpuChromeRedRows(leftByRow, rightByRow, x, y0, x, y1);
                previousX = x;
                previousY = y1;
            }

            Color ink = Color.FromArgb(200, CTempoRed);
            for (int first = 0; first < leftByRow.Length;)
            {
                int left = leftByRow[first], right = rightByRow[first];
                int last = first + 1;
                while (last < leftByRow.Length && leftByRow[last] == left && rightByRow[last] == right) last++;
                if (right > left) AddGpuChromeOverviewRun(viewport, left, progress.Top + first, right, progress.Top + last, ink);
                first = last;
            }
        }

        // Mirrors BpmToX using the precomputed base/maximum, keeping cold projection linear in red points.
        static int GpuChromeBpmX(Rectangle rect, double bpm, double baseBpm, double logRange)
        {
            if (double.IsNaN(bpm) || double.IsInfinity(bpm) || bpm < 0) bpm = 0;
            double half = rect.Width / 2.0;
            double x;
            if (bpm <= baseBpm) x = rect.Right - bpm / baseBpm * half;
            else if (logRange > 0)
            {
                double ratio = Math.Log(bpm / baseBpm) / logRange;
                if (double.IsNaN(ratio)) ratio = 1;
                x = rect.Left + half - Math.Max(0, Math.Min(1, ratio)) * half;
            }
            else x = rect.Right - bpm / (2 * baseBpm) * rect.Width;
            return Math.Min(rect.Right - 1, (int)Math.Round(Math.Max(rect.Left, Math.Min(rect.Right, x))));
        }

        static void GpuChromeRedRows(int[] left, int[] right, int x0, int y0, int x1, int y1)
        {
            if (y0 == y1)
            {
                GpuChromeMergeRedRow(left, right, y0, Math.Min(x0, x1), Math.Max(x0, x1) + 1);
                return;
            }
            int first = Math.Min(y0, y1), last = Math.Max(y0, y1);
            for (int row = first; row <= last; row++)
            {
                int x = x0 == x1 ? x0 : x0 + (int)Math.Round((row - y0) / (double)(y1 - y0) * (x1 - x0));
                GpuChromeMergeRedRow(left, right, row, x, x + 1);
            }
        }

        static void GpuChromeMergeRedRow(int[] left, int[] right, int row, int x0, int x1)
        {
            if (right[row] == 0 || x0 < left[row]) left[row] = x0;
            if (x1 > right[row]) right[row] = x1;
        }

        void AddGpuChromeOverviewRun(GpuPreviewViewport viewport, int left, int top, int right, int bottom, Color ink)
        {
            _gpuChromeOverview.Add(new GpuChromeOverviewRun
            {
                Bounds = GpuChromeToRender(viewport, Rectangle.FromLTRB(left, top, right, bottom)),
                Ink = PackGpuColor(ink)
            });
        }

        static void GpuChromeBorder(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle rect, float thickness, Color ink)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return;
            float x = Math.Min(rect.Width, thickness), y = Math.Min(rect.Height, thickness);
            float innerBottom = Math.Max(rect.Top + y, rect.Bottom - y);
            GpuChromeRect(viewport, mesh, RectangleF.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Top + y), ink);
            GpuChromeRect(viewport, mesh, RectangleF.FromLTRB(rect.Left, innerBottom, rect.Right, rect.Bottom), ink);
            GpuChromeRect(viewport, mesh, RectangleF.FromLTRB(rect.Left, rect.Top + y, rect.Left + x, innerBottom), ink);
            GpuChromeRect(viewport, mesh, RectangleF.FromLTRB(Math.Max(rect.Left + x, rect.Right - x), rect.Top + y, rect.Right, innerBottom), ink);
        }

        void DrawGpuChromeHeader(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            if (_has)
            {
                if (_gpuChromeTitleGeneration != _chartGeneration)
                {
                    _gpuChromeTitle = PreviewHeaderText();
                    _gpuChromeTitleGeneration = _chartGeneration;
                }
                int titleWidth = Math.Max(1, _toolbar.Left - _header.Left - PreviewLayoutPixel(8));
                GpuChromeLabel(viewport, mesh, text, new Rectangle(_header.Left, _header.Top, titleWidth, _header.Height),
                    _gpuChromeTitle, GpuChromeSmallText, CText, GpuTextStyle.Regular, false);
            }

            if (_toolbar.Width < 8) return;
            GpuChromeRound(viewport, mesh, _toolbar, PreviewLayoutPixel(5), Color.FromArgb(30, 36, 44));
            if (_distanceSwitch.Width > 1)
            {
                GpuChromeRound(viewport, mesh, _distanceSwitch, PreviewLayoutPixel(4), Ui.ButtonBg);
                if (_has)
                    GpuChromeRound(viewport, mesh, _distanceMode ? _distanceModeRect : _timeModeRect,
                        PreviewLayoutPixel(4), DistanceModeAccent);
                GpuChromeLabel(viewport, mesh, text, _timeModeRect, L.T("时间", "Time"), GpuChromeTinyText,
                    _has && !_distanceMode ? Ui.Accent : Ui.Subtle, GpuTextStyle.Regular, true);
                GpuChromeLabel(viewport, mesh, text, _distanceModeRect, L.T("距离", "Distance"), GpuChromeTinyText,
                    _has && _distanceMode ? Ui.Accent : Ui.Subtle, GpuTextStyle.Regular, true);
            }
            GpuChromeLabel(viewport, mesh, text, _zoomLabelRect, L.T("缩放", "Zoom"), GpuChromeTinyText, CAxisText, GpuTextStyle.Regular, true);
            GpuChromeButton(viewport, mesh, text, _btnZoomOut, "-", _hot == HotZoomOut, _has);
            GpuChromeButton(viewport, mesh, text, _btnZoomIn, "+", _hot == HotZoomIn, _has);
            GpuChromeLabel(viewport, mesh, text, _divLabelRect, L.T("细分", "Snap"), GpuChromeTinyText, CAxisText, GpuTextStyle.Regular, true);

            Rectangle track = _sliderTrack;
            if (track.Width <= 0 || track.Height <= 0) return;
            int knobX = SliderKnobX();
            _sliderKnob.X = knobX - _sliderKnob.Width / 2;
            int inset = PreviewLayoutPixel(6);
            GpuChromeSlider(viewport, mesh, track, _sliderKnob, knobX, track.Left + inset, track.Right - inset,
                EffectiveDivisors.Length, _hot == HotSlider || _dragSlider);
            if (_gpuChromeDivisorText == null || _gpuChromeDivisor != _divisor)
            {
                _gpuChromeDivisor = _divisor;
                _gpuChromeDivisorText = DivisorLabelText;
            }
            GpuChromeLabel(viewport, mesh, text, _divValueRect, _gpuChromeDivisorText, GpuChromeTinyText,
                Color.FromArgb(178, 188, 202), GpuTextStyle.Mono, true);
        }

        void DrawGpuChromeAxis(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas text)
        {
            DrawPlaybackGpuAxis(viewport,mesh,text);
        }

        void GpuChromeButton(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas atlas, Rectangle rect,
            string label, bool hot, bool enabled)
        {
            Color fill = !enabled ? CBg : (hot ? CBtnHot : CBtnBg);
            Color edge = !enabled ? Color.FromArgb(40, 46, 56) : (hot ? Color.FromArgb(92, 104, 122) : CBtnEdge);
            Color ink = !enabled ? CDisabled : (hot ? Color.White : CBtnText);
            GpuChromeRoundBorder(viewport, mesh, rect, PreviewLayoutPixel(5), fill, edge);
            GpuChromeLabel(viewport, mesh, atlas, rect, label, GpuChromeSmallText, ink, GpuTextStyle.Regular, true);
        }

        void GpuChromeSlider(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle track, Rectangle knob,
            int fillRight, int firstTick, int lastTick, int tickCount, bool hot)
        {
            GpuChromeRound(viewport, mesh, track, track.Height / 2, CSliderTrack);
            Rectangle fill = Rectangle.FromLTRB(track.Left, track.Top, Math.Min(fillRight, track.Right), track.Bottom);
            GpuChromeRound(viewport, mesh, fill, track.Height / 2, CSliderFill);
            for (int i = 0; i < tickCount; i++)
            {
                int x = firstTick + (int)Math.Round(i / (double)(tickCount - 1) * (lastTick - firstTick));
                GpuChromeDot(viewport, mesh, x, track.Top + track.Height / 2f, PreviewLayoutPixel(1.2f), GpuChromeSliderTick);
            }
            GpuChromeRoundBorder(viewport, mesh, knob, PreviewLayoutPixel(4), hot ? Color.White : CSliderKnob, GpuChromeSliderEdge);
        }

        static void GpuChromeLabel(GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas atlas, Rectangle area,
            string label, float designPixels, Color ink, GpuTextStyle style, bool centered)
        {
            if (area.Width <= 0 || area.Height <= 0 || string.IsNullOrEmpty(label)) return;
            RectangleF rect = GpuChromeToRender(viewport, area);
            float lineHeight = GpuTextAtlas.PixelSize(designPixels, viewport.TargetHeight) * 1.25f;
            float x = rect.Left;
            if (centered)
                x += Math.Max(0, (rect.Width - atlas.MeasureText(label, designPixels, style).Width) / 2);
            float y = rect.Top + (rect.Height - lineHeight) / 2;
            Rectangle previous = mesh.Clip;
            mesh.SetClip(Rectangle.Intersect(previous, GpuChromeClip(rect)));
            try { atlas.AddText(mesh, label, x, y, designPixels, PackGpuColor(ink), rect.Right - x, style); }
            finally { mesh.SetClip(previous); }
        }

        void GpuChromeRoundBorder(GpuPreviewViewport viewport, GpuMeshFrame mesh, Rectangle rect, int radius, Color fill, Color edge)
        {
            GpuChromeRound(viewport, mesh, rect, radius, edge);
            int inset = Math.Max(1, PreviewLayoutPixel(1));
            rect.Inflate(-inset, -inset);
            GpuChromeRound(viewport, mesh, rect, radius - inset, fill);
        }

        static void GpuChromeRound(GpuPreviewViewport viewport, GpuMeshFrame mesh, RectangleF area, float radius, Color color)
        {
            if (area.Width <= 0 || area.Height <= 0) return;
            RectangleF r = GpuChromeToRender(viewport, area);
            uint ink = PackGpuColor(color);
            radius = Math.Min(radius, Math.Min(area.Width, area.Height) / 2);
            if (radius <= 0)
            {
                mesh.AddRect(r.Left, r.Top, r.Right, r.Bottom, ink);
                return;
            }
            float rx = radius * r.Width / area.Width, ry = radius * r.Height / area.Height;
            float left = r.Left + rx, right = r.Right - rx, top = r.Top + ry, bottom = r.Bottom - ry;
            mesh.AddRect(left, r.Top, right, r.Bottom, ink);
            mesh.AddRect(r.Left, top, left, bottom, ink);
            mesh.AddRect(right, top, r.Right, bottom, ink);
            GpuChromeFan(mesh, left, top, rx, ry, 8, 4, ink);
            GpuChromeFan(mesh, right, top, rx, ry, 12, 4, ink);
            GpuChromeFan(mesh, right, bottom, rx, ry, 0, 4, ink);
            GpuChromeFan(mesh, left, bottom, rx, ry, 4, 4, ink);
        }

        static void GpuChromeDot(GpuPreviewViewport viewport, GpuMeshFrame mesh, float x, float y, float radius, Color color)
        {
            if (radius <= 0) return;
            RectangleF r = GpuChromeToRender(viewport, new RectangleF(x - radius, y - radius, 2 * radius, 2 * radius));
            GpuChromeFan(mesh, r.Left + r.Width / 2, r.Top + r.Height / 2, r.Width / 2, r.Height / 2, 0, 16, PackGpuColor(color));
        }

        static PointF[] GpuChromeUnitCircle()
        {
            var samples = new PointF[17];
            for (int i = 0; i < 16; i++)
            {
                double angle = i * Math.PI / 8;
                samples[i] = new PointF((float)Math.Cos(angle), (float)Math.Sin(angle));
            }
            samples[16] = samples[0];
            return samples;
        }

        static void GpuChromeFan(GpuMeshFrame mesh, float x, float y, float rx, float ry, int first, int count, uint ink)
        {
            for (int i = first; i < first + count; i++)
            {
                PointF a = GpuChromeCircle[i], b = GpuChromeCircle[i + 1];
                mesh.AddTriangle(x, y, x + rx * a.X, y + ry * a.Y, x + rx * b.X, y + ry * b.Y, ink);
            }
        }

        static void GpuChromeRect(GpuPreviewViewport viewport, GpuMeshFrame mesh, RectangleF area, Color color)
        {
            RectangleF r = GpuChromeToRender(viewport, area);
            mesh.AddRect(r.Left, r.Top, r.Right, r.Bottom, PackGpuColor(color));
        }

        static RectangleF GpuChromeToRender(GpuPreviewViewport viewport, RectangleF area)
        {
            PointF a = viewport.ClientToRender(new PointF(area.Left, area.Top));
            PointF b = viewport.ClientToRender(new PointF(area.Right, area.Bottom));
            return RectangleF.FromLTRB(a.X, a.Y, b.X, b.Y);
        }

        static Rectangle GpuChromeClip(RectangleF r)
        {
            return Rectangle.FromLTRB((int)Math.Floor(r.Left), (int)Math.Floor(r.Top), (int)Math.Ceiling(r.Right), (int)Math.Ceiling(r.Bottom));
        }

    }
}
