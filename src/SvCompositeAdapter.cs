using System;
using System.Collections.Generic;

namespace StutterPro
{
    /// <summary>
    /// S1.2 只读适配：把真实 MainForm 的 project/target/chart 映射为 A 的 CompositeInput。
    /// 不写模型/Dirty/Undo/保存/UI，不复制 TimeExact/clamp/排序；源/时间/快照语义全由 A 投影负责。
    /// </summary>
    internal static class SvCompositeAdapter
    {
        public static bool TryBuildInput(Doc project, BeatmapDoc target, OsuChart chart,
            out CompositeInput input, out string error)
        {
            input = null;
            error = "";
            if (project == null) { error = L.T("project 为空", "No project is open."); return false; }
            if (target == null) { error = L.T("target 为空", "The target beatmap is missing."); return false; }
            if (chart == null) { error = L.T("chart 为空", "No beatmap is loaded."); return false; }
            if (target.SvUnsupported)
            {
                error = L.T("target SV 数据版本不受支持，不能生成合成输入", "The beatmap uses an unsupported SV data version.");
                return false;
            }

            List<CompositeLayer> layers = new List<CompositeLayer>();
            var sources = new Dictionary<string, SourcePatternOption>(StringComparer.Ordinal);
            double earliestBarStart = 0.0;
            bool hasBarStart = false;
            if (target.SvLayers != null)
            {
                for (int li = 0; li < target.SvLayers.Count; li++)
                {
                    SvLayerData layer = target.SvLayers[li];
                    if (layer == null) { error = L.T("layers[", "Layer [") + li + L.T("] 为空", "] is missing."); return false; }
                    CompositeLayer cl = new CompositeLayer();
                    cl.LayerId = layer.Id ?? "";
                    cl.ListIndex = li;
                    cl.Visible = layer.Visible;
                    cl.Bars = new List<CompositeBar>();
                    IList<SvBarData> bars = layer.Bars;
                    if (layer.Visible && layer.Batches.Count > 0)
                    {
                        var expanded = new List<SvBarData>(layer.Bars);
                        foreach (SvBatchMappingData batch in layer.Batches)
                        {
                            if (batch == null) { error = L.T("图层包含空批量条", "A batch mapping is missing from the layer."); return false; }
                            if (!batch.Participates)
                            {
                                cl.Bars.Add(SkipBatch(layer, batch, CompositeSkipReason.Hidden));
                                continue;
                            }
                            if (batch.IsCompound)
                            {
                                IList<SvGradientMember> gradient;
                                string gradientError;
                                if (!SvGradientGenerator.TryResolve(project, batch, out gradient, out gradientError))
                                {
                                    cl.Bars.Add(SkipBatch(layer, batch, CompositeSkipReason.InvalidCompound));
                                    continue;
                                }
                                for (int i = 0; i < batch.Members.Count; i++)
                                    expanded.Add(SvGradientGenerator.Materialize(batch.Members[i], gradient[i]));
                                continue;
                            }
                            SourcePatternOption option = FindSource(project, target, batch.SourceSheetId, sources);
                            if (option == null || option.State != SourcePatternState.Ok)
                            {
                                cl.Bars.Add(SkipBatch(layer, batch, MapSkip(option)));
                                continue;
                            }
                            expanded.AddRange(batch.Members);
                        }
                        bars = expanded;
                    }
                    if (bars != null)
                    {
                        for (int bi = 0; bi < bars.Count; bi++)
                        {
                            SvBarData bar = bars[bi];
                            if (bar == null)
                            {
                                if (!layer.Visible) continue;
                                error = L.T("layers[", "Layer [") + li + L.T("].Bars[", "], SV bar [") + bi + L.T("] 为空", "] is missing.");
                                return false;
                            }
                            string identity = IdentityFor(layer.Id, bar.Id, bar.SourceSheetId);
                            CompositeBar cb = new CompositeBar();
                            cb.BarId = bar.Id ?? "";
                            cb.LayerId = layer.Id ?? "";
                            cb.StartMs = bar.StartMs;
                            cb.EndMs = bar.EndMs;
                            cb.Rule = bar.RuleOverride.HasValue ? bar.RuleOverride.Value : layer.DefaultRule;
                            cb.Identity = identity;
                            cl.Bars.Add(cb);
                            // 层关闭交由 core 标记。条关闭时单独跳过，轨道仍可投影该条的自身曲线。
                            if (!layer.Visible) continue;
                            if (!bar.Participates)
                            {
                                cb.Skip = CompositeSkipReason.Hidden;
                                continue;
                            }
                            if (!IsFinite(bar.StartMs) || !IsFinite(bar.EndMs) || !(bar.EndMs > bar.StartMs))
                            {
                                error = L.T("layers[", "Layer [") + li + L.T("].Bars[", "], SV bar [") + bi + L.T("] 结构非法：Start/End 必须有限且 Start<End", "] needs finite times with start before end.");
                                return false;
                            }
                            SvBarCurveProjection curve;
                            string curveError;
                            SourcePatternOption option = bar.Detached ? null : FindSource(project, target, bar.SourceSheetId, sources);
                            bool projected = bar.Detached
                                ? SvBarCurveProjection.TryBuild(project, target, bar, out curve, out curveError)
                                : SvBarCurveProjection.TryBuildLinked(option, bar, out curve, out curveError);
                            if (projected)
                            {
                                List<CompositeSegment> segments = new List<CompositeSegment>();
                                if (curve.Segments != null)
                                {
                                    for (int si = 0; si < curve.Segments.Count; si++)
                                    {
                                        SvBarCurveSegment seg = curve.Segments[si];
                                        if (seg == null) continue;
                                        CompositeSegment cs = new CompositeSegment();
                                        cs.StartMs = seg.StartMs;
                                        cs.EndMs = seg.EndMs;
                                        cs.Sv = seg.Sv;
                                        cs.Identity = identity;
                                        segments.Add(cs);
                                    }
                                }
                                string structureError;
                                if (!ValidateCurveStructure(curve, bar, segments, out structureError))
                                {
                                    error = L.T("layers[", "Layer [") + li + L.T("].Bars[", "], SV bar [") + bi + L.T("] 结构非法：", "] is invalid: ") + structureError;
                                    return false;
                                }
                                if (HasOutOfRangeSv(segments)
                                    || !IsFinite(curve.BaseSpeed) || curve.BaseSpeed < 0.01 || curve.BaseSpeed > 10.0)
                                {
                                    // 源派生 SV/BaseSpeed 有效范围异常：单条 Defect skip，可定位 identity；
                                    // 不当作结构 input defect 让整层失败。
                                    cb.BaseSpeed = 0.0;
                                    cb.Segments = null;
                                    cb.Skip = CompositeSkipReason.Defect;
                                }
                                else
                                {
                                    cb.BaseSpeed = curve.BaseSpeed;
                                    cb.Segments = segments;
                                    if (!hasBarStart || bar.StartMs < earliestBarStart)
                                    {
                                        earliestBarStart = bar.StartMs;
                                        hasBarStart = true;
                                    }
                                }
                            }
                            else
                            {
                                cb.Skip = bar.Detached ? CompositeSkipReason.Defect : MapSkip(option);
                            }
                        }
                    }
                    layers.Add(cl);
                }
            }

            double compositionStart = 0.0;
            if (target.SvBaseVisible && chart.TimingPoints != null)
            {
                for (int i = 0; i < chart.TimingPoints.Count; i++)
                {
                    OsuTimingPoint tp = chart.TimingPoints[i];
                    if (tp == null) continue;
                    double t = tp.TimeExact;
                    if (!double.IsNaN(t) && !double.IsInfinity(t) && t < compositionStart)
                        compositionStart = t;
                }
            }
            if (hasBarStart && earliestBarStart < compositionStart) compositionStart = earliestBarStart;
            List<CompositeBaseEvent> mappedBase = new List<CompositeBaseEvent>();
            if (!target.SvBaseVisible)
            {
                // CR-095：隐藏 osu 只读轨时原谱 SV 退出最终合成；中性 Initial=1，不读原谱绿线。
                CompositeBaseEvent neutral = new CompositeBaseEvent();
                neutral.TimeMs = compositionStart;
                neutral.Sv = 1.0;
                neutral.Kind = CompositeEventKind.Initial;
                neutral.Identity = "base:hidden";
                mappedBase.Add(neutral);
            }
            else
            {
                IList<OsuSvBaseEvent> baseEvents;
                string baseError;
                if (!OsuSvProjection.TryBuildBaseEvents(chart, compositionStart, out baseEvents, out baseError))
                {
                    error = string.IsNullOrEmpty(baseError) ? L.T("base 投影失败", "Could not build the base SV curve.") : baseError;
                    return false;
                }
                for (int i = 0; i < baseEvents.Count; i++)
                {
                    OsuSvBaseEvent e = baseEvents[i];
                    if (e == null) { error = L.T("base event 为空", "A base timing event is missing."); return false; }
                    CompositeBaseEvent cb = new CompositeBaseEvent();
                    cb.TimeMs = e.TimeMs;
                    cb.Sv = e.Sv;
                    cb.Kind = MapBaseKind(e.Kind);
                    cb.Identity = e.Identity ?? "";
                    mappedBase.Add(cb);
                }
            }

            CompositeInput built = new CompositeInput();
            built.CompositionStartMs = compositionStart;
            built.BaseEvents = mappedBase;
            built.Layers = layers;
            input = built;
            return true;
        }

