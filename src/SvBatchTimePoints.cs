using System;
using System.Collections.Generic;

namespace StutterPro
{
    /// <summary>批量映射的独立候选来源，按闭区间返回精确时间。</summary>
    internal static class SvBatchTimePoints
    {
        // 此范围内的整数索引均可精确转换为 double，再用于节拍相位计算。
        const long MaxGridIndex = 9007199254740992L;

        internal static bool TryCollectNotes(OsuChart chart, double startMs, double endMs,
            bool includeLnEnds, int maxPoints, out List<double> points, out string error, int? chordMask = null)
        {
            points = null;
            if (!ValidateRequest(chart, startMs, endMs, maxPoints, out error)) return false;
            if (chart.HitObjects == null) { error = L.T("谱面缺少音符数据", "Beatmap note data is missing."); return false; }

            HashSet<double> times = new HashSet<double>();
            var lanesByTime = chordMask.HasValue ? new Dictionary<int, int>() : null;
            foreach (OsuHitObject note in chart.HitObjects)
            {
                if (note == null) { error = L.T("谱面音符数据含空项", "Beatmap note data contains a missing note."); return false; }
                if (note.Time >= startMs && note.Time <= endMs)
                {
                    if (lanesByTime == null) times.Add(note.Time);
                    else
                    {
                        if (note.Column < 0 || note.Column >= chart.Keys || note.Column >= SvBatchSettings.MaxNoteKeys)
                        { error = L.T("谱面音符的轨道无效", "A beatmap note has an invalid lane."); return false; }
                        int lanes;
                        lanesByTime.TryGetValue(note.Time, out lanes);
                        lanesByTime[note.Time] = lanes | (1 << note.Column);
                    }
                }
                // 尾点单独判断范围，保留头点在范围外的 LN 尾。
                if (includeLnEnds && note.IsLong && note.EndTime > note.Time
                    && note.EndTime >= startMs && note.EndTime <= endMs)
                    times.Add(note.EndTime);
                if (times.Count > maxPoints) { error = BudgetError(maxPoints); return false; }
            }
            if (lanesByTime != null)
            {
                foreach (KeyValuePair<int, int> chord in lanesByTime)
                {
                    int size = 0;
                    for (int lanes = chord.Value; lanes != 0; lanes &= lanes - 1) size++;
                    if ((chordMask.Value & (1 << (size - 1))) != 0) times.Add(chord.Key);
                    if (times.Count > maxPoints) { error = BudgetError(maxPoints); return false; }
                }
            }

            points = new List<double>(times);
            points.Sort();
            return true;
        }

        internal static bool TryCollectBookmarks(IList<double> bookmarks, double startMs, double endMs,
            int maxPoints, out List<double> points, out string error)
        {
            points = null;
            error = "";
            var times = new HashSet<double>();
            if (bookmarks != null)
                foreach (double time in bookmarks)
                {
                    if (!IsFinite(time)) { error = L.T("谱面书签时间无效", "A beatmap bookmark has an invalid time."); return false; }
                    if (time >= startMs && time <= endMs) times.Add(time);
                    if (times.Count > maxPoints) { error = BudgetError(maxPoints); return false; }
                }
            points = new List<double>(times);
            points.Sort();
            return true;
        }

        internal static bool TryCollectBeatGrids(OsuChart chart, double startMs, double endMs,
            int mask, int maxPoints, out List<double> points, out string error)
        {
            points = null;
            if (!ValidateRequest(chart, startMs, endMs, maxPoints, out error)) return false;
            List<OsuTimingPoint> reds;
            if (!TryGetEffectiveRedLines(chart, out reds, out error)) return false;
            var union = new HashSet<double>();
            for (int subdivision = 1; subdivision <= 16; subdivision++)
            {
                if ((mask & (1 << (subdivision - 1))) == 0) continue;
                List<double> grid;
                if (!TryCollectBeatGrid(reds, startMs, endMs, subdivision, maxPoints, out grid, out error))
                    return false;
                foreach (double point in grid)
                {
                    union.Add(point);
                    if (union.Count > maxPoints) { error = BudgetError(maxPoints); return false; }
                }
            }
            points = new List<double>(union);
            points.Sort();
            return true;
        }

        static bool TryCollectBeatGrid(List<OsuTimingPoint> reds, double startMs, double endMs,
            int subdivision, int maxPoints, out List<double> points, out string error)
        {
            points = null;
            error = "";
            List<double> result = new List<double>();
            for (int i = 0; i < reds.Count; i++)
            {
                OsuTimingPoint red = reds[i];
                double origin = red.TimeExact;
                double nextRed = i + 1 < reds.Count ? reds[i + 1].TimeExact : double.PositiveInfinity;
                bool extrapolateLeft = i == 0;
                double from = extrapolateLeft ? startMs : Math.Max(startMs, origin);
                if (from > endMs) break;
                if (from >= nextRed) continue;

                double step = red.BeatLength / subdivision;
                if (!IsFinite(step) || !(step > 0)) { error = L.T("红线的节拍细分长度无效", "A red line gives an invalid beat subdivision length."); return false; }
                if (!TryAppendGrid(result, red, step, subdivision, from, endMs, nextRed,
                    extrapolateLeft, maxPoints, out error)) return false;
            }
            points = result;
            return true;
        }

