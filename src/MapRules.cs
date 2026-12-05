using System;
using System.Collections.Generic;
using System.Globalization;

namespace StutterPro
{
    // ======================================================================
    // 映射规则（2026-10-22）
    //
    // 一条规则把“源数据”（长度占比, SV）变成若干行输出。规则可以带参数（存在映射行的
    // 第 4 段里，一行一份）。现在有：
    //   keep    保留原值
    //   drop    掉帧：固定拆两行（一高一低），保持总长度和总平均速度不变
    //   linear  一次函数：对长度占比 / SV 做 a·x+b（两边可分别勾选）
    //   exp     指数拆分：把源长度按底数反复拆成多段（可删末段）
    // 规则表由下面的 MapRules 注册（All 的顺序就是菜单顺序）。
    // 返回值里的 fallback = true 表示参数对这一行无解、按兜底方式输出（界面标红）。
    // ======================================================================
    class MapRule
    {
        public readonly string Id;
        readonly string _name;
        readonly string _englishName;

        public string Name { get { return L.T(_name, _englishName); } }

        public MapRule(string id, string name, string englishName = null)
        {
            Id = id;
            _name = name;
            _englishName = englishName ?? name;
        }

        /// <summary>选中这条规则后是否要弹参数对话框。</summary>
        public virtual bool NeedsParams { get { return false; } }

        /// <summary>默认规则：原样输出一行。</summary>
        public virtual List<double[]> Apply(double len, double sv, string prm, out bool fallback)
        {
            fallback = false;
            List<double[]> list = new List<double[]>();
            list.Add(new double[] { len, sv });
            return list;
        }
    }

    // ======================================================================
    // 掉帧：把一条源数据拆成两行（高速段 + 低速段）
    //
    // 约束：L1 + L2 = L，L1·S1 + L2·S2 = L·S。
    //   · 按两组 SV：给定 H(高速) / Lo(低速)，反解两段长度；
    //   · 按一组长度+SV：给定其中一段的长度和 SV，反解另一段；解出来后比较两段 SV
    //     定出高速/低速，再按 order 决定输出先后。
    // 参数编码（存进映射行）：order;mode;sub;a;b
    //   order = hi|lo（输出顺序：高速段在前 / 低速段在前）
    //   mode  = sv|len（两组 SV / 一组长度+SV）
    //   sub   = abs|rel（绝对长度 / 相对原长度的比值，仅 mode=len）
    //   a,b   = mode=sv 时是 H,Lo；mode=len 时是长度(或比值),S1
    // ======================================================================
    class DropFrameRule : MapRule
    {
        public const string Rid = "drop";

        public DropFrameRule() : base(Rid, "掉帧", "Frame Drop") { }

        public override bool NeedsParams { get { return true; } }

        public static string Encode(string order, string mode, string sub, double a, double b)
        {
            return order + ";" + mode + ";" + sub + ";" +
                   a.ToString("0.######", CultureInfo.InvariantCulture) + ";" +
                   b.ToString("0.######", CultureInfo.InvariantCulture);
        }

