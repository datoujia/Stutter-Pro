using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        const string MappingPatternPrefix = "pattern:";
        const string MappingGroupPrefix = "group:";
        const string MappingBarPrefix = "bar:";
        readonly Dictionary<string, MappingManagerRow> _mappingRows =
            new Dictionary<string, MappingManagerRow>(StringComparer.Ordinal);
        readonly Dictionary<string, SvMappingGroupData> _mappingGroupsById =
            new Dictionary<string, SvMappingGroupData>(StringComparer.Ordinal);
        readonly Dictionary<string, SvBarData> _mappingBarsById =
            new Dictionary<string, SvBarData>(StringComparer.Ordinal);
        readonly Dictionary<string, SvBatchMappingData> _mappingBatchesById =
            new Dictionary<string, SvBatchMappingData>(StringComparer.Ordinal);
        readonly Dictionary<string, string> _compoundMappingErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        Panel _mappingPane;
        WorkspaceGrip _mappingDivider;
        MappingManagerPanel _mappingManager;
        MappingToolBar _mappingTools;
        Doc _mappingProject;
        BeatmapDoc _mappingBeatmap;
        void BuildMappingPane()
        {
            _mappingPane = new Panel { Margin = Padding.Empty };
            _mappingManager = new MappingManagerPanel { Dock = DockStyle.Fill, Margin = Padding.Empty,
                ShowSourcePlot = GlobalSettings.ShowMappingSourcePlot };
            _mappingTools = new MappingToolBar { Margin = Padding.Empty, BatchEnabled = true, CompositeEnabled = true };
            _mappingDivider = new WorkspaceGrip(L.T("调整映射管理器宽度", "Resize the Mapping Manager"), true, () => -_mappingPane.Width, delegate(int value)
            {
                LayoutPrefs.Manager[LayoutPrefs.Index] = Fraction(WorkspaceLayout.Clamp(-value,
                    MappingManagerPanel.MinimumExpandedWidth, Ui.S(640)), ChartWorkspaceWidth);
                LayoutWorkspace();
            }, GlobalSettings.Save);
            _mappingPane.Controls.Add(_mappingManager);
            _mappingTools.ModeRequested += delegate(MappingToolMode mode)
            {
                if (mode == MappingToolMode.LayoutAdjustment) SetMappingTool(SvMappingTool.LayoutAdjustment);
                else if (mode == MappingToolMode.SelectEdit) SetMappingTool(SvMappingTool.SelectEdit);
                else if (mode == MappingToolMode.Ordinary) SetMappingTool(SvMappingTool.Ordinary);
                else if (mode == MappingToolMode.Batch) SetMappingTool(SvMappingTool.Batch);
                else if (mode == MappingToolMode.Composite) SetMappingTool(SvMappingTool.Composite);
                else if (mode == MappingToolMode.Note) SetMappingTool(SvMappingTool.Note);
                else if (mode == MappingToolMode.Reverse) SetMappingTool(SvMappingTool.Reverse);
                else if (mode == MappingToolMode.Filter) SetMappingTool(SvMappingTool.Filter);
            };
            _beatmapPreview.LayoutAdjustmentChanged += delegate
            {
                if(!_beatmapPreview.LayoutAdjustmentActive&&MappingTool==SvMappingTool.LayoutAdjustment)SetMappingTool(SvMappingTool.SelectEdit);
            };
            MappingToolChanged += delegate
            {
                switch (MappingTool)
                {
                    case SvMappingTool.LayoutAdjustment: _mappingTools.Mode = MappingToolMode.LayoutAdjustment; break;
                    case SvMappingTool.Ordinary: _mappingTools.Mode = MappingToolMode.Ordinary; break;
                    case SvMappingTool.Batch: _mappingTools.Mode = MappingToolMode.Batch; break;
                    case SvMappingTool.Composite: _mappingTools.Mode = MappingToolMode.Composite; break;
                    case SvMappingTool.Note: _mappingTools.Mode = MappingToolMode.Note; break;
                    case SvMappingTool.Reverse: _mappingTools.Mode = MappingToolMode.Reverse; break;
                    case SvMappingTool.Filter: _mappingTools.Mode = MappingToolMode.Filter; break;
                    default: _mappingTools.Mode = MappingToolMode.SelectEdit; break;
                }
            };
            BatchMappingCreateRequested += ShowBatchMappingCreate;
            BatchMappingEditRequested += ShowBatchMappingEdit;
            MappingSourceChanged += delegate
            {
                SyncMappingSelection(false);
                RefreshMappingSourcePlot();
            };
            MappingDocumentChanged += delegate { RefreshMappingManager(); };
            _mappingManager.RowActivated += ActivateMappingRow;
            _mappingManager.PatternOpened += OpenMappingPattern;
            _mappingManager.PatternReorderRequested += ReorderMappingPatterns;
            _mappingManager.RowLocated += delegate(string key)
            {
                if (!key.StartsWith(MappingBarPrefix, StringComparison.Ordinal)) return;
                if (!LocateMapping(key.Substring(MappingBarPrefix.Length)))
                    SetPatternEditStatus(L.T("当前预览无法定位该长条", "Could not locate this mapping in the current preview."), true);
            };
            _mappingManager.RowActionRequested += ExecuteMappingRowAction;
            _mappingManager.DropRequested += DropMappingRow;
            _mappingManager.BatchDropRequested += DropMappingRows;
            _mappingManager.SelectionRequested += SelectMappingRows;
            _mappingManager.DeleteSelectionRequested += delegate
            {
                if (_patternPainter != null) _patternPainter.DeleteSelectedBarViaSession(true);
            };
            AttachMappingPane(_beatmapPreview);
            _afterUiApply.Add(LayoutMappingPane);
        }

        void AttachMappingPane(Control preview)
        {
            if (_mappingPane == null) return;
            AttachWorkspace(preview);
            BindNoteEditor(preview as BeatmapPreview);
            BindSvRangeTools(preview as BeatmapPreview);
            if (_uiApplyDone) LayoutMappingPane();
        }

        void LayoutMappingPane() { LayoutWorkspace(); }

        MappingManagerRow AddMappingRow(MappingManagerRow parent, string key, MappingRowKind kind, string name)
        {
            var row = new MappingManagerRow(key, kind, name);
            _mappingRows.Add(key, row);
            if (parent != null) parent.Children.Add(row);
            return row;
        }

        MappingManagerRow MappingParent(string sheetId, MappingManagerRow detached, MappingManagerRow missing)
        {
            if (string.IsNullOrEmpty(sheetId)) return detached;
            MappingManagerRow row;
            return _mappingRows.TryGetValue(MappingPatternPrefix + sheetId, out row) ? row : missing;
        }

        void RefreshMappingManager()
        {
            if (_mappingManager == null || _mappingManager.IsDisposed) return;
            _mappingProject = Current;
            _mappingBeatmap = CurrentBeatmapDoc();
            if (_beatmapPreview != null)
                _beatmapPreview.SetLayoutDocumentKey(_mappingBeatmap == null ? null : _mappingBeatmap.Id);
            _mappingRows.Clear();
            _mappingGroupsById.Clear();
            _mappingBarsById.Clear();
            _mappingBatchesById.Clear();
            var ordinary = AddMappingRow(null, "ordinary", MappingRowKind.OrdinarySection, L.T("普通映射", "Standard Mapping"));
            var composite = AddMappingRow(null, "composite", MappingRowKind.CompositeSection, L.T("复合映射", "Composite Mapping"));
            var detached = AddMappingRow(ordinary, "detached", MappingRowKind.SpecialGroup, L.T("已脱离", "Detached"));
            var missing = AddMappingRow(ordinary, "missing", MappingRowKind.SpecialGroup, L.T("源已删除", "Source Deleted"));
            composite.DropKind = MappingDropKind.Composite;
            detached.DropKind = MappingDropKind.Detached;
            missing.DropKind = MappingDropKind.Missing;
            foreach (Sheet sheet in _mappingProject.Sheets)
                AddMappingRow(ordinary, MappingPatternPrefix + sheet.Id, MappingRowKind.PatternGroup, sheet.Name).DropKind = MappingDropKind.Pattern;
            if (_mappingBeatmap != null && !_mappingBeatmap.SvUnsupported)
                AddMappingContents(_mappingBeatmap, detached, missing, composite);
            AggregateMappingEye(ordinary);
            AggregateMappingEye(composite);
            string beatmapName = _mappingBeatmap == null ? "" : _mappingBeatmap.Name;
            _mappingManager.SetRows(new[] { ordinary, composite }, beatmapName);
            SyncPatternMappingRows(ordinary, composite, beatmapName);
            RestoreMappingSource();
            SyncMappingSelection(false);
            RefreshMappingSourcePlot();
            LayoutMappingPane();
        }

        void ApplyMappingSourcePlotVisibility()
        {
            _mappingManager.ShowSourcePlot = !_combinedEditors && GlobalSettings.ShowMappingSourcePlot;
            RefreshMappingSourcePlot();
        }

        void RefreshMappingSourcePlot()
        {
            if (_mappingManager == null || _mappingManager.IsDisposed || !_mappingManager.ShowSourcePlot) return;
            _mappingManager.SetSourcePlot(_mappingBeatmap != null && ReferenceEquals(_mappingProject, Current)
                ? SourcePatternCatalog.Find(_mappingProject, _mappingBeatmap, PatternSelectedSourceId) : null);
        }

        bool RefreshSplitMappingSourceAfterEdit()
        {
            if (!_combinedEditors && _patternWindow == null && _beatmapWindow == null) return false;
            if (_mappingManager == null) return false;
            CaptureUi();
            RefreshPatternBarsOnly();
            return true;
        }

        void RestoreMappingSource()
        {
            string source = PatternSelectedSourceId;
            string group = MappingSourceGroupId;
            SvMappingGroupData currentGroup;
            if (!string.IsNullOrEmpty(group) && _mappingGroupsById.TryGetValue(group, out currentGroup))
                source = currentGroup.SourceSheetId;
            else group = "";
            if (string.IsNullOrEmpty(source) || _mappingProject.FindSheetById(source) == null)
                SetMappingSource("", "");
            else
                SetMappingSource(source, group);
        }

        void AddMappingContents(BeatmapDoc beatmap, MappingManagerRow detached, MappingManagerRow missing,
            MappingManagerRow composite)
        {
            foreach (SvMappingGroupData group in beatmap.SvMappingGroups)
            {
                if (group == null || string.IsNullOrEmpty(group.Id) || _mappingGroupsById.ContainsKey(group.Id)) continue;
                _mappingGroupsById.Add(group.Id, group);
                bool isComposite = group.Kind == SvMappingGroupKind.Composite;
                MappingManagerRow parent = isComposite ? composite : group.Kind == SvMappingGroupKind.Missing
                    ? missing : MappingParent(group.SourceSheetId, detached, missing);
                var row = AddMappingRow(parent, MappingGroupPrefix + group.Id,
                    isComposite ? MappingRowKind.CompositeGroup : MappingRowKind.Subgroup, group.Name);
                row.DropKind = parent == detached ? MappingDropKind.DetachedSubgroup : parent.DropKind;
            }
            var layers = new Dictionary<string, SvLayerData>(StringComparer.Ordinal);
            var bars = new List<SvBarData>();
            foreach (SvLayerData layer in beatmap.SvLayers)
            {
                if (layer == null) continue;
                layers[layer.Id] = layer;
                if (layer.Bars != null)
                    foreach (SvBarData bar in layer.Bars)
                        if (bar != null) bars.Add(bar);
            }
            bars.Sort(delegate(SvBarData a, SvBarData b)
            {
                int order = a.StartMs.CompareTo(b.StartMs);
                if (order == 0) order = a.EndMs.CompareTo(b.EndMs);
                return order == 0 ? StringComparer.Ordinal.Compare(a.Id, b.Id) : order;
            });
            foreach (SvBarData bar in bars)
            {
                if (string.IsNullOrEmpty(bar.Id) || _mappingBarsById.ContainsKey(bar.Id)) continue;
                _mappingBarsById.Add(bar.Id, bar);
                MappingManagerRow parent;
                if (string.IsNullOrEmpty(bar.MappingGroupId)
                    || !_mappingRows.TryGetValue(MappingGroupPrefix + bar.MappingGroupId, out parent))
                    parent = MappingParent(bar.Detached ? "" : bar.SourceSheetId, detached, missing);
                string range = bar.StartMs.ToString("0.##########", CultureInfo.InvariantCulture) + "–"
                    + bar.EndMs.ToString("0.##########", CultureInfo.InvariantCulture);
                var row = AddMappingRow(parent, MappingBarPrefix + bar.Id, MappingRowKind.Mapping,
                    string.IsNullOrEmpty(bar.RemarkName) ? range : bar.RemarkName);
                row.CanReverse = bar.Detached;
                row.Eye = bar.Participates ? MappingEyeState.Open : MappingEyeState.Closed;
                SvLayerData layer;
                layers.TryGetValue(bar.LayerId ?? "", out layer);
                string note = !bar.Participates ? L.T(" · 此长条已排除", " · Mapping excluded") : "";
                if (layer != null && !layer.Visible) note += L.T(" · 所属图层已排除", " · Layer excluded");
                if (!bar.Detached && !_mappingRows.ContainsKey(MappingPatternPrefix + bar.SourceSheetId))
                    note += L.T(" · 源已删除", " · Source deleted");
                row.Detail = range + " ms" + (layer == null ? "" : " · " + layer.Name) + note;
            }
            foreach (SvLayerData layer in beatmap.SvLayers)
            {
                if (layer == null) continue;
                foreach (SvBatchMappingData batch in layer.Batches)
                {
                    if (batch == null || string.IsNullOrEmpty(batch.Id)) continue;
                    string key = MappingBarPrefix + batch.Id;
                    if (_mappingRows.ContainsKey(key)) continue;
                    _mappingBatchesById.Add(batch.Id, batch);
                    MappingManagerRow parent;
                    if (string.IsNullOrEmpty(batch.MappingGroupId)
                        || !_mappingRows.TryGetValue(MappingGroupPrefix + batch.MappingGroupId, out parent))
                        parent = batch.IsCompound ? composite : MappingParent(batch.SourceSheetId, detached, missing);
                    var row = AddMappingRow(parent, key,
                        batch.IsCompound ? MappingRowKind.Composite : MappingRowKind.Batch, batch.Name);
                    row.Eye = batch.Participates ? MappingEyeState.Open : MappingEyeState.Closed;
                    string diagnostic;
                    if (batch.IsCompound && _compoundMappingErrors.TryGetValue(batch.Id, out diagnostic))
                    {
                        row.Invalid = true;
                        row.Detail = diagnostic;
                    }
                    else if (!batch.Participates) row.Detail = L.T("此映射条已排除", "Mapping excluded");
                    else if (!layer.Visible) row.Detail = L.T("所属图层已排除", "Layer excluded");
                    else if (!batch.IsCompound && !_mappingRows.ContainsKey(MappingPatternPrefix + batch.SourceSheetId))
                        row.Detail = L.T("源已删除", "Source Deleted");
                }
            }
        }

        static MappingEyeState AggregateMappingEye(MappingManagerRow row)
        {
            if (row.Key.StartsWith(MappingBarPrefix, StringComparison.Ordinal)) return row.Eye;
            bool open = false, closed = false;
            foreach (MappingManagerRow child in row.Children)
            {
                MappingEyeState state = AggregateMappingEye(child);
                open |= state == MappingEyeState.Open || state == MappingEyeState.Mixed;
                closed |= state == MappingEyeState.Closed || state == MappingEyeState.Mixed;
            }
            row.Eye = open ? (closed ? MappingEyeState.Mixed : MappingEyeState.Open)
                : (closed ? MappingEyeState.Closed : MappingEyeState.Unavailable);
            return row.Eye;
        }

        void SyncMappingSelection(bool reveal)
        {
            if (_mappingManager == null) return;
            string sheet = PatternSelectedSourceId;
            string group = MappingSourceGroupId;
            string source = string.IsNullOrEmpty(sheet) ? "" : MappingPatternPrefix + sheet;
            SvMappingGroupData sourceGroup;
            if (!string.IsNullOrEmpty(group) && _mappingGroupsById.TryGetValue(group, out sourceGroup))
                source = MappingGroupPrefix + sourceGroup.Id;
            var keys = new List<string>();
            foreach (string id in SelectedMappingIds) keys.Add(MappingBarPrefix + id);
            _mappingManager.SetSelection(source, keys, reveal);
        }

        void ActivateMappingRow(string key)
        {
            MappingManagerRow row;
            if (!_mappingRows.TryGetValue(key, out row)) return;
            if (key.StartsWith(MappingBarPrefix, StringComparison.Ordinal))
            {
                SetSelectedMappings(new[] { key.Substring(MappingBarPrefix.Length) });
                return;
            }
            string source, group;
            if (!TryMappingSource(key, out source, out group)) return;
            SetMappingSource(source, group);
            if (_combinedEditors && row.Kind == MappingRowKind.PatternGroup && !HasMappingEditor)
                SwitchSheet(MappingPatternIndex(key));
        }

        int MappingPatternIndex(string key)
        {
            if (!ReferenceEquals(Current, _mappingProject) || !key.StartsWith(MappingPatternPrefix, StringComparison.Ordinal))
                return -1;
            string id = key.Substring(MappingPatternPrefix.Length);
            return _mappingProject.Sheets.FindIndex(sheet => sheet.Id == id);
        }

        void OpenMappingPattern(string key)
        {
            int index = MappingPatternIndex(key);
            if (index >= 0 && ActivatePatternForTreeNavigation()) SwitchSheet(index);
        }

        void ReorderMappingPatterns(string source, string target, bool after)
        {
            int from = MappingPatternIndex(source), targetIndex = MappingPatternIndex(target);
            if (from < 0 || targetIndex < 0 || from == targetIndex) return;
            int insertion = targetIndex + (after ? 1 : 0);
            ReorderSheet(from, insertion - (from < insertion ? 1 : 0));
        }

        bool TryMappingSource(string key, out string source, out string group)
        {
            source = group = "";
            if (key.StartsWith(MappingPatternPrefix, StringComparison.Ordinal))
                source = key.Substring(MappingPatternPrefix.Length);
            else if (key.StartsWith(MappingGroupPrefix, StringComparison.Ordinal))
            {
                SvMappingGroupData value;
                if (!_mappingGroupsById.TryGetValue(key.Substring(MappingGroupPrefix.Length), out value)) return false;
                source = value.SourceSheetId;
                group = value.Id;
            }
            return !string.IsNullOrEmpty(source) && _mappingProject.FindSheetById(source) != null;
        }

        void SelectMappingRows(IEnumerable<string> keys)
        {
            var ids = new List<string>();
            foreach (string key in keys)
                if (key.StartsWith(MappingBarPrefix, StringComparison.Ordinal))
                    ids.Add(key.Substring(MappingBarPrefix.Length));
            if (_patternPainter == null) return;
            _patternPainter.ReleaseDraftAndCapture();
            _patternPainter.SetSelectedMappings(ids, false);
        }

        SvBarEditSession OpenMappingEdit()
        {
            if (!MappingManagerContextCurrent()) return null;
            return new SvBarEditSession(_mappingProject, _mappingBeatmap.Id, CreateSvTrackEditProvider());
        }

        bool MappingManagerContextCurrent()
        {
            return _mappingBeatmap != null && !_mappingBeatmap.SvUnsupported
                && ReferenceEquals(Current, _mappingProject) && ReferenceEquals(CurrentBeatmapDoc(), _mappingBeatmap);
        }

        void FinishMappingEdit(SvBarEditSession session, bool changed, string error)
        {
            if (changed && !session.HasChanges) return;
            if (!changed || !session.TryCommit(out error)) SetPatternEditStatus(error, true);
        }

        void CreateMappingSubgroup(string key)
        {
            if (!MappingManagerContextCurrent()) return;
            string source = "", ignored;
            SvMappingGroupKind kind = SvMappingGroupKind.Source;
            if (key == "missing") kind = SvMappingGroupKind.Missing;
            else if (key == "composite") kind = SvMappingGroupKind.Composite;
            else if (key != "detached" && !TryMappingSource(key, out source, out ignored)) return;
            bool composite = kind == SvMappingGroupKind.Composite;
            Doc project = _mappingProject;
            BeatmapDoc beatmap = _mappingBeatmap;
            _mappingManager.BeginNewGroupName(key, composite ? L.T("新建复合映射组名称", "New composite mapping group name") : L.T("新建映射子组名称", "New mapping subgroup name"), delegate(string name)
            {
                if (!ReferenceEquals(project, _mappingProject) || !ReferenceEquals(beatmap, _mappingBeatmap)) return false;
                var session = OpenMappingEdit();
                if (session == null) return false;
                string id, error;
                bool changed = session.AddMappingGroup(source, name, kind, out id, out error);
                FinishMappingEdit(session, changed, error);
                if (!session.IsCommitted) return false;
                if (source.Length > 0) SetMappingSource(source, id);
                _mappingManager.RevealRow(MappingGroupPrefix + id);
                return true;
            });
        }

        static void CollectMappingRowIds(MappingManagerRow row, List<string> ids)
        {
            if (row.Key.StartsWith(MappingBarPrefix, StringComparison.Ordinal))
                ids.Add(row.Key.Substring(MappingBarPrefix.Length));
            foreach (MappingManagerRow child in row.Children) CollectMappingRowIds(child, ids);
        }

        void ExecuteMappingRowAction(string key, MappingRowAction action)
        {
            MappingManagerRow row;
            if (!_mappingRows.TryGetValue(key, out row)) return;
            if (action == MappingRowAction.NewSubgroup)
            {
                if (row.Kind == MappingRowKind.PatternGroup || row.Kind == MappingRowKind.SpecialGroup ||
                    row.Kind == MappingRowKind.CompositeSection) CreateMappingSubgroup(key);
                return;
            }
            if (row.Kind == MappingRowKind.PatternGroup
                && (action == MappingRowAction.Rename || action == MappingRowAction.DuplicatePattern))
            {
                int index = MappingPatternIndex(key);
                if (index < 0) return;
                if (action == MappingRowAction.Rename)
                {
                    Doc project = _mappingProject;
                    Sheet sheet = project.Sheets[index];
                    _mappingManager.BeginNameEdit(key, sheet.Name, L.T("图案名称", "Pattern name"), delegate(string name)
                    { return RenameSheetTo(project, sheet, name); });
                }
                else DuplicateSheet(index);
                return;
            }
            if (action == MappingRowAction.SelectAll || action == MappingRowAction.ToggleEye)
            {
                var ids = new List<string>();
                CollectMappingRowIds(row, ids);
                if (action == MappingRowAction.SelectAll)
                {
                    if (ids.Count == 0 || _patternPainter == null) return;
                    var selected = new HashSet<string>(SelectedMappingIds, StringComparer.Ordinal);
                    if (selected.IsSupersetOf(ids)) selected.ExceptWith(ids);
                    else selected.UnionWith(ids);
                    _patternPainter.ReleaseDraftAndCapture();
                    _patternPainter.SetSelectedMappings(selected, false);
                }
                else ToggleMappingRows(row, ids);
                return;
            }
            if ((row.Kind == MappingRowKind.Batch || row.Kind == MappingRowKind.Composite) && action == MappingRowAction.Edit)
            {
                if (MappingManagerContextCurrent()) RequestBatchMappingEdit(key.Substring(MappingBarPrefix.Length));
                return;
            }
            if (row.Kind == MappingRowKind.Mapping && action == MappingRowAction.Reverse)
            {
                SvBarData bar;
                if (MappingManagerContextCurrent()
                    && _mappingBarsById.TryGetValue(key.Substring(MappingBarPrefix.Length), out bar)
                    && TryReverseDetachedBar(_mappingProject, _mappingBeatmap, bar))
                    _mappingManager.RevealRow(key);
                return;
            }
            var session = OpenMappingEdit();
            if (session == null) return;
            if (row.Kind == MappingRowKind.Mapping)
            {
                string id = key.Substring(MappingBarPrefix.Length);
                string error;
                if (action == MappingRowAction.Alias)
                {
                    Doc project = _mappingProject;
                    BeatmapDoc beatmap = _mappingBeatmap;
                    _mappingManager.BeginNameEdit(key, _mappingBarsById[id].RemarkName, L.T("备注名（留空显示时间）", "Display name (leave blank to show times)"), delegate(string name)
                    {
                        if (!ReferenceEquals(project, _mappingProject) || !ReferenceEquals(beatmap, _mappingBeatmap)) return false;
                        var edit = OpenMappingEdit();
                        if (edit == null) return false;
                        string why;
                        bool changed = edit.SetBarRemarkName(id, name, out why);
                        FinishMappingEdit(edit, changed, why);
                        return changed && (edit.IsCommitted || !edit.HasChanges);
                    });
                }
                else if (action == MappingRowAction.Delete)
                    FinishMappingEdit(session, session.DeleteBars(new[] { id }, out error), error);
                return;
            }
            if (row.Kind == MappingRowKind.Subgroup || row.Kind == MappingRowKind.CompositeGroup) EditMappingSubgroup(session, row, action);
            else if (row.Kind == MappingRowKind.Batch || row.Kind == MappingRowKind.Composite) EditBatchRow(session, row, action);
        }

        void EditBatchRow(SvBarEditSession session, MappingManagerRow row, MappingRowAction action)
        {
            bool delete = action == MappingRowAction.Delete;
            if (!delete && action != MappingRowAction.Degenerate) return;
            bool compound = row.Kind == MappingRowKind.Composite;
            string kind = compound ? L.T("复合条", "Composite Mapping") : L.T("批量条", "Batch Mapping");
            string title = string.Format(delete ? L.T("删除{0}", "Delete {0}") : L.T("退化{0}", "Convert {0}"), kind);
            string description = delete ? string.Format(L.T("删除该{0}及其中的全部长条？", "Delete this {0} and all its members?"), kind)
                : compound ? L.T("将该复合条转为「已脱离」下的普通子组？", "Convert this composite mapping into a subgroup under Detached?")
                : L.T("将该批量条转为所属图案下的普通子组？", "Convert this batch mapping into a subgroup under its source pattern?");
            if (MessageBox.Show(this, string.Format(L.T("「{0}」\r\n{1}", "“{0}”\r\n{1}"), row.Text, description), title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return;
            string id = row.Key.Substring(MappingBarPrefix.Length);
            string group, error;
            bool changed = delete ? session.DeleteMappingItems(new[] { id }, out error)
                : session.DegenerateBatch(id, out group, out error);
            FinishMappingEdit(session, changed, error);
        }

        void EditMappingSubgroup(SvBarEditSession session, MappingManagerRow row, MappingRowAction action)
        {
            string id = row.Key.Substring(MappingGroupPrefix.Length);
            string error;
            if (action == MappingRowAction.Rename)
            {
                Doc project = _mappingProject;
                BeatmapDoc beatmap = _mappingBeatmap;
                _mappingManager.BeginNameEdit(row.Key, row.Text, L.T("映射子组名称", "Mapping subgroup name"), delegate(string name)
                {
                    if (!ReferenceEquals(project, _mappingProject) || !ReferenceEquals(beatmap, _mappingBeatmap)) return false;
                    var edit = OpenMappingEdit();
                    if (edit == null) return false;
                    string why;
                    bool renamed = edit.RenameMappingGroup(id, name, out why);
                    FinishMappingEdit(edit, renamed, why);
                    return renamed && (edit.IsCommitted || !edit.HasChanges);
                });
                return;
            }
            bool delete = action == MappingRowAction.Delete;
            if (!delete && action != MappingRowAction.Degenerate) return;
            string title = delete ? L.T("删除映射子组", "Delete Mapping Subgroup") : L.T("退化映射子组", "Ungroup Mappings");
            string description = delete ? L.T("删除该子组及其全部长条？", "Delete this subgroup and all its mappings?") : L.T("移除该子组，将其中长条归入上一级？", "Remove this subgroup and move its mappings to the parent group?");
            if (!ConfirmMappingChange(title, string.Format(L.T("「{0}」\r\n{1}", "“{0}”\r\n{1}"), row.Text, description))) return;
            bool changed = delete ? session.DeleteMappingGroup(id, out error) : session.DegenerateMappingGroup(id, out error);
            FinishMappingEdit(session, changed, error);
        }

        void ToggleMappingRows(MappingManagerRow row, List<string> ids)
        {
            if (ids.Count == 0) return;
            var session = OpenMappingEdit();
            if (session == null) return;
            bool enable = row.Eye != MappingEyeState.Open;
            if (row.Eye == MappingEyeState.Mixed)
            {
                DialogResult choice = ShowMixedMappingEyeDialog();
                if (choice == DialogResult.Cancel) return;
                enable = choice == DialogResult.Yes;
            }
            string error;
            FinishMappingEdit(session, session.SetMappingItemsParticipating(ids, enable, out error), error);
        }

        DialogResult ShowMixedMappingEyeDialog()
        {
            return ParticipationDialog.Show(this,L.T("组内长条参与状态", "Mapping Inclusion"),L.T("组内长条的参与状态不同。", "Some mappings in this group are included and others are excluded."),L.T("全部纳入", "Include All"),L.T("全部排除", "Exclude All"));
        }

        internal Func<string, string, bool> ConfirmMappingChangeForTest { get; set; }

        bool ConfirmMappingChange(string title, string message)
        {
            var confirm = ConfirmMappingChangeForTest;
            return confirm != null ? confirm(title, message) : MessageBox.Show(this, message, title,
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        void DropMappingRow(string sourceKey, string targetKey)
        {
            DropMappingRows(new[] { sourceKey }, targetKey);
        }

        void DropMappingRows(IList<string> keys, string targetKey)
        {
            var session = OpenMappingEdit();
            MappingManagerRow first, target;
            if (session == null || keys.Count == 0 || !_mappingRows.TryGetValue(targetKey, out target)
                || !_mappingRows.TryGetValue(keys[0], out first) || target.DropKind == MappingDropKind.None) return;
            string source = "", error;
            string group = targetKey.StartsWith(MappingGroupPrefix, StringComparison.Ordinal)
                ? targetKey.Substring(MappingGroupPrefix.Length) : "";
            if (target.DropKind == MappingDropKind.Pattern && !TryMappingSource(targetKey, out source, out group)) return;
            if (first.Kind == MappingRowKind.Subgroup && keys.Count == 1 && target.Kind == MappingRowKind.PatternGroup)
            {
                FinishMappingEdit(session, session.MoveMappingGroupToSource(first.Key.Substring(MappingGroupPrefix.Length), source, out error), error);
                return;
            }
            foreach (string key in keys)
            {
                MappingManagerRow row;
                if (!_mappingRows.TryGetValue(key, out row) || row.Kind != first.Kind) return;
                if (MoveMappingRow(session, row, target.DropKind, source, group, out error)) continue;
                SetPatternEditStatus(error, true);
                return;
            }
            bool converts = target.DropKind == MappingDropKind.Detached &&
                (first.Kind == MappingRowKind.Batch || first.Kind == MappingRowKind.Composite);
            if (converts && !ConfirmMappingChange(L.T("退化为脱离映射", "Convert to Detached Mappings"),
                string.Format(L.T("将所拖动的 {0} 个生成条分别转为「已脱离」下的子组，并保留成员的当前结果？",
                    "Convert the dragged items ({0}) into separate subgroups under Detached and keep their current SV?"), keys.Count))) return;
            FinishMappingEdit(session, true, "");
            if (session.IsCommitted)
                _mappingManager.RevealRow(converts ? MappingGroupPrefix + first.Key.Substring(MappingBarPrefix.Length) : first.Key);
        }

        bool MoveMappingRow(SvBarEditSession session, MappingManagerRow row, MappingDropKind destination,
            string source, string group, out string error)
        {
            error = L.T("映射已失效", "The mapping is no longer available.");
            if (!row.Key.StartsWith(MappingBarPrefix, StringComparison.Ordinal)) return false;
            string itemId = row.Key.Substring(MappingBarPrefix.Length);
            SvBatchMappingData batch;
            if (_mappingBatchesById.TryGetValue(itemId, out batch))
            {
                string convertedGroup;
                if (destination == MappingDropKind.Detached)
                    return session.DegenerateBatch(itemId, true, out convertedGroup, out error);
                if ((destination == MappingDropKind.Composite && batch.IsCompound) ||
                    (destination == MappingDropKind.Missing && !batch.IsCompound && _mappingProject.FindSheetById(batch.SourceSheetId) == null))
                    return session.SetBatchMappingGroup(itemId, group, out error);
                return destination == MappingDropKind.Pattern &&
                    session.MoveBatchToSourceAndGroup(itemId, source, group, out error);
            }
            SvBarData bar;
            if (!_mappingBarsById.TryGetValue(itemId, out bar)) return false;
            if (destination == MappingDropKind.Detached || destination == MappingDropKind.DetachedSubgroup)
                return (bar.Detached || session.DetachPreservingCurrentResult(itemId, out error)) &&
                    session.SetBarMappingGroup(itemId, group, out error);
            if (destination == MappingDropKind.Missing && !bar.Detached && _mappingProject.FindSheetById(bar.SourceSheetId) == null)
                return session.SetBarMappingGroup(itemId, group, out error);
            if (destination != MappingDropKind.Pattern) return false;
            if (bar.Detached)
            {
                error = L.T("此条已脱离，可用「逆向并关联新图案」恢复联动", "Use Generate and Link a New Pattern to relink this detached mapping.");
                return false;
            }
            if (bar.SourceSheetId != source && !session.ChangeSource(bar.Id, source, out error))
                return false;
            return session.SetBarMappingGroup(bar.Id, group, out error);
        }
    }
}