        internal static bool TryGetEffectiveRedLines(OsuChart chart, out List<OsuTimingPoint> reds, out string error)
        {
            reds = null;
            error = "";
            if (chart == null || chart.UninheritedPoints == null)
            { error = L.T("谱面缺少红线数据", "Beatmap red line data is missing."); return false; }

            // 谱面红线原列表按整数时间排序。批量规则使用原始小数时间和文件顺序。
            List<OsuTimingPoint> ordered = new List<OsuTimingPoint>(chart.UninheritedPoints);
            foreach (OsuTimingPoint red in ordered)
                if (red == null || !IsFinite(red.TimeExact)) { error = L.T("红线时间无效", "Invalid red line time."); return false; }
            ordered.Sort(delegate(OsuTimingPoint a, OsuTimingPoint b)
            {
                int byTime = a.TimeExact.CompareTo(b.TimeExact);
                return byTime != 0 ? byTime : a.FileOrder.CompareTo(b.FileOrder);
            });
            int count = 0;
            for (int i = 0; i < ordered.Count; i++)
            {
                OsuTimingPoint red = ordered[i];
                if (count > 0 && red.TimeExact == ordered[count - 1].TimeExact) ordered[count - 1] = red;
                else ordered[count++] = red;
            }
            ordered.RemoveRange(count, ordered.Count - count);
            reds = ordered;
            return true;
        }

        static bool TryAppendGrid(List<double> points, OsuTimingPoint red, double step, int subdivision, double from,
            double to, double nextRed, bool extrapolateLeft, int maxPoints, out string error)
        {
            error = "";
            double estimate = Math.Floor((from - red.TimeExact) / step);
            if (!IsFinite(estimate) || estimate <= -MaxGridIndex || estimate >= MaxGridIndex)
                return GridPrecisionError(out error);
            long index = (long)estimate;
            double time = GridTime(red, index, subdivision);
            if (!IsFinite(time)) return GridPrecisionError(out error);

            // 商在边界附近可能向上舍入，用真正的格线时间校正下标。
            while ((extrapolateLeft || index > 0) && time >= from)
            {
                if (index <= -MaxGridIndex) return GridPrecisionError(out error);
                double previous = GridTime(red, index - 1, subdivision);
                if (!IsFinite(previous)) return GridPrecisionError(out error);
                if (previous < from) break;
                if (!(previous < time)) return GridPrecisionError(out error);
                time = previous;
                index--;
            }

            while (time <= to && time < nextRed)
            {
                if (time >= from)
                {
                    if (points.Count == maxPoints) { error = BudgetError(maxPoints); return false; }
                    points.Add(time);
                    if (time == to) break;
                }

                if (index >= MaxGridIndex) return GridPrecisionError(out error);
                double next = GridTime(red, ++index, subdivision);
                if (!IsFinite(next) || !(next > time)) return GridPrecisionError(out error);
                time = next;
            }
            return true;
        }

        internal static double GridTime(OsuTimingPoint red, long index, int subdivision)
        {
            // 用约分后的节拍分数计算时间，让 1/3 与 3/9 等相位得到同一个浮点值。
            int divisor = subdivision;
            int remainder = Math.Abs((int)(index % subdivision));
            while (remainder != 0)
            {
                int next = divisor % remainder;
                divisor = remainder;
                remainder = next;
            }
            return red.TimeExact + (index / divisor) * (red.BeatLength / (subdivision / divisor));
        }

        static bool ValidateRequest(OsuChart chart, double startMs, double endMs, int maxPoints, out string error)
        {
            error = "";
            if (chart == null) { error = L.T("谱面为空", "No beatmap is loaded."); return false; }
            if (!IsFinite(startMs) || !IsFinite(endMs) || endMs < startMs)
            { error = L.T("候选时间范围必须有限且起点不晚于终点", "Candidate times must be finite with start at or before end."); return false; }
            if (maxPoints < 0) { error = L.T("候选点预算不能为负数", "Candidate point limit must be at least 0."); return false; }
            return true;
        }

        static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        static string BudgetError(int maxPoints)
        {
            return L.T("候选点数量超出预算（", "The number of candidate points exceeds the limit (") + maxPoints + L.T("）", ").");
        }

        static bool GridPrecisionError(out string error)
        {
            error = L.T("当前范围的节拍细分超出可精确计算的时间精度", "The selected Beat Snap Divisor is too fine for the available time precision.");
            return false;
        }
    }
}
