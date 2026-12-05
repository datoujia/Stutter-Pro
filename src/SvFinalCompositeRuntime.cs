using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;

namespace StutterPro
{
    /// <summary>可见窗口内的最终 SV 事件（绝对 ms，不 floor；供 B 画绿列 / S1.4 复用）。</summary>
    internal sealed class SvFinalVisibleEvent
    {
        public readonly double TimeMs;
        public readonly double Sv;
        public readonly CompositeEvent SourceEvent;
        public readonly CompositeEventKind Kind;
        public readonly bool IsSynthetic;
        public readonly bool IsWindowStart;
        public readonly bool IsWindowEnd;

        internal SvFinalVisibleEvent(double timeMs, double sv, CompositeEvent source,
            bool synthetic, bool windowStart, bool windowEnd)
        {
            TimeMs = timeMs;
            Sv = sv;
            SourceEvent = source;
            Kind = source == null ? CompositeEventKind.Initial : source.Kind;
            IsSynthetic = synthetic;
            IsWindowStart = windowStart;
            IsWindowEnd = windowEnd;
        }
    }

    internal sealed class SvFinalVisibleProjection
    {
        public readonly double VisibleStartMs;
        public readonly double VisibleEndMs;
        public readonly IList<SvFinalVisibleEvent> Events;

        internal SvFinalVisibleProjection(double start, double end, List<SvFinalVisibleEvent> events)
        {
            VisibleStartMs = start;
            VisibleEndMs = end;
            Events = new ReadOnlyCollection<SvFinalVisibleEvent>(events);
        }
    }

    /// <summary>
    /// 缓存当前谱面的最终合成结果。身份包含项目、谱面页、谱面数据、SV 图层与滤镜列表的引用，
    /// 也包含谱面页 ID。原位编辑后由调用方显式调用 Invalidate。
    /// </summary>
    internal sealed class SvFinalCompositeRuntime
    {
        Doc _project;
        BeatmapDoc _target;
        string _targetId = "";
        OsuChart _chart;
        List<SvLayerData> _layersRef;
        List<SvFilterData> _filtersRef;
        CompositeResult _cached;
        bool _hasCached;
        int _buildCount;
        double _lastBuildMs;
        string _lastError = "";
        bool _lastBuildSucceeded;
        CompositeResult _visibleResult;
        List<CompositeEvent> _visibleOrdered;
        internal int VisibleIndexBuildCount { get; private set; }

        public int CompositionBuildCount { get { return _buildCount; } }
        public double LastBuildMs { get { return _lastBuildMs; } }
        public string LastError { get { return _lastError; } }
        public bool LastBuildSucceeded { get { return _lastBuildSucceeded; } }
        public bool HasCachedResult { get { return _hasCached; } }

        /// <summary>
        /// 缓存命中时复用 CompositeResult，身份变化或缓存失效时重算。
        /// 失败会清空缓存并返回 false，供界面清空最终预览。
        /// </summary>
        public bool TryGet(Doc project, BeatmapDoc target, OsuChart chart,
            out CompositeResult result, out string error)
        {
            result = null;
            error = "";
            if (project == null || target == null || chart == null)
            {
                ClearCache();
                _lastBuildSucceeded = false;
                _lastError = L.T("最终合成输入为空（project/target/chart）", "The project or beatmap is missing.");
                error = _lastError;
                return false;
            }
            if (target.SvUnsupported)
            {
                ClearCache();
                _lastBuildSucceeded = false;
                _lastError = L.T("target SV 数据版本不受支持，不能生成最终合成", "The beatmap uses an unsupported SV data version.");
                error = _lastError;
                return false;
            }

            if (_hasCached && SameIdentity(project, target, chart))
            {
                result = _cached;
                error = "";
                return true;
            }

            Stopwatch watch = Stopwatch.StartNew();
            CompositeResult built;
            string buildError;
            bool ok = SvCompositeAdapter.TryCompose(project, target, chart, out built, out buildError);
            watch.Stop();
            _buildCount++;
            _lastBuildMs = watch.Elapsed.TotalMilliseconds;
            if (!ok || built == null)
            {
                ClearCache();
                _lastBuildSucceeded = false;
                _lastError = string.IsNullOrEmpty(buildError) ? L.T("最终合成失败", "Could not build the final SV.") : buildError;
                error = _lastError;
                return false;
            }

            _project = project;
            _target = target;
            _targetId = target.Id == null ? "" : target.Id;
            _chart = chart;
            _layersRef = target.SvLayers;
            _filtersRef = target.SvFilters;
            _cached = built;
            _hasCached = true;
            _lastBuildSucceeded = true;
            _lastError = "";
            result = built;
            return true;
        }