        public static bool Decode(string prm, out string order, out string mode, out string sub,
                                  out double a, out double b)
        {
            order = "hi"; mode = ""; sub = ""; a = 0; b = 0;
            if (string.IsNullOrEmpty(prm)) return false;
            string[] f = prm.Split(';');
            if (f.Length < 5) return false;
            order = f[0] == "lo" ? "lo" : "hi";
            mode = f[1] == "len" ? "len" : (f[1] == "sv" ? "sv" : "");
            sub = f[2] == "rel" ? "rel" : "abs";
            if (!double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a)) return false;
            if (!double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out b)) return false;
            return mode.Length > 0;
        }

        public override List<double[]> Apply(double len, double sv, string prm, out bool fallback)
        {
            fallback = false;
            string order, mode, sub;
            double a, b;
            if (!Decode(prm, out order, out mode, out sub, out a, out b))
            {
                fallback = true;
                return EqualSplit(len, sv);
            }
            if (mode == "sv")
            {
                double hi = a, lo = b;
                if (hi > 10 || hi < 0.01 || lo < 0.01 || lo > 10 || hi <= lo || sv <= lo || sv >= hi)
                {
                    fallback = true;                 // 无解：两条等长等值
                    return EqualSplit(len, sv);
                }
                double l1 = len * (sv - lo) / (hi - lo);
                if (l1 <= 0 || l1 >= len)
                {
                    fallback = true;
                    return EqualSplit(len, sv);
                }
                double l2 = len - l1;
                List<double[]> out2 = new List<double[]>();
                double[] segHi = new double[] { l1, hi };
                double[] segLo = new double[] { l2, lo };
                if (order == "lo") { out2.Add(segLo); out2.Add(segHi); }
                else { out2.Add(segHi); out2.Add(segLo); }
                return out2;
            }

            // mode = len：给定“一段”的长度 + SV，另一段 SV 反解；
            // 解出来后比较两段 SV，哪段高哪段低，再按 order 决定谁先输出。
            double len1 = sub == "rel" ? a * len : a;
            double sv1 = b;
            if (len1 <= 0 || len1 >= len || sv1 < 0.01 || sv1 > 10)
            {
                fallback = true;
                return EqualSplit(len, sv);
            }
            double sv2 = (len * sv - len1 * sv1) / (len - len1);
            if (sv2 < 0.01 || sv2 > 10)
            {
                // 兜底：取长度临界值，让另一段 SV 回落到 [0.01,10]
                double crit = 0;
                bool ok = false;
                if (sv2 < 0.01 && sv1 > 0.01)
                {
                    crit = len * (sv - 0.01) / (sv1 - 0.01);
                    ok = true;
                }
                else if (sv2 > 10 && sv1 < 10)
                {
                    crit = len * (10 - sv) / (10 - sv1);
                    ok = true;
                }
                if (!ok || crit <= 0 || crit >= len)
                {
                    fallback = true;
                    return EqualSplit(len, sv);
                }
                len1 = crit;
                sv2 = (len * sv - len1 * sv1) / (len - len1);
                if (sv2 < 0.01) sv2 = 0.01;
                if (sv2 > 10) sv2 = 10;
                fallback = true;
            }

            // 两段 SV 比较：高的叫高速段，低的叫低速段；order 决定输出先后
            double[] partA = new double[] { len1, sv1 };
            double[] partB = new double[] { len - len1, sv2 };
            double[] partHi = sv1 >= sv2 ? partA : partB;
            double[] partLo = sv1 >= sv2 ? partB : partA;
            List<double[]> list = new List<double[]>();
            if (order == "lo") { list.Add(partLo); list.Add(partHi); }
            else { list.Add(partHi); list.Add(partLo); }
            return list;
        }

        static List<double[]> EqualSplit(double len, double sv)
        {
            List<double[]> list = new List<double[]>();
            list.Add(new double[] { len / 2, sv });
            list.Add(new double[] { len / 2, sv });
            return list;
        }

        // ------------------------------------------------------------------
        // 取值范围（对话框的拖动条用；多行时取交集）
        // ------------------------------------------------------------------
        /// <summary>高速段 SV 范围 (maxS, 10]；返回 false 表示空。</summary>
        public static bool HighRange(List<double[]> src, out double lo, out double hi, out bool loOpen)
        {
            lo = 0.01; hi = 10; loOpen = true;
            double maxS = double.MinValue;
            foreach (double[] s in src) if (s[1] > maxS) maxS = s[1];
            if (maxS == double.MinValue) return true;
            lo = maxS;
            return maxS < 10;
        }

        /// <summary>低速段 SV 范围 [0.01, minS)；返回 false 表示空。</summary>
        public static bool LowRange(List<double[]> src, out double lo, out double hi, out bool hiOpen)
        {
            lo = 0.01; hi = 10; hiOpen = true;
            double minS = double.MaxValue;
            foreach (double[] s in src) if (s[1] < minS) minS = s[1];
            if (minS == double.MaxValue) return true;
            hi = minS;
            return minS > 0.01;
        }

        /// <summary>
        /// 给定第一段 SV，第一段长度的可行范围（abs 时是长度，rel 时是比值）。
        /// 上界在 abs 模式下通常是闭的（正好落在临界值上另一段 SV = 0.01/10 仍合法），
        /// 只有“长度不能占满整段”这一条是开的；rel 模式上界来自 SV 临界值时也是闭的，
        /// 被 0.99 的“不能占满”截断时才标成开（拖动条内收）。用 hiOpen 标出来。
        /// 返回 false 表示交集为空。
        /// </summary>
        public static bool LengthRange(List<double[]> src, double sv1, bool relative,
                                       out double lo, out double hi, out bool hiOpen)
        {
            lo = 0.01; hi = 0.99; hiOpen = true;
            bool any = false;
            double best = double.MaxValue;      // 绝对长度上界
            double minL = double.MaxValue;      // 最小源长度（L1 < L 的上界）

            foreach (double[] s in src)
            {
                double L = s[0], S = s[1];
                double u = L;                   // 不能占满整段
                if (sv1 > 0.01 + 1e-12) u = Math.Min(u, L * (S - 0.01) / (sv1 - 0.01));
                if (sv1 < 10 - 1e-12) u = Math.Min(u, L * (10 - S) / (10 - sv1));
                if (u <= 0) return false;
                if (L < minL) minL = L;
                if (u < best) best = u;
                any = true;
            }
            if (!any) return true;

            if (relative)
            {
                double r = best / minL;         // 保守：按最紧的一行算
                foreach (double[] s in src)
                {
                    double u = s[0];
                    if (sv1 > 0.01 + 1e-12) u = Math.Min(u, s[0] * (s[1] - 0.01) / (sv1 - 0.01));
                    if (sv1 < 10 - 1e-12) u = Math.Min(u, s[0] * (10 - s[1]) / (10 - sv1));
                    if (u / s[0] < r) r = u / s[0];
                }
                hi = Math.Min(0.99, r);
                // r < 0.99 时上界来自 SV 临界值（正好贴边仍合法）→ 闭；被 0.99 的“不能占满”截断时才是开。
                hiOpen = r >= 0.99 - 1e-9;
            }
            else
            {
                hi = best;
                hiOpen = false;
                if (hi >= minL - 1e-9)          // 顶到“占满整段”的开口：拖动条内收 0.01
                {
                    hi = minL - 0.01;
                    hiOpen = true;
                }
            }
            return hi > lo;
        }

        /// <summary>给定第一段长度（abs 或 rel），第一段 SV 的可行范围 [lo,hi]；空返回 false。</summary>
        public static bool SvRange(List<double[]> src, double len1, bool relative,
                                   out double lo, out double hi)
        {
            lo = 0.01; hi = 10;
            bool any = false;
            foreach (double[] s in src)
            {
                double L = s[0], S = s[1];
                double l1 = relative ? len1 * L : len1;
                if (l1 <= 1e-9 || l1 >= L - 1e-9) return false;
                double a = 10 - L * (10 - S) / l1;
                double b = 0.01 + L * (S - 0.01) / l1;
                if (a > lo) lo = a;
                if (b < hi) hi = b;
                any = true;
            }
            if (!any) return true;
            lo = Math.Max(0.01, lo);
            hi = Math.Min(10, hi);
            return lo <= hi + 1e-12;
        }
    }

    // ======================================================================
    // 一次函数：输出 = a·x + b
    //
    // 左边勾选 = 对长度占比做变换（x = 源长度占比），右边勾选 = 对 SV 做变换
    // （x = 源 SV）；两边互相独立，可以只勾一边或都勾。
    // 结果范围：长度 [0,1]、SV [0.01,10]；a/b 的可行范围由源数据反推（对话框里实时算）。
    // 参数编码：mask;a1;b1;a2;b2（mask 里 L/S 表示哪边勾选）。
    // ======================================================================
    class LinearRule : MapRule
    {
        public const string Rid = "linear";

        public const double LenLo = 0, LenHi = 1;
        public const double SvLo = 0.01, SvHi = 10;

        public LinearRule() : base(Rid, "一次函数", "Linear Function") { }

        public override bool NeedsParams { get { return true; } }

        static string Fmt(double v, int d)
        {
            return v.ToString("0." + new string('#', d), CultureInfo.InvariantCulture);
        }

        public static string Encode(bool useLen, double a1, double b1, bool useSv, double a2, double b2)
        {
            string mask = (useLen ? "L" : "") + (useSv ? "S" : "");
            return mask + ";" + Fmt(a1, 6) + ";" + Fmt(b1, 6) + ";" + Fmt(a2, 4) + ";" + Fmt(b2, 4);
        }

        public static bool Decode(string prm, out bool useLen, out double a1, out double b1,
                                  out bool useSv, out double a2, out double b2)
        {
            useLen = false; useSv = false;
            a1 = 1; b1 = 0; a2 = 1; b2 = 0;
            if (string.IsNullOrEmpty(prm)) return false;
            string[] f = prm.Split(';');
            if (f.Length < 5) return false;
            useLen = f[0].IndexOf('L') >= 0;
            useSv = f[0].IndexOf('S') >= 0;
            if (!double.TryParse(f[1], NumberStyles.Float, CultureInfo.InvariantCulture, out a1)) return false;
            if (!double.TryParse(f[2], NumberStyles.Float, CultureInfo.InvariantCulture, out b1)) return false;
            if (!double.TryParse(f[3], NumberStyles.Float, CultureInfo.InvariantCulture, out a2)) return false;
            if (!double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out b2)) return false;
            return true;
        }

        public override List<double[]> Apply(double len, double sv, string prm, out bool fallback)
        {
            fallback = false;
            List<double[]> list = new List<double[]>();
            bool useLen, useSv;
            double a1, b1, a2, b2;
            if (!Decode(prm, out useLen, out a1, out b1, out useSv, out a2, out b2))
            {
                fallback = true;
                list.Add(new double[] { len, sv });
                return list;
            }

            double outLen = len, outSv = sv;
            if (useLen)
            {
                outLen = a1 * len + b1;
                if (outLen < LenLo) { outLen = LenLo; fallback = true; }
                else if (outLen > LenHi) { outLen = LenHi; fallback = true; }
            }
            if (useSv)
            {
                outSv = a2 * sv + b2;
                if (outSv < SvLo) { outSv = SvLo; fallback = true; }
                else if (outSv > SvHi) { outSv = SvHi; fallback = true; }
            }
            list.Add(new double[] { outLen, outSv });
            return list;
        }

        // ------------------------------------------------------------------
        // 取值范围：给定 b 反推 a，或给定 a 反推 b；结果按小数位向内取整
        // ------------------------------------------------------------------
        static double RoundUp(double v, int d)
        {
            double m = Math.Pow(10, d);
            return Math.Ceiling(v * m - 1e-7) / m;
        }

        static double RoundDown(double v, int d)
        {
            double m = Math.Pow(10, d);
            return Math.Floor(v * m + 1e-7) / m;
        }

        /// <summary>给定 b，a 的可行范围（对每个正 x 都要 lo ≤ a·x+b ≤ hi）；空返回 false。</summary>
        public static bool ARange(IList<double> xs, double b, double lo, double hi, int decimals,
                                  out double aLo, out double aHi)
        {
            bool any = false;
            aLo = -99; aHi = 99;
            foreach (double x in xs)
            {
                if (x <= 1e-9) continue;
                double l = (lo - b) / x;
                double h = (hi - b) / x;
                if (l > h) { double t = l; l = h; h = t; }
                if (!any) { aLo = l; aHi = h; any = true; }
                else
                {
                    if (l > aLo) aLo = l;
                    if (h < aHi) aHi = h;
                }
            }
            aLo = RoundUp(aLo, decimals);
            aHi = RoundDown(aHi, decimals);
            return aLo <= aHi + 1e-12;
        }

        /// <summary>给定 a，b 的可行范围（对每个 x 都要 lo ≤ a·x+b ≤ hi）；空返回 false。</summary>
        public static bool BRange(IList<double> xs, double a, double lo, double hi, int decimals,
                                  out double bLo, out double bHi)
        {
            bool any = false;
            bLo = lo; bHi = hi;
            foreach (double x in xs)
            {
                double l = lo - a * x;
                double h = hi - a * x;
                if (l > h) { double t = l; l = h; h = t; }
                if (!any) { bLo = l; bHi = h; any = true; }
                else
                {
                    if (l > bLo) bLo = l;
                    if (h < bHi) bHi = h;
                }
            }
            bLo = RoundUp(bLo, decimals);
            bHi = RoundDown(bHi, decimals);
            return bLo <= bHi + 1e-12;
        }
    }

    // ======================================================================
    // 指数拆分：把源长度按比例 r 反复拆分（拆分次数 1..16）
    //
    // 向前拆分：每轮把“代表底数的那一份”放在前面继续拆：
    //   n=1 → [r, 1-r]；n=2 → [r², r(1-r), 1-r]；n=3 → [r³, r²(1-r), r(1-r), 1-r]
    // 向后拆分：对称，把底数份放后面：[1-r, r(1-r), …, r^n]
    // 勾选“删去末段”：向前删最前一段、向后删最后一段，再把剩下的按
    //   源长度 / (源长度 - 被删长度) 放大，保证总长度不变。
    // SV 原样保留。参数编码：dir;count;ratio;drop（dir=f|b，drop=0|1）
    // ======================================================================
    class ExpRule : MapRule
    {
        public const string Rid = "exp";

        public const int MinCount = 1;
        public const int MaxCount = 16;
        public const double MinSeg = 1e-5;      // 结果低于它要标红
        public const double ClampSeg = 1e-6;    // 结果低于它直接抬到 1e-6

        public ExpRule() : base(Rid, "指数拆分", "Exponential Split") { }

        public override bool NeedsParams { get { return true; } }

        public static string Encode(bool forward, int count, double ratio, bool dropLast)
        {
            if (count < MinCount) count = MinCount;
            if (count > MaxCount) count = MaxCount;
            return (forward ? "f" : "b") + ";" + count.ToString(CultureInfo.InvariantCulture) + ";" +
                   ratio.ToString("0.####", CultureInfo.InvariantCulture) + ";" + (dropLast ? "1" : "0");
        }

        public static bool Decode(string prm, out bool forward, out int count, out double ratio, out bool dropLast)
        {
            forward = true;
            count = 1;
            ratio = 0.5;
            dropLast = false;
            if (string.IsNullOrEmpty(prm)) return false;
            string[] p = prm.Split(';');
            if (p.Length < 4) return false;
            forward = p[0] != "b";
            if (!int.TryParse(p[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out count)) return false;
            if (!double.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out ratio)) return false;
            dropLast = p[3] == "1";
            return count >= MinCount && count <= MaxCount && ratio > 0 && ratio < 1;
        }

        /// <summary>按比例拆出来的各段“占源长度的比例”（从前往后）。</summary>
        public static List<double> Fractions(bool forward, int count, double ratio)
        {
            int n = Math.Max(MinCount, Math.Min(MaxCount, count));
            double r = ratio;
            List<double> f = new List<double>();
            if (forward)
            {
                f.Add(Math.Pow(r, n));
                for (int k = n - 1; k >= 1; k--) f.Add(Math.Pow(r, k) * (1 - r));
                f.Add(1 - r);
            }
            else
            {
                f.Add(1 - r);
                for (int k = 1; k <= n - 1; k++) f.Add(Math.Pow(r, k) * (1 - r));
                f.Add(Math.Pow(r, n));
            }
            return f;
        }

        /// <summary>
        /// 拆分底数的可行范围（0.0001..0.9999，四位小数网格）：
        /// 对每份源长度，所有输出段都要 ≥ 1e-5（取最小的源长度做交集）。
        /// </summary>
        public static bool RatioRange(IList<double> lens, bool forward, int count, bool dropLast,
                                      out double lo, out double hi)
        {
            lo = 0.0001;
            hi = 0.9999;
            double minL = double.MaxValue;
            if (lens != null)
                foreach (double L in lens)
                    if (L > 0 && L < minL) minL = L;
            if (minL == double.MaxValue) return true;

            int loI = -1, hiI = -1;
            for (int i = 1; i <= 9999; i++)
            {
                double r = i / 10000.0;
                List<double> fr = Fractions(forward, count, r);
                if (dropLast && fr.Count > 1)
                {
                    if (forward) fr.RemoveAt(0);
                    else fr.RemoveAt(fr.Count - 1);
                }
                double minSeg = double.MaxValue;
                foreach (double f in fr)
                {
                    double seg = f * minL;
                    if (seg < minSeg) minSeg = seg;
                }
                if (minSeg >= MinSeg - 1e-15)
                {
                    if (loI < 0) loI = i;
                    hiI = i;
                }
            }
            if (loI < 0) return false;
            lo = loI / 10000.0;
            hi = hiI / 10000.0;
            return lo <= hi;
        }

        public override List<double[]> Apply(double len, double sv, string prm, out bool fallback)
        {
            fallback = false;
            List<double[]> outs = new List<double[]>();
            bool forward, dropLast;
            int count;
            double ratio;
            if (!Decode(prm, out forward, out count, out ratio, out dropLast) || len <= 0)
            {
                fallback = true;
                outs.Add(new double[] { len, sv });
                return outs;
            }

            List<double> fr = Fractions(forward, count, ratio);
            if (dropLast && fr.Count > 1)
            {
                if (forward) fr.RemoveAt(0);
                else fr.RemoveAt(fr.Count - 1);
            }

            // 先按比例缩放到源长度（删了末段时靠总比例归一化，等价于乘 L/(L-a)）
            double sum = 0;
            foreach (double f in fr) sum += f;
            if (sum <= 0)
            {
                fallback = true;
                outs.Add(new double[] { len, sv });
                return outs;
            }
            List<double> lens = new List<double>();
            foreach (double f in fr) lens.Add(f * len / sum);

            // 兜底：小于 1e-6 的抬到 1e-6，总长度误差补到最大的那一段
            double acc = 0;
            int big = 0;
            for (int i = 0; i < lens.Count; i++)
            {
                if (lens[i] < ClampSeg) lens[i] = ClampSeg;
                acc += lens[i];
                if (lens[i] > lens[big]) big = i;
            }
            double diff = len - acc;
            if (Math.Abs(diff) > 1e-12 && lens.Count > 0)
                lens[big] = Math.Max(ClampSeg, lens[big] + diff);

            foreach (double l in lens) outs.Add(new double[] { l, sv });
            return outs;
        }
    }

    static class MapRules
    {
        static readonly List<MapRule> _all = new List<MapRule>();

        static MapRules()
        {
            _all.Add(new MapRule("keep", "保留原值", "Keep Original"));
            _all.Add(new DropFrameRule());
            _all.Add(new LinearRule());
            _all.Add(new ExpRule());
        }

        public static List<MapRule> All { get { return _all; } }

        public static MapRule ById(string id)
        {
            foreach (MapRule r in _all) if (r.Id == id) return r;
            return _all[0];   // 兜底：未知 id 当 keep（界面显示/应用都不会炸）
        }

        /// <summary>是否存在这个规则 id（用于校验剪贴板/文件里的未知规则，不要拿 ById 的兜底当判空）。</summary>
        public static bool Exists(string id)
        {
            foreach (MapRule r in _all) if (r.Id == id) return true;
            return false;
        }

        public static string NameOf(string id) { return ById(id).Name; }

        /// <summary>测试/扩展用：注册一条规则（同 id 不重复加）。</summary>
        public static void Register(MapRule rule)
        {
            if (rule == null || rule.Id.Length == 0) return;
            foreach (MapRule r in _all) if (r.Id == rule.Id) return;
            _all.Add(rule);
        }

        /// <summary>测试用：移除自己注册的规则（内置规则不移除）。</summary>
        public static bool Unregister(string id)
        {
            if (id == "keep" || id == "drop" || id == "linear" || id == "exp") return false;
            for (int i = 0; i < _all.Count; i++)
                if (_all[i].Id == id) { _all.RemoveAt(i); return true; }
            return false;
        }
    }
}
