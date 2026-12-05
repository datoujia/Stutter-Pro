using System;

namespace StutterPro
{
    internal sealed class BatchMappingEditRequest
    {
        internal readonly Doc Project;
        internal readonly BeatmapDoc Beatmap;
        internal readonly OsuChart Chart;
        internal readonly long ChartGeneration;
        internal readonly string BatchId;
        internal readonly string Name;
        internal readonly string SourceSheetId;
        internal readonly double StartMs;
        internal readonly double EndMs;
        internal readonly SvBatchSettings Settings;
        internal readonly SvGradientSettings Gradient;
        internal readonly string LayerId;
        internal readonly bool Participates;
        internal readonly ulong Revision;

        internal BatchMappingEditRequest(Doc project, BeatmapDoc beatmap, OsuChart chart, long chartGeneration,
            string layerId, SvBatchMappingData batch)
        {
            Project = project;
            Beatmap = beatmap;
            Chart = chart;
            ChartGeneration = chartGeneration;
            BatchId = batch.Id;
            Name = batch.Name;
            SourceSheetId = batch.SourceSheetId;
            StartMs = batch.StartMs;
            EndMs = batch.EndMs;
            Settings = batch.Settings.Clone();
            Gradient = batch.Gradient;
            LayerId = layerId;
            Participates = batch.Participates;
            Revision = SvBarEditSession.ComputeRevision(beatmap);
        }
    }

    partial class MainForm
    {
        internal event Action<BatchMappingEditRequest> BatchMappingEditRequested;
        internal bool CanRequestBatchMappingEdit { get { return BatchMappingEditRequested != null; } }

        internal void RequestBatchMappingEdit(string batchId)
        {
            Action<BatchMappingEditRequest> edit = BatchMappingEditRequested;
            if (edit == null || HasMappingEditor || string.IsNullOrEmpty(batchId) || _view != EditorView.Beatmap
                || _beatmapPreview == null || _beatmapPreview.IsDisposed || _beatmapPreview.Chart == null) return;
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null || target.SvUnsupported) return;

            foreach (SvLayerData layer in target.SvLayers)
            {
                if (layer == null) continue;
                SvBatchMappingData batch = layer.Batches.Find(item => item != null && item.Id == batchId);
                if (batch == null) continue;
                edit(new BatchMappingEditRequest(project, target, _beatmapPreview.Chart,
                    _beatmapPreview.PatternChartGeneration, layer.Id, batch));
                return;
            }
        }

    }
}
