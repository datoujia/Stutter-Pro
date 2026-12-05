using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        internal struct BarPlacement
        {
            public readonly string Id, LayerId;
            public readonly double Start, End;

            public BarPlacement(string id, string layerId, double start, double end)
            {
                Id = id;
                LayerId = layerId;
                Start = start;
                End = end;
            }
        }

        internal bool MoveBarsTogether(IList<BarPlacement> placements, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var originals = new HashSet<SvBarData>();
            var layers = new Dictionary<SvLayerData, SvLayerData>();
            foreach (BarPlacement placement in placements)
            {
                SvLayerData source;
                SvBarData bar = FindBarUnique(placement.Id, out source, out error);
                if (bar == null) return false;
                SvLayerData destination = FindLayerUnique(placement.LayerId, out error);
                if (destination == null) return false;
                if (!source.Visible || !destination.Visible ||
                    !string.IsNullOrEmpty(source.TrackGroupId) || !string.IsNullOrEmpty(destination.TrackGroupId))
                {
                    error = L.T("只能在可见且未收组的图层之间移动映射", "Move mappings between visible layers in expanded groups.");
                    return false;
                }
                if (!(placement.Start >= 0 && placement.End > placement.Start) || double.IsInfinity(placement.End))
                {
                    error = L.T("移动后存在无效的时间区间", "This move would create an invalid time range.");
                    return false;
                }
                if (!ids.Add(bar.Id))
                {
                    error = L.T("存在重复的映射", "The selection contains duplicate mappings.");
                    return false;
                }
                if (source == destination && bar.StartMs == placement.Start && bar.EndMs == placement.End) continue;
                originals.Add(bar);
                SvBarData moved = MaterializeForEdit(bar, source);
                moved.LayerId = destination.Id;
                moved.StartMs = placement.Start;
                moved.EndMs = placement.End;
                MoveCandidateLayer(layers, source);
                MoveCandidateLayer(layers, destination).Bars.Add(moved);
            }

            if (layers.Count == 0)
            {
                error = L.T("映射的位置没有改变", "The mapping positions are unchanged.");
                return false;
            }
            foreach (var pair in layers)
            {
                foreach (SvBarData bar in pair.Key.Bars)
                    if (!originals.Contains(bar)) pair.Value.Bars.Add(bar);
                var validation = new SvModelValidation();
                SvBatchMappingData.ValidateLayerOccupancy(pair.Value, validation);
                if (validation.IsValid) continue;
                error = L.T("移动后同一图层存在重叠区间。\n", "This move would create overlapping intervals on the same layer.\n") + validation.ToString();
                return false;
            }
            foreach (var pair in layers)
            {
                pair.Key.Bars.Clear();
                pair.Key.Bars.AddRange(pair.Value.Bars);
            }
            _changed = true;
            return true;
        }

        static SvLayerData MoveCandidateLayer(Dictionary<SvLayerData, SvLayerData> layers, SvLayerData original)
        {
            SvLayerData candidate;
            if (!layers.TryGetValue(original, out candidate))
            {
                candidate = new SvLayerData(original.Id, original.Name, original.Order, original.Visible, original.DefaultRule);
                candidate.Batches.AddRange(original.Batches);
                layers.Add(original, candidate);
            }
            return candidate;
        }
    }
}
