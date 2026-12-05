using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    internal static class SvReversePattern
    {
        public static bool TryFromOsu(OsuChart chart, double startMs, double endMs,
            int maxRows, out PatternTable table, out string error)
        {
            table = null;
            OsuSvProjection projection;
            if (!OsuSvProjection.TryBuild(chart, startMs, endMs, out projection, out error)) return false;
            double duration = endMs - startMs;
            var segments = new List<SvSegmentData>();
            foreach (OsuSvCurveSegment segment in projection.Segments)
                AddSegment(segments, (segment.EndMs - segment.StartMs) / duration, segment.Sv);
            return TryCreateTable(segments, null, maxRows, out table, out error);
        }

        public static bool TryFromOutput(SvFinalVisibleProjection projection, int maxRows,
            out PatternTable table, out string error)
        {
            var segments = new List<SvSegmentData>();
            double duration = projection.VisibleEndMs - projection.VisibleStartMs;
            for (int i = 0; i + 1 < projection.Events.Count; i++)
            {
                SvFinalVisibleEvent current = projection.Events[i];
                SvFinalVisibleEvent next = projection.Events[i + 1];
                AddSegment(segments, (next.TimeMs - current.TimeMs) / duration, current.Sv);
            }
            return TryCreateTable(segments, null, maxRows, out table, out error);
        }

        public static bool TryFromDetached(SvBarData bar, int maxRows, out PatternTable table, out string error)
        {
            table = null;
            if (bar == null || !bar.Detached || bar.Snapshot == null)
            {
                error = L.T("长条没有可用的脱离快照", "The SV bar has no usable detached snapshot.");
                return false;
            }
            SvBarCurveProjection projection;
            if (!SvBarCurveProjection.TryBuild(null, null, bar, out projection, out error)) return false;

            // 内部边界沿用快照的相对位置，末段和脱离曲线一样收在条尾。
            var segments = new List<SvSegmentData>();
            IList<SvSegmentData> saved = bar.Snapshot.Segments;
            double precedingRatio = 0.0;
            for (int i = 0; i < saved.Count; i++)
            {
                double ratio = i + 1 == saved.Count ? 1.0 - precedingRatio : saved[i].Ratio;
                if (!(ratio > 0.0))
                    ratio = (projection.Segments[i].EndMs - projection.Segments[i].StartMs) /
                        (bar.EndMs - bar.StartMs);
                AddSegment(segments, ratio, saved[i].Sv);
                precedingRatio += ratio;
            }
            return TryCreateTable(segments, projection.BaseSpeed, maxRows, out table, out error);
        }

        static void AddSegment(List<SvSegmentData> segments, double ratio, double sv)
        {
            int last = segments.Count - 1;
            if (last >= 0 && segments[last].Sv == sv)
                segments[last] = new SvSegmentData(segments[last].Ratio + ratio, sv);
            else
                segments.Add(new SvSegmentData(ratio, sv));
        }

        static bool TryCreateTable(List<SvSegmentData> segments, double? inheritedBase, int maxRows,
            out PatternTable table, out string error)
        {
            table = null;
            error = "";
            if (segments.Count > maxRows)
            {
                error = L.T("取样的有效段数超过数据表上限 ", "The sample exceeds the table’s segment limit of ") + maxRows;
                return false;
            }
            double sumRatio = 0.0;
            double weighted = 0.0;
            foreach (SvSegmentData segment in segments)
            {
                if (!(segment.Ratio > 0.0) || !(segment.Sv > 0.0) || double.IsInfinity(segment.Sv))
                {
                    error = L.T("取样包含无效的段长度或 SV", "The sample contains an invalid segment length or SV.");
                    return false;
                }
                sumRatio += segment.Ratio;
                weighted += segment.Ratio * segment.Sv;
            }
            if (segments.Count == 0 || !(Math.Abs(sumRatio - 1.0) <= SvDetachedSnapshot.RatioSumTolerance))
            {
                error = L.T("取样未覆盖有效时间范围", "The sample does not span a valid time range.");
                return false;
            }
            double baseSpeed = inheritedBase ?? (weighted / sumRatio);
            if (!(baseSpeed > 0.0) || double.IsInfinity(baseSpeed))
            {
                error = L.T("无法计算有效基准速度", "Could not calculate a valid base speed.");
                return false;
            }

            var result = new PatternTable { Base = baseSpeed, KeepAvg = false, PreserveLengthPrecision = true };
            foreach (SvSegmentData segment in segments)
            {
                result.Rows.Add(new NormalRow(segment.Ratio.ToString("R", CultureInfo.InvariantCulture),
                    segment.Sv.ToString("R", CultureInfo.InvariantCulture)));
            }
            table = result;
            return true;
        }
    }
}
