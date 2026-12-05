using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        // T303：每轨显示量程状态仅会话内（不写项目/Dirty/Undo）。按当前 BeatmapDoc 对象 + TrackId 隔离。
        sealed class TrackScaleUiState
        {
            public bool Auto = true;
            public bool Log = false;
            public double Factor = 1.0;
            public double Pan;
        }

        // 会话内按文档对象弱键隔离：切 A→B→A 时 A 的 manual/log/factor 保留，不同文档不串；
        // 文档不再被引用时状态自然释放。
        ConditionalWeakTable<BeatmapDoc, Dictionary<string, TrackScaleUiState>> _trackScaleStatesByDoc =
            new ConditionalWeakTable<BeatmapDoc, Dictionary<string, TrackScaleUiState>>();
        ContextMenuStrip _trackScaleMenu;
        string _trackScaleMenuRequestTrackId = "";
        OsuSvProjection _lastBaseProjection;
        readonly OsuSvProjection.ViewCache _baseViewCache = new OsuSvProjection.ViewCache();
        SvTrackScale _lastBaseScale;

        internal sealed class BaseCurveTestSegment
        {
            public double StartMs;
            public double EndMs;
            public double Sv;
            public int X;
            public int YStart;
            public int YEnd;
            public int HorizontalY;
        }
        readonly List<BaseCurveTestSegment> _lastBaseCurveSegments = new List<BaseCurveTestSegment>();
        internal IList<BaseCurveTestSegment> BaseCurveSegmentsForTest { get { return _lastBaseCurveSegments; } }
        int _lastBaseOneX = -1;
        bool _lastBaseOneXVisible;
        internal bool BaseOneXVisibleForTest(string trackId)
        {
            return string.Equals(trackId, "base", StringComparison.OrdinalIgnoreCase) && _lastBaseOneXVisible;
        }
        internal int BaseOneXForTest(string trackId)
        {
            return string.Equals(trackId, "base", StringComparison.OrdinalIgnoreCase) ? _lastBaseOneX : -1;
        }

        Dictionary<string, TrackScaleUiState> GetTrackScaleGroup(BeatmapDoc target)
        {
            if (target == null) return null;
            Dictionary<string, TrackScaleUiState> group;
            if (!_trackScaleStatesByDoc.TryGetValue(target, out group))
            {
                group = new Dictionary<string, TrackScaleUiState>(StringComparer.Ordinal);
                _trackScaleStatesByDoc.Add(target, group);
            }
            return group;
        }

        TrackScaleUiState GetTrackScaleState(BeatmapDoc target, string trackId)
        {
            Dictionary<string, TrackScaleUiState> group = GetTrackScaleGroup(target);
            if (group == null) return new TrackScaleUiState();
            TrackScaleUiState state;
            if (!group.TryGetValue(trackId ?? "", out state))
            {
                state = new TrackScaleUiState();
                group[trackId ?? ""] = state;
            }
            return state;
        }

        readonly Dictionary<string, SvTrackScale> _trackPositiveScales = new Dictionary<string, SvTrackScale>(StringComparer.Ordinal);

        bool TryGetTrackScaleExtent(string trackId, out double min, out double max)
        {
            min = max = 0;
            if (string.Equals(trackId, "base", StringComparison.OrdinalIgnoreCase))
            {
                if (_lastBaseProjection == null) return false;
                min = _lastBaseProjection.MinSv;
                max = Math.Max(2, _lastBaseProjection.MaxSv);
                return true;
            }
            OsuSvProjection.ViewCache curve;
            if (_groupCurves.TryGetValue(trackId ?? "", out curve))
            {
                min = curve.MinSv;
                max = Math.Max(2, curve.MaxSv);
                return true;
            }
            SvTrackScale positiveScale;
            if (_lastGeometry == null || !_trackPositiveScales.TryGetValue(trackId ?? "", out positiveScale)) return false;
            min = positiveScale.MinSv;
            max = Math.Max(2, positiveScale.MaxSv);
            return true;
        }

        bool TryBuildTrackScale(string trackId, bool auto, bool log, double factor, out SvTrackScale scale, double pan = 0)
        {
            scale = null;
            double min, max;
            return TryGetTrackScaleExtent(trackId, out min, out max)
                && SvTrackViewport.TryBuild(min, max, log, auto ? 1 : factor, pan, out scale);
        }

        internal void AssignTrackScalesForHost(BeatmapDoc target, List<PreviewBarSnapshot> bars)
        {
            _trackPositiveScales.Clear();
            if (bars == null) return;
            Dictionary<string, TrackScaleUiState> group = GetTrackScaleGroup(target);
            if (group == null) return;
            Dictionary<string, List<SvBarCurveProjection>> curvesByTrack =
                new Dictionary<string, List<SvBarCurveProjection>>(StringComparer.Ordinal);
            HashSet<string> allTrackIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < bars.Count; i++)
            {
                PreviewBarSnapshot b = bars[i];
                if (b == null) continue;
                allTrackIds.Add(b.TrackId ?? "");
                if (b.Curve == null) continue;
                string key = b.TrackId ?? "";
                List<SvBarCurveProjection> list;
                if (!curvesByTrack.TryGetValue(key, out list))
                {
                    list = new List<SvBarCurveProjection>();
                    curvesByTrack[key] = list;
                }
                list.Add(b.Curve);
            }
            foreach (KeyValuePair<string, List<SvBarCurveProjection>> pair in curvesByTrack)
            {
                TrackScaleUiState state = GetTrackScaleState(target, pair.Key);
                SvTrackScale positiveScale;
                string err;
                // The positive scale records both extrema once. Linear display uses the same maximum.
                if (!SvTrackScale.TryBuild(pair.Value, true, out positiveScale, out err))
                {
                    state.Auto = true;
                    state.Log = false;
                    state.Factor = 1.0;
                    state.Pan = 0;
                    for (int i = 0; i < bars.Count; i++)
                    {
                        PreviewBarSnapshot b = bars[i];
                        if (b != null && string.Equals(b.TrackId, pair.Key, StringComparison.Ordinal))
                        {
                            b.TrackScale = null;
                            b.CurveScaleMax = 0;
                        }
                    }
                    continue;
                }
                _trackPositiveScales.Add(pair.Key, positiveScale);
                SvTrackScale autoScale;
                SvTrackViewport.TryBuild(positiveScale.MinSv, Math.Max(2, positiveScale.MaxSv),
                    state.Log, 1, 0, out autoScale);
                SvTrackScale effective = autoScale;
                if (!state.Auto)
                {
                    SvTrackScale manual;
                    if (SvTrackViewport.TryBuild(autoScale.MinSv, autoScale.MaxSv, state.Log, state.Factor, state.Pan, out manual))
                        effective = manual;
                    else
                    {
                        // 手动候选退化：确定性回 auto，避免“显示 auto 内部 manual”。
                        state.Auto = true;
                        state.Factor = 1.0;
                        state.Pan = 0;
                    }
                }
                for (int i = 0; i < bars.Count; i++)
                {
                    PreviewBarSnapshot b = bars[i];
                    if (b == null || !string.Equals(b.TrackId, pair.Key, StringComparison.Ordinal)) continue;
                    b.TrackScale = effective;
                    b.CurveScaleMax = effective.MaxSv;
                    b.TrackMinSv = effective.MinSv;
                    b.TrackMaxSv = effective.MaxSv;
                }
            }
            // 源空/无效导致本轨 Curve 全部消失时，状态确定性回 auto/linear；
            // 不能因为 curvesByTrack 没有该 key 就把 manual/log 永久保留。
            foreach (string trackId in allTrackIds)
            {
                if (curvesByTrack.ContainsKey(trackId)) continue;
                TrackScaleUiState state = GetTrackScaleState(target, trackId);
                state.Auto = true;
                state.Log = false;
                state.Factor = 1.0;
                state.Pan = 0;
                for (int i = 0; i < bars.Count; i++)
                {
                    PreviewBarSnapshot b = bars[i];
                    if (b == null || !string.Equals(b.TrackId, trackId, StringComparison.Ordinal)) continue;
                    b.TrackScale = null;
                    b.CurveScaleMax = 0;
                    b.TrackMinSv = 0;
                    b.TrackMaxSv = 0;
                }
            }
        }

        bool TrackHasScale(string trackId)
        {
            if (string.Equals(trackId, "base", StringComparison.OrdinalIgnoreCase))
                return _lastBaseScale != null;
            return _lastGeometry != null && (_trackPositiveScales.ContainsKey(trackId ?? "") || _groupCurves.ContainsKey(trackId ?? ""));
        }

        bool TryBuildBaseScale(OsuSvProjection projection, bool auto, bool log, double factor, out SvTrackScale scale, double pan = 0)
        {
            scale = null;
            if (projection == null) return false;
            return SvTrackViewport.TryBuild(projection.MinSv, Math.Max(2, projection.MaxSv), log, auto ? 1 : factor, pan, out scale);
        }

        bool TryBuildBaseForGeometry(PreviewGeometrySnapshot geometry, Rectangle body,
            out OsuSvProjection projection, out SvTrackScale scale)
        {
            projection = null;
            scale = null;
            if (_preview == null || body.Height <= 1 || body.Width <= 1) return false;
            OsuChart chart = _preview.Chart;
            if (chart == null) return false;
            double start = _preview.TimeAtY(body.Bottom);
            double end = _preview.TimeAtY(body.Top);
            if (!(end > start) || double.IsNaN(start) || double.IsInfinity(start)
                || double.IsNaN(end) || double.IsInfinity(end)) return false;
            OsuSvProjection p;
            string err;
            if (!_baseViewCache.TryBuild(chart, geometry.ChartGeneration, start, end, out p, out err)) return false;
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            TrackScaleUiState st = GetTrackScaleState(target, "base");
            SvTrackScale s;
            if (!TryBuildBaseScale(p, st.Auto, st.Log, st.Factor, out s, st.Pan))
            {
                if (!st.Auto)
                {
                    st.Auto = true;
                    st.Factor = 1.0;
                    st.Pan = 0;
                    if (!TryBuildBaseScale(p, true, st.Log, 1.0, out s)) return false;
                }
                else return false;
            }
            projection = p;
            scale = s;
            return true;
        }

        void DrawBaseCurve(Graphics g, PreviewGeometrySnapshot geometry, Rectangle body)
        {
            _lastBaseProjection = null;
            _lastBaseScale = null;
            _lastBaseCurveSegments.Clear();
            _lastBaseOneX = -1;
            _lastBaseOneXVisible = false;
            if (geometry == null || geometry.Tracks == null || geometry.Tracks.Length == 0) return;
            PatternTrack baseTrack = geometry.Tracks[0];
            if (baseTrack == null || baseTrack.Kind != PatternTrackKind.OsuBase) return;
            if (!baseTrack.Visible) return;   // CR-095：隐藏后不画原谱阶梯/1×
            OsuSvProjection p;
            SvTrackScale scale;
            if (!TryBuildBaseForGeometry(geometry, body, out p, out scale)) return;
            _lastBaseProjection = p;
            _lastBaseScale = scale;
            DrawReadOnlyCurve(g, geometry, body, baseTrack, p, scale);
        }

        void DrawReadOnlyCurve(Graphics g, PreviewGeometrySnapshot geometry, Rectangle body, PatternTrack track,
            OsuSvProjection p, SvTrackScale scale)
        {
            bool baseTrack = track.Kind == PatternTrackKind.OsuBase;
            Rectangle trackView = track.Rect;
            trackView.Offset(-_offset, 0);
            Rectangle clip = LayerDragTrackClip(geometry, track, body);
            if (clip.IsEmpty || clip.Width < 2) return;
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(clip);
                int left = trackView.Left + 1;
                int right = Math.Max(left, trackView.Right - 2);
                int prevX = int.MinValue;
                using (Pen pen = new Pen(BeatmapPreview.TempoGreenColor, Math.Max(1f, Ui.Sf(1.25f))))
                {
                    for (int i = 0; i < p.Segments.Count; i++)
                    {
                        OsuSvCurveSegment seg = p.Segments[i];
                        if (seg == null) continue;
                        double rel = scale.MapNormalized(seg.Sv);
                        if (rel < 0) rel = 0;
                        if (rel > 1) rel = 1;
                        int x = left + (int)Math.Round((right - left) * rel);
                        if (x < left) x = left;
                        if (x > right) x = right;
                        int yStart = (int)Math.Round(_preview.YOf(seg.StartMs));
                        int yEnd = (int)Math.Round(_preview.YOf(seg.EndMs));
                        if (baseTrack)
                            _lastBaseCurveSegments.Add(new BaseCurveTestSegment { StartMs = seg.StartMs, EndMs = seg.EndMs,
                                Sv = seg.Sv, X = x, YStart = yStart, YEnd = yEnd, HorizontalY = yStart });
                        // 横线落在本段切换时刻 StartMs，和前后竖段共用同一 Y；不再交换上下端。
                        if (prevX != int.MinValue) g.DrawLine(pen, prevX, yStart, x, yStart);
                        if (Math.Abs(yStart - yEnd) >= 1) g.DrawLine(pen, x, yEnd, x, yStart);
                        else g.DrawLine(pen, x, yStart, x, yStart + 1);
                        prevX = x;
                    }
                }
                // CR-095：只读 osu 轨 1× 参考虚线；仅在 1× 位于当前显示量程内时画。
                double oneRel = scale.MapNormalized(1.0);
                if (oneRel >= 0 && oneRel <= 1)
                {
                    int oneX = left + (int)Math.Round((right - left) * oneRel);
                    if (oneX < left) oneX = left;
                    if (oneX > right) oneX = right;
                    if (baseTrack) { _lastBaseOneX = oneX; _lastBaseOneXVisible = true; }
                    using (Pen dash = new Pen(BeatmapPreview.TempoGreenColor, Math.Max(1f, Ui.Sf(1f))))
                    {
                        dash.DashStyle = DashStyle.Dash;
                        g.DrawLine(dash, oneX, clip.Top + 1, oneX, clip.Bottom - 2);
                    }
                }
            }
            finally { g.Restore(st); }
        }

        void AdjustTrackScale(string trackId, int action)
        {
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            TrackScaleUiState state = GetTrackScaleState(target, trackId);
            bool newAuto = state.Auto;
            bool newLog = state.Log;
            double newFactor = state.Factor;
            if (action == -1 || action == 1)
            {
                newAuto = false;
                newFactor *= action == -1 ? 0.8 : 1.25;
                if (newFactor < 0.25) newFactor = 0.25;
                if (newFactor > 16.0) newFactor = 16.0;
            }
            else if (action == 0)
            {
                newAuto = true;
                newFactor = 1.0;
            }
            else if (action == 2)
            {
                newLog = !state.Log;
            }
            SvTrackScale candidate;
            double pan = newFactor < 1.0 ? state.Pan : 0;
            if (!TryBuildTrackScale(trackId, newAuto, newLog, newFactor, out candidate, pan))
            {
                if (action == 2)
                {
                    // 对数候选退化：确定性回 auto；auto 仍不可用则回 linear auto。
                    state.Auto = true;
                    state.Factor = 1.0;
                    state.Pan = 0;
                    if (!TryBuildTrackScale(trackId, true, state.Log, 1.0, out candidate))
                        state.Log = false;
                }
                else
                {
                    // 手动候选 max<=min/无曲线：no-op，不把 auto 记成 manual。
                    return;
                }
            }
            else
            {
                state.Auto = newAuto;
                state.Log = newLog;
                state.Factor = newFactor;
                state.Pan = pan;
            }
            PublishTrackDisplayScale(trackId, state);
        }

        bool CanAdjustTrackScale(string trackId, int action)
        {
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            TrackScaleUiState state = GetTrackScaleState(target, trackId);
            bool newAuto = state.Auto;
            bool newLog = state.Log;
            double newFactor = state.Factor;
            if (action == 1 || action == -1)
            {
                if (!state.Auto && ((action == 1 && state.Factor >= 16.0)
                    || (action == -1 && state.Factor <= 0.25))) return false;
                newAuto = false;
                newFactor *= action == 1 ? 1.25 : 0.8;
                if (newFactor < 0.25) newFactor = 0.25;
                if (newFactor > 16.0) newFactor = 16.0;
            }
            else if (action == 0)
            {
                newAuto = true;
                newFactor = 1.0;
            }
            else if (action == 2)
            {
                newLog = !state.Log;
            }
            SvTrackScale candidate;
            return TryBuildTrackScale(trackId, newAuto, newLog, newFactor, out candidate);
        }

        internal string ConsumeTrackScaleMenuRequest()
        {
            string id = _trackScaleMenuRequestTrackId ?? "";
            _trackScaleMenuRequestTrackId = "";
            return id;
        }

        internal void AppendTrackScaleMenuForHost(ContextMenuStrip menu, string trackId)
        {
            if (menu == null || string.IsNullOrEmpty(trackId)) return;
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            TrackScaleUiState state = GetTrackScaleState(target, trackId);
            bool hasScale = TrackHasScale(trackId);
            menu.Items.Add(new ToolStripSeparator());
            // CR-096：range/log/new 已迁移到三行表头；右键仅保留恢复自动。
            ToolStripMenuItem auto = new ToolStripMenuItem(L.T("恢复自动", "Reset to Auto"));
            auto.Enabled = hasScale && !state.Auto;
            auto.Click += delegate { AdjustTrackScale(trackId, 0); };
            menu.Items.Add(auto);
        }

        bool TryOpenTrackScaleMenu(PatternTrack track, Point screen)
        {
            if (track == null || _preview == null) return false;
            if (track.Kind != PatternTrackKind.Layer && track.Kind != PatternTrackKind.OsuBase) return false;
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            TrackScaleUiState state = GetTrackScaleState(target, track.TrackId);
            bool hasScale = TrackHasScale(track.TrackId);
            if (_trackScaleMenu != null)
            {
                try { _trackScaleMenu.Close(); } catch { }
                try { _trackScaleMenu.Dispose(); } catch { }
                _trackScaleMenu = null;
            }
            ContextMenuStrip menu = Ui.CreateContextMenu();
            menu.Font = Ui.SmallFont;
            menu.ShowItemToolTips = true;
            ToolStripMenuItem zoomIn = new ToolStripMenuItem(L.T("放大", "Zoom in"));
            zoomIn.Enabled = hasScale && CanAdjustTrackScale(track.TrackId, -1);
            zoomIn.Click += delegate { AdjustTrackScale(track.TrackId, -1); };
            menu.Items.Add(zoomIn);
            ToolStripMenuItem zoomOut = new ToolStripMenuItem(L.T("缩小", "Zoom out"));
            zoomOut.Enabled = hasScale && CanAdjustTrackScale(track.TrackId, 1);
            zoomOut.Click += delegate { AdjustTrackScale(track.TrackId, 1); };
            menu.Items.Add(zoomOut);
            ToolStripMenuItem auto = new ToolStripMenuItem(L.T("恢复自动", "Reset to Auto"));
            auto.Enabled = hasScale && !state.Auto;
            auto.Click += delegate { AdjustTrackScale(track.TrackId, 0); };
            menu.Items.Add(auto);
            ToolStripMenuItem log = new ToolStripMenuItem(L.T("对数显示", "Logarithmic Scale"));
            log.Checked = state.Log;
            log.Enabled = hasScale;
            log.Click += delegate { AdjustTrackScale(track.TrackId, 2); };
            menu.Items.Add(log);
            menu.Closed += delegate
            {
                // 不在点击消息处理中同步 Dispose：ToolStrip 回调返回后仍会访问菜单。
                // 引用保留到下一次打开或 owner Dispose 时再释放。
            };
            _trackScaleMenu = menu;
            try { menu.Show(screen); } catch { }
            return true;
        }

        internal void DisposeScaleMenuOnlyForHost()
        {
            if (_trackScaleMenu != null)
            {
                try { _trackScaleMenu.Close(); } catch { }
                try { _trackScaleMenu.Dispose(); } catch { }
                _trackScaleMenu = null;
            }
        }

        internal void DisposeScaleMenuForHost()
        {
            DisposeScaleMenuOnlyForHost();
            _trackScaleStatesByDoc = new ConditionalWeakTable<BeatmapDoc, Dictionary<string, TrackScaleUiState>>();
        }

        internal sealed class TrackRangeLabelLayout
        {
            public string TrackId = "";
            public string MinText = "";
            public string MaxText = "";
            public Rectangle MinRect;
            public Rectangle MaxRect;
            public bool Stacked;
            public bool Valid;
        }

        readonly List<TrackRangeLabelLayout> _lastTrackRangeLabels =
            new List<TrackRangeLabelLayout>();
        internal IList<TrackRangeLabelLayout> TrackRangeLabelsForTest { get { return _lastTrackRangeLabels; } }

        void DrawTrackRangeLabels(Graphics g, PreviewGeometrySnapshot geometry, Rectangle body)
        {
            _lastTrackRangeLabels.Clear();
            if (geometry == null || geometry.Tracks == null) return;
            const TextFormatFlags measureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            Font numberFont = _preview.PreviewNumberFont;
            int rowH = _preview.PreviewLayoutPixel(14);
            int inset = _preview.PreviewLayoutPixel(3);
            int gap = _preview.PreviewLayoutPixel(4);
            if (geometry.Tracks.Length > 0 && geometry.Tracks[0] != null
                && geometry.Tracks[0].Kind == PatternTrackKind.OsuBase && _lastBaseScale != null)
            {
                PatternTrack btr = geometry.Tracks[0];
                string bmin = _lastBaseScale.MinSv.ToString("0.00", CultureInfo.InvariantCulture);
                string bmax = _lastBaseScale.MaxSv.ToString("0.00", CultureInfo.InvariantCulture);
                Size bminSize = TextRenderer.MeasureText(bmin, numberFont, Size.Empty, measureFlags);
                Size bmaxSize = TextRenderer.MeasureText(bmax, numberFont, Size.Empty, measureFlags);
                int bfullLeft = btr.Rect.Left - _offset + inset;
                int bfullRight = btr.Rect.Right - _offset - inset;
                if (bfullRight > bfullLeft)
                {
                    int bLeftX = bfullLeft;
                    int bRightX = Math.Max(bfullLeft, bfullRight - bmaxSize.Width);
                    bool bSame = bLeftX + bminSize.Width + gap <= bRightX;
                    int bBaseTop = (int)Math.Round((double)(geometry.JudgeY - rowH - _preview.PreviewLayoutPixel(2)));
                    TrackRangeLabelLayout bl = new TrackRangeLabelLayout();
                    bl.TrackId = btr.TrackId ?? "base";
                    bl.MinText = bmin;
                    bl.MaxText = bmax;
                    bl.MinRect = new Rectangle(bLeftX, bSame ? bBaseTop : bBaseTop - rowH, bminSize.Width + 1, rowH);
                    bl.MaxRect = new Rectangle(bRightX, bBaseTop, bmaxSize.Width + 1, rowH);
                    bl.Stacked = !bSame;
                    bl.Valid = bl.MinRect.Top >= body.Top && bl.MaxRect.Bottom <= body.Bottom;
                    _lastTrackRangeLabels.Add(bl);
                    if (bl.Valid)
                    {
                    Rectangle bTrackView = btr.Rect;
                    bTrackView.Offset(-_offset, 0);
                    Rectangle bMinRect = Rectangle.Intersect(Rectangle.Intersect(bl.MinRect, body), bTrackView);
                    Rectangle bMaxRect = Rectangle.Intersect(Rectangle.Intersect(bl.MaxRect, body), bTrackView);
                    if (!bMinRect.IsEmpty)
                        _preview.DrawPreviewText(g, bmin, bMinRect,
                            BeatmapPreview.PatternMutedTextColor, true, StringAlignment.Near);
                    if (!bMaxRect.IsEmpty)
                        _preview.DrawPreviewText(g, bmax, bMaxRect,
                            BeatmapPreview.PatternMutedTextColor, true, StringAlignment.Far);
                    }
                }
            }
            for (int t = 0; t < geometry.Tracks.Length; t++)
            {
                PatternTrack tr = geometry.Tracks[t];
                if (tr == null || tr.Kind != PatternTrackKind.Layer) continue;
                SvTrackScale range = null;
                if (tr.IsGroup && tr.Visible)
                {
                    TrackScaleUiState state = GetTrackScaleState(_owner.SvTrackCurrentBeatmap, tr.TrackId);
                    TryBuildTrackScale(tr.TrackId, state.Auto, state.Log, state.Factor, out range, state.Pan);
                }
                else if (geometry.Bars != null)
                {
                    for (int i = 0; i < geometry.BarCount; i++)
                    {
                        PreviewBarSnapshot b = geometry.Bars[i];
                        if (b != null && b.TrackScale != null && string.Equals(b.TrackId, tr.TrackId, StringComparison.Ordinal))
                        { range = b.TrackScale; break; }
                    }
                }
                if (range == null || !(range.MaxSv > 0)) continue;
                string minText = range.MinSv.ToString("0.00", CultureInfo.InvariantCulture);
                string maxText = range.MaxSv.ToString("0.00", CultureInfo.InvariantCulture);
                Size minSize = TextRenderer.MeasureText(minText, numberFont, Size.Empty, measureFlags);
                Size maxSize = TextRenderer.MeasureText(maxText, numberFont, Size.Empty, measureFlags);
                int fullLeft = tr.Rect.Left - _offset + inset;
                int fullRight = tr.Rect.Right - _offset - inset;
                if (fullRight <= fullLeft) continue;
                int leftX = fullLeft;
                int rightX = Math.Max(fullLeft, fullRight - maxSize.Width);
                bool sameRow = leftX + minSize.Width + gap <= rightX;
                int baseTop = (int)Math.Round((double)(geometry.JudgeY - rowH - _preview.PreviewLayoutPixel(2)));
                int minTop = sameRow ? baseTop : baseTop - rowH;
                int maxTop = baseTop;
                TrackRangeLabelLayout layout = new TrackRangeLabelLayout();
                layout.TrackId = tr.TrackId ?? "";
                layout.MinText = minText;
                layout.MaxText = maxText;
                layout.MinRect = new Rectangle(leftX, minTop, minSize.Width + 1, rowH);
                layout.MaxRect = new Rectangle(rightX, maxTop, maxSize.Width + 1, rowH);
                layout.Stacked = !sameRow;
                layout.Valid = layout.MinRect.Top >= body.Top && layout.MaxRect.Bottom <= body.Bottom;
                _lastTrackRangeLabels.Add(layout);
                if (!layout.Valid) continue;
                Rectangle trackView = LayerDragTrackClip(geometry, tr, body);
                Rectangle minRect = Rectangle.Intersect(layout.MinRect, trackView);
                Rectangle maxRect = Rectangle.Intersect(layout.MaxRect, trackView);
                if (!minRect.IsEmpty)
                    _preview.DrawPreviewText(g, minText, minRect,
                        BeatmapPreview.PatternMutedTextColor, true, StringAlignment.Near);
                if (!maxRect.IsEmpty)
                    _preview.DrawPreviewText(g, maxText, maxRect,
                        BeatmapPreview.PatternMutedTextColor, true, StringAlignment.Far);
            }
        }
    }

    internal sealed partial class SvTrackHost
    {
        void AddTrackScaleMenuToSourceMenu()
        {
            if (_owner == null) return;
            MainFormPatternPainter painter = _owner.PatternPainterForHost;
            if (painter == null) return;
            string trackId = painter.ConsumeTrackScaleMenuRequest();
            if (string.IsNullOrEmpty(trackId)) return;
            painter.AppendTrackScaleMenuForHost(_sourceMenu, trackId);
        }
    }
}
