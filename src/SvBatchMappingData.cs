using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal struct SvBatchInterval
    {
        public readonly double StartMs;
        public readonly double EndMs;

        public SvBatchInterval(double startMs, double endMs)
        {
            StartMs = startMs;
            EndMs = endMs;
        }
    }

    /// <summary>批量映射的外层条。所属图层由 SvLayerData.Batches 确定。</summary>
    public sealed class SvBatchMappingData
    {
        public readonly string Id;
        public string Name;
        public string SourceSheetId;
        public string MappingGroupId;
        public double StartMs;
        public double EndMs;
        public bool Participates;
        internal readonly SvBatchSettings Settings;
        internal readonly SvGradientSettings Gradient;
        internal bool IsCompound { get { return Gradient != null; } }

        /// <summary>生成成员使用普通长条的曲线数据，由父条统一管理。</summary>
        public IList<SvBarData> Members { get; private set; }

        internal SvBatchMappingData(string id, string name, string sourceSheetId, string mappingGroupId,
            double startMs, double endMs, bool participates, IEnumerable<SvBarData> members,
            SvBatchSettings settings, SvGradientSettings gradient = null)
        {
            if (settings == null) throw new ArgumentNullException("settings");
            Id = id ?? "";
            Name = name ?? "";
            SourceSheetId = sourceSheetId ?? "";
            MappingGroupId = mappingGroupId ?? "";
            StartMs = startMs;
            EndMs = endMs;
            Participates = participates;
            Settings = settings.Clone();
            Gradient = gradient;
            List<SvBarData> copy = new List<SvBarData>();
            if (members != null)
                foreach (SvBarData member in members)
                    copy.Add(member == null ? null : member.Clone());
            Members = copy.AsReadOnly();
        }

        internal SvBatchMappingData Clone()
        {
            return new SvBatchMappingData(Id, Name, SourceSheetId, MappingGroupId, StartMs, EndMs,
                Participates, Members, Settings, Gradient);
        }

        internal void Validate(string layerId, SvModelValidation validation)
        {
            if (string.IsNullOrEmpty(Id)) validation.Add(L.T("批量条 Id 不能为空", "Batch mapping ID is missing."));
            if (string.IsNullOrWhiteSpace(Name)) validation.Add(L.T("批量条名称不能为空：", "Batch mapping has no name: ") + Id);
            if (string.IsNullOrEmpty(SourceSheetId)) validation.Add(L.T("批量条源图案 Id 不能为空：", "Batch mapping has no source pattern ID: ") + Id);
            bool validRange = IsValidRange(StartMs, EndMs);
            if (!validRange) validation.Add(L.T("批量条范围必须有限且满足 0 <= StartMs < EndMs：", "Batch mapping needs finite times with 0 ≤ start < end: ") + Id);
            string settingsError;
            if (!Settings.TryValidate(out settingsError))
                validation.Add(settingsError + L.T("：", " ") + Id);
            if (IsCompound && !Gradient.ValidFor(Members.Count))
                validation.Add(L.T("复合条关键 SV 无效：", "Composite mapping has invalid key SVs: ") + Id);

            List<OccupiedSpan> spans = new List<OccupiedSpan>(Members.Count);
            double previousStart = -1;
            for (int i = 0; i < Members.Count; i++)
            {
                SvBarData member = Members[i];
                if (member == null)
                {
                    validation.Add(L.T("批量条含空成员：", "Missing member in batch mapping: ") + Id);
                    continue;
                }
                validation.AddRange(member.Validate(), L.T("批量成员[", "Batch member [") + i + "] ");
                if (!string.Equals(member.LayerId, layerId, StringComparison.Ordinal)
                    || !string.Equals(member.SourceSheetId, SourceSheetId, StringComparison.Ordinal))
                    validation.Add(L.T("批量成员须与父条同层同源：", "Batch member must share its parent’s layer and source pattern: ") + member.Id);
                if (member.Detached || !member.Participates || !string.IsNullOrEmpty(member.MappingGroupId)
                    || !string.IsNullOrEmpty(member.RemarkName))
                    validation.Add(L.T("批量成员的来源、归组、备注和参与由父条管理：", "The parent mapping controls the batch member’s source, group, remark, and participation: ") + member.Id);
                if (validRange && (member.StartMs < StartMs || member.EndMs > EndMs))
                    validation.Add(L.T("批量成员超出父条范围：", "Batch member falls outside its parent mapping’s range: ") + member.Id);
                if (IsCompound && member.StartMs <= previousStart)
                    validation.Add(L.T("复合条成员须按时间排序：", "Composite mapping members must be in time order: ") + member.Id);
                previousStart = member.StartMs;
                AddSpan(spans, member.Id, member.StartMs, member.EndMs);
            }
            ValidateNoOverlap(spans, L.T("同一批量条的成员重叠：", "Overlapping members in one batch mapping: "), validation);
        }

        internal void RegisterIds(HashSet<string> ids, SvModelValidation validation)
        {
            if (!string.IsNullOrEmpty(Id) && !ids.Add(Id))
                validation.Add(L.T("映射 Id 重复：", "Duplicate mapping ID: ") + Id);
            foreach (SvBarData member in Members)
                if (member != null && !string.IsNullOrEmpty(member.Id) && !ids.Add(member.Id))
                    validation.Add(L.T("映射 Id 重复：", "Duplicate mapping ID: ") + member.Id);
        }

        internal static void ValidateLayerOccupancy(SvLayerData layer, SvModelValidation validation,
            SvBatchMappingData proposed = null, SvBatchMappingData replaced = null)
        {
            List<OccupiedSpan> spans = new List<OccupiedSpan>(layer.Bars.Count + layer.Batches.Count);
            foreach (SvBarData bar in layer.Bars)
                if (bar != null) AddSpan(spans, bar.Id, bar.StartMs, bar.EndMs);
            foreach (SvBatchMappingData batch in layer.Batches)
                if (batch != null && !ReferenceEquals(batch, replaced)) AddSpan(spans, batch.Id, batch.StartMs, batch.EndMs);
            if (proposed != null) AddSpan(spans, proposed.Id, proposed.StartMs, proposed.EndMs);
            ValidateNoOverlap(spans, L.T("同层映射占用重叠：", "Overlapping mappings on the same layer:"), validation);
        }

        static bool IsValidRange(double start, double end)
        {
            return start >= 0 && end > start && !double.IsInfinity(end);
        }

        static void AddSpan(List<OccupiedSpan> spans, string id, double start, double end)
        {
            if (IsValidRange(start, end)) spans.Add(new OccupiedSpan(id, start, end));
        }

        static void ValidateNoOverlap(List<OccupiedSpan> spans, string diagnostic, SvModelValidation validation)
        {
            if (spans.Count < 2) return;
            spans.Sort(delegate(OccupiedSpan a, OccupiedSpan b) { return a.Start.CompareTo(b.Start); });
            OccupiedSpan last = spans[0];
            for (int i = 1; i < spans.Count; i++)
            {
                OccupiedSpan span = spans[i];
                if (span.Start < last.End) validation.Add(diagnostic + last.Id + " / " + span.Id);
                if (span.End > last.End) last = span;
            }
        }

        struct OccupiedSpan
        {
            public readonly string Id;
            public readonly double Start;
            public readonly double End;

            public OccupiedSpan(string id, double start, double end)
            {
                Id = id;
                Start = start;
                End = end;
            }
        }
    }
}
