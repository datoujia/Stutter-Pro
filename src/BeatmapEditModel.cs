using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    /// <summary>页签持久化引用：一个页签对应一个 BeatmapDoc.Id（不以路径作唯一键）。</summary>
    sealed class BeatmapTabRef
    {
        public string BeatmapId;
        public string Name;
        public string Path;

        public BeatmapTabRef() { BeatmapId = ""; Name = ""; Path = ""; }
        public BeatmapTabRef(string id, string name, string path)
        {
            BeatmapId = id ?? "";
            Name = name ?? "";
            Path = path ?? "";
        }

        public BeatmapTabRef Clone()
        {
            return new BeatmapTabRef(BeatmapId, Name, Path);
        }
    }


    [Flags]
    enum BeatmapEditParts { None = 0, Notes = 1, Timing = 2, Mapping = 4 }

    /// <summary>一次撤销可以同时含时间点、音符和映射；分区刷新只淘汰相应部分。</summary>
    sealed class BeatmapEditSnapshot
    {
        public string BeatmapId;
        public bool SvBaseVisible = true;
        public BeatmapEditParts Parts;
        public bool HasChartEdit { get { return (Parts & (BeatmapEditParts.Notes | BeatmapEditParts.Timing)) != 0; } }
        public string ChartText;
        public string PriorChartText;
        public List<SvLayerData> Layers = new List<SvLayerData>();
        public List<SvMappingGroupData> MappingGroups = new List<SvMappingGroupData>();
        public List<SvFilterData> Filters = new List<SvFilterData>();

        public static BeatmapEditSnapshot Capture(BeatmapDoc doc, BeatmapEditParts parts = BeatmapEditParts.Mapping, string priorChartText = null)
        {
            BeatmapEditSnapshot s = new BeatmapEditSnapshot();
            s.BeatmapId = doc.Id;
            s.Parts = parts;
            if (s.HasChartEdit)
            {
                s.ChartText = doc.ChartText;
                s.PriorChartText = priorChartText ?? doc.ChartText;
            }
            if ((parts & BeatmapEditParts.Mapping) == 0) return s;
            s.SvBaseVisible = doc.SvBaseVisible;
            s.MappingGroups = SvMappingGroupData.CloneList(doc.SvMappingGroups);
            s.Filters = new List<SvFilterData>(doc.SvFilters);
            foreach (SvLayerData layer in doc.SvLayers)
                s.Layers.Add(layer == null ? null : layer.Clone());
            return s;
        }

        public void RestoreTo(BeatmapDoc doc)
        {
            if (HasChartEdit) doc.ChartText = ChartText;
            if ((Parts & BeatmapEditParts.Mapping) == 0) return;
            List<SvLayerData> layers = CloneLayers();
            List<SvMappingGroupData> groups = SvMappingGroupData.CloneList(MappingGroups);
            List<SvFilterData> filters = new List<SvFilterData>(Filters);
            doc.SvLayers = layers;
            doc.SvMappingGroups = groups;
            doc.SvFilters = filters;
            doc.SvBaseVisible = SvBaseVisible;
        }

        public List<SvLayerData> CloneLayers()
        {
            List<SvLayerData> layers = new List<SvLayerData>();
            foreach (SvLayerData layer in Layers)
                layers.Add(layer == null ? null : layer.Clone());
            return layers;
        }
    }

    /// <summary>
    /// 谱面编辑撤销：按项目对象+BeatmapDoc.Id 隔离；每项只存编辑数据快照，不存视角/源图案。
    /// 删除或关闭文档时，由 MainForm 清除双向历史。
    /// </summary>
    sealed class BeatmapEditUndo
    {
        readonly Dictionary<Doc, Dictionary<string, EditHistory<BeatmapEditSnapshot>>> _byProject =
            new Dictionary<Doc, Dictionary<string, EditHistory<BeatmapEditSnapshot>>>();

        int _limit = 50;
        public int Limit
        {
            get { return _limit; }
            set
            {
                int limit = Math.Max(1, value);
                if (limit == _limit) return;
                _limit = limit;
                foreach (var docs in _byProject.Values)
                    foreach (var history in docs.Values) history.Trim(limit);
            }
        }

        EditHistory<BeatmapEditSnapshot> Find(Doc project, string id, bool create = false)
        {
            if (project == null || string.IsNullOrEmpty(id)) return null;
            Dictionary<string, EditHistory<BeatmapEditSnapshot>> docs;
            if (!_byProject.TryGetValue(project, out docs))
            {
                if (!create) return null;
                docs = new Dictionary<string, EditHistory<BeatmapEditSnapshot>>(StringComparer.Ordinal);
                _byProject.Add(project, docs);
            }
            EditHistory<BeatmapEditSnapshot> history;
            if (!docs.TryGetValue(id, out history) && create)
            {
                history = new EditHistory<BeatmapEditSnapshot>();
                docs.Add(id, history);
            }
            return history;
        }

        public void Push(Doc project, BeatmapDoc doc)
        {
            if (project == null || doc == null) return;
            PushPending(project, doc);
            CompletePush(project, doc.Id);
        }

        public void PushPending(Doc project, BeatmapDoc doc, BeatmapEditParts parts = BeatmapEditParts.Mapping, string priorChartText = null)
        {
            if (project == null || doc == null) return;
            Find(project, doc.Id, true).Undo.Add(BeatmapEditSnapshot.Capture(doc, parts, priorChartText));
        }

        // Only a successful edit abandons the redo branch and evicts an old entry.
        public void CompletePush(Doc project, string beatmapId)
        {
            var history = Find(project, beatmapId);
            if (history == null) return;
            history.Redo.Clear();
            history.Trim(Limit);
        }

        public bool TryPeek(Doc project, string beatmapId, out BeatmapEditSnapshot snapshot, bool redo = false)
        {
            var history = Find(project, beatmapId);
            var stack = history == null ? null : history.Entries(redo);
            snapshot = stack == null || stack.Count == 0 ? null : stack[stack.Count - 1];
            return snapshot != null;
        }

        public int Count(Doc project, string beatmapId, bool redo = false)
        {
            var history = Find(project, beatmapId);
            return history == null ? 0 : history.Entries(redo).Count;
        }

        public bool TryPop(Doc project, string beatmapId, out BeatmapEditSnapshot snapshot)
        {
            if (!TryPeek(project, beatmapId, out snapshot)) return false;
            var stack = Find(project, beatmapId).Undo;
            stack.RemoveAt(stack.Count - 1);
            return true;
        }

        public void Transfer(Doc project, string id, bool redo, BeatmapEditSnapshot inverse)
        {
            Find(project, id).Transfer(redo, inverse, Limit);
        }

        public void ClearDoc(Doc project, string beatmapId)
        {
            Dictionary<string, EditHistory<BeatmapEditSnapshot>> docs;
            if (project != null && !string.IsNullOrEmpty(beatmapId) && _byProject.TryGetValue(project, out docs))
                docs.Remove(beatmapId);
        }

        public void ClearChartEdits(Doc project, string beatmapId)
        {
            var history = Find(project, beatmapId);
            if (history == null) return;
            foreach (var stack in new[] { history.Undo, history.Redo })
            {
                foreach (var snapshot in stack)
                {
                    snapshot.Parts &= BeatmapEditParts.Mapping;
                    snapshot.ChartText = snapshot.PriorChartText = null;
                }
                stack.RemoveAll(snapshot => snapshot.Parts == BeatmapEditParts.None);
            }
        }

        internal void RebaseChartEdits(Doc project, string beatmapId, Func<string, string> rewrite, bool refreshedTiming = true)
        {
            if (rewrite == null) throw new ArgumentNullException("rewrite");
            var history = Find(project, beatmapId);
            if (history == null) return;
            // Prepare both branches before mutating either one. A failed rewrite leaves both intact.
            var snapshots = new List<BeatmapEditSnapshot>(history.Undo);
            snapshots.AddRange(history.Redo);
            var rewritten = new List<string>();
            BeatmapEditParts refreshed = refreshedTiming ? BeatmapEditParts.Timing : BeatmapEditParts.Notes;
            BeatmapEditParts other = refreshedTiming ? BeatmapEditParts.Notes : BeatmapEditParts.Timing;
            foreach (BeatmapEditSnapshot snapshot in snapshots)
            {
                if ((snapshot.Parts & other) == 0) continue;
                foreach (string text in new[] { snapshot.ChartText, snapshot.PriorChartText })
                {
                    string updated = string.IsNullOrEmpty(text) ? text : rewrite(text);
                    if (text != null && updated == null) throw new InvalidOperationException(L.T("无法更新谱面历史记录", "Could not update beatmap history"));
                    rewritten.Add(updated);
                }
            }
            int index = 0;
            foreach (BeatmapEditSnapshot snapshot in snapshots)
            {
                snapshot.Parts &= ~refreshed;
                if (!snapshot.HasChartEdit)
                {
                    snapshot.ChartText = snapshot.PriorChartText = null;
                    continue;
                }
                snapshot.ChartText = rewritten[index++];
                snapshot.PriorChartText = rewritten[index++];
                if (string.IsNullOrEmpty(snapshot.ChartText)) snapshot.ChartText = snapshot.PriorChartText;
            }
            history.Undo.RemoveAll(snapshot => snapshot.Parts == BeatmapEditParts.None);
            history.Redo.RemoveAll(snapshot => snapshot.Parts == BeatmapEditParts.None);
        }

        public void ClearProject(Doc project)
        {
            if (project != null) _byProject.Remove(project);
        }
    }

    /// <summary>BeatmapDoc 候选校验与原子提交（先全部校验，通过后返回独立副本）。</summary>
    static class BeatmapEditCommit
    {
        /// <summary>新建全量文档的公共入口；编辑已有文档只能走 TryCommitForEdit（唯一编辑路径）。</summary>
        public static bool TryCommit(Doc project, BeatmapDoc candidate, out BeatmapDoc applied, out string error)
        {
            return TryCommit(project, candidate, false, out applied, out error);
        }

        /// <summary>
        /// 编辑已有文档的唯一生产路径：目标必须存在且唯一；候选 Id 必须一致；新选源必须存在，
        /// 既有缺源尸体放行；仅确实被编辑的旧 null bar materialize 旧层 effective，未触碰旧 null 保持 null。
        /// </summary>
        public static bool TryCommitForEdit(Doc project, BeatmapDoc target, BeatmapDoc candidate,
            out BeatmapDoc applied, out string error)
        {
            return TryCommitForPaste(project, target, candidate, null, out applied, out error);
        }

        internal static bool TryCommitForPaste(Doc project, BeatmapDoc target, BeatmapDoc candidate,
            ISet<string> pastedIds, out BeatmapDoc applied, out string error)
        {
            applied = null;
            error = "";
            if (project == null || target == null || candidate == null) { error = L.T("目标/候选为空", "Missing target or replacement"); return false; }
            if (target.SvUnsupported || candidate.SvUnsupported)
            { error = L.T("未知 bmpsv 版本，只读", "Unknown bmpsv version (read-only)"); return false; }
            int matches = 0;
            BeatmapDoc found = null;
            foreach (BeatmapDoc b in project.Beatmaps)
                if (b != null && string.Equals(b.Id, target.Id, StringComparison.Ordinal)) { matches++; found = b; }
            if (matches != 1 || !object.ReferenceEquals(found, target))
            { error = L.T("替换目标不存在或不唯一：", "Replacement target missing or ambiguous: ") + target.Id; return false; }
            if (!string.Equals(candidate.Id, target.Id, StringComparison.Ordinal))
            { error = L.T("候选 BeatmapDoc.Id 与替换目标不一致", "Replacement beatmap ID does not match the target"); return false; }
            if (target.SvLayers == null || candidate.SvLayers == null)
            { error = L.T("目标/候选 SvLayers 为空", "Missing SV layers in the target or replacement"); return false; }
            if (candidate.SvFilters == null) { error = L.T("候选滤镜列表为空", "Missing filter list in the replacement"); return false; }

            // 仅旧数据兼容，生产编辑单一路径：在 work clone 上 materialize 旧 null 规则；
            // target、candidate、layer.DefaultRule、保存格式与未知 raw 均不修改。
            BeatmapDoc work;
            if (!TryMaterializeLegacyRules(target, candidate, pastedIds, out work, out error))
                return false;

            Dictionary<string, string> oldSources = new Dictionary<string, string>(StringComparer.Ordinal);
            Dictionary<string, string> oldBatchSources = new Dictionary<string, string>(StringComparer.Ordinal);
            HashSet<string> duplicateBars = new HashSet<string>(StringComparer.Ordinal);
            foreach (SvLayerData l in target.SvLayers)
            {
                if (l == null) continue;
                foreach (SvBarData b in l.Bars) RememberSource(b, oldSources, duplicateBars);
                foreach (SvBatchMappingData batch in l.Batches)
                {
                    if (batch == null) continue;
                    oldBatchSources[batch.Id] = batch.SourceSheetId;
                    foreach (SvBarData member in batch.Members) RememberSource(member, oldSources, duplicateBars);
                }
            }

            foreach (SvLayerData l in work.SvLayers)
            {
                if (l == null) continue;
                foreach (SvBarData b in l.Bars)
                {
                    if (b == null || string.IsNullOrEmpty(b.SourceSheetId)) continue;
                    // Only the same unique bar retaining its original source is an existing corpse.
                    string oldSource;
                    bool retained = !string.IsNullOrEmpty(b.Id) && !duplicateBars.Contains(b.Id)
                        && oldSources.TryGetValue(b.Id, out oldSource)
                        && string.Equals(oldSource, b.SourceSheetId, StringComparison.Ordinal);
                    if (!retained && (pastedIds == null || !pastedIds.Contains(b.Id)) && project.FindSheetById(b.SourceSheetId) == null)
                    { error = L.T("新选源 Sheet.Id 不存在：", "Source pattern ID not found: ") + b.SourceSheetId; return false; }
                }
                foreach (SvBatchMappingData batch in l.Batches)
                {
                    if (batch == null || string.IsNullOrEmpty(batch.SourceSheetId)) continue;
                    string oldSource;
                    bool retained = oldBatchSources.TryGetValue(batch.Id, out oldSource)
                        && string.Equals(oldSource, batch.SourceSheetId, StringComparison.Ordinal);
                    if (!retained && (pastedIds == null || !pastedIds.Contains(batch.Id)) && project.FindSheetById(batch.SourceSheetId) == null)
                    { error = L.T("批量条的新选源图案不存在：", "The batch mapping's source pattern could not be found: ") + batch.SourceSheetId; return false; }
                }
            }

            // 现有子组可跟随已删除的源。新建和移动须引用此刻仍存在的图案。
            Dictionary<string, string> oldGroupSources = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (SvMappingGroupData group in target.SvMappingGroups)
                if (group != null && !string.IsNullOrEmpty(group.Id)) oldGroupSources[group.Id] = group.SourceSheetId;
            foreach (KeyValuePair<string, string> batch in oldBatchSources)
                if (!oldGroupSources.ContainsKey(batch.Key)) oldGroupSources.Add(batch.Key, batch.Value);
            foreach (SvMappingGroupData group in work.SvMappingGroups)
            {
                if (group == null || string.IsNullOrEmpty(group.Id) || string.IsNullOrEmpty(group.SourceSheetId))
                    continue;
                string oldSource;
                bool retained = oldGroupSources.TryGetValue(group.Id, out oldSource)
                    && string.Equals(oldSource, group.SourceSheetId, StringComparison.Ordinal);
                if (!retained && (pastedIds == null || !pastedIds.Contains(group.Id)) && project.FindSheetById(group.SourceSheetId) == null)
                { error = L.T("映射子组的目标源图案不存在：", "Source pattern for the mapping subgroup not found: ") + group.SourceSheetId; return false; }
            }
            return TryCommit(project, work, true, out applied, out error);
        }

        static void RememberSource(SvBarData bar, Dictionary<string, string> oldSources,
            HashSet<string> duplicateBars)
        {
            if (bar == null || string.IsNullOrEmpty(bar.Id)) return;
            if (oldSources.ContainsKey(bar.Id)) duplicateBars.Add(bar.Id);
            else oldSources.Add(bar.Id, bar.SourceSheetId);
        }

        /// <summary>
        /// 仅旧数据兼容，生产编辑单一路径：深拷贝 candidate 的 SvLayers 到 work。
        /// 仅当旧 target 同 bar.Id 的旧 RuleOverride 为 null 且实际编辑字段变化时，
        /// 才把旧层 effective materialize 为显式；未触碰旧 null bar 保持 null。
        /// 新 bar 必须显式 RuleOverride；旧 bar Id/旧 layer Id 重复或歧义时拒绝，不取首个。
        /// 不改 target/candidate/layer.DefaultRule/保存格式/未知 raw。
        /// </summary>
        static bool TryMaterializeLegacyRules(BeatmapDoc target, BeatmapDoc candidate, ISet<string> pastedIds,
            out BeatmapDoc work, out string error)
        {
            error = "";
            work = null;

            Dictionary<string, SvLayerData> oldLayers =
                new Dictionary<string, SvLayerData>(StringComparer.Ordinal);
            Dictionary<string, SvBarData> oldBars =
                new Dictionary<string, SvBarData>(StringComparer.Ordinal);
            foreach (SvLayerData oldLayer in target.SvLayers)
            {
                if (oldLayer == null)
                { error = L.T("旧图层为 null，无法确定规则", "Missing original layer; cannot determine the rule"); return false; }
                if (string.IsNullOrEmpty(oldLayer.Id))
                { error = L.T("旧图层 Id 为空，无法确定规则", "Empty original layer ID; cannot determine the rule"); return false; }
                if (oldLayers.ContainsKey(oldLayer.Id))
                { error = L.T("旧图层 Id 重复，无法确定规则：", "Duplicate original layer ID: ") + oldLayer.Id; return false; }
                oldLayers.Add(oldLayer.Id, oldLayer);
                foreach (SvBarData oldBar in oldLayer.Bars)
                {
                    if (!TryIndexOldBar(oldBar, oldBars))
                    { error = L.T("旧长条 Id 重复，无法确定规则：", "Duplicate original mapping ID: ") + oldBar.Id; return false; }
                }
                foreach (SvBatchMappingData batch in oldLayer.Batches)
                    if (batch != null)
                        foreach (SvBarData member in batch.Members)
                            if (!TryIndexOldBar(member, oldBars))
                            { error = L.T("旧长条 Id 重复，无法确定规则：", "Duplicate original mapping ID: ") + member.Id; return false; }
            }

            work = candidate.Clone(candidate.Name);
            foreach (SvLayerData layer in work.SvLayers)
            {
                if (layer == null) continue;
                foreach (SvBarData bar in layer.Bars)
                {
                    if (bar == null) continue;
                    SvBarData oldBar;
                    if (!oldBars.TryGetValue(bar.Id, out oldBar))
                    {
                        // 新长条必须由 04A/AddBar 入口显式给出规则，且初始规则固定为② KeepBase。
                        if (!bar.RuleOverride.HasValue || (bar.RuleOverride.Value != SvRuleKind.KeepBase
                            && (pastedIds == null || !pastedIds.Contains(bar.Id))))
                        { error = L.T("新长条初始规则必须为② KeepBase", "New mappings must start with rule 2 (Keep Base Speed)"); return false; }
                        continue;
                    }

                    if (bar.RuleOverride.HasValue) continue; // 显式规则保持
                    if (oldBar.RuleOverride.HasValue)
                    {
                        // 旧显式规则也保留，避免候选错误的 null 丢失旧显式语义。
                        bar.RuleOverride = oldBar.RuleOverride.Value;
                        continue;
                    }
                    // 未触碰旧 null bar 不 materialize，保持旧 golden/旧继承语义。
                    if (!BarEditFieldsChanged(oldBar, bar)) continue;

                    SvLayerData oldLayer;
                    if (string.IsNullOrEmpty(oldBar.LayerId)
                        || !oldLayers.TryGetValue(oldBar.LayerId, out oldLayer))
                    { error = L.T("旧长条所在图层不存在，无法确定规则", "Original layer not found; cannot determine the rule"); return false; }
                    // 跨层移动仍使用旧 bar 所在旧 layer 的默认规则，不是目标层默认。
                    bar.RuleOverride = oldLayer.DefaultRule;
                }
            }
            return true;
        }

        static bool TryIndexOldBar(SvBarData bar, Dictionary<string, SvBarData> oldBars)
        {
            if (bar == null || string.IsNullOrEmpty(bar.Id)) return true;
            if (oldBars.ContainsKey(bar.Id)) return false;
            oldBars.Add(bar.Id, bar);
            return true;
        }

        /// <summary>比较真正参与编辑的 bar 字段；RuleOverride null 不参与（旧继承不算编辑）。</summary>
        static bool BarEditFieldsChanged(SvBarData oldBar, SvBarData newBar)
        {
            if (oldBar == null || newBar == null) return oldBar != newBar;
            if (!string.Equals(oldBar.LayerId, newBar.LayerId, StringComparison.Ordinal)) return true;
            if (!string.Equals(oldBar.SourceSheetId, newBar.SourceSheetId, StringComparison.Ordinal)) return true;
            if (oldBar.StartMs != newBar.StartMs) return true;
            if (oldBar.EndMs != newBar.EndMs) return true;
            if (oldBar.Detached != newBar.Detached) return true;
            return !SnapshotContentEquals(oldBar.Snapshot, newBar.Snapshot);
        }

        /// <summary>比较 Snapshot 内容（BaseSpeed/Segments）；null 表示无快照。</summary>
        static bool SnapshotContentEquals(SvDetachedSnapshot a, SvDetachedSnapshot b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null) return false;
            if (!a.BaseSpeed.Equals(b.BaseSpeed)) return false;
            if (a.SegmentCount != b.SegmentCount) return false;
            IList<SvSegmentData> ase = a.Segments;
            IList<SvSegmentData> bse = b.Segments;
            for (int i = 0; i < ase.Count; i++)
            {
                SvSegmentData x = ase[i];
                SvSegmentData y = bse[i];
                if (x == null || y == null)
                {
                    if (x != y) return false;
                    continue;
                }
                if (!x.Ratio.Equals(y.Ratio)) return false;
                if (!x.Sv.Equals(y.Sv)) return false;
                if (x.Kind != y.Kind) return false;
                if (x.Order != y.Order) return false;
            }
            return true;
        }

        /// <summary>仅由 TryCommitForEdit 调用的内部替换实现；不得从外部 API 绕过编辑唯一路径。</summary>
        private static bool TryCommit(Doc project, BeatmapDoc candidate, bool replaceExistingId,
            out BeatmapDoc applied, out string error)
        {
            applied = null;
            error = "";
            if (project == null) { error = L.T("项目为空", "Missing project"); return false; }
            if (candidate == null) { error = L.T("候选文档为空", "Missing replacement document"); return false; }
            if (candidate.SvUnsupported) { error = L.T("未知 bmpsv 版本，只读", "Unknown bmpsv version (read-only)"); return false; }
            if (string.IsNullOrEmpty(candidate.Id)) { error = L.T("BeatmapDoc.Id 不能为空", "Beatmap ID cannot be empty"); return false; }
            if (!replaceExistingId && project.FindBeatmapById(candidate.Id) != null)
            { error = L.T("BeatmapDoc.Id 已存在：", "Beatmap ID already exists: ") + candidate.Id; return false; }
            if (candidate.SvLayers == null) { error = L.T("候选 SvLayers 为空", "Missing SV layers in the replacement"); return false; }
            List<SvFilterData> orderedFilters;
            if (!SvFilterData.TryOrder(candidate.SvFilters, out orderedFilters, out error)) return false;

            SvModelValidation mv = SvDocumentValidation.Validate(candidate.SvLayers);
            SvDocumentValidation.ValidateMappingGroups(candidate.SvLayers, candidate.SvMappingGroups, mv);
            if (!mv.IsValid) { error = string.Join("; ", ToArray(mv.Errors)); return false; }

            HashSet<string> layerIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SvLayerData layer in candidate.SvLayers)
            {
                if (layer == null) { error = L.T("图层为 null", "Missing layer"); return false; }
                if (!layerIds.Add(layer.Id)) { error = L.T("图层 Id 重复：", "Duplicate layer ID: ") + layer.Id; return false; }
                List<SvBarData> bars = new List<SvBarData>();
                foreach (SvBarData bar in layer.Bars)
                {
                    if (bar == null) { error = L.T("长条为 null", "Missing mapping"); return false; }
                    bars.Add(bar);
                    // 源缺失是合法“尸体”状态（CR-060/066），不因既有缺源拒绝整份候选；
                    // 新选源存在性由 UI/候选入口校验，避免给已有文档擅自增加只读限制。
                }
                bars.Sort(delegate(SvBarData a, SvBarData b) { return a.StartMs.CompareTo(b.StartMs); });
                for (int i = 1; i < bars.Count; i++)
                    if (bars[i].StartMs < bars[i - 1].EndMs)
                    { error = L.T("同层长条重叠：", "Overlapping mappings on the same layer: ") + bars[i - 1].Id + " / " + bars[i].Id; return false; }
            }

            applied = candidate.Clone(candidate.Name);
            applied.Id = candidate.Id;
            applied.SvFilters = orderedFilters;
            return true;
        }

        static string[] ToArray(System.Collections.IEnumerable e)
        {
            List<string> list = new List<string>();
            foreach (object o in e) list.Add(o == null ? "" : o.ToString());
            return list.ToArray();
        }
    }
}
