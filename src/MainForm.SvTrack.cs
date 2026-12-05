using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace StutterPro
{
    /// <summary>04A：右侧 SV 轨道宿主的宽度档位（宿主只做空态/菜单，不画 04B 长条）。</summary>
    internal enum SvTrackWidthMode
    {
        Normal,
        MinTrack,
        Collapsed,
        ForcedOverlay
    }

    internal sealed class SvTrackLayout
    {
        public int TrackWidth;
        public SvTrackWidthMode Mode;
    }

    /// <summary>
    /// 04A 生产 provider：绑定创建时的 project + BeatmapDoc.Id/对象；每次提交/撤销重新核对。
    /// 只调用 MainForm 已验收的 03B 生产入口；不复制 EngineTest provider，不直接写 BeatmapDoc。
    /// </summary>
    internal sealed class MainFormSvEditProvider : ISvBarEditProvider
    {
        readonly MainForm _owner;
        readonly Doc _expectedProject;
        readonly BeatmapDoc _expectedTarget;

        public MainFormSvEditProvider(MainForm owner, Doc expectedProject, BeatmapDoc expectedTarget)
        {
            _owner = owner;
            _expectedProject = expectedProject;
            _expectedTarget = expectedTarget;
        }

        public string LastError { get; private set; }
        public Doc Project { get { return _expectedProject; } }
        public BeatmapDoc CurrentBeatmap { get { return _expectedTarget; } }

        bool CheckBinding(out string error)
        {
            error = "";
            LastError = "";
            if (_owner == null || _expectedProject == null || _expectedTarget == null)
            {
                error = L.T("编辑 provider 未绑定", "No edit target is bound.");
                LastError = error;
                return false;
            }
            if (!object.ReferenceEquals(_owner.SvTrackProject, _expectedProject))
            {
                error = L.T("当前项目已切换，编辑基线已过期", "The active project changed. The edit is out of date.");
                LastError = error;
                return false;
            }
            BeatmapDoc current = _owner.SvTrackCurrentBeatmap;
            if (current == null || !object.ReferenceEquals(current, _expectedTarget))
            {
                error = L.T("当前谱面页签已切换，编辑基线已过期", "The active beatmap tab changed. The edit is out of date.");
                LastError = error;
                return false;
            }
            if (_expectedTarget.SvUnsupported)
            {
                error = L.T("未知 SV 数据版本，只读", "Unsupported SV data version (read-only)");
                LastError = error;
                return false;
            }
            return true;
        }

        public bool TryCommit(BeatmapDoc candidate, out string error)
        {
            if (!CheckBinding(out error)) return false;
            if (candidate == null || !string.Equals(candidate.Id, _expectedTarget.Id, StringComparison.Ordinal))
            {
                error = L.T("候选 BeatmapDoc 不属于 provider 绑定目标", "The edited beatmap does not match the bound edit target.");
                LastError = error;
                return false;
            }
            return _owner.TryCommitBeatmapEdit(candidate, out error);
        }

        public bool TryUndo()
        {
            string error;
            if (!CheckBinding(out error)) return false;
            bool ok = _owner.TryUndoBeatmapEdit();
            if (!ok) LastError = L.T("撤销没有可消费的历史或目标校验失败", "No edit to undo for the current target.");
            return ok;
        }
    }

    /// <summary>
    /// 右侧 SV 轨道宿主：04A 只提供宿主、空态、来源菜单；04B 在其上接入轨道控件。
    /// 不复制 BP 时间轴，不改 BP 原谱绘制；所有横向宽度由 MainForm 的 UpdateSvTrackWidth 预算。
    /// </summary>
    internal sealed partial class SvTrackHost : Control
    {
        readonly MainForm _owner;
        readonly ContextMenuStrip _sourceMenu;
        BeatmapPreview _preview;
        string _selectedSourceId = "";
        string _selectedGroupId = "";
        SvTrackWidthMode _layoutMode;
        int _layoutTrackWidth;

        internal SvTrackHost(MainForm owner)
        {
            _owner = owner;
            if (_owner == null) throw new ArgumentNullException("owner");
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.CardBg;
            AccessibleName = L.T("SV 轨道", "SV Tracks");
            _sourceMenu = Ui.CreateContextMenu();
            _sourceMenu.Font = Ui.SmallFont;
            _sourceMenu.ShowItemToolTips = true;
            _sourceMenu.Closed += delegate { ClearRecoverSession(); ClearLayerSession(); ClearDetachSession(); ClearRuleSession(); };
        }

        /// <summary>按需创建已绑定当前 project+BeatmapDoc 的 provider；无谱面时返回 null。</summary>
        internal ISvBarEditProvider CreateEditProvider()
        {
            return _owner.CreateSvTrackEditProvider();
        }

        internal ISvBarEditProvider CreateEditProviderForTest() { return CreateEditProvider(); }

        internal ContextMenuStrip SourceMenuForHost { get { return _sourceMenu; } }
        internal string SelectedSourceId { get { return _selectedSourceId; } }
        internal string SelectedGroupId { get { return _selectedGroupId; } }
        internal SvTrackWidthMode LayoutMode { get { return _layoutMode; } }
        internal int LayoutTrackWidth { get { return _layoutTrackWidth; } }

        internal void AttachPreview(BeatmapPreview preview)
        {
            DetachPreview();
            _preview = preview;
            if (_preview == null) return;
            _preview.ViewChanged += OnPreviewChanged;
            _preview.PreviewSpanChanged += OnPreviewChanged;
            _preview.Resize += OnPreviewResize;
        }

        internal void DetachPreview()
        {
            if (_preview == null) return;
            try { _preview.ViewChanged -= OnPreviewChanged; } catch { }
            try { _preview.PreviewSpanChanged -= OnPreviewChanged; } catch { }
            try { _preview.Resize -= OnPreviewResize; } catch { }
            _preview = null;
        }

        void OnPreviewChanged(object sender, EventArgs e)
        {
            if (!IsDisposed) Invalidate();
        }

        void OnPreviewResize(object sender, EventArgs e)
        {
            if (!IsDisposed) Invalidate();
        }

        internal void ApplyLayoutStateOnly(SvTrackWidthMode mode, int width)
        {
            _layoutMode = mode;
            _layoutTrackWidth = Math.Max(0, width);
        }
        internal void ApplyLayout(SvTrackWidthMode mode, int width)
        {
            _layoutMode = mode;
            _layoutTrackWidth = Math.Max(0, width);
            if (mode == SvTrackWidthMode.Normal || mode == SvTrackWidthMode.MinTrack)
            {
                Dock = DockStyle.Right;
                Width = Math.Max(1, _layoutTrackWidth);
                Visible = true;
                BringToFront();
            }
            else if (mode == SvTrackWidthMode.ForcedOverlay)
            {
                Dock = DockStyle.None;
                int w = Math.Max(1, _layoutTrackWidth);
                int h = Parent == null ? Height : Parent.ClientSize.Height;
                int pw = Parent == null ? w : Parent.ClientSize.Width;
                Bounds = new Rectangle(Math.Max(0, pw - w), 0, w, Math.Max(1, h));
                Visible = true;
                BringToFront();
            }
            else
            {
                Dock = DockStyle.None;
                Visible = false;
            }
            Invalidate();
        }

        internal void ResetTransientState(bool preserveMappingSource = false)
        {
            if (!preserveMappingSource) SetMappingSource("", "");
            ClearRecoverSession();
            ClearLayerSession();
            ClearDetachSession();
            ClearRuleSession();
            try { _sourceMenu.Close(); } catch { }
            Invalidate();
        }

        internal void RefreshFromDoc()
        {
            Invalidate();
        }

        internal void ToggleForcedOpen()
        {
            _owner.SetSvTrackForcedOpenForHost(!_owner.SvTrackForceOpen);
        }

        internal void ShowSourceMenuAt(Point screen, string contextLayerId)
        {
            if (IsDisposed) return;
            PrepareRecoverSession();
            PrepareLayerSession(contextLayerId);
            PrepareDetachSession();
            PrepareRuleSession();
            RebuildSourceMenu();
            try { _sourceMenu.Show(screen); } catch { }
        }
        internal ContextMenuStrip CreateSourceMenuForTest()
        {
            PrepareRecoverSession();
            PrepareLayerSession();
            PrepareDetachSession();
            PrepareRuleSession();
            RebuildSourceMenu();
            return _sourceMenu;
        }

        internal string EmptyStateTextForTest()
        {
            return ComputeStateText();
        }

        internal Rectangle StageAreaForTest()
        {
            return GetStageArea();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (e.Button == MouseButtons.Right)
            {
                PrepareRecoverSession();
                PrepareLayerSession();
                PrepareDetachSession();
                PrepareRuleSession();
                RebuildSourceMenu();
                try { _sourceMenu.Show(PointToScreen(e.Location)); } catch { }
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button == MouseButtons.Left) Focus();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            Rectangle stage = GetStageArea();
            Rectangle textRect;
            if (stage.Width > 2 && stage.Height > 2)
            {
                using (SolidBrush fill = new SolidBrush(Ui.CardBg))
                    g.FillRectangle(fill, stage);
                using (Pen edge = new Pen(Ui.Border, Math.Max(1f, Ui.Sf(1f))))
                {
                    g.DrawLine(edge, stage.Left - 1, stage.Top, stage.Left - 1, stage.Bottom);
                    g.DrawLine(edge, ClientRectangle.Right - 1, 0,
                        ClientRectangle.Right - 1, Math.Max(1, ClientRectangle.Height - 1));
                }
                textRect = stage;
            }
            else
            {
                textRect = ClientRectangle;
            }
            string text = ComputeStateText();
            if (!string.IsNullOrEmpty(text))
            {
                Rectangle inner = textRect;
                inner.Inflate(-Ui.S(6), -Ui.S(6));
                if (inner.Width > 8 && inner.Height > 8)
                {
                    if (_preview != null)
                        _preview.DrawPreviewText(g, text, inner, Ui.Subtle, false, StringAlignment.Center);
                    else
                        TextRenderer.DrawText(g, text, Ui.UiFont, inner, Ui.Subtle,
                            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                            TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis);
                }
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DetachPreview();
                try { _sourceMenu.Dispose(); } catch { }
            }
            base.Dispose(disposing);
        }

        Rectangle GetStageArea()
        {
            if (_preview == null || _preview.IsDisposed) return Rectangle.Empty;
            Rectangle stage = _preview.StageRect;
            if (stage.Width <= 0 || stage.Height <= 0) return Rectangle.Empty;
            // 轨道是 note 区右侧的独立列：只继承 BP 的纵向时间坐标，不复制横向/时间轴。
            Point screenTop = _preview.PointToScreen(new Point(_preview.StageRect.Left, stage.Top));
            Point localTop = PointToClient(screenTop);
            return new Rectangle(0, localTop.Y, Math.Max(1, ClientSize.Width), stage.Height);
        }

        string ComputeStateText()
        {
            Doc project = _owner.SvTrackProject;
            BeatmapDoc bm = _owner.SvTrackCurrentBeatmap;
            if (project == null) return L.T("尚未打开项目", "No project open");
            if (bm == null || _preview == null || !_preview.HasBeatmap) return L.T("尚未打开谱面", "No beatmap open");
            if (bm.SvUnsupported) return L.T("未知 SV 数据版本\r\n只读", "Unsupported SV data version\r\nRead-only");
            int layers = bm.SvLayers == null ? 0 : bm.SvLayers.Count;
            int bars = 0;
            if (bm.SvLayers != null)
                foreach (SvLayerData layer in bm.SvLayers)
                    if (layer != null) bars += layer.MappingItemCount;
            string selected = SelectedSourceStatus();
            if (bars == 0)
            {
                string text = L.T("暂无图案长条", "No mappings");
                if (selected.Length > 0) text += "\r\n" + selected;
                return text;
            }
            string state = layers == 1 ? L.T("SV 轨道 · 1 层", "SV Tracks · 1 layer")
                : string.Format(L.T("SV 轨道 · {0} 层", "SV Tracks · {0} layers"), layers);
            if (selected.Length > 0) state += "\r\n" + selected;
            return state;
        }

        string SelectedSourceStatus()
        {
            if (string.IsNullOrEmpty(_selectedSourceId)) return "";
            Doc project = _owner.SvTrackProject;
            BeatmapDoc bm = _owner.SvTrackCurrentBeatmap;
            SourcePatternOption option = SourcePatternCatalog.Find(project, bm, _selectedSourceId);
            if (option == null) return L.T("已选源：源已删除｜已跳过", "Source deleted (skipped)");
            string state = "";
            if (option.State == SourcePatternState.Empty) state = L.T("（源图案为空）", " (empty source pattern)");
            else if (option.State == SourcePatternState.Invalid) state = L.T("（计算缺陷）", " (calculation error)");
            else if (option.State == SourcePatternState.MapCycle) state = L.T("（映射循环）", " (circular mapping)");
            else if (option.State == SourcePatternState.Missing) state = L.T("（源已删除｜已跳过）", " (source deleted, skipped)");
            return L.T("已选源：", "Source: ") + option.DisplayName + state;
        }

        internal void SetMappingSource(string sheetId, string groupId)
        {
            sheetId = sheetId ?? "";
            groupId = sheetId.Length == 0 ? "" : groupId ?? "";
            if (_selectedSourceId == sheetId && _selectedGroupId == groupId) return;
            _selectedSourceId = sheetId;
            _selectedGroupId = groupId;
            Invalidate();
            _owner.NotifyMappingSourceChanged();
        }

        internal void ReconcileMappingSource(Doc project, BeatmapDoc doc)
        {
            if (_selectedSourceId.Length == 0) return;
            if (_selectedGroupId.Length > 0 && doc != null)
            {
                foreach (SvMappingGroupData group in doc.SvMappingGroups)
                {
                    if (group == null || group.Id != _selectedGroupId) continue;
                    SetMappingSource(group.SourceSheetId, group.Id);
                    return;
                }
            }
            SetMappingSource(project != null && project.FindSheetById(_selectedSourceId) != null ? _selectedSourceId : "", "");
        }

        void RebuildSourceMenu()
        {
            for (int i = _sourceMenu.Items.Count - 1; i >= 0; i--)
            {
                try { _sourceMenu.Items[i].Dispose(); } catch { }
            }
            _sourceMenu.Items.Clear();

            Doc project = _owner.SvTrackProject;
            BeatmapDoc bm = _owner.SvTrackCurrentBeatmap;
            if (project == null) { AddDisabled(L.T("尚未打开项目", "No project open")); AddTimeEditItem(); return; }
            if (bm == null) { AddDisabled(L.T("尚未打开谱面", "No beatmap open")); AddTimeEditItem(); return; }
            if (bm.SvUnsupported) { AddDisabled(L.T("未知 SV 数据版本，只读", "Unsupported SV data version (read-only)")); AddTimeEditItem(); return; }

            IList<SourcePatternOption> options = SourcePatternCatalog.List(project, bm);
            Dictionary<string, string> labels = BuildSourceOptionLabels(options);
            if (options.Count == 0) AddDisabled(L.T("暂无图案源", "No source patterns"));
            foreach (SourcePatternOption option in options)
            {
                if (option == null) continue;
                string text;
                if (!labels.TryGetValue(option.SheetId ?? "", out text) || string.IsNullOrEmpty(text))
                    text = option.DisplayName;
                ToolStripMenuItem item = new ToolStripMenuItem(text);
                item.Tag = option.SheetId;
                item.Enabled = option.State == SourcePatternState.Ok || option.State == SourcePatternState.Empty;
                item.ToolTipText = SourceTooltip(option);
                string selectedId = option.SheetId;
                if (item.Enabled) item.Click += delegate
                {
                    SetMappingSource(selectedId, "");
                    // Selecting a source is transient. Remember its accompanying tool for the next save.
                    if (_owner.MappingTool != SvMappingTool.Batch) _owner.SetMappingTool(SvMappingTool.Ordinary, markDirty: false);
                };
                _sourceMenu.Items.Add(item);
            }

            _sourceMenu.Items.Add(new ToolStripSeparator());

            if (_owner.SelectedMappingIds.Count > 0)
            {
                ToolStripMenuItem del = new ToolStripMenuItem(L.T("删除选中长条", "Delete Selected Mappings"));
                del.Click += delegate { _owner.DeleteSelectedPatternBar(); };
                _sourceMenu.Items.Add(del);
            }
            AddTimeEditItem();
            AddRuleMenu();
            AddRecoverSourceMenu();
            AddDetachMenu();
            AddLayerManageMenu();
            AddTrackScaleMenuToSourceMenu();

            if (_owner.SvTrackForceOpen)
            {
                _sourceMenu.Items.Add(new ToolStripSeparator());
                ToolStripMenuItem collapse = new ToolStripMenuItem(L.T("收起轨道", "Collapse Tracks"));
                collapse.Click += delegate { _owner.SetSvTrackForcedOpenForHost(false); };
                _sourceMenu.Items.Add(collapse);
            }
        }

        void AddTimeEditItem()
        {
            string batchId = _owner.SelectedBatchMappingId;
            if (batchId.Length > 0)
            {
                var editBatch = new ToolStripMenuItem(L.T("编辑批量映射…", "Edit Batch Mapping…"));
                Doc project = _owner.SvTrackProject;
                BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
                editBatch.Enabled = project != null && target != null && !target.SvUnsupported && _owner.CanRequestBatchMappingEdit;
                editBatch.Click += delegate
                {
                    if (target != null && !target.SvUnsupported && ReferenceEquals(project, _owner.SvTrackProject)
                        && ReferenceEquals(target, _owner.SvTrackCurrentBeatmap)
                        && batchId == _owner.SelectedBatchMappingId)
                        _owner.RequestBatchMappingEdit(batchId);
                };
                _sourceMenu.Items.Add(editBatch);
                return;
            }
            ToolStripMenuItem editTime = new ToolStripMenuItem(L.T("精确编辑开始/结束时间…", "Edit Start and End Times…"));
            editTime.Enabled = _owner != null && _owner.CanEditSelectedSvBar();
            editTime.Click += delegate { if (_owner != null) _owner.EditSelectedSvBarTimes(); };
            _sourceMenu.Items.Add(editTime);
        }

        void AddDisabled(string text)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Enabled = false;
            _sourceMenu.Items.Add(item);
        }

        static string SourceTooltip(SourcePatternOption option)
        {
            string main = string.IsNullOrEmpty(option.MainTableName) ? L.T("（无主表）", "(no main table)") : option.MainTableName;
            string text = L.T("主表：", "Main table: ") + main;
            if (option.State == SourcePatternState.Ok || option.State == SourcePatternState.Empty)
                text += L.T("；基准速度：", " · Base speed: ") + option.BaseSpeed.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
            if (!string.IsNullOrEmpty(option.Diagnostic)) text += L.T("；", " · ") + option.Diagnostic;
            return text;
        }

        static string ShortId(string id)
        {
            if (string.IsNullOrEmpty(id)) return "?";
            return id.Length <= 8 ? id : id.Substring(0, 8);
        }
    }

    /// <summary>T265：生产 MainForm 的 BP 同画布 pattern painter（无缓存/无 bar/无曲线）。</summary>
    internal sealed partial class MainFormPatternPainter : ISvPatternPainter
    {
        readonly MainForm _owner;
        BeatmapPreview _preview;
        readonly ToolTip _tip;
        PreviewGeometrySnapshot _lastGeometry;
        PreviewPaintFrame _lastFrame;
        PreviewGridSnapshot _lastGrid;
        PreviewLineSnapshot _lastLines;
        string[] _lastHeaderUpper = new string[0];
        string[] _lastHeaderLower = new string[0];
        readonly List<double> _drawnTimes = new List<double>();
        readonly List<float> _drawnYs = new List<float>();
        readonly List<int> _drawnAlphas = new List<int>();
        int _offset;
        string _selectedId = "";
        readonly HashSet<string> _selectedTrackIds = new HashSet<string>(StringComparer.Ordinal);
        string _hoverId = "";
        string _selectedBarId = "";
        string _hoverBarId = "";
        bool _draggingBar;
        bool _creatingBar;
        PreviewBarHitKind _dragKind;
        string _dragBarId = "";
        int _dragTrackIndex = -1;
        double _dragOrigStart, _dragOrigEnd;
        double _draftStart, _draftEnd;
        Point _dragStartPoint;
        double _dragStartTime;
        bool _dragMoved;
        bool _draftInvalid;
        string _draftError = "";
        bool _draggingThumb;
        int _dragStartX;
        int _dragStartOffset;
        int _paintCount;
        string _unsupportedMessage = "";
        string _boundaryMessage = "";
        bool _tipDisposed;
        string _lastTipText = "";

        internal MainFormPatternPainter(MainForm owner, BeatmapPreview preview)
        {
            _owner = owner;
            _preview = preview;
            _tip = new ToolTip();
            _tip.ShowAlways = true;
        }

        internal void Rebind(BeatmapPreview preview)
        {
            if (!ReferenceEquals(_preview, preview))
            {
                _layerDragContextVersion++;
                ReleaseDraftAndCapture();
            }
            if (_headerDragActive)
            {
                _preview.ReleasePatternCapture();
                CancelHeaderDrag();
            }
            if (_preview != null) { try { _tip.SetToolTip(_preview, ""); } catch { } }
            _preview = preview;
        }
        internal void SetUnsupported(string message)
        {
            _unsupportedMessage = message ?? "";
            if (_unsupportedMessage.Length > 0)
            {
                ReleaseDraftAndCapture();
                if (_headerDragActive) _preview.ReleasePatternCapture();
                CancelHeaderDrag();
                ClearHeaderHoverStateForHost();
            }
            InvalidatePattern();
        }
        internal bool TipDisposedForTest { get { return _tipDisposed; } }
        internal string TipTextForTest { get { return _lastTipText; } }
        internal string UnsupportedMessageForTest { get { return _unsupportedMessage; } }
        internal string BoundaryMessageForTest { get { return _boundaryMessage; } }
        internal void DisposeResources()
        {
            ReleaseDraftAndCapture();
            DisposeScaleMenuForHost();
            DisposeHeaderResources();
            if (_preview != null) { try { _tip.SetToolTip(_preview, ""); } catch { } }
            try { _tip.Dispose(); } catch { }
            _tipDisposed = true;
        }
        internal int ScrollOffset { get { return _offset; } }
        internal void EnsureLayoutTrackVisible(int index)
        {
            PreviewGeometrySnapshot geometry = _preview.BuildPatternGeometrySnapshot();
            if (index < 0 || index >= geometry.Tracks.Length) return;
            Rectangle track = geometry.Tracks[index].Rect;
            int left = track.Left - geometry.PatternRect.Left;
            int right = track.Right - geometry.PatternRect.Left;
            if (left < _offset || track.Width > geometry.PatternViewportWidth) _offset = left;
            else if (right > _offset + geometry.PatternViewportWidth) _offset = right - geometry.PatternViewportWidth;
            ClampOffset(geometry); InvalidatePattern();
        }
        internal void ScrollLayoutTracks(int delta)
        {
            PreviewGeometrySnapshot geometry = _preview.BuildPatternGeometrySnapshot();
            _offset -= Math.Sign(delta) * Math.Max(1, geometry.W);
            ClampOffset(geometry); InvalidatePattern();
        }
        internal string SelectedTrackId { get { return _selectedId; } }
        internal string HoverTrackId { get { return _hoverId; } }
        internal string SelectedBarId { get { return _selectedBarId; } }
        internal string HoverBarId { get { return _hoverBarId; } }
        internal int TrackCount { get { return _lastGeometry == null || _lastGeometry.Tracks == null ? 0 : _lastGeometry.Tracks.Length; } }
        internal int PaintCount { get { return _paintCount; } }
        internal PreviewGeometrySnapshot LastGeometry { get { return _lastGeometry; } }
        internal PreviewPaintFrame LastFrame { get { return _lastFrame; } }
        internal PreviewGridSnapshot LastGrid { get { return _lastGrid; } }
        internal PreviewLineSnapshot LastLines { get { return _lastLines; } }
        internal string[] LastHeaderUpper { get { return _lastHeaderUpper; } }
        internal string[] LastHeaderLower { get { return _lastHeaderLower; } }
        internal IList<double> LastDrawnTimes { get { return _drawnTimes; } }
        internal IList<float> LastDrawnYs { get { return _drawnYs; } }
        internal IList<int> LastDrawnAlphas { get { return _drawnAlphas; } }

        void InvalidatePattern()
        {
            if (_preview != null) _preview.InvalidatePatternForHost();
        }

        int MaxOffset(PreviewGeometrySnapshot geometry)
        {
            if (geometry == null) return 0;
            return Math.Max(0, geometry.PatternContentWidth - geometry.PatternViewportWidth);
        }

        void ClampOffset(PreviewGeometrySnapshot geometry)
        {
            _offset = Math.Max(0, Math.Min(_offset, MaxOffset(geometry)));
        }

        void HideTip()
        {
            _lastTipText = "";
            if (_preview == null) return;
            try { _tip.Hide(_preview); _tip.SetToolTip(_preview, ""); } catch { }
        }

        void SetHoverTip(string text)
        {
            _lastTipText = text ?? "";
            if (_preview != null) _tip.SetToolTip(_preview, _lastTipText);
        }

        internal void ClearAll()
        {
            _layerDragContextVersion++;
            _rangeScrollTrack = "";
            ReleaseDraftAndCapture();
            DisposeScaleMenuOnlyForHost();
            if (_headerDragActive) _preview.ReleasePatternCapture();
            CancelHeaderDrag();
            _offset = 0;
            _selectedId = "";
            _selectedTrackIds.Clear();
            _hoverId = "";
            SelectMapping(null);
            _hoverBarId = "";
            _draggingThumb = false;
            ClearHeaderHoverStateForHost();
            HideTip();
            InvalidatePattern();
        }

        public void PaintDynamic(Graphics g, PreviewPaintFrame frame, PreviewGeometrySnapshot geometry,
            PreviewGridSnapshot grid, PreviewLineSnapshot lines)
        {
            if (!PreparePatternPaint(frame, geometry, grid, lines))
            {
                    using (SolidBrush bg = new SolidBrush(_preview.BackgroundSurfaceColor(BeatmapPreview.PatternBgColor))) g.FillRectangle(bg, geometry.PatternRect);
                _preview.DrawPreviewText(g, _unsupportedMessage, geometry.PatternRect,
                    BeatmapPreview.PatternAccentColor, false, StringAlignment.Center);
                return;
            }
            Rectangle view = geometry.PatternRect;
            if (view.IsEmpty) return;
            geometry = BuildHeaderDragPaintGeometry(geometry, System.Diagnostics.Stopwatch.GetTimestamp());
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(view);
                using (SolidBrush bg = new SolidBrush(_preview.BackgroundSurfaceColor(BeatmapPreview.PatternBgColor))) g.FillRectangle(bg, view);
                using (Pen edge = new Pen(BeatmapPreview.PatternStageEdgeColor)) g.DrawRectangle(edge, view.Left, view.Top, view.Width - 1, view.Height - 1);
                _lastHeaderUpper = new string[geometry.Tracks.Length];
                _lastHeaderLower = new string[geometry.Tracks.Length];
                BeginHeaderPaint();
                for (int i = 0; i < geometry.Tracks.Length; i++)
                {
                    PatternTrack t = geometry.Tracks[i];
                    _lastHeaderUpper[i] = t.Status ?? "";
                    _lastHeaderLower[i] = t.FullTitle ?? "";
                    Rectangle clipped = LayerDragTrackClip(geometry, t, view);
                    if (clipped.Width <= 0 || clipped.Height <= 0) continue;
                    bool hover = string.Equals(t.TrackId, _hoverId, StringComparison.Ordinal);
                    bool selected = _selectedTrackIds.Contains(t.TrackId);
                    Color fill = BeatmapPreview.PatternStageColor;
                    if (!t.Visible) fill = BeatmapPreview.PatternHiddenTrackColor;
                    if (hover) fill = BeatmapPreview.PatternTrackHoverColor;
                    using (SolidBrush b = new SolidBrush(_preview.BackgroundSurfaceColor(fill))) g.FillRectangle(b, clipped);
                    if (_headerDragActive)
                    {
                        GraphicsState headerState = g.Save();
                        try
                        {
                            g.SetClip(clipped, CombineMode.Intersect);
                            DrawTrackHeader(g, t, view);
                        }
                        finally { g.Restore(headerState); }
                    }
                    else DrawTrackHeader(g, t, view);
                    if (selected)
                    {
                        using (Pen sel = new Pen(BeatmapPreview.PatternBarSelectedColor))
                            g.DrawRectangle(sel, clipped.Left, clipped.Top, clipped.Width - 1, clipped.Height - 1);
                    }
                }
                DrawHeaderDragInsert(g, geometry, view);
                DrawTimelineLayers(g, frame, geometry, grid, lines, view);
                if (HasTrackRangeScrollbars())
                    DrawTrackRangeScrollbars(geometry, view, delegate(Rectangle bounds, Color color)
                    {
                        if (!bounds.IsEmpty)
                            using (var brush = new SolidBrush(color)) g.FillRectangle(brush, bounds);
                    });
                DrawScrollbar(g, geometry, view);
                if (_headerDragActive)
                    DrawLayerDeleteGradient(view, delegate(Rectangle bounds, Color color)
                    {
                        using (var brush = new SolidBrush(color)) g.FillRectangle(brush, Rectangle.Intersect(bounds, view));
                    });
            }
            finally { g.Restore(state); }
        }

        // Both renderers publish the same current geometry and snap data to input.
        bool PreparePatternPaint(PreviewPaintFrame frame, PreviewGeometrySnapshot geometry,
            PreviewGridSnapshot grid, PreviewLineSnapshot lines)
        {
            _paintCount++;
            if (!string.IsNullOrEmpty(_unsupportedMessage)) return false;
            _drawnTimes.Clear(); _drawnYs.Clear(); _drawnAlphas.Clear();
            PreviewGeometrySnapshot priorGeometry = _lastGeometry;
            _lastGeometry = geometry;
            if (priorGeometry != null && priorGeometry.GeometryRevision != geometry.GeometryRevision)
            {
                ClearHeaderHoverStateForHost();
                HideTip();
                _hoverId = "";
            }
            bool selectedExists = false;
            if (_selectedId.Length > 0)
                for (int i = 0; i < geometry.Tracks.Length; i++)
                    if (string.Equals(geometry.Tracks[i].TrackId, _selectedId, StringComparison.Ordinal)) { selectedExists = true; break; }
            _selectedTrackIds.RemoveWhere(id => Array.FindIndex(geometry.Tracks, track => track.TrackId == id) < 0);
            if (!selectedExists)
            {
                _selectedId = "";
                foreach (string id in _selectedTrackIds) { _selectedId = id; break; }
            }
            _lastFrame = frame;
            _lastGrid = grid;
            _lastLines = lines;
            if (_creatingBar) UpdateBarDraft(_draftLastPoint, false, _draftExact);
            ClampOffset(geometry);
            _paintBrush = ComputeBrush(geometry);
            _boundaryMessage = "";
            return true;
        }

        void DrawTimelineLayers(Graphics g, PreviewPaintFrame frame, PreviewGeometrySnapshot geometry,
            PreviewGridSnapshot grid, PreviewLineSnapshot lines, Rectangle view)
        {
            int headerH = geometry.Tracks.Length > 0 ? geometry.Tracks[0].HeaderHeight : 0;
            Rectangle body = Rectangle.FromLTRB(view.Left, Math.Min(view.Bottom, view.Top + headerH), view.Right, view.Bottom);
            if (body.IsEmpty) return;
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(Rectangle.Intersect(view, body));
                if (grid != null && grid.GridVisible && grid.GridOpacity > 0 && grid.HasValidLines
                    && grid.Lines != null && grid.GridColors != null && grid.GridWidths != null)
                {
                    for (int i = 0; i < grid.Lines.Count; i++)
                    {
                        BeatmapPreview.GridLine gl = grid.Lines[i];
                        float y = (float)geometry.YOf(gl.Time);
                        if (y < body.Top - 1 || y > body.Bottom + 1) continue;
                        int penIndex = gl.Kind == 2 ? 0 : gl.Kind == 1 ? 1 : (gl.Denom == 2 ? 2 : gl.Denom == 3 ? 3 : gl.Denom == 4 ? 4 : gl.Denom == 6 ? 5 : gl.Denom == 8 ? 6 : 7);
                        if (penIndex >= grid.GridColors.Length) penIndex = 7;
                        using (Pen pen = new Pen(grid.GridColors[penIndex], grid.GridWidths[penIndex]))
                            g.DrawLine(pen, body.Left + 1, (float)Math.Round(y) + 0.5f, body.Right - 2, (float)Math.Round(y) + 0.5f);
                    }
                }
                _preview.DrawGdiBookmarkLines(g, body, geometry.TimeAtY(body.Bottom), geometry.TimeAtY(body.Top));
                if (lines != null)
                {
                    if (lines.RenderNotes) DrawLinePrimitives(g, lines.NotePrimitives, geometry, body);
                    if (lines.RenderTails) DrawLinePrimitives(g, lines.TailPrimitives, geometry, body);
                }
                DrawBaseCurve(g, geometry, body);
                DrawGroupCurves(g, geometry, body);
                DrawBars(g, geometry, body, view);
                DrawDraft(g, geometry, body);
                _preview.DrawGdiSvRanges(g, OsuReverseBody(geometry), SvRangeTrack.Osu);
                DrawTrackRangeLabels(g, geometry, body);
                if (!_paintBrush.Rect.IsEmpty)
                {
                    GraphicsState brushClip = g.Save();
                    try
                    {
                        Rectangle visible = VisibleBodyContent(geometry);
                        visible.Offset(-_offset, 0);
                        g.SetClip(visible, CombineMode.Intersect);
                        DrawBrush(g);
                    }
                    finally { g.Restore(brushClip); }
                }
            }
            finally { g.Restore(st); }
        }

        void DrawLinePrimitives(Graphics g, ReadOnlyCollection<PreviewLinePrimitive> primitives,
            PreviewGeometrySnapshot geometry, Rectangle body)
        {
            if (primitives == null) return;
            for (int i = 0; i < primitives.Count; i++)
            {
                PreviewLinePrimitive p = primitives[i];
                if (p.Alpha <= 0) continue;
                float y = (float)geometry.YOf(p.TimeMs);
                _drawnTimes.Add(p.TimeMs); _drawnYs.Add(y); _drawnAlphas.Add(p.Alpha);
                if (y < body.Top - 1 || y > body.Bottom + 1) continue;
                using (Pen pen = new Pen(Color.FromArgb(p.Alpha, p.Color.R, p.Color.G, p.Color.B), Math.Max(1f, p.WidthPx)))
                {
                    pen.DashStyle = p.DashStyle;
                    g.DrawLine(pen, body.Left + 1, (float)Math.Round(y) + 0.5f, body.Right - 2, (float)Math.Round(y) + 0.5f);
                }
            }
        }

        void DrawBars(Graphics g, PreviewGeometrySnapshot geometry, Rectangle body, Rectangle view)
        {
            if (geometry.BarCount == 0) return;
            PreviewBarSnapshot pendingOutline = null;
            Rectangle batchBounds = Rectangle.Empty;
            Rectangle batchClip = Rectangle.Empty;
            Rectangle batchTrackClip = Rectangle.Empty;
            for (int i = 0; i < geometry.BarCount; i++)
            {
                PreviewBarSnapshot b = geometry.Bars[i];
                if (b == null) continue;
                if (pendingOutline != null && b.Kind != PreviewMappingBarKind.BatchMember)
                {
                    DrawBatchOutline(g, pendingOutline, batchBounds, batchClip, batchTrackClip);
                    pendingOutline = null;
                }
                if (!b.Visible || b.Rect.IsEmpty || b.TrackIndex < 0 || b.TrackIndex >= geometry.Tracks.Length) continue;
                PatternTrack tr = geometry.Tracks[b.TrackIndex];
                if (tr == null || tr.Kind != PatternTrackKind.Layer) continue;
                Rectangle trackClip = _headerDragActive ? LayerDragTrackClip(geometry, tr, body) : body;
                if (trackClip.Width <= 0 || trackClip.Height <= 0) continue;
                Rectangle r = b.Rect;
                r.Offset(tr.LayerDragShift - _offset, 0);
                Rectangle clipped = Rectangle.Intersect(r, trackClip);
                if (clipped.Width <= 0 || clipped.Height <= 0) continue;
                if (b.Kind == PreviewMappingBarKind.BatchOuter)
                {
                    using (Brush fill = GeneratedBrush(b, r, b.DrawOpacity * 0.20))
                        g.FillRectangle(fill, clipped);
                    pendingOutline = tr.LayerDragShift == 0 ? b : b.ShiftedForLayerDrag(tr.LayerDragShift);
                    batchBounds = r;
                    batchClip = clipped;
                    batchTrackClip = trackClip;
                    continue;
                }
                if (tr.LayerDragShift != 0) b = b.ShiftedForLayerDrag(tr.LayerDragShift);
                if (!_headerDragActive) DrawVisibleBar(g, b, clipped, body);
                else
                {
                    GraphicsState state = g.Save();
                    try
                    {
                        g.SetClip(trackClip, CombineMode.Intersect);
                        DrawVisibleBar(g, b, clipped, trackClip);
                    }
                    finally { g.Restore(state); }
                }
            }
            if (pendingOutline != null) DrawBatchOutline(g, pendingOutline, batchBounds, batchClip, batchTrackClip);
        }

        void DrawBatchOutline(Graphics g, PreviewBarSnapshot outer, Rectangle bounds, Rectangle clip, Rectangle trackClip)
        {
            bool selected = IsMappingMarked(outer);
            GraphicsState state = g.Save();
            try
            {
                g.SetClip(clip, CombineMode.Intersect);
                using (Brush ink = selected ? new SolidBrush(BeatmapPreview.PatternBarSelectedColor) : GeneratedBrush(outer, bounds, outer.DrawOpacity))
                using (var pen = new Pen(ink, _preview.PreviewLayoutPixel(selected ? 2f : 1f)))
                    g.DrawRectangle(pen, bounds.Left, bounds.Top, bounds.Width - 1, bounds.Height - 1);
            }
            finally { g.Restore(state); }
            if (selected && ShowMappingHandles(outer))
            {
                GraphicsState handleState = g.Save();
                try { g.SetClip(trackClip, CombineMode.Intersect); DrawMappingHandles(g, outer); }
                finally { g.Restore(handleState); }
            }
        }

        static Brush GeneratedBrush(PreviewBarSnapshot bar, Rectangle bounds, double opacity)
        {
            Color corner = BeatmapPreview.WithLayerOpacity(BatchOutlineColor, opacity);
            if (!bar.IsCompound) return new SolidBrush(corner);
            if (bar.State == PreviewBarSourceState.Invalid)
                return new SolidBrush(BeatmapPreview.WithLayerOpacity(BeatmapPreview.PatternBarMissingColor, opacity));
            Color opposite = BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, opacity);
            var gradient = new PathGradientBrush(new[]
            {
                new Point(bounds.Left, bounds.Top), new Point(bounds.Right, bounds.Top),
                new Point(bounds.Right, bounds.Bottom), new Point(bounds.Left, bounds.Bottom)
            });
            gradient.SurroundColors = new[] { corner, opposite, corner, opposite };
            gradient.CenterColor = GradientCenter(corner, opposite);
            return gradient;
        }

        void DrawMappingHandles(Graphics g, PreviewBarSnapshot bar)
        {
            int rad = Ui.S(5);
            using (var brush = new SolidBrush(BeatmapPreview.PatternBarSelectedColor))
            {
                g.FillEllipse(brush, bar.HeadHandleRect.Left - _offset - rad, bar.HeadHandleRect.Top - rad, rad * 2, rad * 2);
                g.FillEllipse(brush, bar.TailHandleRect.Left - _offset - rad, bar.TailHandleRect.Top - rad, rad * 2, rad * 2);
            }
        }

        void DrawVisibleBar(Graphics g, PreviewBarSnapshot b, Rectangle clipped, Rectangle body)
        {
            bool selected = IsMappingMarked(b);
            double opacity = b.StyleOpacity;
            bool missing = b.State == PreviewBarSourceState.Missing || b.State == PreviewBarSourceState.Invalid
                || b.State == PreviewBarSourceState.MapCycle;
            Color fill = missing
                ? BeatmapPreview.PatternBarFillColor
                : b.GradientFallback ? BeatmapPreview.WithLayerOpacity(Color.Gold, 0.20) : MappingBarFillColor;
            using (SolidBrush br = new SolidBrush(BeatmapPreview.WithLayerOpacity(fill, opacity))) g.FillRectangle(br, clipped);
            Color border = missing ? BeatmapPreview.PatternBarMissingColor
                : b.GradientFallback ? Color.Gold : BeatmapPreview.PatternBarBorderColor;
            using (Pen pen = new Pen(BeatmapPreview.WithLayerOpacity(border, opacity),
                selected ? Math.Max(2f, Ui.Sf(2f)) : Math.Max(1f, Ui.Sf(1f))))
            {
                if (missing) pen.DashStyle = DashStyle.Dash;
                g.DrawRectangle(pen, clipped.Left, clipped.Top, Math.Max(0, clipped.Width - 1), Math.Max(0, clipped.Height - 1));
            }
            DrawBarCurve(g, b, body, opacity);
            if (selected)
            {
                using (Pen sel = new Pen(BeatmapPreview.PatternBarSelectedColor, Math.Max(2f, Ui.Sf(2f))))
                    g.DrawRectangle(sel, clipped.Left, clipped.Top, Math.Max(0, clipped.Width - 1), Math.Max(0, clipped.Height - 1));
                if (ShowMappingHandles(b)) DrawMappingHandles(g, b);
            }
            string txt = b.StatusText;
            if (string.IsNullOrEmpty(txt) || clipped.Height < _preview.PreviewLayoutPixel(10)) return;
            _preview.DrawPreviewText(g, txt, clipped,
                BeatmapPreview.WithLayerOpacity(BeatmapPreview.PatternBarTextColor, opacity), false, StringAlignment.Center);
        }

        // T302：条 body 内 step 曲线；x=SV/本轨统一 MaxSv 线性，y 用 BP YOf。
        void DrawBarCurve(Graphics g, PreviewBarSnapshot b, Rectangle body, double opacity)
        {
            if (b == null || !b.Visible || b.Curve == null || !(b.CurveScaleMax > 0)) return;
            if (b.Curve.Segments == null || b.Curve.Segments.Count == 0) return;
            Rectangle r = b.Rect;
            r.Offset(-_offset, 0);
            Rectangle clip = Rectangle.Intersect(body, r);
            if (clip.IsEmpty || clip.Width < 2 || clip.Height < 2) return;
            GraphicsState st = g.Save();
            try
            {
                g.SetClip(clip);
                int left = r.Left;
                int right = Math.Max(left, r.Right - 1);
                int prevX = int.MinValue;
                Color ink = BeatmapPreview.WithLayerOpacity(BeatmapPreview.TempoGreenColor, opacity);
                using (Pen pen = new Pen(ink, Math.Max(1f, Ui.Sf(1.25f))))
                {
                    for (int i = 0; i < b.Curve.Segments.Count; i++)
                    {
                        SvBarCurveSegment seg = b.Curve.Segments[i];
                        if (seg == null) continue;
                        double rel = b.TrackScale != null
                            ? b.TrackScale.MapNormalized(seg.Sv)
                            : (b.CurveScaleMax > 0 ? seg.Sv / b.CurveScaleMax : 0);
                        if (rel < 0) rel = 0;
                        if (rel > 1) rel = 1;
                        int x = left + (int)Math.Round((right - left) * rel);
                        if (x < left) x = left;
                        if (x > right) x = right;
                        int yStart = (int)Math.Round(_preview.YOf(seg.StartMs));
                        int yEnd = (int)Math.Round(_preview.YOf(seg.EndMs));
                        if (yEnd < yStart) { int tmp = yStart; yStart = yEnd; yEnd = tmp; }
                        if (prevX != int.MinValue)
                            g.DrawLine(pen, prevX, yEnd, x, yEnd);
                        if (yEnd - yStart >= 1)
                            g.DrawLine(pen, x, yStart, x, yEnd);
                        else
                            g.DrawLine(pen, x, yStart, x, yStart + 1);
                        prevX = x;
                    }
                }
                if (b.Curve.AverageSv > 0)
                {
                    double avgRel = b.TrackScale != null
                        ? b.TrackScale.MapNormalized(b.Curve.AverageSv)
                        : (b.CurveScaleMax > 0 ? b.Curve.AverageSv / b.CurveScaleMax : 0);
                    if (avgRel < 0) avgRel = 0;
                    if (avgRel > 1) avgRel = 1;
                    int ax = left + (int)Math.Round((right - left) * avgRel);
                    if (ax < left) ax = left;
                    if (ax > right) ax = right;
                    int ay1 = (int)Math.Round(_preview.YOf(b.Curve.StartMs));
                    int ay2 = (int)Math.Round(_preview.YOf(b.Curve.EndMs));
                    if (ay2 < ay1) { int tmp = ay1; ay1 = ay2; ay2 = tmp; }
                    using (Pen green = new Pen(ink, Math.Max(1f, Ui.Sf(1.25f))))
                    {
                        green.DashStyle = DashStyle.Dash;
                        g.DrawLine(green, ax, ay1, ax, ay2);
                    }
                }
            }
            finally { g.Restore(st); }
        }

        Rectangle VisibleBodyContent(PreviewGeometrySnapshot geo)
        {
            if (geo == null || geo.PatternRect.IsEmpty) return Rectangle.Empty;
            int headerH = geo.Tracks != null && geo.Tracks.Length > 0 ? geo.Tracks[0].HeaderHeight : 0;
            int top = geo.PatternRect.Top + headerH;
            int bottom = geo.PatternRect.Bottom;
            if (!geo.HScrollBarRect.IsEmpty) bottom = Math.Min(bottom, geo.HScrollBarRect.Top);
            return bottom > top ? new Rectangle(geo.PatternRect.Left + _offset, top, geo.PatternViewportWidth,
                bottom - top) : Rectangle.Empty;
        }

        string TrackState(BeatmapDoc doc, PatternTrack t)
        {
            if (t.Kind == PatternTrackKind.OsuBase) return L.T("原谱绿线｜只读", "Original Green Lines (read-only)");
            if (doc == null || doc.SvLayers == null) return "";
            for (int i = 0; i < doc.SvLayers.Count; i++)
            {
                SvLayerData layer = doc.SvLayers[i];
                if (layer == null || !string.Equals(layer.Id, t.TrackId, StringComparison.Ordinal)) continue;
                if (!layer.Visible) return L.T("隐藏", "Hidden");
                return layer.MappingItemCount == 0 ? L.T("空轨", "Empty") : L.T("可见", "Visible");
            }
            return L.T("源已删除｜已跳过", "Source deleted (skipped)");
        }


        void DrawScrollbar(Graphics g, PreviewGeometrySnapshot geometry, Rectangle view)
        {
            if (!geometry.PatternViewportOperable || geometry.PatternBoundaryReason != PatternBoundaryReason.None) return;
            if (geometry.PatternContentWidth <= geometry.PatternViewportWidth) return;
            Rectangle bar = geometry.HScrollBarRect;
            if (bar.IsEmpty || bar.Height <= 0) return;
            using (SolidBrush track = new SolidBrush(BeatmapPreview.PatternScrollTrackColor)) g.FillRectangle(track, bar);
            Rectangle thumb = PatternThumb(geometry);
            if (thumb.IsEmpty) return;
            using (SolidBrush th = new SolidBrush(BeatmapPreview.PatternScrollThumbColor)) g.FillRectangle(th, thumb);
            using (Pen edge = new Pen(BeatmapPreview.PatternStageEdgeColor)) g.DrawRectangle(edge, thumb.Left, thumb.Top, thumb.Width - 1, thumb.Height - 1);
        }

        Rectangle PatternThumb(PreviewGeometrySnapshot geometry)
        {
            return PatternScrollGeometry.ComputeHScrollThumb(geometry.HScrollBarRect, geometry.PatternViewportWidth,
                geometry.PatternContentWidth, _offset, geometry.PatternThumbMinimumWidth);
        }

        public bool TryHandlePointer(PreviewPatternPointerEvent e)
        {
            PreviewGeometrySnapshot geo = _lastGeometry;
            if (e.Kind == PreviewPatternPointerKind.Wheel)
            {
                if (DrawingOrResizingBar) { e.UseTimeWheel = true; return false; }
                if (geo != null && HandleTrackRangeWheel(geo, e.Location, e.WheelDelta)) return true;
                if (!e.Shift)
                {
                    if (BrushActive) UpdateBrush(e.Location);
                    return false;
                }
            }
            if (HandleTrackRangeDrag(geo, e)) return true;
            if (_creatingBatch)
            {
                if (e.Kind == PreviewPatternPointerKind.CaptureChanged || geo == null
                    || _preview.PatternBoundaryReasonForHost != PatternBoundaryReason.None || !BatchDraftContextCurrent())
                {
                    ReleaseDraftAndCapture();
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Down) return true;
            }
            if (BrushActive)
            {
                if (e.Kind == PreviewPatternPointerKind.CaptureChanged || geo == null
                    || _preview.PatternChartGeneration != _brushChartGeneration
                    || _preview.PatternBoundaryReasonForHost != PatternBoundaryReason.None)
                {
                    CancelBrush();
                    InvalidatePattern();
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Down) return true;
                if (e.Kind == PreviewPatternPointerKind.Move)
                {
                    UpdateBrush(e.Location);
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Up)
                {
                    if (e.Buttons == MouseButtons.Left) CompleteBrush(e.Location);
                    else { CancelBrush(); InvalidatePattern(); }
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Wheel)
                {
                    UpdateBrush(e.Location);
                }
            }
            if (_headerDragActive)
            {
                if (e.Kind == PreviewPatternPointerKind.CaptureChanged || geo == null
                    || geo.PatternBoundaryReason != PatternBoundaryReason.None
                    || !PatternGestureContextCurrent(_headerDragProject, _headerDragTarget,
                        _headerDragChartGeneration, _headerDragContextVersion))
                {
                    _preview.ReleasePatternCapture();
                    CancelHeaderDrag();
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Move)
                {
                    UpdateHeaderDrag(geo, e.Location);
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Up)
                {
                    if (e.Buttons == MouseButtons.Left) return CompleteHeaderDrag(geo, e);
                    CancelHeaderDrag();
                    return true;
                }
                if (e.Kind == PreviewPatternPointerKind.Down) return true;
            }
            if (!string.IsNullOrEmpty(_unsupportedMessage)) return true;   // 只读：不滚动/不选轨/不弹菜单
            if (geo == null || geo.ChartGeneration != _preview.PatternChartGeneration) return false;
            if (geo.PatternBoundaryReason != PatternBoundaryReason.None) return false; // 边界不参与 pattern 命中，交给 toolbar
            if (e.Kind == PreviewPatternPointerKind.Down)
            {
                ClearHeaderHoverStateForHost();
                Rectangle thumb = PatternThumb(geo);
                if (!thumb.IsEmpty && thumb.Contains(e.Location))
                {
                    _draggingThumb = true;
                    _dragStartX = e.Location.X;
                    _dragStartOffset = _offset;
                    return true;
                }
                if (_owner.HasMappingEditor)
                {
                    if (!geo.PatternRect.Contains(e.Location)) return false;
                    Point draftPoint = new Point(e.Location.X + _offset, e.Location.Y);
                    Rectangle draftBody = VisibleBodyContent(geo);
                    if (e.Buttons != MouseButtons.Left || !draftBody.Contains(draftPoint)) return true;
                    if (_owner.PickingGeneratedMember)
                    {
                        foreach (PreviewBarSnapshot member in geo.Bars)
                            if (member != null && member.Kind == PreviewMappingBarKind.BatchMember
                                && member.BatchOwnerId == _owner.GeneratedSettingsId && member.Rect.Contains(draftPoint))
                            {
                                _owner.PickGeneratedMember(member.MemberIndex);
                                break;
                            }
                    }
                    else
                    {
                        PreviewBarHit draftHit = geo.HitBar(draftPoint, MappingHandleId, draftBody);
                        if (draftHit != null && draftHit.Bar.Id == _owner.MappingEditorBarId)
                            BeginBarDrag(geo, draftHit, e.Location);
                    }
                    return true;
                }
                if (e.Buttons == MouseButtons.Right)
                {
                    _trackScaleMenuRequestTrackId = "";
                    string contextLayerId = "";
                    // T297：右键命中真实 bar 时先选中，再按选中态构建来源/编辑菜单。
                    Point rightContent = new Point(e.Location.X + _offset, e.Location.Y);
                    PreviewBarHit rightHit = geo.HitBar(rightContent, MappingHandleId, VisibleBodyContent(geo));
                    if (rightHit != null)
                    {
                        if (!_selectedMappingSet.Contains(rightHit.Bar.Id)) SelectMapping(rightHit.Bar.Id);
                        _hoverBarId = rightHit.Bar.Id;
                        ShowMappingTip(rightHit.Bar);
                    }
                    else
                    {
                        SelectMapping(null);
                        _hoverBarId = "";
                        HideTip();
                        PatternTrack scaleTrack = geo.TrackAtHeaderContent(rightContent);
                        PatternTrack contextTrack = scaleTrack ?? geo.TrackAtContent(rightContent);
                        if (contextTrack != null && contextTrack.Kind == PatternTrackKind.Layer)
                            contextLayerId = contextTrack.TrackId ?? "";
                        if (scaleTrack != null)
                            _trackScaleMenuRequestTrackId = scaleTrack.TrackId ?? "";
                    }
                    InvalidatePattern();
                    _owner.ShowPatternSourceMenu(_preview.PointToScreen(e.Location), contextLayerId);
                    _draggingThumb = false;
                    return true;
                }
                if (e.Buttons != MouseButtons.Left) return false;
                if (geo.HScrollBarRect.Contains(e.Location)) return true;
                Point content = new Point(e.Location.X + _offset, e.Location.Y);
                if (HandleHeaderDown(geo, e, content)) return true;
                PreviewBarHit barHit = geo.HitBar(content, MappingHandleId, VisibleBodyContent(geo));
                if (barHit != null)
                {
                    _hoverBarId = barHit.Bar.Id;
                    ShowMappingTip(barHit.Bar);
                    if (e.Control)
                    {
                        var ids = new List<string>(_selectedMappingIds);
                        if (!ids.Remove(barHit.Bar.Id)) ids.Add(barHit.Bar.Id);
                        SetSelectedMappings(ids);
                        return true;
                    }
                    if (!_selectedMappingSet.Contains(barHit.Bar.Id)) SelectMapping(barHit.Bar.Id);
                    if (_owner.MappingTool == SvMappingTool.SelectEdit &&
                        (_selectedMappingIds.Count == 1 || CanDragSelectedBars()))
                        BeginBarDrag(geo, barHit, e.Location);
                    return true;
                }
                if (geo.PatternRect.Contains(e.Location))
                {
                    SelectTrack(null);
                    PatternTrack bodyTrack = geo.TrackAtContent(content);
                    if (bodyTrack != null && bodyTrack.EditableBody
                        && VisibleBodyContent(geo).Contains(content))
                    {
                        if (_owner.MappingTool == SvMappingTool.SelectEdit) BeginBrush(bodyTrack, e.Location);
                        else if (_owner.MappingTool == SvMappingTool.Ordinary || _owner.MappingTool == SvMappingTool.Batch ||
                            _owner.MappingTool == SvMappingTool.Composite) BeginBarCreate(geo, bodyTrack, e.Location,
                            _owner.MappingTool == SvMappingTool.Batch || _owner.MappingTool == SvMappingTool.Composite, e.Shift);
                        return true;
                    }
                    SelectMapping(null);
                    _hoverBarId = "";
                    HideTip();
                }
                return geo.PatternRect.Contains(e.Location);
            }
            if (e.Kind == PreviewPatternPointerKind.Move)
            {
                if (_draggingThumb)
                {
                    Rectangle thumb = PatternThumb(geo);
                    if (thumb.Width > 0 && geo.HScrollBarRect.Width > thumb.Width)
                    {
                        int dx = e.Location.X - _dragStartX;
                        _offset = _dragStartOffset + (int)Math.Round(dx * (double)MaxOffset(geo) / (geo.HScrollBarRect.Width - thumb.Width));
                        ClampOffset(geo);
                        InvalidatePattern();
                    }
                    return true;
                }
                if (_draggingBar || _creatingBar)
                {
                    UpdateBarDraft(e.Location, true, e.Shift);
                    return true;
                }
                if (geo.HScrollBarRect.Contains(e.Location))
                {
                    ClearHeaderHoverStateForHost();
                    _hoverId = "";
                    _hoverBarId = "";
                    HideTip();
                    InvalidatePattern();
                    return true;
                }
                Point content = new Point(e.Location.X + _offset, e.Location.Y);
                if (HandleHeaderMove(geo, e, content))
                {
                    _hoverId = "";
                    _hoverBarId = "";
                    return true;
                }
                PreviewBarHit moveBar = geo.HitBar(content, MappingHandleId, VisibleBodyContent(geo));
                string barId = moveBar == null ? "" : (moveBar.Bar.Id ?? "");
                if (!string.Equals(barId, _hoverBarId, StringComparison.Ordinal) || (moveBar != null && _lastTipText.Length == 0))
                {
                    _hoverBarId = barId;
                    if (moveBar != null) ShowMappingTip(moveBar.Bar);
                    else HideTip();
                    InvalidatePattern();
                }
                if (moveBar != null) return true;
                PatternTrack hit = geo.TrackAtContent(content);
                string id = hit == null ? "" : (hit.TrackId ?? "");
                if (!string.Equals(id, _hoverId, StringComparison.Ordinal) || (hit != null && _lastTipText.Length == 0))
                {
                    _hoverId = id;
                    SetHoverTip(hit == null ? "" : hit.FullTitle);
                    InvalidatePattern();
                }
                return geo.PatternRect.Contains(e.Location);
            }
            if (e.Kind == PreviewPatternPointerKind.Up)
            {
                _draggingThumb = false;
                if (_creatingBatch) CompleteBatchDraft(e);
                else if (_draggingBar || _creatingBar)
                {
                    if (e.Buttons == MouseButtons.Left)
                    {
                        if (_dragMoved || e.Location != _dragStartPoint) UpdateBarDraft(e.Location, true, e.Shift);
                        CommitBarDraft(e);
                    }
                    else CancelBarDraft();
                }
                return true;
            }
            if (e.Kind == PreviewPatternPointerKind.Wheel)
            {
                if (!BrushActive && !geo.PatternRect.Contains(e.Location)) return false;
                ClearHeaderHoverStateForHost();
                int step = Math.Max(1, geo.W);
                _offset -= Math.Sign(e.WheelDelta) * step;
                ClampOffset(geo);
                if (_headerDragActive) UpdateHeaderDrag(geo, _headerDragPointer);
                else InvalidatePattern();
                return true;
            }
            if (e.Kind == PreviewPatternPointerKind.CaptureChanged)
            {
                _draggingThumb = false;
                CancelHeaderDrag();
                if (_draggingBar || _creatingBar) CancelBarDraft();
                return true;
            }
            return false;
        }

        public bool TryHandleKey(PreviewPatternKeyEvent e)
        {
            if (!string.IsNullOrEmpty(_unsupportedMessage)) return false;
            if (_headerDragActive && e.Key == Keys.Escape)
            {
                _preview.ReleasePatternCapture();
                CancelHeaderDrag();
                return true;
            }
            if (e.Key == System.Windows.Forms.Keys.Escape)
            {
                if (_owner.CancelGeneratedPick()) return true;
                if (BrushActive || _draggingBar || _creatingBar || _draftInvalid)
                {
                    bool hadInvalid = _draftInvalid;
                    ReleaseDraftAndCapture();
                    if (hadInvalid) _owner.SetPatternEditStatus(L.T("已取消长条编辑", "Mapping edit canceled"), false);
                }
                else if (!_owner.HasMappingEditor) { SelectTrack(null); SelectMapping(null); _hoverBarId = ""; HideTip(); InvalidatePattern(); }
                return true;
            }
            if (e.Key == System.Windows.Forms.Keys.Delete)
            {
                if (_owner.HasMappingEditor) return true;
                if (_headerDragActive) return true;
                if (BrushActive || _draggingBar || _creatingBar || _draftInvalid) { ReleaseDraftAndCapture(); return true; }
                DeleteSelectedBarViaSession();
                return true;
            }
            PreviewGeometrySnapshot geo = _lastGeometry;
            if (geo == null) return false;
            if (geo.PatternBoundaryReason != PatternBoundaryReason.None) return false;
            int step = Math.Max(1, geo.W);
            if (e.Key == System.Windows.Forms.Keys.Left) _offset -= step;
            else if (e.Key == System.Windows.Forms.Keys.Right) _offset += step;
            else if (e.Key == System.Windows.Forms.Keys.PageUp) _offset -= Math.Max(1, geo.PatternViewportWidth);
            else if (e.Key == System.Windows.Forms.Keys.PageDown) _offset += Math.Max(1, geo.PatternViewportWidth);
            else return false;
            ClearHeaderHoverStateForHost();
            ClampOffset(geo);
            if (_headerDragActive) UpdateHeaderDrag(geo, _headerDragPointer);
            else InvalidatePattern();
            return true;
        }

        public void SetPatternFocus(bool focused) { }
        public void ClearPatternHover() { _hoverId = ""; _hoverBarId = ""; ClearHeaderHoverStateForHost(); HideTip(); InvalidatePattern(); }
        public void OnPatternTransientLost()
        {
            if (_preview != null && !_preview.RightSvDrawing) _layerDragContextVersion++;
            _draggingThumb = false;
            _rangeScrollTrack = "";
            CancelHeaderDrag();
            CancelBarDraft();
            CancelBrush();
            _hoverId = "";
            _hoverBarId = "";
            ClearHeaderHoverStateForHost();
            HideTip();
            InvalidatePattern();
        }
        public void OnPatternDetached() { ClearAll(); }   // 永久 Detach/Dispose：清 offset/selected/range/hover
    }

    partial class MainForm
    {
        /// <summary>04A 宿主创建：右侧轨道只占 _beatmapBody 的右列，不改侧栏/BP 原绘制。</summary>
        void BuildSvTrackHost()
        {
            if (_beatmapBody == null || _beatmapPreview == null || _svTrackHost != null) return;
            _svTrackHost = new SvTrackHost(this);
            _svTrackHost.Dock = DockStyle.None;
            _svTrackHost.Width = 0;
            _svTrackHost.Visible = false;   // T265：旧 sibling 不再作为可见视觉
            _beatmapBody.Controls.Add(_svTrackHost);
            _svTrackHost.AttachPreview(_beatmapPreview);
            if (_patternPainter == null)
            {
                _patternPainter = new MainFormPatternPainter(this, _beatmapPreview);
                _beatmapPreview.AttachPatternPainter(_patternPainter);
            }

            _svTrackCollapseButton = new Button();
            _svTrackCollapseButton.Text = L.T("轨道", "Tracks");
            _svTrackCollapseButton.AutoSize = false;
            _svTrackCollapseButton.FlatStyle = FlatStyle.Flat;
            _svTrackCollapseButton.Font = Ui.SmallFont;
            _svTrackCollapseButton.BackColor = Ui.CardBg;
            _svTrackCollapseButton.ForeColor = Ui.Text;
            _svTrackCollapseButton.FlatAppearance.BorderColor = Ui.Border;
            _svTrackCollapseButton.TabStop = false;
            _svTrackCollapseButton.Visible = false;
            _svTrackCollapseButton.Click += delegate { ToggleSvTrackForcedOpen(); };
            _beatmapBody.Controls.Add(_svTrackCollapseButton);
            _svTrackCollapseButton.BringToFront();
            // 04A Dock 顺序：Fill 预览必须在 Right/Left 之后参与布局，否则会被右轨覆盖/覆盖右轨。
            _beatmapPreview.BringToFront();

            _afterUiApply.Add(delegate { UpdateSvTrackWidth(); });
            UpdateSvTrackWidth();
        }

        internal Doc SvTrackProject { get { return Current; } }
        internal BeatmapDoc SvTrackCurrentBeatmap { get { return CurrentBeatmapDoc(); } }
        internal SvTrackHost SvTrackHostControl { get { return _svTrackHost; } }
        /// <summary>04B-B：生产“新建 SV 图层”菜单入口（初始空层一次事务，Undo/保存复用现有入口）。</summary>
        internal void CreateSvLayerFromPatternMenu()
        {
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (project == null || target == null || target.SvUnsupported || _beatmapPreview == null)
            {
                if (_status != null) { _status.ForeColor = Ui.Warn; _status.Text = target != null && target.SvUnsupported ? L.T("未知 SV 数据版本，只读", "Unsupported SV data version (read-only)") : L.T("尚未打开谱面", "No beatmap open"); }
                return;
            }
            ISvBarEditProvider provider = CreateSvTrackEditProvider();
            if (provider == null) return;
            SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
            string layerId, error;
            int count = target.SvLayers == null ? 0 : target.SvLayers.Count;
            if (!session.AddLayer(L.T("SV 图层 ", "SV Layer ") + (count + 1).ToString(), out layerId, out error)
                || !session.TryCommit(out error))
            {
                if (_status != null) { _status.ForeColor = Ui.Warn; _status.Text = L.T("新建图层失败：", "Could not add layer: ") + error; }
                return;
            }
            RefreshSvTrackHost();
            if (_beatmapPreview != null) _beatmapPreview.InvalidatePatternForHost();
            if (_patternPainter != null) _patternPainter.ClearAll();
            if (_status != null) { _status.ForeColor = Ui.Subtle; _status.Text = L.T("已新建 SV 图层", "SV layer added"); }
        }

        /// <summary>04B-B：painter 读取当前菜单选源（UI-only）与删除选中条。</summary>
        internal string PatternSelectedSourceId { get { return _svTrackHost == null ? "" : _svTrackHost.SelectedSourceId; } }
        internal void DeleteSelectedPatternBar()
        {
            if (_patternPainter != null) _patternPainter.DeleteSelectedBarViaSession();
        }

        static SvBarData FindSvBarById(BeatmapDoc target, string barId)
        {
            if (target == null || target.SvLayers == null || string.IsNullOrEmpty(barId)) return null;
            for (int i = 0; i < target.SvLayers.Count; i++)
            {
                SvLayerData layer = target.SvLayers[i];
                if (layer == null || layer.Bars == null) continue;
                for (int j = 0; j < layer.Bars.Count; j++)
                {
                    SvBarData bar = layer.Bars[j];
                    if (bar != null && string.Equals(bar.Id, barId, StringComparison.Ordinal)) return bar;
                }
            }
            return null;
        }

        /// <summary>T297/04B-C：右键菜单的“精确编辑起止时间”是否可用（只对可选真实 bar）。</summary>
        internal bool CanEditSelectedSvBar()
        {
            if (HasMappingEditor || _patternPainter == null || string.IsNullOrEmpty(_patternPainter.SelectedBarId)) return false;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null || target.SvUnsupported) return false;
            return FindSvBarById(target, _patternPainter.SelectedBarId) != null;
        }

        internal void SetPatternEditStatus(string text, bool warn)
        {
            if (_status == null) return;
            _status.ForeColor = warn ? Ui.Warn : Ui.Subtle;
            _status.Text = text ?? "";
        }

        internal ISvBarEditProvider CreateSvTrackEditProvider()
        {
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (project == null || target == null) return null;
            return new MainFormSvEditProvider(this, project, target);
        }
        internal bool SvTrackForceOpen { get { return _svTrackForceOpen; } }
        internal Button SvTrackCollapseButtonForTest { get { return _svTrackCollapseButton; } }

        internal void RefreshSvTrackHost()
        {
            if (_svTrackHost != null) _svTrackHost.RefreshFromDoc();
            RefreshPatternHostData();
            UpdateSvTrackWidth();
        }

        internal MainFormPatternPainter PatternPainterForHost { get { return _patternPainter; } }
        internal void ShowPatternSourceMenu(Point screen, string contextLayerId)
        {
            if (_svTrackHost != null) _svTrackHost.ShowSourceMenuAt(screen, contextLayerId);
        }

        static void AssignBarCurveScales(List<PreviewBarSnapshot> bars)
        {
            if (bars == null) return;
            Dictionary<string, double> maxByTrack = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < bars.Count; i++)
            {
                PreviewBarSnapshot b = bars[i];
                if (b == null || b.Curve == null || !(b.Curve.MaxSv > 0)) continue;
                string key = b.TrackId ?? "";
                double current;
                maxByTrack.TryGetValue(key, out current);
                if (b.Curve.MaxSv > current) maxByTrack[key] = b.Curve.MaxSv;
            }
            for (int i = 0; i < bars.Count; i++)
            {
                PreviewBarSnapshot b = bars[i];
                if (b == null) continue;
                double scale;
                maxByTrack.TryGetValue(b.TrackId ?? "", out scale);
                b.CurveScaleMax = scale > 0 ? scale : 0;
            }
        }

        internal void RefreshPatternHostData()
        {
            if (_beatmapPreview == null) return;
            List<string> ids = new List<string>();
            List<string> titles = new List<string>();
            List<bool> visible = new List<bool>();
            List<string> statuses = new List<string>();
            var mixed = new List<bool>();
            BeatmapDoc bm = CurrentBeatmapDoc();
            bool baseVisible = bm == null || bm.SvBaseVisible;
            ids.Add("base"); titles.Add(L.T("osu 数据轨", "osu! SV"));
            visible.Add(baseVisible);
            mixed.Add(false);
            statuses.Add(baseVisible ? L.T("只读", "Read-only") : L.T("只读｜隐藏", "Read-only · Hidden"));
            if (_patternPainter != null) _patternPainter.SetUnsupported(bm != null && bm.SvUnsupported ? L.T("未知 SV 数据版本｜只读", "Unsupported SV data version (read-only)") : "");
            if (bm != null && bm.SvLayers != null)
            {
                foreach (SvLayerTrack track in SvLayerTrack.Collect(bm.SvLayers))
                {
                    SvLayerData layer = bm.SvLayers[track.Start];
                    ids.Add(track.Id);
                    titles.Add(track.IsGroup ? layer.TrackGroupName :
                        string.IsNullOrEmpty(layer.Name) ? (L.T("层 ", "Layer ") + (track.Start + 1).ToString()) : layer.Name);
                    visible.Add(track.AnyVisible);
                    mixed.Add(track.AnyVisible && !track.AllVisible);
                    statuses.Add(track.IsGroup ? string.Format(L.T("只读｜{0} 层", "Read-only · {0} layers"), track.Count)
                        : !layer.Visible ? L.T("隐藏", "Hidden") : layer.MappingItemCount == 0 ? L.T("空轨", "Empty") : L.T("可见", "Visible"));
                }
            }
            _beatmapPreview.SetPatternTracksForHost(ids.ToArray(), titles.ToArray(), visible.ToArray(), statuses.ToArray(), mixed.ToArray());
            RefreshPatternBarsOnly();
        }

        /// <summary>T280：仅刷新 bar 的只读 state 快照（源图案变空/恢复/删除），不重写轨/模型/Undo。</summary>
        internal void RefreshPatternBarsOnly()
        {
            if (_beatmapPreview == null) return;
            BeatmapDoc bm = CurrentBeatmapDoc();
            _beatmapPreview.SetSvRangesForHost(bm);
            Doc project = Current;
            BeatmapDoc display = BuildTimeEditorPreview(bm);
            if (_patternPainter != null) _patternPainter.RefreshLayerGroupCurves(project, bm);
            if (_svTrackHost != null) _svTrackHost.ReconcileMappingSource(project, bm);
            double draftStart, draftEnd;
            bool showDraft = TryGetGeneratedSettingsRange(out draftStart, out draftEnd);
            _compoundMappingErrors.Clear();
            List<PreviewBarSnapshot> bars = new List<PreviewBarSnapshot>();
            if (display != null && display.SvLayers != null)
            {
                var sources = new Dictionary<string, SourcePatternOption>(StringComparer.Ordinal);
                foreach (SvLayerData layer in display.SvLayers)
                {
                    if (layer == null) continue;
                    foreach (SvBarData bar in layer.Bars)
                    {
                        if (bar == null) continue;
                        SourcePatternOption option = FindPreviewSource(project, bm, sources, bar.SourceSheetId);
                        bars.Add(BuildPreviewBar(project, bm, layer, bar, option));
                    }
                    foreach (SvBatchMappingData batch in layer.Batches)
                    {
                        if (batch == null || (showDraft && batch.Id == GeneratedSettingsId)) continue;
                        SourcePatternOption option = batch.IsCompound ? null : FindPreviewSource(project, bm, sources, batch.SourceSheetId);
                        var outer = new PreviewBarSnapshot
                        {
                            Id = batch.Id, TrackId = layer.Id, LayerId = layer.Id, SourceSheetId = batch.SourceSheetId,
                            SourceName = batch.Name, StartMs = batch.StartMs, EndMs = batch.EndMs,
                            Kind = PreviewMappingBarKind.BatchOuter, IsCompound = batch.IsCompound
                        };
                        ApplyPreviewMappingState(outer, layer.Visible, batch.Participates, batch.IsCompound, option);
                        bars.Add(outer);
                        IList<SvGradientMember> gradient = null;
                        if (batch.IsCompound)
                        {
                            string diagnostic;
                            if (!SvGradientGenerator.TryResolve(project, batch, out gradient, out diagnostic))
                            {
                                outer.State = PreviewBarSourceState.Invalid;
                                outer.StatusText = diagnostic;
                                _compoundMappingErrors[batch.Id] = diagnostic;
                                continue;
                            }
                            outer.State = PreviewBarSourceState.Linked;
                            outer.StatusText = "";
                        }
                        for (int i = 0; i < batch.Members.Count; i++)
                        {
                            SvBarData member = batch.Members[i];
                            if (member == null) continue;
                            PreviewBarSnapshot inner = BuildPreviewBar(project, bm, layer,
                                gradient == null ? member : SvGradientGenerator.Materialize(member, gradient[i]), option);
                            inner.Kind = PreviewMappingBarKind.BatchMember;
                            inner.BatchOwnerId = batch.Id;
                            inner.IsCompound = batch.IsCompound;
                            inner.MemberIndex = i;
                            if (gradient != null)
                            {
                                inner.GradientFallback = gradient[i].UsedFallback;
                                inner.StatusText = "";
                            }
                            bars.Add(inner);
                        }
                    }
                }
            }
            BeatmapDoc composition = showDraft && bm != null
                ? AppendGeneratedSettingsPreview(project, bm, bars, draftStart, draftEnd) : display;
            _beatmapPreview.SetSvFinalCompositeForHost(project, composition);
            PublishMappingSnapshots(bm, bars);
        }

        static SourcePatternOption FindPreviewSource(Doc project, BeatmapDoc target,
            Dictionary<string, SourcePatternOption> sources, string sourceId)
        {
            sourceId = sourceId ?? "";
            SourcePatternOption option;
            if (!sources.TryGetValue(sourceId, out option))
            {
                option = SourcePatternCatalog.Find(project, target, sourceId);
                sources.Add(sourceId, option);
            }
            return option;
        }

        static PreviewBarSnapshot BuildPreviewBar(Doc project, BeatmapDoc target, SvLayerData layer,
            SvBarData bar, SourcePatternOption option)
        {
            var snapshot = new PreviewBarSnapshot
            {
                Id = bar.Id ?? "", LayerId = layer.Id ?? "", TrackId = layer.Id ?? "",
                SourceSheetId = bar.SourceSheetId ?? "", SourceName = option == null ? "" : option.Name,
                StartMs = bar.StartMs, EndMs = bar.EndMs
            };
            ApplyPreviewMappingState(snapshot, layer.Visible, bar.Participates, bar.Detached, option);
            SvBarCurveProjection curve;
            string error;
            bool projected = bar.Detached
                ? SvBarCurveProjection.TryBuild(project, target, bar, out curve, out error)
                : SvBarCurveProjection.TryBuildLinked(option, bar, out curve, out error);
            if (projected) snapshot.Curve = curve;
            return snapshot;
        }

        static void ApplyPreviewMappingState(PreviewBarSnapshot snapshot, bool layerVisible, bool participates,
            bool detached, SourcePatternOption option)
        {
            snapshot.DrawOpacity = layerVisible && participates ? 1.0 : 0.5;
            if (!layerVisible && !participates) snapshot.ParticipationStatus = L.T("映射及图层均已退出合成", "Mapping and layer excluded from output");
            else if (!layerVisible) snapshot.ParticipationStatus = L.T("所属图层已退出合成", "Layer excluded from output");
            else if (!participates) snapshot.ParticipationStatus = L.T("映射已退出合成", "Mapping excluded from output");
            if (detached) snapshot.State = PreviewBarSourceState.Detached;
            else if (option == null || option.State == SourcePatternState.Missing) snapshot.State = PreviewBarSourceState.Missing;
            else if (option.State == SourcePatternState.Empty) snapshot.State = PreviewBarSourceState.Empty;
            else if (option.State == SourcePatternState.Invalid) snapshot.State = PreviewBarSourceState.Invalid;
            else if (option.State == SourcePatternState.MapCycle) snapshot.State = PreviewBarSourceState.MapCycle;
            switch (snapshot.State)
            {
                case PreviewBarSourceState.Detached: snapshot.StatusText = L.T("脱离", "Detached"); break;
                case PreviewBarSourceState.Missing: snapshot.StatusText = L.T("源已删除｜已跳过", "Source deleted (skipped)"); break;
                case PreviewBarSourceState.Empty: snapshot.StatusText = L.T("源图案为空", "The source pattern is empty."); break;
                case PreviewBarSourceState.Invalid: snapshot.StatusText = L.T("源数据异常", "Invalid source data"); break;
                case PreviewBarSourceState.MapCycle: snapshot.StatusText = L.T("映射循环", "Circular mapping"); break;
            }
        }

        internal void PublishMappingSnapshots(BeatmapDoc bm, List<PreviewBarSnapshot> bars)
        {
            bars.Sort(delegate(PreviewBarSnapshot a, PreviewBarSnapshot b)
            {
                int trackOrder = string.CompareOrdinal(a.TrackId, b.TrackId);
                if (trackOrder != 0) return trackOrder;
                int timeOrder = a.StartMs.CompareTo(b.StartMs);
                return timeOrder != 0 ? timeOrder : string.CompareOrdinal(a.Id, b.Id);
            });
            PreviewBarSnapshot previous = null;
            Dictionary<string, List<PreviewBarSnapshot>> membersByOuter = null;
            foreach (PreviewBarSnapshot bar in bars)
            {
                bar.SharesHead = bar.SharesTail = false;
                if (bar.Kind == PreviewMappingBarKind.BatchMember)
                {
                    if (membersByOuter == null) membersByOuter = new Dictionary<string, List<PreviewBarSnapshot>>(StringComparer.Ordinal);
                    List<PreviewBarSnapshot> siblings;
                    if (!membersByOuter.TryGetValue(bar.BatchOwnerId, out siblings))
                    {
                        siblings = new List<PreviewBarSnapshot>();
                        membersByOuter.Add(bar.BatchOwnerId, siblings);
                    }
                    if (siblings.Count > 0) MarkSharedMappingEdge(siblings[siblings.Count - 1], bar);
                    siblings.Add(bar);
                    continue;
                }
                MarkSharedMappingEdge(previous, bar);
                previous = bar;
            }
            if (membersByOuter != null)
            {
                // Keep every outer followed by its members for both renderers and geometry clipping.
                var ordered = new List<PreviewBarSnapshot>(bars.Count);
                foreach (PreviewBarSnapshot bar in bars)
                {
                    if (bar.Kind == PreviewMappingBarKind.BatchMember) continue;
                    ordered.Add(bar);
                    List<PreviewBarSnapshot> siblings;
                    if (bar.Kind != PreviewMappingBarKind.BatchOuter || !membersByOuter.TryGetValue(bar.Id, out siblings)) continue;
                    foreach (PreviewBarSnapshot member in siblings)
                    {
                        member.DrawOpacity = bar.DrawOpacity;
                        ordered.Add(member);
                    }
                }
                bars = ordered;
            }
            AssignBarCurveScales(bars);
            if (_patternPainter != null) _patternPainter.AssignTrackScalesForHost(bm, bars);
            _beatmapPreview.SetPatternBarsForHost(bars.ToArray());
            if (_patternPainter != null) _patternPainter.RefreshMappingSelection(bars);
            NotifyMappingDocumentChanged();
        }

        static void MarkSharedMappingEdge(PreviewBarSnapshot previous, PreviewBarSnapshot next)
        {
            if (previous != null && previous.TrackId == next.TrackId && previous.EndMs == next.StartMs)
                previous.SharesTail = next.SharesHead = true;
        }

        internal void ResetSvTrackTransientState(bool preserveMappingSource = false)
        {
            // P2：临时覆盖打开也是瞬态；切页签/项目/关闭/视图时必须清除，避免残留。
            _svTrackForceOpen = false;
            if (_svTrackHost != null) _svTrackHost.ResetTransientState(preserveMappingSource);
            if (_patternPainter != null) _patternPainter.ClearMappingContext();
            // Reset also runs between project/index/tab-owner updates. Do not resolve
            // Current or the previous UI tabs here: CurrentBeatmapDoc can materialize
            // missing tab documents into the wrong project. RefreshSvTrackHost runs
            // layout after the caller has finished synchronizing its target context.
        }

        internal void SetSvTrackForcedOpenForHost(bool on)
        {
            _svTrackForceOpen = on;
            UpdateSvTrackWidth();
            if (_svTrackHost != null) _svTrackHost.RefreshFromDoc();
        }

        internal void ToggleSvTrackForcedOpen()
        {
            SetSvTrackForcedOpenForHost(!_svTrackForceOpen);
        }

        /// <summary>04A 三档宽度预算；测试直接调用，避免依赖窗口 DPI。</summary>
        internal static SvTrackLayout ComputeSvTrackLayout(int available, int layerCount, bool forceOpen)
        {
            int minTrack = Ui.S(120);
            int previewMin = Ui.S(420);
            int previewAbsMin = Ui.S(300);
            int padding = Ui.S(12);
            int perLayer = Ui.S(44);
            int need = padding + Math.Max(0, layerCount) * perLayer;
            SvTrackLayout layout = new SvTrackLayout();
            int avail = Math.Max(0, available);
            if (avail >= previewMin + minTrack)
            {
                layout.Mode = SvTrackWidthMode.Normal;
                layout.TrackWidth = Math.Max(minTrack, Math.Min(need, avail - previewMin));
                return layout;
            }
            if (avail >= previewAbsMin + minTrack)
            {
                layout.Mode = SvTrackWidthMode.MinTrack;
                layout.TrackWidth = minTrack;
                return layout;
            }
            if (forceOpen)
            {
                layout.Mode = SvTrackWidthMode.ForcedOverlay;
                layout.TrackWidth = Math.Min(minTrack, Math.Max(1, avail));
                return layout;
            }
            layout.Mode = SvTrackWidthMode.Collapsed;
            layout.TrackWidth = 0;
            return layout;
        }

        /// <summary>按 _beatmapBody 当前宽度刷新三档宿主；幂等，可由 Resize/Switch/文档变化调用。</summary>
        internal void UpdateSvTrackWidth()
        {
            if (_svTrackHost == null || _beatmapBody == null || _svTrackHost.IsDisposed) return;
            int bodyW = Math.Max(1, _beatmapBody.ClientSize.Width);
            // Workspace docking already budgets side panes, bottom trays and tools.
            // A horizontal sidebar spans most of the body; subtracting its width
            // again would make the hidden compatibility host report zero space.
            int sidebarW = _chartSidebar == null || !_chartSidebar.Visible || _chartSidebar.Dock != DockStyle.Left
                ? 0 : Math.Max(0, _chartSidebar.Width);
            int available = _workspaceCanvas != null && !_workspaceCanvas.IsDisposed
                ? Math.Max(0, _workspaceCanvas.ClientSize.Width) : Math.Max(0, bodyW - sidebarW);
            int layerCount = 0;
            BeatmapDoc bm = CurrentBeatmapDoc();
            if (bm != null && bm.SvLayers != null) layerCount = bm.SvLayers.Count;
            SvTrackLayout layout = ComputeSvTrackLayout(available, layerCount, false);
            if (layout.Mode == SvTrackWidthMode.Collapsed && _svTrackForceOpen)
                layout = ComputeSvTrackLayout(available, layerCount, true);
            else if (layout.Mode != SvTrackWidthMode.Collapsed)
                _svTrackForceOpen = false;

            _svTrackHost.ApplyLayoutStateOnly(layout.Mode, layout.TrackWidth);
            _svTrackHost.Visible = false;
            if (_svTrackCollapseButton != null) _svTrackCollapseButton.Visible = false;
            if (_beatmapPreview != null)
            {
                // T276：BP 是 pattern 几何唯一来源；MainForm 不复制 reserve/布局公式。
                _beatmapPreview.RefreshHostPatternLayout();
                if (_view == EditorView.Beatmap)
                {
                    bool boundary = _beatmapPreview.PatternBoundaryReasonForHost != PatternBoundaryReason.None;
                    if (boundary || _patternBoundaryStatusActive)
                    {
                        _patternBoundaryStatusActive = boundary;
                        UpdateBeatmapStatus();
                    }
                }
                _beatmapPreview.BringToFront();
            }
        }
    }
}
