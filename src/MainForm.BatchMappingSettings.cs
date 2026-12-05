using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        BatchMappingSettingsForm _generatedSettings;
        string _generatedSettingsId = "";
        string _generatedSettingsLayer = "";
        bool _generatedSettingsEye;
        bool _applyingMappingEditor;

        internal bool HasGeneratedSettings { get { return _generatedSettings != null; } }
        internal string GeneratedSettingsId { get { return _generatedSettingsId; } }
        internal int PickedGeneratedMember { get { return HasGeneratedSettings ? _generatedSettings.PickedGradientMember : -1; } }
        internal bool PickingGeneratedMember { get { return HasGeneratedSettings && _generatedSettings.PickingGradientMember; } }

        internal void PickGeneratedMember(int index) { _generatedSettings.PickGradientMember(index); }
        internal bool CancelGeneratedPick() { return HasGeneratedSettings && _generatedSettings.CancelGradientPick(); }

        internal void SetGeneratedSettingsRange(string layerId, double start, double end)
        {
            if (!HasGeneratedSettings) return;
            _generatedSettingsLayer = layerId;
            _generatedSettings.SetPreviewRange(start, end);
        }

        void ShowBatchMappingCreate(BatchMappingCreateRequest request)
        {
            if (HasMappingEditor || !IsBatchMappingCreateRequestCurrent(request)) return;
            ShowGeneratedSettings(request.Project, request.Beatmap, request.Chart, request.ChartGeneration,
                request.LayerId, request.SourceSheetId, request.GroupId, request.StartMs, request.EndMs,
                NextGeneratedMappingName(request.Beatmap, request.IsCompound), request.IsCompound, null);
        }

        void ShowBatchMappingEdit(BatchMappingEditRequest request)
        {
            if (HasMappingEditor) return;
            ShowGeneratedSettings(request.Project, request.Beatmap, request.Chart, request.ChartGeneration,
                request.LayerId, request.SourceSheetId, "", request.StartMs, request.EndMs,
                request.Name, request.Gradient != null, request);
        }

        void ShowGeneratedSettings(Doc project, BeatmapDoc target, OsuChart chart, long chartGeneration,
            string layerId, string sourceId, string groupId, double start, double end, string name,
            bool compound, BatchMappingEditRequest edit)
        {
            var form = new BatchMappingSettingsForm(chart, project, compound, sourceId, name, start, end,
                edit == null ? null : edit.Settings, edit != null,
                edit == null ? null : edit.Gradient, target.Bookmarks);
            ulong revision = edit == null ? SvBarEditSession.ComputeRevision(target) : edit.Revision;
            string savedId = "";
            _generatedSettings = form;
            _generatedSettingsId = edit == null ? Guid.NewGuid().ToString("N") : edit.BatchId;
            _generatedSettingsLayer = layerId;
            _generatedSettingsEye = edit == null || edit.Participates;

            Action restoreControls = LockMappingEditorControls();
            BeatmapPreview preview = _beatmapPreview;
            Action refreshBookmarks = delegate { form.SetCandidateBookmarks(target.Bookmarks); };
            preview.BookmarksChanged += refreshBookmarks;

            form.PreviewUpdated += RefreshPatternBarsOnly;
            form.LocateRequested += _beatmapPreview.SeekMappingTime;
            form.CommitRequested = delegate(SvBatchGenerationResult result, string displayName)
            {
                if (_view != EditorView.Beatmap || !ReferenceEquals(project, Current)
                    || !ReferenceEquals(target, CurrentBeatmapDoc()) || !ReferenceEquals(chart, _beatmapPreview.Chart)
                    || chartGeneration != _beatmapPreview.PatternChartGeneration
                    || revision != SvBarEditSession.ComputeRevision(target))
                    return L.T("映射编辑目标已变化，请重新打开设置", "The mapping has changed. Reopen its settings.");

                string error;
                var session = new SvBarEditSession(project, target.Id, CreateSvTrackEditProvider());
                if (compound)
                {
                    if (!session.SaveCompound(edit == null ? "" : edit.BatchId, _generatedSettingsLayer,
                        displayName, result, form.CurrentGradient, out savedId, out error)) return error;
                }
                else if (edit == null)
                {
                    string selectedSource = form.SelectedSourceId;
                    string selectedGroup = selectedSource == sourceId ? groupId : "";
                    if (!session.AddBatch(_generatedSettingsLayer, selectedSource, selectedGroup, displayName,
                        result, out savedId, out error)) return error;
                }
                else
                {
                    savedId = edit.BatchId;
                    string selectedSource = form.SelectedSourceId;
                    if (selectedSource != sourceId && !session.MoveBatchToSourceAndGroup(savedId, selectedSource, "", out error))
                        return error;
                    bool applied = _generatedSettingsLayer == layerId
                        ? session.RegenerateBatch(savedId, result, out error)
                        : session.RepositionBatch(savedId, _generatedSettingsLayer, result, out error);
                    if (!applied) return error;
                }
                _applyingMappingEditor = true;
                try { return !session.HasChanges || session.TryCommit(out error) ? null : error; }
                finally { _applyingMappingEditor = false; }
            };
            form.FormClosed += delegate
            {
                preview.BookmarksChanged -= refreshBookmarks;
                _generatedSettings = null;
                _generatedSettingsId = "";
                if (_patternPainter != null) _patternPainter.ReleaseDraftAndCapture();
                restoreControls();
                if (Disposing || IsDisposed) return;
                RefreshPatternBarsOnly();
                if (form.Result == null) return;
                SetSelectedMappings(new[] { savedId });
                string kind = compound ? L.T("复合映射", "Composite Mapping") : L.T("批量映射", "Batch Mapping");
                int count = form.Result.Intervals.Count;
                SetPatternEditStatus(string.Format(L.T("{0} · {1} 条", count == 1 ? "{0} · {1} mapping" : "{0} · {1} mappings"), kind, count), false);
            };
            form.Show(this);
            form.RefreshPreviewNow();
        }

        bool TryGetGeneratedSettingsRange(out double start, out double end)
        {
            start = end = 0;
            return HasGeneratedSettings && _generatedSettings.TryReadRange(out start, out end);
        }

        BeatmapDoc AppendGeneratedSettingsPreview(Doc project, BeatmapDoc target, List<PreviewBarSnapshot> bars,
            double start, double end)
        {
            SvLayerData layer = target.SvLayers.Find(item => item != null && item.Id == _generatedSettingsLayer);
            if (layer == null) return target;
            BatchMappingSettingsForm form = _generatedSettings;
            string sourceId = form.CurrentGradient == null ? form.SelectedSourceId : form.CurrentGradient.FirstSourceSheetId;
            var outer = new PreviewBarSnapshot
            {
                Id = _generatedSettingsId, TrackId = layer.Id, LayerId = layer.Id,
                SourceSheetId = sourceId, SourceName = form.DisplayName,
                StartMs = start, EndMs = end, Kind = PreviewMappingBarKind.BatchOuter, IsCompound = form.IsCompound
            };
            SourcePatternOption source = form.IsCompound || sourceId.Length == 0 ? null : SourcePatternCatalog.Find(project, target, sourceId);
            ApplyPreviewMappingState(outer, layer.Visible, _generatedSettingsEye, false, source);
            if (form.IsCompound) { outer.State = PreviewBarSourceState.Linked; outer.StatusText = ""; }
            bars.Add(outer);
            SvBatchGenerationResult result = form.CurrentPreview;
            if (result == null || result.StartMs != start || result.EndMs != end || (!form.IsCompound && sourceId.Length == 0))
                return target;
            IList<SvGradientMember> gradient = form.GradientMembers;
            var members = new List<SvBarData>(result.Intervals.Count);
            for (int index = 0; index < result.Intervals.Count; index++)
            {
                SvBatchInterval interval = result.Intervals[index];
                var member = new SvBarData(outer.Id + ":draft:" + index.ToString(CultureInfo.InvariantCulture),
                    layer.Id, sourceId, interval.StartMs, interval.EndMs) { RuleOverride = SvRuleKind.KeepBase };
                members.Add(member);
                PreviewBarSnapshot inner = BuildPreviewBar(project, target, layer,
                    gradient == null ? member : SvGradientGenerator.Materialize(member, gradient[index]), source);
                inner.Kind = PreviewMappingBarKind.BatchMember;
                inner.BatchOwnerId = outer.Id;
                inner.IsCompound = outer.IsCompound;
                inner.MemberIndex = index;
                if (outer.IsCompound)
                {
                    inner.State = gradient == null ? PreviewBarSourceState.Empty : PreviewBarSourceState.Detached;
                    inner.StatusText = "";
                    inner.GradientFallback = gradient != null && gradient[index].UsedFallback;
                }
                bars.Add(inner);
            }
            if (members.Count == 0 || (form.IsCompound && gradient == null)
                || MainFormPatternPainter.BatchRangeOccupied(layer, start, end, outer.Id)) return target;

            // Only the on-screen composition sees the draft. Export and undo retain the committed document.
            var preview = new BeatmapDoc(target.Name)
            {
                Id = target.Id, BaseBpm = target.BaseBpm, SvBaseVisible = target.SvBaseVisible,
                SvFilters = target.SvFilters
            };
            foreach (SvLayerData original in target.SvLayers)
            {
                bool destination = ReferenceEquals(original, layer);
                if (!destination && !original.Batches.Exists(item => item != null && item.Id == outer.Id))
                { preview.SvLayers.Add(original); continue; }
                SvLayerData copy = original.Clone();
                copy.Batches.RemoveAll(item => item != null && item.Id == outer.Id);
                if (destination)
                    copy.Batches.Add(new SvBatchMappingData(outer.Id, outer.SourceName, sourceId, "", start, end,
                        _generatedSettingsEye, members, result.Settings, form.CurrentGradient));
                preview.SvLayers.Add(copy);
            }
            return preview;
        }

        static string NextGeneratedMappingName(BeatmapDoc beatmap, bool compound)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (SvLayerData layer in beatmap.SvLayers)
            {
                if (layer == null) continue;
                foreach (SvBatchMappingData batch in layer.Batches)
                    if (batch != null) names.Add(batch.Name);
            }
            for (int index = 1; ; index++)
            {
                string prefix = compound ? L.T("复合映射 ", "Composite Mapping ") : L.T("批量映射 ", "Batch Mapping ");
                string name = prefix + index.ToString(CultureInfo.InvariantCulture);
                if (!names.Contains(name)) return name;
            }
        }
    }
}
