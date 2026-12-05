using System;
using System.Collections.Generic;

namespace StutterPro
{
    internal enum SvGradientEdgeMode { Hold, Extrapolate }

    internal sealed class SvGradientKey
    {
        internal readonly int Index;
        internal readonly string SourceSheetId;

        internal SvGradientKey(int index, string sourceSheetId)
        {
            Index = index;
            SourceSheetId = sourceSheetId ?? "";
        }
    }

    internal sealed class SvGradientSettings
    {
        internal readonly double Power;
        internal readonly SvGradientEdgeMode Before, After;
        internal readonly IList<SvGradientKey> Keys;
        internal readonly string FirstSourceSheetId;

        internal SvGradientSettings(double power, SvGradientEdgeMode before, SvGradientEdgeMode after,
            IEnumerable<SvGradientKey> keys)
        {
            Power = power;
            Before = before;
            After = after;
            Keys = new List<SvGradientKey>(keys).AsReadOnly();
            SvGradientKey first = null;
            foreach (SvGradientKey key in Keys)
                if (key != null && (first == null || key.Index < first.Index)) first = key;
            FirstSourceSheetId = first == null ? "" : first.SourceSheetId;
        }

        internal bool ValidFor(int count)
        {
            if (!(Power > 0) || double.IsInfinity(Power) || Keys.Count < 2 || Keys.Count > count
                || count > SvBatchGenerator.MaxMemberCount
                || !Enum.IsDefined(typeof(SvGradientEdgeMode), Before) || !Enum.IsDefined(typeof(SvGradientEdgeMode), After))
                return false;
            var indices = new HashSet<int>();
            foreach (SvGradientKey key in Keys)
            {
                if (key == null || key.Index < 0 || key.Index >= count || !indices.Add(key.Index)
                    || string.IsNullOrEmpty(key.SourceSheetId)) return false;
            }
            return true;
        }

        internal static bool Same(SvGradientSettings left, SvGradientSettings right)
        {
            if (ReferenceEquals(left, right)) return true;
            if (left == null || right == null || left.Power != right.Power || left.Before != right.Before
                || left.After != right.After || left.Keys.Count != right.Keys.Count) return false;
            for (int i = 0; i < left.Keys.Count; i++)
                if (left.Keys[i].Index != right.Keys[i].Index || left.Keys[i].SourceSheetId != right.Keys[i].SourceSheetId) return false;
            return true;
        }
    }

    internal sealed class SvGradientMember
    {
        internal readonly SvDetachedSnapshot Pattern;
        internal readonly bool UsedFallback;

        internal SvGradientMember(SvDetachedSnapshot pattern, bool usedFallback = false)
        {
            Pattern = pattern;
            UsedFallback = usedFallback;
        }
    }

    internal static class SvGradientGenerator
    {
        internal static bool TryResolve(Doc project, SvBatchMappingData mapping,
            out IList<SvGradientMember> members, out string error)
        {
            return TryGenerate(project, mapping.Members.Count, mapping.Gradient.Keys, mapping.Gradient.Power,
                mapping.Gradient.Before, mapping.Gradient.After, out members, out error);
        }

        internal static SvBarData Materialize(SvBarData member, SvGradientMember gradient)
        {
            SvBarData resolved = member.Clone();
            resolved.Detached = true;
            resolved.Snapshot = gradient.Pattern;
            return resolved;
        }

        internal static bool TryGenerate(Doc project, int memberCount, IEnumerable<SvGradientKey> keys, double power,
            SvGradientEdgeMode before, SvGradientEdgeMode after, out IList<SvGradientMember> members, out string error)
        {
            members = null;
            error = "";
            if (project == null || keys == null || memberCount < 2 || memberCount > SvBatchGenerator.MaxMemberCount)
            { error = L.T("渐变需要至少两条可映射的 SV 条，且成员数不能超过单条上限", "A gradient requires at least two mappable SV bars and must stay within the member limit."); return false; }
            if (!(power > 0) || double.IsInfinity(power))
            { error = L.T("渐变的幂必须是有限正数", "Gradient power must be finite and positive."); return false; }
            if (!Enum.IsDefined(typeof(SvGradientEdgeMode), before) || !Enum.IsDefined(typeof(SvGradientEdgeMode), after))
            { error = L.T("渐变的外侧规则无效", "Invalid gradient edge rule."); return false; }

            var sorted = new List<SvGradientKey>();
            var patterns = new Dictionary<string, SvDetachedSnapshot>(StringComparer.Ordinal);
            var used = new HashSet<int>();
            foreach (SvGradientKey key in keys)
            {
                if (key == null || key.Index < 0 || key.Index >= memberCount || !used.Add(key.Index))
                { error = L.T("关键 SV 的条序无效或重复", "A key SV has an invalid or duplicate bar number."); return false; }
                if (!patterns.ContainsKey(key.SourceSheetId))
                {
                    SvDetachedSnapshot pattern;
                    if (!TryReadPattern(project, key.SourceSheetId, out pattern, out error)) return false;
                    patterns.Add(key.SourceSheetId, pattern);
                }
                sorted.Add(key);
            }
            if (sorted.Count < 2) { error = L.T("至少指定两条关键 SV", "Specify at least two key SVs."); return false; }
            sorted.Sort((a, b) => a.Index.CompareTo(b.Index));

            var output = new SvGradientMember[memberCount];
            foreach (SvGradientKey key in sorted)
                output[key.Index] = new SvGradientMember(patterns[key.SourceSheetId]);
            for (int i = 1; i < sorted.Count; i++)
            {
                int from = sorted[i - 1].Index;
                int to = sorted[i].Index;
                SvDetachedSnapshot left = output[from].Pattern;
                SvDetachedSnapshot right = output[to].Pattern;
                if (left.SegmentCount != right.SegmentCount)
                {
                    error = L.T("第 ", "Bar ") + (from + 1) + L.T(" 条与第 ", " and bar ") + (to + 1) + L.T(" 条关键 SV 的图案有效分段数不一致", " use key SV patterns with different numbers of effective segments.");
                    return false;
                }
                for (int j = from + 1; j < to; j++)
                {
                    double weight = Math.Pow((double)(j - from) / (to - from), power);
                    SvDetachedSnapshot generated;
                    if (!TryBlend(left, right, weight, out generated))
                    { error = L.T("第 ", "Bar ") + (j + 1) + L.T(" 条的渐变结果超出有效范围", " has an out-of-range gradient value."); return false; }
                    output[j] = new SvGradientMember(generated);
                }
            }
            FillEdge(output, sorted[0].Index, -1, before);
            FillEdge(output, sorted[sorted.Count - 1].Index, 1, after);
            members = Array.AsReadOnly(output);
            return true;
        }

