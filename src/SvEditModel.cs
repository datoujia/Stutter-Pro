using System;
using System.Collections.Generic;

// ======================================================================
// S1.1-01：SV 编辑纯数据模型（独立文件；不接 UI/ProjectFile/撤销/页签）
//   · C# 5 / .NET Framework 4.x 兼容：不使用 C#6+ 语法（无 ?. / 插值 / 表达式体成员）。
//   · 本文件只负责：值对象 + 克隆 + 防御拷贝 + 校验 + 平均速度公式。
//   · 不生成任何 Id（Sheet.Id/BeatmapDoc.Id 由后续集成任务负责）；
//     Clone 保留身份（Id 原样复制，用于 undo/复制文档后的恢复）。
//   · 不存最终合成 SV；不调用 Math.Floor/取整——长条边界保持调用方给的 double。
//   · 规则①/②/③ 的数值固定为 0/1/2（前向兼容；用户语义见 CR-040/041/042）。
// ======================================================================

namespace StutterPro
{
    /// <summary>
    /// SV 长条覆盖规则：Restore=规则①恢复底层当前状态；KeepBase=规则②保留上层基准速度；
    /// Merge=规则③合并绿线。数值 0/1/2 直接用于项目文件前向兼容。
    /// </summary>
    public enum SvRuleKind
    {
        /// <summary>规则①：恢复底层当前状态（CR-040）。</summary>
        Restore = 0,
        /// <summary>规则②：保留上层基准速度（CR-041）。</summary>
        KeepBase = 1,
        /// <summary>规则③：合并绿线（CR-042）。</summary>
        Merge = 2
    }

    /// <summary>
    /// 验证错误列表。Validate() 返回该对象；Errors 只读、IsValid 判断是否无错误。
    /// 不用异常替代校验：非法数据可保留在内存中供报告/定位（CR-063）。
    /// </summary>
    public sealed class SvModelValidation
    {
        private readonly List<string> _errors = new List<string>();

        public int Count { get { return _errors.Count; } }
        public bool IsValid { get { return _errors.Count == 0; } }
        public IList<string> Errors { get { return _errors.AsReadOnly(); } }

        public void Add(string message)
        {
            if (!string.IsNullOrEmpty(message)) _errors.Add(message);
        }

        public void AddRange(SvModelValidation other)
        {
            AddRange(other, "");
        }

        /// <summary>把 other 的错误带上前缀加入本列表（用于嵌套对象定位）。</summary>
        public void AddRange(SvModelValidation other, string prefix)
        {
            if (other == null || other._errors.Count == 0) return;
            if (prefix == null) prefix = "";
            for (int i = 0; i < other._errors.Count; i++) _errors.Add(prefix + other._errors[i]);
        }

        public string[] ToArray() { return _errors.ToArray(); }

        public override string ToString()
        {
            return _errors.Count == 0 ? "" : string.Join(L.T("；", " | "), _errors.ToArray());
        }
    }

    /// <summary>
    /// 脱离快照的一段：相对长度占比 + SV + 来源行类型/顺序。
    /// 不可变（只读属性）；Clone 返回同值新实例，用于防御拷贝。
    /// </summary>
    public sealed class SvSegmentData
    {
        private readonly double _ratio;
        private readonly double _sv;
        private readonly RowKind _kind;
        private readonly int _order;

        public double Ratio { get { return _ratio; } }
        public double Sv { get { return _sv; } }
        public RowKind Kind { get { return _kind; } }
        public int Order { get { return _order; } }

        public SvSegmentData(double ratio, double sv, RowKind kind, int order)
        {
            _ratio = ratio;
            _sv = sv;
            _kind = kind;
            _order = order;
        }

        public SvSegmentData(double ratio, double sv)
        {
            _ratio = ratio;
            _sv = sv;
            _kind = RowKind.Manual;
            _order = 0;
        }

