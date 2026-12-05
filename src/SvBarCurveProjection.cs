using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StutterPro
{
    /// <summary>
    /// 图案长条自身覆盖前的 SV 折线段：已换算到长条绝对时间。
    /// StartMs = 下端（判定线下方），EndMs = 上端；Sv 为该段自身覆盖 SV。
    /// </summary>
    internal sealed class SvBarCurveSegment
    {
        public readonly double StartMs;
        public readonly double EndMs;
        public readonly double Sv;

        internal SvBarCurveSegment(double startMs, double endMs, double sv)
        {
            StartMs = startMs;
            EndMs = endMs;
            Sv = sv;
        }
    }

    /// <summary>
    /// 只读投影：由 bar.Start/End 与源片段（联动）或脱离快照（Detached）换算出的
    /// 绝对时间折线段。只给 B 绘制/命中使用；不写模型/保存格式/规则/时间。
    /// </summary>
    internal sealed class SvBarCurveProjection
    {
        public readonly double StartMs;
        public readonly double EndMs;
        public readonly double BaseSpeed;
        public readonly double MaxSv;
        public readonly double AverageSv;
        public readonly bool Detached;
        public readonly IList<SvBarCurveSegment> Segments;

        SvBarCurveProjection(double startMs, double endMs, double baseSpeed, double maxSv,
            bool detached, List<SvBarCurveSegment> segments)
        {
            StartMs = startMs;
            EndMs = endMs;
            BaseSpeed = baseSpeed;
            MaxSv = maxSv;
            Detached = detached;
            Segments = new ReadOnlyCollection<SvBarCurveSegment>(segments);

            // 实际有效绝对段时长加权：Σ(dur*Sv)/Σdur；不修改 Segments/Base。
            // BuildAbsolute 只输出 dur>0 的段；这里再防御异常输入。
            double sumDuration = 0.0;
            double sumWeighted = 0.0;
            for (int i = 0; i < segments.Count; i++)
            {
                SvBarCurveSegment seg = segments[i];
                if (seg == null) continue;
                double dur = seg.EndMs - seg.StartMs;
                if (!(dur > 0) || double.IsNaN(dur) || double.IsInfinity(dur)) continue;
                sumDuration += dur;
                sumWeighted += dur * seg.Sv;
            }
            AverageSv = sumDuration > 0 && !double.IsNaN(sumWeighted) && !double.IsInfinity(sumWeighted)
                ? sumWeighted / sumDuration : 0.0;
        }

        /// <summary>
        /// 生产投影入口。联动从 target-scoped SourcePatternCatalog 取当前源片段；
        /// Detached 只读 bar.Snapshot（不读源），源后改/空/删不影响。
        /// 空/缺/Invalid/MapCycle/Empty/非法快照/非法段返回 false，不伪造。
        /// </summary>
        public static bool TryBuild(Doc project, BeatmapDoc target, SvBarData bar,
            out SvBarCurveProjection projection, out string error)
        {
            projection = null;
            error = "";
            if (bar == null)
            {
                error = L.T("bar 为空", "The SV bar is missing.");
                return false;
            }
            if (!IsFinite(bar.StartMs) || !IsFinite(bar.EndMs) || !(bar.EndMs > bar.StartMs))
            {
                error = L.T("长条时间必须为有限值且 StartMs < EndMs", "The SV bar needs finite times with start before end.");
                return false;
            }

            if (bar.Detached) return TryBuildDetached(bar, out projection, out error);
            return TryBuildLinked(SourcePatternCatalog.Find(project, target, bar.SourceSheetId), bar,
                out projection, out error);
        }

        internal static bool TryBuildLinked(SourcePatternOption option, SvBarData bar,
            out SvBarCurveProjection projection, out string error)
        {
            projection = null;
            error = "";
            if (bar == null || bar.Detached)
            {
                error = L.T("联动投影需要联动长条", "The SV bar must be linked to a source pattern.");
                return false;
            }
            if (option == null)
            {
                error = L.T("源图案不存在，无法投影", "Could not draw the SV curve: source pattern is missing.");
                return false;
            }
            if (!string.Equals(option.SheetId, bar.SourceSheetId, StringComparison.Ordinal))
            {
                error = L.T("源片段与长条来源不一致", "The curve segments and SV bar use different source patterns.");
                return false;
            }
            switch (option.State)
            {
                case SourcePatternState.Missing:
                    error = L.T("源图案已删除，无法投影", "Could not draw the SV curve: source pattern was deleted.");
                    return false;
                case SourcePatternState.Empty:
                    error = L.T("源图案为空，无法投影", "Could not draw the SV curve: source pattern is empty.");
                    return false;
                case SourcePatternState.Invalid:
                    error = L.T("源图案计算缺陷，无法投影", "Could not draw the SV curve: source pattern failed to calculate.") +
                        (string.IsNullOrEmpty(option.Diagnostic) ? "" : L.T("：", " ") + option.Diagnostic);
                    return false;
                case SourcePatternState.MapCycle:
                    error = L.T("源图案映射循环，无法投影", "Could not draw the SV curve: circular mapping in the source pattern.") +
                        (string.IsNullOrEmpty(option.Diagnostic) ? "" : L.T("：", " ") + option.Diagnostic);
                    return false;
                case SourcePatternState.Ok:
                    break;
                default:
                    error = L.T("源图案状态不可投影：", "The source pattern cannot be drawn: ") + option.State;
                    return false;
            }

            PatternFragmentSnapshot fragment = option.Fragment;
            if (fragment == null || fragment.Status != PatternFragmentStatus.Ok)
            {
                error = L.T("源图案片段不可用，无法投影", "Could not draw the SV curve: source pattern segments are unavailable.");
                return false;
            }
            if (!IsFinite(fragment.BaseSpeed) || fragment.BaseSpeed <= 0)
            {
                error = L.T("源图案基准速度非法，无法投影", "Could not draw the SV curve: source pattern has an invalid base speed.");
                return false;
            }
            if (fragment.Segments == null || fragment.Segments.Count == 0)
            {
                error = L.T("源图案没有有效段，无法投影", "Could not draw the SV curve: source pattern has no valid segments.");
                return false;
            }

            List<double> ratios = new List<double>();
            List<double> svs = new List<double>();
            double sumRatio = 0.0;
            for (int i = 0; i < fragment.Segments.Count; i++)
            {
                PatternFragmentRow row = fragment.Segments[i];
                if (!ValidateRelativeSegment(row == null ? 0 : row.Ratio, row == null ? 0 : row.Sv,
                    i, L.T("源图案", "Source pattern"), out error)) return false;
                ratios.Add(row.Ratio);
                svs.Add(row.Sv);
                sumRatio += row.Ratio;
                if (!IsFinite(sumRatio))
                {
                    error = L.T("源图案段占比累计溢出，无法投影", "Could not draw the SV curve: the source pattern’s combined length ratios are out of range.");
                    return false;
                }
            }
            if (Math.Abs(sumRatio - 1.0) > SvDetachedSnapshot.RatioSumTolerance)
            {
                error = L.T("源图案段占比合计不为 1，无法投影（当前 ", "Could not draw the SV curve: source pattern length ratios must sum to 1 (current sum: ") + R(sumRatio) + L.T("）", ")");
                return false;
            }
            return BuildAbsolute(bar, fragment.BaseSpeed, ratios, svs, false,
                out projection, out error);
        }

        static bool TryBuildDetached(SvBarData bar, out SvBarCurveProjection projection, out string error)
        {
            projection = null;
            error = "";
            SvDetachedSnapshot snapshot = bar.Snapshot;
            if (snapshot == null)
            {
                error = L.T("脱离快照为空，无法投影", "Could not draw the SV curve: the detached snapshot is missing.");
                return false;
            }
            SvModelValidation snapshotValidation = snapshot.Validate();
            if (!snapshotValidation.IsValid)
            {
                error = L.T("脱离快照校验失败：", "Detached snapshot validation failed: ") + snapshotValidation.ToString();
                return false;
            }
            if (!IsFinite(snapshot.BaseSpeed) || snapshot.BaseSpeed <= 0)
            {
                error = L.T("脱离快照基准速度非法，无法投影", "Could not draw the SV curve: the detached snapshot has an invalid base speed.");
                return false;
            }
            if (snapshot.Segments == null || snapshot.Segments.Count == 0)
            {
                error = L.T("脱离快照没有有效段，无法投影", "Could not draw the SV curve: the detached snapshot has no valid segments.");
                return false;
            }

            List<double> ratios = new List<double>();
            List<double> svs = new List<double>();
            double sumRatio = 0.0;
            for (int i = 0; i < snapshot.Segments.Count; i++)
            {
                SvSegmentData seg = snapshot.Segments[i];
                if (!ValidateRelativeSegment(seg == null ? 0 : seg.Ratio, seg == null ? 0 : seg.Sv,
                    i, L.T("脱离快照", "Detached snapshot"), out error)) return false;
                ratios.Add(seg.Ratio);
                svs.Add(seg.Sv);
                sumRatio += seg.Ratio;
                if (!IsFinite(sumRatio))
                {
                    error = L.T("脱离快照段占比累计溢出，无法投影", "Could not draw the SV curve: the detached snapshot’s combined length ratios are out of range.");
                    return false;
                }
            }
            if (Math.Abs(sumRatio - 1.0) > SvDetachedSnapshot.RatioSumTolerance)
            {
                error = L.T("脱离快照段占比合计不为 1，无法投影（当前 ", "Could not draw the SV curve: detached snapshot length ratios must sum to 1 (current sum: ") + R(sumRatio) + L.T("）", ")");
                return false;
            }
            return BuildAbsolute(bar, snapshot.BaseSpeed, ratios, svs, true,
                out projection, out error);
        }

        static bool ValidateRelativeSegment(double ratio, double sv, int index, string prefix,
            out string error)
        {
            error = "";
            if (!IsFinite(ratio) || ratio <= 0)
            {
                error = prefix + L.T("第 ", " segment ") + (index + 1) + L.T(" 段 ratio 非法，无法投影", " has an invalid length ratio.");
                return false;
            }
            if (!IsFinite(sv) || sv <= 0)
            {
                error = prefix + L.T("第 ", " segment ") + (index + 1) + L.T(" 段 SV 非法，无法投影", " has an invalid SV.");
                return false;
            }
            double product = ratio * sv;
            if (!IsFinite(product))
            {
                error = prefix + L.T("第 ", " segment ") + (index + 1) + L.T(" 段值溢出，无法投影", " has a value outside the supported range.");
                return false;
            }
            return true;
        }

        static bool BuildAbsolute(SvBarData bar, double baseSpeed, IList<double> ratios,
            IList<double> svs, bool detached, out SvBarCurveProjection projection, out string error)
        {
            projection = null;
            error = "";
            if (ratios == null || svs == null || ratios.Count == 0 || ratios.Count != svs.Count)
            {
                error = L.T("投影段为空，无法投影", "Could not draw the SV curve without segments.");
                return false;
            }
            double duration = bar.EndMs - bar.StartMs;
            if (!IsFinite(duration) || !(duration > 0))
            {
                error = L.T("长条时间跨度非法，无法投影", "Could not draw the SV curve: the bar’s time span is invalid.");
                return false;
            }

            List<SvBarCurveSegment> segments = new List<SvBarCurveSegment>();
            double cursor = bar.StartMs;
            double maxSv = 0.0;
            for (int i = 0; i < ratios.Count; i++)
            {
                double ratio = ratios[i];
                double sv = svs[i];
                double rawEnd = cursor + duration * ratio;
                if (!IsFinite(cursor) || !IsFinite(rawEnd) || !(rawEnd > cursor))
                {
                    error = L.T("投影边界非法（第 ", "The curve boundary is invalid (segment ") + (i + 1) + L.T(" 段）", ").");
                    return false;
                }
                segments.Add(new SvBarCurveSegment(cursor, rawEnd, sv));
                cursor = rawEnd;
                if (sv > maxSv) maxSv = sv;
            }

            // ΣRatio≈1 已通过容差；将最后一段终点对齐到 bar.EndMs，避免累计误差造成
            // 曲线终点与长条上端 1 ulp 缺口（不伪造异常数据，只吸收容差内的累计误差）。
            if (segments.Count > 0)
            {
                double tol = Math.Max(1e-6, Math.Abs(duration) * SvDetachedSnapshot.RatioSumTolerance);
                if (Math.Abs(cursor - bar.EndMs) > tol)
                {
                    error = L.T("投影终点与长条结束不一致，无法投影", "The SV curve end time differs from the bar’s end time.");
                    return false;
                }
                SvBarCurveSegment last = segments[segments.Count - 1];
                if (!(bar.EndMs > last.StartMs))
                {
                    error = L.T("投影边界非法（末段）", "The curve boundary is invalid in the final segment.");
                    return false;
                }
                segments[segments.Count - 1] = new SvBarCurveSegment(last.StartMs, bar.EndMs, last.Sv);
            }

            projection = new SvBarCurveProjection(bar.StartMs, bar.EndMs, baseSpeed, maxSv,
                detached, segments);
            return true;
        }

        static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }

        static string R(double value)
        {
            return value.ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    /// <summary>
    /// T303：本轨曲线显示量程的纯只读映射。B 从全部有效 curves（含视区外）聚合；
    /// A 不读 UI/不持久化/不改数据。linear Min=0，log Min=最小正段 SV；
    /// MapNormalized 不 clamp 数据，越界由 B 显示裁剪。
    /// </summary>
    internal sealed class SvTrackScale
    {
        public readonly double MinSv;
        public readonly double MaxSv;
        public readonly bool LogScale;
        public readonly bool IsDegenerate;

        SvTrackScale(double minSv, double maxSv, bool logScale, bool isDegenerate)
        {
            MinSv = minSv;
            MaxSv = maxSv;
            LogScale = logScale;
            IsDegenerate = isDegenerate;
        }

        /// <summary>
        /// 从本轨全部有效 curves 聚合。null/invalid curve/segment 跳过；无任何有效正 SV 返回 false。
        /// linear: Min=0, Max=最大段SV；log: Min=最小正段SV, Max=最大段SV。
        /// </summary>
        public static bool TryBuild(IList<SvBarCurveProjection> curves, bool logScale,
            out SvTrackScale scale, out string error)
        {
            scale = null;
            error = "";
            if (curves == null || curves.Count == 0)
            {
                error = L.T("没有可用的曲线投影", "No SV curve is available.");
                return false;
            }

            double maxSv = 0.0;
            double minPositive = double.MaxValue;
            int count = 0;
            for (int i = 0; i < curves.Count; i++)
            {
                SvBarCurveProjection curve = curves[i];
                if (curve == null || curve.Segments == null) continue;
                for (int j = 0; j < curve.Segments.Count; j++)
                {
                    SvBarCurveSegment seg = curve.Segments[j];
                    if (seg == null) continue;
                    if (!IsFinite(seg.Sv) || seg.Sv <= 0) continue;
                    count++;
                    if (seg.Sv > maxSv) maxSv = seg.Sv;
                    if (seg.Sv < minPositive) minPositive = seg.Sv;
                }
            }
            if (count == 0 || !(maxSv > 0))
            {
                error = L.T("曲线投影没有有效 SV", "The curve contains no valid SV values.");
                return false;
            }

            if (logScale)
            {
                if (!(minPositive > 0) || !IsFinite(minPositive))
                {
                    error = L.T("对数量程没有正 SV", "The logarithmic range requires positive SV values.");
                    return false;
                }
                scale = new SvTrackScale(minPositive, maxSv, true, maxSv <= minPositive);
                return true;
            }

            // linear 下 Min 固定为 0；max<=0 已被上面拒绝。
            scale = new SvTrackScale(0.0, maxSv, false, maxSv <= 0);
            return true;
        }

        /// <summary>
        /// B 手动上限/下限时使用：按传入值构造只读 scale，不持久化。
        /// linear min>=0/max>0；log min>0/max>0；范围反向拒绝。
        /// </summary>
        public static bool TryCreate(double minSv, double maxSv, bool logScale,
            out SvTrackScale scale, out string error)
        {
            scale = null;
            error = "";
            if (!IsFinite(minSv) || !IsFinite(maxSv))
            {
                error = L.T("量程 Min/Max 必须有限", "The range minimum and maximum must be finite.");
                return false;
            }
            if (maxSv <= 0) { error = L.T("量程 Max 必须为正", "The range maximum must be positive."); return false; }
            if (minSv < 0) { error = L.T("量程 Min 不能为负", "The range minimum must be at least 0."); return false; }
            if (maxSv < minSv) { error = L.T("量程 Max 不能小于 Min", "The range maximum must be at least the minimum."); return false; }
            if (logScale && minSv <= 0) { error = L.T("对数量程 Min 必须为正", "The logarithmic range minimum must be positive."); return false; }
            scale = new SvTrackScale(minSv, maxSv, logScale, maxSv <= minSv);
            return true;
        }

        /// <summary>
        /// 归一化映射；不 clamp，返回值可 &lt;0 或 &gt;1，由 B 裁剪显示。
        /// 退化/非法/非有限值返回 0，保证确定性；log sv&lt;=0 返回 0。
        /// </summary>
        public double MapNormalized(double sv)
        {
            if (IsDegenerate) return 0.0;
            if (!IsFinite(sv)) return 0.0;
            if (!LogScale)
            {
                double denom = MaxSv - MinSv;
                return denom > 0 ? (sv - MinSv) / denom : 0.0;
            }
            if (sv <= 0 || MinSv <= 0 || MaxSv <= 0) return 0.0;
            double logDenom = Math.Log10(MaxSv) - Math.Log10(MinSv);
            return logDenom > 0
                ? (Math.Log10(sv) - Math.Log10(MinSv)) / logDenom
                : 0.0;
        }

        /// <summary>
        /// 纯函数映射（B 手动 min/max/factor 时可直接用）；越界值原样返回，不 clamp。
        /// 空/非法/反向/退化按确定性策略：退化 normalized=0 且 true；非法值 false。
        /// </summary>
        public static bool TryMapNormalized(double sv, double minSv, double maxSv,
            bool logScale, out double normalized, out string error)
        {
            normalized = 0.0;
            error = "";
            if (!IsFinite(minSv) || !IsFinite(maxSv))
            {
                error = L.T("量程 Min/Max 必须有限", "The range minimum and maximum must be finite.");
                return false;
            }
            if (maxSv <= 0 || minSv < 0 || maxSv < minSv)
            {
                error = L.T("量程范围非法", "The preview range is invalid.");
                return false;
            }
            if (logScale && minSv <= 0)
            {
                error = L.T("对数量程 Min 必须为正", "The logarithmic range minimum must be positive.");
                return false;
            }
            if (!IsFinite(sv))
            {
                error = L.T("SV 必须有限", "SV must be finite.");
                return false;
            }
            if (maxSv <= minSv)
            {
                normalized = 0.0;
                return true;
            }
            if (!logScale)
            {
                normalized = (sv - minSv) / (maxSv - minSv);
                return true;
            }
            if (sv <= 0)
            {
                error = L.T("对数映射的 SV 必须为正", "SV must be positive on a logarithmic scale.");
                return false;
            }
            double logDenom = Math.Log10(maxSv) - Math.Log10(minSv);
            if (!(logDenom > 0))
            {
                error = L.T("对数量程退化", "The logarithmic range has zero width.");
                return false;
            }
            normalized = (Math.Log10(sv) - Math.Log10(minSv)) / logDenom;
            return true;
        }

        static bool IsFinite(double value)
        {
            return !double.IsNaN(value) && !double.IsInfinity(value);
        }
    }
}