        static bool TryReadPattern(Doc project, string id, out SvDetachedSnapshot pattern, out string error)
        {
            pattern = null;
            error = "";
            SourcePatternOption source = SourcePatternCatalog.Find(project, id);
            if (source == null || source.State != SourcePatternState.Ok || source.Fragment == null)
            {
                string name = source == null ? L.T("源图案", "Source pattern") : source.DisplayName;
                error = L.T("关键 SV 的图案不可用：", "Key SV pattern is unavailable: ") + name;
                return false;
            }
            var segments = new List<SvSegmentData>(source.Fragment.Segments.Count);
            foreach (PatternFragmentRow row in source.Fragment.Segments)
            {
                if (!IsSupportedSv(row.Sv))
                { error = L.T("关键 SV 的图案速度超出有效范围：", "Key SV pattern speed falls outside the supported range: ") + source.DisplayName; return false; }
                RowKind kind = row.Kind == PatternFragmentKind.Auto ? RowKind.Auto
                    : row.Kind == PatternFragmentKind.Second ? RowKind.Second : RowKind.Manual;
                segments.Add(new SvSegmentData(row.Ratio, row.Sv, kind, row.Order));
            }
            var captured = new SvDetachedSnapshot(source.Fragment.BaseSpeed, segments);
            if (!IsSupportedSv(captured.BaseSpeed) || !captured.Validate().IsValid)
            { error = L.T("关键 SV 的图案存在无效分段或基准速度：", "Key SV pattern has invalid segments or base speed:") + source.DisplayName; return false; }
            pattern = captured;
            return true;
        }

        static void FillEdge(SvGradientMember[] output, int boundary, int direction, SvGradientEdgeMode mode)
        {
            SvDetachedSnapshot edge = output[boundary].Pattern;
            SvDetachedSnapshot inside = output[boundary - direction].Pattern;
            SvDetachedSnapshot lastValid = edge;
            bool fellBack = false;
            for (int i = boundary + direction; i >= 0 && i < output.Length; i += direction)
            {
                if (mode == SvGradientEdgeMode.Extrapolate && !fellBack)
                {
                    SvDetachedSnapshot next;
                    if (TryBlend(edge, inside, -Math.Abs(i - boundary), out next)) lastValid = next;
                    else fellBack = true;
                }
                output[i] = new SvGradientMember(lastValid, fellBack);
            }
        }

        static bool TryBlend(SvDetachedSnapshot start, SvDetachedSnapshot end, double weight, out SvDetachedSnapshot result)
        {
            result = null;
            double baseSpeed = Blend(start.BaseSpeed, end.BaseSpeed, weight);
            if (!IsSupportedSv(baseSpeed)) return false;
            IList<SvSegmentData> a = start.Segments, b = end.Segments;
            var segments = new List<SvSegmentData>(a.Count);
            double sum = 0;
            for (int i = 0; i < a.Count; i++)
            {
                double length = Blend(a[i].Ratio, b[i].Ratio, weight);
                if (!(length > 0) || double.IsInfinity(length)) return false;
                double distance = Blend(a[i].Ratio * a[i].Sv, b[i].Ratio * b[i].Sv, weight);
                double speed = distance / length;
                if (!IsSupportedSv(speed)) return false;
                segments.Add(new SvSegmentData(length, speed, RowKind.Manual, i));
                sum += length;
            }
            if (Math.Abs(sum - 1) > SvDetachedSnapshot.RatioSumTolerance) return false;
            result = new SvDetachedSnapshot(baseSpeed, segments);
            return true;
        }

        static double Blend(double start, double end, double weight)
        {
            return start + (end - start) * weight;
        }

        static bool IsSupportedSv(double speed) { return speed >= 0.01 && speed <= 10; }
    }
}
