using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal static class SvFilterCompensation
    {
        const double MinimumSv = 0.01;
        const double MaximumSv = 10.0;

        sealed class Portion
        {
            internal readonly SvFilterSegment Source;
            internal readonly double Start, End, Bpm;
            internal double RemainingStart, RemainingEnd, Sv;
            internal bool KeepGreen = true;

            internal Portion(SvFilterSegment source, double start, double end, double bpm)
            {
                Source = source;
                Start = RemainingStart = start;
                End = RemainingEnd = end;
                Bpm = bpm;
                Sv = Clamp(source.Sv);
            }

            internal double Duration { get { return End - Start; } }
            internal bool CanAdjustExistingGreen
            {
                get { return Source.IsGreen && Start == Source.StartMs && End == Source.EndMs; }
            }
        }

        // Two adjacent saturated portions can claim the same run from opposite ends.
        // Updating the ends keeps even a long chain of fully consumed segments linear.
        sealed class DonorRun
        {
            internal int First, Last;

            internal DonorRun(int first, int last)
            {
                First = first;
                Last = last;
            }
        }

        internal static void Apply(List<SvFilterSegment> segments, OsuChart chart, IList<SvFilterData> filters)
        {
            int overflow = NextOverflow(segments, 0);
            if (overflow == segments.Count) return;

            List<int> boundaries = NoteBoundaries(chart, filters);
            IList<OsuTimingPoint> reds = PreviewDistanceMap.ExactRedOrder(chart.UninheritedPoints);
            int red = 0;
            while (red < reds.Count && !PositiveFinite(reds[red].Bpm)) red++;
            double bpm = red < reds.Count ? reds[red].Bpm : 1.0;
            var result = new List<SvFilterSegment>(segments.Count);
            var portions = new List<Portion>();
            int sourceIndex = 0;
            double position = segments[0].StartMs;

            for (int i = 1; i < boundaries.Count && overflow < segments.Count; i++)
            {
                double left = boundaries[i - 1], right = boundaries[i];
                while (overflow < segments.Count && segments[overflow].EndMs <= left)
                    overflow = NextOverflow(segments, overflow + 1);
                if (overflow == segments.Count || segments[overflow].StartMs >= right) continue;
                if (segments[overflow].StartMs <= left && segments[overflow].EndMs >= right) continue;

                CopyClampedTo(segments, result, left, ref sourceIndex, ref position);
                portions.Clear();
                double maxBpm = 0;
                while (position < right)
                {
                    while (red < reds.Count && reds[red].TimeExact <= position)
                    {
                        double nextBpm = reds[red++].Bpm;
                        if (PositiveFinite(nextBpm)) bpm = nextBpm;
                    }
                    SvFilterSegment segment = segments[sourceIndex];
                    double nextRed = red < reds.Count ? reds[red].TimeExact : double.PositiveInfinity;
                    double end = Math.Min(Math.Min(segment.EndMs, right), nextRed);
                    portions.Add(new Portion(segment, position, end, bpm));
                    maxBpm = Math.Max(maxBpm, bpm);
                    position = end;
                    if (position == segment.EndMs) sourceIndex++;
                }
                CompensateGap(portions, maxBpm, result);
            }

            CopyClampedTo(segments, result, double.PositiveInfinity, ref sourceIndex, ref position);
            segments.Clear();
            segments.AddRange(result);
        }

        static int NextOverflow(List<SvFilterSegment> segments, int index)
        {
            while (index < segments.Count && segments[index].Sv >= MinimumSv && segments[index].Sv <= MaximumSv)
                index++;
            return index;
        }

        static List<int> NoteBoundaries(OsuChart chart, IList<SvFilterData> filters)
        {
            var heads = new List<int>();
            var tails = new List<int>();
            var tailFilters = new List<SvFilterData>();
            foreach (SvFilterData filter in filters)
                if (filter.Settings.IncludeLnTail) tailFilters.Add(filter);
            foreach (OsuHitObject note in chart.HitObjects)
            {
                if (heads.Count == 0 || heads[heads.Count - 1] != note.Time) heads.Add(note.Time);
                if (tailFilters.Count > 0 && note.IsLong && note.EndTime > note.Time) tails.Add(note.EndTime);
            }
            if (tails.Count == 0) return heads;

            tails.Sort();
            var result = new List<int>(heads);
            int head = 0, filterIndex = 0;
            foreach (int tail in tails)
            {
                while (head + 1 < heads.Count && heads[head + 1] <= tail) head++;
                if (heads[head] == tail) continue;
                int right = head + 1 < heads.Count ? heads[head + 1] : tails[tails.Count - 1];
                while (filterIndex < tailFilters.Count && tailFilters[filterIndex].EndMs <= heads[head])
                    filterIndex++;
                if (filterIndex == tailFilters.Count) break;
                if (tailFilters[filterIndex].StartMs < right) result.Add(tail);
            }
            result.Sort();
            int unique = 1;
            for (int i = 1; i < result.Count; i++)
                if (result[i] != result[unique - 1]) result[unique++] = result[i];
            result.RemoveRange(unique, result.Count - unique);
            return result;
        }

        static void CompensateGap(List<Portion> portions, double maxBpm, List<SvFilterSegment> result)
        {
            double error = 0, capacityUp = 0, capacityDown = 0, duration = 0;
            foreach (Portion portion in portions)
            {
                // The reference BPM is a common divisor. Normalizing by the largest
                // BPM in the gap keeps the weights bounded without changing the solution.
                double weighted = portion.Duration * (portion.Bpm / maxBpm);
                if (weighted == 0) continue;
                duration += weighted;
                error += weighted * (portion.Source.Sv - portion.Sv);
                capacityUp += weighted * (MaximumSv - portion.Sv);
                capacityDown += weighted * (portion.Sv - MinimumSv);
            }
            double tolerance = 1e-12 * Math.Max(1, duration);
            double limit = error > 0 ? MaximumSv : MinimumSv;
            double need = Math.Abs(error);
            if (need > tolerance)
            {
                if (need >= (error > 0 ? capacityUp : capacityDown))
                {
                    foreach (Portion portion in portions)
                    {
                        portion.KeepGreen = false;
                        portion.Sv = limit;
                    }
                }
                else if (error > 0 || !TryLowerExistingGreens(portions, maxBpm, need, tolerance))
                {
                    ExpandSaturated(portions, maxBpm, limit, need, tolerance);
                }
            }

            foreach (Portion portion in portions)
            {
                Append(result, portion.Source, portion.Start, portion.RemainingStart, limit, false);
                bool keepGreen = portion.KeepGreen;
                if (Clamp(portion.Source.Sv) != portion.Source.Sv && result.Count > 0
                    && result[result.Count - 1].Sv == portion.Sv && portion.Sv == limit)
                    keepGreen = false;
                Append(result, portion.Source, portion.RemainingStart, portion.RemainingEnd, portion.Sv, keepGreen);
                Append(result, portion.Source, portion.RemainingEnd, portion.End, limit, false);
            }
        }

        static bool TryLowerExistingGreens(List<Portion> portions, double maxBpm, double need, double tolerance)
        {
            var candidates = new List<Portion>();
            double capacity = 0;
            foreach (Portion portion in portions)
            {
                if (!portion.CanAdjustExistingGreen || portion.Sv <= MinimumSv) continue;
                candidates.Add(portion);
                capacity += DownCapacity(portion, maxBpm);
            }
            if (capacity + tolerance < need) return false;

            // Use fewer existing green lines when one donor has enough room.
            candidates.Sort(delegate(Portion first, Portion second)
            {
                int comparison = DownCapacity(second, maxBpm).CompareTo(DownCapacity(first, maxBpm));
                return comparison != 0 ? comparison : first.Start.CompareTo(second.Start);
            });
            foreach (Portion portion in candidates)
            {
                double available = DownCapacity(portion, maxBpm);
                if (available <= 0) break;
                double original = portion.Sv;
                double weighted = portion.Duration * (portion.Bpm / maxBpm);
                portion.Sv = Math.Max(MinimumSv, original - need / weighted);
                need -= (original - portion.Sv) * weighted;
                if (need <= tolerance) break;
            }
            return true;
        }

        static double DownCapacity(Portion portion, double maxBpm)
        {
            return (portion.Sv - MinimumSv) * portion.Duration * (portion.Bpm / maxBpm);
        }

        static void ExpandSaturated(List<Portion> portions, double maxBpm, double limit, double need, double tolerance)
        {
            var weights = new List<double>();
            var runs = new List<DonorRun>();
            int first = 0;
            double totalWeight = 0, largestExcess = 0;
            foreach (Portion portion in portions)
                if (portion.Sv == limit) largestExcess = Math.Max(largestExcess, Math.Abs(portion.Source.Sv - limit));
            if (!(largestExcess > 0)) return;
            for (int i = 0; i < portions.Count; i++)
            {
                Portion portion = portions[i];
                if (portion.Sv != limit || portion.Source.Sv == limit) continue;
                double excess = Math.Abs(portion.Source.Sv - limit);
                double scaled = double.IsInfinity(largestExcess)
                    ? (double.IsInfinity(excess) ? 1.0 : 0.0)
                    : excess / largestExcess;
                double weight = scaled * portion.Duration;
                runs.Add(new DonorRun(first, i - 1));
                first = i + 1;
                weights.Add(weight);
                totalWeight += weight;
            }
            if (weights.Count == 0) return;
            runs.Add(new DonorRun(first, portions.Count - 1));

            double remaining = need;
            for (int i = 0; i < weights.Count; i++)
            {
                double share = need * (weights[i] / totalWeight);
                double fromRight = Claim(portions, runs[i + 1], true, maxBpm, limit, share);
                double fromLeft = Claim(portions, runs[i], false, maxBpm, limit, share - fromRight);
                remaining -= fromRight + fromLeft;
            }
            // Redistribution uses only leftover adjacent capacity. Each run is
            // visited from at most two sides, and no visit crosses a Note boundary.
            for (int i = 0; i < runs.Count && remaining > tolerance; i++)
                remaining -= Claim(portions, runs[i], i != 0, maxBpm, limit, remaining);
        }

        static double Claim(List<Portion> portions, DonorRun run, bool fromStart,
            double maxBpm, double limit, double requested)
        {
            double earned = 0;
            while (earned < requested && run.First <= run.Last)
            {
                Portion portion = portions[fromStart ? run.First : run.Last];
                double gainPerMs = Math.Abs(limit - portion.Sv) * (portion.Bpm / maxBpm);
                double available = (portion.RemainingEnd - portion.RemainingStart) * gainPerMs;
                double desired = requested - earned;
                if (desired < available)
                {
                    double length = desired / gainPerMs;
                    if (fromStart)
                    {
                        double next = Math.Min(portion.RemainingEnd, portion.RemainingStart + length);
                        earned += (next - portion.RemainingStart) * gainPerMs;
                        portion.RemainingStart = next;
                    }
                    else
                    {
                        double next = Math.Max(portion.RemainingStart, portion.RemainingEnd - length);
                        earned += (portion.RemainingEnd - next) * gainPerMs;
                        portion.RemainingEnd = next;
                    }
                    break;
                }
                if (fromStart)
                {
                    portion.RemainingStart = portion.RemainingEnd;
                    run.First++;
                }
                else
                {
                    portion.RemainingEnd = portion.RemainingStart;
                    run.Last--;
                }
                earned += available;
            }
            return earned;
        }

        static void CopyClampedTo(List<SvFilterSegment> segments, List<SvFilterSegment> result,
            double end, ref int sourceIndex, ref double position)
        {
            while (position < end)
            {
                SvFilterSegment source = segments[sourceIndex];
                double next = Math.Min(source.EndMs, end);
                Append(result, source, position, next, Clamp(source.Sv), true);
                position = next;
                if (position == source.EndMs) sourceIndex++;
            }
        }

        static void Append(List<SvFilterSegment> result, SvFilterSegment source,
            double start, double end, double sv, bool keepGreen)
        {
            if (!(end > start)) return;
            SvFilterSegment previous = result.Count == 0 ? null : result[result.Count - 1];
            bool keepOriginalStart = keepGreen && start == source.StartMs;
            bool green = keepOriginalStart
                ? source.IsGreen || sv != Clamp(source.Sv)
                : previous == null || sv != previous.Sv;
            if (previous != null && previous.Sv == sv && !green)
                previous.EndMs = end;
            else
                result.Add(new SvFilterSegment(start, end, sv, green));
        }

        static double Clamp(double sv)
        {
            return Math.Max(MinimumSv, Math.Min(MaximumSv, sv));
        }

        static bool PositiveFinite(double value)
        {
            return value > 0 && !double.IsInfinity(value);
        }
    }
}
