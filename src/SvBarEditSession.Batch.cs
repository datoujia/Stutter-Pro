using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        readonly HashSet<string> _selectedSourceBatches = new HashSet<string>(StringComparer.Ordinal);

        public bool AddBatch(string layerId, string sourceSheetId, string groupId, string name,
            SvBatchGenerationResult result, out string batchId, out string error)
        {
            batchId = "";
            BeatmapDoc target;
            if (!ValidateGenerationResult(result, out error) || !CanEdit(out target, out error)) return false;
            SvLayerData layer = FindLayerUnique(layerId, out error);
            if (layer == null || !CheckSelectedSource(sourceSheetId, out error)
                || !CheckBatchGroup(sourceSheetId, groupId, out error)) return false;

            string id = Guid.NewGuid().ToString("N");
            SvBatchMappingData batch;
            if (!TryBuildBatch(layer, null, id, (name ?? "").Trim(), sourceSheetId, groupId,
                result, out batch, out error)) return false;
            layer.Batches.Add(batch);
            _selectedSourceBatches.Add(id);
            _changed = true;
            batchId = id;
            return true;
        }

        internal bool RepositionBatch(string batchId, string layerId, SvBatchGenerationResult result, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData source;
            SvBatchMappingData previous = FindBatchUnique(batchId, out source, out error);
            if (previous == null) return false;
            SvLayerData destination = FindLayerUnique(layerId, out error);
            if (destination == null) return false;
            if (!source.Visible || !destination.Visible)
            {
                error = L.T("批量条只能在可见图层编辑", "Batch mappings can only be edited on visible layers.");
                return false;
            }

            SvBatchMappingData moved;
            if (result == null)
            {
                if (source == destination) return true;
                moved = previous.Clone();
                foreach (SvBarData member in moved.Members) member.LayerId = destination.Id;
                var validation = new SvModelValidation();
                SvBatchMappingData.ValidateLayerOccupancy(destination, validation, moved);
                if (!validation.IsValid) { error = validation.ToString(); return false; }
            }
            else
            {
                if (previous.IsCompound)
                    return SaveCompound(batchId, layerId, previous.Name, result, previous.Gradient, out batchId, out error);
                if (!ValidateGenerationResult(result, out error)
                    || !TryBuildBatch(destination, previous, previous.Id, previous.Name, previous.SourceSheetId,
                        previous.MappingGroupId, result, out moved, out error)) return false;
            }
            source.Batches.Remove(previous);
            destination.Batches.Add(moved);
            _changed = true;
            return true;
        }

        public bool RegenerateBatch(string batchId, SvBatchGenerationResult result, out string error)
        {
            BeatmapDoc target;
            if (!ValidateGenerationResult(result, out error) || !CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBatchMappingData previous = FindBatchUnique(batchId, out layer, out error);
            if (previous == null) return false;
            if (previous.IsCompound) { error = L.T("请通过渐变设置修改复合条", "Edit the composite mapping in Gradient settings."); return false; }
            SvBatchMappingData batch;
            if (!TryBuildBatch(layer, previous, previous.Id, previous.Name, previous.SourceSheetId,
                previous.MappingGroupId, result, out batch, out error)) return false;

            if (SameBatchIntervals(previous, batch) && SvBatchSettings.Same(previous.Settings, batch.Settings)) return true;
            layer.Batches[layer.Batches.IndexOf(previous)] = batch;
            _changed = true;
            return true;
        }

        static bool ValidateGenerationResult(SvBatchGenerationResult result, out string error)
        {
            error = "";
            if (result == null) { error = L.T("批量生成结果为空", "Batch generation returned no result."); return false; }
            if (result.Intervals.Count == 0) { error = L.T("没有生成可提交的映射区间", "No mapping intervals were generated."); return false; }
            if (result.Intervals.Count > SvBatchGenerator.MaxMemberCount)
            { error = L.T("生成的映射区间数量超出预算", "The number of generated mapping intervals exceeds the limit."); return false; }
            return true;
        }

        public bool MoveBatchToSourceAndGroup(string batchId, string sourceId, string groupId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBatchMappingData batch = FindBatchUnique(batchId, out layer, out error);
            if (batch == null) return false;
            if (batch.IsCompound) { error = L.T("复合条的源图案由关键 SV 设置", "Set the composite mapping’s source patterns in the key SV table."); return false; }
            if (!CheckBatchGroup(sourceId, groupId, out error)) return false;
            bool changedSource = !string.Equals(sourceId, batch.SourceSheetId, StringComparison.Ordinal);
            if (changedSource && !CheckSelectedSource(sourceId, out error)) return false;
            if (!changedSource && string.Equals(batch.MappingGroupId, groupId ?? "", StringComparison.Ordinal)) return true;
            if (changedSource) ChangeBatchSource(batch, sourceId);
            batch.MappingGroupId = groupId ?? "";
            _changed = true;
            return true;
        }

        public bool DegenerateBatch(string batchId, out string ordinaryGroupId, out string error)
        {
            return DegenerateBatch(batchId, false, out ordinaryGroupId, out error);
        }

        internal bool SetBatchMappingGroup(string batchId, string groupId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBatchMappingData batch = FindBatchUnique(batchId, out layer, out error);
            if (batch == null) return false;
            if (!string.IsNullOrEmpty(groupId))
            {
                SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
                if (group == null) return false;
                if (!group.Accepts(batch) || (group.Kind == SvMappingGroupKind.Missing && _project.FindSheetById(batch.SourceSheetId) != null))
                { error = L.T("生成条与映射组不兼容", "The generated mapping is incompatible with the mapping group."); return false; }
            }
            groupId = groupId ?? "";
            if (batch.MappingGroupId == groupId) return true;
            batch.MappingGroupId = groupId;
            _changed = true;
            return true;
        }

        internal bool DegenerateBatch(string batchId, bool detach, out string ordinaryGroupId, out string error)
        {
            ordinaryGroupId = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBatchMappingData batch = FindBatchUnique(batchId, out layer, out error);
            if (batch == null) return false;

            if (_mappingGroups.Exists(delegate(SvMappingGroupData group) { return group != null && group.Id == batch.Id; }))
            { error = L.T("映射子组 Id 已存在：", "Mapping subgroup ID already exists: ") + batch.Id; return false; }
            IList<SvGradientMember> gradient = null;
            if (batch.IsCompound && !SvGradientGenerator.TryResolve(_project, batch, out gradient, out error)) return false;
            SvDetachedSnapshot snapshot = null;
            if (detach && !batch.IsCompound && !TryCaptureDetachedPattern(target, batch.SourceSheetId, out snapshot, out error))
                return false;
            ordinaryGroupId = batch.Id;
            List<SvBarData> bars = new List<SvBarData>(batch.Members.Count);
            for (int i = 0; i < batch.Members.Count; i++)
            {
                SvBarData member = batch.Members[i];
                if (member == null) { error = L.T("批量条含空成员：", "Missing member in batch mapping: ") + batch.Id; ordinaryGroupId = ""; return false; }
                SvBarData bar = gradient == null ? member.Clone() : SvGradientGenerator.Materialize(member, gradient[i]);
                if (snapshot != null)
                {
                    bar.Detached = true;
                    bar.Snapshot = snapshot;
                }
                bar.MappingGroupId = ordinaryGroupId;
                bar.Participates = batch.Participates;
                bars.Add(bar);
            }
            if (_selectedSourceBatches.Contains(batch.Id))
                foreach (SvBarData bar in bars) _selectedSourceBars.Add(bar.Id);
            _mappingGroups.Add(new SvMappingGroupData(ordinaryGroupId,
                batch.IsCompound || detach ? "" : batch.SourceSheetId, batch.Name));
            layer.Bars.AddRange(bars);
            layer.Batches.Remove(batch);
            _changed = true;
            return true;
        }

        public bool SetMappingItemsParticipating(IEnumerable<string> ids, bool participates, out string error)
        {
            HashSet<SvBarData> bars;
            HashSet<SvBatchMappingData> batches;
            if (!TryGetMappingItemsForEdit(ids, true, out bars, out batches, out error)) return false;
            SetBarParticipation(bars, participates);
            foreach (SvBatchMappingData batch in batches)
            {
                if (batch.Participates == participates) continue;
                batch.Participates = participates;
                _changed = true;
            }
            return true;
        }

        public bool DeleteMappingItems(IEnumerable<string> ids, out string error)
        {
            HashSet<SvBarData> bars;
            HashSet<SvBatchMappingData> batches;
            if (!TryGetMappingItemsForEdit(ids, true, out bars, out batches, out error)) return false;
            if (bars.Count == 0 && batches.Count == 0) return true;
            foreach (SvLayerData layer in _layers)
            {
                if (layer == null) continue;
                layer.Bars.RemoveAll(bars.Contains);
                layer.Batches.RemoveAll(batches.Contains);
            }
            _changed = true;
            return true;
        }

        bool CheckBatchGroup(string sourceId, string groupId, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(groupId)) return true;
            SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
            if (group == null) return false;
            if (group.Kind != SvMappingGroupKind.Source || !string.Equals(sourceId, group.SourceSheetId, StringComparison.Ordinal))
            { error = L.T("批量条与映射子组来源不一致", "Batch mapping and subgroup use different source patterns."); return false; }
            return true;
        }

        void ChangeBatchSource(SvBatchMappingData batch, string sourceId)
        {
            batch.SourceSheetId = sourceId;
            foreach (SvBarData member in batch.Members)
                if (member != null) member.SourceSheetId = sourceId;
            _selectedSourceBatches.Add(batch.Id);
        }

        SvBatchMappingData FindBatchUnique(string id, out SvLayerData layer, out string error)
        {
            layer = null;
            error = "";
            if (string.IsNullOrEmpty(id)) { error = L.T("批量条 Id 为空", "Batch mapping ID is missing."); return null; }
            SvBatchMappingData found = null;
            foreach (SvLayerData candidateLayer in _layers)
            {
                if (candidateLayer == null) continue;
                foreach (SvBatchMappingData candidate in candidateLayer.Batches)
                {
                    if (candidate == null || !string.Equals(id, candidate.Id, StringComparison.Ordinal)) continue;
                    if (found != null) { error = L.T("批量条 Id 不唯一：", "Batch mapping ID is duplicated: ") + id; return null; }
                    layer = candidateLayer;
                    found = candidate;
                }
            }
            if (found == null) error = L.T("批量条不存在：", "Batch mapping could not be found:") + id;
            return found;
        }

        static bool TryBuildBatch(SvLayerData layer, SvBatchMappingData previous, string id, string name,
            string sourceId, string groupId, SvBatchGenerationResult result,
            out SvBatchMappingData batch, out string error, SvGradientSettings gradient = null)
        {
            batch = null;
            error = "";
            var oldMembers = new Dictionary<Tuple<double, double>, SvBarData>();
            if (previous != null)
                foreach (SvBarData member in previous.Members)
                    if (member != null) oldMembers[Tuple.Create(member.StartMs, member.EndMs)] = member;

            List<SvBarData> members = new List<SvBarData>();
            foreach (SvBatchInterval interval in result.Intervals)
            {
                SvBarData member;
                if (!oldMembers.TryGetValue(Tuple.Create(interval.StartMs, interval.EndMs), out member))
                    member = new SvBarData(Guid.NewGuid().ToString("N"), layer.Id, sourceId, interval.StartMs, interval.EndMs)
                    { RuleOverride = SvRuleKind.KeepBase };
                else if (member.LayerId != layer.Id)
                {
                    member = member.Clone();
                    member.LayerId = layer.Id;
                }
                if (member.SourceSheetId != sourceId)
                {
                    member = member.Clone();
                    member.SourceSheetId = sourceId;
                }
                members.Add(member);
            }
            members.Sort(delegate(SvBarData a, SvBarData b) { return a.StartMs.CompareTo(b.StartMs); });
            SvBatchMappingData candidate = new SvBatchMappingData(id, name, sourceId, groupId, result.StartMs, result.EndMs,
                previous == null || previous.Participates, members, result.Settings, gradient);
            SvModelValidation validation = new SvModelValidation();
            candidate.Validate(layer.Id, validation);
            SvBatchMappingData.ValidateLayerOccupancy(layer, validation, candidate, previous);
            if (!validation.IsValid) { error = validation.ToString(); return false; }
            batch = candidate;
            return true;
        }

        static bool SameBatchIntervals(SvBatchMappingData a, SvBatchMappingData b)
        {
            if (a.StartMs != b.StartMs || a.EndMs != b.EndMs || a.Members.Count != b.Members.Count) return false;
            for (int i = 0; i < a.Members.Count; i++)
                if (a.Members[i] == null || a.Members[i].Id != b.Members[i].Id) return false;
            return true;
        }
    }
}
