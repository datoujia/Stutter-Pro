using System;

namespace StutterPro
{
    // ======================================================================
    // 谱面预览的 21 级对数缩放梯级（阶段4 第二步 T15 需求 / T18 数据层实现）。
    //
    // 需求口径（用户原文要点）：
    //   · 显示区域（上下边界对应的时间差）范围 [200ms, 20000ms]，默认 2000ms；
    //   · 以 2000ms 为界，前后各 10 个梯度，一共 21 级；
    //   · 梯度取对数、不是线性 —— 每一级 = 上一级 × 10^(1/10)（≈1.258925）。
    //   于是 level 0 = 200ms、level 10 = 2000ms、level 20 = 20000ms（几何对称：sqrt(200×20000)=2000）。
    //
    // 本类是**纯数据/数学**，不依赖界面：
    //   · 数据层（.svproj 谱面级存储）用它把“缩放级别 ↔ 显示的毫秒跨度”互转；
    //   · 谱面预览控件（B，T15）直接复用同一套梯级，避免两边公式漂移。
    // ======================================================================
    static class BeatmapZoom
    {
        public const int MinLevel = 0;
        public const int MaxLevel = 20;
        /// <summary>默认级别 = 2000ms 档。</summary>
        public const int DefaultLevel = 10;

        public const double MinSpanMs = 200.0;
        public const double MaxSpanMs = 20000.0;
        public const double DefaultSpanMs = 2000.0;

        /// <summary>相邻级别的倍率 = 10^(1/10)（20 级正好跨 100 倍）。</summary>
        public const double StepFactor = 1.2589254117941673;

        /// <summary>级别 → 该级对应的“显示区域时间跨度”（毫秒）。级别越界会被夹到 0..20。</summary>
        public static double SpanOfLevel(int level)
        {
            if (level < MinLevel) level = MinLevel;
            if (level > MaxLevel) level = MaxLevel;
            if (level == DefaultLevel) return DefaultSpanMs;
            return DefaultSpanMs * Math.Pow(10.0, (level - DefaultLevel) / 10.0);
        }

        /// <summary>
        /// 时间跨度（毫秒）→ 最接近的级别（0..20）。非法值（≤0/NaN）返回默认级。
        /// 读项目文件时用它把手改的 `bmpzoom` 吸附回 21 级梯级。
        /// </summary>
        public static int LevelOfSpan(double spanMs)
        {
            if (double.IsNaN(spanMs) || double.IsInfinity(spanMs) || spanMs <= 0) return DefaultLevel;
            double raw = DefaultLevel + 10.0 * Math.Log10(spanMs / DefaultSpanMs);
            int level = (int)Math.Round(raw, MidpointRounding.AwayFromZero);
            if (level < MinLevel) level = MinLevel;
            if (level > MaxLevel) level = MaxLevel;
            return level;
        }

        /// <summary>把任意时间跨度夹到 [200ms, 20000ms]；非法值返回默认 2000ms。</summary>
        public static double ClampSpan(double spanMs)
        {
            if (double.IsNaN(spanMs) || double.IsInfinity(spanMs) || spanMs <= 0) return DefaultSpanMs;
            if (spanMs < MinSpanMs) return MinSpanMs;
            if (spanMs > MaxSpanMs) return MaxSpanMs;
            return spanMs;
        }

        /// <summary>把任意时间跨度吸附到最近一级的精确值（存盘/读盘统一用梯级值）。</summary>
        public static double SnapSpan(double spanMs)
        {
            return SpanOfLevel(LevelOfSpan(spanMs));
        }

        /// <summary>时间跨度是否正好落在某一级上（浮点容差 1e-6）。</summary>
        public static bool IsLadderSpan(double spanMs)
        {
            if (spanMs <= 0) return false;
            return Math.Abs(spanMs - SnapSpan(spanMs)) <= 1e-6;
        }

        /// <summary>级别 → 下一级 / 上一级（用于预览的放大/缩小按钮，自动夹在 0..20）。</summary>
        public static int LevelUp(int level) { return level >= MaxLevel ? MaxLevel : level + 1; }
        public static int LevelDown(int level) { return level <= MinLevel ? MinLevel : level - 1; }
    }
}
