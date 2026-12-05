using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StutterPro
{
    /// <summary>
    /// T304/CR-083：原谱 osu 有效 SV 的一段绝对时间阶梯。
    /// StartMs→EndMs（下→上时间方向），Sv 为已按 CR-073 clamp 的显示值。
    /// </summary>
    internal sealed class OsuSvCurveSegment
    {
        public readonly double StartMs;
        public readonly double EndMs;
        public readonly double Sv;

        internal OsuSvCurveSegment(double startMs, double endMs, double sv)
        {
            StartMs = startMs;
            EndMs = endMs;
            Sv = sv;
        }
    }

    /// <summary>T304/S1.2：只读全谱 base 事件（供合成 adapter，不复制投影排序/clamp）。</summary>
    internal enum OsuSvBaseEventKind
    {
        Initial,
        Red,
        Green
    }

    internal sealed class OsuSvBaseEvent
    {
        public readonly double TimeMs;
        public readonly double Sv;
        public readonly OsuSvBaseEventKind Kind;
        public readonly string Identity;

        internal OsuSvBaseEvent(double timeMs, double sv, OsuSvBaseEventKind kind, string identity)
        {
            TimeMs = timeMs;
            Sv = sv;
            Kind = kind;
            Identity = identity ?? "";
        }
    }

    /// <summary>
    /// T304/S1.2：只读原谱有效 SV 投影。数据只来自 OsuChart.TimingPoints（TimeExact/Uninherited/Sv）；
    /// 不写 OsuChart/OsuTimingPoint/模型/保存。CR-073 仅对派生显示值 clamp [0.01,10]。
    /// </summary>
    internal sealed class OsuSvProjection
    {
        public readonly double MinSv;
        public readonly double MaxSv;
        public readonly double VisibleStartMs;
        public readonly double VisibleEndMs;
        public readonly IList<OsuSvCurveSegment> Segments;

        OsuSvProjection(double minSv, double maxSv, double visibleStartMs, double visibleEndMs,
            List<OsuSvCurveSegment> segments)
        {
            MinSv = minSv;
            MaxSv = maxSv;
            VisibleStartMs = visibleStartMs;
            VisibleEndMs = visibleEndMs;
            Segments = new ReadOnlyCollection<OsuSvCurveSegment>(segments);
        }

        /// <summary>
        /// Preview-owned index for an OsuChart read-only lifetime. A new chart reference or
        /// ChartGeneration rebuilds it; arbitrary/mutable callers retain uncached TryBuild.
        /// Store value snapshots, not mutable timing-point references. Same-TimeExact last
        /// item wins, including red resets; retain every distinct boundary even at equal SV.
        /// Hot projection costs O(log N + K), allocating only the K visible segments.
        /// </summary>
        internal sealed class ViewCache
        {
            OsuChart _chart;
            long _generation;
            double[] _times;
            double[] _values;
            double _min, _max;
            internal int BuildCount { get; private set; }

            internal double MinSv { get { return _min; } }
            internal double MaxSv { get { return _max; } }

            internal void SetEffectiveEvents(IList<CompositeEvent> events)
            {
                var times = new List<double>();
                var values = new List<double>();
                foreach (CompositeEvent item in events)
                {
                    int last = times.Count - 1;
                    if (last >= 0 && times[last] == item.TimeMs) values[last] = item.Sv;
                    else { times.Add(item.TimeMs); values.Add(item.Sv); }
                }
                _times = times.ToArray();
                _values = values.ToArray();
                _min = _max = 1;
                foreach (double value in _values)
                {
                    _min = Math.Min(_min, value);
                    _max = Math.Max(_max, value);
                }
            }

            public bool TryBuild(OsuChart chart, long generation, double start, double end,
                out OsuSvProjection projection, out string error)
            {
                projection = null;
                error = "";
                if (chart == null)
                {
                    _chart = null; _times = null; _values = null;
                    error = L.T("chart 为空", "Missing beatmap");
                    return false;
                }
                if (!IsFinite(start) || !IsFinite(end) || !(end > start))
                {
                    error = L.T("可见窗口必须为有限值且 StartMs < EndMs", "The visible time range must be finite and start before it ends");
                    return false;
                }
                if (!object.ReferenceEquals(chart, _chart) || generation != _generation || _times == null)
                {
                    List<OsuTimingPoint> points = BuildTimingOrder(chart);
                    List<double> times = new List<double>();
                    List<double> values = new List<double>();
                    ComputeRange(points, out _min, out _max);
                    for (int i = 0; i < points.Count; i++)
                    {
                        double time = points[i].TimeExact;
                        double value = DisplaySv(points[i]);
                        if (times.Count > 0 && times[times.Count - 1] == time)
                            values[values.Count - 1] = value;
                        else { times.Add(time); values.Add(value); }
                    }
                    _times = times.ToArray(); _values = values.ToArray();
                    _chart = chart; _generation = generation;
                    BuildCount++;
                }
                return TryBuildWindow(start, end, out projection);
            }

            internal bool TryBuildWindow(double start, double end, out OsuSvProjection projection)
            {
                projection = null;
                if (_times == null || !IsFinite(start) || !IsFinite(end) || !(end > start)) return false;
                int lo = 0, hi = _times.Length;
                while (lo < hi)
                {
                    int mid = lo + (hi - lo) / 2;
                    if (_times[mid] <= start) lo = mid + 1;
                    else hi = mid;
                }
                double state = lo > 0 ? _values[lo - 1] : 1.0;
                double cursor = start;
                List<OsuSvCurveSegment> segments = new List<OsuSvCurveSegment>();
                for (int i = lo; i < _times.Length && _times[i] < end; i++)
                {
                    segments.Add(new OsuSvCurveSegment(cursor, _times[i], state));
                    cursor = _times[i]; state = _values[i];
                }
                segments.Add(new OsuSvCurveSegment(cursor, end, state));
                projection = new OsuSvProjection(_min, _max, start, end, segments);
                return true;
            }
        }

        /// <summary>
        /// 由原谱 TimingPoints 生成 visibleStart..visibleEnd 的阶梯段。
        /// 初始/无前值=1；红线=1；绿线=-100/BeatLength；同 TimeExact 最后一项生效；
        /// 可见窗口开始前已生效状态带入；到 visibleEnd 延伸；同刻零长不生成假段。
        /// MinSv/MaxSv 是整谱有效显示范围（与 TryBuildRange 相同），不是仅可见窗口。
        /// </summary>
        public static bool TryBuild(OsuChart chart, double visibleStartMs, double visibleEndMs,
            out OsuSvProjection projection, out string error)
        {
            projection = null;
            error = "";
            if (chart == null)
            {
                error = L.T("chart 为空", "Missing beatmap");
                return false;
            }
            if (!IsFinite(visibleStartMs) || !IsFinite(visibleEndMs) || !(visibleEndMs > visibleStartMs))
            {
                error = L.T("可见窗口必须为有限值且 StartMs < EndMs", "The visible time range must be finite and start before it ends");
                return false;
            }

            double minSv;
            double maxSv;
            List<OsuTimingPoint> points = BuildTimingOrder(chart);
            ComputeRange(points, out minSv, out maxSv);

            List<OsuSvCurveSegment> segments = new List<OsuSvCurveSegment>();
            double state = 1.0;
            int count = points.Count;

            // 可见窗口开始前（含恰好同刻）已生效的最后状态；BuildTimingOrder 已按
            // TimeExact 升序（同刻原列表序），可安全 break。
            for (int i = 0; i < count; i++)
            {
                OsuTimingPoint tp = points[i];
                if (tp.TimeExact > visibleStartMs) break;
                state = DisplaySv(tp);
            }

            double cursor = visibleStartMs;
            int index = 0;
            while (index < count)
            {
                OsuTimingPoint tp = points[index];
                double t = tp.TimeExact;
                if (t <= visibleStartMs) { index++; continue; }
                if (t >= visibleEndMs) break;

                if (t > cursor)
                {
                    segments.Add(new OsuSvCurveSegment(cursor, t, state));
                    cursor = t;
                }

                // 同一 TimeExact 的多条：BuildTimingOrder 的 tie-break 保留原列表序，
                // 这里最后一条生效；不生成零长段。
                int groupEnd = index;
                while (groupEnd < count && points[groupEnd].TimeExact == t)
                {
                    state = DisplaySv(points[groupEnd]);
                    groupEnd++;
                }
                index = groupEnd;
            }
            if (visibleEndMs > cursor)
                segments.Add(new OsuSvCurveSegment(cursor, visibleEndMs, state));

            projection = new OsuSvProjection(minSv, maxSv, visibleStartMs, visibleEndMs, segments);
            return true;
        }

        /// <summary>
        /// 整谱有效显示范围（CR-073 clamp 后）。初始/无前值=1；同 TimeExact 只取最后一条；
        /// 空 TimingPoints/仅红线/无 timing 返回 1..1 且 true；chart null false。
        /// 不按 visible 窗口裁剪；B 用于 base 轨 range/scale/标签。
        /// </summary>
        public static bool TryBuildRange(OsuChart chart, out double minSv, out double maxSv,
            out string error)
        {
            minSv = 1.0;
            maxSv = 1.0;
            error = "";
            if (chart == null)
            {
                error = L.T("chart 为空", "Missing beatmap");
                return false;
            }
            List<OsuTimingPoint> points = BuildTimingOrder(chart);
            ComputeRange(points, out minSv, out maxSv);
            return true;
        }

        /// <summary>
        /// 只读排序索引：按 TimeExact 升序，TimeExact 相同按 OsuChart.TimingPoints 原列表序
        /// 稳定 tie-break。OsuChart 本身按整数 Time 排序，同一 floor 内 fractional TimeExact
        /// 可能非单调；本方法不改 OsuChart/解析，只在投影内建立时间正确序。
        /// </summary>
        static List<OsuTimingPoint> BuildTimingOrder(OsuChart chart)
        {
            List<OsuTimingPoint> result = new List<OsuTimingPoint>();
            if (chart == null || chart.TimingPoints == null) return result;
            List<OsuTimingPoint> raw = chart.TimingPoints;
            List<int> order = new List<int>();
            for (int i = 0; i < raw.Count; i++)
            {
                OsuTimingPoint tp = raw[i];
                if (tp == null || !IsFinite(tp.TimeExact)) continue;
                order.Add(i);
            }
            order.Sort(delegate (int a, int b)
            {
                int c = raw[a].TimeExact.CompareTo(raw[b].TimeExact);
                if (c != 0) return c;
                return a.CompareTo(b);   // 同 TimeExact：原列表序，最后一条仍最后
            });
            for (int i = 0; i < order.Count; i++)
                result.Add(raw[order[i]]);
            return result;
        }

        /// <summary>
        /// S1.2 adapter helper：全谱 base 事件（initial@compositionStart + 所有 TimeExact 的 red/green）。
        /// 复用本类 TimeExact 稳定序/红绿/CR-073 DisplaySv；不输出 -∞，不改 OsuChart/模型/保存。
        /// adapter 应把 compositionStart 设为不晚于最早 base 事件/用户 bar Start 的有限值。
        /// </summary>
        public static bool TryBuildBaseEvents(OsuChart chart, double compositionStartMs,
            out IList<OsuSvBaseEvent> events, out string error)
        {
            events = new ReadOnlyCollection<OsuSvBaseEvent>(new List<OsuSvBaseEvent>());
            error = "";
            if (chart == null)
            {
                error = L.T("chart 为空", "Missing beatmap");
                return false;
            }
            if (!IsFinite(compositionStartMs))
            {
                error = L.T("compositionStartMs 必须有限", "Composition start time must be finite");
                return false;
            }

            List<OsuTimingPoint> points = BuildTimingOrder(chart);
            List<OsuSvBaseEvent> list = new List<OsuSvBaseEvent>();
            double state = 1.0;
            int first = 0;
            while (first < points.Count && points[first].TimeExact < compositionStartMs)
            {
                state = DisplaySv(points[first]);
                first++;
            }
            list.Add(new OsuSvBaseEvent(compositionStartMs, state,
                OsuSvBaseEventKind.Initial, "base:initial"));
            for (int i = first; i < points.Count; i++)
            {
                OsuTimingPoint tp = points[i];
                OsuSvBaseEventKind kind = tp.Uninherited
                    ? OsuSvBaseEventKind.Red : OsuSvBaseEventKind.Green;
                double sv = tp.Uninherited ? 1.0 : DisplaySv(tp);
                list.Add(new OsuSvBaseEvent(tp.TimeExact, sv, kind,
                    "base:" + (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            }
            events = new ReadOnlyCollection<OsuSvBaseEvent>(list);
            return true;
        }

        /// <summary>按 TimeExact 排序后的序列求整谱有效显示范围；同 TimeExact 只取最后一条。</summary>
        static void ComputeRange(List<OsuTimingPoint> points, out double minSv, out double maxSv)
        {
            minSv = 1.0;
            maxSv = 1.0;
            if (points == null || points.Count == 0) return;
            double min = 1.0;
            double max = 1.0;
            int i = 0;
            while (i < points.Count)
            {
                OsuTimingPoint tp = points[i];
                double t = tp.TimeExact;
                double sv = 1.0;
                int j = i;
                while (j < points.Count && points[j].TimeExact == t)
                {
                    sv = DisplaySv(points[j]);   // 同刻最后生效
                    j++;
                }
                if (sv < min) min = sv;
                if (sv > max) max = sv;
                i = j;
            }
            minSv = min;
            maxSv = max;
        }

        /// <summary>
        /// 单条 timing point 的显示 SV：红线/初始=1；绿线取 OsuChart 既有 Sv（-100/BeatLength，
        /// 非法 BeatLength 的既有兜底为1），再 clamp [0.01,10]。
        /// </summary>
        static double DisplaySv(OsuTimingPoint tp)
        {
            if (tp == null) return 1.0;
            if (tp.Uninherited) return 1.0;
            double raw = tp.Sv;
            if (!IsFinite(raw)) return 1.0;
            if (raw < 0.01) return 0.01;
            if (raw > 10.0) return 10.0;
            return raw;
        }

        static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
