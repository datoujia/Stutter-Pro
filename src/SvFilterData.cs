using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal sealed class SvFilterSettings
    {
        public static readonly SvFilterSettings Default = new SvFilterSettings(1, null, null, null, null, true);

        public readonly double Multiplier;
        public readonly int? SampleSet, SampleIndex, Volume;
        public readonly bool? Kiai;
        public readonly bool IncludeLnTail;

        public SvFilterSettings(double multiplier, int? sampleSet, int? sampleIndex, int? volume,
            bool? kiai, bool includeLnTail)
        {
            Multiplier = multiplier;
            SampleSet = sampleSet;
            SampleIndex = sampleIndex;
            Volume = volume;
            Kiai = kiai;
            IncludeLnTail = includeLnTail;
        }

        internal bool IsValid
        {
            get
            {
                return Multiplier > 0 && !double.IsInfinity(Multiplier)
                    && (!SampleSet.HasValue || SampleSet.Value >= 0 && SampleSet.Value <= 3)
                    && (!SampleIndex.HasValue || SampleIndex.Value >= 0)
                    && (!Volume.HasValue || Volume.Value >= 0 && Volume.Value <= 100);
            }
        }
    }

    internal sealed class SvFilterData
    {
        public readonly string Id;
        public readonly double StartMs, EndMs;
        public readonly SvFilterSettings Settings;

        public SvFilterData(string id, double startMs, double endMs, SvFilterSettings settings)
        {
            Id = id;
            StartMs = startMs;
            EndMs = endMs;
            Settings = settings;
        }

        internal static bool TryOrder(IList<SvFilterData> filters, out List<SvFilterData> ordered, out string error)
        {
            ordered = null;
            error = "";
            if (filters == null) { error = L.T("滤镜列表为空", "The filter list is missing."); return false; }

            var ids = new HashSet<string>(StringComparer.Ordinal);
            var sorted = new List<SvFilterData>(filters.Count);
            foreach (SvFilterData filter in filters)
            {
                if (filter == null || string.IsNullOrEmpty(filter.Id) || !ids.Add(filter.Id)
                    || !(filter.EndMs > filter.StartMs) || double.IsInfinity(filter.StartMs)
                    || double.IsInfinity(filter.EndMs) || filter.Settings == null || !filter.Settings.IsValid)
                { error = L.T("滤镜标识、时间或设置无效", "A filter has an invalid ID, time, or setting."); return false; }
                sorted.Add(filter);
            }
            sorted.Sort((left, right) => left.StartMs.CompareTo(right.StartMs));
            for (int i = 1; i < sorted.Count; i++)
                if (sorted[i].StartMs < sorted[i - 1].EndMs)
                { error = L.T("滤镜区间不能重叠", "Filter intervals cannot overlap."); return false; }
            ordered = sorted;
            return true;
        }
    }

    internal sealed class SvFilterSegment
    {
        public double StartMs, EndMs, Sv;
        public bool IsGreen;

        public SvFilterSegment(double startMs, double endMs, double sv, bool isGreen)
        {
            StartMs = startMs;
            EndMs = endMs;
            Sv = sv;
            IsGreen = isGreen;
        }
    }
}