        /// <summary>便捷只读合成；不修改 input/project/target。</summary>
        internal static bool TryComposeLayerGroup(Doc project, BeatmapDoc target, OsuChart chart,
            SvLayerTrack group, out CompositeResult result, out string error)
        {
            var local = new BeatmapDoc(target.Name) { Id = target.Id, BaseBpm = target.BaseBpm, SvBaseVisible = false };
            for (int i = group.Start; i < group.Start + group.Count; i++)
                local.SvLayers.Add(target.SvLayers[i]);
            return TryCompose(project, local, chart, out result, out error);
        }

        public static bool TryCompose(Doc project, BeatmapDoc target, OsuChart chart,
            out CompositeResult result, out string error)
        {
            result = null;
            CompositeInput input;
            if (!TryBuildInput(project, target, chart, out input, out error)) return false;
            CompositeResult source;
            if (!SvCompositeEngine.TryCompose(input, out source, out error)) return false;
            if (target.SvFilters != null && target.SvFilters.Count == 0)
            {
                result = source;
                return true;
            }
            return SvFilterTimeline.TryApply(source, chart, target.SvFilters, out result, out error);
        }

        static string IdentityFor(string layerId, string barId, string sourceId)
        {
            return "layer:" + (layerId ?? "") + "|bar:" + (barId ?? "") + "|source:" + (sourceId ?? "");
        }

