using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal static partial class SvBatchGenerator
    {
        static bool TryGeneratePeriodic(OsuChart chart, double start, double end, SvBatchSettings settings,
            IList<double> bookmarks, out SvBatchGenerationResult result, out string error)
        {
            result = null;
            List<double> points;
            if (settings.UseMillisecondPeriod)
            {
                if (!TryCollectPeriodicHeads(chart, start, end, settings, out points, out error)) return false;
            }
            else
            {
                List<double> notes = null, grid = null, marks = null;
                if (settings.UseNotes && !SvBatchTimePoints.TryCollectNotes(chart, start, end,
                    settings.IncludeLnEnds, MaxCandidateCount, out notes, out error, settings.NoteChordMask)) return false;
                if (settings.UseBeatGrid && !SvBatchTimePoints.TryCollectBeatGrids(chart, start, end,
                    settings.BeatGridMask, MaxCandidateCount, out grid, out error)) return false;
                if (settings.UseBookmarks && !SvBatchTimePoints.TryCollectBookmarks(bookmarks, start, end,
                    MaxCandidateCount, out marks, out error)) return false;
                List<double> noteAndGrid;
                if (!TryMergeCandidates(notes, grid, out noteAndGrid, out error)
                    || !TryMergeCandidates(noteAndGrid, marks, out points, out error)) return false;
            }

            int stride = settings.UseMillisecondPeriod ? 1 : Math.Min(settings.HeadPeriodPoints, MaxCandidateCount);
            int offset = settings.UseMillisecondPeriod ? 1
                : settings.TailCandidateOffset == 0 ? settings.HeadPeriodPoints : settings.TailCandidateOffset;
            var intervals = new List<SvBatchInterval>();
            int skipped = 0;
            double fixedLimit = double.PositiveInfinity;
            if (settings.Mode == SvBatchRuleMode.FixedLength)
            {
                if (!TryBuildPeriodicFixedIntervals(chart, points, stride, end, settings, intervals,
                    out skipped, out fixedLimit, out error)) return false;
            }
            else
            {
                for (int i = 0; i < points.Count && points[i] < end; i += stride)
                {
                    // 先验证原始尾点；修正系数不能把范围外的尾点拉回。
                    if (offset >= points.Count - i) { skipped++; break; }
                    double rawTail = points[i + offset];
                    double tail = settings.TailCorrection == 1 ? rawTail
                        : Math.Min(rawTail, points[i] + (rawTail - points[i]) * settings.TailCorrection);
                    if (!(tail > points[i]))
                    { error = L.T("尾部修正后的长度小于当前时间精度", "The adjusted length is too small for the available time precision."); return false; }
                    if (intervals.Count == MaxMemberCount) return MemberBudgetError(out error);
                    intervals.Add(new SvBatchInterval(points[i], tail));
                }
            }
            result = new SvBatchGenerationResult(start, end, settings, intervals, points.Count, skipped, fixedLimit);
            return true;
        }

        static bool TryCollectPeriodicHeads(OsuChart chart, double start, double end, SvBatchSettings settings,
            out List<double> points, out string error)
        {
            points = null;
            error = "";
            List<double> notes = null;
            if (settings.SnapToNote && !SvBatchTimePoints.TryCollectNotes(chart, start, end, false,
                MaxCandidateCount, out notes, out error)) return false;

            var heads = new List<double>();
            int noteIndex = 0;
            double previous = double.NegativeInfinity;
            for (int i = 0; ; i++)
            {
                double time = start + i * settings.HeadPeriodMs;
                if (time > end)
                {
                    if (previous == end || !TouchesBoundary(time, end)) break;
                    time = end;
                }
                if (!(time > previous))
                { error = L.T("毫秒周期小于当前时间精度", "The millisecond period is too small for the available time precision."); return false; }
                if (i == MaxCandidateCount)
                { error = L.T("毫秒周期候选点数量超出预算（", "The millisecond period generates more candidate points than the limit (") + MaxCandidateCount + L.T("）", ")."); return false; }
                previous = time;
                if (notes != null && notes.Count != 0)
                {
                    while (noteIndex + 1 < notes.Count && notes[noteIndex + 1] <= time) noteIndex++;
                    double nearest = notes[noteIndex];
                    if (noteIndex + 1 < notes.Count && Math.Abs(notes[noteIndex + 1] - time) < Math.Abs(nearest - time))
                        nearest = notes[noteIndex + 1];
                    if (Math.Abs(nearest - time) <= settings.SnapToleranceMs) time = nearest;
                }
                if (heads.Count == 0 || time != heads[heads.Count - 1]) heads.Add(time);
            }
            points = heads;
            return true;
        }

        static bool TryBuildPeriodicFixedIntervals(OsuChart chart, List<double> points, int stride, double end,
            SvBatchSettings settings, List<SvBatchInterval> intervals, out int skipped, out double limit, out string error)
        {
            skipped = 0;
            limit = double.PositiveInfinity;
            error = "";
            List<OsuTimingPoint> reds = null;
            if (settings.LengthUnit == SvBatchLengthUnit.Measures)
            {
                if (!SvBatchTimePoints.TryGetEffectiveRedLines(chart, out reds, out error)) return false;
                if (reds.Count == 0) { error = L.T("固定小节长度需要谱面红线", "Add a red line to use a fixed length in measures."); return false; }
            }

            // 末头部没有后继，区间终点不参与长度上限。
            int headEnd = points.Count;
            if (headEnd > 0 && points[headEnd - 1] == end) headEnd--;
            for (int i = 0; i + stride < headEnd; i += stride)
            {
                double gap = points[i + stride] - points[i];
                if (reds != null && !TryGetMeasureSpan(reds, points[i], points[i + stride], out gap, out error))
                    return false;
                limit = Math.Min(limit, gap);
            }
            settings.Length = Math.Min(settings.Length, limit);
            if (!(settings.Length > 0)) { error = L.T("固定小节上限小于当前计算精度", "The upper limit for fixed length in measures is below the calculation precision."); return false; }

            for (int i = 0; i < headEnd; i += stride)
            {
                double start = points[i];
                bool hasNextHead = i + stride < headEnd;
                double boundary = hasNextHead ? points[i + stride] : end;
                double tail;
                if (reds != null)
                {
                    if (!TryGetMeasureEnd(reds, start, boundary, settings.Length, out tail, out error)) return false;
                }
                else
                {
                    tail = start + settings.Length;
                    if (tail > boundary && TouchesBoundary(tail, boundary)) tail = boundary;
                }
                if (tail > boundary) { skipped++; continue; }
                if (!(tail > start))
                { error = L.T("固定长度小于当前时间精度", "The fixed length is too small for the available time precision."); return false; }
                if (intervals.Count == MaxMemberCount) return MemberBudgetError(out error);
                intervals.Add(new SvBatchInterval(start, tail));
            }
            return true;
        }

        // Equivalent beat calculations may differ by a few floating-point units.
        static bool TouchesBoundary(double time, double boundary)
        {
            return Math.Abs(time - boundary) <= Math.Min(1e-8, Math.Abs(boundary) * 8.9e-16);
        }

        static bool TryGetMeasureSpan(List<OsuTimingPoint> reds, double start, double end, out double span, out string error)
        {
            span = 0;
            error = "";
            int index = FindMeasureSegment(reds, start);
            double correction = 0;
            while (start < end)
            {
                double duration;
                if (!TryGetMeasureDuration(reds[index], out duration, out error)) return false;
                double boundary = index + 1 < reds.Count ? Math.Min(end, reds[index + 1].TimeExact) : end;
                double increment = (boundary - start) / duration - correction;
                double total = span + increment;
                if (double.IsPositiveInfinity(total)) { span = total; return true; }
                correction = (total - span) - increment;
                span = total;
                start = boundary;
                index++;
            }
            return true;
        }
    }
}
