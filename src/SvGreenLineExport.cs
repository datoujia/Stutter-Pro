using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;

namespace StutterPro
{
    /// <summary>导出时间量化模式。S1.4 不设默认值；调用方必须显式选择。</summary>
    internal enum SvGreenLineQuantization
    {
        ThreeDecimalHalfUp,
        OneMillisecondRoundAway
    }

    /// <summary>量化后普通绿-绿同刻冲突策略；锚点不按普通策略静默丢弃。</summary>
    internal enum SvGreenLineConflictPolicy
    {
        LastWinsWarn,
        KeepAll,
        Reject
    }

    /// <summary>红线跨越/精确同刻时的锚点策略；无默认值。</summary>
    internal enum SvGreenLineAnchorPolicy
    {
        ExactAnchor,
        RejectIfAnchorNeeded
    }

    /// <summary>导出选项；无无参构造/无默认冻结，四项均必须显式传入。</summary>
    internal sealed class SvGreenLineExportOptions
    {
        public readonly SvGreenLineQuantization Quantization;
        public readonly SvGreenLineConflictPolicy ConflictPolicy;
        public readonly bool FullGreenReplacement;
        public readonly SvGreenLineAnchorPolicy AnchorPolicy;

        public SvGreenLineExportOptions(SvGreenLineQuantization quantization,
            SvGreenLineConflictPolicy conflictPolicy, bool fullGreenReplacement,
            SvGreenLineAnchorPolicy anchorPolicy)
        {
            Quantization = quantization;
            ConflictPolicy = conflictPolicy;
            FullGreenReplacement = fullGreenReplacement;
            AnchorPolicy = anchorPolicy;
        }
    }

    internal sealed class SvGreenLineExportSkip
    {
        public string LayerId = "";
        public string BarId = "";
        public CompositeSkipReason Reason;
        public string Identity = "";
        public string Detail = "";
    }

    internal sealed class SvGreenLineExportResult
    {
        public string Text = "";
        public IList<string> Lines = new ReadOnlyCollection<string>(new List<string>());
        public IList<SvGreenLineExportSkip> Skips =
            new ReadOnlyCollection<SvGreenLineExportSkip>(new List<SvGreenLineExportSkip>());
        public string SkipSummary = "";
        public int SkippedCount;
        public int GreenLineCount;
        public int CollisionCount;
        public int DroppedByLastWins;
        public int AnchorCount;             // 因红线跨越/同刻风险使用精确时间锚点的候选绿行
        public int CrossingRedCount;        // 其中严格跨过红线边界的数量
        public int MetadataAnchorCount;     // 独立保留原绿非 SV 元数据的精确时间绿行
        public int MetadataBoundaryAnchorCount; // 普通候选因原绿 metadata 变化边界需精确锚点
        public int RedStateAnchorCount;     // 保留红线处补最终 SV 的精确锚点绿行
        public int AnchorCollisionCount;    // 锚点参与的精确同刻碰撞（全部保留）
        public int RedLineCount;            // 原谱红线数量（不输出/不移动）
        public IList<string> AnchorReasons =
            new ReadOnlyCollection<string>(new List<string>());
        public IList<string> Warnings = new ReadOnlyCollection<string>(new List<string>());
        public bool FullGreenReplacement;
        public bool IsEmptyReplacement;          // true：0 绿行；仅供状态展示，生产 session 不得 write("")
        public bool RequiresGreenAfterRedLines;  // true：存在与保留红线同刻的绿行，writer 必须置红后
        public SvGreenLineQuantization Quantization;
        public SvGreenLineConflictPolicy ConflictPolicy;
        public SvGreenLineAnchorPolicy AnchorPolicy;
        public double LastEventTime;
    }

    /// <summary>
    /// S1.4 绿线全替换候选（纯函数）：仅绿行，红线不输出/不移动/不量化。
    /// EffectiveEvents 提供最终 SV；原 red+green metadata timeline 提供 active 非 SV 字段，
    /// 并保留原绿时间处的非 SV 元数据（输出该时刻最终 SV，不输出旧绿 SV）。
    /// 量化跨越保留红线时用精确 R 时间锚点；锚点冲突不静默丢弃。
    /// </summary>
    internal static class SvGreenLineExport
    {
        const int DefaultMeter = 4;
        const int DefaultSampleSet = 0;
        const int DefaultSampleIndex = 0;
        const int DefaultVolume = 100;
        const int DefaultEffects = 0;
        const int PriorityNormal = 0;
        const int PriorityAnchor = 1;
        const int PriorityMetadata = 2;

