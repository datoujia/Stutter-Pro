using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal sealed partial class SvBarEditSession
    {
        public bool AddMappingGroup(string sourceSheetId, string name, out string groupId, out string error)
        {
            return AddMappingGroup(sourceSheetId, name, SvMappingGroupKind.Source, out groupId, out error);
        }

        internal bool AddMappingGroup(string sourceSheetId, string name, SvMappingGroupKind kind,
            out string groupId, out string error)
        {
            groupId = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (!ValidateMappingGroupName(ref name, out error)) return false;
            if (!string.IsNullOrEmpty(sourceSheetId) && _project.FindSheetById(sourceSheetId) == null)
            { error = L.T("源图案不存在：", "Source pattern could not be found: ") + sourceSheetId; return false; }

            groupId = Guid.NewGuid().ToString("N");
            _mappingGroups.Add(new SvMappingGroupData(groupId, sourceSheetId, name) { Kind = kind });
            _changed = true;
            return true;
        }

        public bool RenameMappingGroup(string groupId, string name, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (!ValidateMappingGroupName(ref name, out error)) return false;
            SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
            if (group == null) return false;
            if (string.Equals(group.Name, name, StringComparison.Ordinal)) return true;
            group.Name = name;
            _changed = true;
            return true;
        }

        public bool MoveMappingGroupToSource(string groupId, string sourceSheetId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
            if (group == null) return false;
            if (string.IsNullOrEmpty(group.SourceSheetId) || _project.FindSheetById(group.SourceSheetId) == null
                || string.IsNullOrEmpty(sourceSheetId) || _project.FindSheetById(sourceSheetId) == null)
            { error = L.T("只能在项目图案之间移动映射子组", "Move mapping subgroups between patterns in this project."); return false; }
            if (string.Equals(group.SourceSheetId, sourceSheetId, StringComparison.Ordinal)) return true;

            bool hasMembers = false;
            foreach (SvBarData bar in MappingGroupMembers(group))
            {
                if (!group.Accepts(bar)) { error = L.T("长条与映射子组来源不一致：", "SV bar and mapping subgroup use different source patterns: ") + bar.Id; return false; }
                hasMembers = true;
            }
            foreach (SvBatchMappingData batch in MappingGroupBatches(group))
            {
                if (!string.Equals(batch.SourceSheetId, group.SourceSheetId, StringComparison.Ordinal))
                { error = L.T("批量条与映射子组来源不一致：", "Batch mapping and subgroup use different source patterns:") + batch.Id; return false; }
                hasMembers = true;
            }
            if (hasMembers && !CheckSelectedSource(sourceSheetId, out error)) return false;

            foreach (SvLayerData layer in _layers)
            {
                if (layer == null) continue;
                foreach (SvBarData bar in layer.Bars)
                {
                    if (!IsMappingGroupMember(bar, group)) continue;
                    if (!bar.RuleOverride.HasValue) bar.RuleOverride = EffectiveRule(bar, layer);
                    bar.SourceSheetId = sourceSheetId;
                    _selectedSourceBars.Add(bar.Id);
                }
            }
            foreach (SvBatchMappingData batch in MappingGroupBatches(group)) ChangeBatchSource(batch, sourceSheetId);
            group.SourceSheetId = sourceSheetId;
            _changed = true;
            return true;
        }

        public bool DeleteMappingGroup(string groupId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
            if (group == null) return false;
            foreach (SvLayerData layer in _layers)
            {
                if (layer == null) continue;
                layer.Bars.RemoveAll(delegate(SvBarData bar) { return IsMappingGroupMember(bar, group); });
                layer.Batches.RemoveAll(delegate(SvBatchMappingData batch) { return IsMappingGroupBatch(batch, group); });
            }
            _mappingGroups.Remove(group);
            _changed = true;
            return true;
        }

        public bool DegenerateMappingGroup(string groupId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
            if (group == null) return false;
            foreach (SvBarData bar in MappingGroupMembers(group))
                bar.MappingGroupId = "";
            foreach (SvBatchMappingData batch in MappingGroupBatches(group))
                batch.MappingGroupId = "";
            _mappingGroups.Remove(group);
            _changed = true;
            return true;
        }

        public bool SetBarMappingGroup(string barId, string groupId, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBarData bar = FindBarUnique(barId, out layer, out error);
            if (bar == null) return false;
            string oldGroupId = bar.MappingGroupId;
            if (!TryAssignMappingGroup(bar, groupId, out error)) return false;
            if (!string.Equals(oldGroupId ?? "", bar.MappingGroupId, StringComparison.Ordinal)) _changed = true;
            return true;
        }

        public bool SetBarRemarkName(string barId, string name, out string error)
        {
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            SvLayerData layer;
            SvBarData bar = FindBarUnique(barId, out layer, out error);
            if (bar == null) return false;
            name = (name ?? "").Trim();
            if (string.Equals(bar.RemarkName ?? "", name, StringComparison.Ordinal)) return true;
            bar.RemarkName = name;
            _changed = true;
            return true;
        }

        public bool SetBarsParticipating(IEnumerable<string> barIds, bool participates, out string error)
        {
            HashSet<SvBarData> bars;
            HashSet<SvBatchMappingData> ignored;
            if (!TryGetMappingItemsForEdit(barIds, false, out bars, out ignored, out error)) return false;
            SetBarParticipation(bars, participates);
            return true;
        }

        void SetBarParticipation(IEnumerable<SvBarData> bars, bool participates)
        {
            foreach (SvBarData bar in bars)
            {
                if (bar.Participates == participates) continue;
                bar.Participates = participates;
                _changed = true;
            }
        }

        public bool DeleteBars(IEnumerable<string> barIds, out string error)
        {
            HashSet<SvBarData> bars;
            HashSet<SvBatchMappingData> ignored;
            if (!TryGetMappingItemsForEdit(barIds, false, out bars, out ignored, out error)) return false;
            if (bars.Count == 0) return true;
            foreach (SvLayerData layer in _layers)
                if (layer != null) layer.Bars.RemoveAll(bars.Contains);
            _changed = true;
            return true;
        }

        bool TryAssignMappingGroup(SvBarData bar, string groupId, out string error)
        {
            error = "";
            if (!string.IsNullOrEmpty(groupId))
            {
                SvMappingGroupData group = FindMappingGroupUnique(groupId, out error);
                if (group == null) return false;
                if (!group.Accepts(bar) || (group.Kind == SvMappingGroupKind.Missing && _project.FindSheetById(bar.SourceSheetId) != null))
                { error = L.T("长条与映射子组来源不一致", "SV bar and mapping subgroup use different source patterns."); return false; }
            }
            bar.MappingGroupId = groupId ?? "";
            return true;
        }

        SvMappingGroupData FindMappingGroupUnique(string groupId, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(groupId)) { error = L.T("映射子组 Id 为空", "Mapping subgroup ID is missing."); return null; }
            SvMappingGroupData found = null;
            foreach (SvMappingGroupData group in _mappingGroups)
            {
                if (group == null || !string.Equals(group.Id, groupId, StringComparison.Ordinal)) continue;
                if (found != null) { error = L.T("映射子组 Id 不唯一：", "Mapping subgroup ID is duplicated: ") + groupId; return null; }
                found = group;
            }
            if (found == null) error = L.T("映射子组不存在：", "Mapping subgroup could not be found: ") + groupId;
            return found;
        }

        static bool ValidateMappingGroupName(ref string name, out string error)
        {
            name = (name ?? "").Trim();
            error = name.Length == 0 ? L.T("映射子组名称不能为空", "Enter a mapping subgroup name.") : "";
            return error.Length == 0;
        }

        IEnumerable<SvBarData> MappingGroupMembers(SvMappingGroupData group)
        {
            foreach (SvLayerData layer in _layers)
                if (layer != null)
                    foreach (SvBarData bar in layer.Bars)
                        if (IsMappingGroupMember(bar, group)) yield return bar;
        }

        static bool IsMappingGroupMember(SvBarData bar, SvMappingGroupData group)
        {
            return bar != null && string.Equals(bar.MappingGroupId, group.Id, StringComparison.Ordinal);
        }

        IEnumerable<SvBatchMappingData> MappingGroupBatches(SvMappingGroupData group)
        {
            foreach (SvLayerData layer in _layers)
                if (layer != null)
                    foreach (SvBatchMappingData batch in layer.Batches)
                        if (IsMappingGroupBatch(batch, group)) yield return batch;
        }

        static bool IsMappingGroupBatch(SvBatchMappingData batch, SvMappingGroupData group)
        {
            return batch != null && string.Equals(batch.MappingGroupId, group.Id, StringComparison.Ordinal);
        }

        // 先验证所有 ID，再由调用方修改候选，避免批量动作执行到一半。
        bool TryGetMappingItemsForEdit(IEnumerable<string> barIds, bool includeBatches,
            out HashSet<SvBarData> bars, out HashSet<SvBatchMappingData> batches, out string error)
        {
            bars = new HashSet<SvBarData>();
            batches = new HashSet<SvBatchMappingData>();
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (barIds == null) { error = L.T("长条 Id 集合为空", "Select at least one SV bar."); return false; }
            HashSet<string> pending = new HashSet<string>(barIds, StringComparer.Ordinal);
            if (pending.Contains(null) || pending.Contains("")) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return false; }
            if (pending.Count == 0) return true;
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (SvLayerData layer in _layers)
            {
                if (layer == null) continue;
                foreach (SvBarData bar in layer.Bars)
                {
                    if (bar == null || !pending.Contains(bar.Id)) continue;
                    if (!seen.Add(bar.Id)) { error = L.T("bar.Id 在候选图层中不唯一：", "SV bar ID is duplicated across the selected layers: ") + bar.Id; return false; }
                    bars.Add(bar);
                }
                if (!includeBatches) continue;
                foreach (SvBatchMappingData batch in layer.Batches)
                {
                    if (batch == null || !pending.Contains(batch.Id)) continue;
                    if (!seen.Add(batch.Id)) { error = L.T("映射 Id 不唯一：", "Mapping ID is duplicated:") + batch.Id; return false; }
                    batches.Add(batch);
                }
            }
            pending.ExceptWith(seen);
            foreach (string missing in pending)
            { error = L.T("bar.Id 不存在：", "SV bar could not be found:") + missing; return false; }
            return true;
        }
    }
}