        /// <summary>显式失效；B 在 bar/layer/rule/source/undo/页签变更或需强制重算时调用。</summary>
        public void Invalidate()
        {
            ClearCache();
            _lastError = "";
        }

        void ClearCache()
        {
            _project = null;
            _target = null;
            _targetId = "";
            _chart = null;
            _layersRef = null;
            _filtersRef = null;
            _cached = null;
            _hasCached = false;
            _visibleResult = null;
            _visibleOrdered = null;
        }

        bool SameIdentity(Doc project, BeatmapDoc target, OsuChart chart)
        {
            return object.ReferenceEquals(project, _project)
                && object.ReferenceEquals(target, _target)
                && string.Equals(target.Id ?? "", _targetId, StringComparison.Ordinal)
                && object.ReferenceEquals(chart, _chart)
                && object.ReferenceEquals(target.SvLayers, _layersRef)
                && object.ReferenceEquals(target.SvFilters, _filtersRef);
        }

        /// <summary>
        /// 纯可见投影：只消费 result.EffectiveEvents（同 Time 最后 Order，不读 raw）。
        /// 输出首事件固定在 visibleStart（之前状态带入），尾事件固定在 visibleEnd（最后状态延续），
        /// 中间为严格窗口内有效事件；全部绝对 double。actual/synthetic 由 IsSynthetic 标记。
        /// 不缓存、不调用 adapter、不读 UI；保留对任意可变输入的逐次验证，O(E log E + K)。
        /// 生产绘制使用本 runtime 的 TryBuildCachedVisible，不在每帧整理全谱。
        /// </summary>
        public static bool TryBuildVisible(CompositeResult result, double visibleStartMs,
            double visibleEndMs, out SvFinalVisibleProjection projection, out string error)
        {
            projection = null;
            error = "";
            if (result == null) { error = L.T("合成结果为空", "The composition result is missing."); return false; }
            if (result.EffectiveEvents == null) { error = L.T("合成结果 EffectiveEvents 为空", "The composition has no effective SV events."); return false; }
            if (!IsFinite(visibleStartMs) || !IsFinite(visibleEndMs) || !(visibleEndMs > visibleStartMs))
            {
                error = L.T("可见窗口必须为有限值且 Start < End", "The visible range needs finite times with start before end.");
                return false;
            }

            List<CompositeEvent> unique;
            if (!TryOrderVisibleEvents(result, out unique, out error)) return false;
            projection = BuildVisibleOrdered(unique, visibleStartMs, visibleEndMs);
            return true;
        }

        /// <summary>
        /// Production CompositeResult is read-only for its lifetime. Cache the validated
        /// order by result identity; ClearCache/Invalidate and failed binding release it.
        /// Callers that mutate events must use the uncached static API (or Invalidate).
        /// Only visible K events are projected/allocated on warm frames: O(log E + K).
        /// </summary>
        internal bool TryBuildCachedVisible(CompositeResult result, double visibleStartMs,
            double visibleEndMs, out SvFinalVisibleProjection projection, out string error)
        {
            projection = null;
            error = "";
            if (result == null)
            {
                _visibleResult = null; _visibleOrdered = null;
                error = L.T("合成结果为空", "The composition result is missing.");
                return false;
            }
            if (result.EffectiveEvents == null) { error = L.T("合成结果 EffectiveEvents 为空", "The composition has no effective SV events."); return false; }
            if (!IsFinite(visibleStartMs) || !IsFinite(visibleEndMs) || !(visibleEndMs > visibleStartMs))
            {
                error = L.T("可见窗口必须为有限值且 Start < End", "The visible range needs finite times with start before end.");
                return false;
            }
            if (!object.ReferenceEquals(result, _visibleResult) || _visibleOrdered == null)
            {
                _visibleResult = null; _visibleOrdered = null;
                List<CompositeEvent> ordered;
                if (!TryOrderVisibleEvents(result, out ordered, out error)) return false;
                _visibleOrdered = ordered; _visibleResult = result;
                VisibleIndexBuildCount++;
            }
            projection = BuildVisibleOrdered(_visibleOrdered, visibleStartMs, visibleEndMs);
            return true;
        }