        public static bool TryBuild(CompositeResult result, OsuChart chart,
            SvGreenLineExportOptions options, out SvGreenLineExportResult export,
            out string error)
        {
            export = null;
            error = "";
            if (result == null) { error = L.T("合成结果为空", "The composition result is missing."); return false; }
            if (chart == null) { error = L.T("OsuChart 为空", "No beatmap is loaded."); return false; }
            if (result.EffectiveEvents == null) { error = L.T("EffectiveEvents 为空", "The effective SV events are missing."); return false; }
            if (options == null) { error = L.T("导出 options 必填（量化/冲突/锚点策略）", "Specify export options for quantization, collisions, and anchors."); return false; }
            if (!Enum.IsDefined(typeof(SvGreenLineQuantization), options.Quantization))
            { error = L.T("量化模式未定义", "Unrecognized quantization mode."); return false; }
            if (!Enum.IsDefined(typeof(SvGreenLineConflictPolicy), options.ConflictPolicy))
            { error = L.T("同刻冲突策略未定义", "Unrecognized collision policy."); return false; }
            if (!Enum.IsDefined(typeof(SvGreenLineAnchorPolicy), options.AnchorPolicy))
            { error = L.T("锚点策略未定义", "Unrecognized anchor policy."); return false; }
            if (!options.FullGreenReplacement)
            {
                error = L.T("导出需要完整替换绿线（FullGreenReplacement=true）。", "Export requires a complete green line replacement.");
                return false;
            }

            List<SvGreenLineExportSkip> skips = CollectSkips(result, out error);
            if (skips == null) return false;

            List<CompositeEvent> events = NormalizeEffective(result.EffectiveEvents, out error);
            if (events == null) return false;
            if (events.Count == 0)
            {
                error = L.T("EffectiveEvents 为空，无法生成绿线", "Could not generate green lines without effective SV events.");
                return false;
            }

            List<MetaPoint> meta = BuildMetadata(chart);
            List<double> redTimes = new List<double>();
            for (int i = 0; i < meta.Count; i++) if (meta[i].Red) redTimes.Add(meta[i].Point.TimeExact);
            List<MetaBoundary> metadataBoundaries = result.IsFiltered ? new List<MetaBoundary>() : BuildMetadataBoundaries(meta);
            List<double> filteredBoundaries = result.IsFiltered ? BuildFilteredBoundaries(chart, events) : null;

            List<Entry> normals = new List<Entry>();
            List<Entry> anchors = new List<Entry>();
            List<string> anchorReasons = new List<string>();
            int redAnchors = 0, crossing = 0, metadataBoundaryAnchors = 0, redStateAnchors = 0;
            double previousSv = 1.0;

            for (int i = 0; i < events.Count; i++)
            {
                CompositeEvent e = events[i];
                // 纯 Initial/BaseRed 且最终状态没变才可跳过；状态变化（含 2→1）要输出。
                bool stateChanged = e.Sv != previousSv;
                previousSv = e.Sv;
                if (!e.IsLine && (!stateChanged || result.IsFiltered)) continue;
                if (!IsFinite(e.TimeMs) || !IsFinite(e.Sv) || e.Sv < 0.01 || e.Sv > 10.0)
                {
                    error = L.T("绿线时间/SV 非法（不做静默 clamp）", "A green line has an invalid time or SV.");
                    return false;
                }
                if (result.IsFiltered && !e.FilterMetadata.HasValue)
                { error = L.T("滤镜绿线缺少样本与效果字段", "A filter-generated green line is missing sample or effect settings."); return false; }
                OsuTimingPoint active = result.IsFiltered ? null : ActiveMetadata(meta, e.TimeMs);
                double q = Quantize(e.TimeMs, options.Quantization);
                double crossedRed;
                bool isCrossing;
                if (NeedsRedAnchor(e.TimeMs, q, redTimes, out crossedRed, out isCrossing))
                {
                    if (options.AnchorPolicy == SvGreenLineAnchorPolicy.RejectIfAnchorNeeded)
                    {
                        error = L.T("量化绿线需要精确锚点（t=", "Quantizing a green line requires an exact anchor (t=") + R(e.TimeMs) + ", q=" + R(q)
                            + L.T(", 红线 r=", ", red line r=") + R(crossedRed) + L.T("），策略 RejectIfAnchorNeeded", "). Policy: RejectIfAnchorNeeded.");
                        return false;
                    }
                    Entry anchor = NewEventEntry(e.TimeMs, e, active, PriorityAnchor);
                    anchor.IsAnchor = true;
                    anchor.RedCrossing = isCrossing;
                    anchor.SourceOrder = anchors.Count;
                    anchors.Add(anchor);
                    redAnchors++;
                    if (isCrossing) crossing++;
                    anchorReasons.Add(L.T("红线锚点 t=", "Red line anchor t=") + R(e.TimeMs) + " q=" + R(q)
                        + " r=" + R(crossedRed) + (isCrossing ? " cross" : " same-time"));
                }
                else if (result.IsFiltered && NeedsFilteredAnchor(e, q, filteredBoundaries))
                {
                    if (options.AnchorPolicy == SvGreenLineAnchorPolicy.RejectIfAnchorNeeded)
                    { error = L.T("滤镜绿线需要精确锚点（t=", "A filter-generated green line requires an exact anchor (t=") + R(e.TimeMs) + ", q=" + R(q) + L.T("）", ")."); return false; }
                    Entry anchor = NewEventEntry(e.TimeMs, e, active, PriorityAnchor);
                    anchor.IsAnchor = true;
                    anchor.SourceOrder = anchors.Count;
                    anchors.Add(anchor);
                    anchorReasons.Add(L.T("滤镜边界锚点 t=", "Filter boundary anchor t=") + R(e.TimeMs) + " q=" + R(q));
                }
                else
                {
                    MetaBoundary boundary;
                    if (NeedsMetadataBoundaryAnchor(e.TimeMs, q, metadataBoundaries, out boundary))
                    {
                        if (options.AnchorPolicy == SvGreenLineAnchorPolicy.RejectIfAnchorNeeded)
                        {
                            error = L.T("量化绿线跨越原绿 metadata 变化边界，需要精确锚点（t=", "Quantizing a green line crosses a change in original metadata and requires an exact anchor (t=")
                                + R(e.TimeMs) + ", q=" + R(q) + ", g=" + R(boundary.Time)
                                + L.T("），策略 RejectIfAnchorNeeded", "). Policy: RejectIfAnchorNeeded.");
                            return false;
                        }
                        Entry boundaryAnchor = NewEventEntry(e.TimeMs, e, active, PriorityAnchor);
                        boundaryAnchor.IsAnchor = true;
                        boundaryAnchor.MetadataBoundary = true;
                        boundaryAnchor.SourceOrder = anchors.Count;
                        anchors.Add(boundaryAnchor);
                        metadataBoundaryAnchors++;
                        anchorReasons.Add(L.T("原绿 metadata 边界锚点 t=", "Original green line metadata boundary anchor t=") + R(e.TimeMs)
                            + " q=" + R(q) + " g=" + R(boundary.Time));
                    }
                    else
                    {
                        Entry normal = NewEventEntry(q, e, active, PriorityNormal);
                        normal.SourceTime = e.TimeMs;
                        normal.SourceOrder = normals.Count;
                        normals.Add(normal);
                    }
                }
            }

            List<string> warnings = new List<string>();
            int collisionCount = 0, dropped = 0;
            List<Entry> keptNormals = ResolveNormalConflicts(normals, options, warnings,
                ref collisionCount, ref dropped, out error);
            if (keptNormals == null) return false;

            // 原绿 metadata 独立保留：仅在实际 metadata 变化点、且该精确时间没有
            // 同字段候选行时补精确锚点；不是每条原绿都无意义补行。
            List<Entry> metadata = new List<Entry>();
            var existing = new Dictionary<double, Entry>();
            if (!result.IsFiltered && (metadataBoundaries.Count != 0 || redTimes.Count != 0))
            {
                foreach (Entry entry in keptNormals) IndexEntry(existing, entry);
                foreach (Entry entry in anchors) IndexEntry(existing, entry);
            }
            for (int i = 0; i < metadataBoundaries.Count; i++)
            {
                OsuTimingPoint g = metadataBoundaries[i].Point;
                double t = metadataBoundaries[i].Time;
                if (!IsFinite(t)) continue;
                if (HasExactMeta(existing, t, g)) continue;
                if (options.AnchorPolicy == SvGreenLineAnchorPolicy.RejectIfAnchorNeeded)
                {
                    error = L.T("原绿 metadata 需要精确锚点（t=", "Original green line metadata requires an exact anchor (t=") + R(t)
                        + L.T("），策略 RejectIfAnchorNeeded", "). Policy: RejectIfAnchorNeeded.");
                    return false;
                }
                double sv = StateAt(events, t);
                Entry m = NewEntry(t, sv, g, PriorityMetadata);
                m.IsMetadata = true;
                m.SourceOrder = metadata.Count;
                metadata.Add(m);
                IndexEntry(existing, m);
                anchorReasons.Add(L.T("原绿 metadata t=", "Original green line metadata t=") + R(t));
            }

            // 保留红线状态补行：红线在规则①/②覆盖内部时 T305 会抑制其事件，
            // 候选需在红线精确时间补 desired 最终 SV，避免红线复位后状态错。
            for (int i = 0; !result.IsFiltered && i < redTimes.Count; i++)
            {
                double r = redTimes[i];
                double desired = StateAt(events, r);
                if (!IsFinite(desired)) continue;
                if (desired == 1.0) continue;
                if (HasLineValue(existing, r, desired)) continue;
                if (options.AnchorPolicy == SvGreenLineAnchorPolicy.RejectIfAnchorNeeded)
                {
                    error = L.T("保留红线需要状态补行锚点（t=", "The retained red line needs an anchor to restore its SV (t=") + R(r) + ", desired="
                        + SvEngine.Num(desired) + L.T("），策略 RejectIfAnchorNeeded", "). Policy: RejectIfAnchorNeeded.");
                    return false;
                }
                OsuTimingPoint activeRed = ActiveMetadata(meta, r);
                Entry redState = NewEntry(r, desired, activeRed, PriorityAnchor);
                redState.IsAnchor = true;
                redState.IsRedState = true;
                redState.SourceOrder = anchors.Count;
                anchors.Add(redState);
                IndexEntry(existing, redState);
                redStateAnchors++;
                anchorReasons.Add(L.T("保留红线状态 t=", "Retained red line state t=") + R(r) + " desired="
                    + SvEngine.Num(desired));
            }

            List<Entry> all = new List<Entry>(keptNormals);
            all.AddRange(anchors);
            all.AddRange(metadata);
            all.Sort(CompareEntry);

            List<Entry> output = new List<Entry>();
            int anchorCollision = 0;
            int idx = 0;
            while (idx < all.Count)
            {
                double t = all[idx].Time;
                int end = idx + 1;
                while (end < all.Count && SameTime(all[end].Time, t)) end++;
                bool hasAnchor = false;
                for (int k = idx; k < end; k++)
                    if (all[k].IsAnchor || all[k].IsMetadata) hasAnchor = true;
                if (hasAnchor && end - idx > 1)
                {
                    anchorCollision += end - idx - 1;
                    warnings.Add(L.T("锚点同刻碰撞 ", "Anchor collision at ") + FormatTime(all[idx]) + L.T(" ms：", " ms: ")
                        + (end - idx) + L.T(" 行全部保留（不按普通策略丢锚）", " lines retained."));
                }
                for (int k = idx; k < end; k++) output.Add(all[k]);
                idx = end;
            }
            List<string> lines = new List<string>();
            for (int i = 0; i < output.Count; i++)
                lines.Add(FormatLine(output[i]));

            SvGreenLineExportResult built = new SvGreenLineExportResult();
            built.Lines = new ReadOnlyCollection<string>(lines);
            built.Text = string.Join("\r\n", lines.ToArray());
            built.Skips = new ReadOnlyCollection<SvGreenLineExportSkip>(skips);
            built.SkipSummary = BuildSkipSummary(skips);
            built.SkippedCount = skips.Count;
            built.GreenLineCount = lines.Count;
            built.CollisionCount = collisionCount;
            built.DroppedByLastWins = dropped;
            built.AnchorCount = redAnchors;
            built.CrossingRedCount = crossing;
            built.MetadataAnchorCount = metadata.Count;
            built.MetadataBoundaryAnchorCount = metadataBoundaryAnchors;
            built.RedStateAnchorCount = redStateAnchors;
            built.AnchorCollisionCount = anchorCollision;
            built.RedLineCount = redTimes.Count;
            built.AnchorReasons = new ReadOnlyCollection<string>(anchorReasons);
            built.Warnings = new ReadOnlyCollection<string>(warnings);
            built.FullGreenReplacement = true;
            built.IsEmptyReplacement = output.Count == 0;
            built.RequiresGreenAfterRedLines = RequiresGreenAfterRed(output, redTimes);
            built.Quantization = options.Quantization;
            built.ConflictPolicy = options.ConflictPolicy;
            built.AnchorPolicy = options.AnchorPolicy;
            built.LastEventTime = output.Count == 0 ? 0.0 : output[output.Count - 1].Time;
            export = built;
            return true;
        }

