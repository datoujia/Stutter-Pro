using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainFormPatternPainter
    {
        // ---- T287：04B-B 生产编辑（draft/提交/删除；无第二 provider/Undo） ----
        static bool Finite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        // T295：按下时固定编辑会话/目标/层/源；mouseup 只消费该会话，避免吃新基线。
        Doc _dragProject;
        BeatmapDoc _dragTarget;
        SvBarEditSession _dragSession;
        string _dragLayerId = "";
        string _draftLayerId = "";
        SvBatchMappingData _dragBatch;
        bool _dragSettings;
        OsuChart _dragChart;
        string _dragSourceId = "";
        string _dragGroupId = "";
        Point _draftLastPoint;

        bool BindDraftTarget()
        {
            _dragProject = _owner.SvTrackProject;
            _dragTarget = _owner.SvTrackCurrentBeatmap;
            return _dragProject != null && _dragTarget != null;
        }

        bool BindDraftSession(out string error)
        {
            error = "";
            if (!BindDraftTarget())
            {
                error = L.T("编辑目标已失效", "The edit target is no longer available.");
                return false;
            }
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null)
            {
                error = L.T("编辑目标已失效", "The edit target is no longer available.");
                return false;
            }
            _dragSession = new SvBarEditSession(_dragProject, _dragTarget.Id, provider);
            return true;
        }

        void ClearDragSession()
        {
            _dragSession = null;
            _dragProject = null;
            _dragTarget = null;
            _dragLayerId = "";
            _draftLayerId = "";
            _dragBatch = null;
            _dragMembers = null;
            _dragMemberTracks.Clear();
            _dragTrackOffsets.Clear();
            _dragSettings = false;
            _dragChart = null;
            _dragSourceId = "";
            _dragGroupId = "";
            _creatingBatch = false;
            _creatingCompound = false;
            _draftBatchChart = null;
        }

        double SnapDraftTime(double time)
        {
            double best = time;
            double bestDisplayTime = time;
            double bestDist = double.MaxValue;
            bool generated = _owner.MappingTool == SvMappingTool.Batch || _owner.MappingTool == SvMappingTool.Composite;
            bool has = false;
            if (_lastGrid != null && _lastGrid.GridVisible && _lastGrid.GridOpacity > 0 && _lastGrid.HasValidLines
                && _lastGrid.Lines != null)
            {
                for (int i = 0; i < _lastGrid.Lines.Count; i++)
                {
                    var line = _lastGrid.Lines[i];
                    double t = line.Time;
                    double d = Math.Abs(t - time);
                    if (d < bestDist || (Math.Abs(d - bestDist) < 1e-9 && t < bestDisplayTime))
                    {
                        best = generated ? line.ExactTime : t;
                        bestDisplayTime = t;
                        bestDist = d;
                        has = true;
                    }
                }
            }
            if (_lastLines != null)
            {
                if (_lastLines.RenderNotes && _lastLines.NotePrimitives != null)
                    for (int i = 0; i < _lastLines.NotePrimitives.Count; i++)
                    {
                        double t = _lastLines.NotePrimitives[i].TimeMs;
                        double d = Math.Abs(t - time);
                        if (d < bestDist || (Math.Abs(d - bestDist) < 1e-9 && t < bestDisplayTime))
                        { best = bestDisplayTime = t; bestDist = d; has = true; }
                    }
            }
            if (!has) return time;
            return best;
        }

        void CancelBarDraft()
        {
            _draggingBar = false;
            _creatingBar = false;
            _dragKind = PreviewBarHitKind.None;
            _dragBarId = "";
            _dragTrackIndex = -1;
            _draftInvalid = false;
            _draftError = "";
            _dragMoved = false;
            ClearDragSession();
            InvalidatePattern();
        }

        internal void ReleaseDraftAndCapture()
        {
            bool hadDraft = BrushActive || _draggingBar || _creatingBar || _dragSession != null;
            CancelBrush();
            CancelBarDraft();
            if (hadDraft && _preview != null)
                _preview.ReleasePatternCapture();
        }

        void BeginBarDrag(PreviewGeometrySnapshot geo, PreviewBarHit hit, Point point)
        {
            if (geo == null || hit == null || hit.Bar == null) return;
            string guardError = L.T("编辑目标已失效", "The edit target is no longer available.");
            string guardLayer = hit.Bar.TrackId;
            bool batch = hit.Bar.Kind == PreviewMappingBarKind.BatchOuter;
            bool settingsDraft = _owner.HasMappingEditor && hit.Bar.Id == _owner.MappingEditorBarId;
            bool writable = batch || settingsDraft ? IsLayerVisibleNow(guardLayer, out guardError)
                : CanWriteBarNow(hit.Bar.Id, out guardLayer, out guardError);
            if (!writable)
            {
                _owner.SetPatternEditStatus(guardError, true);
                return;
            }
            string bindError = L.T("编辑目标已失效", "The edit target is no longer available.");
            if (!(settingsDraft ? BindDraftTarget() : BindDraftSession(out bindError)))
            {
                _owner.SetPatternEditStatus(bindError, true);
                return;
            }
            _draftLayerId = _dragLayerId = guardLayer;
            _dragSettings = settingsDraft;
            if (batch && !settingsDraft)
            {
                SvLayerData layer = FindLayerForHeader(_dragTarget, _dragLayerId);
                _dragBatch = layer == null ? null : layer.Batches.Find(item => item != null && item.Id == hit.Bar.Id);
                _dragChart = _preview.Chart;
                if (_dragBatch == null || _dragChart == null)
                {
                    ClearDragSession();
                    _owner.SetPatternEditStatus(L.T("批量条编辑目标已失效", "The batch mapping is no longer available."), true);
                    return;
                }
            }
            _dragBarId = hit.Bar.Id;
            if (!settingsDraft && _selectedMappingIds.Count > 1)
            {
                _dragMembers = new List<PreviewBarSnapshot>(_selectedMappingIds.Count);
                foreach (string id in _selectedMappingIds) _dragMembers.Add(_mappingsById[id]);
                _dragAnchorTrack = hit.Bar.TrackIndex;
                PrepareMultiTrackOffsets(geo);
            }
            _dragKind = _dragMembers == null ? hit.Kind : PreviewBarHitKind.Body;
            _dragTrackIndex = hit.Bar.TrackIndex;
            _dragOrigStart = hit.Bar.StartMs;
            _dragOrigEnd = hit.Bar.EndMs;
            _draftStart = hit.Bar.StartMs;
            _draftEnd = hit.Bar.EndMs;
            _dragStartPoint = point;
            _dragStartTime = _preview.TimeAtY(point.Y);
            _dragMoved = false;
            _draftInvalid = false;
            _draftError = "";
            _draggingBar = true;
            _creatingBar = false;
            InvalidatePattern();
        }

        bool BeginBarCreate(PreviewGeometrySnapshot geo, PatternTrack track, Point point, bool batch, bool exact)
        {
            if (geo == null || track == null || !track.EditableBody) return false;
            if (!track.Visible)
            {
                _owner.SetPatternEditStatus(L.T("图层已隐藏，不能新建长条", "Show the layer before creating a mapping."), true);
                return true;
            }
            string visibleError;
            if (!IsLayerVisibleNow(track.TrackId, out visibleError))
            {
                _owner.SetPatternEditStatus(visibleError, true);
                return true;
            }
            bool compound = _owner.MappingTool == SvMappingTool.Composite;
            string source = compound ? "" : _owner.PatternSelectedSourceId;
            if (!compound && string.IsNullOrEmpty(source))
            {
                _owner.SetPatternEditStatus(L.T("请先在映射管理器或右键菜单选择源图案", "Choose a source pattern in the Mapping Manager or the context menu first."), true);
                return true;
            }
            string bindError;
            string groupId = compound ? "" : _owner.MappingSourceGroupId;
            double time = _preview.TimeAtY(point.Y);
            double anchor = Math.Max(0, exact ? time : SnapDraftTime(time));
            bool bound = batch
                ? BindBatchDraft(track.TrackId, source, groupId, anchor, compound, out bindError)
                : BindDraftSession(out bindError);
            if (!bound)
            {
                ClearDragSession();
                _owner.SetPatternEditStatus(bindError, true);
                return true;
            }
            _dragSourceId = source;
            _dragGroupId = groupId;
            _draftLayerId = _dragLayerId = track.TrackId ?? "";
            _dragTrackIndex = track.Index;
            _draftStart = anchor;
            _draftEnd = _draftStart;
            _dragStartPoint = point;
            _draftLastPoint = point;
            _draftExact = exact;
            _dragStartTime = _draftStart;
            _dragMoved = false;
            _draftInvalid = false;
            _draftError = "";
            _creatingBar = true;
            _creatingBatch = batch;
            _creatingCompound = compound;
            _draggingBar = false;
            _dragKind = PreviewBarHitKind.Body;
            InvalidatePattern();
            return true;
        }

        bool ResizingBar
        {
            get { return _draggingBar && (_dragKind == PreviewBarHitKind.Head || _dragKind == PreviewBarHitKind.HeadHandle
                || _dragKind == PreviewBarHitKind.Tail || _dragKind == PreviewBarHitKind.TailHandle); }
        }

        bool _draftExact;
        bool DrawingOrResizingBar { get { return _creatingBar || ResizingBar; } }

        internal void UpdateMappingTimeAfterWheel(Point point, bool exact)
        {
            if (DrawingOrResizingBar) UpdateBarDraft(point, true, exact);
        }

        internal void UpdateMappingTimeModifier(bool exact)
        {
            if (DrawingOrResizingBar && (_dragMoved || _draftLastPoint != _dragStartPoint))
                UpdateBarDraft(_draftLastPoint, true, exact);
            else if (_creatingBar) _draftExact = exact;
        }

        void UpdateBarDraft(Point point, bool invalidate = true, bool exact = false)
        {
            if (!_draggingBar && !_creatingBar) return;
            _draftLastPoint = point;
            _draftExact = exact;
            double t = _preview.TimeAtY(point.Y);
            if (_creatingBar)
            {
                double end = Math.Max(0, exact ? t : SnapDraftTime(t));
                _draftStart = Math.Min(_dragStartTime, end);
                _draftEnd = Math.Max(_dragStartTime, end);
            }
            else
            {
                double delta = t - _dragStartTime;
                double len = _dragOrigEnd - _dragOrigStart;
                if (_dragKind == PreviewBarHitKind.Head || _dragKind == PreviewBarHitKind.HeadHandle)
                {
                    _draftStart = exact ? t : SnapDraftTime(_dragOrigStart + delta);
                    _draftEnd = _dragOrigEnd;
                }
                else if (_dragKind == PreviewBarHitKind.Tail || _dragKind == PreviewBarHitKind.TailHandle)
                {
                    _draftEnd = exact ? t : SnapDraftTime(_dragOrigEnd + delta);
                    _draftStart = _dragOrigStart;
                }
                else
                {
                    _draftStart = delta == 0 ? _dragOrigStart : SnapDraftTime(_dragOrigStart + delta);
                    _draftEnd = delta == 0 ? _dragOrigEnd : _draftStart + len;
                    PreviewGeometrySnapshot geo = _lastGeometry;
                    Rectangle body = geo == null ? Rectangle.Empty : VisibleBodyContent(geo);
                    Point content = new Point(point.X + _offset, body.Top);
                    if (_dragMembers != null && geo != null)
                        ClampMultiTrack(geo, content.X);
                    else
                    {
                        PatternTrack target = !body.IsEmpty && body.Contains(content) ? geo.TrackAtContent(content) : null;
                        _draftLayerId = target != null && target.EditableBody ? target.TrackId : "";
                        if (target != null && target.EditableBody) _dragTrackIndex = target.Index;
                    }
                }
            }
            if (_creatingBatch) _dragMoved |= point != _dragStartPoint || _draftEnd > _draftStart;
            else _dragMoved = Math.Abs(_draftStart - _dragOrigStart) > 1e-9
                || Math.Abs(_draftEnd - _dragOrigEnd) > 1e-9 || _creatingBar || _draftLayerId != _dragLayerId;
            if (invalidate) InvalidatePattern();
        }

        bool CommitBarDraft(PreviewPatternPointerEvent pointer)
        {
            if (!_draggingBar && !_creatingBar) return false;
            bool creating = _creatingBar;
            string barId = _dragBarId;
            int trackIndex = _dragTrackIndex;
            double start = _draftStart;
            double end = _draftEnd;
            bool moved = _dragMoved;
            _draggingBar = false;
            _creatingBar = false;
            if (!moved)
            {
                CancelBarDraft();
                return false;
            }
            if (_dragMembers != null) return CommitMultiBarDraft(pointer);
            if (trackIndex < 0 || !Finite(start) || !Finite(end) || start < 0 || !(end > start))
            {
                ClearDragSession();
                SetDraftError(L.T("时间无效：Start 必须早于 End", "Start time must precede end time."));
                return false;
            }
            if (_dragSettings)
            {
                string layerId = _draftLayerId;
                string layerError;
                if (!IsLayerVisibleNow(layerId, out layerError))
                {
                    ClearDragSession();
                    SetDraftError(layerError);
                    return false;
                }
                ClearDragSession();
                _owner.SetMappingEditorRange(layerId, start, end);
                InvalidatePattern();
                return true;
            }
            SvBarEditSession session = _dragSession;
            if (session == null)
            {
                SetDraftError(L.T("编辑会话已失效，请重新拖动", "The edit expired. Drag again."));
                return false;
            }
            string guardError = L.T("编辑目标已失效", "The edit target is no longer available.");
            if (creating)
            {
                if (!IsLayerVisibleNow(_dragLayerId, out guardError))
                {
                    ClearDragSession();
                    SetDraftError(guardError);
                    return false;
                }
            }
            else
            {
                string guardLayer = _dragLayerId;
                bool sourceValid = _dragBatch != null
                    ? ReferenceEquals(_preview.Chart, _dragChart) && IsLayerVisibleNow(guardLayer, out guardError)
                    : CanWriteBarNow(barId, out guardLayer, out guardError);
                if (!sourceValid || !IsLayerVisibleNow(_draftLayerId, out guardError))
                {
                    ClearDragSession();
                    SetDraftError(guardError);
                    return false;
                }
            }
            string error = "";
            bool changed;
            if (creating)
            {
                changed = !string.IsNullOrEmpty(_dragSourceId) && !string.IsNullOrEmpty(_dragLayerId)
                    && session.AddBar(_dragLayerId, _dragSourceId, _dragGroupId, start, end, SvRuleKind.KeepBase,
                        out barId, out error);
            }
            else
            {
                bool timeChanged = Math.Abs(start - _dragOrigStart) > 1e-9 || Math.Abs(end - _dragOrigEnd) > 1e-9;
                if (_dragBatch != null)
                {
                    SvBatchGenerationResult result = null;
                    changed = (!timeChanged || SvBatchGenerator.TryGenerate(_dragChart, start, end,
                        _dragBatch.Settings, out result, out error, _dragTarget.Bookmarks))
                        && session.RepositionBatch(barId, _draftLayerId, result, out error);
                }
                else
                {
                    changed = (_draftLayerId == _dragLayerId || session.MoveBarToLayer(barId, _draftLayerId, out error))
                        && (!timeChanged || session.ChangeBarTimes(barId, start, end, out error));
                }
            }
            if (!changed)
            {
                ClearDragSession();
                SetDraftError(string.IsNullOrEmpty(error) ? L.T("编辑无效", "The edit is invalid.") : error);
                return false;
            }
            if (!session.TryCommit(out error))
            {
                ClearDragSession();
                SetDraftError(string.IsNullOrEmpty(error) ? L.T("提交失败", "Could not apply the edit.") : error);
                return false;
            }
            ClearDragSession();
            SelectMapping(barId);
            _hoverBarId = "";
            _draftInvalid = false;
            _draftError = "";
            _owner.SetPatternEditStatus(creating ? L.T("已创建长条", "Mapping created") : L.T("已修改长条", "Mapping updated"), false);
            InvalidatePattern();
            return true;
        }

        void SetDraftError(string error)
        {
            _draftInvalid = true;
            _draftError = error ?? "";
            _owner.SetPatternEditStatus(L.T("长条编辑失败：", "Could not edit the mapping: ") + _draftError, true);
            InvalidatePattern();
        }

        internal Func<int, int, bool> ConfirmMappingItemsDeleteForTest { get; set; }

        internal void DeleteSelectedBarViaSession(bool confirmAll = false)
        {
            IList<string> ids = SelectedMappingIds;
            if (ids.Count == 0) return;
            int batchCount = 0;
            foreach (string id in ids)
                if (_mappingsById[id].Kind == PreviewMappingBarKind.BatchOuter) batchCount++;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) { _owner.SetPatternEditStatus(L.T("编辑目标已失效", "The edit target is no longer available."), true); return; }
            SvBarEditSession session = new SvBarEditSession(provider.Project, provider.CurrentBeatmap.Id, provider);
            string error;
            if (!session.DeleteMappingItems(ids, out error))
            {
                _owner.SetPatternEditStatus(L.T("删除长条失败：", "Could not delete the mapping: ") + error, true);
                return;
            }
            if ((batchCount > 0 || confirmAll) && !ConfirmMappingItemsDelete(ids.Count, batchCount)) return;
            if (!session.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("删除长条失败：", "Could not delete the mapping: ") + error, true);
                return;
            }
            _hoverBarId = "";
            _owner.SetPatternEditStatus(ids.Count == 1 ? L.T("已删除长条", "Mapping deleted")
                : string.Format(L.T("已删除 {0} 条长条", "Deleted {0} mappings"), ids.Count), false);
            InvalidatePattern();
        }

        bool ConfirmMappingItemsDelete(int itemCount, int batchCount)
        {
            Func<int, int, bool> confirm = ConfirmMappingItemsDeleteForTest;
            if (confirm != null) return confirm(itemCount, batchCount);
            string generated = batchCount == 0 ? "" : string.Format(L.T("（含 {0} 个生成条及其成员）",
                batchCount == 1 ? " (including {0} generated item and its members)" : " (including {0} generated items and their members)"), batchCount);
            string message = string.Format(L.T("删除选中的 {0} 个映射{1}？\n可以撤销此操作。",
                itemCount == 1 ? "Delete the selected mapping{1}?\nThis action can be undone." : "Delete the {0} selected mappings{1}?\nThis action can be undone."), itemCount, generated);
            return MessageBox.Show(_owner, message, L.T("删除映射", "Delete Mappings"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        bool TryGetDraftRect(PreviewGeometrySnapshot geometry, Rectangle body, out Rectangle clipped)
        {
            if ((!_draggingBar && !_creatingBar && !_draftInvalid) || geometry == null)
            {
                clipped = Rectangle.Empty;
                return false;
            }
            int trackIndex = _creatingBatch ? _preview.PatternBarTrackIndex(geometry, _dragLayerId) : _dragTrackIndex;
            return TryGetDraftRect(geometry, body, trackIndex, _draftStart, _draftEnd, out clipped);
        }

        bool TryGetDraftRect(PreviewGeometrySnapshot geometry, Rectangle body, int trackIndex,
            double start, double end, out Rectangle clipped)
        {
            clipped = Rectangle.Empty;
            if (trackIndex < 0 || trackIndex >= geometry.Tracks.Length) return false;
            PatternTrack tr = geometry.Tracks[trackIndex];
            if (tr == null || !tr.EditableBody) return false;
            int top = (int)Math.Round(_preview.YOf(end));
            int bottom = (int)Math.Round(_preview.YOf(start));
            if (bottom < top) { int tmp = top; top = bottom; bottom = tmp; }
            if (bottom - top < 1) bottom = top + 1;
            Rectangle r = new Rectangle(tr.Rect.Left - _offset, top, tr.Rect.Width, bottom - top);
            clipped = Rectangle.Intersect(r, body);
            return !clipped.IsEmpty;
        }

        void DrawDraft(Graphics g, PreviewGeometrySnapshot geometry, Rectangle body)
        {
            if (_dragMembers != null)
            {
                foreach (Rectangle rect in MultiDraftRects(geometry, body)) DrawDraftRect(g, rect, false);
                return;
            }
            Rectangle clipped;
            if (!TryGetDraftRect(geometry, body, out clipped)) return;
            DrawDraftRect(g, clipped, _creatingBatch || _dragBatch != null || (_dragSettings && _owner.HasGeneratedSettings));
        }

        void DrawDraftRect(Graphics g, Rectangle clipped, bool batch)
        {
            Color c = _draftInvalid ? BeatmapPreview.PatternBarMissingColor : batch ? BatchOutlineColor : BeatmapPreview.PatternBarSelectedColor;
            using (SolidBrush fill = new SolidBrush(batch ? BatchFillColor : Color.FromArgb(90, c))) g.FillRectangle(fill, clipped);
            using (Pen pen = new Pen(c, Math.Max(1f, Ui.Sf(2f))))
            {
                if (_draftInvalid) pen.DashStyle = DashStyle.Dash;
                g.DrawRectangle(pen, clipped.Left, clipped.Top, Math.Max(0, clipped.Width - 1), Math.Max(0, clipped.Height - 1));
            }
        }
    }
}
