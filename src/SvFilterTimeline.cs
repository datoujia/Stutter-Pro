using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal struct SvFilterMetadata : IEquatable<SvFilterMetadata>
    {
        public readonly int Meter, SampleSet, SampleIndex, Volume, Effects;

        public SvFilterMetadata(OsuTimingPoint source, SvFilterSettings settings = null)
        {
            Meter = source == null ? 4 : source.Meter;
            SampleSet = source == null ? 0 : source.SampleSet;
            SampleIndex = source == null ? 0 : source.SampleIndex;
            Volume = source == null ? 100 : source.Volume;
            Effects = source == null ? 0 : source.Effects;
            if (settings == null) return;
            SampleSet = settings.SampleSet ?? SampleSet;
            SampleIndex = settings.SampleIndex ?? SampleIndex;
            Volume = settings.Volume ?? Volume;
            if (settings.Kiai.HasValue) Effects = (Effects & ~1) | (settings.Kiai.Value ? 1 : 0);
        }

        public bool Equals(SvFilterMetadata other)
        {
            return Meter == other.Meter && SampleSet == other.SampleSet && SampleIndex == other.SampleIndex
                && Volume == other.Volume && Effects == other.Effects;
        }
    }

    internal static class SvFilterTimeline
    {
        sealed class TimingBoundary
        {
            internal OsuTimingPoint Red;
            internal OsuTimingPoint Green;
        }

        internal static bool TryApply(CompositeResult source, OsuChart chart, IList<SvFilterData> filters,
            out CompositeResult result, out string error)
        {
            result = null;
            List<SvFilterData> ordered;
            if (!SvFilterData.TryOrder(filters, out ordered, out error)) return false;
            if (ordered.Count == 0) { result = source; return true; }

            var timeline = source.WithPreviewRedResets(chart);
            var effectiveByTime = new Dictionary<double, CompositeEvent>();
            foreach (CompositeEvent point in timeline.EffectiveEvents) effectiveByTime[point.TimeMs] = point;

            List<SvFilterSegment> segments = BuildDirectSegments(timeline.EffectiveEvents, ordered, chart);
            SvFilterCompensation.Apply(segments, chart, ordered);
            result = new CompositeResult(source, BuildEffective(segments, chart, ordered, effectiveByTime), true);
            return true;
        }

        static List<SvFilterSegment> BuildDirectSegments(IList<CompositeEvent> source,
            IList<SvFilterData> filters, OsuChart chart)
        {
            var filterEdges = new HashSet<double>();
            foreach (SvFilterData filter in filters)
            {
                filterEdges.Add(filter.StartMs);
                filterEdges.Add(filter.EndMs);
            }
            var times = new SortedSet<double>(filterEdges);
            foreach (CompositeEvent point in source) times.Add(point.TimeMs);
            // Preserve a leading neutral span if the first Note predates any event.
            if (chart.HitObjects.Count > 0 && chart.HitObjects[0].Time < times.Min)
                times.Add(chart.HitObjects[0].Time);

            int nextSource = 0, nextFilter = 0;
            double speed = 1.0, previousTheory = 1.0;
            var segments = new List<SvFilterSegment>(times.Count);
            foreach (double time in times)
            {
                bool green = false;
                bool reset = false;
                while (nextSource < source.Count && source[nextSource].TimeMs == time)
                {
                    CompositeEvent point = source[nextSource++];
                    speed = point.Sv;
                    green |= point.IsLine;
                    reset = point.Kind == CompositeEventKind.BaseRed;
                }
                SvFilterSettings settings = ActiveSettings(filters, ref nextFilter, time);
                double theoretical = settings == null ? speed : speed * settings.Multiplier;
                green |= theoretical != (reset ? 1 : previousTheory);
                if (segments.Count > 0) segments[segments.Count - 1].EndMs = time;
                segments.Add(new SvFilterSegment(time, double.PositiveInfinity, theoretical, green));
                previousTheory = theoretical;
            }
            return segments;
        }

        static List<CompositeEvent> BuildEffective(IList<SvFilterSegment> segments, OsuChart chart,
            IList<SvFilterData> filters, Dictionary<double, CompositeEvent> sources)
        {
            var timing = new Dictionary<double, TimingBoundary>();
            foreach (OsuTimingPoint point in chart.TimingPoints)
            {
                if (point == null || double.IsNaN(point.TimeExact) || double.IsInfinity(point.TimeExact)) continue;
                TimingBoundary boundary;
                if (!timing.TryGetValue(point.TimeExact, out boundary))
                {
                    boundary = new TimingBoundary();
                    timing.Add(point.TimeExact, boundary);
                }
                if (point.Uninherited) boundary.Red = point;
                else boundary.Green = point;
            }

            // SV compensation may move a green line, while sample and effect changes stay at their original times.
            var times = new SortedSet<double>(timing.Keys);
            foreach (SvFilterSegment segment in segments) times.Add(segment.StartMs);
            var filterEdges = new HashSet<double>();
            foreach (SvFilterData filter in filters)
            {
                filterEdges.Add(filter.StartMs);
                filterEdges.Add(filter.EndMs);
            }
            times.UnionWith(filterEdges);

            int nextSegment = 0, nextFilter = 0;
            double emittedSpeed = 1;
            OsuTimingPoint originalMetadata = null;
            var emittedMetadata = new SvFilterMetadata(null);
            var effective = new List<CompositeEvent>(times.Count);
            foreach (double time in times)
            {
                while (nextSegment + 1 < segments.Count && segments[nextSegment + 1].StartMs <= time) nextSegment++;
                SvFilterSegment segment = segments[nextSegment];
                double speed = segment.StartMs <= time ? segment.Sv : 1;
                TimingBoundary boundary;
                bool red = timing.TryGetValue(time, out boundary) && boundary.Red != null;
                if (boundary != null) originalMetadata = boundary.Green ?? boundary.Red;
                if (red) emittedMetadata = new SvFilterMetadata(boundary.Red);
                var desiredMetadata = new SvFilterMetadata(originalMetadata, ActiveSettings(filters, ref nextFilter, time));

                bool metadataChanged = !desiredMetadata.Equals(emittedMetadata);
                bool green = (segment.StartMs == time && segment.IsGreen)
                    || speed != (red ? 1 : emittedSpeed) || metadataChanged;
                CompositeEvent source;
                sources.TryGetValue(time, out source);
                if (!green && !red && (source == null || source.Kind != CompositeEventKind.Initial)) continue;
                if (green) emittedMetadata = desiredMetadata;
                emittedSpeed = speed;
                effective.Add(new CompositeEvent
                {
                    TimeMs = time,
                    Sv = speed,
                    Kind = green ? CompositeEventKind.Filter : red ? CompositeEventKind.BaseRed : CompositeEventKind.Initial,
                    IsLine = green,
                    Order = effective.Count,
                    FilterExactBoundary = green && (metadataChanged || filterEdges.Contains(time)),
                    FilterMetadata = green ? desiredMetadata : (SvFilterMetadata?)null
                });
            }
            return effective;
        }

        static SvFilterSettings ActiveSettings(IList<SvFilterData> filters, ref int index, double time)
        {
            while (index < filters.Count && filters[index].EndMs <= time) index++;
            return index < filters.Count && filters[index].StartMs <= time ? filters[index].Settings : null;
        }
    }
}