        static List<SvGreenLineExportSkip> CollectSkips(CompositeResult result, out string error)
        {
            error = "";
            List<SvGreenLineExportSkip> skips = new List<SvGreenLineExportSkip>();
            if (result.Skips == null) return skips;
            for (int i = 0; i < result.Skips.Count; i++)
            {
                CompositeSkip s = result.Skips[i];
                if (s == null || s.Reason == CompositeSkipReason.None) continue;
                if (s.Reason == CompositeSkipReason.Invalid
                    || s.Reason == CompositeSkipReason.MapCycle
                    || s.Reason == CompositeSkipReason.Defect
                    || s.Reason == CompositeSkipReason.Unsupported)
                {
                    error = L.T("存在不可导出的合成跳过（", "Export blocked by a skipped mapping (") + s.Reason + L.T("）：", "): ")
                        + (string.IsNullOrEmpty(s.Identity) ? (s.LayerId + "/" + s.BarId) : s.Identity);
                    return null;
                }
                if (s.Reason == CompositeSkipReason.Hidden) continue;
                SvGreenLineExportSkip es = new SvGreenLineExportSkip();
                es.LayerId = s.LayerId ?? "";
                es.BarId = s.BarId ?? "";
                es.Reason = s.Reason;
                es.Identity = s.Identity ?? "";
                es.Detail = s.Detail ?? "";
                skips.Add(es);
            }
            return skips;
        }

