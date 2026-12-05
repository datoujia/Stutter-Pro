using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        readonly List<PatternHeaderHitTargetForTest> _headerHitTargets = new List<PatternHeaderHitTargetForTest>();
        internal IList<PatternHeaderHitTargetForTest> HeaderHitTargetsForTest { get { return _headerHitTargets; } }
        internal int HeaderDragInsertIndexForTest { get { return _headerDragActive ? _headerDragTargetIndex : -1; } }
        internal Rectangle HeaderDragInsertLineForTest { get { return _headerDragInsertLine; } }
        internal bool HeaderDragActiveForTest { get { return _headerDragActive; } }
        internal string LastHeaderRenameRequestForTest { get; private set; }
        internal bool SvBaseVisibleForTest
        {
            get
            {
                BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
                return target == null || target.SvBaseVisible;
            }
        }

        bool _headerDragActive;
        Doc _headerDragProject;
        BeatmapDoc _headerDragTarget;
        string _headerDragLayerId = "";
        ICollection<string> _headerDragIds;
        int _headerDragGrabIndex;
        bool _headerDragCanDelete;
        int _headerDragSourceIndex = -1;
        int _headerDragTargetIndex = -1;
        Rectangle _headerDragInsertLine;
        SvBarEditSession _headerDragSession;
        Timer _headerTipTimer;
        string _headerTipText = "";
        Point _headerTipPoint;

        void BeginHeaderPaint()
        {
            _headerHitTargets.Clear();
        }

        void DrawTrackHeader(Graphics g, PatternTrack t, Rectangle view)
        {
            if (t == null || t.Rect.IsEmpty) return;
            bool selected = _selectedTrackIds.Contains(t.TrackId);
            bool hover = string.Equals(t.TrackId, _hoverId, StringComparison.Ordinal);
            Rectangle row1 = t.HeaderRow1Rect; row1.Offset(-_offset, 0);
            Rectangle row2 = t.HeaderRow2Rect; row2.Offset(-_offset, 0);
            Rectangle title = t.HeaderTitleRect; title.Offset(-_offset, 0);
            Color rowBg = selected ? BeatmapPreview.PatternTrackSelectedColor
                : (hover ? BeatmapPreview.PatternTrackHoverColor : BeatmapPreview.PatternStageColor);
            using (SolidBrush b = new SolidBrush(rowBg))
            {
                g.FillRectangle(b, Rectangle.Intersect(row1, view));
                g.FillRectangle(b, Rectangle.Intersect(row2, view));
            }
            using (SolidBrush b = new SolidBrush(BeatmapPreview.PatternBgColor))
                g.FillRectangle(b, Rectangle.Intersect(title, view));
            using (Pen sep = new Pen(BeatmapPreview.PatternStageEdgeColor))
            {
                if (!row1.IsEmpty) g.DrawLine(sep, row1.Left, row1.Bottom - 1, row1.Right, row1.Bottom - 1);
                if (!row2.IsEmpty) g.DrawLine(sep, row2.Left, row2.Bottom - 1, row2.Right, row2.Bottom - 1);
            }
            DrawHeaderButton(g, t, view, PatternHeaderButtonKind.Decrease, t.HeaderDecreaseRect);
            DrawHeaderButton(g, t, view, PatternHeaderButtonKind.Drag, t.HeaderDragHandleRect);
            DrawHeaderButton(g, t, view, PatternHeaderButtonKind.Increase, t.HeaderIncreaseRect);
            DrawHeaderButton(g, t, view, PatternHeaderButtonKind.Visible, t.HeaderVisibleRect);
            DrawHeaderButton(g, t, view, PatternHeaderButtonKind.Log, t.HeaderLogRect);
            DrawHeaderButton(g, t, view, PatternHeaderButtonKind.NewLayer, t.HeaderNewLayerRect);
            if (!Rectangle.Intersect(title, view).IsEmpty)
            {
                _preview.DrawPreviewText(g, t.FullTitle ?? "", Rectangle.Intersect(title, view),
                    BeatmapPreview.PatternTextColor, false, StringAlignment.Near);
            }
        }

        void ClearHeaderHoverStateForHost()
        {
            _hoverHeaderTrackId = "";
            _hoverHeaderKind = null;
            _hoverHeaderTitle = false;
            HideHeaderTip();
        }

        void HideHeaderTip()
        {
            _headerTipText = "";
            if (_headerTipTimer != null) _headerTipTimer.Stop();
            HideTip();
        }

        bool HeaderTargetWritable()
        {
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            return target != null && !target.SvUnsupported;
        }

        void DrawHeaderButton(Graphics g, PatternTrack t, Rectangle view,
            PatternHeaderButtonKind kind, Rectangle contentRect)
        {
            if (contentRect.Width <= 0) return;
            bool enabled = HeaderButtonEnabled(t, kind);
            bool log = kind == PatternHeaderButtonKind.Log && IsHeaderLogarithmic(t);
            _headerHitTargets.Add(new PatternHeaderHitTargetForTest
            {
                Kind = kind,
                Rect = contentRect,
                Enabled = enabled,
                Tooltip = HeaderTooltip(t, kind, log)
            });
            Rectangle r = contentRect;
            r.Offset(-_offset, 0);
            Rectangle clipped = Rectangle.Intersect(r, view);
            if (clipped.Width <= 0 || clipped.Height <= 0) return;
            bool hover = _hoverHeaderTrackId == (t.TrackId ?? "") && _hoverHeaderKind == kind;
            if (hover && enabled)
            {
                using (SolidBrush hb = new SolidBrush(BeatmapPreview.PatternTrackHoverColor))
                    g.FillRectangle(hb, clipped);
            }
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(clipped, CombineMode.Intersect);
                DrawHeaderIcon(g, kind, r, enabled, t.Visible, log, t.MixedVisibility);
            }
            finally { g.Restore(state); }
        }

        bool HeaderButtonEnabled(PatternTrack t, PatternHeaderButtonKind kind)
        {
            if (t == null || !HeaderTargetWritable()) return false;
            string id = t.TrackId ?? "";
            switch (kind)
            {
                case PatternHeaderButtonKind.Decrease:
                    return TrackHasScale(id) && CanAdjustTrackScale(id, 1);
                case PatternHeaderButtonKind.Increase:
                    return TrackHasScale(id) && CanAdjustTrackScale(id, -1);
                case PatternHeaderButtonKind.Log:
                    return TrackHasScale(id);
                case PatternHeaderButtonKind.Drag:
                    return t.Kind == PatternTrackKind.Layer;
                default:
                    return true;
            }
        }

        bool IsHeaderLogarithmic(PatternTrack t)
        {
            BeatmapDoc doc = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            Dictionary<string, TrackScaleUiState> group;
            TrackScaleUiState state;
            return doc != null && _trackScaleStatesByDoc.TryGetValue(doc, out group)
                && group.TryGetValue(t.TrackId ?? "", out state) && state.Log;
        }

        string HeaderTooltip(PatternTrack t, PatternHeaderButtonKind kind, bool log)
        {
            bool baseTrack = t.Kind == PatternTrackKind.OsuBase;
            switch (kind)
            {
                case PatternHeaderButtonKind.Decrease: return L.T("缩小", "Zoom out");
                case PatternHeaderButtonKind.Drag: return baseTrack ? L.T("原谱只读轨不能拖动", "The original read-only track is fixed in place.") : L.T("拖动调整图层顺序", "Drag to reorder layers");
                case PatternHeaderButtonKind.Increase: return L.T("放大", "Zoom in");
                case PatternHeaderButtonKind.Visible:
                    if (t.MixedVisibility) return L.T("部分图层可见，点击统一设置", "Some layers are visible. Click to change them together.");
                    if (baseTrack) return t.Visible ? L.T("隐藏原谱只读轨（隐藏后不参与最终合成）", "Hide the original SV track and exclude it from output") : L.T("显示原谱只读轨", "Show the original SV track");
                    return t.Visible ? L.T("使图层退出合成", "Exclude this layer from output") : L.T("使图层参与合成", "Include this layer in output");
                case PatternHeaderButtonKind.Log:
                    return log ? L.T("当前：对数显示｜点击切换为线性", "Logarithmic scale. Click for linear.") : L.T("当前：线性显示｜点击切换为对数", "Linear scale. Click for logarithmic.");
                default: return L.T("新建图层", "Add Layer");
            }
        }

        void DrawHeaderIcon(Graphics g, PatternHeaderButtonKind kind, Rectangle r, bool enabled, bool visible, bool log, bool mixed)
        {
            Color c = enabled ? (kind == PatternHeaderButtonKind.Log && log ? Ui.Accent : BeatmapPreview.PatternTextColor)
                : BeatmapPreview.PatternMutedTextColor;
            int cx = r.Left + r.Width / 2;
            int cy = r.Top + r.Height / 2;
            int s = Math.Max(2, Math.Min(Math.Min(r.Width, r.Height) / 2 - 1, _preview.PreviewLayoutPixel(6)));
            using (Pen pen = new Pen(c, Math.Max(.75f, _preview.PreviewLayoutPixel(1.25f))))
            {
                switch (kind)
                {
                    case PatternHeaderButtonKind.Decrease:
                        g.DrawLine(pen, cx - s, cy, cx + s, cy);
                        break;
                    case PatternHeaderButtonKind.Increase:
                        g.DrawLine(pen, cx - s, cy, cx + s, cy);
                        g.DrawLine(pen, cx, cy - s, cx, cy + s);
                        break;
                    case PatternHeaderButtonKind.Drag:
                        PreviewControlGlyph.Draw(g, r, PreviewControlGlyphKind.Drag, _preview.PreviewLayoutPixel(1f), c);
                        break;
                    case PatternHeaderButtonKind.Visible:
                        VisibilityGlyph.Draw(g,VisibilityGlyph.Fit(r,_preview.PreviewLayoutPixel(20f)),mixed?VisibilityGlyphState.Mixed:visible?VisibilityGlyphState.Open:VisibilityGlyphState.Closed,c);
                        break;
                    case PatternHeaderButtonKind.Log:
                        PreviewControlGlyph.Draw(g, r, log ? PreviewControlGlyphKind.Log : PreviewControlGlyphKind.Linear,
                            _preview.PreviewLayoutPixel(1f), c);
                        break;
                    default:
                        g.DrawRectangle(pen, cx - s, cy - s, s * 2, s * 2);
                        g.DrawLine(pen, cx - s / 2, cy, cx + s / 2, cy);
                        g.DrawLine(pen, cx, cy - s / 2, cx, cy + s / 2);
                        break;
                }
            }
        }

        internal static PatternHeaderButtonKind? HeaderButtonAt(PatternTrack track, Point content)
        {
            if (track == null) return null;
            if (track.HeaderDecreaseRect.Contains(content)) return PatternHeaderButtonKind.Decrease;
            if (track.HeaderDragHandleRect.Contains(content)) return PatternHeaderButtonKind.Drag;
            if (track.HeaderIncreaseRect.Contains(content)) return PatternHeaderButtonKind.Increase;
            if (track.HeaderVisibleRect.Contains(content)) return PatternHeaderButtonKind.Visible;
            if (track.HeaderLogRect.Contains(content)) return PatternHeaderButtonKind.Log;
            if (track.HeaderNewLayerRect.Contains(content)) return PatternHeaderButtonKind.NewLayer;
            return null;
        }

        bool HandleHeaderDown(PreviewGeometrySnapshot geo, PreviewPatternPointerEvent e, Point content)
        {
            PatternTrack track = geo.TrackAtHeaderContent(content);
            if (track == null) return false;
            if (track.HeaderTitleRect.Contains(content))
            {
                bool toggle = e.Control;
                SelectTrack(track.TrackId, toggle);
                if (!toggle && e.Clicks >= 2 && track.Kind == PatternTrackKind.Layer) BeginHeaderRename(track);
                return true;
            }
            PatternHeaderButtonKind? kind = HeaderButtonAt(track, content);
            if (!kind.HasValue) return true;
            if (!HeaderButtonEnabled(track, kind.Value)) return true;
            switch (kind.Value)
            {
                case PatternHeaderButtonKind.Decrease:
                    AdjustTrackScale(track.TrackId, 1);
                    return true;
                case PatternHeaderButtonKind.Increase:
                    AdjustTrackScale(track.TrackId, -1);
                    return true;
                case PatternHeaderButtonKind.Visible:
                    if (track.Kind == PatternTrackKind.OsuBase) ToggleBaseVisibleFromHeader(track);
                    else if (track.IsGroup) ToggleLayerGroupFromHeader(track);
                    else ToggleLayerVisibleFromHeader(track);
                    return true;
                case PatternHeaderButtonKind.Log:
                    AdjustTrackScale(track.TrackId, 2);
                    return true;
                case PatternHeaderButtonKind.NewLayer:
                    _owner.CreateSvLayerFromPatternMenu();
                    InvalidatePattern();
                    return true;
                case PatternHeaderButtonKind.Drag:
                    BeginHeaderDrag(geo, track, e.Location);
                    return true;
            }
            return true;
        }

        bool HandleHeaderMove(PreviewGeometrySnapshot geo, PreviewPatternPointerEvent e, Point content)
        {
            PatternTrack track = geo.TrackAtHeaderContent(content);
            OnHeaderHover(track, HeaderButtonAt(track, content), e.Location);
            return track != null;
        }

        void OnHeaderHover(PatternTrack track, PatternHeaderButtonKind? kind, Point location)
        {
            string id = track == null ? "" : (track.TrackId ?? "");
            bool title = track != null && track.HeaderTitleRect.Contains(new Point(location.X + _offset, location.Y));
            bool changed = !string.Equals(_hoverHeaderTrackId, id, StringComparison.Ordinal) || _hoverHeaderKind != kind || _hoverHeaderTitle != title;
            Point tipPoint = new Point(location.X + Ui.S(10), location.Y + Ui.S(14));
            if (!changed && (_headerTipText.Length == 0 || tipPoint == _headerTipPoint)) return;

            // 同一按钮内也以最后一次鼠标位置为准，停留后才显示。
            string tipText = _headerTipText;
            HideHeaderTip();
            if (changed)
            {
                _hoverHeaderTrackId = id;
                _hoverHeaderKind = kind;
                _hoverHeaderTitle = title;
                tipText = kind.HasValue && HeaderButtonEnabled(track, kind.Value)
                    ? HeaderTooltip(track, kind.Value, kind == PatternHeaderButtonKind.Log && IsHeaderLogarithmic(track))
                    : (title ? track.FullTitle ?? "" : "");
                InvalidatePattern();
            }
            if (tipText.Length == 0) return;
            _headerTipText = tipText;
            _headerTipPoint = tipPoint;
            EnsureHeaderTipTimer();
            _headerTipTimer.Start();
        }

        void EnsureHeaderTipTimer()
        {
            if (_headerTipTimer != null) return;
            _headerTipTimer = new Timer();
            _headerTipTimer.Interval = 500;
            _headerTipTimer.Tick += delegate
            {
                _headerTipTimer.Stop();
                if (string.IsNullOrEmpty(_headerTipText) || _preview == null) return;
                try { _tip.Show(_headerTipText, _preview, _headerTipPoint, 3000); } catch { }
            };
        }

        void DisposeHeaderResources()
        {
            if (_headerTipTimer != null) { try { _headerTipTimer.Stop(); _headerTipTimer.Dispose(); } catch { } _headerTipTimer = null; }
            CancelHeaderDrag();
            if (_headerDragAnimationTimer != null) _headerDragAnimationTimer.Dispose();
            _headerDragAnimationTimer = null;
            _headerHitTargets.Clear();
        }

        void ToggleBaseVisibleFromHeader(PatternTrack track)
        {
            Doc project = _owner == null ? null : _owner.SvTrackProject;
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) return;
            SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
            bool changed;
            string error;
            if (!session.SetBaseVisible(!target.SvBaseVisible, out changed, out error))
            {
                _owner.SetPatternEditStatus(L.T("原谱轨可见性失败：", "Could not change original SV track visibility: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            if (!changed) { InvalidatePattern(); return; }
            if (!session.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("原谱轨可见性失败：", "Could not change original SV track visibility: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(target.SvBaseVisible ? L.T("已显示原谱只读轨", "Original SV track shown") : L.T("已隐藏原谱只读轨（不参与最终合成）", "Original SV track hidden and excluded from output"), false);
            InvalidatePattern();
        }

        void BeginHeaderRename(PatternTrack track)
        {
            if (track == null || track.Kind != PatternTrackKind.Layer) return;
            Doc project = _owner == null ? null : _owner.SvTrackProject;
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            SvLayerData layer = FindLayerForHeader(target, track.TrackId);
            if (layer == null && !track.IsGroup) return;
            string oldName = track.IsGroup ? track.FullTitle : layer.Name ?? "";
            LastHeaderRenameRequestForTest = (track.TrackId ?? "") + "|" + oldName;
            string layerId = track.TrackId ?? "";
            InlineNameEditor.Begin(_preview, delegate
            {
                if (!object.ReferenceEquals(project, _owner.SvTrackProject)
                    || !object.ReferenceEquals(target, _owner.SvTrackCurrentBeatmap)) return Rectangle.Empty;
                PreviewGeometrySnapshot geometry = _preview.BuildPatternGeometrySnapshot();
                foreach (PatternTrack current in geometry.Tracks)
                {
                    if (current.TrackId != layerId) continue;
                    Rectangle bounds = current.HeaderTitleRect;
                    bounds.Offset(-_offset, 0);
                    // Keep the standard text height inside the header, above the note/data area.
                    bounds.Y = bounds.Bottom - InputStyle.BoxHeight;
                    bounds.Height = InputStyle.BoxHeight;
                    bounds.Inflate(-Ui.S(1), 0);
                    return Rectangle.Intersect(bounds, geometry.PatternRect);
                }
                return Rectangle.Empty;
            }, oldName, track.IsGroup ? L.T("图层组名称", "Layer group name") : L.T("图层名称", "Layer name"), delegate(string name)
            {
                if (name.Length == 0) { _owner.SetPatternEditStatus(L.T("图层名称不能为空", "Enter a layer name."), true); return false; }
                if (string.Equals(name, oldName, StringComparison.Ordinal)) return true;
                if (!object.ReferenceEquals(project, _owner.SvTrackProject)
                    || !object.ReferenceEquals(target, _owner.SvTrackCurrentBeatmap)) return false;
                ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
                if (provider == null) return false;
                SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
                bool changed;
                string error;
                bool renamed = track.IsGroup
                    ? session.RenameLayerGroup(layerId, name, out changed, out error)
                    : session.RenameLayer(layerId, name, out changed, out error);
                if (!renamed || !changed)
                {
                    if (!string.IsNullOrEmpty(error)) _owner.SetPatternEditStatus(L.T("重命名图层失败：", "Could not rename the layer: ") + error, true);
                    return false;
                }
                if (!session.TryCommit(out error))
                {
                    _owner.SetPatternEditStatus(L.T("重命名图层失败：", "Could not rename the layer: ") + error, true);
                    return false;
                }
                _owner.RefreshSvTrackHost();
                _owner.SetPatternEditStatus(L.T("已重命名图层", "Layer renamed"), false);
                return true;
            });
        }

        static SvLayerData FindLayerForHeader(BeatmapDoc target, string layerId)
        {
            if (target == null || target.SvLayers == null || string.IsNullOrEmpty(layerId)) return null;
            for (int i = 0; i < target.SvLayers.Count; i++)
                if (target.SvLayers[i] != null && string.Equals(target.SvLayers[i].Id, layerId, StringComparison.Ordinal))
                    return target.SvLayers[i];
            return null;
        }

        void BeginHeaderDrag(PreviewGeometrySnapshot geo, PatternTrack track, Point location)
        {
            if (geo == null || track == null || track.Kind != PatternTrackKind.Layer) return;
            Doc project = _owner == null ? null : _owner.SvTrackProject;
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported || target.SvLayers == null) return;
            ICollection<string> ids = TrackSelectionFor(track.TrackId);
            var tracks = SvLayerTrack.Collect(target.SvLayers);
            int index;
            if (!SvLayerTrack.TryFindSelection(tracks, ids, false, out index)) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) return;
            CancelHeaderDrag();
            _headerDragProject = project;
            _headerDragTarget = target;
            _headerDragLayerId = tracks[index].Id;
            _headerDragIds = ids;
            _headerDragGrabIndex = track.Index - 1 - index;
            _headerDragCanDelete = ids.Count == 1 && !track.IsGroup;
            _headerDragSourceIndex = index;
            _headerDragTargetIndex = index;
            _headerDragSession = new SvBarEditSession(project, target.Id, provider);
            _headerDragActive = true;
            _headerDragInsertLine = Rectangle.Empty;
            StartHeaderDragPreview(track, location, geo.Tracks.Length);
        }

        void UpdateHeaderDrag(PreviewGeometrySnapshot geo, Point location)
        {
            _headerDragPointer = location;
            int contentX = location.X + _offset;
            int targetIndex = _headerDragTargetIndex;
            for (int i = 1; i < geo.Tracks.Length; i++)
            {
                PatternTrack t = geo.Tracks[i];
                if (t == null || t.Rect.IsEmpty) continue;
                if (contentX >= t.Rect.Left && contentX < t.Rect.Right)
                {
                    targetIndex = Math.Max(0, Math.Min(i - 1 - _headerDragGrabIndex,
                        geo.Tracks.Length - 1 - _headerDragIds.Count));
                    break;
                }
            }
            RetargetHeaderDragPreview(targetIndex, geo.Tracks.Length);
            if (targetIndex < 0 || targetIndex == _headerDragSourceIndex)
            {
                _headerDragInsertLine = Rectangle.Empty;
            }
            else
            {
                int trackIndex = targetIndex + 1;
                int x = trackIndex < geo.Tracks.Length ? geo.Tracks[trackIndex].Rect.Left : geo.Tracks[geo.Tracks.Length - 1].Rect.Right;
                _headerDragInsertLine = new Rectangle(x, geo.Tracks[0].Rect.Top,
                    Math.Max(1, _preview.PreviewLayoutPixel(2)), geo.Tracks[0].HeaderHeight);
            }
            InvalidateLayerDragFeedback();
        }

        bool CompleteHeaderDrag(PreviewGeometrySnapshot geo, PreviewPatternPointerEvent pointer)
        {
            bool delete = _headerDragCanDelete && IsHeaderLayerDeletePoint(pointer.Location, _preview.PatternDropBounds);
            if (!delete) UpdateHeaderDrag(geo, pointer.Location);
            int source = _headerDragSourceIndex;
            int target = _headerDragTargetIndex;
            string layerId = _headerDragLayerId;
            ICollection<string> ids = _headerDragIds;
            SvBarEditSession session = _headerDragSession;
            Doc project = _headerDragProject;
            BeatmapDoc targetDoc = _headerDragTarget;
            long chartGeneration = _headerDragChartGeneration;
            int contextVersion = _headerDragContextVersion;
            CancelHeaderDrag();
            if (session == null || !PatternGestureContextCurrent(project, targetDoc, chartGeneration, contextVersion))
                return true;
            if (delete)
            {
                pointer.AfterCaptureReleased = delegate
                {
                    DeleteReleasedHeaderLayer(session, project, targetDoc, layerId, chartGeneration, contextVersion);
                };
                return true;
            }
            if (target < 0 || target == source) return true;
            string error;
            bool changed;
            if (!session.MoveLayerTracks(ids, target, out changed, out error) || !changed || !session.TryCommit(out error))
            {
                if (!string.IsNullOrEmpty(error)) _owner.SetPatternEditStatus(L.T("图层拖动失败：", "Could not reorder layers: ") + error, true);
                InvalidatePattern();
                return true;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(L.T("已调整图层顺序", "Layers reordered"), false);
            InvalidatePattern();
            return true;
        }

        void CancelHeaderDrag()
        {
            bool wasActive = _headerDragActive;
            _headerDragActive = false;
            if (_headerDragAnimationTimer != null) _headerDragAnimationTimer.Stop();
            _headerDragProject = null;
            _headerDragTarget = null;
            _headerDragLayerId = "";
            _headerDragIds = null;
            _headerDragCanDelete = false;
            _headerDragSourceIndex = -1;
            _headerDragTargetIndex = -1;
            _headerDragInsertLine = Rectangle.Empty;
            _headerDragSession = null;
            if (wasActive) InvalidateLayerDragFeedback();
        }

        void DrawHeaderDragInsert(Graphics g, PreviewGeometrySnapshot geo, Rectangle view)
        {
            if (!_headerDragActive || _headerDragInsertLine.IsEmpty) return;
            Rectangle r = _headerDragInsertLine;
            r.Offset(-_offset, 0);
            r = Rectangle.Intersect(r, view);
            if (r.IsEmpty) return;
            using (SolidBrush b = new SolidBrush(BeatmapPreview.PatternAccentColor)) g.FillRectangle(b, r);
        }

        PatternHeaderButtonKind? _hoverHeaderKind;
        bool _hoverHeaderTitle;
        string _hoverHeaderTrackId = "";
    }
}
