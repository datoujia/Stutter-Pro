using System;
using System.Collections.Generic;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_96()
        {
            Console.WriteLine("---- 96. S3 滤镜越界补偿 ----");
            OsuChart chart = FilterNotes(0, 100, 200);
            var a = FilterSegments(new[] { 0.0, 20 }, new[] { 0.005, 0.02 });
            SvFilterCompensation.Apply(a, chart, FilterRanges(false, 0, 20));
            Check("S3 lower fallback moves the existing line without adding a boundary line",
                a.Count == 2 && FilterNear(a[1].StartMs, 30) && a[1].Sv == 0.02
                && FilterNear(FilterDistance(a, chart, 0, 100), 1.7)
                && FilterNear(FilterDistance(a, chart, 100, 200), 2), "");

            var b = FilterSegments(new[] { 0.0, 20, 70 }, new[] { 0.005, 0.02, 0.02 });
            SvFilterCompensation.Apply(b, chart, FilterRanges(false, 0, 20));
            Check("S3 B adjusts only the 50 ms green with no effect past the next Note",
                b.Count == 3 && b[1].StartMs == 20 && FilterNear(b[1].Sv, 0.018)
                && b[2].StartMs == 70 && b[2].Sv == 0.02
                && FilterNear(FilterDistance(b, chart, 0, 100), 1.7)
                && FilterNear(FilterDistance(b, chart, 100, 200), 2), "");

            var noLeftLeak = FilterSegments(new[] { -10.0, 30, 50, 100 }, new[] { 0.02, 0.005, 0.02, 1 });
            SvFilterCompensation.Apply(noLeftLeak, chart, FilterRanges(false, 30, 50));
            Check("S3 B cannot lower a green which began in the previous interval",
                noLeftLeak[0].StartMs == -10 && noLeftLeak[0].Sv == 0.02
                && FilterNear(noLeftLeak[2].Sv, 0.018)
                && FilterNear(FilterDistance(noLeftLeak, chart, 0, 100), 1.7), "");

            chart.UninheritedPoints.Add(new OsuTimingPoint { TimeExact = 0, BeatLength = 600, Uninherited = true });
            chart.UninheritedPoints.Add(new OsuTimingPoint { TimeExact = 20, BeatLength = 300, Uninherited = true });
            var cross = FilterSegments(new[] { 0.0, 20 }, new[] { 14.0, 4 });
            SvFilterCompensation.Apply(cross, chart, FilterRanges(false, 0, 20));
            Check("S3 A expansion uses BPM at the donated time",
                cross.Count == 2 && FilterNear(cross[1].StartMs, 20 + 20.0 / 3)
                && FilterNear(FilterDistance(cross, chart, 0, 100), 920)
                && FilterNear(FilterDistance(cross, chart, 100, 200), 800), "");

            chart = FilterNotes(0, 100);
            var weighted = FilterSegments(new[] { 0.0, 10, 30, 40 }, new[] { 14.0, 4, 12, 4 });
            SvFilterCompensation.Apply(weighted, chart, FilterRanges(false, 0, 40));
            Check("S3 independent overflow runs expand in overshoot-times-duration proportion",
                weighted.Count == 4 && FilterNear(weighted[1].StartMs, 10 + 40.0 / 6)
                && FilterNear(weighted[3].StartMs, 40 + 20.0 / 6)
                && FilterNear(FilterDistance(weighted, chart, 0, 100), 580), "");

            var saturated = FilterSegments(new[] { 0.0, 80 }, new[] { 14.0, 4 });
            SvFilterCompensation.Apply(saturated, chart, FilterRanges(false, 0, 80));
            Check("S3 unreachable high target saturates only through the right Note",
                saturated.Count == 2 && saturated[0].Sv == 10 && saturated[1].StartMs == 100 && saturated[1].Sv == 4
                && FilterNear(FilterDistance(saturated, chart, 0, 100), 1000), "");

            var lower = FilterSegments(new[] { 0.0, 20, 100 }, new[] { 0.005, 0.009, 0.5 });
            SvFilterCompensation.Apply(lower, chart, FilterRanges(false, 0, 100));
            Check("S3 unreachable low target saturates at 0.01",
                lower.Count == 2 && lower[0].Sv == 0.01 && lower[1].StartMs == 100 && lower[1].Sv == 0.5
                && FilterNear(FilterDistance(lower, chart, 0, 100), 1), "");

            chart = FilterNotes(0, 100, 100, 200);
            var spanning = FilterSegments(new[] { 0.0, 80, 120 }, new[] { 4.0, 14, 4 });
            SvFilterCompensation.Apply(spanning, chart, FilterRanges(false, 80, 120));
            Check("S3 same-time chord makes one cut and both gaps compensate independently",
                spanning.Count == 3 && FilterNear(spanning[1].StartMs, 80 - 80.0 / 6)
                && FilterNear(spanning[2].StartMs, 120 + 80.0 / 6)
                && FilterNear(FilterDistance(spanning, chart, 0, 100), 600)
                && FilterNear(FilterDistance(spanning, chart, 100, 200), 600), "");

            chart = FilterNotes(0, 100);
            chart.HitObjects[0].Type = 128;
            chart.HitObjects[0].EndTime = 20;
            var lnOn = FilterSegments(new[] { 0.0, 20 }, new[] { 14.0, 4 });
            var lnOff = FilterSegments(new[] { 0.0, 20 }, new[] { 14.0, 4 });
            SvFilterCompensation.Apply(lnOn, chart, FilterRanges(true, 0, 20));
            SvFilterCompensation.Apply(lnOff, chart, FilterRanges(false, 0, 20));
            Check("S3 LN tail is a compensation cut only when opted in",
                lnOn.Count == 2 && lnOn[1].StartMs == 20
                && lnOff.Count == 2 && FilterNear(lnOff[1].StartMs, 20 + 80.0 / 6)
                && FilterNear(FilterDistance(lnOn, chart, 20, 100), 320), "");

            chart = FilterNotes(0);
            var isolated = FilterSegments(new[] { -10.0, 0, 100 }, new[] { 0.005, double.PositiveInfinity, 1 });
            SvFilterCompensation.Apply(isolated, chart, FilterRanges(false, -10, 100));
            Check("S3 without an adjacent Note pair the output simply clamps",
                isolated.Count == 3 && isolated[0].Sv == 0.01 && isolated[1].Sv == 10 && isolated[2].Sv == 1, "");
        }

        static OsuChart FilterNotes(params int[] times)
        {
            var chart = new OsuChart();
            foreach (int time in times)
                chart.HitObjects.Add(new OsuHitObject { Time = time, EndTime = time, Type = 1 });
            return chart;
        }

        static List<SvFilterSegment> FilterSegments(double[] starts, double[] values)
        {
            var segments = new List<SvFilterSegment>();
            for (int i = 0; i < starts.Length; i++)
                segments.Add(new SvFilterSegment(starts[i],
                    i + 1 < starts.Length ? starts[i + 1] : double.PositiveInfinity, values[i], true));
            return segments;
        }

        static IList<SvFilterData> FilterRanges(bool includeTail, double start, double end)
        {
            return new[] { new SvFilterData("case", start, end, new SvFilterSettings(1, null, null, null, null, includeTail)) };
        }

        static double FilterDistance(List<SvFilterSegment> segments, OsuChart chart, double start, double end)
        {
            double distance = 0;
            foreach (SvFilterSegment segment in segments)
            {
                double lo = Math.Max(start, segment.StartMs), hi = Math.Min(end, segment.EndMs);
                if (lo >= hi) continue;
                double bpm = chart.UninheritedPoints.Count == 0 ? 100 : chart.UninheritedPoints[0].Bpm;
                foreach (OsuTimingPoint red in chart.UninheritedPoints)
                {
                    if (red.TimeExact >= hi) break;
                    if (red.TimeExact > lo)
                    {
                        distance += (red.TimeExact - lo) * (bpm / 100) * segment.Sv;
                        lo = red.TimeExact;
                    }
                    bpm = red.Bpm;
                }
                distance += (hi - lo) * (bpm / 100) * segment.Sv;
            }
            return distance;
        }

        static bool FilterNear(double actual, double expected)
        {
            return Math.Abs(actual - expected) <= 1e-8;
        }
    }
}
