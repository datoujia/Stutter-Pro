using System;
using System.Collections.Generic;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_89()
        {
            Console.WriteLine("---- 89. S2 批量区间规划 ----");
            CheckBatchCandidateIntervals();
            CheckBatchTimePointSources();
            CheckBatchMeasureBoundary();
            CheckBatchGridEndpoint();
            CheckPeriodicBatchRules();
            var decimalPeriod = new SvBatchSettings { UseMillisecondPeriod = true, HeadPeriodMs = 0.1 };
            SvBatchGenerationResult touching;
            string boundaryError;
            Check("batch: decimal period includes its final pair at the outer boundary",
                SvBatchGenerator.TryGenerate(new OsuChart(), 0, 0.3, decimalPeriod, out touching, out boundaryError)
                && touching.Intervals.Count == 3 && touching.Intervals[2].EndMs == 0.3, boundaryError);
            Check("batch: a genuinely too-short range excludes the final pair",
                SvBatchGenerator.TryGenerate(new OsuChart(), 0, 0.29999, decimalPeriod, out touching, out boundaryError)
                && touching.Intervals.Count == 2, boundaryError);
            CheckBatchChordAndBookmarkCandidates();
            CheckSettingsDropDownKeys();
        }

        static void CheckBatchGridEndpoint()
        {
            var chart = new OsuChart();
            var red = new OsuTimingPoint { TimeExact = 0.25, BeatLength = 313.125, Meter = 4, Uninherited = true };
            chart.TimingPoints.Add(red);
            chart.UninheritedPoints.Add(red);
            chart.HitObjects.Add(new OsuHitObject { Time = 1000, EndTime = 1000, Type = 1 });
            using (var preview = new BeatmapPreview())
            {
                preview.SetChart(chart);
                var lines = preview.BuildGridLines(0, 320, 2);
                var tail = lines[lines.Count - 1];
                var settings = new SvBatchSettings { UseNotes = false, BeatGridMask = 2 };
                SvBatchGenerationResult result;
                string error;
                Check("batch: a fractional preview grid endpoint includes its final member",
                    tail.Time == 313 && tail.ExactTime == 313.375
                    && SvBatchGenerator.TryGenerate(chart, lines[0].ExactTime, tail.ExactTime, settings, out result, out error)
                    && result.Intervals.Count == 2 && result.Intervals[1].EndMs == tail.ExactTime, "");
            }
        }

        static void CheckBatchCandidateIntervals()
        {
            var chart = new OsuChart();
            var settings = new SvBatchSettings { UseNotes = false, UseBookmarks = true };
            SvBatchGenerationResult result;
            string error;
            double[] unordered = { 5, 2, 4, 1, 2, 3, 4 };
            Check("S2 adjacent pairs are sorted and merge exact duplicate points",
                SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error, unordered)
                && result.CandidateCount == 5 && result.Intervals.Count == 4
                && BatchIntervalEquals(result.Intervals[0], 1, 2) && BatchIntervalEquals(result.Intervals[1], 2, 3)
                && BatchIntervalEquals(result.Intervals[2], 3, 4) && BatchIntervalEquals(result.Intervals[3], 4, 5), error);
            settings.HeadPeriodPoints = 2;
            settings.TailCandidateOffset = 1;
            Check("S2 every other head takes the following point and skips an unpaired final head",
                SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error, unordered)
                && result.Intervals.Count == 2 && result.SkippedCount == 1
                && BatchIntervalEquals(result.Intervals[0], 1, 2) && BatchIntervalEquals(result.Intervals[1], 3, 4), error);
            Check("S2 every other head preserves all complete disjoint pairs",
                SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error, new double[] { 1, 2, 3, 4, 5, 6 })
                && result.Intervals.Count == 3 && result.SkippedCount == 0 && BatchIntervalEquals(result.Intervals[2], 5, 6), error);
            Check("S2 singleton and empty candidate set produce no implicit interval",
                SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error, new[] { 2.125 })
                && result.Intervals.Count == 0 && result.SkippedCount == 1
                && SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error)
                && result.Intervals.Count == 0 && result.SkippedCount == 0, error);
            Check("S2 distinct sub-millisecond points are not merged or rounded",
                SvBatchGenerator.TryGenerate(chart, 0, 101, settings, out result, out error, new[] { 99.9999, 100.0001, 99.9999 })
                && result.Intervals.Count == 1 && BatchIntervalEquals(result.Intervals[0], 99.9999, 100.0001), error);
            Check("S2 invalid bookmark candidates return no partial result",
                !SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error, new[] { 1.0, 2.0, double.NaN })
                && result == null, error);
            settings.Mode = (SvBatchRuleMode)1;
            Check("S2 unsupported interval mode returns no result",
                !SvBatchGenerator.TryGenerate(chart, 0, 6, settings, out result, out error, unordered) && result == null, error);
            settings.Mode = SvBatchRuleMode.FixedLength;
            settings.Length = 1;
            Check("S2 fixed duration rejects an unrepresentable endpoint",
                !SvBatchGenerator.TryGenerate(chart, 1e300, 1e301, settings, out result, out error, new[] { 1e300 })
                && result == null, error);
        }

        static void CheckBatchMeasureBoundary()
        {
            var chart = new OsuChart();
            chart.HitObjects.Add(new OsuHitObject { Time = 0, EndTime = 0, Type = 1 });
            chart.HitObjects.Add(new OsuHitObject { Time = 200, EndTime = 200, Type = 1 });
            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 0, BeatLength = 100, Meter = 3, FileOrder = 0, Uninherited = true });
            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 100, BeatLength = 50, Meter = 3, FileOrder = 1, Uninherited = true });
            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 200, BeatLength = 50, Meter = 4, FileOrder = 2, Uninherited = true });
            var options = new SvBatchSettings
                { Mode = SvBatchRuleMode.FixedLength, LengthUnit = SvBatchLengthUnit.Measures, Length = 1 };
            SvBatchGenerationResult result;
            string error;
            Check("S2 one measure can reach the next red line exactly and allow a touching interval",
                SvBatchGenerator.TryGenerate(chart, 0, 400, options, out result, out error)
                && result.SkippedCount == 0 && result.Intervals.Count == 2
                && BatchIntervalEquals(result.Intervals[0], 0, 200)
                && BatchIntervalEquals(result.Intervals[1], 200, 400), error);
            options.Length = 1.25;
            OsuHitObject second = chart.HitObjects[1];
            chart.HitObjects.RemoveAt(1);
            Check("S2 fixed measures keep the exact endpoint when part of a third meter segment is consumed",
                SvBatchGenerator.TryGenerate(chart, 0, 400, options, out result, out error)
                && result.SkippedCount == 0 && result.Intervals.Count == 1
                && BatchIntervalEquals(result.Intervals[0], 0, 250), error);
            chart.HitObjects.Add(second);
            Check("S2 periodic fixed measure bound integrates meter changes and allows exact contact",
                SvBatchGenerator.TryGenerate(chart, 0, 250, options, out result, out error)
                && result.FixedLengthLimit == 1 && result.Settings.Length == 1 && options.Length == 1.25
                && result.SkippedCount == 1 && result.Intervals.Count == 1
                && BatchIntervalEquals(result.Intervals[0], 0, 200), error);
        }

        static void CheckPeriodicBatchRules()
        {
            var chart = new OsuChart();
            foreach (int time in new[] { 0, 100, 200, 300, 400, 500 })
                chart.HitObjects.Add(new OsuHitObject { Time = time, EndTime = time, Type = 1 });
            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 0.125, BeatLength = 487.137, FileOrder = 0, Uninherited = true });
            List<double> ninths, both;
            string error;
            int ninth = 1 << 8, third = 1 << 2;
            Check("S2 subdivisions that share a rational beat phase produce identical times",
                SvBatchTimePoints.TryCollectBeatGrids(chart, 0, 900, ninth, 200, out ninths, out error)
                && SvBatchTimePoints.TryCollectBeatGrids(chart, 0, 900, ninth | third, 200, out both, out error)
                && ninths.Count == both.Count && ninths.TrueForAll(point => both.BinarySearch(point) >= 0), error);

            var options = new SvBatchSettings();
            options.HeadPeriodPoints = 3;
            options.TailCandidateOffset = 2;
            options.TailCorrection = 0.5;
            SvBatchGenerationResult result;
            Check("S2 every third point takes the second subsequent point, then corrects the distance",
                SvBatchGenerator.TryGenerate(chart, 0, 500, options, out result, out error)
                && result.SkippedCount == 0 && result.Intervals.Count == 2
                && BatchIntervalEquals(result.Intervals[0], 0, 100)
                && BatchIntervalEquals(result.Intervals[1], 300, 400), error);
            Check("S2 a raw tail beyond the range is skipped even if the correction would fit",
                SvBatchGenerator.TryGenerate(chart, 0, 499, options, out result, out error)
                && result.SkippedCount == 1 && result.Intervals.Count == 1, error);
            options.Mode = SvBatchRuleMode.FixedLength;
            options.HeadPeriodPoints = 1;
            options.TailCandidateOffset = 0;
            options.Length = 250;
            Check("S2 fixed milliseconds clamp to the shortest head gap, excluding the final remainder",
                SvBatchGenerator.TryGenerate(chart, 0, 450, options, out result, out error)
                && result.FixedLengthLimit == 100 && result.Settings.Length == 100 && options.Length == 250
                && result.Intervals.Count == 4 && result.SkippedCount == 1
                && BatchIntervalEquals(result.Intervals[3], 300, 400), error);

            chart.HitObjects.Clear();
            foreach (int time in new[] { 99, 101, 201 })
                chart.HitObjects.Add(new OsuHitObject { Time = time, EndTime = time, Type = 1 });
            options.Mode = SvBatchRuleMode.Adjacent;
            options.UseMillisecondPeriod = options.SnapToNote = true;
            options.UseNotes = false;
            Check("S2 millisecond heads snap to the nearest note, preferring earlier on a tie",
                SvBatchGenerator.TryGenerate(chart, 0, 300, options, out result, out error)
                && result.Intervals.Count == 3 && result.SkippedCount == 0
                && BatchIntervalEquals(result.Intervals[0], 0, 49.5)
                && BatchIntervalEquals(result.Intervals[1], 99, 150)
                && BatchIntervalEquals(result.Intervals[2], 201, 250.5), error);
        }

        static bool BatchIntervalEquals(SvBatchInterval interval, double start, double end)
        {
            return interval.StartMs == start && interval.EndMs == end;
        }

        static void CheckBatchChordAndBookmarkCandidates()
        {
            var chart = new OsuChart { Keys = 4 };
            chart.HitObjects.Add(new OsuHitObject { Time = 50, EndTime = 175, Column = 3, Type = 128 });
            chart.HitObjects.Add(new OsuHitObject { Time = 100, EndTime = 200, Column = 1, Type = 128 });
            chart.HitObjects.Add(new OsuHitObject { Time = 100, EndTime = 100, Column = 1, Type = 1 });
            chart.HitObjects.Add(new OsuHitObject { Time = 100, EndTime = 100, Column = 0, Type = 1 });
            chart.HitObjects.Add(new OsuHitObject { Time = 200, EndTime = 200, Column = 0, Type = 1 });
            for (int lane = 0; lane < 3; lane++)
                chart.HitObjects.Add(new OsuHitObject { Time = 300, EndTime = 300, Column = lane, Type = 1 });
            for (int lane = 0; lane < 2; lane++)
                chart.HitObjects.Add(new OsuHitObject { Time = 350, EndTime = 350, Column = lane, Type = 1 });
            chart.HitObjects.Add(new OsuHitObject { Time = 400, EndTime = 400, Column = 2, Type = 1 });
            chart.UninheritedPoints.Add(new OsuTimingPoint { TimeExact = 100, BeatLength = 100, Uninherited = true });
            var bookmarks = new[] { 99.99, 100.0, 175.0, 175.125, 350.0, 400.0, 401.0 };
            SvBatchGenerationResult result;
            string error;
            var options = new SvBatchSettings();
            options.NoteChordMask = 1 << 1;
            Check("S2 chord candidates include LN heads and count distinct lanes rather than duplicate same-lane notes",
                SvBatchGenerator.TryGenerate(chart, 100, 400, options, out result, out error, bookmarks)
                && result.CandidateCount == 2 && result.Intervals.Count == 1
                && BatchIntervalEquals(result.Intervals[0], 100, 350), error);
            options.IncludeLnEnds = true;
            Check("S2 LN tails are independent of chord size and may cross the selected range start",
                SvBatchGenerator.TryGenerate(chart, 100, 400, options, out result, out error)
                && result.CandidateCount == 4 && result.Intervals.Count == 3
                && BatchIntervalEquals(result.Intervals[0], 100, 175)
                && BatchIntervalEquals(result.Intervals[1], 175, 200), error);
            options.UseBookmarks = true;
            options.BeatGridMask = 1;
            Check("S2 bookmarks, grid, chords and LN tails merge exact duplicates and preserve fractional marks",
                SvBatchGenerator.TryGenerate(chart, 100, 400, options, out result, out error, bookmarks)
                && result.CandidateCount == 7 && result.Intervals.Count == 6
                && BatchIntervalEquals(result.Intervals[1], 175, 175.125)
                && BatchIntervalEquals(result.Intervals[2], 175.125, 200)
                && BatchIntervalEquals(result.Intervals[5], 350, 400), error);
            options.UseNotes = false;
            options.NoteChordMask = null;
            options.BeatGridMask = 0;
            Check("S2 bookmarks can be the sole source and both range endpoints are included",
                SvBatchGenerator.TryGenerate(chart, 100, 400, options, out result, out error, bookmarks)
                && result.CandidateCount == 5 && result.Intervals.Count == 4
                && BatchIntervalEquals(result.Intervals[0], 100, 175)
                && BatchIntervalEquals(result.Intervals[3], 350, 400), error);
            options.UseNotes = options.UseMillisecondPeriod = options.SnapToNote = true;
            options.NoteChordMask = 1 << 1;
            Check("S2 milliseconds still snap to all note heads and ignore bookmark and chord candidate settings",
                SvBatchGenerator.TryGenerate(chart, 99, 401, options, out result, out error, bookmarks)
                && result.CandidateCount == 4 && result.Intervals.Count == 3
                && BatchIntervalEquals(result.Intervals[0], 100, 200)
                && BatchIntervalEquals(result.Intervals[2], 300, 400), error);
            Check("S2 default candidates include all note heads and leave bookmarks opt-in",
                SvBatchGenerator.TryGenerate(chart, 100, 400, new SvBatchSettings(), out result, out error, bookmarks)
                && result.CandidateCount == 5 && result.Intervals.Count == 4
                && result.Settings.NoteChordMask == null && !result.Settings.UseBookmarks, error);
        }

        static void CheckBatchTimePointSources()
        {
            var chart = new OsuChart();
            chart.HitObjects.Add(new OsuHitObject { Time = 90, EndTime = 150, Type = 128 });
            chart.HitObjects.Add(new OsuHitObject { Time = 100, EndTime = 100, Type = 1 });
            chart.HitObjects.Add(new OsuHitObject { Time = 100, EndTime = 180, Type = 128 });
            List<double> points;
            string error;
            Check("S2 note candidates merge a chord and preserve a range-crossing LN tail when enabled",
                SvBatchTimePoints.TryCollectNotes(chart, 100, 150, false, 1, out points, out error)
                && points.Count == 1 && points[0] == 100
                && SvBatchTimePoints.TryCollectNotes(chart, 100, 150, true, 2, out points, out error)
                && points.Count == 2 && points[0] == 100 && points[1] == 150, error);

            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 10.5, BeatLength = 3, FileOrder = 0, Uninherited = true });
            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 10.25, BeatLength = 5, FileOrder = 1, Uninherited = true });
            chart.UninheritedPoints.Add(new OsuTimingPoint
                { TimeExact = 10.5, BeatLength = 2, FileOrder = 2, Uninherited = true });
            Check("S2 grid follows exact redline phase and the later file record at the same time",
                SvBatchTimePoints.TryCollectBeatGrids(chart, 10, 13, 1 << 1, 4, out points, out error)
                && points.Count == 4 && points[0] == 10.25 && points[1] == 10.5
                && points[2] == 11.5 && points[3] == 12.5, error);
            Check("S2 grid budget exhaustion returns no truncated candidate set",
                !SvBatchTimePoints.TryCollectBeatGrids(chart, 10, 13, 1 << 1, 3, out points, out error)
                && points == null && error.Length != 0, error);
        }
    }
}