        static bool ValidateCurveStructure(SvBarCurveProjection curve, SvBarData bar,
            List<CompositeSegment> segments, out string error)
        {
            error = "";
            if (curve == null || bar == null || segments == null || segments.Count == 0)
            {
                error = L.T("曲线/段为空", "Missing SV curve or curve segments.");
                return false;
            }
            double expected = bar.StartMs;
            double tolerance = Math.Max(1e-6, Math.Abs(bar.EndMs - bar.StartMs) * 1e-9);
            for (int i = 0; i < segments.Count; i++)
            {
                CompositeSegment seg = segments[i];
                if (seg == null) { error = L.T("段为空", "A curve segment is missing."); return false; }
                if (!IsFinite(seg.StartMs) || !IsFinite(seg.EndMs) || !IsFinite(seg.Sv))
                { error = L.T("段时间/SV 非有限", "Curve segment time and SV must be finite."); return false; }
                if (!(seg.EndMs > seg.StartMs)) { error = L.T("段时长非正", "Curve segment duration must be positive."); return false; }
                if (Math.Abs(seg.StartMs - expected) > tolerance)
                { error = L.T("段不连续", "Curve segments must be consecutive."); return false; }
                expected = seg.EndMs;
            }
            if (Math.Abs(expected - bar.EndMs) > tolerance)
            {
                error = L.T("段未覆盖到 bar.EndMs", "The curve segments must reach the end of the SV bar.");
                return false;
            }
            return true;
        }

        static bool HasOutOfRangeSv(List<CompositeSegment> segments)
        {
            if (segments == null) return false;
            for (int i = 0; i < segments.Count; i++)
            {
                CompositeSegment seg = segments[i];
                if (seg != null && (seg.Sv < 0.01 || seg.Sv > 10.0)) return true;
            }
            return false;
        }

        static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        static SourcePatternOption FindSource(Doc project, BeatmapDoc target, string sourceId,
            Dictionary<string, SourcePatternOption> sources)
        {
            string key = sourceId ?? "";
            SourcePatternOption option;
            if (!sources.TryGetValue(key, out option))
            {
                option = SourcePatternCatalog.Find(project, target, key);
                sources.Add(key, option);
            }
            return option;
        }

        static CompositeBar SkipBatch(SvLayerData layer, SvBatchMappingData batch, CompositeSkipReason reason)
        {
            return new CompositeBar
            {
                BarId = batch.Id,
                LayerId = layer.Id,
                StartMs = batch.StartMs,
                EndMs = batch.EndMs,
                Identity = IdentityFor(layer.Id, batch.Id, batch.SourceSheetId),
                Skip = reason
            };
        }

        static CompositeSkipReason MapSkip(SourcePatternOption option)
        {
            if (option == null) return CompositeSkipReason.Missing;
            switch (option.State)
            {
                case SourcePatternState.Missing: return CompositeSkipReason.Missing;
                case SourcePatternState.Empty: return CompositeSkipReason.Empty;
                case SourcePatternState.Invalid: return CompositeSkipReason.Invalid;
                case SourcePatternState.MapCycle: return CompositeSkipReason.MapCycle;
                default: return CompositeSkipReason.Defect;
            }
        }

        static CompositeEventKind MapBaseKind(OsuSvBaseEventKind kind)
        {
            switch (kind)
            {
                case OsuSvBaseEventKind.Red: return CompositeEventKind.BaseRed;
                case OsuSvBaseEventKind.Green: return CompositeEventKind.BaseGreen;
                default: return CompositeEventKind.Initial;
            }
        }
    }
}