        static List<Entry> ResolveNormalConflicts(List<Entry> normals,
            SvGreenLineExportOptions options, List<string> warnings,
            ref int collisionCount, ref int dropped, out string error)
        {
            error = "";
            List<Entry> result = new List<Entry>();
            int i = 0;
            while (i < normals.Count)
            {
                double t = normals[i].Time;
                int end = i + 1;
                while (end < normals.Count && SameTime(normals[end].Time, t)) end++;
                int count = end - i;
                if (count > 1)
                {
                    collisionCount += count - 1;
                    if (options.ConflictPolicy == SvGreenLineConflictPolicy.Reject)
                    {
                        error = L.T("量化后同刻绿线冲突（", "Green lines collide after quantization (") + FormatTime(normals[i]) + L.T(" ms，共 ", " ms, ")
                            + count + L.T(" 条）；策略 Reject", " lines). Policy: Reject.");
                        return null;
                    }
                    if (options.ConflictPolicy == SvGreenLineConflictPolicy.LastWinsWarn)
                    {
                        dropped += count - 1;
                        warnings.Add(L.T("同刻冲突 ", "Collision at ") + FormatTime(normals[i]) + L.T(" ms：", " ms: ") + count
                            + L.T(" 条绿线，LastWinsWarn 保留最后一条", " green lines. LastWinsWarn retained the last line."));
                        result.Add(normals[end - 1]);
                    }
                    else
                    {
                        warnings.Add(L.T("同刻冲突 ", "Collision at ") + FormatTime(normals[i]) + L.T(" ms：", " ms: ") + count
                            + L.T(" 条绿线，KeepAll 全部输出", " green lines. KeepAll exported all lines."));
                        for (int k = i; k < end; k++) result.Add(normals[k]);
                    }
                }
                else result.Add(normals[i]);
                i = end;
            }
            return result;
        }