        static bool TryOrderVisibleEvents(CompositeResult result, out List<CompositeEvent> unique, out string error)
        {
            unique = null;
            error = "";
            List<CompositeEvent> effective = new List<CompositeEvent>();
            for (int i = 0; i < result.EffectiveEvents.Count; i++)
            {
                CompositeEvent e = result.EffectiveEvents[i];
                if (e == null) { error = L.T("EffectiveEvents 含空事件", "An effective SV event is missing."); return false; }
                if (!IsFinite(e.TimeMs) || !IsFinite(e.Sv))
                {
                    error = L.T("EffectiveEvents 含非有限时间/SV", "Effective event time and SV must be finite.");
                    return false;
                }
                effective.Add(e);
            }
            // 只取同 Time 最后 Order；有效结果通常已每刻唯一，这里防御重复输入。
            effective.Sort(CompareTimeOrder);
            unique = new List<CompositeEvent>();
            for (int i = 0; i < effective.Count; i++)
            {
                if (unique.Count > 0 && unique[unique.Count - 1].TimeMs == effective[i].TimeMs)
                    unique[unique.Count - 1] = effective[i];
                else
                    unique.Add(effective[i]);
            }

            return true;
        }

        static SvFinalVisibleProjection BuildVisibleOrdered(List<CompositeEvent> unique,
            double visibleStartMs, double visibleEndMs)
        {
            int lastAtOrBeforeStart = LastIndexAtOrBefore(unique, visibleStartMs);
            int lastAtOrBeforeEnd = LastIndexAtOrBefore(unique, visibleEndMs);
            List<SvFinalVisibleEvent> list = new List<SvFinalVisibleEvent>();

            CompositeEvent startSource = lastAtOrBeforeStart >= 0 ? unique[lastAtOrBeforeStart] : null;
            bool startActual = startSource != null && startSource.TimeMs == visibleStartMs;
            double startSv = startSource == null ? 1.0 : startSource.Sv;
            list.Add(new SvFinalVisibleEvent(visibleStartMs, startSv, startSource,
                !startActual, true, false));

            int firstInterior = lastAtOrBeforeStart + 1;
            while (firstInterior < unique.Count && unique[firstInterior].TimeMs <= visibleStartMs)
                firstInterior++;
            for (int i = firstInterior; i < unique.Count; i++)
            {
                CompositeEvent e = unique[i];
                if (e.TimeMs >= visibleEndMs) break;
                list.Add(new SvFinalVisibleEvent(e.TimeMs, e.Sv, e, false, false, false));
            }

            CompositeEvent endSource = lastAtOrBeforeEnd >= 0 ? unique[lastAtOrBeforeEnd] : null;
            bool endActual = endSource != null && endSource.TimeMs == visibleEndMs;
            double endSv = endSource == null ? 1.0 : endSource.Sv;
            list.Add(new SvFinalVisibleEvent(visibleEndMs, endSv, endSource,
                !endActual, false, true));

            return new SvFinalVisibleProjection(visibleStartMs, visibleEndMs, list);
        }

        static int CompareTimeOrder(CompositeEvent a, CompositeEvent b)
        {
            int c = a.TimeMs.CompareTo(b.TimeMs);
            if (c != 0) return c;
            return a.Order.CompareTo(b.Order);
        }

        static int LastIndexAtOrBefore(List<CompositeEvent> list, double time)
        {
            int lo = 0, hi = list.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (list[mid].TimeMs <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo - 1;
        }

        static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }
    }
}
