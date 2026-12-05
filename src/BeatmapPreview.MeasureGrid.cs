using System;
using System.Collections.Generic;

namespace StutterPro
{
    // A bounded, phase-preserving timing query shared by measure mode and endpoint hints.
    // It never expands the chart into a full-song grid.
    internal sealed class PreviewBeatTiming
    {
        readonly List<OsuTimingPoint> _reds = new List<OsuTimingPoint>();
        internal PreviewBeatTiming(OsuChart chart)
        {
            if (chart == null) return;
            foreach (OsuTimingPoint red in chart.UninheritedPoints)
                if (red.BeatLength > .0001 && !double.IsInfinity(red.BeatLength) &&
                    !double.IsNaN(red.TimeExact) && !double.IsInfinity(red.TimeExact)) _reds.Add(red);
        }

        int Segment(double time)
        {
            int lo = 0, hi = _reds.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (_reds[mid].TimeExact <= time) lo = mid + 1; else hi = mid;
            }
            return Math.Max(0, lo - 1);
        }

        double End(int segment) { return segment + 1 < _reds.Count ? _reds[segment + 1].TimeExact : double.PositiveInfinity; }
        static double MeasureStep(OsuTimingPoint red) { return red.BeatLength * Math.Max(1, red.Meter); }

        internal List<double> Measures(double from, double to, bool visibleOnly = false)
        {
            var result = new List<double>();
            if (_reds.Count == 0 || to < from || double.IsNaN(from) || double.IsNaN(to)) return result;
            for (int i = Segment(from); i < _reds.Count && result.Count < 40001; i++)
            {
                OsuTimingPoint red = _reds[i];
                double end = End(i), step = MeasureStep(red);
                if ((i > 0 && red.TimeExact > to) || !(step > .0001) || double.IsInfinity(step)) break;
                double k = Math.Ceiling((from - red.TimeExact) / step);
                if (i > 0) k = Math.Max(0, k);
                for (; result.Count < 40001; k++)
                {
                    double time = red.TimeExact + k * step;
                    if (time >= end || time > to) break;
                    bool omitted = visibleOnly && k == 0 && red.OmitFirstBarline;
                    if (!omitted && time >= from && (result.Count == 0 || time - result[result.Count - 1] > 1e-6)) result.Add(time);
                    // Below double's precision a next tick can equal the previous tick.
                    if (red.TimeExact + (k + 1) * step <= time) break;
                }
            }
            return result;
        }

        internal double SnapMeasure(double time)
        {
            return SnapBeat(time, 0);
        }

        internal double SnapBeat(double time, int divisor)
        {
            if (_reds.Count == 0 || double.IsNaN(time) || double.IsInfinity(time)) return time;
            int segment = Segment(time);
            double best = time, distance = double.PositiveInfinity;
            for (int i = Math.Max(0, segment - 1); i <= Math.Min(_reds.Count - 1, segment + 1); i++)
            {
                OsuTimingPoint red = _reds[i];
                double step = divisor == 0 ? MeasureStep(red) : red.BeatLength / divisor;
                double end = End(i);
                if (!(step > .0001) || double.IsInfinity(step)) continue;
                double k = Math.Floor((time - red.TimeExact) / step);
                if (i > 0) k = Math.Max(0, k);
                if (!double.IsInfinity(end)) k = Math.Min(k, Math.Ceiling((end - red.TimeExact) / step) - 1);
                for (int offset = 0; offset <= 1; offset++)
                {
                    double index = k + offset, candidate = red.TimeExact + index * step;
                    if ((i > 0 && index < 0) || candidate >= end) continue;
                    double delta = Math.Abs(candidate - time);
                    if (delta < distance || (delta == distance && candidate < best)) { best = candidate; distance = delta; }
                }
            }
            return best;
        }

        internal bool IsAligned(int millisecond)
        {
            if (_reds.Count == 0) return false;
            double upper = (double)millisecond + 1;
            for (int i = Segment(millisecond); i < _reds.Count; i++)
            {
                OsuTimingPoint red = _reds[i];
                if (i > 0 && red.TimeExact >= upper) break;
                double end = End(i);
                for (int divisor = 1; divisor <= 16; divisor++)
                {
                    // Exactly the arithmetic used by OsuChart.BeatLinesExact.
                    double step = red.BeatLength / divisor;
                    if (step <= .0001) continue;
                    double near = Math.Floor((millisecond - red.TimeExact) / step);
                    for (int offset = -1; offset <= 2; offset++)
                    {
                        double index = near + offset;
                        if (i > 0 && index < 0) continue;
                        double tick = red.TimeExact + index * step;
                        if (tick >= end || tick < millisecond || tick >= upper) continue;
                        if (OsuChart.TruncateTime(tick) == millisecond) return true;
                    }
                }
            }
            return false;
        }
    }

    internal partial class BeatmapPreview
    {
        PreviewBeatTiming _previewBeatTiming;
        int _previewBeatTimingGeneration = -1;
        PreviewBeatTiming CurrentBeatTiming()
        {
            if (_previewBeatTiming == null || _previewBeatTimingGeneration != _chartGeneration)
            {
                _previewBeatTiming = new PreviewBeatTiming(_chart);
                _previewBeatTimingGeneration = _chartGeneration;
                _noteAlignmentCache.Clear();
            }
            return _previewBeatTiming;
        }

        List<GridLine> BuildMeasureGridLines(double from, double to)
        {
            var result = new List<GridLine>();
            foreach (double exact in CurrentBeatTiming().Measures(Math.Floor(from) - 2, Math.Ceiling(to) + 2, true))
                result.Add(new GridLine { Time = OsuChart.TruncateTime(exact), ExactTime = exact, Kind = 2, Denom = 1 });
            return result;
        }

        double SnapMeasureTime(double time) { return CurrentBeatTiming().SnapMeasure(time); }
        List<double> MeasureBeatLines(int from, int to) { return CurrentBeatTiming().Measures(from, to); }
        float GridRenderWidth(int kind)
        {
            bool thick = kind == 2 && _divisor != 0;
            return _gpuLayoutActive ? PreviewLayoutPixel(thick ? 3f : 1f) : GridLineWidth(thick);
        }
        static double GridDensityStep(int divisor, double minimumBeat) { return divisor == 0 ? minimumBeat : minimumBeat / divisor; }
    }
}
