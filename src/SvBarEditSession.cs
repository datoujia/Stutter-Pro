using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    /// <summary>
    /// 04A 生产编辑宿主契约：由 MainForm 适配层实现（04B 轨道只通过本接口提交/撤销）。
    /// Session 固定 project + BeatmapDoc.Id；每次操作/提交读取 provider 当前目标并核对基线，
    /// 防止切页签/切项目/外部编辑后把 draft 投到错误文档。
    /// </summary>
    internal interface ISvBarEditProvider
    {
        Doc Project { get; }
        BeatmapDoc CurrentBeatmap { get; }
        bool TryCommit(BeatmapDoc candidate, out string error);
        bool TryUndo();
    }

    /// <summary>
    /// S1.1-04A：已有 bar/显式新 bar 的小步编辑会话。
    /// 支持 AddBar（显式初始规则）、ChangeBarTimes、ChangeSource、MoveBarToLayer、DeleteBar、
    /// TryChangeBarRule（每 bar 独立规则，CR-077）、SetBaseVisible、RenameLayer、MoveLayerTo。
    /// 既有 null RuleOverride 的旧 bar 在编辑前 materialize 旧 layer.DefaultRule（CR-077 兼容），
    /// 但本类不强制未触碰旧 bar 改为②、不修改 layer.DefaultRule。
    /// 候选只构造谱面编辑数据（不 clone 视角/路径/音频等字段）；提交交给 provider
    /// （生产为 MainForm.TryCommitBeatmapEdit），本类不维护 Undo 栈、不直接写 target/Sheet。
    /// </summary>
    internal sealed partial class SvBarEditSession
    {
        readonly Doc _project;
        readonly string _targetId;
        readonly BeatmapDoc _target; // 同 Id 重建也不能接收旧 draft/Undo。
        readonly HashSet<string> _selectedSourceBars = new HashSet<string>(StringComparer.Ordinal);
        readonly ISvBarEditProvider _provider;
        readonly List<SvLayerData> _layers;   // 候选 layers 的深拷贝，构造后不再引用 target 对象
        readonly List<SvMappingGroupData> _mappingGroups;
        bool _baseVisible;                    // 候选 SvBaseVisible；构造时读 _target，不直接写 target
        ulong _baselineRevision;
        bool _changed;
        bool _committed;
        string _initError;

        public SvBarEditSession(Doc project, string targetBeatmapId, ISvBarEditProvider provider)
        {
            _project = project;
            _targetId = targetBeatmapId == null ? "" : targetBeatmapId;
            _provider = provider;
            _layers = new List<SvLayerData>();
            _mappingGroups = new List<SvMappingGroupData>();

            BeatmapDoc target = FindTarget();
            _target = target;
            if (project == null) _initError = L.T("项目为空", "Open a project first.");
            else if (string.IsNullOrEmpty(_targetId)) _initError = L.T("目标 BeatmapDoc.Id 为空", "The target beatmap ID is missing.");
            else if (target == null) _initError = L.T("目标谱面不存在", "The target beatmap could not be found.");
            else
            {
                _layers = CloneLayers(target.SvLayers);
                _mappingGroups = SvMappingGroupData.CloneList(target.SvMappingGroups);
                _baseVisible = target.SvBaseVisible;
                _baselineRevision = ComputeRevision(target);
            }
        }

        public string TargetBeatmapId { get { return _targetId; } }
        public bool HasChanges { get { return _changed; } }
        public bool IsCommitted { get { return _committed; } }
        public bool BaseVisible { get { return _baseVisible; } }

        /// <summary>移动/改长既有 bar；把旧 null RuleOverride materialize 成编辑前 effective，保留其余字段。</summary>
        public bool ChangeBarTimes(string barId, double startMs, double endMs, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(barId)) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return false; }
            if (!IsFinite(startMs) || !IsFinite(endMs) || startMs < 0 || endMs <= startMs)
            {
                error = L.T("长条时间必须为有限值且 0 <= StartMs < EndMs", "The SV bar needs finite times with 0 ≤ start < end.");
                return false;
            }

            SvLayerData layer;
            SvBarData found = FindBarUnique(barId, out layer, out error);
            if (found == null) return false;
            SvBarData changed = MaterializeForEdit(found, layer);
            changed.StartMs = startMs;
            changed.EndMs = endMs;
            if (!ReplaceBar(changed, out error)) return false;
            _changed = true;
            return true;
        }

        /// <summary>
        /// 修改既有 bar 的覆盖规则（CR-077）：规则是 bar 自身属性，只写候选 RuleOverride。
        /// 旧 null override 只按旧 layer.DefaultRule 解释（materialize 旧 effective），不改
        /// layer.DefaultRule；同实际 effective 时 changed=false 且不构造/不写候选；不同才 clone
        /// bar 并置新规则，保留 times/source/layer/detached/snapshot/其他 bars。不自动脱离/换源/
        /// 改时间/换层，不校验源状态或可见性，不改 provider/Undo/保存格式。
        /// </summary>
        public bool TryChangeBarRule(string barId, SvRuleKind rule, out bool changed, out string error)
        {
            changed = false;
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(barId)) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return false; }
            if (!Enum.IsDefined(typeof(SvRuleKind), rule))
            {
                error = L.T("规则不是已定义的 SvRuleKind 值：", "Unrecognized SV rule: ") + ((int)rule).ToString(CultureInfo.InvariantCulture);
                return false;
            }

            SvLayerData layer;
            SvBarData found = FindBarUnique(barId, out layer, out error);
            if (found == null) return false;

            SvRuleKind oldEffective = EffectiveRule(found, layer);
            if (oldEffective == rule) return true; // 同实际 effective：无变化、不写候选

            SvBarData candidate = MaterializeForEdit(found, layer);
            candidate.RuleOverride = rule;
            if (!ReplaceBar(candidate, out error)) return false;
            _changed = true;
            changed = true;
            return true;
        }

        /// <summary>选源/换源既有 bar；先 materialize 旧 effective，换源时退出旧源的映射组。
        /// 新源必须存在于 project；Empty 主表也允许（CR-065 空壳）。</summary>
        public bool ChangeSource(string barId, string sourceSheetId, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(barId)) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return false; }
            if (string.IsNullOrEmpty(sourceSheetId)) { error = L.T("源图案 Id 为空", "Source pattern ID is missing."); return false; }
            if (_project == null || _project.FindSheetById(sourceSheetId) == null)
            {
                error = L.T("源图案不存在（新选源必须在项目中；Empty 源允许）", "Choose a source pattern from this project. Empty patterns are allowed.");
                return false;
            }
            if (!CheckSelectedSource(sourceSheetId, out error)) return false;

            SvLayerData layer;
            SvBarData found = FindBarUnique(barId, out layer, out error);
            if (found == null) return false;
            SvBarData changed = MaterializeForEdit(found, layer);
            changed.SourceSheetId = sourceSheetId;
            if (!found.Detached && !string.Equals(found.SourceSheetId, sourceSheetId, StringComparison.Ordinal))
                changed.MappingGroupId = "";
            if (!ReplaceBar(changed, out error)) return false;
            _selectedSourceBars.Add(barId);
            _changed = true;
            return true;
        }

        /// <summary>
        /// T287：生产新建空层（仅此片最小 API）。只改候选 SvLayers；Guid、Visible=true、Bars空；
        /// 不继承旧 layer.DefaultRule（新条仍由 AddBar 显式 KeepBase）；不自动在 base/空白造层。
        /// </summary>
        public bool AddLayer(string name, out string layerId, out string error)
        {
            layerId = "";
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            string n = (name ?? "").Trim();
            if (string.IsNullOrEmpty(n)) n = L.T("SV 图层", "SV Layer");
            int order = _layers.Count;
            SvLayerData layer = new SvLayerData(Guid.NewGuid().ToString("N"), n, order, true, SvRuleKind.KeepBase);
            _layers.Add(layer);
            layerId = layer.Id;
            _changed = true;
            return true;
        }

        /// <summary>
        /// S1.1-05：在候选图层列表中把用户图层移动一格。direction=-1 左、+1 右；
        /// 仅重排候选列表与该层 Order，不碰任何 bar/source/rule/snapshot；不自动提交。
        /// base/fixed（UI base 轨）不在 SvLayers 中，显式拒绝。
        /// </summary>
        public bool MoveLayerOne(string layerId, int direction, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(layerId)) { error = L.T("layer.Id 为空", "Layer ID is missing."); return false; }
            if (IsFixedLayerId(layerId))
            {
                error = L.T("基础/固定图层不可移动", "Base and fixed layers cannot be moved.");
                return false;
            }
            if (direction != -1 && direction != 1)
            {
                error = L.T("direction 必须为 -1（左）或 +1（右）", "Move left (-1) or right (+1).");
                return false;
            }

            var tracks = SvLayerTrack.Collect(_layers);
            int index = tracks.FindIndex(track => track.Id == layerId);
            if (index < 0) { error = L.T("layer.Id 不存在：", "Layer could not be found: ") + layerId; return false; }
            int targetIndex = index + direction;
            if (targetIndex < 0) { error = L.T("图层已在最左，无法左移", "The layer is already at the left edge."); return false; }
            if (targetIndex >= tracks.Count) { error = L.T("图层已在最右，无法右移", "The layer is already at the right edge."); return false; }
            bool changed;
            return MoveLayerTracks(new[] { layerId }, targetIndex, out changed, out error);
        }

        /// <summary>
        /// S1.1-05：切换用户图层可见性。只改候选 layer.Visible，保留 bars/source/rule/snapshot；
        /// 同状态拒绝，不自动提交；base/fixed 显式拒绝。
        /// </summary>
        public bool SetLayerVisible(string layerId, bool visible, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(layerId)) { error = L.T("layer.Id 为空", "Layer ID is missing."); return false; }
            if (IsFixedLayerId(layerId))
            {
                error = L.T("基础/固定图层不可切换可见性", "Visibility is fixed for base and fixed layers.");
                return false;
            }

            SvLayerData layer = FindLayerUnique(layerId, out error);
            if (layer == null) return false;
            if (layer.Visible == visible)
            {
                error = L.T("图层可见状态未变化", "Layer visibility is unchanged.");
                return false;
            }
            layer.Visible = visible;
            _changed = true;
            return true;
        }

        /// <summary>
        /// 候选设置原谱 base 轨可见性（CR-095）；同值返回 true+changed=false 且不写候选。
        /// 只改候选 _baseVisible，不改 target/SvLayers；TryCommit 候选带该 flag。
        /// </summary>
        public bool SetBaseVisible(bool visible, out bool changed, out string error)
        {
            changed = false;
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (_baseVisible == visible) return true;
            _baseVisible = visible;
            _changed = true;
            changed = true;
            return true;
        }

        /// <summary>重命名用户图层：trim 后空拒绝；同值 changed=false；仅改 Name。</summary>
        public bool RenameLayer(string layerId, string rawName, out string error)
        {
            bool changed;
            return RenameLayer(layerId, rawName, out changed, out error);
        }

        public bool RenameLayer(string layerId, string rawName, out bool changed, out string error)
        {
            changed = false;
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(layerId)) { error = L.T("layer.Id 为空", "Layer ID is missing."); return false; }
            if (IsFixedLayerId(layerId))
            {
                error = L.T("基础/固定图层不可重命名", "Base and fixed layers cannot be renamed.");
                return false;
            }
            SvLayerData layer = FindLayerUnique(layerId, out error);
            if (layer == null) return false;
            string name = (rawName ?? "").Trim();
            if (name.Length == 0) { error = L.T("图层名称不能为空", "Enter a layer name."); return false; }
            if (string.Equals(layer.Name ?? "", name, StringComparison.Ordinal)) return true;
            layer.Name = name;
            _changed = true;
            changed = true;
            return true;
        }

        /// <summary>把用户图层移动到目标最终索引（0..count-1；越界规范化夹紧）；同位置 no-op。</summary>
        public bool MoveLayerTo(string layerId, int targetIndex, out string error)
        {
            bool changed;
            return MoveLayerTo(layerId, targetIndex, out changed, out error);
        }

        public bool MoveLayerTo(string layerId, int targetIndex, out bool changed, out string error)
        {
            changed = false;
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(layerId)) { error = L.T("layer.Id 为空", "Layer ID is missing."); return false; }
            if (IsFixedLayerId(layerId))
            {
                error = L.T("基础/固定图层不可移动", "Base and fixed layers cannot be moved.");
                return false;
            }
            return MoveLayerTracks(new[] { layerId }, targetIndex, out changed, out error);
        }

        /// <summary>
        /// S1.1-05：仅删除空用户图层。Bars.Count 必须为 0；非空拒绝，base/fixed 拒绝；
        /// 删除后重排剩余层 Order，不回收站/不间接丢 bar；不自动提交。
        /// </summary>
        public bool DeleteEmptyLayer(string layerId, out string error)
        {
            return DeleteLayer(layerId, true, out error);
        }

        internal bool DeleteLayer(string layerId, out string error)
        {
            return DeleteLayer(layerId, false, out error);
        }

        bool DeleteLayer(string layerId, bool requireEmpty, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(layerId)) { error = L.T("layer.Id 为空", "Layer ID is missing."); return false; }
            if (IsFixedLayerId(layerId))
            {
                error = L.T("基础/固定图层不可删除", "Base and fixed layers cannot be deleted.");
                return false;
            }

            SvLayerData layer = FindLayerUnique(layerId, out error);
            if (layer == null) return false;
            if (layer.TrackGroupId.Length != 0) { error = L.T("请先展开图层组", "Expand the layer group first."); return false; }
            int barCount = layer.MappingItemCount;
            if (requireEmpty && barCount > 0)
            {
                error = L.T("图层非空，不能删除（bar 数：", "Remove the SV bars before deleting this layer (bar count: ") + barCount + L.T("）", ")");
                return false;
            }
            _layers.Remove(layer);
            ReindexLayerOrders();
            _changed = true;
            return true;
        }

        static bool IsFixedLayerId(string layerId)
        {
            // base 是 BP 的 osu 原始数据轨，不属于 SvLayers；仍显式给出固定层错误，
            // 避免 UI 把 base trackId 当成普通用户图层。
            return string.Equals(layerId, "base", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>候选列表顺序是图层优先级；Order 必须与列表索引同步（0 起）。</summary>
        void ReindexLayerOrders()
        {
            int order = 0;
            for (int i = 0; i < _layers.Count; i++)
            {
                SvLayerData layer = _layers[i];
                if (layer == null) continue;
                layer.Order = order;
                order++;
            }
        }

        /// <summary>
        /// S1.1-05/CR-013/050/051/067：把当前联动 bar 转为 Detached，并把当前源主表片段保存为
        /// 自身快照。只改候选 bar 的 Detached/Snapshot；不提交、不新增 provider/Undo/保存格式。
        /// 仅接受 source state==Ok、Fragment.Status==Ok、有效 Segments 非空、ΣRatio≈1、
        /// 逐段 ratio/sv 有限>0、BaseSpeed 有限>0；空/Invalid/Missing/MapCycle/Empty 拒绝，不伪造。
        /// </summary>
        public bool DetachPreservingCurrentResult(string barId, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(barId)) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return false; }

            SvLayerData layer;
            SvBarData bar = FindBarUnique(barId, out layer, out error);
            if (bar == null) return false;
            if (bar.Detached)
            {
                error = L.T("长条已处于脱离状态，不能重复脱离", "The SV bar is already detached.");
                return false;
            }
            if (layer == null || !layer.Visible)
            {
                error = L.T("所属图层已隐藏，不能脱离保留当前结果", "Show the layer before detaching the SV bar.");
                return false;
            }

            SvDetachedSnapshot snapshot;
            if (!TryCaptureDetachedPattern(target, bar.SourceSheetId, out snapshot, out error)) return false;
            SvBarData changed = MaterializeForEdit(bar, layer);
            changed.Detached = true;
            changed.MappingGroupId = "";
            changed.Snapshot = snapshot;
            if (!ReplaceBar(changed, out error)) return false;
            _changed = true;
            return true;
        }

        bool TryCaptureDetachedPattern(BeatmapDoc target, string sourceId, out SvDetachedSnapshot snapshot, out string error)
        {
            snapshot = null;
            error = "";
            SourcePatternOption option = SourcePatternCatalog.Find(_project, target, sourceId);
            if (option == null)
            {
                error = L.T("源图案不存在，无法脱离保留当前结果", "Could not detach: the source pattern is missing.");
                return false;
            }
            if (option.State == SourcePatternState.Missing)
            {
                error = L.T("源图案已删除，无法脱离保留当前结果", "Could not detach: the source pattern was deleted.");
                return false;
            }
            if (option.State == SourcePatternState.Empty)
            {
                error = L.T("源图案为空，无法脱离保留当前结果", "Could not detach: the source pattern is empty.");
                return false;
            }
            if (option.State == SourcePatternState.Invalid)
            {
                error = L.T("源图案计算缺陷，无法脱离保留当前结果：", "Could not detach: the source pattern failed to calculate. ") + option.Diagnostic;
                return false;
            }
            if (option.State == SourcePatternState.MapCycle)
            {
                error = L.T("源图案映射循环，无法脱离保留当前结果：", "Could not detach: circular mapping in the source pattern. ") + option.Diagnostic;
                return false;
            }
            if (option.State != SourcePatternState.Ok)
            {
                error = L.T("源图案状态不可脱离：", "The source pattern is unavailable for detachment: ") + option.State;
                return false;
            }

            PatternFragmentSnapshot fragment = option.Fragment;
            if (fragment == null || fragment.Status != PatternFragmentStatus.Ok)
            {
                error = L.T("源图案片段不可用，无法脱离保留当前结果", "Could not detach: source pattern segments are unavailable.");
                return false;
            }
            if (!IsFinite(fragment.BaseSpeed) || fragment.BaseSpeed <= 0)
            {
                error = L.T("源图案基准速度非法，无法脱离保留当前结果", "Could not detach: the source pattern’s base speed is invalid.");
                return false;
            }
            if (fragment.Segments == null || fragment.Segments.Count == 0)
            {
                error = L.T("源图案没有有效段，无法脱离保留当前结果", "Could not detach: the source pattern has no valid segments.");
                return false;
            }

            List<SvSegmentData> segments = new List<SvSegmentData>();
            double sumRatio = 0.0;
            for (int i = 0; i < fragment.Segments.Count; i++)
            {
                PatternFragmentRow row = fragment.Segments[i];
                if (row == null)
                {
                    error = L.T("源图案第 ", "Source pattern segment ") + (i + 1) + L.T(" 段为空，无法脱离保留当前结果", " is missing. Could not detach.");
                    return false;
                }
                if (!IsFinite(row.Ratio) || row.Ratio <= 0)
                {
                    error = L.T("源图案第 ", "Source pattern segment ") + (i + 1) + L.T(" 段 ratio 非法，无法脱离保留当前结果", " has an invalid length ratio. Could not detach.");
                    return false;
                }
                if (!IsFinite(row.Sv) || row.Sv <= 0)
                {
                    error = L.T("源图案第 ", "Source pattern segment ") + (i + 1) + L.T(" 段 SV 非法，无法脱离保留当前结果", " has an invalid SV. Could not detach.");
                    return false;
                }
                double product = row.Ratio * row.Sv;
                if (!IsFinite(product))
                {
                    error = L.T("源图案第 ", "Source pattern segment ") + (i + 1) + L.T(" 段值溢出，无法脱离保留当前结果", " has a value outside the supported range. Could not detach.");
                    return false;
                }
                RowKind kind;
                if (!TryMapFragmentKind(row.Kind, out kind))
                {
                    error = L.T("源图案第 ", "Source pattern segment ") + (i + 1) + L.T(" 段类型非法，无法脱离保留当前结果", " has an invalid type. Could not detach.");
                    return false;
                }
                sumRatio += row.Ratio;
                if (!IsFinite(sumRatio))
                {
                    error = L.T("源图案段占比累计溢出，无法脱离保留当前结果", "Could not detach: the source pattern’s combined length ratios are out of range.");
                    return false;
                }
                segments.Add(new SvSegmentData(row.Ratio, row.Sv, kind, row.Order));
            }
            if (Math.Abs(sumRatio - 1.0) > SvDetachedSnapshot.RatioSumTolerance)
            {
                error = L.T("源图案段占比合计不为 1，无法脱离保留当前结果（当前 ", "Could not detach: the source pattern’s length ratios must sum to 1 (current sum: ") + R(sumRatio) + L.T("）", ")");
                return false;
            }

            snapshot = new SvDetachedSnapshot(fragment.BaseSpeed, segments);
            return true;
        }

        static bool TryMapFragmentKind(PatternFragmentKind kind, out RowKind rowKind)
        {
            switch (kind)
            {
                case PatternFragmentKind.Manual: rowKind = RowKind.Manual; return true;
                case PatternFragmentKind.Auto: rowKind = RowKind.Auto; return true;
                case PatternFragmentKind.Second: rowKind = RowKind.Second; return true;
                default: rowKind = RowKind.Manual; return false;
            }
        }

        /// <summary>
        /// 新建 bar：layer 必须已存在（本片不自动建默认层），规则由调用方显式传入；
        /// CR-077 新条初始规则固定为② KeepBase，传其他规则直接拒绝（已有条改①/③不在本片）。
        /// </summary>
        public bool AddBar(string layerId, string sourceSheetId, double startMs, double endMs,
            SvRuleKind initialRule, out string error)
        {
            return AddBar(layerId, sourceSheetId, "", startMs, endMs, initialRule, out error);
        }

        public bool AddBar(string layerId, string sourceSheetId, string groupId, double startMs, double endMs,
            SvRuleKind initialRule, out string error)
        {
            string barId;
            return AddBar(layerId, sourceSheetId, groupId, startMs, endMs, initialRule, out barId, out error);
        }

        public bool AddBar(string layerId, string sourceSheetId, string groupId, double startMs, double endMs,
            SvRuleKind initialRule, out string barId, out string error)
        {
            barId = "";
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(layerId)) { error = L.T("layer.Id 为空", "Layer ID is missing."); return false; }
            if (string.IsNullOrEmpty(sourceSheetId)) { error = L.T("源图案 Id 为空", "Source pattern ID is missing."); return false; }
            if (!IsFinite(startMs) || !IsFinite(endMs) || startMs < 0 || endMs <= startMs)
            {
                error = L.T("长条时间必须为有限值且 0 <= StartMs < EndMs", "The SV bar needs finite times with 0 ≤ start < end.");
                return false;
            }
            if (initialRule != SvRuleKind.KeepBase)
            { error = L.T("新条初始规则必须为② KeepBase", "A new SV bar must start with rule ② KeepBase."); return false; }
            if (_project == null || _project.FindSheetById(sourceSheetId) == null)
            {
                error = L.T("源图案不存在（新选源必须在项目中；Empty 源允许）", "Choose a source pattern from this project. Empty patterns are allowed.");
                return false;
            }
            if (!CheckSelectedSource(sourceSheetId, out error)) return false;

            SvLayerData layer = FindLayerUnique(layerId, out error);
            if (layer == null) return false;
            SvBarData bar = new SvBarData(Guid.NewGuid().ToString("N"), layer.Id, sourceSheetId,
                startMs, endMs);
            if (!TryAssignMappingGroup(bar, groupId, out error)) return false;
            bar.RuleOverride = SvRuleKind.KeepBase;   // 显式②；绝不继承 layer.DefaultRule
            bar.Detached = false;
            bar.Snapshot = null;
            layer.Bars.Add(bar);
            _selectedSourceBars.Add(bar.Id);
            _changed = true;
            barId = bar.Id;
            return true;
        }

        /// <summary>
        /// 跨层移动既有 bar：先按原层 effective materialize，再改 LayerId；目标层默认不参与、
        /// 不自动脱离/不改规则。目标层必须已存在。
        /// </summary>
        public bool MoveBarToLayer(string barId, string targetLayerId, out string error)
        {
            error = "";
            BeatmapDoc target;
            if (!CanEdit(out target, out error)) return false;
            if (string.IsNullOrEmpty(barId)) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return false; }
            if (string.IsNullOrEmpty(targetLayerId)) { error = L.T("目标 layer.Id 为空", "Target layer ID is missing."); return false; }

            SvLayerData sourceLayer;
            SvBarData found = FindBarUnique(barId, out sourceLayer, out error);
            if (found == null) return false;
            SvLayerData targetLayer = FindLayerUnique(targetLayerId, out error);
            if (targetLayer == null) return false;
            if (object.ReferenceEquals(sourceLayer, targetLayer))
            { error = L.T("目标图层与当前图层相同", "The bar is already on the target layer."); return false; }

            SvBarData moved = MaterializeForEdit(found, sourceLayer);
            moved.LayerId = targetLayer.Id;
            for (int i = 0; i < targetLayer.Bars.Count; i++)
            {
                SvBarData other = targetLayer.Bars[i];
                if (other != null && string.Equals(other.Id, moved.Id, StringComparison.Ordinal))
                { error = L.T("目标图层已存在相同 bar.Id：", "The target layer already contains this SV bar ID: ") + moved.Id; return false; }
            }
            sourceLayer.Bars.Remove(found);
            targetLayer.Bars.Add(moved);
            _changed = true;
            return true;
        }

        /// <summary>删除既有 bar；不删除空 layer（图层生命周期不归本片）。</summary>
        public bool DeleteBar(string barId, out string error)
        {
            return DeleteBars(new[] { barId }, out error);
        }

        /// <summary>
        /// 一次提交候选 SvLayers。提交前核对 provider 当前 project/doc 与基线 revision；
        /// 失败不改变 target/Undo；成功只走 provider 的生产 Undo。
        /// </summary>
        public bool TryCommit(out string error)
        {
            error = "";
            if (_committed) { error = L.T("会话已提交，请重新开始", "The edit was already applied. Start a new edit."); return false; }
            if (!_changed) { error = L.T("没有可提交的修改", "No changes to apply."); return false; }

            BeatmapDoc target;
            if (!CheckProvider(out target, out error)) return false;
            if (target.SvUnsupported) { error = L.T("未知 bmpsv 版本，只读", "This beatmap is read-only because its SV data version is unsupported."); return false; }
            // 仅重验本会话新增/换源且仍存在的条；既有失效源不阻碍无关编辑。
            HashSet<string> checkedSources = new HashSet<string>(StringComparer.Ordinal);
            foreach (SvLayerData layer in _layers)
            {
                if (layer == null) continue;
                foreach (SvBarData bar in layer.Bars)
                    if (bar != null && _selectedSourceBars.Contains(bar.Id)
                        && checkedSources.Add(bar.SourceSheetId)
                        && !CheckSelectedSource(bar.SourceSheetId, out error)) return false;
                foreach (SvBatchMappingData batch in layer.Batches)
                    if (batch != null && _selectedSourceBatches.Contains(batch.Id)
                        && checkedSources.Add(batch.SourceSheetId)
                        && !CheckSelectedSource(batch.SourceSheetId, out error)) return false;
            }

            // 只构造谱面编辑数据候选；不 clone target 的视角/路径/音频等字段。
            BeatmapDoc candidate = new BeatmapDoc(target.Name);
            candidate.Id = target.Id;
            candidate.SvLayers = CloneLayers(_layers);
            candidate.SvMappingGroups = SvMappingGroupData.CloneList(_mappingGroups);
            candidate.SvFilters = new List<SvFilterData>(target.SvFilters);
            candidate.SvBaseVisible = _baseVisible;
            candidate.SvUnsupported = false;

            bool ok = _provider.TryCommit(candidate, out error);
            if (!ok) return false;

            _committed = true;
            _changed = false;
            BeatmapDoc after = _provider.CurrentBeatmap;
            if (after != null && string.Equals(after.Id, _targetId, StringComparison.Ordinal))
                _baselineRevision = ComputeRevision(after);
            return true;
        }

        /// <summary>
        /// 仅核绑定身份/只读状态；允许同一会话连续 Undo，不要求旧编辑 revision。
        /// draft 保留原基线，后续编辑/提交仍检查 revision，防止覆盖撤销结果。
        /// </summary>
        public bool TryUndo()
        {
            BeatmapDoc target;
            string error;
            return CheckTargetIdentity(out target, out error) && _provider.TryUndo();
        }

        // ------------------------------------------------------------------
        // 内部：目标/基线校验
        // ------------------------------------------------------------------
        bool CanEdit(out BeatmapDoc target, out string error)
        {
            target = null;
            if (_committed) { error = L.T("会话已提交，请重新开始", "The edit was already applied. Start a new edit."); return false; }
            if (!string.IsNullOrEmpty(_initError)) { error = _initError; return false; }
            return CheckProvider(out target, out error);
        }

        bool CheckProvider(out BeatmapDoc target, out string error)
        {
            if (!CheckTargetIdentity(out target, out error)) return false;
            if (ComputeRevision(target) != _baselineRevision)
            { error = L.T("编辑基线已过期（谱面数据已被修改），请重新开始", "The beatmap changed during editing. Start a new edit."); return false; }
            return true;
        }

        bool CheckTargetIdentity(out BeatmapDoc target, out string error)
        {
            target = null;
            error = "";
            if (_provider == null) { error = L.T("编辑 provider 为空", "The edit context is missing."); return false; }
            Doc currentProject = _provider.Project;
            if (!object.ReferenceEquals(currentProject, _project))
            { error = L.T("当前项目已切换，编辑基线已过期", "The active project changed. Start a new edit."); return false; }

            BeatmapDoc current = _provider.CurrentBeatmap;
            if (current == null) { error = L.T("当前谱面页签无文档", "The current tab has no beatmap."); return false; }
            if (!string.Equals(current.Id, _targetId, StringComparison.Ordinal))
            { error = L.T("当前谱面页签已切换，编辑基线已过期", "The active beatmap tab changed. Start a new edit."); return false; }

            BeatmapDoc inProject = FindTarget();
            if (inProject == null || !object.ReferenceEquals(inProject, current)
                || !object.ReferenceEquals(current, _target))
            { error = L.T("目标谱面不存在或不唯一", "The target beatmap was not found or has a duplicate ID."); return false; }
            if (CountProjectDocIds(_targetId) != 1)
            { error = L.T("目标谱面 Id 不唯一", "The target beatmap ID is duplicated."); return false; }
            if (current.SvUnsupported)
            { error = L.T("未知 bmpsv 版本，只读", "This beatmap is read-only because its SV data version is unsupported."); return false; }

            target = current;
            return true;
        }

        bool CheckSelectedSource(string sourceSheetId, out string error)
        {
            error = "";
            SourcePatternOption option = SourcePatternCatalog.Find(_project, sourceSheetId);
            if (option == null || option.State == SourcePatternState.Missing)
            { error = L.T("新选源图案不存在：", "The selected source pattern could not be found: ") + sourceSheetId; return false; }
            if (option.State == SourcePatternState.Ok || option.State == SourcePatternState.Empty) return true;
            error = L.T("源图案计算缺陷（", "The source pattern failed to calculate (") + option.State + L.T("）：", "): ") + option.Diagnostic;
            return false;
        }

        BeatmapDoc FindTarget()
        {
            if (_project == null || string.IsNullOrEmpty(_targetId)) return null;
            return _project.FindBeatmapById(_targetId);
        }

        int CountProjectDocIds(string id)
        {
            if (_project == null || _project.Beatmaps == null) return 0;
            int n = 0;
            foreach (BeatmapDoc b in _project.Beatmaps)
                if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) n++;
            return n;
        }

        // ------------------------------------------------------------------
        // 内部：候选 bars
        // ------------------------------------------------------------------
        SvBarData FindBarUnique(string barId, out SvLayerData containingLayer, out string error)
        {
            error = "";
            containingLayer = null;
            if (string.IsNullOrEmpty(barId)) { error = L.T("bar.Id 为空", "SV bar ID is missing."); return null; }
            SvBarData found = null;
            for (int li = 0; li < _layers.Count; li++)
            {
                SvLayerData layer = _layers[li];
                if (layer == null || layer.Bars == null) continue;
                for (int bi = 0; bi < layer.Bars.Count; bi++)
                {
                    SvBarData bar = layer.Bars[bi];
                    if (bar == null || !string.Equals(bar.Id, barId, StringComparison.Ordinal)) continue;
                    if (found != null) { error = L.T("bar.Id 在候选图层中不唯一：", "SV bar ID is duplicated across the selected layers: ") + barId; return null; }
                    found = bar;
                    containingLayer = layer;
                }
            }
            if (found == null) error = L.T("bar.Id 不存在：", "SV bar could not be found:") + barId;
            return found;
        }

        SvLayerData FindLayerUnique(string layerId, out string error)
        {
            error = "";
            SvLayerData found = null;
            for (int i = 0; i < _layers.Count; i++)
            {
                SvLayerData layer = _layers[i];
                if (layer == null || !string.Equals(layer.Id, layerId, StringComparison.Ordinal)) continue;
                if (found != null) { error = L.T("layer.Id 在候选图层中不唯一：", "Layer ID is duplicated across the selected layers:") + layerId; return null; }
                found = layer;
            }
            if (found == null) error = L.T("layer.Id 不存在：", "Layer could not be found: ") + layerId;
            return found;
        }

        /// <summary>旧 null override 在编辑前写成编辑前 effective（旧 layer.DefaultRule）。</summary>
        static SvBarData MaterializeForEdit(SvBarData bar, SvLayerData layer)
        {
            SvBarData changed = bar.Clone();
            if (!changed.RuleOverride.HasValue)
                changed.RuleOverride = EffectiveRule(bar, layer);
            return changed;
        }

        /// <summary>只读 effective：显式栏优先，否则旧层默认；不修改任何对象。</summary>
        static SvRuleKind EffectiveRule(SvBarData bar, SvLayerData layer)
        {
            if (bar != null && bar.RuleOverride.HasValue) return bar.RuleOverride.Value;
            if (layer != null) return layer.DefaultRule;
            return SvRuleKind.Restore;
        }

        bool ReplaceBar(SvBarData changed, out string error)
        {
            error = "";
            for (int li = 0; li < _layers.Count; li++)
            {
                SvLayerData layer = _layers[li];
                if (layer == null || layer.Bars == null) continue;
                for (int bi = 0; bi < layer.Bars.Count; bi++)
                {
                    SvBarData bar = layer.Bars[bi];
                    if (bar == null || !string.Equals(bar.Id, changed.Id, StringComparison.Ordinal)) continue;
                    layer.Bars[bi] = changed;
                    return true;
                }
            }
            error = L.T("bar.Id 不存在：", "SV bar could not be found:") + (changed == null ? "" : changed.Id);
            return false;
        }

        static List<SvLayerData> CloneLayers(List<SvLayerData> source)
        {
            List<SvLayerData> list = new List<SvLayerData>();
            if (source == null) return list;
            foreach (SvLayerData layer in source)
                list.Add(layer == null ? null : layer.Clone());
            return list;
        }

        static bool IsFinite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        // ------------------------------------------------------------------
        // 基线 revision：只对谱面编辑数据做稳定内容哈希，不引入持久化字段
        // ------------------------------------------------------------------
        internal static ulong ComputeRevision(BeatmapDoc target)
        {
            RevisionHash h = new RevisionHash();
            h.Add("baseVisible:" + (target.SvBaseVisible ? "1" : "0"));
            foreach (SvMappingGroupData group in target.SvMappingGroups)
            {
                if (group == null) { h.Add("group:null"); continue; }
                h.Add("group:" + group.Id);
                h.Add("owner:" + group.SourceSheetId);
                h.Add("name:" + group.Name);
            }
            List<SvLayerData> layers = target.SvLayers;
            h.Add("layers:" + (layers == null ? 0 : layers.Count).ToString(CultureInfo.InvariantCulture));
            if (layers != null)
            {
                for (int li = 0; li < layers.Count; li++)
                {
                    SvLayerData layer = layers[li];
                    if (layer == null) { h.Add("layer:null"); continue; }
                    h.Add("L:" + (layer.Id == null ? "" : layer.Id));
                    h.Add("n:" + (layer.Name == null ? "" : layer.Name));
                    if (layer.TrackGroupId.Length != 0)
                    {
                        h.Add("trackGroup:" + layer.TrackGroupId);
                        h.Add(layer.TrackGroupName);
                    }
                    h.Add("o:" + layer.Order.ToString(CultureInfo.InvariantCulture));
                    h.Add("v:" + (layer.Visible ? "1" : "0"));
                    h.Add("r:" + ((int)layer.DefaultRule).ToString(CultureInfo.InvariantCulture));
                    foreach (SvBatchMappingData batch in layer.Batches)
                    {
                        if (batch == null) { h.Add("batch:null"); continue; }
                        h.Add("batch:" + batch.Id);
                        h.Add("batchName:" + batch.Name);
                        h.Add("batchSource:" + batch.SourceSheetId);
                        h.Add("batchGroup:" + batch.MappingGroupId);
                        h.Add("batchStart:" + R(batch.StartMs));
                        h.Add("batchEnd:" + R(batch.EndMs));
                        h.Add("batchEye:" + (batch.Participates ? "1" : "0"));
                        AddBatchSettingsRevision(h, batch.Settings);
                        if (batch.IsCompound)
                        {
                            h.Add("gradient:" + R(batch.Gradient.Power));
                            h.Add("before:" + (int)batch.Gradient.Before);
                            h.Add("after:" + (int)batch.Gradient.After);
                            foreach (SvGradientKey key in batch.Gradient.Keys)
                            {
                                h.Add("key:" + key.Index);
                                h.Add("pattern:" + key.SourceSheetId);
                            }
                        }
                        h.Add("members:" + batch.Members.Count.ToString(CultureInfo.InvariantCulture));
                        foreach (SvBarData member in batch.Members) AddBarRevision(h, member);
                    }
                    h.Add("bc:" + layer.Bars.Count.ToString(CultureInfo.InvariantCulture));
                    foreach (SvBarData bar in layer.Bars) AddBarRevision(h, bar);
                }
            }
            return h.Value();
        }

        static void AddBarRevision(RevisionHash h, SvBarData bar)
        {
            if (bar == null) { h.Add("bar:null"); return; }
            h.Add("B:" + bar.Id);
            h.Add("l:" + bar.LayerId);
            h.Add("s:" + bar.SourceSheetId);
            h.Add("groupId:" + bar.MappingGroupId);
            h.Add("remark:" + bar.RemarkName);
            h.Add("participates:" + (bar.Participates ? "1" : "0"));
            h.Add("a:" + R(bar.StartMs));
            h.Add("b:" + R(bar.EndMs));
            h.Add("ro:" + (bar.RuleOverride.HasValue ? ((int)bar.RuleOverride.Value).ToString(CultureInfo.InvariantCulture) : "-"));
            h.Add("d:" + (bar.Detached ? "1" : "0"));
            if (bar.Snapshot == null) { h.Add("snap:null"); return; }
            h.Add("sb:" + R(bar.Snapshot.BaseSpeed));
            h.Add("sc:" + bar.Snapshot.SegmentCount.ToString(CultureInfo.InvariantCulture));
            foreach (SvSegmentData seg in bar.Snapshot.Segments)
            {
                if (seg == null) { h.Add("seg:null"); continue; }
                h.Add("sr:" + R(seg.Ratio));
                h.Add("sv:" + R(seg.Sv));
                h.Add("sk:" + ((int)seg.Kind).ToString(CultureInfo.InvariantCulture));
                h.Add("so:" + seg.Order.ToString(CultureInfo.InvariantCulture));
            }
        }

        static void AddBatchSettingsRevision(RevisionHash h, SvBatchSettings settings)
        {
            h.Add("batchSettings");
            h.Add(settings.UseNotes ? "1" : "0");
            h.Add(settings.IncludeLnEnds ? "1" : "0");
            h.Add(((int)settings.Mode).ToString(CultureInfo.InvariantCulture));
            h.Add(((int)settings.LengthUnit).ToString(CultureInfo.InvariantCulture));
            h.Add(R(settings.Length));
            h.Add(settings.BeatGridMask.ToString(CultureInfo.InvariantCulture));
            h.Add(settings.HeadPeriodPoints.ToString(CultureInfo.InvariantCulture));
            h.Add(settings.UseMillisecondPeriod ? "1" : "0");
            h.Add(R(settings.HeadPeriodMs));
            h.Add(settings.SnapToNote ? "1" : "0");
            h.Add(R(settings.SnapToleranceMs));
            h.Add(settings.TailCandidateOffset.ToString(CultureInfo.InvariantCulture));
            h.Add(R(settings.TailCorrection));
            if (settings.InactiveLength.HasValue) h.Add(R(settings.InactiveLength.Value));
            h.Add(settings.UseBookmarks ? "bookmarks:1" : "bookmarks:0");
            h.Add(settings.NoteChordMask.HasValue
                ? settings.NoteChordMask.Value.ToString(CultureInfo.InvariantCulture) : "chordMask:null");
        }

        static string R(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        sealed class RevisionHash
        {
            ulong _hash = 14695981039346656037UL;
            public void Add(string token)
            {
                if (token == null) token = "";
                _hash ^= (ulong)token.Length;
                _hash *= 1099511628211UL;
                for (int i = 0; i < token.Length; i++)
                {
                    _hash ^= (byte)(token[i] & 0xFF);
                    _hash *= 1099511628211UL;
                    _hash ^= (byte)((token[i] >> 8) & 0xFF);
                    _hash *= 1099511628211UL;
                }
            }
            public ulong Value() { return _hash; }
        }
    }
}
