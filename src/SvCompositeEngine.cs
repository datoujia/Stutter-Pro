using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StutterPro
{
    internal enum CompositeEventKind
    {
        Initial,
        BaseRed,
        BaseGreen,
        BarStart,
        BarSegment,
        Restore,
        KeepBaseSpeed,
        MergeEndBase,
        Filter
    }

    internal enum CompositeSkipReason
    {
        None,
        Hidden,
        Missing,
        Empty,
        Invalid,
        MapCycle,
        Unsupported,
        Defect,
        InvalidCompound
    }

    internal sealed class CompositeBaseEvent
    {
        public double TimeMs = 0.0;
        public double Sv = 0.0;
        public CompositeEventKind Kind = CompositeEventKind.Initial;
        public string Identity = "";
    }

    internal sealed class CompositeSegment
    {
        public double StartMs = 0.0;
        public double EndMs = 0.0;
        public double Sv = 0.0;
        public string Identity = "";
    }

    internal sealed class CompositeBar
    {
        public string BarId = "";
        public string LayerId = "";
        public double StartMs = 0.0;
        public double EndMs = 0.0;
        public SvRuleKind Rule = SvRuleKind.Restore;
        public double BaseSpeed = 0.0;
        public IList<CompositeSegment> Segments = null;
        public CompositeSkipReason Skip = CompositeSkipReason.None;
        public string Identity = "";
    }

    internal sealed class CompositeLayer
    {
        public string LayerId = "";
        public int ListIndex = 0;
        public bool Visible = true;
        public IList<CompositeBar> Bars = null;
    }

    internal sealed class CompositeInput
    {
        public double CompositionStartMs = 0.0;
        public IList<CompositeBaseEvent> BaseEvents = null;
        public IList<CompositeLayer> Layers = null;
    }

    internal sealed class CompositeEvent
    {
        public double TimeMs;
        public double Sv;
        public CompositeEventKind Kind;
        public int LayerIndex = -1;
        public string LayerId = "";
        public string BarId = "";
        public string SourceIdentity = "";
        public bool IsLine;
        public SvFilterMetadata? FilterMetadata;
        public bool FilterExactBoundary;
        public bool AdoptedLowerLine;
        public int Order;
        public string SuppressedByBarId = "";
        internal int SortBarIndex = -1;
        internal int SortRole;
    }

    internal sealed class CompositeSkip
    {
        public string LayerId = "";
        public string BarId = "";
        public CompositeSkipReason Reason;
        public string Detail = "";
        public string Identity = "";
    }

    internal sealed class CompositeResult
    {
        public readonly IList<CompositeEvent> Events;
        public readonly IList<CompositeEvent> EffectiveEvents;
        public readonly IList<CompositeEvent> SuppressedEvents;
        public readonly IList<CompositeSkip> Skips;
        public readonly bool IsFiltered;

        internal CompositeResult(List<CompositeEvent> events, List<CompositeEvent> effective,
            List<CompositeEvent> suppressed, List<CompositeSkip> skips)
        {
            Events = new ReadOnlyCollection<CompositeEvent>(events);
            EffectiveEvents = new ReadOnlyCollection<CompositeEvent>(effective);
            SuppressedEvents = new ReadOnlyCollection<CompositeEvent>(suppressed);
            Skips = new ReadOnlyCollection<CompositeSkip>(skips);
        }

        internal CompositeResult WithPreviewRedResets(OsuChart chart)
        {
            if (IsFiltered) return this;
            var reds = PreviewDistanceMap.ExactRedOrder(chart.UninheritedPoints);
            if (reds.Count == 0) return this;
            var effective = new List<CompositeEvent>(EffectiveEvents.Count);
            int eventIndex = 0;
            for (int red = 0; red < reds.Count; red++)
            {
                OsuTimingPoint timing = reds[red];
                double time = timing.TimeExact;
                if (double.IsNaN(time) || double.IsInfinity(time) || !(timing.Bpm > 0)) continue;
                if (red > 0 && reds[red - 1].TimeExact == time && effective.Count > 0
                    && effective[effective.Count - 1].TimeMs == time) continue;
                while (eventIndex < EffectiveEvents.Count && EffectiveEvents[eventIndex].TimeMs < time)
                    effective.Add(EffectiveEvents[eventIndex++]);
                if (eventIndex < EffectiveEvents.Count && EffectiveEvents[eventIndex].TimeMs == time)
                {
                    CompositeEvent coincident = EffectiveEvents[eventIndex++];
                    if (coincident.IsLine) { effective.Add(coincident); continue; }
                }
                effective.Add(new CompositeEvent { TimeMs = time, Sv = 1.0, Kind = CompositeEventKind.BaseRed });
            }
            while (eventIndex < EffectiveEvents.Count) effective.Add(EffectiveEvents[eventIndex++]);
            return new CompositeResult(this, effective);
        }

        internal CompositeResult(CompositeResult source, List<CompositeEvent> effective, bool filtered = false)
        {
            Events = source.Events;
            EffectiveEvents = effective.AsReadOnly();
            SuppressedEvents = source.SuppressedEvents;
            Skips = source.Skips;
            IsFiltered = filtered;
        }
    }

    /// <summary>
    /// 按图层顺序应用覆盖规则①/②/③，生成事件、有效状态和抑制诊断。
    /// 合成期间只读取输入。
    /// </summary>
    internal static class SvCompositeEngine
    {
        public static bool TryCompose(CompositeInput input, out CompositeResult result, out string error)
        {
            result = null;
            error = "";
            if (input == null) { error = L.T("input 为空", "The composition input is missing."); return false; }
            if (!IsFinite(input.CompositionStartMs)) { error = L.T("CompositionStartMs 必须有限", "The composition start time must be finite."); return false; }
            if (input.BaseEvents == null || input.BaseEvents.Count == 0)
            { error = L.T("BaseEvents 不能为空（至少 Initial）", "At least one base event is required to set the initial SV."); return false; }
            if (input.Layers == null) { error = L.T("Layers 为空", "SV layers are missing."); return false; }

            List<CompositeBaseEvent> baseSorted = SortBaseEvents(input.BaseEvents, input.CompositionStartMs, out error);
            if (baseSorted == null) return false;

            var validBarsByLayer = new List<CompositeBar>[input.Layers.Count];
            List<CompositeSkip> skips = new List<CompositeSkip>();
            HashSet<string> layerIds = new HashSet<string>(StringComparer.Ordinal);
            HashSet<string> barKeys = new HashSet<string>(StringComparer.Ordinal);
            for (int li = 0; li < input.Layers.Count; li++)
            {
                CompositeLayer layer = input.Layers[li];
                if (layer == null) { error = L.T("layers[", "Layer [") + li + L.T("] 为空", "] is missing."); return false; }
                if (string.IsNullOrEmpty(layer.LayerId)) { error = L.T("layers[", "Layer [") + li + L.T("].LayerId 为空", "] is missing its ID."); return false; }
                if (!layerIds.Add(layer.LayerId)) { error = L.T("LayerId 重复：", "Duplicate layer ID: ") + layer.LayerId; return false; }
                if (!layer.Visible)
                {
                    CompositeSkip ls = new CompositeSkip();
                    ls.LayerId = layer.LayerId;
                    ls.Reason = CompositeSkipReason.Hidden;
                    ls.Detail = "hidden layer";
                    ls.Identity = layer.LayerId;
                    skips.Add(ls);
                    continue;
                }
                if (!ValidateLayerBars(layer, barKeys, skips, out validBarsByLayer[li], out error)) return false;
            }

            List<CompositeEvent> timeline = BuildBaseTimeline(baseSorted);
            List<CompositeEvent> suppressedAll = new List<CompositeEvent>();
            for (int li = 0; li < validBarsByLayer.Length; li++)
            {
                if (validBarsByLayer[li] == null || validBarsByLayer[li].Count == 0) continue;
                List<CompositeEvent> layerSuppressed;
                if (!FoldLayer(timeline, input.Layers[li], li, validBarsByLayer[li],
                    out timeline, out layerSuppressed, out error)) return false;
                // Suppressed diagnostics accumulate across all layers; do not overwrite lower layers.
                if (layerSuppressed != null) suppressedAll.AddRange(layerSuppressed);
            }

            ResolveOrders(timeline);
            ResolveOrders(suppressedAll);
            List<CompositeEvent> effective = ResolveEffective(timeline);
            result = new CompositeResult(timeline, effective, suppressedAll, skips);
            return true;
        }

        static List<CompositeBaseEvent> SortBaseEvents(IList<CompositeBaseEvent> raw, double start,
            out string error)
        {
            error = "";
            List<int> order = new List<int>();
            for (int i = 0; i < raw.Count; i++)
            {
                CompositeBaseEvent e = raw[i];
                if (e == null) { error = L.T("BaseEvents[", "Base event [") + i + L.T("] 为空", "] is missing."); return null; }
                if (!IsFinite(e.TimeMs) || !IsFinite(e.Sv))
                { error = L.T("BaseEvents 时间/SV 非有限", "Base event time and SV must be finite."); return null; }
                if (e.TimeMs < start) { error = L.T("BaseEvents 早于 CompositionStartMs", "A base event precedes the composition start time."); return null; }
                if (!IsBaseKind(e.Kind)) { error = L.T("BaseEvents Kind 非法", "The base event type is invalid."); return null; }
                if (e.Kind == CompositeEventKind.Initial && i != 0)
                { error = L.T("Initial 只能位于首条", "The initial event must be the first event."); return null; }
                if (e.Kind == CompositeEventKind.BaseGreen && !InSvRange(e.Sv))
                { error = L.T("BaseEvents green SV 越界", "A base green line has an out-of-range SV."); return null; }
                order.Add(i);
            }
            order.Sort(delegate (int a, int b)
            {
                int c = raw[a].TimeMs.CompareTo(raw[b].TimeMs);
                return c != 0 ? c : a.CompareTo(b);
            });
            List<CompositeBaseEvent> list = new List<CompositeBaseEvent>();
            for (int i = 0; i < order.Count; i++) list.Add(raw[order[i]]);
            if (list.Count == 0 || list[0].Kind != CompositeEventKind.Initial
                || list[0].TimeMs != start)
            { error = L.T("BaseEvents 首条必须是 CompositionStartMs 的 Initial", "The first base event must set the initial SV at the composition start time."); return null; }
            return list;
        }

        static bool ValidateLayerBars(CompositeLayer layer, HashSet<string> barKeys,
            List<CompositeSkip> skips, out List<CompositeBar> validBars, out string error)
        {
            validBars = new List<CompositeBar>();
            error = "";
            if (layer.Bars == null) return true;
            List<int> order = new List<int>();
            for (int i = 0; i < layer.Bars.Count; i++)
            {
                CompositeBar b = layer.Bars[i];
                if (b == null) { error = L.T("bar 为空", "An SV bar is missing."); return false; }
                if (string.IsNullOrEmpty(b.BarId)) { error = L.T("bar.Id 为空", "An SV bar ID is missing."); return false; }
                string key = layer.LayerId + "\u0001" + b.BarId;
                if (!barKeys.Add(key)) { error = L.T("bar identity 重复：", "Duplicate SV bar identity: ") + key; return false; }
                if (!IsKnownSkip(b.Skip)) { error = L.T("SkipReason 非法", "Unrecognized reason for skipping an SV bar."); return false; }
                if (b.Skip != CompositeSkipReason.None)
                {
                    CompositeSkip bs = new CompositeSkip();
                    bs.LayerId = layer.LayerId; bs.BarId = b.BarId;
                    bs.Reason = b.Skip; bs.Detail = b.Skip.ToString();
                    bs.Identity = string.IsNullOrEmpty(b.Identity) ? key : b.Identity;
                    skips.Add(bs);
                    continue;
                }
                order.Add(i);
            }
            order.Sort(delegate (int a, int b)
            {
                CompositeBar x = layer.Bars[a], y = layer.Bars[b];
                int c = x.StartMs.CompareTo(y.StartMs);
                if (c != 0) return c;
                c = x.EndMs.CompareTo(y.EndMs);
                return c != 0 ? c : a.CompareTo(b);
            });
            double lastEnd = double.NegativeInfinity;
            for (int i = 0; i < order.Count; i++)
            {
                CompositeBar b = layer.Bars[order[i]];
                if (!IsFinite(b.StartMs) || !IsFinite(b.EndMs) || !(b.EndMs > b.StartMs))
                { error = L.T("bar 时间非法：", "Invalid SV bar time: ") + b.BarId; return false; }
                if (!(b.Rule == SvRuleKind.Restore || b.Rule == SvRuleKind.KeepBase
                    || b.Rule == SvRuleKind.Merge))
                { error = L.T("bar Rule 非法：", "Invalid SV bar rule: ") + b.BarId; return false; }
                if (!IsFinite(b.BaseSpeed) || !InSvRange(b.BaseSpeed))
                { error = L.T("bar BaseSpeed 非法：", "Invalid SV bar base speed: ") + b.BarId; return false; }
                if (b.StartMs < lastEnd)
                { error = L.T("同层 bar 重叠：", "Overlapping SV bars on the same layer: ") + b.BarId; return false; }
                if (b.Segments == null || b.Segments.Count == 0)
                { error = L.T("bar Segments 为空：", "SV bar segments are missing: ") + b.BarId; return false; }
                double prevEnd = b.StartMs;
                for (int si = 0; si < b.Segments.Count; si++)
                {
                    CompositeSegment s = b.Segments[si];
                    if (s == null) { error = L.T("bar segment 为空：", "An SV bar segment is missing: ") + b.BarId; return false; }
                    if (!IsFinite(s.StartMs) || !IsFinite(s.EndMs) || !(s.EndMs > s.StartMs))
                    { error = L.T("bar segment 时间非法：", "Invalid SV bar segment time: ") + b.BarId; return false; }
                    if (!IsFinite(s.Sv) || !InSvRange(s.Sv))
                    { error = L.T("bar segment SV 非法：", "Invalid SV bar segment value: ") + b.BarId; return false; }
                    if (si == 0)
                    {
                        if (s.StartMs != b.StartMs)
                        { error = L.T("bar 首段未从 Start 开始：", "The first segment must begin at the SV bar’s start time: ") + b.BarId; return false; }
                    }
                    else if (s.StartMs != prevEnd)
                    { error = L.T("bar segment 不连续：", "SV bar segments must be consecutive: ") + b.BarId; return false; }
                    prevEnd = s.EndMs;
                }
                if (prevEnd != b.EndMs)
                { error = L.T("bar 末段未到 End：", "The last segment must reach the SV bar’s end time:") + b.BarId; return false; }
                lastEnd = b.EndMs;
                validBars.Add(b);
            }
            return true;
        }

        static List<CompositeEvent> BuildBaseTimeline(List<CompositeBaseEvent> baseEvents)
        {
            List<CompositeEvent> list = new List<CompositeEvent>();
            for (int i = 0; i < baseEvents.Count; i++)
            {
                CompositeBaseEvent src = baseEvents[i];
                CompositeEvent e = new CompositeEvent();
                e.TimeMs = src.TimeMs; e.Sv = src.Sv; e.Kind = src.Kind;
                e.IsLine = src.Kind == CompositeEventKind.BaseGreen;
                e.SourceIdentity = string.IsNullOrEmpty(src.Identity) ? "base:" + i : src.Identity;
                list.Add(e);
            }
            return list;
        }

        static bool FoldLayer(List<CompositeEvent> lower, CompositeLayer layer, int layerIndex,
            List<CompositeBar> bars, out List<CompositeEvent> result,
            out List<CompositeEvent> layerSuppressed, out string error)
        {
            result = null;
            layerSuppressed = new List<CompositeEvent>();
            error = "";
            List<CompositeEvent> suppressed = new List<CompositeEvent>();
            List<CompositeEvent> keptLower = new List<CompositeEvent>();
            List<CompositeBar> suppressRanges = new List<CompositeBar>();
            for (int bi = 0; bi < bars.Count; bi++)
                if (bars[bi].Rule != SvRuleKind.Merge) suppressRanges.Add(bars[bi]);
            int rangeIndex = 0;
            for (int i = 0; i < lower.Count; i++)
            {
                CompositeEvent e = lower[i];
                while (rangeIndex < suppressRanges.Count
                    && e.TimeMs >= suppressRanges[rangeIndex].EndMs) rangeIndex++;
                bool suppressedByRange = rangeIndex < suppressRanges.Count
                    && e.TimeMs >= suppressRanges[rangeIndex].StartMs
                    && e.TimeMs < suppressRanges[rangeIndex].EndMs;
                if (suppressedByRange)
                {
                    CompositeEvent s = CopyEvent(e);
                    s.SuppressedByBarId = suppressRanges[rangeIndex].BarId;
                    suppressed.Add(s);
                    continue;
                }
                CompositeEvent c = CopyEvent(e);
                keptLower.Add(c);
            }

            List<CompositeEvent> upper = new List<CompositeEvent>();
            for (int bi = 0; bi < bars.Count; bi++)
            {
                CompositeBar bar = bars[bi];
                string barLayerId = bar.LayerId ?? layer.LayerId;
                for (int si = 0; si < bar.Segments.Count; si++)
                {
                    CompositeSegment seg = bar.Segments[si];
                    CompositeEvent u = new CompositeEvent();
                    u.TimeMs = seg.StartMs; u.Sv = seg.Sv;
                    u.Kind = si == 0 ? CompositeEventKind.BarStart : CompositeEventKind.BarSegment;
                    u.LayerIndex = layerIndex; u.LayerId = layer.LayerId; u.BarId = bar.BarId;
                    u.SourceIdentity = string.IsNullOrEmpty(seg.Identity)
                        ? (barLayerId + "\u0001" + bar.BarId + ":seg" + si) : seg.Identity;
                    u.IsLine = true;
                    u.SortBarIndex = bi;
                    u.SortRole = 0;
                    upper.Add(u);
                }

                if (bar.Rule == SvRuleKind.Merge)
                {
                    upper.Add(NewEndpoint(layerIndex, barLayerId, bar, CompositeEventKind.MergeEndBase,
                        bar.BaseSpeed, bar.EndMs, bi));
                    continue;
                }

                int directIndex = FindLastLineIndexAtTime(keptLower, bar.EndMs);
                if (directIndex >= 0)
                {
                    int lastIndex = FindLastIndexAtTime(keptLower, bar.EndMs);
                    CompositeEvent direct = keptLower[directIndex];
                    if (directIndex != lastIndex)
                    {
                        CompositeEvent adopted = new CompositeEvent();
                        adopted.TimeMs = bar.EndMs;
                        adopted.Sv = direct.Sv;
                        adopted.Kind = direct.Kind;
                        adopted.LayerIndex = direct.LayerIndex;
                        adopted.LayerId = direct.LayerId;
                        adopted.BarId = direct.BarId;
                        adopted.SourceIdentity = direct.SourceIdentity;
                        adopted.IsLine = true;
                        adopted.AdoptedLowerLine = true;
                        adopted.SortBarIndex = bi;
                        adopted.SortRole = 2;
                        upper.Add(adopted);
                    }
                    continue;
                }

                double value = bar.Rule == SvRuleKind.Restore
                    ? EffectiveValueAt(lower, bar.EndMs) : bar.BaseSpeed;
                upper.Add(NewEndpoint(layerIndex, barLayerId, bar,
                    bar.Rule == SvRuleKind.Restore ? CompositeEventKind.Restore : CompositeEventKind.KeepBaseSpeed,
                    value, bar.EndMs, bi));
            }

            upper.Sort(CompareUpper);
            result = MergeLowerUpper(keptLower, upper);
            layerSuppressed.AddRange(suppressed);
            return true;
        }

        static int FindLastLineIndexAtTime(List<CompositeEvent> events, double time)
        {
            int found = FindLastIndexAtTime(events, time);
            while (found >= 0 && events[found].TimeMs == time)
            {
                if (events[found].IsLine) return found;
                found--;
            }
            return -1;
        }

        static int FindLastIndexAtTime(List<CompositeEvent> events, double time)
        {
            int last = FindLastIndexAtOrBefore(events, time);
            return last >= 0 && events[last].TimeMs == time ? last : -1;
        }

        static int FindLastIndexAtOrBefore(List<CompositeEvent> events, double time)
        {
            int lo = 0, hi = events.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (events[mid].TimeMs <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo - 1;
        }

        static double EffectiveValueAt(List<CompositeEvent> events, double time)
        {
            // 恢复值取覆盖前的底层状态，包括当前图层抑制的事件及同刻最后一个事件。
            int last = FindLastIndexAtOrBefore(events, time);
            return last >= 0 ? events[last].Sv : 1.0;
        }

        static CompositeEvent NewEndpoint(int layerIndex, string barLayerId, CompositeBar bar, CompositeEventKind kind,
            double sv, double time, int barIndex)
        {
            CompositeEvent e = new CompositeEvent();
            e.TimeMs = time; e.Sv = sv; e.Kind = kind;
            e.LayerIndex = layerIndex; e.LayerId = barLayerId; e.BarId = bar.BarId;
            e.SourceIdentity = barLayerId + "\u0001" + bar.BarId + ":end";
            e.IsLine = true;
            e.SortBarIndex = barIndex;
            e.SortRole = 2;
            return e;
        }

        static int CompareUpper(CompositeEvent a, CompositeEvent b)
        {
            int c = a.TimeMs.CompareTo(b.TimeMs);
            if (c != 0) return c;
            c = a.SortBarIndex.CompareTo(b.SortBarIndex);
            if (c != 0) return c;
            c = a.SortRole.CompareTo(b.SortRole);
            return c;
        }

        static List<CompositeEvent> MergeLowerUpper(List<CompositeEvent> lower, List<CompositeEvent> upper)
        {
            List<CompositeEvent> result = new List<CompositeEvent>();
            int i = 0, j = 0;
            while (i < lower.Count || j < upper.Count)
            {
                if (j >= upper.Count || (i < lower.Count && lower[i].TimeMs <= upper[j].TimeMs))
                {
                    result.Add(CopyEvent(lower[i])); i++;
                }
                else
                {
                    result.Add(CopyEvent(upper[j])); j++;
                }
            }
            return result;
        }

        static void ResolveOrders(List<CompositeEvent> events)
        {
            for (int i = 0; i < events.Count; i++) events[i].Order = i;
        }

        static List<CompositeEvent> ResolveEffective(List<CompositeEvent> raw)
        {
            List<CompositeEvent> result = new List<CompositeEvent>();
            int i = 0;
            while (i < raw.Count)
            {
                double t = raw[i].TimeMs;
                CompositeEvent last = raw[i];
                int j = i + 1;
                while (j < raw.Count && raw[j].TimeMs == t)
                {
                    last = raw[j];
                    j++;
                }
                result.Add(last);
                i = j;
            }
            return result;
        }

        static CompositeEvent CopyEvent(CompositeEvent e)
        {
            CompositeEvent c = new CompositeEvent();
            c.TimeMs = e.TimeMs; c.Sv = e.Sv; c.Kind = e.Kind;
            c.LayerIndex = e.LayerIndex; c.LayerId = e.LayerId; c.BarId = e.BarId;
            c.SourceIdentity = e.SourceIdentity; c.IsLine = e.IsLine;
            c.AdoptedLowerLine = e.AdoptedLowerLine;
            c.Order = e.Order; c.SuppressedByBarId = e.SuppressedByBarId;
            c.SortBarIndex = e.SortBarIndex; c.SortRole = e.SortRole;
            return c;
        }

        static bool IsBaseKind(CompositeEventKind kind)
        {
            return kind == CompositeEventKind.Initial || kind == CompositeEventKind.BaseRed
                || kind == CompositeEventKind.BaseGreen;
        }

        static bool IsKnownSkip(CompositeSkipReason reason)
        {
            return reason == CompositeSkipReason.None || reason == CompositeSkipReason.Hidden
                || reason == CompositeSkipReason.Missing || reason == CompositeSkipReason.Empty
                || reason == CompositeSkipReason.Invalid || reason == CompositeSkipReason.MapCycle
                || reason == CompositeSkipReason.Unsupported || reason == CompositeSkipReason.Defect
                || reason == CompositeSkipReason.InvalidCompound;
        }

        static bool IsFinite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        static bool InSvRange(double v) { return IsFinite(v) && v >= 0.01 && v <= 10.0; }
    }
}
