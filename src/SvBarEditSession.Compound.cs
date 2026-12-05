using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        internal bool SaveCompound(string id, string layerId, string name, SvBatchGenerationResult result,
            SvGradientSettings gradient, out string compoundId, out string error)
        {
            compoundId = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error) || !ValidateGenerationResult(result, out error)) return false;
            if (gradient == null || !gradient.ValidFor(result.Intervals.Count))
            { error = L.T("请指定至少两条不同的有效关键 SV", "Specify at least two distinct, valid key SVs."); return false; }
            IList<SvGradientMember> generated;
            if (!SvGradientGenerator.TryGenerate(_project, result.Intervals.Count, gradient.Keys, gradient.Power,
                gradient.Before, gradient.After, out generated, out error)) return false;

            SvLayerData destination = FindLayerUnique(layerId, out error);
            if (destination == null) return false;
            SvLayerData source = null;
            SvBatchMappingData previous = null;
            if (!string.IsNullOrEmpty(id))
            {
                previous = FindBatchUnique(id, out source, out error);
                if (previous == null) return false;
                if (!previous.IsCompound) { error = L.T("目标不是复合映射条", "Select a composite mapping."); return false; }
            }
            string nextId = previous == null ? Guid.NewGuid().ToString("N") : previous.Id;
            SvBatchMappingData candidate;
            if (!TryBuildBatch(destination, previous, nextId, (name ?? "").Trim(), gradient.FirstSourceSheetId,
                previous == null ? "" : previous.MappingGroupId,
                result, out candidate, out error, gradient))
                return false;
            compoundId = nextId;
            if (source == destination && SameBatchIntervals(previous, candidate)
                && SvBatchSettings.Same(previous.Settings, candidate.Settings)
                && SvGradientSettings.Same(previous.Gradient, candidate.Gradient) && previous.Name == candidate.Name)
                return true;
            if (source != null) source.Batches.Remove(previous);
            destination.Batches.Add(candidate);
            _changed = true;
            return true;
        }
    }
}