        /// <summary>同值新实例（本类不可变，返回新对象是为了防御拷贝语义统一）。</summary>
        public SvSegmentData Clone()
        {
            return new SvSegmentData(_ratio, _sv, _kind, _order);
        }

        /// <summary>单段校验：Ratio/Sv 必须为有限正数；Kind 必须是已定义枚举值。</summary>
        public SvModelValidation Validate()
        {
            SvModelValidation v = new SvModelValidation();
            if (double.IsNaN(_ratio) || double.IsInfinity(_ratio) || _ratio <= 0)
                v.Add(L.T("segment.Ratio 必须为正数且有限（当前 ", "Segment length ratio must be finite and positive (current value: ") + Num(_ratio) + L.T("）", ")."));
            if (double.IsNaN(_sv) || double.IsInfinity(_sv) || _sv <= 0)
                v.Add(L.T("segment.Sv 必须为正数且有限（当前 ", "Segment SV must be finite and positive (current value: ") + Num(_sv) + L.T("）", ")."));
            if (!Enum.IsDefined(typeof(RowKind), _kind))
                v.Add(L.T("segment.Kind 不是已定义的 RowKind 值", "Unrecognized segment type."));
            return v;
        }

        private static string Num(double v)
        {
            // 只用于诊断文本；不参与计算/保存，不做 floor。
            return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 脱离长条的自身覆盖前快照（CR-067）：BaseSpeed + Segments（相对长度占比/SV）。
    /// 平均速度 = Σ(Ratio×Sv) / ΣRatio；ΣRatio 为 0/负/非有限 → 校验失败、平均值返回 NaN，
    /// 不静默用 0/1 填补（S1.1 设计 §3.3、CR-063/067）。
    /// Segments 通过只读集合暴露，构造/Clone 均复制，避免外部共享可变列表。
    /// </summary>
    public sealed class SvDetachedSnapshot
    {
        /// <summary>允许的 ΣRatio 与 1 的误差（有效段应覆盖 [0,1]）。</summary>
        public const double RatioSumTolerance = 1e-6;

        private readonly double _baseSpeed;
        private readonly List<SvSegmentData> _segments;

        public double BaseSpeed { get { return _baseSpeed; } }
        public int SegmentCount { get { return _segments.Count; } }

        /// <summary>只读视图；元素本身不可变。调用方不得依赖内部列表引用。</summary>
        public IList<SvSegmentData> Segments { get { return _segments.AsReadOnly(); } }

        /// <summary>构造时深拷贝 segments（防御拷贝）；null 视为空列表（校验会报错）。</summary>
        public SvDetachedSnapshot(double baseSpeed, IEnumerable<SvSegmentData> segments)
        {
            _baseSpeed = baseSpeed;
            _segments = new List<SvSegmentData>();
            if (segments != null)
            {
                foreach (SvSegmentData s in segments)
                    _segments.Add(s == null ? null : s.Clone());
            }
        }

        /// <summary>返回同值新实例（BaseSpeed/Segments 全复制）；身份字段不在本类。</summary>
        public SvDetachedSnapshot Clone()
        {
            return new SvDetachedSnapshot(_baseSpeed, _segments);
        }

        /// <summary>
        /// 平均速度：Σ(Ratio×Sv)/ΣRatio。空/ΣRatio≤0/非有限时返回 NaN（明确不可用，不静默填补）；
        /// 正常结果原样返回公式值（不做 floor/取整/舍入；显示格式由 UI 决定）。
        /// </summary>
        public double ComputeAverage()
        {
            double avg;
            if (!TryComputeAverage(out avg)) return double.NaN;
            return avg;
        }

        /// <summary>安全版本：非法输入返回 false，average=0（调用方应先 Validate）。</summary>
        public bool TryComputeAverage(out double average)
        {
            average = 0.0;
            if (_segments.Count == 0) return false;
            double sumRatio = 0.0;
            double sumRatioSv = 0.0;
            for (int i = 0; i < _segments.Count; i++)
            {
                SvSegmentData s = _segments[i];
                if (s == null) return false;
                if (double.IsNaN(s.Ratio) || double.IsInfinity(s.Ratio) || s.Ratio <= 0) return false;
                if (double.IsNaN(s.Sv) || double.IsInfinity(s.Sv) || s.Sv <= 0) return false;
                double product = s.Ratio * s.Sv;
                if (double.IsNaN(product) || double.IsInfinity(product)) return false;
                sumRatio += s.Ratio;
                sumRatioSv += product;
                if (double.IsNaN(sumRatio) || double.IsInfinity(sumRatio) ||
                    double.IsNaN(sumRatioSv) || double.IsInfinity(sumRatioSv)) return false;
            }
            if (sumRatio <= 0) return false;
            double result = sumRatioSv / sumRatio;
            if (double.IsNaN(result) || double.IsInfinity(result)) return false;
            average = result;
            return true;
        }

        /// <summary>
        /// 独立快照校验：BaseSpeed 有限正数；Segments 非空；逐段合法；ΣRatio 有限正数且≈1
        /// （有效段覆盖 [0,1]，与 S1.1 设计 §4 一致；异常进入 Defect，不静默补段）。
        /// </summary>
        public SvModelValidation Validate()
        {
            SvModelValidation v = new SvModelValidation();
            if (double.IsNaN(_baseSpeed) || double.IsInfinity(_baseSpeed) || _baseSpeed <= 0)
                v.Add(L.T("snapshot.BaseSpeed 必须为正数且有限（当前 ", "Snapshot base speed must be finite and positive (current value: ") + Fmt(_baseSpeed) + L.T("）", ")."));
            if (_segments.Count == 0)
                v.Add(L.T("snapshot.Segments 不能为空", "A snapshot needs at least one segment."));

            double sumRatio = 0.0;
            for (int i = 0; i < _segments.Count; i++)
            {
                SvSegmentData s = _segments[i];
                if (s == null)
                {
                    v.Add(L.T("snapshot.Segments[", "Snapshot segment [") + i + L.T("] 为 null", "] is missing."));
                    continue;
                }
                v.AddRange(s.Validate(), L.T("snapshot.Segments[", "Snapshot segment [") + i + "]: ");
                if (!double.IsNaN(s.Ratio) && !double.IsInfinity(s.Ratio))
                {
                    sumRatio += s.Ratio;
                    if (double.IsNaN(sumRatio) || double.IsInfinity(sumRatio))
                    {
                        v.Add(L.T("snapshot.Segments Ratio 累计溢出/非有限", "Snapshot length ratios sum to a value outside the supported range."));
                        break;
                    }
                }
            }
            if (_segments.Count > 0 && !(sumRatio > 0))
                v.Add(L.T("snapshot.ΣRatio 必须为正数且有限（当前 ", "Snapshot length ratios must have a finite positive sum (current value: ") + Fmt(sumRatio) + L.T("）", ")."));
            else if (_segments.Count > 0 &&
                     Math.Abs(sumRatio - 1.0) > RatioSumTolerance)
                v.Add(L.T("snapshot.ΣRatio 应约等于 1（有效段需覆盖 [0,1]，当前 ", "Snapshot length ratios should sum to about 1 to cover the full interval (current sum: ") + Fmt(sumRatio) + L.T("）", ")."));

            // 平均速度可用性再确认（与 Validate 错误保持一致但不重复报错）
            if (v.IsValid)
            {
                double dummy;
                if (!TryComputeAverage(out dummy))
                    v.Add(L.T("snapshot 平均速度不可用（ΣRatio/段值异常）", "Could not compute average snapshot speed from the segment values and ratios."));
            }
            return v;
        }

        private static string Fmt(double v)
        {
            return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// 一根图案长条（业务数据）。时间用 double，本类不取整/不 floor、不存最终合成 SV。
    /// Snapshot 仅在 Detached=true 时存在（CR-067）；Clone 保留 Id/LayerId/SourceSheetId 身份。
    /// 字段可写以便 UI 编辑（移动/改长/规则/脱离/换源）；构造/Clone 对快照做深拷贝。
    /// </summary>
    public sealed class SvBarData
    {
        public string Id;
        public string LayerId;
        /// <summary>源图案稳定身份（Sheet.Id）；不引用表名/指定表（CR-051）。</summary>
        public string SourceSheetId;
        /// <summary>普通映射子组 Id，空值表示直接归入根组。</summary>
        public string MappingGroupId = "";
        /// <summary>仅用于映射列表显示，空值时显示长条起止时间。</summary>
        public string RemarkName = "";
        /// <summary>条级参与位，独立于所属图层眼睛。</summary>
        public bool Participates = true;
        /// <summary>绝对开始时间 ms（double；不 floor，显示层才取整）。</summary>
        public double StartMs;
        /// <summary>绝对结束时间 ms（double；EndMs &gt; StartMs，不 floor）。</summary>
        public double EndMs;
        /// <summary>null = 跟随图层 DefaultRule；有值 = 单条覆盖。</summary>
        public SvRuleKind? RuleOverride;
        /// <summary>false = 联动源图案主表；true = 使用 Snapshot。</summary>
        public bool Detached;
        /// <summary>脱离快照（仅 Detached=true；含 BaseSpeed + 自身覆盖前 Segments）。</summary>
        public SvDetachedSnapshot Snapshot;

        public SvBarData()
        {
            Id = "";
            LayerId = "";
            SourceSheetId = "";
        }

        public SvBarData(string id, string layerId, string sourceSheetId, double startMs, double endMs)
        {
            Id = id ?? "";
            LayerId = layerId ?? "";
            SourceSheetId = sourceSheetId ?? "";
            StartMs = startMs;
            EndMs = endMs;
        }

        /// <summary>深拷贝；权限字段（Id/LayerId/SourceSheetId）原样保留，快照深拷贝。</summary>
        public SvBarData Clone()
        {
            SvBarData b = new SvBarData(Id, LayerId, SourceSheetId, StartMs, EndMs);
            b.MappingGroupId = MappingGroupId;
            b.RemarkName = RemarkName;
            b.Participates = Participates;
            b.RuleOverride = RuleOverride;
            b.Detached = Detached;
            b.Snapshot = Snapshot == null ? null : Snapshot.Clone();
            return b;
        }

        /// <summary>
        /// 单条校验：Id/LayerId/SourceSheetId 非空；时间有限且 End&gt;Start；
        /// RuleOverride 已定义；Detached 与 Snapshot 一致且快照本身合法。
        /// </summary>
        public SvModelValidation Validate()
        {
            SvModelValidation v = new SvModelValidation();
            if (string.IsNullOrEmpty(Id)) v.Add(L.T("bar.Id 不能为空", "SV bar ID is missing."));
            if (string.IsNullOrEmpty(LayerId)) v.Add(L.T("bar.LayerId 不能为空", "SV bar layer ID is missing."));
            if (string.IsNullOrEmpty(SourceSheetId)) v.Add(L.T("bar.SourceSheetId 不能为空", "SV bar source pattern ID is missing."));
            if (double.IsNaN(StartMs) || double.IsInfinity(StartMs))
                v.Add(L.T("bar.StartMs 必须有限（当前 ", "SV bar start time must be finite (current value: ") + Fmt(StartMs) + L.T("）", ")."));
            else if (StartMs < 0)
                v.Add(L.T("bar.StartMs 不能为负（当前 ", "SV bar start time must be at least 0 (current value: ") + Fmt(StartMs) + L.T("）", ")."));
            if (double.IsNaN(EndMs) || double.IsInfinity(EndMs))
                v.Add(L.T("bar.EndMs 必须有限（当前 ", "SV bar end time must be finite (current value: ") + Fmt(EndMs) + L.T("）", ")."));
            if (!double.IsNaN(StartMs) && !double.IsNaN(EndMs) &&
                !double.IsInfinity(StartMs) && !double.IsInfinity(EndMs) && !(EndMs > StartMs))
                v.Add(L.T("bar.EndMs 必须大于 StartMs（当前 ", "SV bar end time must be later than its start time (current range: ") + Fmt(StartMs) + " → " + Fmt(EndMs) + L.T("）", ")."));
            if (RuleOverride.HasValue && !Enum.IsDefined(typeof(SvRuleKind), RuleOverride.Value))
                v.Add(L.T("bar.RuleOverride 不是已定义的 SvRuleKind 值", "Unrecognized SV bar rule override."));
            if (Detached)
            {
                if (Snapshot == null) v.Add(L.T("bar.Detached=true 但 Snapshot 为空", "A detached SV bar needs a snapshot."));
                else v.AddRange(Snapshot.Validate(), "snapshot: ");
            }
            else if (Snapshot != null)
            {
                v.Add(L.T("bar.Detached=false 时不应携带 Snapshot", "A linked SV bar cannot carry a detached snapshot."));
            }
            return v;
        }

        private static string Fmt(double v)
        {
            return v.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    internal enum SvMappingGroupKind { Source, Missing, Composite }

    /// <summary>当前谱面的映射组。来源组的空 SourceSheetId 表示「已脱离」。</summary>
    public sealed class SvMappingGroupData
    {
        public string Id;
        public string SourceSheetId;
        public string Name;
        internal SvMappingGroupKind Kind;

        public SvMappingGroupData(string id, string sourceSheetId, string name)
        {
            Id = id ?? "";
            SourceSheetId = sourceSheetId ?? "";
            Name = name ?? "";
        }

        public SvMappingGroupData Clone()
        {
            return new SvMappingGroupData(Id, SourceSheetId, Name) { Kind = Kind };
        }

        internal bool Accepts(SvBarData bar)
        {
            if (Kind == SvMappingGroupKind.Composite) return false;
            if (Kind == SvMappingGroupKind.Missing) return !bar.Detached && !string.IsNullOrEmpty(bar.SourceSheetId);
            if (bar.Detached) return string.IsNullOrEmpty(SourceSheetId);
            return !string.IsNullOrEmpty(SourceSheetId)
                && string.Equals(SourceSheetId, bar.SourceSheetId, StringComparison.Ordinal);
        }

        internal bool Accepts(SvBatchMappingData batch)
        {
            if (batch.IsCompound) return Kind == SvMappingGroupKind.Composite;
            return Kind == SvMappingGroupKind.Missing ||
                (Kind == SvMappingGroupKind.Source && SourceSheetId == batch.SourceSheetId);
        }

        internal static List<SvMappingGroupData> CloneList(IEnumerable<SvMappingGroupData> groups)
        {
            List<SvMappingGroupData> copy = new List<SvMappingGroupData>();
            foreach (SvMappingGroupData group in groups)
                copy.Add(group == null ? null : group.Clone());
            return copy;
        }
    }

    /// <summary>
    /// 一个 SV 图层（业务数据）：基础层（osu 原始数据）不建对象/不存 Bars；
    /// 图层列表顺序即优先级（左低右高）。DefaultRule 默认规则①（Q-027 待确认，代码不擅自改）。
    /// 不存 UI 状态（选中/滚动/缩放/对数开关等不进业务模型）。
    /// </summary>
    public sealed class SvLayerData
    {
        internal string TrackGroupId = "";
        internal string TrackGroupName = "";
        public string Id;
        public string Name;
        /// <summary>图层序号（0 起；基础层不在此对象内，用户层顺序由列表/该字段表达）。</summary>
        public int Order;
        public bool Visible;
        /// <summary>图层默认覆盖规则（CR-040/041/042）；新层默认规则①（候选，Q-027 待确认）。</summary>
        public SvRuleKind DefaultRule;
        public readonly List<SvBarData> Bars;
        public readonly List<SvBatchMappingData> Batches = new List<SvBatchMappingData>();
        public int MappingItemCount { get { return Bars.Count + Batches.Count; } }

        public SvLayerData()
        {
            Id = "";
            Name = L.T("图层", "Layer");
            Order = 0;
            Visible = true;
            DefaultRule = SvRuleKind.Restore;
            Bars = new List<SvBarData>();
        }

        public SvLayerData(string id, string name, int order, bool visible, SvRuleKind defaultRule)
        {
            Id = id ?? "";
            Name = name ?? "";
            Order = order;
            Visible = visible;
            DefaultRule = defaultRule;
            Bars = new List<SvBarData>();
        }

        /// <summary>深拷贝普通长条及批量映射，保留各自 Id，用于 undo 和复制文档。</summary>
        public SvLayerData Clone()
        {
            SvLayerData l = new SvLayerData(Id, Name, Order, Visible, DefaultRule);
            for (int i = 0; i < Bars.Count; i++)
                l.Bars.Add(Bars[i] == null ? null : Bars[i].Clone());
            foreach (SvBatchMappingData batch in Batches)
                l.Batches.Add(batch == null ? null : batch.Clone());
            l.TrackGroupId = TrackGroupId;
            l.TrackGroupName = TrackGroupName;
            return l;
        }

        /// <summary>
        /// 图层校验：Id/Name 非空；Order≥0；DefaultRule 已定义；每个 bar 合法且 LayerId 指向本层；
        /// 本层内 bar Id 不允许重复。
        /// </summary>
        public SvModelValidation Validate()
        {
            SvModelValidation v = new SvModelValidation();
            if (string.IsNullOrEmpty(Id)) v.Add(L.T("layer.Id 不能为空", "Layer ID is missing."));
            if (string.IsNullOrEmpty(Name)) v.Add(L.T("layer.Name 不能为空", "Layer name is missing."));
            if (Order < 0) v.Add(L.T("layer.Order 不能为负（当前 ", "Layer order must be at least 0 (current value: ") + Order + L.T("）", ")."));
            if (!Enum.IsDefined(typeof(SvRuleKind), DefaultRule))
                v.Add(L.T("layer.DefaultRule 不是已定义的 SvRuleKind 值", "Unrecognized default layer rule."));

            HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Bars.Count; i++)
            {
                SvBarData b = Bars[i];
                if (b == null)
                {
                    v.Add(L.T("layer.Bars[", "Layer bar [") + i + L.T("] 为 null", "] is missing."));
                    continue;
                }
                v.AddRange(b.Validate(), L.T("layer.Bars[", "Layer bar [") + i + "]: ");
                if (!string.IsNullOrEmpty(b.LayerId) && !string.Equals(b.LayerId, Id, StringComparison.Ordinal))
                    v.Add(L.T("layer.Bars[", "Layer bar [") + i + L.T("].LayerId 与所在图层 Id 不一致（", "] has a different layer ID from its containing layer (") + b.LayerId + " vs " + Id + L.T("）", ")."));
                if (!string.IsNullOrEmpty(b.Id) && !ids.Add(b.Id))
                    v.Add(L.T("layer.Bars 内 bar.Id 重复（", "Duplicate SV bar ID in the layer (") + b.Id + L.T("）", ")."));
            }
            foreach (SvBatchMappingData batch in Batches)
            {
                if (batch == null)
                {
                    v.Add(L.T("图层含空批量条", "A batch mapping is missing from the layer."));
                    continue;
                }
                batch.Validate(Id, v);
                batch.RegisterIds(ids, v);
            }
            if (Batches.Count > 0) SvBatchMappingData.ValidateLayerOccupancy(this, v);
            return v;
        }
    }

    /// <summary>
    /// 文档级校验：图层 Id 全局唯一、bar Id 全局唯一、每根 bar 的 LayerId 指向正确图层；
    /// 用于保存/切换/批量操作前，避免跨图层重复身份。
    /// </summary>
    public static class SvDocumentValidation
    {
        internal static void ValidateMappingGroups(IEnumerable<SvLayerData> layers,
            IEnumerable<SvMappingGroupData> groups, SvModelValidation validation)
        {
            Dictionary<string, SvMappingGroupData> byId =
                new Dictionary<string, SvMappingGroupData>(StringComparer.Ordinal);
            foreach (SvMappingGroupData group in groups)
            {
                if (group == null || string.IsNullOrEmpty(group.Id) || string.IsNullOrWhiteSpace(group.Name))
                {
                    validation.Add(L.T("映射子组缺少 Id 或名称", "A mapping subgroup is missing an ID or name."));
                    continue;
                }
                if (byId.ContainsKey(group.Id))
                    validation.Add(L.T("映射子组 Id 重复：", "Duplicate mapping subgroup ID: ") + group.Id);
                else
                    byId.Add(group.Id, group);
            }
            foreach (SvLayerData layer in layers)
            {
                if (layer == null) continue;
                foreach (SvBarData bar in layer.Bars)
                {
                    if (bar == null || string.IsNullOrEmpty(bar.MappingGroupId)) continue;
                    SvMappingGroupData group;
                    if (!byId.TryGetValue(bar.MappingGroupId, out group) || !group.Accepts(bar))
                        validation.Add(L.T("长条的映射子组不存在或来源不一致：", "The SV bar’s mapping subgroup is missing or uses another source pattern: ") + bar.Id);
                }
                foreach (SvBatchMappingData batch in layer.Batches)
                {
                    if (batch == null || string.IsNullOrEmpty(batch.MappingGroupId)) continue;
                    SvMappingGroupData group;
                    if (!byId.TryGetValue(batch.MappingGroupId, out group) || !group.Accepts(batch))
                        validation.Add(L.T("批量条的映射子组不存在或来源不一致：", "The batch mapping’s subgroup is missing or uses another source pattern: ") + batch.Id);
                }
            }
        }

        public static SvModelValidation Validate(IEnumerable<SvLayerData> layers)
        {
            SvModelValidation v = new SvModelValidation();
            if (layers == null)
            {
                v.Add(L.T("layers 不能为 null", "SV layers are missing."));
                return v;
            }
            HashSet<string> layerIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> barIds = new HashSet<string>(StringComparer.Ordinal);
            int li = 0;
            foreach (SvLayerData layer in layers)
            {
                if (layer == null)
                {
                    v.Add(L.T("layers[", "Layer [") + li + L.T("] 为 null", "] is missing."));
                    li++;
                    continue;
                }
                v.AddRange(layer.Validate(), L.T("layers[", "Layer [") + li + "]: ");
                if (!string.IsNullOrEmpty(layer.Id) && !layerIds.Add(layer.Id))
                    v.Add(L.T("layers 内 layer.Id 重复（", "Duplicate layer ID (") + layer.Id + L.T("）", ")."));
                for (int bi = 0; bi < layer.Bars.Count; bi++)
                {
                    SvBarData b = layer.Bars[bi];
                    if (b == null) continue;
                    if (!string.IsNullOrEmpty(b.Id) && !barIds.Add(b.Id))
                        v.Add(L.T("文档内 bar.Id 重复（", "Duplicate SV bar ID in the beatmap (") + b.Id + L.T("）", ")."));
                    if (!string.IsNullOrEmpty(b.LayerId) &&
                        !string.Equals(b.LayerId, layer.Id, StringComparison.Ordinal))
                        v.Add(L.T("layers[", "Layer [") + li + L.T("].Bars[", "], SV bar [") + bi + L.T("] 的 LayerId 与图层不一致", "] has a different layer ID from its containing layer."));
                }
                foreach (SvBatchMappingData batch in layer.Batches)
                    if (batch != null) batch.RegisterIds(barIds, v);
                li++;
            }
            return v;
        }
    }
}
