using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        internal bool MoveLayerTracks(ICollection<string> ids, int targetIndex, out bool changed, out string error)
        {
            changed = false;
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            var tracks = SvLayerTrack.Collect(_layers);
            int start;
            if (!SvLayerTrack.TryFindSelection(tracks, ids, false, out start))
            { error = L.T("只能移动连续相邻的图层", "Select consecutive layers to move them together."); return false; }
            int destination = Math.Max(0, Math.Min(targetIndex, tracks.Count - ids.Count));
            if (start == destination) return true;
            var moving = tracks.GetRange(start, ids.Count);
            tracks.RemoveRange(start, ids.Count);
            tracks.InsertRange(destination, moving);
            var reordered = new List<SvLayerData>(_layers.Count);
            foreach (SvLayerTrack track in tracks)
                reordered.AddRange(_layers.GetRange(track.Start, track.Count));
            _layers.Clear();
            _layers.AddRange(reordered);
            ReindexLayerOrders();
            _changed = changed = true;
            return true;
        }

        internal bool CollapseLayers(ICollection<string> ids, out string groupId, out string error)
        {
            groupId = "";
            int start;
            if (!TryFindOrdinaryLayers(ids, out start, out error)) return false;
            int number = 1;
            string name;
            do { name = L.T("图层组", "Layer Group ") + (number++).ToString(CultureInfo.InvariantCulture); }
            while (_layers.Exists(layer => layer.TrackGroupName == name));
            groupId = "layergroup:" + Guid.NewGuid().ToString("N");
            for (int i = start; i < start + ids.Count; i++)
            {
                _layers[i].TrackGroupId = groupId;
                _layers[i].TrackGroupName = name;
            }
            _changed = true;
            return true;
        }

        internal bool ExpandLayerGroup(string id, out string error)
        {
            SvLayerTrack group;
            if (!TryFindLayerGroup(id, out group, out error)) return false;
            for (int i = group.Start; i < group.Start + group.Count; i++)
            {
                _layers[i].TrackGroupId = "";
                _layers[i].TrackGroupName = "";
            }
            _changed = true;
            return true;
        }

        internal bool SetLayerGroupVisible(string id, bool visible, out string error)
        {
            SvLayerTrack group;
            if (!TryFindLayerGroup(id, out group, out error)) return false;
            for (int i = group.Start; i < group.Start + group.Count; i++)
            {
                _changed |= _layers[i].Visible != visible;
                _layers[i].Visible = visible;
            }
            return true;
        }

        internal bool RenameLayerGroup(string id, string rawName, out bool changed, out string error)
        {
            changed = false;
            SvLayerTrack group;
            if (!TryFindLayerGroup(id, out group, out error)) return false;
            string name = (rawName ?? "").Trim();
            if (name.Length == 0) { error = L.T("图层组名称不能为空", "Enter a layer group name."); return false; }
            if (_layers[group.Start].TrackGroupName == name) return true;
            for (int i = group.Start; i < group.Start + group.Count; i++)
                _layers[i].TrackGroupName = name;
            _changed = changed = true;
            return true;
        }

        internal bool MergeLayers(ICollection<string> ids, out string mergedId, out string error)
        {
            mergedId = "";
            int start;
            if (!TryFindOrdinaryLayers(ids, out start, out error)) return false;
            var selected = _layers.GetRange(start, ids.Count);
            SvLayerData first = selected[0];
            bool visible = selected.Exists(layer => layer.Visible);
            var merged = new SvLayerData(first.Id, first.Name, first.Order, visible, first.DefaultRule);
            foreach (SvLayerData layer in selected)
            {
                foreach (SvBarData original in layer.Bars)
                {
                    SvBarData bar = original.Clone();
                    MoveMergedBar(bar, layer, merged);
                    if (visible && !layer.Visible) bar.Participates = false;
                    merged.Bars.Add(bar);
                }
                foreach (SvBatchMappingData original in layer.Batches)
                {
                    SvBatchMappingData batch = original.Clone();
                    foreach (SvBarData member in batch.Members) MoveMergedBar(member, layer, merged);
                    if (visible && !layer.Visible) batch.Participates = false;
                    merged.Batches.Add(batch);
                }
            }
            var validation = merged.Validate();
            if (merged.Batches.Count == 0) SvBatchMappingData.ValidateLayerOccupancy(merged, validation);
            if (!validation.IsValid) { error = validation.ToString(); return false; }
            _layers.RemoveRange(start, selected.Count);
            _layers.Insert(start, merged);
            ReindexLayerOrders();
            mergedId = merged.Id;
            _changed = true;
            return true;
        }

        static void MoveMergedBar(SvBarData bar, SvLayerData from, SvLayerData merged)
        {
            bar.LayerId = merged.Id;
            if (!bar.RuleOverride.HasValue && from.DefaultRule != merged.DefaultRule)
                bar.RuleOverride = from.DefaultRule;
        }

        bool TryFindOrdinaryLayers(ICollection<string> ids, out int start, out string error)
        {
            start = -1;
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            var tracks = SvLayerTrack.Collect(_layers);
            int index;
            if (ids.Count < 2 || !SvLayerTrack.TryFindSelection(tracks, ids, true, out index))
            { error = L.T("请选择至少两个连续相邻的普通 SV 图层", "Select at least two consecutive editable SV layers."); return false; }
            start = tracks[index].Start;
            return true;
        }

        bool TryFindLayerGroup(string id, out SvLayerTrack group, out string error)
        {
            group = null;
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            group = SvLayerTrack.Collect(_layers).Find(track => track.IsGroup && track.Id == id);
            if (group != null) return true;
            error = L.T("图层组已不存在", "The layer group no longer exists.");
            return false;
        }
    }
}
