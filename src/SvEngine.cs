using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace StutterPro
{
    // ======================================================================
    // 纯引擎：note 解析 + 图案（长度占比/SV）→ SV 点序列 → TimingPoints 文本。
    // 与 UI 完全解耦，所有核心算法在这里，便于独立测试（EngineTest）。
    // 对应原 Excel「stutter pro 1.6.1.xlsx」里的 stutter 表：A3 基准速度 / A6 effects(kiai) /
    // A9 结尾丢弃点数（UI 现叫“删除尾段SV段数”）/ A26 meter / A29 偏移。
    //
    // 主要内容：
    //   · Generate()      单自动段 / 双补齐（自动段 + 第二补齐格，解 A+B=R、A·V+B·S=E）/
    //                     溢出丢弃（从后往前丢手动行，跳过第二补齐行）/ 铺满(Σ=1)时零长度 + ZeroFill
    //   · 量化与格式化    QLen（6 位小数）、NumLen（去尾零）、Num（时间点用）
    //   · SmoothFirstOrder  / SmoothSecondOrder  两级平滑（详见各自注释块）
    // ======================================================================

    public enum RowKind { Manual, Auto, Second }   // Second = 第二补齐格（双补齐模式下长度是解出来的；SV 是用户给的）

    public class PatternRow
    {
        public double Length;
        public double Sv;
        public int Order;      // 时间顺序（1 起），0 = 未填；UI 按表格从上到下依次编号传入
        public RowKind Kind;

        public PatternRow() { Kind = RowKind.Manual; }
        public PatternRow(double length, double sv) { Length = length; Sv = sv; Kind = RowKind.Manual; }
        public PatternRow(double length, double sv, int order) { Length = length; Sv = sv; Order = order; Kind = RowKind.Manual; }
    }

    public class Config
    {
        public double BaseSpeed = 1.0;   // A3  基准/回归速度
        public int Effects = 0;          // A6  kiai 等 effects 位
        public int Meter = 4;            // A26
        public double Offset = 0.0;      // A29
        public int Hide = 0;             // A9  从尾部丢弃的点数（UI 显示为“删除尾段SV段数”）；最少保留 1 个点，Hide ≥ 1 时最后的“回归基准速度”点也会被丢
        public int AutoSlot = 0;         // 自动段插在第几段（1 起）；0 或越界 = 按空缺推断
        public bool KeepAverage = true;  // 勾选：平均速度 = 基准（普通单补齐时自动段 SV = (基准 − Σ长度×SV) / 自动段长度，解出界改用基准速度；双补齐时用它列第二条方程解长度）；否则只补长度
        public double AutoSv = 0;        // !KeepAverage 时使用的 SV（>0 才有效）；第二补齐模式下 = 自动段的给定 SV
        public int SecondOrder = 0;      // 第二补齐行的 Order（0 = 没有）；它的长度是未知量
        /// <summary>不要把“差的长度”自动补齐（映射表主表已经自己补过/截断过）。</summary>
        public bool NoAutoFill;
        internal bool PreserveLengthPrecision;
    }

    public class SvPoint
    {
        public double Time;
        public double Sv;
        public bool IsAuto;
        public bool IsReturn;
        public int Interval;
    }

    public class NoteInfo
    {
        public int Time;
        public int Column;
    }

    public class Result
    {
        public List<SvPoint> Points = new List<SvPoint>();
        public List<PatternRow> Rows = new List<PatternRow>();
        public List<string> Warnings = new List<string>();
        internal string NoteWarning;
        internal bool SecondFillInvalidLength;
        public List<NoteInfo> Notes = new List<NoteInfo>();
        public List<int> Times = new List<int>();

        public int NoteCount;
        public int DistinctCount;
        public int IntervalCount;
        /// <summary>参与计算的长度合计：普通分支 = 去掉溢出后的所有行（含第二补齐行）；双补齐分支 = 不含第二补齐格的手动行合计。</summary>
        public double SumLength;
        /// <summary>参与计算行的 Σ(长度×SV)（普通分支不含后加的自动段，双补齐分支含第二补齐格）。</summary>
        public double SumLengthSv;
        /// <summary>Σ(长度×SV)（含自动段）。总长度 = 1 时它就是平均速度；NoAutoFill 且没铺满时只是加权和。</summary>
        public double Average;
        public bool HasAuto;
        public double AutoLength;
        public double AutoSv;
        public int AutoSlot;     // 自动段在 rows 里的位置（1 起，按数组下标；含自动/第二补齐行）

        /// <summary>因为 Σ长度 &gt; 1 被丢弃、不参与计算的行（按 Order；从最后一个手动行开始丢，第二补齐行不丢）。</summary>
        public List<int> DroppedOrders = new List<int>();
        /// <summary>所有行（含被丢弃的行）的长度总和，只用于界面“Σ长度(手动)”显示；普通分支含第二补齐行，双补齐分支不含第二补齐格。</summary>
        public double SumLengthAll;
        /// <summary>自动补齐的 SV 解算出界（不在 0.01~10），已改用基准速度。</summary>
        public bool AutoSvClamped;
        /// <summary>有“第二补齐格”：自动行长度 + 第二补齐行长度 都是解出来的。</summary>
        public bool HasSecond;
        public double SecondLength;
        public int SecondOrder;
        /// <summary>表格正好铺满（Σ长度 = 1）：自动段/第二补齐段的长度都是 0，界面要把它们标红。</summary>
        public bool ZeroFill;

        public int ChordCount { get { return NoteCount - DistinctCount; } }
        public bool Ok { get { return Points.Count > 0; } }
    }

    public static class SvEngine
    {
        // ------------------------------------------------------------------
        // note 解析
        // ------------------------------------------------------------------
        public static List<NoteInfo> ParseNotes(string text)
        {
            List<NoteInfo> list = new List<NoteInfo>();
            if (text == null || text.Trim().Length == 0) return list;

            string s = text;

            // 1) 编辑器复制格式：00:47:540 (47540|2,47540|1,...) -
            int p1 = s.IndexOf('(');
            int p2 = s.LastIndexOf(')');
            if (p1 >= 0 && p2 > p1) s = s.Substring(p1 + 1, p2 - p1 - 1);
            else if (p1 >= 0) s = s.Substring(p1 + 1);

            // 2) 直接粘贴 HitObjects 行：x,y,time,type,...
            if (s.IndexOf('|') < 0 && LookLikeHitObjects(s))
                return ParseHitObjectLines(s);

            string[] tokens = s.Split(new char[] { ',', '\n', '\r', ';', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string raw in tokens)
            {
                string tok = raw.Trim();
                if (tok.Length == 0) continue;
                string[] parts = tok.Split('|');
                int t;
                if (!int.TryParse(parts[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) continue;
                NoteInfo n = new NoteInfo();
                n.Time = t;
                n.Column = 0;
                if (parts.Length > 1) int.TryParse(parts[1].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out n.Column);
                list.Add(n);
            }
            return list;
        }

        static bool LookLikeHitObjects(string s)
        {
            string[] lines = s.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            int hits = 0;
            foreach (string line in lines)
            {
                string[] f = line.Trim().Split(',');
                if (f.Length >= 5)
                {
                    int tmp;
                    if (int.TryParse(f[2].Trim(), out tmp)) hits++;
                }
            }
            return hits > 0 && hits * 2 >= lines.Length;
        }

        static List<NoteInfo> ParseHitObjectLines(string s)
        {
            List<NoteInfo> list = new List<NoteInfo>();
            string[] lines = s.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
            foreach (string line in lines)
            {
                string[] f = line.Trim().Split(',');
                if (f.Length < 5) continue;
                int t, x;
                if (!int.TryParse(f[2].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out t)) continue;
                if (!int.TryParse(f[0].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out x)) continue;
                NoteInfo n = new NoteInfo();
                n.Time = t;
                n.Column = x;   // 仅显示用；.osu 导入时会换算成列号
                list.Add(n);
            }
            return list;
        }

        // ------------------------------------------------------------------
        // 主算法（对应 stutter 表）
        // ------------------------------------------------------------------
        /// <summary>
        /// 图案 + note 文本 + 参数 → 计算点。参与计算的长度合计尽量 ≤ 1（超出从最后一个手动行往前丢；
        /// 只剩一行时保留并警告）；正常情况下补完后总长度 = 1（NoAutoFill、或只剩一行且已超 1 时例外）；
        /// Rows 里含自动行/第二补齐行。
        /// 勾选维持平均速度时，普通单补齐的自动段 SV = (基准速度 − Σ(长度×SV)) / 自动段长度，
        /// 解出 [0.01,10] 之外则改用基准速度并置 AutoSvClamped；双补齐时改为解两段长度。
        /// </summary>
        public static Result Generate(IList<PatternRow> pattern, string notesText, Config cfg)
        {
            Result res = new Result();
            res.Notes = ParseNotes(notesText);
            res.NoteCount = res.Notes.Count;

            res.Times = res.Notes.Select(q => q.Time).Distinct().OrderBy(q => q).ToList();
            res.DistinctCount = res.Times.Count;
            res.IntervalCount = Math.Max(0, res.DistinctCount - 1);

            // note 不行只影响“生成点”，图案/自动补齐段照常算——界面要显示自动行和单周期图
            bool noteOk = res.DistinctCount >= 2;
            if (res.NoteCount == 0)
                res.NoteWarning = L.T("没有识别到 note。请粘贴 osu! 编辑器里复制的 note 串（形如 02:22:948 (142948|3,143055|0,...) - ）。",
                    "No notes found. Paste notes copied from the osu! editor (e.g. 02:22:948 (142948|3,143055|0,...) - ).");
            else if (!noteOk)
                res.NoteWarning = L.T("只有 1 个不同的 note 时间，至少需要 2 个才能切出变速区间。",
                    "Only one distinct note time was found. At least two are needed to create SV intervals.");
            if (!noteOk) res.Warnings.Add(res.NoteWarning);

            // ---- 图案 ------------------------------------------------------
            List<PatternRow> rows = new List<PatternRow>();
            // 关闭维持平均速度后，第二补齐位置不影响着色、长度和溢出顺序。
            int secondOrder = cfg.KeepAverage ? cfg.SecondOrder : 0;
            if (pattern != null)
            {
                foreach (PatternRow r in pattern)
                {
                    if (r == null) continue;
                    if (double.IsNaN(r.Length) || double.IsNaN(r.Sv)) continue;
                    // 作为普通格时允许把长度调到 0。重新启用双补齐时，该长度就是待求量。
                    bool solveZeroLength = r.Length == 0 && secondOrder > 0 && r.Order == secondOrder && cfg.AutoSv > 0;
                    if ((r.Length <= 0 && !solveZeroLength) || r.Sv <= 0) continue;
                    PatternRow copy = new PatternRow(LengthForConfig(r.Length, cfg), r.Sv, r.Order);
                    copy.Kind = r.Kind;          // 映射主表延长出来的“自动段”要保持橙色
                    rows.Add(copy);
                }
            }
            if (rows.Count == 0)
            {
                res.Warnings.Add(L.T("图案为空：至少需要一段“长度占比 + SV 值”。", "The pattern is empty. Add a segment with a length fraction and an SV value."));
                return res;
            }

            // 未填顺序的行按书写顺序取最小空缺号。重复号按首次出现的顺序报告。
            var usedOrders = new HashSet<int>();
            var repeatedOrders = new HashSet<int>();
            foreach (PatternRow r in rows)
                if (r.Order > 0 && !usedOrders.Add(r.Order)) repeatedOrders.Add(r.Order);

            int fill = 1;
            List<int> dups = new List<int>();
            foreach (PatternRow r in rows)
            {
                if (r.Order > 0)
                {
                    if (repeatedOrders.Remove(r.Order)) dups.Add(r.Order);
                }
                else
                {
                    while (!usedOrders.Add(fill)) fill++;
                    r.Order = fill++;
                }
            }

            if (dups.Count > 0)
                res.Warnings.Add(string.Format(L.T("时间顺序重复：{0}（重复的按书写先后排）",
                    "Duplicate row order values: {0}. Rows with the same value follow their original order."),
                    string.Join(L.T("、", ", "), dups.ConvertAll(q => q.ToString()).ToArray())));

            // 按时间顺序排（稳定排序）
            rows = rows.OrderBy(r => r.Order).ToList();

            if (secondOrder > 0)
                foreach (PatternRow r in rows)
                    if (r.Order == secondOrder) { r.Kind = RowKind.Second; break; }

            double sumD = 0, sumDE = 0;
            foreach (PatternRow r in rows) { sumD += r.Length; sumDE += r.Length * r.Sv; }

            // 界面上的“Σ长度(手动)”包含被丢弃的行（只统计、不参与计算）
            res.SumLengthAll = sumD;

            const double TOL = 1e-7;

            // ---- 第二补齐：两段长度都未知 ----------------------------------
            // 已知量：其它手动行的长度/SV、第二补齐行的 SV(S)、自动行的 SV(V)；
            // 未知量：自动行长度 A、第二补齐行长度 B。解这个二元一次方程组：
            //   A + B = 1 - Σ已知长度            = R
            //   A·V + B·S = 基准 - Σ已知(长度×SV) = E
            bool twoFill = false;
            PatternRow secRow = null;
            double twoKnownD = 0, twoKnownE = 0;   // 不含第二补齐格的手动行合计
            double secLen2 = 0, autoLen2 = 0, autoSv2 = 0;
            // 只有“维持平均速度”时才有第二条方程（平均 = 基准），才谈得上解两个长度；
            // 不勾时自动段的 SV 是给定值、第二补齐格的长度也由用户自己填，只补剩下那一段长度。
            if (secondOrder > 0 && cfg.AutoSv > 0)
            {
                int secAt = -1;
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Order == secondOrder) { secAt = i; break; }
                if (secAt >= 0)
                {
                    PatternRow sec = rows[secAt];
                    double knownD = sumD - sec.Length;
                    double knownE = sumDE - sec.Length * sec.Sv;
                    twoKnownD = knownD;
                    twoKnownE = knownE;
                    double R = 1 - knownD;
                    double E = cfg.BaseSpeed - knownE;
                    double S = sec.Sv;
                    double V = cfg.AutoSv;

                    if (R > TOL)
                    {
                        double A, B;
                        bool badLen = false;
                        string why = "";
                        if (Math.Abs(V - S) < 1e-9)
                        {
                            // 两段 SV 一样：方程退化，按平分处理
                            A = R / 2;
                            why = L.T("两段 SV 相同", "both segments have the same SV");
                        }
                        else
                        {
                            A = (E - S * R) / (V - S);
                            if (A <= 1e-9 || R - A <= 1e-9)
                            {
                                badLen = true;
                                why = string.Format(L.T("长度算成 {0} / {1}", "calculated lengths: {0} / {1}"), Num(A), Num(R - A));
                                A = R / 2;
                            }
                        }

                        // 六位小数，而且不是各算各的：A 取整到 6 位，B 直接补足剩下的一段，
                        // 这样 Σ长度（含手动行）严格 = 1，不会因为各自四舍五入差 1e-6。
                        A = LengthForConfig(A, cfg);
                        B = LengthForConfig(1 - knownD - A, cfg);
                        if (A <= 0 || B <= 0)
                        {
                            badLen = true;
                            why = string.Format(L.T("长度算成 {0} / {1}", "calculated lengths: {0} / {1}"), Num(A), Num(B));
                            A = LengthForConfig(R / 2, cfg);
                            B = LengthForConfig(1 - knownD - A, cfg);
                        }
                        res.SecondFillInvalidLength = badLen;
                        if (badLen)
                            res.Warnings.Add(string.Format(L.T("第二补齐无解（{0}），已按平分处理。",
                                "Could not solve the second fill ({0}). The remaining length was split evenly."), why));
                        else if (why.Length > 0)
                            res.Warnings.Add(string.Format(L.T("第二补齐：{0}，长度按平分处理。",
                                "Second fill: {0}. The remaining length was split evenly."), why));

                        rows.RemoveAt(secAt);
                        PatternRow ns = new PatternRow(B, S, sec.Order);
                        ns.Kind = RowKind.Second;
                        rows.Insert(secAt, ns);
                        secRow = rows[secAt];
                        secLen2 = B;
                        autoLen2 = A;
                        autoSv2 = V;
                        twoFill = true;
                    }
                    else if (R > -TOL)
                    {
                        // 正好铺满（Σ手动 = 1）：两段都是 0 长度，界面标红提示
                        rows.RemoveAt(secAt);
                        PatternRow ns0 = new PatternRow(0, S, sec.Order);
                        ns0.Kind = RowKind.Second;
                        rows.Insert(secAt, ns0);
                        secRow = rows[secAt];
                        secLen2 = 0;
                        autoLen2 = 0;
                        autoSv2 = cfg.KeepAverage
                               ? RoundHalfUp(cfg.BaseSpeed, 6)
                               : RoundHalfUp(cfg.AutoSv, 6);
                        twoFill = true;
                        res.ZeroFill = true;
                        res.Warnings.Add(L.T("表格已经铺满（Σ长度 = 1），自动补齐段和第二补齐格的长度按 0 处理。",
                            "The table is full (Σ length = 1). Both fill segments have length 0."));
                    }
                    else
                    {
                        res.Warnings.Add(L.T("第二补齐：已知长度已经超过 1，没法再补两段。",
                            "The known lengths already exceed 1. There is no room for either fill segment."));
                    }
                }
            }

            if (twoFill)
            {
                // Σ长度(手动) 不含第二补齐格：它的长度是自动生成的（用户要求）。
                // Σ(长度×SV) 仍按整条图案统计（含第二补齐段），平均速度才是真实的。
                sumD = 0; sumDE = 0;
                foreach (PatternRow r in rows) { sumD += r.Length; sumDE += r.Length * r.Sv; }
                res.SumLengthAll = twoKnownD;
                res.SumLength = twoKnownD;
                res.SumLengthSv = sumDE;

                // 自动段：长度 = 解出的 A，SV = 给定的 V
                int slot = cfg.AutoSlot;
                if (slot < 1 || slot > rows.Count + 1) slot = AutoSlotFor(rows);
                PatternRow auto = new PatternRow(autoLen2, autoSv2, slot);
                auto.Kind = RowKind.Auto;
                int at = rows.Count;
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Order >= slot) { at = i; break; }
                rows.Insert(at, auto);

                res.HasAuto = true;
                res.AutoLength = autoLen2;
                res.AutoSv = autoSv2;
                res.AutoSlot = at + 1;
                res.HasSecond = true;
                res.SecondLength = secLen2;
                res.SecondOrder = secRow.Order;
            }
            else
            {
            // 长度溢出：从最后一行（时间顺序；第二补齐行跳过）开始丢弃，直到 Σ长度 ≤ 1。
            // 被丢弃的行不参与自动补齐、也不产生输出点，只计入 Σ长度(手动)。
            while (sumD > 1 + TOL)
            {
                // 从后往前找一条可以丢的行：跳过第二补齐行（它是生成格，不算“溢出”）
                if (rows.Count <= 1) break;          // 只剩一行就不再丢
                int pick = -1;
                for (int i = rows.Count - 1; i >= 0; i--)
                {
                    if (secondOrder > 0 && rows[i].Order == secondOrder) continue;
                    pick = i;
                    break;
                }
                if (pick < 0) break;
                PatternRow last = rows[pick];
                res.DroppedOrders.Add(last.Order);
                rows.RemoveAt(pick);
                sumD = 0; sumDE = 0;
                foreach (PatternRow r in rows) { sumD += r.Length; sumDE += r.Length * r.Sv; }
            }
            if (res.DroppedOrders.Count > 0)
                res.Warnings.Add(string.Format(L.T("Σ长度占比超过 1：最后 {0} 行不参与计算（已标红），只计入“Σ长度(手动)”。",
                    "Σ length exceeds 1. The last {0} rows (red) count only toward the manual length total."),
                    res.DroppedOrders.Count));

            res.SumLength = sumD;
            res.SumLengthSv = sumDE;

            if (!cfg.NoAutoFill && sumD <= 1 + TOL)
            {
                // 情况二：只输入一部分，补上缺的那一段（正好铺满时补 0 长度）
                double autoLen = cfg.PreserveLengthPrecision && Math.Abs(1 - sumD) < 1e-12
                    ? 0 : LengthForConfig(1 - sumD, cfg);
                if (autoLen <= 0) autoLen = 0;

                double autoSv;
                if (autoLen <= 0)
                {
                    // 表格已经铺满：自动段长度 0，平均速度方程无解 → 用基准速度（不维持平均时用给定值）
                    autoSv = (cfg.KeepAverage || cfg.AutoSv <= 0)
                           ? RoundHalfUp(cfg.BaseSpeed, 6)
                           : RoundHalfUp(cfg.AutoSv, 6);
                    res.ZeroFill = true;
                    res.Warnings.Add(L.T("表格已经铺满（Σ长度 = 1），自动补齐段长度按 0 处理。",
                        "The table is full (Σ length = 1). The auto-fill segment has length 0."));
                }
                else if (cfg.KeepAverage || cfg.AutoSv <= 0)
                {
                    // 维持平均速度：SV 由“差值 / 剩余长度”反推
                    autoSv = RoundHalfUp((cfg.BaseSpeed - sumDE) / autoLen, 6);
                    // 解算出界：用当前基准速度代替，界面标红 SV 列和统计
                    if (autoSv < 0.01 || autoSv > 10)
                    {
                        autoSv = RoundHalfUp(cfg.BaseSpeed, 6);
                        res.AutoSvClamped = true;
                    }
                }
                else
                {
                    // 不维持平均速度：长度自动补，SV 用表格里那个值
                    autoSv = RoundHalfUp(cfg.AutoSv, 6);
                }
                int slot = cfg.AutoSlot;
                if (slot < 1 || slot > rows.Count + 1) slot = AutoSlotFor(rows);

                PatternRow auto = new PatternRow(autoLen, autoSv, slot);
                auto.Kind = RowKind.Auto;
                // 自动段占第 slot 位：第一个“顺序 >= slot”的行往后挪
                int at = rows.Count;
                for (int i = 0; i < rows.Count; i++)
                    if (rows[i].Order >= slot) { at = i; break; }
                rows.Insert(at, auto);

                res.HasAuto = true;
                res.AutoLength = autoLen;
                res.AutoSv = autoSv;
                res.AutoSlot = at + 1;

                if (res.AutoSvClamped)
                    res.Warnings.Add(string.Format(L.T("自动补齐的 SV 解超出 0.01 ~ 10，已改用基准速度 {0}（SV 列和统计标红）。",
                        "The calculated auto-fill SV is outside 0.01–10. Using the base speed of {0} (SV and totals highlighted red)."),
                        Num(cfg.BaseSpeed)));
                else if (!cfg.KeepAverage && (autoSv < 0.01 || autoSv > 10))
                    res.Warnings.Add(string.Format(L.T("自动补齐段的 SV = {0}，超出 osu 的 0.01 ~ 10 范围。",
                        "The auto-fill SV of {0} exceeds the osu! range of 0.01–10."), Num(autoSv)));
            }
            else if (sumD > 1 + TOL)
            {
                res.Warnings.Add(string.Format(L.T("单行长度占比 = {0} > 1，已经没有可再丢弃的行：后面的点会越过下一个 note。",
                    "The last remaining row has length {0} > 1, so later SV points will pass the next note."), Num(sumD)));
            }
            }   // end of “单未知长度”分支

            // 图案和自动补齐段已经算好（界面要显示自动行 / 单周期图）；
            // 没有有效 note 就到这里为止，生成不出点。
            if (!noteOk)
            {
                res.Rows = rows;
                res.Average = sumDE + (res.HasAuto ? res.AutoLength * res.AutoSv : 0);
                return res;
            }

            // ---- 生成点 ----------------------------------------------------
            List<SvPoint> pts = new List<SvPoint>();
            int k = rows.Count;
            int timeCount = res.Times.Count;

            for (int g = 0; g < timeCount - 1; g++)
            {
                double t = res.Times[g];
                double delta = res.Times[g + 1] - res.Times[g];
                for (int j = 0; j < k; j++)
                {
                    if (j > 0) t += delta * rows[j - 1].Length;
                    if (rows[j].Length <= 0) continue;    // 0 长度段（表格铺满时的占位行）不出点
                    SvPoint p = new SvPoint();
                    p.Time = t;
                    p.Sv = rows[j].Sv;
                    p.IsAuto = rows[j].Kind == RowKind.Auto || rows[j].Kind == RowKind.Second;
                    p.Interval = g;
                    pts.Add(p);
                }
            }

            // 最后一个点：回到基准速度（“the last sv”）
            SvPoint ret = new SvPoint();
            ret.Time = res.Times[timeCount - 1];
            ret.Sv = cfg.BaseSpeed;
            ret.IsReturn = true;
            ret.Interval = timeCount - 1;
            pts.Add(ret);

            // 结尾丢弃
            if (cfg.Hide > 0)
            {
                int drop = Math.Min(cfg.Hide, pts.Count - 1);
                if (drop > 0) pts.RemoveRange(pts.Count - drop, drop);
            }

            // 偏移 + 取整
            foreach (SvPoint p in pts) p.Time = RoundHalfUp(p.Time + cfg.Offset, 3);

            // ---- 校验 ------------------------------------------------------
            int dup = 0;
            for (int i = 1; i < pts.Count; i++) if (Math.Abs(pts[i].Time - pts[i - 1].Time) < 1e-9) dup++;
            if (dup > 0) res.Warnings.Add(string.Format(L.T("有 {0} 个点的时间和前一个点重合（长度占比太小或 offset 造成），osu 会只保留最后一个。",
                "{0} SV points share a time with their preceding point because of a short length or the offset. osu! keeps only the last point at each time."), dup));

            if (pts[0].Time < 0) res.Warnings.Add(L.T("出现了负时间点，检查 offset。", "Some SV points have negative times. Check the offset."));

            List<string> bad = new List<string>();
            int badCount = 0;
            for (int i = 0; i < pts.Count; i++)
            {
                double v = pts[i].Sv;
                if (v < 0.01 - 1e-9 || v > 10 + 1e-9)
                {
                    badCount++;
                    if (bad.Count < 5) bad.Add(Num(v) + " @ " + Num(pts[i].Time));
                }
            }
            if (badCount > 0)
                res.Warnings.Add(L.T("SV 超出 0.01 ~ 10：", "SV outside 0.01–10: ") + string.Join(L.T("，", ", "), bad.ToArray()) + (badCount > 5 ? " …" : ""));

            res.Points = pts;
            res.Rows = rows;
            res.Average = sumDE + (res.HasAuto ? res.AutoLength * res.AutoSv : 0);
            return res;
        }

        // ------------------------------------------------------------------
        // 时间顺序
        // ------------------------------------------------------------------
        /// <summary>
        /// 自动补齐段插进 1..n+1 里第一个空缺的位置
        /// （F = 4,3,2 时补第 1 段；F = 1,3 时补第 2 段；F = 1,2 时补第 3 段）。
        /// 顺序号超出 1..n+1（比如写成 10,20,30）时，接在最后。
        /// </summary>
        static int AutoSlotFor(List<PatternRow> rows)
        {
            int n = rows.Count;
            int maxOrder = 0;
            foreach (PatternRow r in rows) if (r.Order > maxOrder) maxOrder = r.Order;

            if (maxOrder <= n + 1)
            {
                bool[] used = new bool[n + 3];
                foreach (PatternRow r in rows)
                    if (r.Order >= 1 && r.Order < used.Length) used[r.Order] = true;
                for (int s = 1; s <= n + 1; s++) if (!used[s]) return s;
            }
            return maxOrder + 1;
        }

        // ------------------------------------------------------------------
        // 数字与输出
        // ------------------------------------------------------------------
        /// <summary>长度占比统一保留的小数位数。</summary>
        public const int LenDecimals = 6;

        /// <summary>长度四舍五入到 6 位小数（用 decimal 做，避免 0.1+0.2 这类浮点噪音）。</summary>
        public static double QLen(double v)
        {
            return RoundHalfUp(v, LenDecimals);
        }

        static double LengthForConfig(double value, Config cfg)
        {
            return cfg.PreserveLengthPrecision ? value : QLen(value);
        }

        /// <summary>
        /// 长度显示：精度到 6 位小数，末尾的 0 省略（0.4 → "0.4"、0.236364 → "0.236364"）。
        /// 注意“6 位”是精度上限，不是固定补零。
        /// </summary>
        public static string NumLen(double v)
        {
            double q = QLen(v);
            if (Math.Abs(q) < 5e-13) q = 0;
            return q.ToString("0.######", CultureInfo.InvariantCulture);
        }

        // ------------------------------------------------------------------
        // 一级平滑
        //
        // 目标：只改 SV、不动长度；保持这一段 Σ(长度×SV) 不变；让所有归一化跳变
        //       |ΔSV| / 长度（含与上下相邻行的跳变）的最大值尽量小；结果必须落在
        //       [SvLo, SvHi] 内，并四舍五入到 4 位小数。
        //
        // 算法（把 min-max 问题化成“固定 t 的空域 + 面积二分”）：
        //   设 t = 允许的最大跳变。固定 t 时，满足 |x_i − x_{i−1}| ≤ t·L_i 且落在
        //   [SvLo, SvHi] 里的曲线，其面积 A = Σ L_i·x_i 恰好构成一个区间 [Amin, Amax]：
        //     · 最高曲线（Amax）= 前向“尽量爬升”包络 ∧ 后向“尽量晚下降”包络；
        //     · 最低曲线（Amin）= 把数值取反后同样算一遍，再取反。
        //   t 越大这个区间越宽，于是对 t 二分，找出 K = Σ L_i·SV_i 落进区间的
        //   最小 t；在 t* 处 K 必然顶在区间的一端，取对应的那条曲线，解唯一。
        //
        // 舍入：先四舍五入到 4 位小数，再用“单行 ±0.0001”的贪心把加权和拉回原值
        //       （调整后仍夹在 [SvLo, SvHi] 内），所以平均速度最多差 1e-8 级。
        // ------------------------------------------------------------------
        public const double SvLo = 0.01;
        public const double SvHi = 10.0;

        /// <summary>
        /// 一级平滑。prevSv / nextSv 用 double.NaN 表示“那一侧没有相邻行”。
        /// 返回 null 表示无解（段内平均已经超出 [SvLo, SvHi]，满足不了箱约束）。
        /// </summary>
        public static double[] SmoothFirstOrder(double[] lengths, double[] svs,
                                                double prevSv, double nextSv, double nextLen)
        {
            int n = lengths == null ? 0 : lengths.Length;
            if (n == 0) return new double[0];

            double S = 0, K = 0;
            for (int i = 0; i < n; i++) { S += lengths[i]; K += lengths[i] * svs[i]; }
            if (S <= 0) { double[] same = new double[n]; Array.Copy(svs, same, n); return same; }

            double avg = K / S;
            if (avg < SvLo - 1e-12 || avg > SvHi + 1e-12) return null;   // 平均越界：无解

            bool hasPrev = !double.IsNaN(prevSv);
            bool hasNext = !double.IsNaN(nextSv) && nextLen > 0;

            double[] x;
            if (!hasPrev && !hasNext)
            {
                // 两边都没有参照：整段压平就完事了（t* = 0）
                x = new double[n];
                for (int i = 0; i < n; i++) x[i] = avg;
            }
            else
            {
                x = SolveSmooth(lengths,
                                hasPrev ? prevSv : double.NaN,
                                hasNext ? nextSv : double.NaN,
                                hasNext ? nextLen : 0,
                                K);
                if (x == null) return null;
            }
            return Round4KeepSum(lengths, x, K);
        }

        /// <summary>二分 t，返回 t* 处那条“面积正好等于 K”的包络曲线。</summary>
        static double[] SolveSmooth(double[] L, double p, double q, double nextLen, double K)
        {
            double tLo = 0, tHi = 1.0;
            double[] hiC = null, loC = null;

            int guard = 0;
            while (guard++ < 200)
            {
                hiC = Envelope(L, p, q, nextLen, tHi, true);
                loC = Envelope(L, p, q, nextLen, tHi, false);
                if (Area(L, hiC) >= K - 1e-12 && Area(L, loC) <= K + 1e-12) break;
                tHi *= 2;
            }

            for (int it = 0; it < 60; it++)   // 60 次足够收敛到 double 精度
            {
                double mid = (tLo + tHi) * 0.5;
                double[] h = Envelope(L, p, q, nextLen, mid, true);
                double[] l = Envelope(L, p, q, nextLen, mid, false);
                if (Area(L, h) >= K - 1e-12 && Area(L, l) <= K + 1e-12) tHi = mid;
                else tLo = mid;
            }

            hiC = Envelope(L, p, q, nextLen, tHi, true);
            loC = Envelope(L, p, q, nextLen, tHi, false);
            return Math.Abs(Area(L, hiC) - K) <= Math.Abs(K - Area(L, loC)) ? hiC : loC;
        }

        static double Area(double[] L, double[] x)
        {
            double a = 0;
            for (int i = 0; i < L.Length; i++) a += L[i] * x[i];
            return a;
        }

        /// <summary>
        /// 给定 t 的“最高（upper=true）/最低”可行曲线。
        /// 前向：每行最多比上一行高 t·L_i（first 行从 p 起步；没有上一行就从上限起步）；
        /// 后向：每行最高只能到下一行 + t·L_{i+1}（最后一行受 t·nextLen 限制），
        /// 两条包络取小就是逐点最高的曲线（L 全正，所以逐点最高 = 面积最大）。
        /// 最低曲线用取反技巧（数值镜像，上下界互换）。
        /// </summary>
        static double[] Envelope(double[] L, double p, double q, double nextLen, double t, bool upper)
        {
            int n = L.Length;
            double s = upper ? 1 : -1;
            double ylo = s > 0 ? SvLo : -SvHi;
            double yhi = s > 0 ? SvHi : -SvLo;
            bool hasPrev = !double.IsNaN(p);
            bool hasNext = !double.IsNaN(q) && nextLen > 0;

            double[] y = new double[n];
            double cur = hasPrev ? s * p : yhi;
            for (int i = 0; i < n; i++)
            {
                if (hasPrev) cur += t * L[i];
                else cur = yhi;
                if (cur > yhi) cur = yhi;
                if (cur < ylo) cur = ylo;
                y[i] = cur;
            }

            double b = hasNext ? s * q + t * nextLen : double.MaxValue;
            for (int i = n - 1; i >= 0; i--)
            {
                if (y[i] > b) y[i] = b;
                if (y[i] > yhi) y[i] = yhi;
                if (y[i] < ylo) y[i] = ylo;
                if (i > 0) b = y[i] + t * L[i];   // 下一轮（i-1）的上界：跳进第 i 行受 L[i] 限制
            }

            double[] x = new double[n];
            for (int i = 0; i < n; i++) x[i] = s * y[i];
            return x;
        }

        /// <summary>
        /// 残差补偿的“大步”：挑长度最大、且还朝残差方向有余量的那一行，
        /// 一次挪 round(R / (1e-4·L)) 个 1e-4 步（仍然落在 [SvLo, SvHi]、仍是 4 位小数）。
        /// 这样残差大头在一次 O(n) 里补掉，后面细扫只需收拾零头。
        /// </summary>
        static void BigStep(double[] L, double[] r, ref double resid, int n)
        {
            if (Math.Abs(resid) <= 1e-12) return;
            int big = -1;
            double bigL = 0;
            for (int i = 0; i < n; i++)
            {
                double nv = resid > 0 ? r[i] + 1e-4 : r[i] - 1e-4;
                if (nv < SvLo - 1e-12 || nv > SvHi + 1e-12) continue;
                if (L[i] > bigL) { bigL = L[i]; big = i; }
            }
            if (big < 0 || bigL <= 0) return;

            double units = Math.Round(resid / bigL / 1e-4);
            if (Math.Abs(units) < 1) return;

            double nv2 = r[big] + units * 1e-4;
            if (nv2 < SvLo) nv2 = SvLo;
            if (nv2 > SvHi) nv2 = SvHi;
            nv2 = Math.Round(nv2, 4, MidpointRounding.AwayFromZero);
            resid -= (nv2 - r[big]) * L[big];
            r[big] = nv2;
        }

        /// <summary>只在一部分行（idx）上做大步补偿，用于二级平滑。</summary>
        static void BigStepSubset(double[] L, double[] r, List<int> idx, ref double resid)
        {
            if (Math.Abs(resid) <= 1e-12) return;
            int big = -1;
            double bigL = 0;
            for (int k = 0; k < idx.Count; k++)
            {
                int i = idx[k];
                double nv = resid > 0 ? r[i] + 1e-4 : r[i] - 1e-4;
                if (nv < SvLo - 1e-12 || nv > SvHi + 1e-12) continue;
                if (L[i] > bigL) { bigL = L[i]; big = i; }
            }
            if (big < 0 || bigL <= 0) return;

            double units = Math.Round(resid / bigL / 1e-4);
            if (Math.Abs(units) < 1) return;

            double nv2 = r[big] + units * 1e-4;
            if (nv2 < SvLo) nv2 = SvLo;
            if (nv2 > SvHi) nv2 = SvHi;
            nv2 = Math.Round(nv2, 4, MidpointRounding.AwayFromZero);
            resid -= (nv2 - r[big]) * L[big];
            r[big] = nv2;
        }

        /// <summary>
        /// 四舍五入到 4 位小数，并用“单行 ±0.0001”的贪心把加权和尽量拉回 K。
        /// 每行仍夹在 [SvLo, SvHi] 内；先让最长行一步补大头，再每轮挑“让 |残差| 变小最多”的
        /// 一步 ±0.0001（最多 2n 轮，没有可用步进就停），所以残差是尽量小，不保证精确为 0。
        /// </summary>
        static double[] Round4KeepSum(double[] L, double[] x, double K)
        {
            int n = x.Length;
            double[] r = new double[n];
            for (int i = 0; i < n; i++)
            {
                double v = Math.Round(x[i], 4, MidpointRounding.AwayFromZero);
                if (v < SvLo) v = SvLo;
                if (v > SvHi) v = SvHi;
                r[i] = v;
            }

            double resid = K;
            for (int i = 0; i < n; i++) resid -= L[i] * r[i];

            // 先用“长度最大的那一行”一步把大头补掉（O(n)，避免逐格挪的 O(n²)），
            // 剩下的零头再交给下面的细扫。
            BigStep(L, r, ref resid, n);

            // 每次挑“让 |残差| 变小最多”的那一步；最多 2n 轮，防止来回抖
            for (int pass = 0; pass < 2 * n && Math.Abs(resid) > 1e-12; pass++)
            {
                int bestI = -1;
                double bestStep = 0, bestAbs = Math.Abs(resid);
                for (int i = 0; i < n; i++)
                {
                    for (int dir = -1; dir <= 1; dir += 2)
                    {
                        double nv = r[i] + dir * 1e-4;
                        if (nv < SvLo - 1e-12 || nv > SvHi + 1e-12) continue;
                        double nr = resid - dir * 1e-4 * L[i];
                        if (Math.Abs(nr) < bestAbs - 1e-15)
                        {
                            bestAbs = Math.Abs(nr);
                            bestI = i;
                            bestStep = dir * 1e-4;
                        }
                    }
                }
                if (bestI < 0) break;
                r[bestI] += bestStep;
                resid -= bestStep * L[bestI];
            }
            return r;
        }
        // ------------------------------------------------------------------
        // 二级平滑
        //
        // 目标：只改“可改行”（选中的普通行）的 SV、不动长度；保持这些行的
        //       Σ(长度×SV) 不变；让所有归一化二阶差分
        //           b_i = (SV_i − SV_{i−1}) / L_i
        //           c_i = |b_i − b_{i−1}| / L_i
        //       的最大值尽量小。c 只统计 obj[i]=true 的行（界面按“选中行 + 最后选中行的后两行”构造），
        //       c 不存在时按 0。其余行（自动行、第二补齐行、中间没选中的行）视为固定值。
        //       结果夹在 [SvLo, SvHi] 内，并四舍五入到 4 位小数（残差补偿同第一级）。
        //
        // 求解：变量只取“可改行”，先投影到 Σ L·x = K 这个超平面上，再对
        //       max c 做带投影的次梯度下降；最后用一个小正则项把解拉向原始值
        //       （最优面可能是一族，用“离原值最近”做次级判据）。精度 ~1e-6，
        //       对 4 位小数的输出绰绰有余。
        // ------------------------------------------------------------------
        /// <summary>
        /// 二级平滑。free[i] = 这一行的 SV 可改（变量只取这些行），obj[i] = 这一行的 c 参与 max；
        /// 返回 null 表示参数长度不对、可改行 &lt; 2，或可改行的平均 SV 越界。
        /// </summary>
        public static double[] SmoothSecondOrder(double[] lengths, double[] svs, bool[] free, bool[] obj)
        {
            int n = lengths == null ? 0 : lengths.Length;
            if (n == 0 || free == null || free.Length != n || obj == null || obj.Length != n) return null;

            List<int> idx = new List<int>();
            for (int i = 0; i < n; i++) if (free[i]) idx.Add(i);
            if (idx.Count < 2) return null;

            double S = 0, K = 0, S2 = 0;
            for (int k = 0; k < idx.Count; k++)
            {
                double L = lengths[idx[k]];
                S += L; K += L * svs[idx[k]]; S2 += L * L;
            }
            if (S <= 0 || S2 <= 0) return null;
            double avg = K / S;
            if (avg < SvLo - 1e-12 || avg > SvHi + 1e-12) return null;   // 平均越界：无解

            int m = idx.Count;
            double[] x = new double[m];
            double[] orig = new double[m];
            for (int k = 0; k < m; k++) { x[k] = svs[idx[k]]; orig[k] = x[k]; }

            // 把 x 写进 work（供目标函数使用）
            Action<double[], double[]> write = delegate(double[] src, double[] dst)
            {
                Array.Copy(svs, dst, n);
                for (int k = 0; k < m; k++) dst[idx[k]] = src[k];
            };

            double[] work = new double[n];
            double best = double.MaxValue;
            double[] bestX = (double[])x.Clone();

            double scale = Math.Max(1.0, (SvHi - SvLo) * 0.05);
            int iters = 4000 + 300 * m;
            for (int it = 0; it < iters; it++)
            {
                write(x, work);
                double[] g = new double[m];
                double f = SecondObjective(lengths, work, obj, idx, g);

                // 次级判据：极小的正则项，把解拉向原值（只在最优面内起作用）
                double reg = 1e-4;
                for (int k = 0; k < m; k++)
                {
                    g[k] += reg * 2.0 * (x[k] - orig[k]);
                }
                f = f + reg * Dist2(x, orig);

                if (f < best)
                {
                    best = f;
                    Array.Copy(x, bestX, m);
                }

                // 投影梯度：先投影到超平面切空间，再走一步，再投影回可行域
                double dot = 0, gn = 0;
                for (int k = 0; k < m; k++) { dot += lengths[idx[k]] * g[k]; gn += g[k] * g[k]; }
                for (int k = 0; k < m; k++) g[k] -= dot / S;
                gn = 0;
                for (int k = 0; k < m; k++) gn += g[k] * g[k];
                if (gn < 1e-18) break;

                double step = scale / Math.Sqrt(it + 1.0) / Math.Sqrt(gn);
                for (int k = 0; k < m; k++) x[k] -= step * g[k];
                ProjectBoxPlane(x, lengths, idx, K, S);
            }

            write(bestX, work);
            double[] rounded = Round4KeepSumSubset(lengths, work, idx, K);
            return rounded;
        }

        /// <summary>二级平滑的目标值（max c），同时把梯度写进 grad（长度 = idx.Count）。</summary>
        static double SecondObjective(double[] L, double[] v, bool[] obj,
                                      List<int> idx, double[] grad)
        {
            int n = L.Length;
            // b[i] 只在 i>=1 有意义
            double[] b = new double[n];
            for (int i = 1; i < n; i++) b[i] = (v[i] - v[i - 1]) / L[i];

            double best = 0;
            int bestI = -1;
            for (int i = 2; i < n; i++)
            {
                if (!obj[i]) continue;
                double c = Math.Abs(b[i] - b[i - 1]) / L[i];
                if (c > best) { best = c; bestI = i; }
            }
            for (int k = 0; k < grad.Length; k++) grad[k] = 0;
            if (bestI < 0) return 0;

            int ii = bestI;
            double s = b[ii] >= b[ii - 1] ? 1.0 : -1.0;
            // 把 grad 摊到三个可能的行上
            AddGrad(idx, grad, ii, s / (L[ii] * L[ii]));
            AddGrad(idx, grad, ii - 1, -s / (L[ii] * L[ii]) - s / (L[ii] * L[ii - 1]));
            AddGrad(idx, grad, ii - 2, s / (L[ii] * L[ii - 1]));
            return best;
        }

        static void AddGrad(List<int> idx, double[] grad, int row, double val)
        {
            for (int k = 0; k < idx.Count; k++)
                if (idx[k] == row) { grad[k] += val; return; }
        }

        static double Dist2(double[] a, double[] b)
        {
            double s = 0;
            for (int i = 0; i < a.Length; i++) { double d = a[i] - b[i]; s += d * d; }
            return s;
        }

        /// <summary>
        /// 把 x 拉回 {Σ L·x = K} ∩ [SvLo, SvHi]：
        /// 先夹进箱子，再把差额按 L 分摊给“还有余量”的行（顶到墙上的行不动）。
        /// </summary>
        static void ProjectBoxPlane(double[] x, double[] L, List<int> idx, double K, double S)
        {
            for (int e = 0; e < idx.Count; e++)
            {
                if (x[e] < SvLo) x[e] = SvLo;
                if (x[e] > SvHi) x[e] = SvHi;
            }
            for (int round = 0; round < 40; round++)
            {
                double sum = 0;
                for (int k = 0; k < idx.Count; k++) sum += L[idx[k]] * x[k];
                double diff = K - sum;
                if (Math.Abs(diff) < 1e-13) return;

                double wsum = 0;
                for (int k = 0; k < idx.Count; k++)
                {
                    bool can = diff > 0 ? (x[k] < SvHi - 1e-13) : (x[k] > SvLo + 1e-13);
                    if (can) wsum += L[idx[k]] * L[idx[k]];
                }
                if (wsum <= 0) return;      // 箱子把平面夹死了（一般不会发生：平均已在范围内）

                for (int k = 0; k < idx.Count; k++)
                {
                    bool can = diff > 0 ? (x[k] < SvHi - 1e-13) : (x[k] > SvLo + 1e-13);
                    if (can) x[k] += diff * L[idx[k]] / wsum;
                }
                for (int k = 0; k < idx.Count; k++)
                {
                    if (x[k] < SvLo) x[k] = SvLo;
                    if (x[k] > SvHi) x[k] = SvHi;
                }
            }
        }

        /// <summary>只对“可改行”做 4 位小数 + 残差补偿（其余行保持原值）。</summary>
        static double[] Round4KeepSumSubset(double[] L, double[] v, List<int> idx, double K)
        {
            double[] r = (double[])v.Clone();
            for (int k = 0; k < idx.Count; k++)
            {
                int i = idx[k];
                double u = Math.Round(v[i], 4, MidpointRounding.AwayFromZero);
                if (u < SvLo) u = SvLo;
                if (u > SvHi) u = SvHi;
                r[i] = u;
            }
            double resid = K;
            for (int k = 0; k < idx.Count; k++) resid -= L[idx[k]] * r[idx[k]];

            BigStepSubset(L, r, idx, ref resid);

            for (int pass = 0; pass < 2 * idx.Count && Math.Abs(resid) > 1e-12; pass++)
            {
                int bestK = -1;
                double bestStep = 0, bestAbs = Math.Abs(resid);
                for (int k = 0; k < idx.Count; k++)
                {
                    int i = idx[k];
                    for (int dir = -1; dir <= 1; dir += 2)
                    {
                        double nv = r[i] + dir * 1e-4;
                        if (nv < SvLo - 1e-12 || nv > SvHi + 1e-12) continue;
                        double nr = resid - dir * 1e-4 * L[i];
                        if (Math.Abs(nr) < bestAbs - 1e-15)
                        {
                            bestAbs = Math.Abs(nr);
                            bestK = i;
                            bestStep = dir * 1e-4;
                        }
                    }
                }
                if (bestK < 0) break;
                r[bestK] += bestStep;
                resid -= bestStep * L[bestK];
            }
            return r;
        }

        public static double RoundHalfUp(double v, int digits)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return v;
            decimal d;
            try
            {
                d = decimal.Parse(v.ToString("G15", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
            }
            catch
            {
                return Math.Round(v, digits, MidpointRounding.AwayFromZero);
            }
            return (double)Math.Round(d, digits, MidpointRounding.AwayFromZero);
        }

        public static string Num(double v)
        {
            if (Math.Abs(v) < 5e-15) v = 0.0;
            return v.ToString("G15", CultureInfo.InvariantCulture);
        }

        /// <summary>osu TimingPoint 一行：time, -100/SV, meter, 2, 0, 0, 0, effects（时间按 Generate 里取整后的值原样输出）。</summary>
        public static string ToTimingPoint(SvPoint p, Config cfg)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append(Num(p.Time));
            sb.Append(',');
            sb.Append(Num(-100.0 / p.Sv));
            sb.Append(',');
            sb.Append(cfg.Meter.ToString(CultureInfo.InvariantCulture));
            sb.Append(",2,0,0,0,");
            sb.Append(cfg.Effects.ToString(CultureInfo.InvariantCulture));
            return sb.ToString();
        }

        public static List<string> ToTimingPoints(Result res, Config cfg)
        {
            List<string> lines = new List<string>();
            foreach (SvPoint p in res.Points) lines.Add(ToTimingPoint(p, cfg));
            return lines;
        }
    }
}
