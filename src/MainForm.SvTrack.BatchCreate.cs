using System;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed class BatchMappingCreateRequest
    {
        internal readonly Doc Project;
        internal readonly BeatmapDoc Beatmap;
        internal readonly OsuChart Chart;
        internal readonly long ChartGeneration;
        internal readonly int ContextVersion;
        internal readonly string LayerId;
        internal readonly string SourceSheetId;
        internal readonly string GroupId;
        internal readonly double StartMs;
        internal readonly double EndMs;
        internal readonly bool IsCompound;

        internal BatchMappingCreateRequest(Doc project, BeatmapDoc beatmap, OsuChart chart,
            long chartGeneration, int contextVersion, string layerId, string sourceSheetId, string groupId,
            double startMs, double endMs, bool isCompound = false)
        {
            Project = project;
            Beatmap = beatmap;
            Chart = chart;
            ChartGeneration = chartGeneration;
            ContextVersion = contextVersion;
            LayerId = layerId;
            SourceSheetId = sourceSheetId;
            GroupId = groupId;
            StartMs = startMs;
            EndMs = endMs;
            IsCompound = isCompound;
        }
    }

    partial class MainForm
    {
        internal event Action<BatchMappingCreateRequest> BatchMappingCreateRequested;

        internal bool IsBatchMappingCreateRequestCurrent(BatchMappingCreateRequest request)
        {
            string error;
            return _patternPainter != null && _patternPainter.ValidateBatchMappingCreateRequest(request, out error);
        }

        internal void RequestBatchMappingCreate(BatchMappingCreateRequest request)
        {
            Action<BatchMappingCreateRequest> handler = BatchMappingCreateRequested;
            if (handler == null || _patternPainter == null || HasMappingEditor) return;
            string error;
            if (_patternPainter.ValidateBatchMappingCreateRequest(request, out error)) handler(request);
            else SetPatternEditStatus(error, true);
        }
    }

    internal sealed partial class MainFormPatternPainter
    {
        bool _creatingBatch;
        bool _creatingCompound;
        OsuChart _draftBatchChart;
        long _draftBatchChartGeneration;
        int _draftBatchContextVersion;

        bool BindBatchDraft(string layerId, string sourceId, string groupId, double anchor, bool compound, out string error)
        {
            error = "";
            if (!BindDraftTarget() || !_preview.HasBeatmap || _preview.Chart == null || _dragTarget.SvUnsupported)
            {
                error = L.T("编辑目标已失效", "The edit target is no longer available.");
                return false;
            }
            if (!compound && !ValidateBatchDraftSource(_dragProject, _dragTarget, sourceId, groupId, out error)) return false;
            SvLayerData layer = FindLayerForHeader(_dragTarget, layerId);
            if (layer == null || !layer.Visible)
            {
                error = L.T("图层不可编辑", "This layer cannot be edited.");
                return false;
            }
            if (BatchRangeOccupied(layer, anchor, anchor))
            {
                error = L.T("请从轨道空白处拖出映射条", "Drag from an empty part of the track to create a mapping.");
                return false;
            }
            _draftBatchChart = _preview.Chart;
            _draftBatchChartGeneration = _preview.PatternChartGeneration;
            _draftBatchContextVersion = _layerDragContextVersion;
            return true;
        }

        bool BatchDraftContextCurrent()
        {
            return _owner.MappingTool == (_creatingCompound ? SvMappingTool.Composite : SvMappingTool.Batch)
                && PatternGestureContextCurrent(_dragProject, _dragTarget, _draftBatchChartGeneration, _draftBatchContextVersion)
                && ReferenceEquals(_preview.Chart, _draftBatchChart);
        }

        void CompleteBatchDraft(PreviewPatternPointerEvent pointer)
        {
            if (pointer.Buttons != MouseButtons.Left || !BatchDraftContextCurrent())
            {
                CancelBarDraft();
                return;
            }
            UpdateBarDraft(pointer.Location, true, pointer.Shift);
            BatchMappingCreateRequest request = _dragMoved
                ? new BatchMappingCreateRequest(_dragProject, _dragTarget, _draftBatchChart, _draftBatchChartGeneration,
                    _draftBatchContextVersion, _dragLayerId, _dragSourceId, _dragGroupId, _draftStart, _draftEnd, _creatingCompound)
                : null;
            CancelBarDraft();
            if (request != null) pointer.AfterCaptureReleased = delegate { _owner.RequestBatchMappingCreate(request); };
        }

        internal bool ValidateBatchMappingCreateRequest(BatchMappingCreateRequest request, out string error)
        {
            if (request == null)
            {
                error = L.T("批量映射目标已变化，请重新拖动", "The target for the batch mapping has changed. Drag again.");
                return false;
            }
            return ValidateBatchMappingCreateRequest(request, request.StartMs, request.EndMs, out error);
        }

        internal bool ValidateBatchMappingCreateRequest(BatchMappingCreateRequest request,
            double startMs, double endMs, out string error)
        {
            error = L.T("批量映射目标已变化，请重新拖动", "The target for the batch mapping has changed. Drag again.");
            if (request.Chart == null || _owner.MappingTool != (request.IsCompound ? SvMappingTool.Composite : SvMappingTool.Batch)
                || !PatternGestureContextCurrent(request.Project, request.Beatmap, request.ChartGeneration, request.ContextVersion)
                || !ReferenceEquals(_preview.Chart, request.Chart) || request.Beatmap.SvUnsupported) return false;
            if (!Finite(startMs) || !Finite(endMs) || startMs < 0 || endMs <= startMs)
            {
                error = L.T("批量映射范围必须满足 0 ≤ 开始时间 < 结束时间", "The batch range must satisfy 0 ≤ start time < end time.");
                return false;
            }
            SvLayerData layer = FindLayerForHeader(request.Beatmap, request.LayerId);
            if (layer == null || !layer.Visible)
            {
                error = L.T("图层不可编辑", "This layer cannot be edited.");
                return false;
            }
            if (BatchRangeOccupied(layer, startMs, endMs))
            {
                error = L.T("批量映射范围与同层已有映射重叠", "The batch range overlaps an existing mapping on this layer.");
                return false;
            }
            if (request.IsCompound) { error = ""; return true; }
            return ValidateBatchDraftSource(request.Project, request.Beatmap, request.SourceSheetId, request.GroupId, out error);
        }

        static bool ValidateBatchDraftSource(Doc project, BeatmapDoc target, string sourceId, string groupId, out string error)
        {
            SourcePatternOption option = SourcePatternCatalog.Find(project, target, sourceId);
            if (option == null || (option.State != SourcePatternState.Ok && option.State != SourcePatternState.Empty))
            {
                error = L.T("源图案不可用，请重新选择", "The source pattern is unavailable. Choose another pattern.");
                return false;
            }
            error = "";
            if (string.IsNullOrEmpty(groupId)) return true;
            foreach (SvMappingGroupData group in target.SvMappingGroups)
                if (group != null && group.Id == groupId && group.SourceSheetId == sourceId) return true;
            error = L.T("映射子组已变化，请重新选择", "The mapping subgroup has changed. Select it again.");
            return false;
        }

        internal static bool BatchRangeOccupied(SvLayerData layer, double start, double end, string excludingId = "")
        {
            foreach (SvBarData bar in layer.Bars)
                if (bar != null && BatchSpansConflict(start, end, bar.StartMs, bar.EndMs)) return true;
            foreach (SvBatchMappingData batch in layer.Batches)
                if (batch != null && batch.Id != excludingId && BatchSpansConflict(start, end, batch.StartMs, batch.EndMs)) return true;
            return false;
        }

        static bool BatchSpansConflict(double start, double end, double occupiedStart, double occupiedEnd)
        {
            return start == end ? occupiedStart <= start && start < occupiedEnd
                : start < occupiedEnd && occupiedStart < end;
        }
    }
}
