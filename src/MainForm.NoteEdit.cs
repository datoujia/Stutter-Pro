using System;

namespace StutterPro
{
    partial class MainForm
    {
        void BindNoteEditor(BeatmapPreview preview)
        {
            if (preview == null) return;
            preview.CommitNotes = TryCommitBeatmapNotes;
            preview.CanEditNotes = delegate
            {
                BeatmapDoc target = CurrentBeatmapDoc();
                return !HasMappingEditor && _view == EditorView.Beatmap && target != null && !target.SvUnsupported;
            };
            preview.NoteSelectionStarted = delegate
            {
                if (_patternPainter != null) _patternPainter.ClearSelectionForNoteEdit();
            };
            preview.NoteEditStatus = SetPatternEditStatus;
            preview.SetNoteTool(MappingTool);
        }

        internal bool TryCommitBeatmapNotes(OsuChart expected, string editedText, out string error)
        {
            return TryCommitChartEdit(expected, editedText, false, out error);
        }

        internal bool TryCommitChartEdit(OsuChart expected, string editedText, bool timing, out string error)
        {
            return CommitChartParts(expected, editedText, timing ? BeatmapEditParts.Timing : BeatmapEditParts.Notes,
                null, timing ? L.T("已编辑红线", "Red lines edited") : L.T("已编辑 Note", "Notes edited"), out error);
        }

        bool CommitChartParts(OsuChart expected, string editedText, BeatmapEditParts parts, BeatmapDoc mapping,
            string status, out string error)
        {
            error = "";
            if (HasMappingEditor) { error = L.T("请先完成当前映射设置", "Finish editing the current mapping first."); return false; }
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (_view != EditorView.Beatmap || project == null || target == null || target.SvUnsupported || expected == null
                || expected.Mode != 3 || _beatmapPreview == null || !ReferenceEquals(_beatmapPreview.Chart, expected)
                || project.FindBeatmapById(target.Id) != target || CountBeatmapDocs(project, target.Id) != 1)
            { error = L.T("谱面编辑目标已变化", "The beatmap being edited has changed."); return false; }
            if (!string.IsNullOrEmpty(target.ChartText) && target.ChartText != expected.SourceText)
            { error = L.T("当前谱面快照与预览不同步", "The beatmap snapshot and preview are out of sync."); return false; }
            bool chartChanged = !string.Equals(expected.SourceText, editedText, StringComparison.Ordinal);
            if (!chartChanged && mapping == null) return true;
            if (string.IsNullOrEmpty(editedText)) { error = L.T("编辑后的谱面文本为空", "The edited beatmap is empty."); return false; }

            OsuChart edited;
            try { edited = chartChanged ? OsuChart.Parse(editedText, expected.Path) : expected; }
            catch (Exception ex) { error = L.T("谱面解析失败：", "Could not parse the beatmap: ") + ex.Message; return false; }
            if (edited.Mode != expected.Mode || edited.Keys != expected.Keys)
            { error = L.T("编辑后的谱面模式或轨道数有变化", "The edited beatmap has a different mode or number of columns."); return false; }

            string oldText = target.ChartText;
            bool oldDirty = project.Dirty;
            var previousLayers = target.SvLayers;
            var previousFilters = target.SvFilters;
            _beatmapEditUndo.Limit = _undoLimit;
            _beatmapEditUndo.PushPending(project, target, parts, expected.SourceText);
            try
            {
                if (mapping != null)
                {
                    target.SvLayers = mapping.SvLayers;
                    target.SvFilters = mapping.SvFilters;
                }
                target.ChartText = editedText;
                if (!ApplyChartParts(edited, parts)) throw new InvalidOperationException(L.T("预览无法应用编辑", "The preview could not apply the edit."));
                MarkDirty();
            }
            catch (Exception ex)
            {
                target.ChartText = oldText;
                target.SvLayers = previousLayers;
                target.SvFilters = previousFilters;
                if (mapping != null || !ReferenceEquals(_beatmapPreview.Chart, expected)) ApplyChartParts(expected, parts);
                RestoreBeatmapEditDirtyUi(project, oldDirty);
                BeatmapEditSnapshot pending;
                _beatmapEditUndo.TryPop(project, target.Id, out pending);
                error = L.T("提交谱面编辑失败：", "Could not save the beatmap edit: ") + ex.Message;
                return false;
            }
            _beatmapEditUndo.CompletePush(project, target.Id);
            BeatmapStatusWithPrefix(status);
            return true;
        }

        bool ApplyChartParts(OsuChart chart, BeatmapEditParts parts)
        {
            bool notes = (parts & BeatmapEditParts.Notes) != 0;
            bool timing = (parts & BeatmapEditParts.Timing) != 0;
            if (timing && !notes) return ApplyRefreshedBeatmap(chart, false);
            if (notes && !ApplyNoteChart(chart, timing)) return false;
            if (timing || (parts & BeatmapEditParts.Mapping) != 0) RefreshSvTrackHost();
            return true;
        }

        bool ApplyNoteChart(OsuChart chart, bool timingChanged = false)
        {
            BeatmapDoc target = CurrentBeatmapDoc();
            if (_beatmapPreview == null || !_beatmapPreview.ApplyEditedNoteChart(chart, EffectiveBaseBpm(target, chart), timingChanged))
                return false;
            if (target != null && target.SvFilters.Count > 0)
                _beatmapPreview.SetSvFinalCompositeForHost(Current, target);
            SyncTempoPanel();
            return true;
        }
    }
}
