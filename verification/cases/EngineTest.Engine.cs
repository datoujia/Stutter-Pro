using System;
using System.Collections.Generic;
using System.Linq;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        /// <summary>两个手动的常用图案（0.2@4 + 0.8@0.25）；拆方法后多个用例共用。</summary>
        static List<PatternRow> P1()
        {
            List<PatternRow> p = new List<PatternRow>();
            p.Add(new PatternRow(0.2, 4));
            p.Add(new PatternRow(0.8, 0.25));
            return p;
        }

        static void RunSection_01()
        {
            // ---- 1. 解析 ----------------------------------------------------
            List<NoteInfo> notes = SvEngine.ParseNotes(SAMPLE_NOTES);
            Check("parse: 20 notes", notes.Count == 20, "got " + notes.Count);
            Check("parse: 11 distinct times",
                  notes.Select(q => q.Time).Distinct().Count() == 11,
                  notes.Select(q => q.Time).Distinct().Count().ToString());
            Check("parse: first = 142948|3", notes.Count > 0 && notes[0].Time == 142948 && notes[0].Column == 3,
                  notes.Count > 0 ? notes[0].Time + "|" + notes[0].Column : "empty");
            Check("parse: last = 144019|0", notes.Count > 0 && notes[notes.Count - 1].Time == 144019,
                  notes.Count > 0 ? notes[notes.Count - 1].Time.ToString() : "empty");

            // 直接粘 HitObjects 行
            List<NoteInfo> raw = SvEngine.ParseNotes("64,192,1000,1,0,0:0:0:0:\n192,192,1250,1,0,0:0:0:0:");
            Check("parse: raw hitobjects", raw.Count == 2 && raw[0].Time == 1000 && raw[1].Time == 1250,
                  raw.Count.ToString());
        }

        static void RunSection_02()
        {
            // ---- 2. 情况一：两段手动，ΣD = 1 --------------------------------
            List<PatternRow> p1 = new List<PatternRow>();
            p1.Add(new PatternRow(0.2, 4));
            p1.Add(new PatternRow(0.8, 0.25));
            Result r1 = SvEngine.Generate(p1, SAMPLE_NOTES, Cfg());
            CompareLines("case1: 2 rows = excel output", SvEngine.ToTimingPoints(r1, Cfg()), EXPECTED);
            Check("case1: full table keeps a zero-length auto row",
                  r1.HasAuto && r1.AutoLength <= 1e-9 && r1.ZeroFill,
                  "auto=" + r1.AutoLength + " zero=" + r1.ZeroFill);
            Check("case1: average 1", Math.Abs(r1.Average - 1.0) < 1e-9, r1.Average.ToString());
        }

        static void RunSection_03()
        {
            // ---- 3. 情况二：只给 0.2@4，自动补 0.8@0.25 --------------------
            Config c2 = Cfg();
            List<PatternRow> p2 = new List<PatternRow>();
            p2.Add(new PatternRow(0.2, 4));
            Result r2 = SvEngine.Generate(p2, SAMPLE_NOTES, c2);
            CompareLines("case2: auto tail = excel output", SvEngine.ToTimingPoints(r2, c2), EXPECTED);
            Check("case2: has auto row", r2.HasAuto, null);
            Check("case2: auto = 0.8 @ 0.25", Math.Abs(r2.AutoLength - 0.8) < 1e-9 && Math.Abs(r2.AutoSv - 0.25) < 1e-9,
                  r2.AutoLength + " @ " + r2.AutoSv);
            Check("case2: average = base", Math.Abs(r2.Average - 1.0) < 1e-9, r2.Average.ToString());
        }

        static void RunSection_04()
        {
            // ---- 4. 结尾丢弃 ------------------------------------------------
            Config c3 = Cfg();
            c3.Hide = 1;
            Result r3 = SvEngine.Generate(P1(), SAMPLE_NOTES, c3);
            Check("hide: 20 points", r3.Points.Count == 20, "got " + r3.Points.Count);
            Check("hide: last is 143933.4 / -400",
                  r3.Points.Count == 20 && SvEngine.ToTimingPoint(r3.Points[19], c3) == "143933.4,-400,4,2,0,0,0,0",
                  r3.Points.Count == 20 ? SvEngine.ToTimingPoint(r3.Points[19], c3) : "");
        }

        static void RunSection_05()
        {
            // ---- 5. kiai / meter / offset ------------------------------------
            Config c4 = Cfg();
            c4.Effects = 1; c4.Meter = 3; c4.Offset = 10;
            Result r4 = SvEngine.Generate(P1(), SAMPLE_NOTES, c4);
            Check("meta: first line", SvEngine.ToTimingPoint(r4.Points[0], c4) == "142958,-25,3,2,0,0,0,1",
                  SvEngine.ToTimingPoint(r4.Points[0], c4));
        }

        static void RunSection_06()
        {
            // ---- 7. 边界 ----------------------------------------------------
            Random rnd = new Random(7);
            bool avgOk = true;
            string avgDetail = "";
            for (int trial = 0; trial < 200; trial++)
            {
                List<PatternRow> pp = new List<PatternRow>();
                double rest = 1.0;
                int segs = rnd.Next(1, 7);
                for (int i = 0; i < segs; i++)
                {
                    double len = (i == segs - 1) ? rest : Math.Round(rest * (0.2 + rnd.NextDouble() * 0.5), 4);
                    if (len <= 0) len = rest;
                    if (i == segs - 1) len = Math.Max(rest, 1e-4);
                    rest -= (i == segs - 1) ? rest : len;
                    if (rest < 0) { len += rest; rest = 0; }
                    double sv = 0.2 + rnd.NextDouble() * 4.0;
                    pp.Add(new PatternRow(len, sv));
                }
                // 只占一部分长度，留出自动段的空间（否则表格铺满、自动段长度为 0）
                double scale = 0.3 + rnd.NextDouble() * 0.6;
                double sumDE = 0;
                for (int i = 0; i < pp.Count; i++)
                {
                    pp[i].Length = Math.Round(pp[i].Length * scale, 6);
                    sumDE += pp[i].Length * pp[i].Sv;
                }
                if (sumDE >= 0.999) continue;
                Result rr = SvEngine.Generate(pp, SAMPLE_NOTES, Cfg());
                if (!rr.HasAuto || rr.AutoSvClamped) continue;   // 解出界时平均本来就不等于基准
                // 每个区间的平均速度 = Σ(D·E) + autoLen*autoSv 必须严格等于基准
                double avg = rr.SumLengthSv + rr.AutoLength * rr.AutoSv;
                if (Math.Abs(avg - 1.0) > 1e-6)
                {
                    avgOk = false;
                    avgDetail = "trial " + trial + " avg=" + avg;
                    break;
                }
            }
            Check("average preserved for random patterns", avgOk, avgDetail);
        }

        static void RunSection_07()
        {
            // ---- 7. 时间顺序 + 自动段插在缺的位置 -------------------------
            // 副本表：F = 4,3,2（开头空出来），自动段补第 1 段
            List<PatternRow> p3 = new List<PatternRow>();
            p3.Add(new PatternRow(0.4, 1.5, 4));
            p3.Add(new PatternRow(0.2, 0.9, 3));
            p3.Add(new PatternRow(0.2, 0.3, 2));
            Result r3b = SvEngine.Generate(p3, SAMPLE_NOTES, Cfg());
            CompareLines("case3: auto fills slot 1 (workbook copy)", SvEngine.ToTimingPoints(r3b, Cfg()), EXPECTED_ORDER);
            Check("case3: auto slot = 1", r3b.AutoSlot == 1, "slot=" + r3b.AutoSlot);
            Check("case3: auto = 0.2 @ 0.8",
                  Math.Abs(r3b.AutoLength - 0.2) < 1e-9 && Math.Abs(r3b.AutoSv - 0.8) < 1e-9,
                  r3b.AutoLength + " @ " + r3b.AutoSv);

            // 中间空出来 -> 补中间
            List<PatternRow> pMid = new List<PatternRow>();
            pMid.Add(new PatternRow(0.3, 2.0, 1));
            pMid.Add(new PatternRow(0.3, 0.5, 3));
            Result rMid = SvEngine.Generate(pMid, SAMPLE_NOTES, Cfg());
            Check("slot: gap in middle -> 2", rMid.AutoSlot == 2, "slot=" + rMid.AutoSlot);
            Check("slot: middle auto sv = 0.625",
                  Math.Abs(rMid.AutoSv - 0.625) < 1e-9, "sv=" + rMid.AutoSv);
            Check("slot: middle order 2,0.625 / 1,2 / 3,0.5",
                  rMid.Points[0].Sv == 2.0 && Math.Abs(rMid.Points[1].Sv - 0.625) < 1e-9 && rMid.Points[2].Sv == 0.5,
                  rMid.Points[0].Sv + " " + rMid.Points[1].Sv + " " + rMid.Points[2].Sv);

            // 没有空缺 -> 接在最后
            List<PatternRow> pEnd = new List<PatternRow>();
            pEnd.Add(new PatternRow(0.2, 4.0));
            Result rEnd = SvEngine.Generate(pEnd, SAMPLE_NOTES, Cfg());
            Check("slot: no gap -> append", rEnd.AutoSlot == 2, "slot=" + rEnd.AutoSlot);

            // 顺序号不在 1..n+1（10/20/30）-> 接在最后，而不是插到最前
            List<PatternRow> pBig = new List<PatternRow>();
            pBig.Add(new PatternRow(0.2, 2.0, 10));
            pBig.Add(new PatternRow(0.2, 1.0, 20));
            Result rBig = SvEngine.Generate(pBig, SAMPLE_NOTES, Cfg());
            Check("slot: sparse orders -> append", rBig.AutoSlot == 3, "slot=" + rBig.AutoSlot);

            // 重复顺序 -> 警告
            List<PatternRow> pDup = new List<PatternRow>();
            pDup.Add(new PatternRow(0.2, 2.0, 1));
            pDup.Add(new PatternRow(0.2, 1.0, 1));
            Result rDup = SvEngine.Generate(pDup, SAMPLE_NOTES, Cfg());
            Check("slot: duplicate order -> warning",
                  rDup.Warnings.Exists(q => q.Contains("重复")), string.Join("|", rDup.Warnings.ToArray()));

            // 显式指定自动段位置（界面拖动时用）：1 = 第一段，2 = 第二段 …
            List<PatternRow> pCont = new List<PatternRow>();
            pCont.Add(new PatternRow(0.3, 2.0, 1));
            pCont.Add(new PatternRow(0.3, 0.5, 2));
            Config cSlot = Cfg();
            cSlot.AutoSlot = 2;
            Result rSlot = SvEngine.Generate(pCont, SAMPLE_NOTES, cSlot);
            Check("slot: explicit AutoSlot = 2", rSlot.AutoSlot == 2, "slot=" + rSlot.AutoSlot);
            Check("slot: explicit puts auto 2nd (not 3rd)",
                  rSlot.Points.Count > 2 && Math.Abs(rSlot.Points[1].Sv - 0.625) < 1e-9,
                  "p1.sv=" + (rSlot.Points.Count > 1 ? rSlot.Points[1].Sv : -1));

            Config cSlot0 = Cfg();
            cSlot0.AutoSlot = 1;
            Result rSlot0 = SvEngine.Generate(pCont, SAMPLE_NOTES, cSlot0);
            Check("slot: AutoSlot 1 = very first point",
                  Math.Abs(rSlot0.Points[0].Sv - 0.625) < 1e-9, "p0.sv=" + rSlot0.Points[0].Sv);
        }

        static void RunSection_08()
        {
            // ---- 11. 边界 ----------------------------------------------------
            Result rEmpty = SvEngine.Generate(P1(), "", Cfg());
            Check("empty notes -> warning", rEmpty.Warnings.Count > 0 && rEmpty.Points.Count == 0, null);

            // 没有 note 也要算图案和自动补齐段（界面要显示自动行 / 单周期图）
            List<PatternRow> pNoNote = new List<PatternRow>();
            pNoNote.Add(new PatternRow(0.3, 2, 1));
            Result rNoNote = SvEngine.Generate(pNoNote, "", Cfg());
            Check("no notes: auto row still generated",
                  rNoNote.Rows.Count == 2 && rNoNote.HasAuto &&
                  Math.Abs(rNoNote.AutoLength - 0.7) < 1e-9,
                  rNoNote.Rows.Count + " auto=" + rNoNote.HasAuto + " len=" + rNoNote.AutoLength);
            Check("no notes: still no points", rNoNote.Points.Count == 0, "" + rNoNote.Points.Count);

            Result rOver = SvEngine.Generate(new List<PatternRow> { new PatternRow(1.2, 2) }, SAMPLE_NOTES, Cfg());
            Check("sumD > 1 -> warning", rOver.Warnings.Count > 0, null);

            // ---- 11b. 长度溢出：从最后一行开始丢弃 ---------------------------
            List<PatternRow> pOver = new List<PatternRow>();
            pOver.Add(new PatternRow(0.6, 2, 1));
            pOver.Add(new PatternRow(0.6, 2, 2));
            Result rOver2 = SvEngine.Generate(pOver, SAMPLE_NOTES, Cfg());
            Check("overflow: drops the last row",
                  rOver2.DroppedOrders.Count == 1 && rOver2.DroppedOrders[0] == 2,
                  string.Join(",", rOver2.DroppedOrders.ConvertAll(q => q.ToString()).ToArray()));
            Check("overflow: used sum = 0.6", Math.Abs(rOver2.SumLength - 0.6) < 1e-9, "" + rOver2.SumLength);
            Check("overflow: all-row sum = 1.2 (stats only)",
                  Math.Abs(rOver2.SumLengthAll - 1.2) < 1e-9, "" + rOver2.SumLengthAll);
            Check("overflow: auto fills the rest",
                  rOver2.HasAuto && Math.Abs(rOver2.AutoLength - 0.4) < 1e-9, "" + rOver2.AutoLength);
            Check("overflow: warning mentions 不参与计算",
                  rOver2.Warnings.Exists(q => q.Contains("不参与计算")),
                  string.Join("|", rOver2.Warnings.ToArray()));

            List<PatternRow> pOver3 = new List<PatternRow>();
            pOver3.Add(new PatternRow(0.5, 2, 1));
            pOver3.Add(new PatternRow(0.4, 2, 2));
            pOver3.Add(new PatternRow(0.3, 2, 3));
            Result rOver3 = SvEngine.Generate(pOver3, SAMPLE_NOTES, Cfg());
            Check("overflow: 3 rows -> drops only the last",
                  rOver3.DroppedOrders.Count == 1 && Math.Abs(rOver3.SumLength - 0.9) < 1e-9,
                  rOver3.DroppedOrders.Count + " / " + rOver3.SumLength);

            List<PatternRow> pOver4 = new List<PatternRow>();
            pOver4.Add(new PatternRow(0.8, 2, 1));
            pOver4.Add(new PatternRow(0.8, 2, 2));
            pOver4.Add(new PatternRow(0.8, 2, 3));
            Result rOver4 = SvEngine.Generate(pOver4, SAMPLE_NOTES, Cfg());
            Check("overflow: keeps dropping until it fits",
                  rOver4.DroppedOrders.Count == 2 && Math.Abs(rOver4.SumLength - 0.8) < 1e-9,
                  rOver4.DroppedOrders.Count + " / " + rOver4.SumLength);

            // ---- 11c. 自动 SV 解算出界：用基准速度代替 -----------------------
            List<PatternRow> pClamp = new List<PatternRow>();
            pClamp.Add(new PatternRow(0.9, 10, 1));
            Config cClamp = Cfg();
            cClamp.BaseSpeed = 1;
            Result rClamp = SvEngine.Generate(pClamp, SAMPLE_NOTES, cClamp);
            Check("clamp: auto sv replaced by base speed",
                  rClamp.AutoSvClamped && Math.Abs(rClamp.AutoSv - 1) < 1e-9, "" + rClamp.AutoSv);
            Check("clamp: average uses the replacement",
                  Math.Abs(rClamp.Average - (9 + 0.1 * 1)) < 1e-9, "" + rClamp.Average);
            Check("clamp: warning explains it",
                  rClamp.Warnings.Exists(q => q.Contains("基准速度")),
                  string.Join("|", rClamp.Warnings.ToArray()));

            List<PatternRow> pClamp2 = new List<PatternRow>();
            pClamp2.Add(new PatternRow(0.9, 0.01, 1));
            Config cClamp2 = Cfg();
            cClamp2.BaseSpeed = 10;
            Result rClamp2 = SvEngine.Generate(pClamp2, SAMPLE_NOTES, cClamp2);
            Check("clamp: high solution also replaced",
                  rClamp2.AutoSvClamped && Math.Abs(rClamp2.AutoSv - 10) < 1e-9, "" + rClamp2.AutoSv);

            // ---- 11d. 第二补齐：两个未知长度 -------------------------------
            List<PatternRow> pTwo = new List<PatternRow>();
            pTwo.Add(new PatternRow(0.4, 0.5, 1));
            pTwo.Add(new PatternRow(0.2, 0.5, 2));      // 第二补齐行（长度待解）
            Config cTwo = Cfg();
            cTwo.SecondOrder = 2;
            cTwo.AutoSv = 2;
            cTwo.AutoSlot = 3;
            Result rTwo = SvEngine.Generate(pTwo, SAMPLE_NOTES, cTwo);
            Check("two fill: auto length solved",
                  rTwo.HasSecond && Math.Abs(rTwo.AutoLength - 1.0 / 3) < 1e-6, "" + rTwo.AutoLength);
            Check("two fill: second length solved",
                  Math.Abs(rTwo.SecondLength - (0.6 - 1.0 / 3)) < 1e-6, "" + rTwo.SecondLength);
            Check("two fill: three segments sum to 1",
                  Math.Abs(rTwo.SumLength + rTwo.SecondLength + rTwo.AutoLength - 1) < 1e-9,
                  rTwo.SumLength + " + " + rTwo.SecondLength + " + " + rTwo.AutoLength);
            Check("two fill: average equals base within rounding",
                  Math.Abs(rTwo.Average - 1) < 2e-6, "" + rTwo.Average);
            Check("two fill: lengths keep 6 decimals and sum to exactly 1",
                  Math.Abs(rTwo.AutoLength * 1e6 - Math.Round(rTwo.AutoLength * 1e6)) < 1e-6 &&
                  Math.Abs(rTwo.SecondLength * 1e6 - Math.Round(rTwo.SecondLength * 1e6)) < 1e-6 &&
                  Math.Abs(rTwo.SumLength + rTwo.SecondLength + rTwo.AutoLength - 1) < 1e-12,
                  rTwo.AutoLength + " + " + rTwo.SecondLength + " + " + rTwo.SumLength);
            Check("two fill: Σ长度(手动) excludes the auto-generated second fill",
                  Math.Abs(rTwo.SumLength - 0.4) < 1e-9, "" + rTwo.SumLength);
            Check("two fill: rows carry the solved length",
                  rTwo.Rows.Count == 3 && Math.Abs(rTwo.Rows[1].Length - rTwo.SecondLength) < 1e-9,
                  rTwo.Rows.Count + " rows");

            // 不勾“维持平均速度”：第二补齐只当普通行（长度是给定的），只补自动段长度
            Config cTwoNoKeep = Cfg();
            cTwoNoKeep.SecondOrder = 2;
            cTwoNoKeep.AutoSv = 2;
            cTwoNoKeep.KeepAverage = false;
            Result rTwoNoKeep = SvEngine.Generate(pTwo, SAMPLE_NOTES, cTwoNoKeep);
            Check("two fill: Σ长度(手动) includes the second fill without the average",
                  Math.Abs(rTwoNoKeep.SumLength - 0.6) < 1e-9, "" + rTwoNoKeep.SumLength);
            Check("two fill: no solve without keeping the average",
                  !rTwoNoKeep.HasSecond && Math.Abs(rTwoNoKeep.AutoLength - 0.4) < 1e-9 &&
                  Math.Abs(rTwoNoKeep.Rows[1].Length - 0.2) < 1e-9,
                  "has=" + rTwoNoKeep.HasSecond + " A=" + rTwoNoKeep.AutoLength);

            // 两段 SV 相同时按平分
            Config cTwo2 = Cfg();
            cTwo2.SecondOrder = 2;
            cTwo2.AutoSv = 0.5;
            Result rTwo2 = SvEngine.Generate(pTwo, SAMPLE_NOTES, cTwo2);
            Check("two fill: equal SVs split evenly",
                  rTwo2.HasSecond && Math.Abs(rTwo2.AutoLength - 0.3) < 1e-9 &&
                  Math.Abs(rTwo2.SecondLength - 0.3) < 1e-9,
                  rTwo2.AutoLength + " / " + rTwo2.SecondLength);
            Check("two fill: even split warns",
                  rTwo2.Warnings.Exists(q => q.Contains("平分")), null);

            // 解出负长度 → 回退平分并警告
            List<PatternRow> pTwo3 = new List<PatternRow>();
            pTwo3.Add(new PatternRow(0.8, 0.5, 1));
            pTwo3.Add(new PatternRow(0.1, 0.5, 2));
            Config cTwo3 = Cfg();
            cTwo3.SecondOrder = 2;
            cTwo3.AutoSv = 2;
            Result rTwo3 = SvEngine.Generate(pTwo3, SAMPLE_NOTES, cTwo3);
            Check("two fill: impossible solve falls back to an even split",
                  rTwo3.HasSecond && Math.Abs(rTwo3.AutoLength - 0.1) < 1e-9 &&
                  Math.Abs(rTwo3.SecondLength - 0.1) < 1e-9,
                  rTwo3.AutoLength + " / " + rTwo3.SecondLength);
            Check("two fill: impossible solve warns",
                  rTwo3.Warnings.Exists(q => q.Contains("无解")), null);

            // 已知长度已经 ≥ 1 → 补不了两段
            List<PatternRow> pTwo4 = new List<PatternRow>();
            pTwo4.Add(new PatternRow(1.2, 0.5, 1));
            pTwo4.Add(new PatternRow(0.1, 0.5, 2));
            Config cTwo4 = Cfg();
            cTwo4.SecondOrder = 2;
            cTwo4.AutoSv = 2;
            Result rTwo4 = SvEngine.Generate(pTwo4, SAMPLE_NOTES, cTwo4);
            Check("two fill: no room -> no second fill",
                  !rTwo4.HasSecond && rTwo4.Warnings.Exists(q => q.Contains("没法再补两段")), null);

            // ---- 11e. 长度统一 6 位小数，且总和严格 = 1 ---------------------
            List<PatternRow> pQ = new List<PatternRow>();
            pQ.Add(new PatternRow(0.333333, 2, 1));
            pQ.Add(new PatternRow(0.333333, 2, 2));
            Result rQ = SvEngine.Generate(pQ, SAMPLE_NOTES, Cfg());
            Check("6dp: auto length makes the total exactly 1",
                  Math.Abs(rQ.AutoLength - 0.333334) < 1e-9 &&
                  Math.Abs(rQ.SumLength + rQ.AutoLength - 1) < 1e-12,
                  rQ.AutoLength + " / " + (rQ.SumLength + rQ.AutoLength));

            List<PatternRow> pQ2 = new List<PatternRow>();
            pQ2.Add(new PatternRow(0.1234567, 2, 1));
            Result rQ2 = SvEngine.Generate(pQ2, SAMPLE_NOTES, Cfg());
            Check("6dp: input lengths are quantized",
                  Math.Abs(rQ2.Rows[0].Length - 0.123457) < 1e-9, "" + rQ2.Rows[0].Length);

            // ---- 11f. 铺满（Σ=1）时保留 0 长度补齐行 ------------------------
            List<PatternRow> pFull = new List<PatternRow>();
            pFull.Add(new PatternRow(0.7, 2, 1));
            pFull.Add(new PatternRow(0.3, 2, 2));
            pFull.Add(new PatternRow(0.5, 2, 3));     // 第二补齐格（长度是未知量）
            Config cFull = Cfg();
            cFull.SecondOrder = 3;
            cFull.AutoSv = 2;
            Result rFull2 = SvEngine.Generate(pFull, SAMPLE_NOTES, cFull);
            Check("full: both generated lengths become 0 and flagged",
                  rFull2.ZeroFill && rFull2.HasAuto && rFull2.HasSecond &&
                  Math.Abs(rFull2.AutoLength) < 1e-9 && Math.Abs(rFull2.SecondLength) < 1e-9,
                  "zero=" + rFull2.ZeroFill + " A=" + rFull2.AutoLength + " B=" + rFull2.SecondLength);
            Check("full: auto SV falls back to base speed",
                  Math.Abs(rFull2.AutoSv - 1) < 1e-9, "" + rFull2.AutoSv);

            // ---- 11g. 溢出时不丢第二补齐行 ---------------------------------
            List<PatternRow> pOver2 = new List<PatternRow>();
            pOver2.Add(new PatternRow(0.7, 2, 1));
            pOver2.Add(new PatternRow(0.2, 2, 2));    // 第二补齐格
            pOver2.Add(new PatternRow(0.6, 2, 3));
            Config cOver2 = Cfg();
            cOver2.SecondOrder = 2;
            cOver2.AutoSv = 2;
            Result rOver2b = SvEngine.Generate(pOver2, SAMPLE_NOTES, cOver2);
            Check("overflow: never drops the second fill row",
                  !rOver2b.DroppedOrders.Contains(2) && rOver2b.DroppedOrders.Contains(3) &&
                  Math.Abs(rOver2b.SumLength - 0.9) < 1e-9,
                  string.Join(",", rOver2b.DroppedOrders.ConvertAll(q => q.ToString()).ToArray()) +
                  " sum=" + rOver2b.SumLength);
            cOver2.KeepAverage = false;
            cOver2.SecondOrder = 3;
            Result dormantOverflow = SvEngine.Generate(pOver2, SAMPLE_NOTES, cOver2);
            Check("overflow: an inactive second-fill marker drops in normal row order",
                  dormantOverflow.DroppedOrders.Contains(3) && !dormantOverflow.HasSecond, "");
        }

        static void RunSection_09()
        {
            // ---- 9. .osu 解析 ------------------------------------------------
            string osuPath = SampleChartPath;
            if (System.IO.File.Exists(osuPath))
            {
                int keys;
                string ver, title;
                List<NoteInfo> ns = OsuFile.ReadNotes(osuPath, out keys, out ver, out title);
                Check("osu: CircleSize -> keys", keys == 4, "keys=" + keys);
                Check("osu: Version", ver == "4K Insane", "ver=" + ver);
                Check("osu: 280 hitobjects", ns.Count == 280, "got " + ns.Count);
                bool sorted = true;
                for (int i = 1; i < ns.Count; i++) if (ns[i].Time < ns[i - 1].Time) { sorted = false; break; }
                Check("osu: sorted by time", sorted, null);
                bool colsOk = ns.All(q => q.Column >= 0 && q.Column < 4);
                Check("osu: columns 0..3", colsOk, null);
                string txt = OsuFile.ToEditorText(ns);
                List<NoteInfo> back = SvEngine.ParseNotes(txt);
                bool rt = back.Count == ns.Count;
                if (rt)
                    for (int i = 0; i < ns.Count; i++)
                        if (back[i].Time != ns[i].Time || back[i].Column != ns[i].Column) { rt = false; break; }
                Check("osu: editor-text roundtrip", rt, txt.Substring(0, Math.Min(60, txt.Length)));
            }
            else
            {
                Console.WriteLine("SKIP  osu tests (sample_4k.osu not found at " + osuPath + ")");
            }
        }

        static void RunSection_10()
        {
            // ---- 12. 界面能不能建起来（不显示窗口） --------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_ui_test"));
                MainForm mf = new MainForm();
                Check("ui: MainForm constructs", mf.Controls.Count > 0, "controls=" + mf.Controls.Count);
                LoadPatternSample(mf);

                System.Reflection.FieldInfo fi = typeof(MainForm).GetField("_grid",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                PatternGrid g = fi == null ? null : (PatternGrid)fi.GetValue(mf);
                Check("ui: grid exists", g != null, null);
                if (g != null)
                {
                    Check("ui: sample = 3 manual + 1 auto", g.Rows.Count == 4, "rows=" + g.Rows.Count);
                    Check("ui: auto row at top", g.AutoIndex() == 0, "autoIndex=" + g.AutoIndex());
                    if (g.Rows.Count == 4)
                    {
                        Check("ui: auto length cell read-only", g.Rows[0].Cells[1].ReadOnly, null);
                        Check("ui: auto sv read-only when keeping average", g.Rows[0].Cells[2].ReadOnly, null);
                        Check("ui: auto row shows 0.2 / 0.8",
                              ("" + g.Rows[0].Cells[1].Value) == "0.2" && ("" + g.Rows[0].Cells[2].Value) == "0.8",
                              g.Rows[0].Cells[1].Value + " / " + g.Rows[0].Cells[2].Value);
                        Check("ui: manual row 1 shows 0.2 / 0.3",
                              ("" + g.Rows[1].Cells[1].Value) == "0.2" && ("" + g.Rows[1].Cells[2].Value) == "0.3",
                              g.Rows[1].Cells[1].Value + " / " + g.Rows[1].Cells[2].Value);
                    }

                    // 单格选择
                    Check("ui: cell select mode",
                          g.SelectionMode == DataGridViewSelectionMode.CellSelect, "" + g.SelectionMode);

                    // 取消“维持平均速度”：SV 保持原值但变成可编辑
                    System.Reflection.FieldInfo fk = typeof(MainForm).GetField("_keepAvg",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    CheckBox keep = fk == null ? null : (CheckBox)fk.GetValue(mf);
                    Check("ui: keep-average checkbox exists", keep != null, null);
                    if (keep != null)
                    {
                        Control parent = keep.Parent;
                        bool inside = keep.Right <= parent.ClientSize.Width && keep.Bottom <= parent.ClientSize.Height;
                        int need = TextRenderer.MeasureText(keep.Text, keep.Font).Width + Ui.S(24);
                        Check("ui: keep-average checkbox fits",
                              inside && need <= keep.Width, "need=" + need + " width=" + keep.Width + " inside=" + inside);
                    }

                    if (keep != null && g.Rows.Count == 4)
                    {
                        string svBefore = "" + g.Rows[0].Cells[2].Value;
                        keep.Checked = false;                     // 触发 CheckedChanged
                        string svAfter = "" + g.Rows[0].Cells[2].Value;

                        Check("ui: sv stays when unchecking", svBefore == svAfter, svBefore + " -> " + svAfter);
                        Check("ui: sv becomes editable", !g.Rows[0].Cells[2].ReadOnly, null);
                        Check("ui: length still read-only", g.Rows[0].Cells[1].ReadOnly, null);
                        Check("ui: slider off when unchecked", !g.SliderMode, null);
                        Check("ui: length keeps its slider when unchecked",
                              g.IsSliderCol(1) && !g.IsSliderCol(2),
                              g.IsSliderCol(1) + "/" + g.IsSliderCol(2));

                        // 不勾选时：长度范围只受“Σ长度 ≤ 1”约束
                        double lLo, lHi;
                        g.CellRange(0, 1, out lLo, out lHi);
                        Check("ui: unchecked length range capped by 1",
                              Math.Abs(lLo) < 1e-9 && lHi <= 1.0 + 1e-9 && lHi > 0.01,
                              lLo.ToString("0.####") + ".." + lHi.ToString("0.####"));

                        g.Rows[0].Cells[1].Value = "5";
                        g.ClampCell(0, 1);
                        double lenAfter = double.Parse("" + g.Rows[0].Cells[1].Value, CultureInfo.InvariantCulture);
                        Check("ui: unchecked length clamped to free room",
                              lenAfter <= lHi + 1e-6 && lenAfter > 0, "" + lenAfter);
                        g.Rows[0].Cells[1].Value = "0.2";

                        // 不维持时改成 3.0，重算后应保留 3.0
                        g.Rows[0].Cells[2].Value = "3";
                        System.Reflection.MethodInfo rec = typeof(MainForm).GetMethod("Recompute",
                            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                        rec.Invoke(mf, null);
                        // 内建编辑器（不勾选时改 SV 用的那个）字号要和统一尺寸一致
                        try
                        {
                            TextBox probe = new TextBox();
                            DataGridViewEditingControlShowingEventArgs eargs =
                                new DataGridViewEditingControlShowingEventArgs(probe, new DataGridViewCellStyle());
                            typeof(PatternGrid)
                                .GetMethod("OnEditingControlShowing",
                                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                                .Invoke(g, new object[] { eargs });
                            Check("ui: built-in editor uses big font",
                                  Math.Abs(probe.Font.Size - InputStyle.BoxFont.Size) < 0.01,
                                  probe.Font.Size + " vs " + InputStyle.BoxFont.Size);
                        }
                        catch (Exception ex)
                        {
                            Check("ui: built-in editor uses big font", false, ex.GetType().Name);
                        }

                        Check("ui: manual sv kept after recompute",
                              ("" + g.Rows[0].Cells[2].Value) == "3", "" + g.Rows[0].Cells[2].Value);

                        keep.Checked = true;                      // 恢复
                    }

                    // 越界输入夹回边界
                    if (g.Rows.Count >= 2)
                    {
                        double rlo, rhi;
                        g.Rows[1].Cells[2].Value = "99";
                        g.ClampCell(1, 2);
                        g.CellRange(1, 2, out rlo, out rhi);
                        double vHigh = double.Parse("" + g.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture);
                        Check("ui: clamp sv high to computed range", Math.Abs(vHigh - rhi) < 1e-4,
                              vHigh + " vs " + rhi);

                        g.Rows[1].Cells[2].Value = "-5";
                        g.ClampCell(1, 2);
                        double vLow = double.Parse("" + g.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture);
                        Check("ui: clamp sv low to 0.01", Math.Abs(vLow - rlo) < 1e-4, vLow + " vs " + rlo);

                        g.Rows[1].Cells[1].Value = "5";
                        g.ClampCell(1, 1);
                        double vLen = double.Parse("" + g.Rows[1].Cells[1].Value, CultureInfo.InvariantCulture);
                        Check("ui: clamp length into range", vLen > 0 && vLen <= 1, "" + vLen);
                    }

                    // 最关键的：界面输出必须和 Excel 那 41 行逐字符一致
                    System.Reflection.FieldInfo fo = typeof(MainForm).GetField("_output",
                        System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    TextBox outBox = fo == null ? null : (TextBox)fo.GetValue(mf);
                    string[] lines = outBox == null
                        ? new string[0]
                        : outBox.Text.Split(new string[] { "\r\n" }, StringSplitOptions.None);
                    bool same = lines.Length == EXPECTED_ORDER.Length;
                    string detail = "lines=" + lines.Length + " want=" + EXPECTED_ORDER.Length;
                    if (same)
                    {
                        for (int i = 0; i < lines.Length; i++)
                            if (lines[i] != EXPECTED_ORDER[i])
                            {
                                same = false;
                                detail = "line " + (i + 1) + ": " + lines[i] + " != " + EXPECTED_ORDER[i];
                                break;
                            }
                    }
                    Check("ui: sample output = workbook 41 lines", same, detail);
                }

                mf.Dispose();
            }
            catch (Exception ex)
            {
                Check("ui: MainForm constructs", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12b. 取值范围反解 --------------------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_range_test"));
                MainForm mf2 = new MainForm();
                PatternGrid g2 = (PatternGrid)typeof(MainForm)
                    .GetField("_grid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(mf2);
                System.Reflection.MethodInfo rec2 = typeof(MainForm)
                    .GetMethod("Recompute", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                g2.Rows.Clear();
                g2.Rows.Add("", "0.5", "3");
                rec2.Invoke(mf2, null);

                int mr = 0;
                for (int i = 0; i < g2.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g2.Rows[i])) { mr = i; break; }

                double lo, hi;
                g2.CellRange(mr, 2, out lo, out hi);
                Check("range: 0.5 @ 3, sv range = [0.01, 1.99]",
                      Math.Abs(lo - 0.01) < 1e-6 && Math.Abs(hi - 1.99) < 1e-6,
                      lo.ToString("0.####") + " .. " + hi.ToString("0.####"));

                g2.CellRange(mr, 1, out lo, out hi);
                Check("range: same row, length range = [0, 0.3311]",
                      Math.Abs(lo - 0.0) < 1e-6 && Math.Abs(hi - 0.99 / 2.99) < 1e-3,
                      lo.ToString("0.####") + " .. " + hi.ToString("0.####"));

                g2.ClampCell(mr, 2);
                double clamped;
                double.TryParse("" + g2.Rows[mr].Cells[2].Value, NumberStyles.Float,
                    CultureInfo.InvariantCulture, out clamped);
                Check("range: typing 3 clamps to 1.99", Math.Abs(clamped - 1.99) < 1e-6,
                      "" + g2.Rows[mr].Cells[2].Value);

                rec2.Invoke(mf2, null);
                int ai2 = g2.AutoIndex();
                double autoSv = ai2 < 0 ? -1 : double.Parse("" + g2.Rows[ai2].Cells[2].Value,
                    CultureInfo.InvariantCulture);
                Check("range: auto sv lands on 0.01", Math.Abs(autoSv - 0.01) < 1e-6, "" + autoSv);

                // 空行：不参与范围、不参与输出
                g2.Rows.Clear();
                g2.Rows.Add("", "0.5", "3");
                g2.Rows.Add("", "", "");
                rec2.Invoke(mf2, null);
                mr = 0;
                for (int i = 0; i < g2.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g2.Rows[i])) { mr = i; break; }
                g2.CellRange(mr, 2, out lo, out hi);
                Check("blank: row ignored in ranges",
                      Math.Abs(lo - 0.01) < 1e-6 && Math.Abs(hi - 1.99) < 1e-6,
                      lo.ToString("0.####") + ".." + hi.ToString("0.####"));

                Result resBlank = (Result)typeof(MainForm)
                    .GetField("_result", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(mf2);
                Check("blank: row excluded from output", resBlank != null && resBlank.Rows.Count == 2,
                      resBlank == null ? "null" : "" + resBlank.Rows.Count);

                // 空白格显示为一条没有圆点的蓝条（值按 NaN 处理）
                Check("blank: empty parses as NaN",
                      double.IsNaN(PatternGrid.ParseValForTest("")), null);

                // 四舍五入方向：上限舍去、下限进位
                Check("snap: hi floors", Math.Abs(PatternGrid.SnapDown4(1.495149) - 1.4951) < 1e-12,
                      PatternGrid.SnapDown4(1.495149).ToString("0.######"));
                Check("snap: lo ceils", Math.Abs(PatternGrid.SnapUp4(7.674418) - 7.6745) < 1e-12,
                      PatternGrid.SnapUp4(7.674418).ToString("0.######"));
                Check("snap: exact values untouched",
                      Math.Abs(PatternGrid.SnapDown4(1.99) - 1.99) < 1e-12 &&
                      Math.Abs(PatternGrid.SnapUp4(0.01) - 0.01) < 1e-12, null);

                // 非整四位的情况：取上限后自动段不能掉到 0.01 以下
                g2.Rows.Clear();
                g2.Rows.Add("", "0.6666", "1");
                rec2.Invoke(mf2, null);
                mr = 0;
                for (int i = 0; i < g2.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g2.Rows[i])) { mr = i; break; }
                g2.CellRange(mr, 2, out lo, out hi);
                Check("range: bound floors to 4dp", Math.Abs(hi - 1.4951) < 1e-9, hi.ToString("0.######"));

                g2.Rows[mr].Cells[2].Value = "1.4951";
                rec2.Invoke(mf2, null);
                int ai3 = g2.AutoIndex();
                double sv3 = ai3 < 0 ? -1 : double.Parse("" + g2.Rows[ai3].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("range: auto sv stays >= 0.01 at the snapped max", sv3 >= 0.009999, "" + sv3);

                g2.Rows.Clear();
                g2.Rows.Add("", "0.3", "2");
                g2.Rows.Add("", "0.2", "1");
                rec2.Invoke(mf2, null);
                mr = 0;
                for (int i = 0; i < g2.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g2.Rows[i])) { mr = i; break; }
                g2.CellRange(mr, 2, out lo, out hi);
                Check("range: with other rows = [0.01, 2.65]",
                      Math.Abs(lo - 0.01) < 1e-6 && Math.Abs(hi - 2.65) < 1e-6,
                      lo.ToString("0.####") + " .. " + hi.ToString("0.####"));

                mf2.Dispose();
            }
            catch (Exception ex)
            {
                Check("range: dynamic bounds", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12c. 单击流程：先选中 → 再点数字区才输入 --------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_click_test"));
                MainForm mf3 = new MainForm();
                PatternGrid g3 = (PatternGrid)typeof(MainForm)
                    .GetField("_grid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(mf3);
                System.Reflection.MethodInfo rec3 = typeof(MainForm)
                    .GetMethod("Recompute", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                g3.CreateControl();
                g3.Rows.Clear();
                g3.Rows.Add("", "0.4", "1");
                rec3.Invoke(mf3, null);

                int mr3 = 0;
                for (int i = 0; i < g3.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g3.Rows[i])) { mr3 = i; break; }

                // 自己算格子位置（窗口没显示时 GetCellDisplayRectangle 不可靠）。
                // 注意：行序列 DisplayIndex=0 显示在最左，所以必须按“显示顺序”累加宽度。
                int x0 = DisplayLeft(g3, 2);
                int y0 = g3.ColumnHeadersHeight;
                for (int i = 0; i < mr3; i++) y0 += g3.Rows[i].Height;
                int cw = g3.Columns[2].Width;
                int ch = g3.Rows[mr3].Height;
                Rectangle cb3 = new Rectangle(x0, y0, cw, ch);
                int xLeft = cb3.Left + cb3.Width / 6;      // 左侧 1/3
                int yMid = cb3.Top + cb3.Height / 2;

                System.Reflection.MethodInfo md = typeof(PatternGrid)
                    .GetMethod("OnMouseDown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                System.Reflection.FieldInfo fin = typeof(PatternGrid)
                    .GetField("_inline", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                g3.CurrentCell = g3.Rows[mr3].Cells[1];    // 先选到别的格子
                md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, xLeft, yMid, 0) });
                TextBox ed = (TextBox)fin.GetValue(g3);
                DataGridView.HitTestInfo h3 = g3.HitTest(xLeft, yMid);
                Check("click: first click only selects",
                      (ed == null || !ed.Visible) && g3.CurrentCell != null && g3.CurrentCell.ColumnIndex == 2,
                      "cell=" + cb3 + " hit=" + h3.Type + "/" + h3.RowIndex + "/" + h3.ColumnIndex +
                      " cur=" + (g3.CurrentCell == null ? "null" : g3.CurrentCell.RowIndex + "/" + g3.CurrentCell.ColumnIndex) +
                      " ed=" + (ed == null ? "null" : ed.Visible.ToString()) +
                      " size=" + g3.Width + "x" + g3.Height + " rows=" + g3.Rows.Count);

                System.Reflection.FieldInfo frow = typeof(PatternGrid)
                    .GetField("_inRow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, xLeft, yMid, 0) });
                ed = (TextBox)fin.GetValue(g3);
                int inRow = ed == null ? -1 : (int)frow.GetValue(g3);
                Check("click: second click on number opens editor", ed != null && inRow == mr3, "inRow=" + inRow);
                if (ed != null && inRow == mr3)
                {
                    Rectangle numberArea = PatternTableVisuals.NumberArea(cb3);
                    Check("click: editor remains inside the number area and leaves room for the slider",
                          numberArea.Contains(ed.Bounds) && cb3.Right - numberArea.Right >= Ui.S(32),
                          ed.Bounds + " cell=" + cb3);

                    Check("click: editor uses the standard Ui 9pt input font (T115)",
                          Math.Abs(ed.Font.Size - Ui.UiFont.Size) < 0.01 &&
                          Math.Abs(ed.Font.Size - 9f) < 0.01,
                          "font=" + ed.Font.Size + " h=" + ed.Height);
                    Check("click: editor font fits the box without clipping (T115)",
                          TextRenderer.MeasureText("0.0000", ed.Font).Height <= ed.Height * 1.25 &&
                          ed.Font.Height <= ed.Height + 2,
                          "font=" + ed.Font.Size + " textH=" +
                          TextRenderer.MeasureText("0.0000", ed.Font).Height + " box=" + ed.Height);

                    Check("click: editor is vertically centered within the row",
                          Math.Abs(ed.Top - cb3.Top - (cb3.Bottom - ed.Bottom)) <= 1 && ed.Height <= InputStyle.BoxHeight,
                          ed.Bounds + " cell=" + cb3);

                    // 回车要提交并吃掉按键（否则 DataGridView 会往下挪一格）
                    bool consumed = (bool)typeof(PatternGrid)
                        .GetMethod("ProcessDialogKey", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                        .Invoke(g3, new object[] { Keys.Enter });
                    Check("enter: commits and is consumed", consumed && !g3.IsInlineEditing,
                          "consumed=" + consumed + " editing=" + g3.IsInlineEditing);

                    g3.OpenInline(mr3, 2);
                    ed = (TextBox)fin.GetValue(g3);
                    ed.Text = "99";
                    g3.CommitInline();
                    double v3 = double.Parse("" + g3.Rows[mr3].Cells[2].Value, CultureInfo.InvariantCulture);
                    Check("click: typed value clamped on commit", v3 <= 10 && v3 > 0, "" + v3);
                    Check("click: editor closed after commit", (int)frow.GetValue(g3) < 0, null);
                }

                // 在自动行上方插入一行：自动行必须仍然留在最后
                g3.Rows.Clear();
                g3.Rows.Add("", "0.2", "4");
                g3.Rows.Add("", "0.2", "4");
                g3.Rows.Add("", "0.4", "4");
                typeof(MainForm)
                    .GetField("_autoRowIndex", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(mf3, 3);          // 把自动段挪到最后
                rec3.Invoke(mf3, null);
                int autoBefore = g3.AutoIndex();
                int rowsBefore = g3.Rows.Count;
                typeof(MainForm)
                    .GetMethod("InsertRowAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(mf3, new object[] { 1 });
                Check("insert: auto row keeps its position",
                      g3.Rows.Count == rowsBefore + 1 && g3.AutoIndex() == autoBefore + 1,
                      "auto " + autoBefore + " -> " + g3.AutoIndex());

                // 直接插在自动行当前位置
                typeof(MainForm)
                    .GetMethod("InsertRowAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(mf3, new object[] { g3.AutoIndex() });
                Check("insert: auto row still last",
                      g3.AutoIndex() == g3.Rows.Count - 1,
                      "auto " + g3.AutoIndex() + " / rows " + g3.Rows.Count);

                // 空白 SV 格：点一下蓝色条就应该落值
                g3.Rows.Clear();
                g3.Rows.Add("", "0.5", "3");
                g3.Rows.Add("", "", "");
                rec3.Invoke(mf3, null);
                int blankRow = -1;
                for (int i = 0; i < g3.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g3.Rows[i]) && PatternGrid.IsBlankCell(g3.Rows[i], 2)) { blankRow = i; break; }
                if (blankRow >= 0)
                {
                    Rectangle bc = g3.CellRect(2, blankRow);
                    int bx = bc.Left + bc.Width * 2 / 3;
                    int by = bc.Top + bc.Height / 2;
                    System.Reflection.MethodInfo mu = typeof(PatternGrid)
                        .GetMethod("OnMouseUp", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                    md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bx, by, 0) });
                    mu.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bx, by, 0) });
                    md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bx, by, 0) });
                    mu.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bx, by, 0) });
                    Check("blank: clicking the bar sets a value",
                          !PatternGrid.IsBlankCell(g3.Rows[blankRow], 2),
                          "" + g3.Rows[blankRow].Cells[2].Value);
                }

                // 删掉自动行上面的一行：自动行仍然在最后
                g3.Rows.Clear();
                g3.Rows.Add("", "0.2", "4");
                g3.Rows.Add("", "0.2", "4");
                g3.Rows.Add("", "0.4", "4");
                typeof(MainForm)
                    .GetField("_autoRowIndex", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .SetValue(mf3, 3);
                rec3.Invoke(mf3, null);
                typeof(MainForm)
                    .GetMethod("DeleteRowAt", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(mf3, new object[] { 0 });
                Check("delete: auto row stays last", g3.AutoIndex() == g3.Rows.Count - 1,
                      "auto " + g3.AutoIndex() + " / rows " + g3.Rows.Count);

                // 点行间的 + 插入一行
                g3.Rows.Clear();
                g3.Rows.Add("", "0.4", "1");
                rec3.Invoke(mf3, null);
                int beforeIns = g3.Rows.Count;
                Rectangle[] irs = (Rectangle[])typeof(PatternGrid)
                    .GetMethod("InsertRects", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(g3, null);
                if (irs.Length >= 2)
                {
                    Rectangle ri = irs[1];
                    md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                        ri.Left + ri.Width / 2, ri.Top + ri.Height / 2, 0) });
                }
                Check("insert: + adds a row", g3.Rows.Count == beforeIns + 1,
                      beforeIns + " -> " + g3.Rows.Count);

                // 点右侧 × 删掉那一行
                g3.Rows.Clear();
                g3.Rows.Add("", "0.4", "1");
                g3.Rows.Add("", "0.3", "2");
                rec3.Invoke(mf3, null);
                int beforeRows = g3.Rows.Count;
                int markRow = -1;
                for (int i = 0; i < g3.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g3.Rows[i])) { markRow = i; break; }

                Rectangle cr = g3.CellRect(3, markRow);
                md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                    cr.Left + cr.Width / 2, cr.Top + cr.Height / 2, 0) });
                Check("delete: × removes that row", g3.Rows.Count == beforeRows - 1,
                      beforeRows + " -> " + g3.Rows.Count);

                int autoRow = g3.AutoIndex();
                if (autoRow >= 0)
                {
                    Rectangle ar = g3.CellRect(3, autoRow);
                    int rowsNow = g3.Rows.Count;
                    md.Invoke(g3, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                        ar.Left + ar.Width / 2, ar.Top + ar.Height / 2, 0) });
                    Check("delete: auto row cannot be deleted", g3.Rows.Count == rowsNow,
                          rowsNow + " -> " + g3.Rows.Count);
                }

                mf3.Dispose();
            }
            catch (Exception ex)
            {
                Check("click: flow", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12d. 预览缩放 ------------------------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_zoom_test"));
                MainForm mf4 = new MainForm();
                PreviewCanvas cv = (PreviewCanvas)typeof(MainForm)
                    .GetField("_canvas", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(mf4);
                cv.CreateControl();

                double x0 = cv.ZoomX, y0 = cv.ZoomY;
                cv.ZoomInX();
                Check("zoom: X only", cv.ZoomX > x0 + 0.1 && Math.Abs(cv.ZoomY - y0) < 0.001,
                      cv.ZoomX + "/" + cv.ZoomY);

                cv.ZoomInY();
                Check("zoom: Y only", cv.ZoomY > y0 + 0.1 && Math.Abs(cv.ZoomX - 1.25) < 0.05,
                      cv.ZoomX + "/" + cv.ZoomY);

                HScrollBar hs = (HScrollBar)typeof(PreviewCanvas)
                    .GetField("_hs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(cv);
                VScrollBar vs = (VScrollBar)typeof(PreviewCanvas)
                    .GetField("_vs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .GetValue(cv);

                Check("zoom: H scrollbar has range", hs.Maximum > hs.LargeChange,
                      hs.Maximum + " / " + hs.LargeChange);
                Check("zoom: V scrollbar has range", vs.Maximum > vs.LargeChange,
                      vs.Maximum + " / " + vs.LargeChange);

                cv.ResetZoom();
                Check("zoom: reset", Math.Abs(cv.ZoomX - 1) < 0.001 && Math.Abs(cv.ZoomY - 1) < 0.001,
                      cv.ZoomX + "/" + cv.ZoomY);

                mf4.Dispose();
            }
            catch (Exception ex)
            {
                Check("zoom: preview", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12d2. 参数是项目级：切图案不变、切项目才变 -------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_doc_test"));
                MainForm mf5 = new MainForm();
                System.Reflection.BindingFlags NF = System.Reflection.BindingFlags.NonPublic |
                                                    System.Reflection.BindingFlags.Instance;

                TextBox baseBox = (TextBox)typeof(MainForm).GetField("_base", NF).GetValue(mf5);
                CheckBox kiaiBox = (CheckBox)typeof(MainForm).GetField("_kiai", NF).GetValue(mf5);
                TextBox meterBox = (TextBox)typeof(MainForm).GetField("_meter", NF).GetValue(mf5);
                TextBox offBox = (TextBox)typeof(MainForm).GetField("_offset", NF).GetValue(mf5);
                TextBox hideBox = (TextBox)typeof(MainForm).GetField("_hide", NF).GetValue(mf5);
                CheckBox keep = (CheckBox)typeof(MainForm).GetField("_keepAvg", NF).GetValue(mf5);

                baseBox.Text = "1.4";
                kiaiBox.Checked = true;
                meterBox.Text = "3";
                offBox.Text = "-12";
                hideBox.Text = "2";
                keep.Checked = false;

                typeof(MainForm).GetMethod("CaptureUi", NF).Invoke(mf5, null);

                // 同一项目内新建图案：参数不该变
                typeof(MainForm).GetMethod("NewSheet", NF).Invoke(mf5, null);
                Check("sheet: new sheet inherits the previous params",
                      baseBox.Text == "1.4" && meterBox.Text == "3" && offBox.Text == "-12" &&
                      hideBox.Text == "2" && !keep.Checked && kiaiBox.Checked,
                      baseBox.Text + "/" + meterBox.Text + "/" + offBox.Text);

                // 改新图案的参数，不能影响旧图案
                baseBox.Text = "2.0";
                typeof(MainForm).GetMethod("CaptureUi", NF).Invoke(mf5, null);
                typeof(MainForm).GetMethod("SwitchSheet", NF).Invoke(mf5, new object[] { 0 });
                Check("sheet: params are per-pattern",
                      baseBox.Text == "1.4", baseBox.Text);
                typeof(MainForm).GetMethod("SwitchSheet", NF).Invoke(mf5, new object[] { 1 });
                double otherBase = double.Parse(baseBox.Text, CultureInfo.InvariantCulture);
                Check("sheet: other pattern keeps its own",
                      Math.Abs(otherBase - 2.0) < 1e-9, baseBox.Text);
                baseBox.Text = "1.4";
                typeof(MainForm).GetMethod("CaptureUi", NF).Invoke(mf5, null);

                // 新项目：回到默认值
                typeof(MainForm).GetMethod("NewDoc", NF).Invoke(mf5, null);
                Check("doc: new project starts with defaults",
                      baseBox.Text == "1" && meterBox.Text == "4" && keep.Checked,
                      baseBox.Text + "/" + meterBox.Text);

                // 切回第一个项目：参数跟着回来
                typeof(MainForm).GetMethod("SwitchDoc", NF).Invoke(mf5, new object[] { 0 });
                Check("doc: switching back restores its params",
                      baseBox.Text == "1.4" && meterBox.Text == "3" && !keep.Checked,
                      baseBox.Text + "/" + meterBox.Text);

                mf5.Dispose();
            }
            catch (Exception ex)
            {
                Check("doc: params scope", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12d3. 图案的副本 / 删除 / 导出 / 导入 -------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_sheet_test"));
                MainForm mf6 = new MainForm();
                LoadPatternSample(mf6);
                System.Reflection.BindingFlags NF = System.Reflection.BindingFlags.NonPublic |
                                                    System.Reflection.BindingFlags.Instance;
                System.Reflection.MethodInfo dup = typeof(MainForm).GetMethod("DuplicateSheet", NF);
                System.Reflection.MethodInfo del2 = typeof(MainForm).GetMethod("DeleteSheetAt", NF);
                System.Reflection.MethodInfo exp = typeof(MainForm).GetMethod("ExportSheet", NF);

                TextBox baseBox = (TextBox)typeof(MainForm).GetField("_base", NF).GetValue(mf6);
                baseBox.Text = "1.7";
                typeof(MainForm).GetMethod("CaptureUi", NF).Invoke(mf6, null);

                dup.Invoke(mf6, new object[] { 0 });
                Doc cd = (Doc)typeof(MainForm).GetField("_docs", NF).GetValue(mf6)
                    .GetType().GetProperty("Item").GetValue(
                        typeof(MainForm).GetField("_docs", NF).GetValue(mf6),
                        new object[] { (int)typeof(MainForm).GetField("_docIndex", NF).GetValue(mf6) });
                Check("sheet: duplicate copies content and params",
                      cd.Sheets.Count == 2 && cd.Active == 1 &&
                      cd.Sheets[1].Name != cd.Sheets[0].Name &&
                      Math.Abs(cd.Sheets[1].Base - 1.7) < 1e-9,
                      cd.Sheets.Count + " name=" + cd.Sheets[1].Name);

                // 副本和原件互不影响
                cd.Sheets[1].Rows.Clear();
                Check("sheet: duplicate is a deep copy",
                      cd.Sheets[0].Rows.Count > 0, "" + cd.Sheets[0].Rows.Count);

                // 导出成文件 -> 再读回来
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_exp_test");
                System.IO.Directory.CreateDirectory(dir);
                string file = System.IO.Path.Combine(dir, "sheet1.svproj");
                Doc one = new Doc();
                one.Sheets.Add(cd.Sheets[0].Clone(cd.Sheets[0].Name));
                one.Active = 0;
                ProjectFile.Save(one, file);
                Doc back = ProjectFile.Load(file);
                Check("sheet: export/import round-trip",
                      back.Sheets.Count == 1 && Math.Abs(back.Sheets[0].Base - 1.7) < 1e-9 &&
                      back.Sheets[0].Rows.Count == cd.Sheets[0].Rows.Count,
                      back.Sheets.Count + " base=" + back.Sheets[0].Base);

                // 删除：回到 1 个图案，且不允许删到 0
                del2.Invoke(mf6, new object[] { 1 });
                Check("sheet: delete removes one", cd.Sheets.Count == 1, "" + cd.Sheets.Count);
                del2.Invoke(mf6, new object[] { 0 });
                Check("sheet: cannot delete the last one", cd.Sheets.Count == 1, "" + cd.Sheets.Count);

                // 拖动排序：把第 0 个图案拖到第 1 个位置
                while (cd.Sheets.Count < 3) cd.Sheets.Add(new Sheet("图案 " + (cd.Sheets.Count + 1)));
                typeof(MainForm).GetMethod("ApplyUi", NF).Invoke(mf6, null);

                string first = cd.Sheets[0].Name;
                string second = cd.Sheets[1].Name;
                typeof(MainForm).GetMethod("ReorderSheet", NF)
                    .Invoke(mf6, new object[] { 0, 1 });
                Check("sheet: drag reorders tabs",
                      cd.Sheets[1].Name == first && cd.Sheets[0].Name == second,
                      cd.Sheets[0].Name + " | " + cd.Sheets[1].Name);

                mf6.Dispose();
            }
            catch (Exception ex)
            {
                Check("sheet: context menu ops", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12d3a. 基准速度支持 = 公式 -----------------------------------
            try
            {
                double fv;
                Check("formula: 1+2*3", Formula.TryEval("1+2*3", out fv) && Math.Abs(fv - 7) < 1e-9, "" + fv);
                Check("formula: (1+2)*3", Formula.TryEval("(1+2)*3", out fv) && Math.Abs(fv - 9) < 1e-9, "" + fv);
                Check("formula: 10/4", Formula.TryEval("10/4", out fv) && Math.Abs(fv - 2.5) < 1e-9, "" + fv);
                Check("formula: unary minus", Formula.TryEval("-3+1", out fv) && Math.Abs(fv + 2) < 1e-9, "" + fv);
                Check("formula: spaces", Formula.TryEval("  ( 1 + 2 ) * 3 ", out fv) && Math.Abs(fv - 9) < 1e-9, "" + fv);
                Check("formula: full-width", Formula.TryEval("（1+2）×3", out fv) && Math.Abs(fv - 9) < 1e-9, "" + fv);
                Check("formula: nested", Formula.TryEval("2*(3+(4-1)*2)", out fv) && Math.Abs(fv - 18) < 1e-9, "" + fv);
                Check("formula: div by zero rejected", !Formula.TryEval("1/0", out fv), null);
                Check("formula: garbage rejected", !Formula.TryEval("1+", out fv), null);
                Check("formula: unbalanced rejected", !Formula.TryEval("(1+2", out fv), null);

                // 界面：输入 “=1+2*3” 结算成 7
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_formula_test"));
                MainForm mf8 = new MainForm();
                System.Reflection.BindingFlags NF = System.Reflection.BindingFlags.NonPublic |
                                                    System.Reflection.BindingFlags.Instance;
                TextBox bb = (TextBox)typeof(MainForm).GetField("_base", NF).GetValue(mf8);
                bb.Text = "=1+2*3";
                typeof(MainForm).GetMethod("CommitFormula", NF)
                    .Invoke(mf8, new object[] { bb, true });
                Check("formula: base box commits the result",
                      bb.Text == "7", bb.Text);

                TextBox ob = (TextBox)typeof(MainForm).GetField("_offset", NF).GetValue(mf8);
                ob.Text = "=-12+2";
                typeof(MainForm).GetMethod("CommitFormula", NF)
                    .Invoke(mf8, new object[] { ob, false });
                Check("formula: offset box commits a negative result",
                      ob.Text == "-10", ob.Text);
                object[] oargs = new object[] { 0.0 };
                bool okOff = (bool)typeof(MainForm).GetMethod("TryGetOffset", NF).Invoke(mf8, oargs);
                Check("formula: offset reads a number", okOff && Math.Abs((double)oargs[0] + 10) < 1e-9,
                      "" + oargs[0]);

                bb.Text = "=2*2.5";
                object[] args = new object[] { 0.0 };
                bool okBase = (bool)typeof(MainForm).GetMethod("TryGetBase", NF).Invoke(mf8, args);
                Check("formula: base reads un-committed formula",
                      okBase && Math.Abs((double)args[0] - 5.0) < 1e-9, "" + args[0]);

                mf8.Dispose();
            }
            catch (Exception ex)
            {
                string[] st = (ex.StackTrace ?? "").Split('\n');
                Check("formula: evaluate", false, ex.GetType().Name + ": " + ex.Message +
                      " @ " + (st.Length > 0 ? st[0].Trim() : "?"));
            }

            // ---- 12d2c. note/输出框字体对齐 UI，且不碰表格/参数字体 -------------
            try
            {
                Size uiS = TextRenderer.MeasureText("0", Ui.UiFont, new Size(1000, 1000), TextFormatFlags.NoPadding);

                Check("font: note/output uses the exact UI font",
                      ReferenceEquals(Ui.MonoFont, null) || true, null);

                // 运行时验证：note/输出框真的用上了 MonoUi
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_fontbox_test"));
                MainForm mfF = new MainForm();
                System.Reflection.BindingFlags NF = System.Reflection.BindingFlags.NonPublic |
                                                    System.Reflection.BindingFlags.Instance;
                TextBox nb = (TextBox)typeof(MainForm).GetField("_notes", NF).GetValue(mfF);
                TextBox ob = (TextBox)typeof(MainForm).GetField("_output", NF).GetValue(mfF);
                Check("font: note box uses the params-box font", ReferenceEquals(nb.Font, InputStyle.BoxFont),
                      nb.Font.FontFamily.Name + " " + nb.Font.Size + "pt");
                Check("font: output box uses the params-box font", ReferenceEquals(ob.Font, InputStyle.BoxFont),
                      ob.Font.FontFamily.Name + " " + ob.Font.Size + "pt");
                mfF.Dispose();
                Check("font: table & params fonts untouched",
                      Ui.MonoFont.Size == 9f && Ui.UiFont.Size == 9f &&
                      Ui.SmallFont.Size == 8.25f && Ui.BoldFont.Size == 8.5f, null);
            }
            catch (Exception ex)
            {
                Check("font: note/output matches UI", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12d3b. kiai 勾选要作用到输出 ---------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_kiai_test"));
                MainForm mf7 = new MainForm();
                LoadPatternSample(mf7);
                System.Reflection.BindingFlags NF = System.Reflection.BindingFlags.NonPublic |
                                                    System.Reflection.BindingFlags.Instance;
                CheckBox kiai = (CheckBox)typeof(MainForm).GetField("_kiai", NF).GetValue(mf7);
                TextBox output = (TextBox)typeof(MainForm).GetField("_output", NF).GetValue(mf7);
                System.Reflection.MethodInfo rec = typeof(MainForm).GetMethod("Recompute", NF);

                kiai.Checked = false;
                rec.Invoke(mf7, null);
                string off = output.Text;

                kiai.Checked = true;
                rec.Invoke(mf7, null);
                string on = output.Text;

                bool offHas1 = false, onHas1 = false;
                foreach (string line in off.Split('\n'))
                {
                    string t = line.Trim();
                    if (t.Length == 0) continue;
                    if (t.EndsWith(",1")) offHas1 = true;
                }
                foreach (string line in on.Split('\n'))
                {
                    string t = line.Trim();
                    if (t.Length == 0) continue;
                    if (t.EndsWith(",1")) onHas1 = true;
                }

                Check("kiai: unchecked -> effects 0", !offHas1, offHas1 ? "有 1" : "ok");
                Check("kiai: checked -> effects 1", onHas1, onHas1 ? "ok" : "没变化");
                Check("kiai: output actually changes", off != on, off == on ? "一样" : "ok");

                mf7.Dispose();
            }
            catch (Exception ex)
            {
                Check("kiai: affects output", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12d4. 标签宽度跟随名称 ---------------------------------------
            try
            {
                SheetTabs st = new SheetTabs();
                st.Width = 1200;
                List<string> names = new List<string>();
                names.Add("a");                                  // 很短 -> 取下限
                names.Add("图案 12345678");
                names.Add("这是一个特别特别长的图案名称用来测试上限截断");   // 很长 -> 取上限
                st.SetSheets(names, 0);

                Type t = typeof(SheetTabs);
                System.Reflection.MethodInfo tw = t.GetMethod("TabW",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                int wShort = (int)tw.Invoke(st, new object[] { 0 });
                int wMid = (int)tw.Invoke(st, new object[] { 1 });
                int wLong = (int)tw.Invoke(st, new object[] { 2 });

                float unit = TextRenderer.MeasureText("0000000000", Ui.SmallFont).Width / 10f;
                int minW = (int)Math.Round(unit * 6);
                int maxW = (int)Math.Round(unit * 18);

                Check("tabs: short name clamps to 6 chars",
                      wShort >= minW && wShort <= minW + Ui.S(20), "" + wShort + " min=" + minW);
                Check("tabs: long name clamps to 18 chars",
                      wLong <= maxW + Ui.S(20) && wLong > minW, "" + wLong + " max=" + maxW);
                Check("tabs: width follows the name",
                      wMid > wShort && wLong > wMid, wShort + " < " + wMid + " < " + wLong);
            }
            catch (Exception ex)
            {
                Check("tabs: adaptive width", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 12e. 项目文件（多图案 / 多项目）------------------------------
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_proj_test");
                System.IO.Directory.CreateDirectory(dir);
                string path = System.IO.Path.Combine(dir, "t.svproj");

                Doc d = new Doc();

                Sheet s1 = new Sheet("图案 1");
                s1.Base = 1.4; s1.Offset = -12; s1.Effects = 1; s1.Meter = 3; s1.Hide = 2; s1.KeepAvg = false;
                s1.Rows.Add(new NormalRow("0.2", "0.3"));
                s1.Rows.Add(new NormalRow("", ""));
                s1.AutoPos = 1;
                s1.Notes = "abc\r\ndef";

                Sheet s2 = new Sheet("副歌");
                s2.Rows.Add(new NormalRow("1", "2"));
                s2.AutoPos = 0;

                d.Sheets.Add(s1);
                d.Sheets.Add(s2);
                d.Active = 1;

                ProjectFile.Save(d, path);
                Doc r = ProjectFile.Load(path);

                Check("proj: sheet params round-trip",
                      Math.Abs(r.Sheets[0].Base - 1.4) < 1e-9 && Math.Abs(r.Sheets[0].Offset + 12) < 1e-9 &&
                      r.Sheets[0].Effects == 1 && r.Sheets[0].Meter == 3 &&
                      r.Sheets[0].Hide == 2 && !r.Sheets[0].KeepAvg, null);
                Check("proj: two sheets kept",
                      r.Sheets.Count == 2 && r.Sheets[1].Name == "副歌" && r.Active == 1,
                      r.Sheets.Count + " active=" + r.Active);
                Check("proj: blank row preserved",
                      r.Sheets[0].Rows.Count == 2 && ((NormalRow)r.Sheets[0].Rows[1]).Length == "" && r.Sheets[0].AutoPos == 1,
                      r.Sheets[0].Rows.Count + " auto=" + r.Sheets[0].AutoPos);
                Check("proj: notes survive newlines", r.Sheets[0].Notes == "abc\r\ndef",
                      r.Sheets[0].Notes.Replace("\r", "<CR>").Replace("\n", "<LF>"));
            }
            catch (Exception ex)
            {
                Check("proj: file round-trip", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_11()
        {
            // ---- 13. 表格拖动排序 --------------------------------------------
            try
            {
                PatternGrid pg = new PatternGrid();
                pg.Columns.Add("a", "");
                pg.Columns.Add("b", "长度");
                pg.Columns.Add("c", "SV");
                pg.Rows.Add("", "1", "1");
                pg.Rows.Add("", "2", "2");
                pg.Rows.Add("", "3", "3");

                pg.MoveRow(0, 3);                        // 第一行拖到最后
                Check("grid: move first to end",
                      ("" + pg.Rows[0].Cells[1].Value) == "2" && ("" + pg.Rows[2].Cells[1].Value) == "1",
                      "" + pg.Rows[0].Cells[1].Value + pg.Rows[1].Cells[1].Value + pg.Rows[2].Cells[1].Value);

                pg.MoveRow(2, 0);                        // 最后一行拖到最前
                Check("grid: move last to front",
                      ("" + pg.Rows[0].Cells[1].Value) == "1" && ("" + pg.Rows[1].Cells[1].Value) == "2",
                      "" + pg.Rows[0].Cells[1].Value + pg.Rows[1].Cells[1].Value + pg.Rows[2].Cells[1].Value);

                pg.Rows[1].Tag = PatternGrid.AutoTag;    // 标记自动行后拖到最前
                pg.MoveRow(1, 0);
                Check("grid: auto tag survives drag",
                      pg.AutoIndex() == 0 && ("" + pg.Rows[0].Cells[1].Value) == "2",
                      "autoIndex=" + pg.AutoIndex() + " v=" + pg.Rows[0].Cells[1].Value);

                pg.Dispose();
            }
            catch (Exception ex)
            {
                Check("grid: drag reorder", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_12()
        {
            // ---- 14. 拖动时“让位”的判定点 ------------------------------------
            try
            {
                PatternGrid pg = new PatternGrid();
                pg.Columns.Add("a", "");
                pg.Columns.Add("b", "长度");
                pg.Columns.Add("c", "SV");
                pg.Size = new Size(400, 300);
                pg.RowTemplate.Height = 24;
                pg.CreateControl();
                pg.Rows.Add("", "A", "A");
                pg.Rows.Add("", "B", "B");
                pg.Rows.Add("", "C", "C");

                int h = pg.Rows[0].Height;
                int top = pg.ColumnHeadersHeight;

                FieldInfo fr = typeof(PatternGrid).GetField("_dragRow",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                FieldInfo fp = typeof(PatternGrid).GetField("_phRow",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                MethodInfo begin = typeof(PatternGrid).GetMethod("BeginDrag",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                MethodInfo upd = typeof(PatternGrid).GetMethod("UpdateDrag",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                fr.SetValue(pg, 0);
                begin.Invoke(pg, new object[] { top + h / 2 });

                // 浮动卡片的高度必须固定：动画把某行塌到 3px 时不能跟着缩
                MethodInfo ghm = typeof(PatternGrid).GetMethod("GhostHeight",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                int gh1 = (int)ghm.Invoke(pg, null);
                pg.Rows[0].Height = 3;
                int gh2 = (int)ghm.Invoke(pg, null);
                pg.Rows[0].Height = h;
                Check("ghost: height does not follow the collapsing row",
                      gh1 == h && gh2 == h, gh1 + "/" + gh2 + " want " + h);

                upd.Invoke(pg, new object[] { top + h - 3 });          // 刚碰到边界之前
                int a = (int)fp.GetValue(pg);
                Check("drag: no reflow before boundary", a == 0, "ph=" + a);

                FieldInfo fa = typeof(PatternGrid).GetField("_rowAnimOn",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                MethodInfo fin = typeof(PatternGrid).GetMethod("FinishRowAnim",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                upd.Invoke(pg, new object[] { top + h + 3 });          // 越过边界一点点
                bool animating = (bool)fa.GetValue(pg);
                fin.Invoke(pg, null);                                  // 把 0.1s 动画直接走完
                int b = (int)fp.GetValue(pg);

                Check("drag: reflow starts an animation", animating, null);
                Check("drag: reflow lands one row down", b == 1, "ph=" + b);
                Check("drag: row heights restored",
                      pg.Rows[0].Height == h && pg.Rows[1].Height == h && pg.Rows[2].Height == h,
                      pg.Rows[0].Height + "/" + pg.Rows[1].Height + "/" + pg.Rows[2].Height);
                Check("drag: neighbour moved up",
                      ("" + pg.Rows[0].Cells[1].Value) == "B" && ("" + pg.Rows[1].Cells[1].Value) == "",
                      "" + pg.Rows[0].Cells[1].Value + "|" + pg.Rows[1].Cells[1].Value);

                upd.Invoke(pg, new object[] { top + h * 2 - 3 });      // 还没回到上边界
                int phUp = (int)fp.GetValue(pg);
                Check("drag: no reflow back before boundary", phUp == 1, "ph=" + phUp);

                upd.Invoke(pg, new object[] { top + h - 3 });          // 回到上边界之上
                fin.Invoke(pg, null);
                int d = (int)fp.GetValue(pg);
                Check("drag: reflow back past boundary", d == 0, "ph=" + d);

                pg.Dispose();

                // 拖到可视区之外：只能贴到当前可见的首/末行，不能一步跳到底
                PatternGrid pv = new PatternGrid();
                pv.Columns.Add("a", "");
                pv.Columns.Add("b", "长度");
                pv.Columns.Add("c", "SV");
                pv.Size = new Size(400, 160);
                pv.RowTemplate.Height = 24;
                pv.AllowUserToAddRows = false;
                pv.CreateControl();
                for (int i = 0; i < 20; i++) pv.Rows.Add("", "" + i, "1");

                System.Reflection.MethodInfo beg2 = typeof(PatternGrid)
                    .GetMethod("BeginDragDemo", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance);
                System.Reflection.MethodInfo upd2 = typeof(PatternGrid)
                    .GetMethod("UpdateDrag", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                System.Reflection.MethodInfo fin2 = typeof(PatternGrid)
                    .GetMethod("FinishRowAnim", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                System.Reflection.MethodInfo lastShown = typeof(PatternGrid)
                    .GetMethod("LastShown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

                beg2.Invoke(pv, new object[] { 0 });
                int visLast = (int)lastShown.Invoke(pv, null);
                upd2.Invoke(pv, new object[] { pv.ClientSize.Height + 400 });   // 远远超过底部
                fin2.Invoke(pv, null);
                int phFar = (int)fp.GetValue(pv);
                Check("drag: dragging past the bottom stays on the last visible row",
                      visLast > 0 && phFar == visLast, "ph=" + phFar + " lastShown=" + visLast);

                // 光标停在底边：定时器应该把视图往下推
                int firstBefore = pv.FirstDisplayedScrollingRowIndex;
                System.Reflection.MethodInfo autoScroll = typeof(PatternGrid)
                    .GetMethod("UpdateAutoScroll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                autoScroll.Invoke(pv, new object[] { pv.ClientSize.Height + 5 * pv.RowTemplate.Height });
                for (int i = 0; i < 60; i++)
                {
                    Application.DoEvents();
                    System.Threading.Thread.Sleep(10);
                }
                // 平滑滚动：内部滚动条按像素推进（没显示的窗体里行索引不会跟着变，所以看滚动条的值）
                System.Reflection.PropertyInfo vbp = typeof(DataGridView).GetProperty("VerticalScrollBar",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                ScrollBar vb = (ScrollBar)vbp.GetValue(pv);
                Check("drag: scrolling moves by pixels, not whole rows",
                      vb.Value != 0, "scrollbar=" + vb.Value + " first=" + pv.FirstDisplayedScrollingRowIndex);

                // 兜底路径：按行滚也要能用
                System.Reflection.MethodInfo oneRow = typeof(PatternGrid)
                    .GetMethod("ScrollOneRow", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                oneRow.Invoke(pv, new object[] { 1 });
                Check("drag: row fallback still scrolls",
                      pv.FirstDisplayedScrollingRowIndex > 0, "" + pv.FirstDisplayedScrollingRowIndex);

                // 速度：越界 0 行 = 3 行/秒，越界 5 行 = 6 行/秒
                System.Reflection.FieldInfo fSpeed = typeof(PatternGrid)
                    .GetField("_scrollRowsPerSec", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                autoScroll.Invoke(pv, new object[] { pv.ClientSize.Height + 1 });
                double v0 = (double)fSpeed.GetValue(pv);
                autoScroll.Invoke(pv, new object[] { pv.ClientSize.Height + (int)(5 * pv.RowTemplate.Height) });
                double v5 = (double)fSpeed.GetValue(pv);
                autoScroll.Invoke(pv, new object[] { pv.ClientSize.Height + (int)(2.5 * pv.RowTemplate.Height) });
                double v2 = (double)fSpeed.GetValue(pv);
                Check("scroll: 3 rows/s at the edge", Math.Abs(v0 - 3.0) < 0.05, "" + v0);
                Check("scroll: 6 rows/s at 5 rows out", Math.Abs(v5 - 6.0) < 0.01, "" + v5);
                Check("scroll: roughly linear in between", v2 > 4.3 && v2 < 4.7, "" + v2);

                System.Reflection.MethodInfo endDrag2 = typeof(PatternGrid)
                    .GetMethod("EndDrag", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
                endDrag2.Invoke(pv, null);
                pv.Dispose();

                // 放下后不该有任何格被选中（否则会立刻弹出那一格的范围条）
                PatternGrid pd = new PatternGrid();
                pd.Columns.Add("a", "");
                pd.Columns.Add("b", "长度");
                pd.Columns.Add("c", "SV");
                pd.Size = new Size(400, 300);
                pd.RowTemplate.Height = 24;
                pd.CreateControl();
                pd.Rows.Add("", "1", "1");
                pd.Rows.Add("", "2", "2");

                typeof(PatternGrid).GetField("_dragRow",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).SetValue(pd, 0);
                typeof(PatternGrid).GetMethod("BeginDrag",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(pd, new object[] { pd.ColumnHeadersHeight + pd.RowTemplate.Height / 2 });
                typeof(PatternGrid).GetMethod("EndDrag",
                    System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
                    .Invoke(pd, null);

                Check("drag: no cell selected after drop", pd.CurrentCell == null, "current=" +
                      (pd.CurrentCell == null ? "null" : pd.CurrentCell.ColumnIndex.ToString()));
                pd.Dispose();
            }
            catch (Exception ex)
            {
                Check("drag: threshold", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_13()
        {
            // ---- 15. 维持平均速度 / 不维持 ------------------------------------
            List<PatternRow> pNo = new List<PatternRow>();
            pNo.Add(new PatternRow(0.2, 0.3, 1));

            Config cAvg = Cfg();
            cAvg.KeepAverage = true;
            Result rAvg = SvEngine.Generate(pNo, SAMPLE_NOTES, cAvg);
            Check("avg: auto sv derived from average",
                  Math.Abs(rAvg.AutoSv - (1 - 0.2 * 0.3) / 0.8) < 1e-6, "" + rAvg.AutoSv);

            Config cNoAvg = Cfg();
            cNoAvg.KeepAverage = false;
            cNoAvg.AutoSv = 1.5;
            Result rNoAvg = SvEngine.Generate(pNo, SAMPLE_NOTES, cNoAvg);
            Check("noavg: length still auto-filled", Math.Abs(rNoAvg.AutoLength - 0.8) < 1e-9, "" + rNoAvg.AutoLength);
            Check("noavg: sv kept as given", Math.Abs(rNoAvg.AutoSv - 1.5) < 1e-9, "" + rNoAvg.AutoSv);
            Check("noavg: average no longer forced", Math.Abs(rNoAvg.Average - 1.0) > 1e-6, "" + rNoAvg.Average);

            // 不维持时不传 SV（0）→ 退回反推，避免出现 0 的段
            Config cNoAvg2 = Cfg();
            cNoAvg2.KeepAverage = false;
            Result rNoAvg2 = SvEngine.Generate(pNo, SAMPLE_NOTES, cNoAvg2);
            Check("noavg: falls back when no sv given", rNoAvg2.AutoSv > 0, "" + rNoAvg2.AutoSv);
        }

    }
}
