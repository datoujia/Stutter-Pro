using System;
using System.Globalization;

namespace StutterPro
{
    // ======================================================================
    // 数值文本/贴边工具（UI 侧唯一实现）
    //
    // 以前 Str / NumText / Fmt / SnapUp4 / SnapDown4 / SnapUp6 … 散在好几个类里，
    // 这里收成一处；部分旧名字（如 Program.Str / Program.NumText）保留成薄封装，只做转发。
    // 注意：PatternGrid 里带 1e-7 修正的 SnapUp4 / SnapDown4 是“范围吸附”的另一套，不在这里。
    // 引擎侧的 QLen / NumLen / Num 仍在 SvEngine（引擎不依赖 UI）。
    // ======================================================================
    static class NumUtil
    {
        /// <summary>任意值 → 文本（用 InvariantCulture，避免区域设置影响小数点）。</summary>
        public static string Text(object o)
        {
            return Convert.ToString(o, CultureInfo.InvariantCulture);
        }

        /// <summary>0.####（4 位小数、去尾零）。</summary>
        public static string Text4(double v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>0.######（6 位小数、去尾零）。</summary>
        public static string Text6(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static bool TryParse(string s, out double v)
        {
            return double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
        }

        /// <summary>向上（朝 +∞）取整到 digits 位小数；用于“不能低于”的下限。</summary>
        public static double SnapUp(double v, int digits)
        {
            double f = Math.Pow(10, digits);
            return Math.Ceiling(v * f) / f;
        }

        /// <summary>向下（朝 −∞）取整到 digits 位小数；用于“不能超过”的上限。</summary>
        public static double SnapDown(double v, int digits)
        {
            double f = Math.Pow(10, digits);
            return Math.Floor(v * f) / f;
        }
    }
}