        static bool NeedsRedAnchor(double t, double q, List<double> reds,
            out double red, out bool crossing)
        {
            red = 0;
            crossing = false;
            double lower = Math.Min(t, q);
            int lo = 0, hi = reds.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (reds[mid] < lower) lo = mid + 1;
                else hi = mid;
            }
            if (lo == reds.Count || reds[lo] > Math.Max(t, q)) return false;
            red = reds[lo];
            crossing = (t < red && q >= red) || (t >= red && q < red);
            return true;
        }

        static Entry NewEntry(double time, double sv, OsuTimingPoint fieldSource, int priority)
        {
            Entry e = new Entry();
            e.Time = time; e.Sv = sv; e.Priority = priority;
            e.Meter = fieldSource == null ? DefaultMeter : fieldSource.Meter;
            e.SampleSet = fieldSource == null ? DefaultSampleSet : fieldSource.SampleSet;
            e.SampleIndex = fieldSource == null ? DefaultSampleIndex : fieldSource.SampleIndex;
            e.Volume = fieldSource == null ? DefaultVolume : fieldSource.Volume;
            e.Effects = fieldSource == null ? DefaultEffects : fieldSource.Effects;
            return e;
        }

        static Entry NewEventEntry(double time, CompositeEvent point, OsuTimingPoint source, int priority)
        {
            Entry entry = NewEntry(time, point.Sv, source, priority);
            if (!point.FilterMetadata.HasValue) return entry;
            SvFilterMetadata fields = point.FilterMetadata.Value;
            entry.Meter = fields.Meter;
            entry.SampleSet = fields.SampleSet;
            entry.SampleIndex = fields.SampleIndex;
            entry.Volume = fields.Volume;
            entry.Effects = fields.Effects;
            entry.Filtered = true;
            return entry;
        }

