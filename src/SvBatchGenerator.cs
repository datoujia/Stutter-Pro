using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal enum SvBatchRuleMode { Adjacent = 0, FixedLength = 2 }
    internal enum SvBatchLengthUnit { Milliseconds, Measures }

    internal sealed class SvBatchSettings
    {
        public bool UseNotes = true;
        public int? NoteChordMask; // null 表示全部 Note 起点。
        public bool UseBookmarks;
        public bool UseBeatGrid { get { return BeatGridMask != 0; } }
        public bool IncludeLnEnds;
        public SvBatchRuleMode Mode = SvBatchRuleMode.Adjacent;
        public SvBatchLengthUnit LengthUnit = SvBatchLengthUnit.Milliseconds;
        public double Length = 100.0;
        public double? InactiveLength;
        public int BeatGridMask;
        public int HeadPeriodPoints = 1;
        public bool UseMillisecondPeriod;
        public double HeadPeriodMs = 100.0;
        public bool SnapToNote;
        public double SnapToleranceMs = 1.0;
        public int TailCandidateOffset; // 0 表示跟随头部周期长度。
        public double TailCorrection = 1.0;

        internal const int MaxNoteKeys = 18;

        internal SvBatchSettings Clone()
        {
            return (SvBatchSettings)MemberwiseClone();
        }

        internal static double DefaultLength(SvBatchLengthUnit unit)
        {
            return unit == SvBatchLengthUnit.Milliseconds ? 100.0 : 1.0;
        }

        internal double LengthFor(SvBatchLengthUnit unit)
        {
            return unit == LengthUnit ? Length : InactiveLength ?? DefaultLength(unit);
        }

        internal bool TryValidate(out string error)
        {
            error = "";
            if (!Enum.IsDefined(typeof(SvBatchRuleMode), Mode)
                || !Enum.IsDefined(typeof(SvBatchLengthUnit), LengthUnit)) error = L.T("批量规则或长度单位无效", "Invalid batch rule or length unit.");
            else if (!(Length > 0) || double.IsInfinity(Length)) error = L.T("固定长度必须为有限正数", "Fixed length must be finite and positive.");
            else if (InactiveLength.HasValue && (!(InactiveLength.Value > 0)
                || double.IsInfinity(InactiveLength.Value))) error = L.T("另一单位的固定长度无效", "Fixed length in the other unit is invalid.");
            else if (NoteChordMask.HasValue
                && (!UseNotes || NoteChordMask.Value <= 0 || NoteChordMask.Value >= (1 << MaxNoteKeys)))
                error = L.T("Note 押数或书签选择无效", "Invalid note chord size or bookmark selection.");
            else if (!UseMillisecondPeriod && !UseNotes && !UseBeatGrid && !UseBookmarks)
                error = L.T("至少选择一个候选来源", "Select at least one source for candidate points.");
            else if (BeatGridMask < 0 || BeatGridMask > 0xffff) error = L.T("节拍细分选择无效", "Invalid Beat Snap Divisor selection.");
            else if (HeadPeriodPoints <= 0 || !(HeadPeriodMs > 0) || double.IsInfinity(HeadPeriodMs))
                error = L.T("周期长度必须为有限正数", "Period must be finite and positive.");
            else if (!(SnapToleranceMs >= 0) || double.IsInfinity(SnapToleranceMs))
                error = L.T("吸附范围必须为有限非负数", "Snap tolerance must be finite and at least 0.");
            else if (TailCandidateOffset < 0 || TailCandidateOffset > HeadPeriodPoints
                || !(TailCorrection > 0 && TailCorrection <= 1))
                error = L.T("尾部候选点或修正系数无效", "Invalid end candidate offset or length factor.");
            return error.Length == 0;
        }

        internal static bool Same(SvBatchSettings a, SvBatchSettings b)
        {
            if (ReferenceEquals(a, b)) return true;
            return a != null && b != null && a.UseNotes == b.UseNotes
                && a.NoteChordMask == b.NoteChordMask && a.UseBookmarks == b.UseBookmarks
                && a.IncludeLnEnds == b.IncludeLnEnds
                && a.Mode == b.Mode && a.LengthUnit == b.LengthUnit && a.Length == b.Length
                && a.InactiveLength == b.InactiveLength && a.BeatGridMask == b.BeatGridMask
                && a.HeadPeriodPoints == b.HeadPeriodPoints && a.UseMillisecondPeriod == b.UseMillisecondPeriod
                && a.HeadPeriodMs == b.HeadPeriodMs && a.SnapToNote == b.SnapToNote
                && a.SnapToleranceMs == b.SnapToleranceMs && a.TailCandidateOffset == b.TailCandidateOffset
                && a.TailCorrection == b.TailCorrection;
        }
    }

    internal sealed class SvBatchGenerationResult
    {
        readonly SvBatchSettings _settings;
        public readonly double StartMs;
        public readonly double EndMs;
        public readonly int CandidateCount;
        public readonly int SkippedCount;
        public readonly double FixedLengthLimit;
        public IList<SvBatchInterval> Intervals { get; private set; }
        public SvBatchSettings Settings { get { return _settings.Clone(); } }

        internal SvBatchGenerationResult(double start, double end, SvBatchSettings settings,
            List<SvBatchInterval> intervals, int candidateCount, int skippedCount,
            double fixedLengthLimit = double.PositiveInfinity)
        {
            StartMs = start;
            EndMs = end;
            _settings = settings.Clone();
            Intervals = new List<SvBatchInterval>(intervals).AsReadOnly();
            CandidateCount = candidateCount;
            SkippedCount = skippedCount;
            FixedLengthLimit = fixedLengthLimit;
        }
    }

    internal static partial class SvBatchGenerator
    {
        internal const int MaxCandidateCount = 80000;
        internal const int MaxMemberCount = 20000;

        internal static bool TryGenerate(OsuChart chart, double startMs, double endMs, SvBatchSettings settings,
            out SvBatchGenerationResult result, out string error, IList<double> bookmarks = null)
        {
            result = null;
            error = "";
            if (chart == null) { error = L.T("谱面为空", "No beatmap is loaded."); return false; }
            if (!(startMs >= 0 && endMs > startMs) || double.IsInfinity(endMs))
            { error = L.T("批量范围必须有限且满足 0 <= 起点 < 终点", "The batch needs finite times with 0 ≤ start < end."); return false; }
            if (settings == null) { error = L.T("批量设置为空", "Batch settings are missing."); return false; }
            SvBatchSettings options = settings.Clone();
            if (!options.TryValidate(out error)) return false;
            return TryGeneratePeriodic(chart, startMs, endMs, options, bookmarks, out result, out error);
        }

        static bool TryMergeCandidates(List<double> a, List<double> b, out List<double> points, out string error)
        {
            error = "";
            if (a == null || b == null) { points = a ?? b; return true; }
            points = null;
            var merged = new List<double>(Math.Max(a.Count, b.Count));
            int left = 0, right = 0;
            while (left < a.Count || right < b.Count)
            {
                if (merged.Count == MaxCandidateCount)
                { error = L.T("合并后的候选点数量超出预算（", "The number of unique candidate points exceeds the limit (") + MaxCandidateCount + L.T("）", ")."); return false; }
                if (right == b.Count || (left < a.Count && a[left] < b[right]))
                    merged.Add(a[left++]);
                else if (left == a.Count || b[right] < a[left])
                    merged.Add(b[right++]);
                else
                {
                    merged.Add(a[left++]);
                    right++;
                }
            }
            points = merged;
            return true;
        }

        static bool TryGetMeasureEnd(List<OsuTimingPoint> reds, double start, double limit, double length,
            out double end, out string error)
        {
            end = double.PositiveInfinity;
            error = "";
            int index = FindMeasureSegment(reds, start);
            double cursor = start, covered = 0, correction = 0;
            while (cursor < limit)
            {
                OsuTimingPoint red = reds[index];
                double measureMs;
                if (!TryGetMeasureDuration(red, out measureMs, out error)) return false;
                double boundary = index + 1 < reds.Count ? Math.Min(limit, reds[index + 1].TimeExact) : limit;
                double fraction = (boundary - cursor) / measureMs;
                // 补偿分段小节份额的舍入，保持精确接边的结果直接使用红线时间。
                double increment = fraction - correction;
                double nextCovered = covered + increment;
                if (length > nextCovered && TouchesBoundary(boundary + (length - nextCovered) * measureMs, boundary))
                {
                    end = boundary;
                    return true;
                }
                if (length <= nextCovered)
                {
                    if (length == nextCovered) end = boundary;
                    else end = Math.Min(boundary, cursor + (length - covered) * measureMs);
                    if (!(end > cursor))
                    { error = L.T("固定小节无法在当前时间精度下前进", "The measure-based length is too small for the available time precision."); return false; }
                    return true;
                }
                correction = (nextCovered - covered) - increment;
                covered = nextCovered;
                cursor = boundary;
                index++;
            }
            return true;
        }

        static bool TryGetMeasureDuration(OsuTimingPoint red, out double duration, out string error)
        {
            duration = red.BeatLength * red.Meter;
            error = "";
            if (red.Meter > 0 && duration > 0 && !double.IsInfinity(duration)) return true;
            error = L.T("红线的每拍时长或拍号无效，无法计算固定小节", "Could not calculate the fixed length in measures. The red line has an invalid beat length or meter.");
            return false;
        }

        static int FindMeasureSegment(List<OsuTimingPoint> reds, double time)
        {
            int lo = 0, hi = reds.Count - 1;
            while (lo < hi)
            {
                int mid = lo + (hi - lo + 1) / 2;
                if (reds[mid].TimeExact <= time) lo = mid;
                else hi = mid - 1;
            }
            return lo; // 首条红线前沿用首段的每拍时长与拍号。
        }

        static bool MemberBudgetError(out string error)
        {
            error = L.T("单个批量条的成员数超出预算（", "The batch mapping exceeds the member limit (") + MaxMemberCount + L.T("）", ").");
            return false;
        }
    }
}
