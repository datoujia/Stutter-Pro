using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StutterPro
{
    internal partial class BeatmapPreview
    {
        // S1.3 最终合成绿列：只缓存 runtime 结果，绘制时用可见投影；不在 OnPaint 调 adapter。
        readonly SvFinalCompositeRuntime _svFinalRuntime = new SvFinalCompositeRuntime();
        CompositeResult _svFinalResult;
        CompositeResult _svFinalPreview;
        string _svFinalError = "";
        bool _svFinalBound;
        Pen _svFinalGreenPen;
        SolidBrush _svFinalGreenFill;
        Pen _svFinalOneXPen;
        Pen _svFinalResetPen;

        internal static Color SvFinalFillColorForTest { get { return WithLayerOpacity(CTempoGreen, 0.20); } }
        internal static Color SvFinalOneXColorForTest { get { return CTempoGreen; } }

        internal CompositeResult LastSvFinalResult { get { return _svFinalResult; } }
        internal string LastSvFinalError { get { return _svFinalError; } }
        internal bool SvFinalShowsFailureStatus
        {
            get { return _svFinalBound && _svFinalResult == null && !string.IsNullOrEmpty(_svFinalError); }
        }
        internal string SvFinalStatusText { get { return SvFinalShowsFailureStatus ? L.T("合成失败", "SV merge failed") : ""; } }
        internal int SvFinalCompositionBuildCount { get { return _svFinalRuntime.CompositionBuildCount; } }
        internal double SvFinalLastBuildMs { get { return _svFinalRuntime.LastBuildMs; } }
        internal bool SvFinalLastBuildSucceeded { get { return _svFinalRuntime.LastBuildSucceeded; } }
        internal bool SvFinalHasCachedResult { get { return _svFinalRuntime.HasCachedResult; } }

        /// <summary>
        /// MainForm 的 RefreshPatternHostData/RefreshPatternBarsOnly 调用：显式失效后重建一次。
        /// 滚动/缩放/播放不调用，因此不会每帧 compose。
        /// </summary>
        internal void SetSvFinalCompositeForHost(Doc project, BeatmapDoc target)
        {
            _svFinalBound = project != null && target != null;
            _svFinalRuntime.Invalidate();
            CompositeResult result;
            string error;
            bool ok = _svFinalRuntime.TryGet(project, target, _chart, out result, out error);
            _svFinalResult = ok ? result : null;
            _svFinalPreview = ok ? result.WithPreviewRedResets(_chart) : null;
            _svFinalError = error ?? "";
            InvalidateFilterTimingMarkers();
            InvalidateOutputOverview();
            RebuildDistanceMap();
            InvalidateAverageSpeedMap();
            if (DistanceMode) { Invalidate(); return; }
            if (_greenColumn.Width > 0 && _greenColumn.Height > 0) Invalidate(_greenColumn);
            else Invalidate();
        }

        void DrawSvFinalGreenChart(Graphics g)
        {
            Rectangle rc = _greenColumn;
            if (rc.Width < 2 || rc.Height < 2) return;
            if (_svFinalResult == null)
            {
                DrawSvFinalFailureStatus(g, rc);
                return;
            }
            if (!_has || _chart == null) return;
            double tTop = TimeAtY(rc.Top);
            double tBot = TimeAtY(rc.Bottom);
            double fromMs = Math.Min(tTop, tBot);
            double toMs = Math.Max(tTop, tBot);
            if (!(toMs > fromMs)) return;
            SvFinalVisibleProjection projection;
            string error;
            if (!_svFinalRuntime.TryBuildCachedVisible(_svFinalPreview, fromMs, toMs,
                out projection, out error)) return;
            if (projection == null || projection.Events == null || projection.Events.Count == 0) return;

            GraphicsState st = g.Save();
            try
            {
                g.SetClip(rc);
                if (_svFinalGreenPen == null)
                    _svFinalGreenPen = new Pen(CTempoGreen, Math.Max(1f, Ui.Sf(1.5f)));
                if (_svFinalResetPen == null)
                    _svFinalResetPen = new Pen(CTempoRed, Math.Max(1f, Ui.Sf(1.5f)));
                if (_svFinalGreenFill == null)
                    _svFinalGreenFill = new SolidBrush(WithLayerOpacity(CTempoGreen, 0.20));
                int count = projection.Events.Count;
                // CR-095：先填折线与 SV=0 轴之间，再画 1× 虚线，最后画阶梯。
                List<PointF> fillPoints = new List<PointF>();
                int axisX = rc.Left;
                if (count == 1)
                {
                    SvFinalVisibleEvent only = projection.Events[0];
                    if (only != null)
                    {
                        int x = LeftTrackX(1, only.Sv, rc);
                        fillPoints.Add(new PointF(axisX, rc.Top));
                        fillPoints.Add(new PointF(x, rc.Top));
                        fillPoints.Add(new PointF(x, rc.Bottom));
                        fillPoints.Add(new PointF(axisX, rc.Bottom));
                    }
                }
                else if (count > 1)
                {
                    int prevX = LeftTrackX(1, projection.Events[0].Sv, rc);
                    int firstY = (int)Math.Round((double)YOf(projection.Events[0].TimeMs));
                    fillPoints.Add(new PointF(axisX, firstY));
                    fillPoints.Add(new PointF(prevX, firstY));
                    for (int i = 1; i < count; i++)
                    {
                        SvFinalVisibleEvent e = projection.Events[i];
                        if (e == null) continue;
                        int y = (int)Math.Round((double)YOf(e.TimeMs));
                        int x = LeftTrackX(1, e.Sv, rc);
                        fillPoints.Add(new PointF(prevX, y));
                        fillPoints.Add(new PointF(x, y));
                        prevX = x;
                    }
                    SvFinalVisibleEvent last = projection.Events[count - 1];
                    if (last != null)
                    {
                        int lastY = (int)Math.Round((double)YOf(last.TimeMs));
                        fillPoints.Add(new PointF(prevX, lastY));
                        fillPoints.Add(new PointF(axisX, lastY));
                    }
                }
                if (fillPoints.Count >= 3) g.FillPolygon(_svFinalGreenFill, fillPoints.ToArray());
                if (_svFinalOneXPen == null)
                {
                    _svFinalOneXPen = new Pen(CTempoGreen, Math.Max(1f, Ui.Sf(1f)));
                    _svFinalOneXPen.DashStyle = DashStyle.Dash;
                }
                if (LeftReferenceInRange(1, 1))
                {
                    int oneX = LeftTrackX(1, 1, rc);
                    g.DrawLine(_svFinalOneXPen, oneX, rc.Top + 1, oneX, rc.Bottom - 2);
                }
                for (int i = 0; i < count - 1; i++)
                {
                    SvFinalVisibleEvent current = projection.Events[i];
                    SvFinalVisibleEvent next = projection.Events[i + 1];
                    if (current == null || next == null) continue;
                    int x = LeftTrackX(1, current.Sv, rc);
                    int xNext = LeftTrackX(1, next.Sv, rc);
                    int y = (int)Math.Round((double)YOf(current.TimeMs));
                    int yNext = (int)Math.Round((double)YOf(next.TimeMs));
                    // 当前状态在窗口中持续：竖线；事件边界换状态：横线。
                    g.DrawLine(current.Kind == CompositeEventKind.BaseRed ? _svFinalResetPen : _svFinalGreenPen, x, y, x, yNext);
                    bool reset = next.Kind == CompositeEventKind.BaseRed && !next.IsSynthetic;
                    int tick = reset && x == xNext ? Ui.S(3) : 0;
                    g.DrawLine(reset ? _svFinalResetPen : _svFinalGreenPen, x - tick, yNext, xNext + tick, yNext);
                }
                if (count == 1)
                {
                    SvFinalVisibleEvent only = projection.Events[0];
                    if (only != null)
                    {
                        int x = LeftTrackX(1, only.Sv, rc);
                        g.DrawLine(_svFinalGreenPen, x, rc.Top, x, rc.Bottom);
                    }
                }
            }
            finally
            {
                g.Restore(st);
            }
        }

        void DrawSvFinalFailureStatus(Graphics g, Rectangle column)
        {
            if (!SvFinalShowsFailureStatus) return;
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(column);
                DrawPreviewText(g, L.T("合成失败", "SV error"), column, BeatmapPreview.PatternMutedTextColor, false, StringAlignment.Center);
            }
            finally
            {
                g.Restore(st);
            }
        }

    }
}
