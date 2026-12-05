using System;
using System.Collections.Generic;

namespace StutterPro
{
    /// <summary>Piecewise integral of the exact red-line BPM and final composed SV.</summary>
    internal sealed class PreviewDistanceMap
    {
        struct Boundary
        {
            internal double Time;
            internal double Distance;
            internal double Rate;
        }

        readonly Boundary[] _boundaries;
        readonly double _initialRate;

        PreviewDistanceMap(List<Boundary> boundaries, double initialRate)
        {
            _boundaries = boundaries.ToArray();
            _initialRate = initialRate;
        }

        // A null map is the exact legacy projection when the rate is identically one.
        internal static PreviewDistanceMap Build(OsuChart chart, CompositeResult composite, double baseBpm)
        {
            if (chart == null || !PositiveFinite(baseBpm)) return null;
            IList<OsuTimingPoint> reds = ExactRedOrder(chart.UninheritedPoints);
            IList<CompositeEvent> events = composite == null ? null : composite.EffectiveEvents;
            int red = 0, green = 0, eventCount = events == null ? 0 : events.Count;
            while (red < reds.Count && !PositiveFinite(reds[red].Bpm)) red++;
            double bpm = red < reds.Count ? reds[red].Bpm : baseBpm;
            double initialRate = bpm / baseBpm;
            if (!PositiveFinite(initialRate)) return null;
            double rate = initialRate;
            double sv = 1.0;
            var boundaries = new List<Boundary>();
            while (red < reds.Count || green < eventCount)
            {
                double redTime = red < reds.Count ? reds[red].TimeExact : double.PositiveInfinity;
                double greenTime = green < eventCount ? events[green].TimeMs : double.PositiveInfinity;
                double time = Math.Min(redTime, greenTime);
                if (double.IsInfinity(time) || double.IsNaN(time)) return null;
                while (red < reds.Count && reds[red].TimeExact == time)
                {
                    double nextBpm = reds[red++].Bpm;
                    if (PositiveFinite(nextBpm)) bpm = nextBpm;
                }
                while (green < eventCount && events[green].TimeMs == time)
                    sv = events[green++].Sv;

                double nextRate = (bpm / baseBpm) * sv;
                if (!PositiveFinite(nextRate)) return null;
                if (nextRate == rate) continue;
                double distance = 0;
                if (boundaries.Count > 0)
                {
                    Boundary last = boundaries[boundaries.Count - 1];
                    distance = last.Distance + (time - last.Time) * last.Rate;
                    if (double.IsInfinity(distance)) return null;
                }
                boundaries.Add(new Boundary { Time = time, Distance = distance, Rate = nextRate });
                rate = nextRate;
            }
            return boundaries.Count == 0 && initialRate == 1.0 ? null : new PreviewDistanceMap(boundaries, initialRate);
        }

        internal static IList<OsuTimingPoint> ExactRedOrder(List<OsuTimingPoint> reds)
        {
            // OsuChart retains file order for timestamps in the same integer millisecond.
            for (int i = 1; i < reds.Count; i++)
            {
                if (reds[i - 1].TimeExact <= reds[i].TimeExact) continue;
                var ordered = new List<OsuTimingPoint>(reds);
                ordered.Sort(delegate(OsuTimingPoint a, OsuTimingPoint b)
                {
                    int order = a.TimeExact.CompareTo(b.TimeExact);
                    return order != 0 ? order : a.FileOrder.CompareTo(b.FileOrder);
                });
                return ordered;
            }
            return reds;
        }

        internal Origin At(double time) { return new Origin(this, time); }

        static bool PositiveFinite(double value) { return value > 0 && !double.IsInfinity(value); }

        int SegmentAt(double value, bool byDistance)
        {
            int lo = 0, hi = _boundaries.Length;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                Boundary item = _boundaries[mid];
                if ((byDistance ? item.Distance : item.Time) <= value) lo = mid + 1;
                else hi = mid;
            }
            return lo - 1;
        }

        double RateAt(int segment) { return segment < 0 ? _initialRate : _boundaries[segment].Rate; }

        double DistanceAt(double time, int segment)
        {
            if (segment < 0)
                return (time - (_boundaries.Length == 0 ? 0 : _boundaries[0].Time)) * _initialRate;
            Boundary item = _boundaries[segment];
            return item.Distance + (time - item.Time) * item.Rate;
        }

        internal struct Origin
        {
            internal readonly PreviewDistanceMap Map;
            internal readonly double Time;
            readonly double _distance, _rate;
            readonly int _segment;

            internal Origin(PreviewDistanceMap map, double time)
            {
                Map = map;
                Time = time;
                _segment = map.SegmentAt(time, false);
                _distance = map.DistanceAt(time, _segment);
                _rate = map.RateAt(_segment);
            }

            internal double DeltaAt(double time)
            {
                if ((_segment < 0 || time >= Map._boundaries[_segment].Time)
                    && (_segment + 1 == Map._boundaries.Length || time < Map._boundaries[_segment + 1].Time))
                    return (time - Time) * _rate;
                int segment = Map.SegmentAt(time, false);
                return Map.DistanceAt(time, segment) - _distance;
            }

            internal double TimeAtDelta(double delta)
            {
                double distance = _distance + delta;
                int segment = Map.SegmentAt(distance, true);
                if (segment == _segment) return Time + delta / _rate;
                if (segment < 0) return Map._boundaries[0].Time + distance / Map._initialRate;
                Boundary item = Map._boundaries[segment];
                return item.Time + (distance - item.Distance) / item.Rate;
            }
        }
    }
}