        static List<double> BuildFilteredBoundaries(OsuChart chart, List<CompositeEvent> events)
        {
            var times = new SortedSet<double>();
            foreach (CompositeEvent point in events)
                if (point.FilterExactBoundary) times.Add(point.TimeMs);
            foreach (OsuHitObject note in chart.HitObjects)
            {
                times.Add(note.Time);
                if (note.IsHold) times.Add(note.EndTime);
            }
            return new List<double>(times);
        }

        static bool NeedsFilteredAnchor(CompositeEvent point, double quantized, List<double> boundaries)
        {
            if (quantized == point.TimeMs) return false;
            if (point.FilterExactBoundary) return true;
            double lower = Math.Min(quantized, point.TimeMs), upper = Math.Max(quantized, point.TimeMs);
            int first = boundaries.BinarySearch(lower);
            if (first < 0) first = ~first;
            return first < boundaries.Count && boundaries[first] <= upper;
        }

        static string FormatLine(Entry e)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(FormatTime(e));
            sb.Append(',');
            sb.Append(SvEngine.Num(-100.0 / e.Sv));
            sb.Append(',');
            sb.Append(e.Meter.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(e.SampleSet.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(e.SampleIndex.ToString(CultureInfo.InvariantCulture));
            sb.Append(',');
            sb.Append(e.Volume.ToString(CultureInfo.InvariantCulture));
            sb.Append(",0,");
            sb.Append(e.Effects.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        static string FormatTime(Entry e)
        {
            // 精确锚点/原绿 metadata：R 写出，禁止 G15 二次量化；普通量化行沿用 SvEngine.Num。
            if (e.IsAnchor || e.IsMetadata)
            {
                double v = e.Time;
                if (!e.Filtered && Math.Abs(v) < 5e-15) v = 0.0;
                return v.ToString("R", CultureInfo.InvariantCulture);
            }
            return SvEngine.Num(e.Time);
        }

        static void IndexEntry(Dictionary<double, Entry> existing, Entry entry)
        {
            existing.TryGetValue(entry.Time, out entry.NextAtTime);
            existing[entry.Time] = entry;
        }

        static bool HasExactMeta(Dictionary<double, Entry> existing, double time, OsuTimingPoint g)
        {
            Entry e;
            existing.TryGetValue(time, out e);
            for (; e != null; e = e.NextAtTime)
            {
                if (e.Meter == g.Meter && e.SampleSet == g.SampleSet
                    && e.SampleIndex == g.SampleIndex && e.Volume == g.Volume
                    && e.Effects == g.Effects) return true;
            }
            return false;
        }

        static bool RequiresGreenAfterRed(List<Entry> output, List<double> redTimes)
        {
            int green = 0, red = 0;
            while (green < output.Count && red < redTimes.Count)
            {
                double t = output[green].Time;
                double r = redTimes[red];
                if (t == r) return true;
                if (t < r) green++;
                else red++;
            }
            return false;
        }

        static bool NeedsMetadataBoundaryAnchor(double t, double q,
            List<MetaBoundary> boundaries, out MetaBoundary found)
        {
            found = null;
            if (t == q) return false;
            double lower = Math.Min(t, q);
            double upper = Math.Max(t, q);
            // When rounding down, landing on the lower boundary also needs an anchor.
            bool includeLower = q < t;
            int lo = 0, hi = boundaries.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                double boundary = boundaries[mid].Time;
                if (boundary < lower || (!includeLower && boundary == lower)) lo = mid + 1;
                else hi = mid;
            }
            if (lo == boundaries.Count || boundaries[lo].Time > upper) return false;
            found = boundaries[lo];
            return true;
        }

        static List<MetaBoundary> BuildMetadataBoundaries(List<MetaPoint> meta)
        {
            List<MetaBoundary> list = new List<MetaBoundary>();
            OsuTimingPoint previous = null;
            for (int i = 0; i < meta.Count; i++)
            {
                if (meta[i].Red)
                {
                    previous = meta[i].Point;
                    continue;
                }
                OsuTimingPoint g = meta[i].Point;
                bool changed = previous == null ? !IsDefaultFields(g) : !SameFields(previous, g);
                previous = g;
                if (!changed) continue;
                MetaBoundary b = new MetaBoundary();
                b.Point = g;
                b.Time = g.TimeExact;
                list.Add(b);
            }
            return list;
        }

        static bool HasLineValue(Dictionary<double, Entry> existing, double time, double sv)
        {
            Entry e;
            existing.TryGetValue(time, out e);
            for (; e != null; e = e.NextAtTime)
                if (Math.Abs(e.Sv - sv) <= 1e-12) return true;
            return false;
        }

        static bool IsDefaultFields(OsuTimingPoint p)
        {
            return p != null && p.Meter == DefaultMeter && p.SampleSet == DefaultSampleSet
                && p.SampleIndex == DefaultSampleIndex && p.Volume == DefaultVolume
                && p.Effects == DefaultEffects;
        }

        static bool SameFields(OsuTimingPoint a, OsuTimingPoint b)
        {
            if (a == null || b == null) return false;
            return a.Meter == b.Meter && a.SampleSet == b.SampleSet
                && a.SampleIndex == b.SampleIndex && a.Volume == b.Volume
                && a.Effects == b.Effects;
        }

        static double StateAt(List<CompositeEvent> events, double time)
        {
            int lo = 0, hi = events.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (events[mid].TimeMs <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo == 0 ? 1.0 : events[lo - 1].Sv;
        }

        static List<CompositeEvent> NormalizeEffective(IList<CompositeEvent> source, out string error)
        {
            error = "";
            List<IndexedEvent> list = new List<IndexedEvent>();
            for (int i = 0; i < source.Count; i++)
            {
                CompositeEvent e = source[i];
                if (e == null) { error = L.T("EffectiveEvents 含空事件", "An effective SV event is missing."); return null; }
                if (!IsFinite(e.TimeMs) || !IsFinite(e.Sv))
                { error = L.T("EffectiveEvents 含非有限时间/SV", "Effective event time and SV must be finite."); return null; }
                IndexedEvent ie = new IndexedEvent();
                ie.Event = e; ie.Index = i;
                list.Add(ie);
            }
            list.Sort(delegate (IndexedEvent a, IndexedEvent b)
            {
                int c = a.Event.TimeMs.CompareTo(b.Event.TimeMs);
                if (c != 0) return c;
                c = a.Event.Order.CompareTo(b.Event.Order);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
            List<CompositeEvent> result = new List<CompositeEvent>();
            for (int i = 0; i < list.Count; i++)
            {
                CompositeEvent e = list[i].Event;
                if (result.Count > 0 && result[result.Count - 1].TimeMs == e.TimeMs)
                    result[result.Count - 1] = e;
                else
                    result.Add(e);
            }
            return result;
        }

        sealed class IndexedEvent
        {
            public CompositeEvent Event;
            public int Index;
        }

        sealed class MetaPoint
        {
            public OsuTimingPoint Point;
            public int Index;
            public bool Red;
        }

        sealed class MetaBoundary
        {
            public OsuTimingPoint Point;
            public double Time;
        }

        static List<MetaPoint> BuildMetadata(OsuChart chart)
        {
            List<MetaPoint> list = new List<MetaPoint>();
            if (chart.TimingPoints == null) return list;
            for (int i = 0; i < chart.TimingPoints.Count; i++)
            {
                OsuTimingPoint p = chart.TimingPoints[i];
                if (p == null || !IsFinite(p.TimeExact)) continue;
                MetaPoint m = new MetaPoint();
                m.Point = p; m.Index = i; m.Red = p.Uninherited;
                list.Add(m);
            }
            list.Sort(delegate (MetaPoint a, MetaPoint b)
            {
                int c = a.Point.TimeExact.CompareTo(b.Point.TimeExact);
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
            return list;
        }

        static OsuTimingPoint ActiveMetadata(List<MetaPoint> points, double time)
        {
            int lo = 0, hi = points.Count;
            while (lo < hi)
            {
                int mid = lo + (hi - lo) / 2;
                if (points[mid].Point.TimeExact <= time) lo = mid + 1;
                else hi = mid;
            }
            return lo > 0 ? points[lo - 1].Point : null;
        }

        static int CompareEntry(Entry a, Entry b)
        {
            int c = a.Time.CompareTo(b.Time);
            if (c != 0) return c;
            c = a.Priority.CompareTo(b.Priority);
            return c != 0 ? c : a.SourceOrder.CompareTo(b.SourceOrder);
        }

        static double Quantize(double time, SvGreenLineQuantization mode)
        {
            if (mode == SvGreenLineQuantization.OneMillisecondRoundAway)
                return SvEngine.RoundHalfUp(time, 0);
            return SvEngine.RoundHalfUp(time, 3);
        }

        static bool SameTime(double a, double b) { return a == b; }
        static bool IsFinite(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }
        static string R(double v) { return v.ToString("R", CultureInfo.InvariantCulture); }

        static string BuildSkipSummary(List<SvGreenLineExportSkip> skips)
        {
            if (skips.Count == 0) return "";
            int missing = 0, empty = 0, invalidCompound = 0, other = 0;
            for (int i = 0; i < skips.Count; i++)
            {
                if (skips[i].Reason == CompositeSkipReason.Missing) missing++;
                else if (skips[i].Reason == CompositeSkipReason.Empty) empty++;
                else if (skips[i].Reason == CompositeSkipReason.InvalidCompound) invalidCompound++;
                else other++;
            }
            StringBuilder sb = new StringBuilder();
            sb.Append(L.T("已跳过 ", "Skipped "));
            sb.Append(skips.Count.ToString(CultureInfo.InvariantCulture));
            sb.Append(skips.Count == 1 ? L.T(" 条（", " mapping (") : L.T(" 条（", " mappings ("));
            bool first = true;
            if (empty > 0)
            {
                sb.Append(L.T("源图案为空 ", "empty source pattern: "));
                sb.Append(empty.ToString(CultureInfo.InvariantCulture));
                first = false;
            }
            if (missing > 0)
            {
                if (!first) sb.Append(L.T("，", ","));
                sb.Append(L.T("源已删除 ", "source deleted: "));
                sb.Append(missing.ToString(CultureInfo.InvariantCulture));
                first = false;
            }
            if (invalidCompound > 0)
            {
                if (!first) sb.Append(L.T("，", ","));
                sb.Append(L.T("复合映射失效 ", "invalid composite mapping: "));
                sb.Append(invalidCompound.ToString(CultureInfo.InvariantCulture));
                first = false;
            }
            if (other > 0)
            {
                if (!first) sb.Append(L.T("，", ","));
                sb.Append(L.T("其他跳过 ", "other: "));
                sb.Append(other.ToString(CultureInfo.InvariantCulture));
            }
            sb.Append(L.T("）", ")"));
            return sb.ToString();
        }

        sealed class Entry
        {
            public Entry NextAtTime;
            public bool Filtered;
            public double Time;
            public double Sv;
            public int Meter, SampleSet, SampleIndex, Volume, Effects;
            public int Priority;
            public int SourceOrder;
            public double SourceTime;
            public bool IsAnchor;
            public bool IsMetadata;
            public bool IsRedState;
            public bool RedCrossing;
            public bool MetadataBoundary;
        }
    }
}
