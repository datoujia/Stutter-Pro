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
        static void RunSection_42()
        {
            // ---- 44. 映射表当源 / 主表生成 / 循环引用（2026-10-22）------------
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                MainForm mf2 = new MainForm();
                System.Collections.IList docs2 = (System.Collections.IList)typeof(MainForm)
                    .GetField("_docs", nf).GetValue(mf2);
                Doc d2 = (Doc)docs2[0];
                Sheet sh2 = d2.Current;
                sh2.Tables.Clear();

                PatternTable nt = new PatternTable("源表");
                nt.Rows.Add(new NormalRow("0.5", "2"));
                nt.Rows.Add(new NormalRow("0.5", "1"));
                PatternTable ma = new PatternTable("映射一");
                ma.Kind = TableKind.Mapping;
                ma.Rows.Add(new MappingRow("源表", "1", "keep", ""));
                PatternTable mb = new PatternTable("映射二");
                mb.Kind = TableKind.Mapping;
                mb.Rows.Add(new MappingRow("映射一", "1", "keep", ""));
                sh2.Tables.Add(nt);
                sh2.Tables.Add(ma);
                sh2.Tables.Add(mb);

                MethodInfo applyT = typeof(MainForm).GetMethod("ApplyTable", nf);
                MethodInfo rec = typeof(MainForm).GetMethod("Recompute", nf);
                MappingGrid g2 = (MappingGrid)typeof(MainForm).GetField("_mapGrid", nf).GetValue(mf2);

                // 映射表当源：映射二 ← 映射一 ← 源表
                sh2.ActiveTable = 2;
                applyT.Invoke(mf2, new object[] { mb });
                rec.Invoke(mf2, null);
                MapRow mbRow = g2.Model[0];
                Check("map: a mapping table can be used as a source",
                      mbRow.SrcLen == "0.5" && mbRow.SrcSv == "2" &&
                      mbRow.Outs.Count == 1 && Math.Abs(mbRow.Outs[0][0] - 0.5) < 1e-9,
                      "src=" + mbRow.SrcLen + "/" + mbRow.SrcSv + " outs=" + mbRow.Outs.Count);

                // 所有规则的 SV 输出统一保留 4 位小数（源 SV=2，1×2+0.333333=2.333333 → 2.3333）
                ma.Rows[0] = new MappingRow("源表", "1", "linear",
                    LinearRule.Encode(false, 1, 0, true, 1, 0.333333));
                sh2.ActiveTable = 1;
                applyT.Invoke(mf2, new object[] { ma });
                rec.Invoke(mf2, null);
                MapRow linRow = g2.Model[0];
                Check("map: rule sv outputs are rounded to four decimals",
                      linRow.Outs.Count == 1 && Math.Abs(linRow.Outs[0][1] - 2.3333) < 1e-9,
                      linRow.Outs.Count > 0 ? linRow.Outs[0][1].ToString() : "none");
                ma.Rows[0] = new MappingRow("源表", "1", "keep", "");
                applyT.Invoke(mf2, new object[] { ma });
                rec.Invoke(mf2, null);

                // 循环引用：自己 / 反向依赖都拒绝，普通表正常
                MethodInfo canUse = typeof(MainForm).GetMethod("CanUseSource", nf);
                bool selfBad = (bool)canUse.Invoke(mf2, new object[] { mbRow, "映射二" });
                sh2.ActiveTable = 1;
                applyT.Invoke(mf2, new object[] { ma });
                MapRow maRow = g2.Model[0];
                bool cycBad = (bool)canUse.Invoke(mf2, new object[] { maRow, "映射二" });
                bool normalOk = (bool)canUse.Invoke(mf2, new object[] { maRow, "源表" });
                Check("map: cycle-forming sources are rejected",
                      !selfBad && !cycBad && normalOk,
                      "self=" + selfBad + " cycle=" + cycBad + " normal=" + normalOk);

                ((MappingRow)ma.Rows[0]).SourceTable = "映射二";                 // 人为造环，扫描要看出来
                MethodInfo fcyc = typeof(MainForm).GetMethod("FindMappingCycles",
                    BindingFlags.NonPublic | BindingFlags.Static);
                List<string> cycList = (List<string>)fcyc.Invoke(null, new object[] { sh2 });
                Check("map: cycle scan finds a loop", cycList.Count == 2,
                      string.Join(",", cycList.ToArray()));
                ((MappingRow)ma.Rows[0]).SourceTable = "源表";

                // 映射表当主表：Σ长度 0.5 < 1 → 末段延长到周期结束（自动段/橙色）
                sh2.Tables.Remove(ma);
                sh2.Tables.Insert(0, ma);                 // 主表 = 映射一
                sh2.ActiveTable = 0;
                applyT.Invoke(mf2, new object[] { ma });
                rec.Invoke(mf2, null);
                Result curRes = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(mf2);
                Result mainRes = (Result)typeof(MainForm).GetField("_result", nf).GetValue(mf2);
                Check("map: mapping main table extends the last SV when sum < 1",
                      curRes != null && mainRes != null && curRes.Rows.Count == 2 &&
                      curRes.Rows[1].Kind == RowKind.Auto &&
                      Math.Abs(curRes.SumLength - 1) < 1e-6,
                      curRes == null ? "null" : "rows=" + curRes.Rows.Count +
                      " sum=" + (curRes == null ? -1 : curRes.SumLength));

                // Σ长度 > 1：截断到 1，浅黄=被截断的行，浅红=不参与的行，统计标黄
                nt.Rows.Clear();
                for (int i = 0; i < 5; i++) nt.Rows.Add(new NormalRow("0.3", "2"));
                ma.Rows.Clear();
                for (int i = 1; i <= 5; i++) ma.Rows.Add(new MappingRow("源表", i.ToString(), "keep", ""));
                applyT.Invoke(mf2, new object[] { ma });
                rec.Invoke(mf2, null);
                Result trRes = (Result)typeof(MainForm).GetField("_result", nf).GetValue(mf2);
                Check("map: mapping main table truncates when sum > 1",
                      trRes != null && trRes.Rows.Count == 4 &&
                      Math.Abs(trRes.Rows[3].Length - 0.1) < 1e-6,
                      trRes == null ? "null" : "rows=" + trRes.Rows.Count +
                      " last=" + (trRes.Rows.Count > 3 ? trRes.Rows[3].Length : -1));

                bool yellow = g2.Rows[3].Cells[MappingGrid.ColLen].Style.BackColor == MappingGrid.TruncYellowBack &&
                              g2.Rows[3].Cells[MappingGrid.ColSv].Style.BackColor == MappingGrid.TruncYellowBack;
                bool red = g2.Rows[4].Cells[MappingGrid.ColLen].Style.BackColor == MappingGrid.TruncRedBack &&
                           g2.Rows[4].Cells[MappingGrid.ColOrdinal].Style.BackColor == MappingGrid.TruncRedBack;
                Check("map: truncated cells are yellow and excluded rows red",
                      yellow && red, "yellow=" + yellow + " red=" + red);

                Label statLbl = (Label)typeof(MainForm).GetField("_statsLenPrefix", nf).GetValue(mf2);
                Check("map: changed mapping stats turn yellow",
                      statLbl.ForeColor == Ui.Gold, statLbl.ForeColor.ToString());

                // 页签右键菜单：映射表也能“生成映射表”，并且多了“生成数据表”
                ContextMenuStrip tm = (ContextMenuStrip)typeof(MainForm).GetMethod("TableMenu", nf).Invoke(mf2, null);
                bool hasGenMap = false, hasGenData = false;
                foreach (ToolStripItem it in tm.Items)
                {
                    if (it.Text == "生成映射表…") hasGenMap = true;
                    if (it.Text == "生成数据表…") hasGenData = true;
                }
                Check("map: mapping tab menu offers generate data/mapping table",
                      hasGenMap && hasGenData, "map=" + hasGenMap + " data=" + hasGenData);

                // 生成用的辅助函数：以映射表的输出行为源
                Config cfg2 = new Config();
                var sourceRows = (List<string[]>)OaCall(mf2, "GenerationSourceRows", ma, cfg2);
                List<double[]> eff2 = MainForm.EffectiveSources(sourceRows);
                Check("map: effective sources of a mapping table are its outputs",
                      eff2.Count == 5 && eff2.All(pair => Math.Abs(pair[0] - 0.3) < 1e-9 && pair[1] == 2),
                      "n=" + eff2.Count);

                // 生成数据表：输出行抄成手动行，自动生成行放末行
                typeof(MainForm).GetMethod("GenerateDataTable", nf).Invoke(mf2, new object[] { 0 });
                Sheet sh3 = d2.Current;
                PatternTable made = sh3.Tables[sh3.Tables.Count - 1];
                PatternGrid pg3 = (PatternGrid)typeof(MainForm).GetField("_grid", nf).GetValue(mf2);
                Check("map: generating a data table copies the output rows",
                      made.Kind == TableKind.Normal && made.Rows.Count == 5 &&
                      made.AutoPos == 5 &&
                      Math.Abs(double.Parse(((NormalRow)made.Rows[0]).Length, CultureInfo.InvariantCulture) - 0.3) < 1e-9,
                      made.Kind + " rows=" + made.Rows.Count + " auto=" + made.AutoPos);
                Check("map: generated data table puts the auto row last",
                      sh3.ActiveTable == sh3.Tables.Count - 1 && pg3.AutoIndex() == 5,
                      "active=" + sh3.ActiveTable + " autoIdx=" + pg3.AutoIndex());

                // 指数拆分：参数来自“外部”（粘贴/源变化）导致小段时，小段标红
                nt.Rows.Clear();
                nt.Rows.Add(new NormalRow("0.1", "2"));
                ma.Rows.Clear();
                ma.Rows.Add(new MappingRow("源表", "1", "exp", ExpRule.Encode(true, 16, 0.5, false)));
                sh2.ActiveTable = 0;                       // 映射一
                applyT.Invoke(mf2, new object[] { ma });
                rec.Invoke(mf2, null);
                MapRow expRow = g2.Model[0];
                double expSum = 0, expMin = double.MaxValue;
                foreach (double[] o in expRow.Outs)
                {
                    expSum += o[0];
                    if (o[0] < expMin) expMin = o[0];
                }
                Check("map: exponential split clamps tiny segments and marks them red",
                      expRow.Outs.Count > 0 && expMin >= ExpRule.ClampSeg - 1e-12 &&
                      Math.Abs(expSum - 0.1) < 1e-9 && expRow.RedOuts.Count > 0 &&
                      g2.Rows[expRow.Start].Cells[MappingGrid.ColLen].Style.BackColor == MappingGrid.FallbackBack,
                      "min=" + expMin.ToString("0.0000000") + " sum=" + expSum +
                      " red=" + expRow.RedOuts.Count);

                // 误报循环引用：正常映射（数据表 ← 映射表）不应报警，交换表格位置也不应报警
                List<string> cycNow = (List<string>)typeof(MainForm).GetMethod("FindMappingCycles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .Invoke(null, new object[] { sh2 });
                Check("map: valid mappings are not reported as cycles",
                      !cycNow.Contains("映射一") && !cycNow.Contains("映射二"),
                      string.Join(",", cycNow.ToArray()));

                string oldSrc0 = ((MappingRow)mb.Rows[0]).SourceTable;
                ((MappingRow)mb.Rows[0]).SourceTable = "映射二";
                List<string> cycSelf = (List<string>)typeof(MainForm).GetMethod("FindMappingCycles", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
                    .Invoke(null, new object[] { sh2 });
                Check("map: a real self cycle is still detected",
                      cycSelf.Contains("映射二"), string.Join(",", cycSelf.ToArray()));
                ((MappingRow)mb.Rows[0]).SourceTable = oldSrc0;

                typeof(MainForm).GetMethod("ReorderTable", nf)
                    .Invoke(mf2, new object[] { 0, 1 });       // 互换前两张表
                Label st = (Label)typeof(MainForm).GetField("_status", nf).GetValue(mf2);
                Check("map: moving tables does not report a false cycle",
                      st.Text == null || !st.Text.Contains("循环引用"), st.Text);

                // 切表时不要自动选中左上角那一格
                MethodInfo sw = typeof(MainForm).GetMethod("SwitchTable", nf);
                sw.Invoke(mf2, new object[] { 1 });         // 先切到别的表（确保下一句真的发生切换）
                sw.Invoke(mf2, new object[] { 0 });         // 映射一（映射表）
                Check("map: switching to a mapping table does not auto-select",
                      g2.CurrentCell == null && g2.SelectedCells.Count == 0,
                      "cell=" + (g2.CurrentCell == null ? "null" : g2.CurrentCell.RowIndex.ToString()) +
                      " sel=" + g2.SelectedCells.Count);

                int ntIndex = sh2.Tables.IndexOf(nt);
                sw.Invoke(mf2, new object[] { ntIndex });   // 源表（普通表）
                PatternGrid pgN = (PatternGrid)typeof(MainForm).GetField("_grid", nf).GetValue(mf2);
                Check("map: switching to a data table does not auto-select",
                      pgN.CurrentCell == null && pgN.SelectedCells.Count == 0,
                      "cell=" + (pgN.CurrentCell == null ? "null" : pgN.CurrentCell.RowIndex.ToString()) +
                      " sel=" + pgN.SelectedCells.Count);

                // 改名之后自动行不能消失
                bool autoBefore = pgN.AutoIndex() >= 0;
                object[] renameArgs = new object[] { sh2.Tables.IndexOf(nt), "源表改名" };
                typeof(MainForm).GetMethod("RenameTableTo", nf).Invoke(mf2, renameArgs);
                bool autoAfter = pgN.AutoIndex() >= 0;
                Check("map: the auto row survives a table rename",
                      autoBefore && autoAfter,
                      "before=" + autoBefore + " after=" + autoAfter);
                typeof(MainForm).GetMethod("RenameTableTo", nf)
                    .Invoke(mf2, new object[] { sh2.Tables.IndexOf(nt), "源表" });

                mf2.Dispose();
            }
            catch (Exception ex)
            {
                Check("map: nested mapping", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_43()
        {
            // ---- 45. 一次函数规则（2026-10-22）----------------------------
            try
            {
                bool ul, us;
                double ra1, rb1, ra2, rb2;
                string encL = LinearRule.Encode(true, 1.5, -0.25, true, 2.5, 0.125);
                Check("linear: params encode/decode roundtrip",
                      LinearRule.Decode(encL, out ul, out ra1, out rb1, out us, out ra2, out rb2) &&
                      ul && us && Math.Abs(ra1 - 1.5) < 1e-9 && Math.Abs(rb1 + 0.25) < 1e-9 &&
                      Math.Abs(ra2 - 2.5) < 1e-9 && Math.Abs(rb2 - 0.125) < 1e-9, encL);

                LinearRule lr = new LinearRule();
                bool fb;
                List<double[]> q1 = lr.Apply(0.4, 2, LinearRule.Encode(true, 2, -0.2, false, 9, 9), out fb);
                Check("linear: length transform only",
                      !fb && q1.Count == 1 && Math.Abs(q1[0][0] - 0.6) < 1e-9 && Math.Abs(q1[0][1] - 2) < 1e-9,
                      q1[0][0] + "/" + q1[0][1]);

                List<double[]> q2 = lr.Apply(0.4, 2, LinearRule.Encode(false, 9, 9, true, 2, 1), out fb);
                Check("linear: sv transform only",
                      !fb && Math.Abs(q2[0][0] - 0.4) < 1e-9 && Math.Abs(q2[0][1] - 5) < 1e-9,
                      q2[0][0] + "/" + q2[0][1]);

                List<double[]> q3 = lr.Apply(0.25, 2, LinearRule.Encode(true, 2, 0, true, 0.5, 0.25), out fb);
                Check("linear: both sides are independent",
                      !fb && Math.Abs(q3[0][0] - 0.5) < 1e-9 && Math.Abs(q3[0][1] - 1.25) < 1e-9,
                      q3[0][0] + "/" + q3[0][1]);

                List<double[]> q4 = lr.Apply(0.7, 3, LinearRule.Encode(false, 9, 9, false, 9, 9), out fb);
                Check("linear: unchecked sides keep the source",
                      !fb && Math.Abs(q4[0][0] - 0.7) < 1e-9 && Math.Abs(q4[0][1] - 3) < 1e-9, null);

                List<double[]> q5 = lr.Apply(0.7, 3, "garbage", out fb);
                Check("linear: broken params fall back to identity",
                      fb && Math.Abs(q5[0][0] - 0.7) < 1e-9, null);

                List<double[]> q6 = lr.Apply(1.0, 3, LinearRule.Encode(true, 10, 10, false, 1, 0), out fb);
                Check("linear: out-of-range output clamps to the boundary",
                      fb && Math.Abs(q6[0][0] - 1.0) < 1e-9, q6[0][0].ToString());

                List<double> xs = new List<double> { 0.2, 0.4, 0.6 };
                double alo, ahi, blo, bhi;
                bool okBR = LinearRule.BRange(xs, 1, 0, 1, 6, out blo, out bhi);
                Check("linear: b range is derived from a",
                      okBR && Math.Abs(blo + 0.2) < 1e-9 && Math.Abs(bhi - 0.4) < 1e-9,
                      blo + ".." + bhi);
                bool okAR = LinearRule.ARange(xs, 0, 0, 1, 6, out alo, out ahi);
                Check("linear: a range is derived from b",
                      okAR && Math.Abs(alo) < 1e-9 && Math.Abs(ahi - 1.666666) < 1e-6,
                      alo + ".." + ahi);

                bool allIn = true;
                foreach (double x in xs)
                {
                    double y = 1.2 * x - 0.1;
                    if (y < 0 || y > 1) allIn = false;
                }
                Check("linear: picked a/b keep all outputs in range", allIn, null);

                List<double> svs = new List<double> { 0.5, 2 };
                bool okBS = LinearRule.BRange(svs, 1, 0.01, 10, 4, out blo, out bhi);
                Check("linear: sv b range uses 4 decimals",
                      okBS && Math.Abs(blo + 0.49) < 1e-9 && Math.Abs(bhi - 8) < 1e-9,
                      blo + ".." + bhi);

                // 对话框：默认两边都没勾；勾上后出现输入框、OK 可用；输入越界夹到边界
                using (LinearForm lf = new LinearForm(
                    new List<double> { 0.2, 0.4 }, new List<double> { 1, 2 }, ""))
                {
                    BindingFlags np = BindingFlags.NonPublic | BindingFlags.Instance;
                    object sideL = typeof(LinearForm).GetField("_len", np).GetValue(lf);
                    CheckBox ckL = (CheckBox)sideL.GetType().GetField("Check").GetValue(sideL);
                    Panel bxL = (Panel)sideL.GetType().GetField("Box").GetValue(sideL);
                    Button okBtn = (Button)typeof(LinearForm).GetField("_ok", np).GetValue(lf);
                    Check("linear: dialog starts with both sides unchecked",
                          !ckL.Checked && !bxL.Visible && !okBtn.Enabled, null);

                    ckL.Checked = true;
                    TextBox aBox = (TextBox)sideL.GetType().GetField("ABox").GetValue(sideL);
                    TextBox bBox = (TextBox)sideL.GetType().GetField("BBox").GetValue(sideL);
                    Check("linear: checking a side shows its inputs and enables OK",
                          ckL.Checked && okBtn.Enabled &&
                          aBox.Text.Length > 0 && bBox.Text.Length > 0,
                          "ok=" + okBtn.Enabled + " a=" + aBox.Text + " b=" + bBox.Text);

                    aBox.Text = "999";
                    typeof(LinearForm).GetMethod("CommitBox", np).Invoke(lf, new object[] { sideL, aBox });
                    double aVal;
                    double.TryParse(aBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out aVal);
                    double aHi = (double)sideL.GetType().GetField("AHi").GetValue(sideL);
                    Check("linear: out-of-range manual input clamps to the nearest bound",
                          Math.Abs(aVal - aHi) < 1e-9, aVal + " vs " + aHi);

                    typeof(LinearForm).GetMethod("Commit", np).Invoke(lf, null);
                    Check("linear: dialog produces L params",
                          lf.Params != null && lf.Params.StartsWith("L;"), lf.Params);
                }

                // 多行同时加这条规则：范围取所有源行的交集（0.2 那行允许到 a=5，0.6 那行只到 1.666666）
                using (LinearForm lf2 = new LinearForm(
                    new List<double> { 0.2, 0.6 }, new List<double> { 1, 3 }, ""))
                {
                    BindingFlags np2 = BindingFlags.NonPublic | BindingFlags.Instance;
                    object side2 = typeof(LinearForm).GetField("_len", np2).GetValue(lf2);
                    CheckBox ck2 = (CheckBox)side2.GetType().GetField("Check").GetValue(side2);
                    ck2.Checked = true;
                    double lo2 = (double)side2.GetType().GetField("ALo").GetValue(side2);
                    double hi2 = (double)side2.GetType().GetField("AHi").GetValue(side2);
                    Check("linear: ranges intersect across all source rows",
                          Math.Abs(lo2) < 1e-9 && Math.Abs(hi2 - 1.666666) < 1e-6, lo2 + ".." + hi2);
                }
            }
            catch (Exception ex)
            {
                Check("linear: rule", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_44()
        {
            // ---- 46. 指数拆分 / 表头高度锁定（2026-10-22）------------------
            try
            {
                List<double> f1 = ExpRule.Fractions(true, 1, 0.6);
                List<double> f2 = ExpRule.Fractions(true, 2, 0.6);
                List<double> f3 = ExpRule.Fractions(false, 2, 0.6);
                Check("exp: fractions follow the split direction",
                      f1.Count == 2 && Math.Abs(f1[0] - 0.6) < 1e-12 && Math.Abs(f1[1] - 0.4) < 1e-12 &&
                      f2.Count == 3 && Math.Abs(f2[0] - 0.36) < 1e-12 &&
                      Math.Abs(f2[1] - 0.24) < 1e-12 && Math.Abs(f2[2] - 0.4) < 1e-12 &&
                      f3.Count == 3 && Math.Abs(f3[0] - 0.4) < 1e-12 &&
                      Math.Abs(f3[1] - 0.24) < 1e-12 && Math.Abs(f3[2] - 0.36) < 1e-12,
                      f2.Count + "/" + f3.Count);

                ExpRule er = new ExpRule();
                bool efb;
                List<double[]> e1 = er.Apply(1, 2, ExpRule.Encode(true, 2, 0.6, false), out efb);
                Check("exp: forward split outputs front to back",
                      !efb && e1.Count == 3 && Math.Abs(e1[0][0] - 0.36) < 1e-12 &&
                      Math.Abs(e1[1][0] - 0.24) < 1e-12 && Math.Abs(e1[2][0] - 0.4) < 1e-12 &&
                      Math.Abs(e1[0][1] - 2) < 1e-12,
                      e1.Count + " first=" + e1[0][0]);

                List<double[]> e2 = er.Apply(1, 2, ExpRule.Encode(true, 2, 0.6, true), out efb);
                Check("exp: dropping a segment rescales the rest",
                      !efb && e2.Count == 2 && Math.Abs(e2[0][0] - 0.375) < 1e-12 &&
                      Math.Abs(e2[1][0] - 0.625) < 1e-12,
                      e2[0][0] + "/" + e2[1][0]);

                List<double[]> e3 = er.Apply(1, 2, ExpRule.Encode(false, 2, 0.6, true), out efb);
                Check("exp: backward delete removes the last part",
                      !efb && e3.Count == 2 && Math.Abs(e3[0][0] - 0.625) < 1e-12 &&
                      Math.Abs(e3[1][0] - 0.375) < 1e-12,
                      e3[0][0] + "/" + e3[1][0]);

                bool efw, edr;
                int ecnt;
                double ert;
                string eenc = ExpRule.Encode(false, 7, 0.4321, true);
                Check("exp: params encode/decode",
                      ExpRule.Decode(eenc, out efw, out ecnt, out ert, out edr) &&
                      !efw && ecnt == 7 && Math.Abs(ert - 0.4321) < 1e-9 && edr, eenc);

                double elo, ehi;
                bool er1 = ExpRule.RatioRange(new List<double> { 1 }, true, 1, false, out elo, out ehi);
                Check("exp: one split keeps almost the whole ratio range",
                      er1 && elo <= 0.0001 + 1e-12 && ehi >= 0.9999 - 1e-12, elo + ".." + ehi);
                bool er16 = ExpRule.RatioRange(new List<double> { 1 }, true, 16, false, out elo, out ehi);
                Check("exp: many splits narrow the ratio range",
                      er16 && elo > 0.48 && elo < 0.50 && ehi > 0.99, elo + ".." + ehi);

                List<double[]> e4 = er.Apply(0.001, 2, ExpRule.Encode(true, 16, 0.5, false), out efb);
                double eSum = 0, eMin = double.MaxValue;
                foreach (double[] o in e4)
                {
                    eSum += o[0];
                    if (o[0] < eMin) eMin = o[0];
                }
                Check("exp: tiny segments clamp and the total stays correct",
                      !efb && eMin >= 1e-6 - 1e-12 && Math.Abs(eSum - 0.001) < 1e-9,
                      "min=" + eMin.ToString("0.0000000") + " sum=" + eSum);

                PatternGrid pgHdr = new PatternGrid();
                MappingGrid mgHdr = new MappingGrid();
                Check("ui: header height cannot be dragged",
                      pgHdr.ColumnHeadersHeightSizeMode ==
                          DataGridViewColumnHeadersHeightSizeMode.DisableResizing &&
                      mgHdr.ColumnHeadersHeightSizeMode ==
                          DataGridViewColumnHeadersHeightSizeMode.DisableResizing, null);
                pgHdr.Dispose();
                mgHdr.Dispose();
            }
            catch (Exception ex)
            {
                Check("exp: rule", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_45()
        {
            // ---- 47. 每张表独立的基本参数（2026-10-24）--------------------
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                MainForm mfP = new MainForm();
                LoadPatternSample(mfP);
                Doc dP = (Doc)((System.Collections.IList)typeof(MainForm)
                    .GetField("_docs", nf).GetValue(mfP))[0];
                Sheet shP = dP.Current;
                shP.Tables.Clear();

                PatternTable ptA = new PatternTable("表 A");
                ptA.Base = 1.25; ptA.Offset = -12; ptA.Effects = 1; ptA.Meter = 3; ptA.Hide = 2;
                ptA.KeepAvg = false;
                ptA.Rows.Add(new NormalRow("1", "1"));
                PatternTable ptB = new PatternTable("表 B");
                ptB.Base = 1.7; ptB.Offset = 40; ptB.Meter = 6;
                ptB.Rows.Add(new NormalRow("0.5", "2"));
                shP.Tables.Add(ptA);
                shP.Tables.Add(ptB);
                shP.ActiveTable = 0;

                Check("params: each table keeps its own basics",
                      Math.Abs(shP.Base - 1.25) < 1e-9 && Math.Abs(shP.Offset + 12) < 1e-9 &&
                      shP.Meter == 3 && shP.Hide == 2 && shP.Effects == 1 && !shP.KeepAvg,
                      shP.Base + "/" + shP.Offset + "/" + shP.Meter);
                shP.ActiveTable = 1;
                Check("params: switching the active table switches the basics",
                      Math.Abs(shP.Base - 1.7) < 1e-9 && Math.Abs(shP.Offset - 40) < 1e-9 &&
                      shP.Meter == 6,
                      shP.Base + "/" + shP.Offset + "/" + shP.Meter);

                // 界面上的基本参数跟着当前表走
                MethodInfo applyT = typeof(MainForm).GetMethod("ApplyTable", nf);
                TextBox baseBox = (TextBox)typeof(MainForm).GetField("_base", nf).GetValue(mfP);
                TextBox offBox = (TextBox)typeof(MainForm).GetField("_offset", nf).GetValue(mfP);
                shP.ActiveTable = 0;
                applyT.Invoke(mfP, new object[] { ptA });
                bool ui0 = baseBox.Text == "1.25" && offBox.Text == "-12";
                shP.ActiveTable = 1;
                applyT.Invoke(mfP, new object[] { ptB });
                bool ui1 = baseBox.Text == "1.7" && offBox.Text == "40";
                Check("params: the ui follows the active table", ui0 && ui1,
                      baseBox.Text + "/" + offBox.Text);

                // 新建表（映射表）默认继承当前表参数
                shP.ActiveTable = 0;
                applyT.Invoke(mfP, new object[] { ptA });
                typeof(MainForm).GetMethod("NewTableOfKind", nf).Invoke(mfP, new object[] { true });
                PatternTable madeMap = shP.Tables[shP.Tables.Count - 1];
                Check("params: new tables inherit the current basics",
                      Math.Abs(madeMap.Base - 1.25) < 1e-9 && Math.Abs(madeMap.Offset + 12) < 1e-9 &&
                      madeMap.Effects == 1 && madeMap.Meter == 3 && madeMap.Hide == 2 && !madeMap.KeepAvg,
                      madeMap.Base + "/" + madeMap.Offset + "/" + madeMap.Meter);

                // 存档：每张表的参数各自保存/读回
                string pdir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_params_test");
                System.IO.Directory.CreateDirectory(pdir);
                string pfile = System.IO.Path.Combine(pdir, "params.svproj");
                Doc one = new Doc();
                one.Sheets.Add(shP.Clone("图案"));
                one.Active = 0;
                ProjectFile.Save(one, pfile);
                Doc back = ProjectFile.Load(pfile);
                Check("params: per-table basics survive save/load",
                      back.Sheets.Count == 1 && back.Sheets[0].Tables.Count >= 3 &&
                      Math.Abs(back.Sheets[0].Tables[0].Base - 1.25) < 1e-9 &&
                      Math.Abs(back.Sheets[0].Tables[0].Offset + 12) < 1e-9 &&
                      back.Sheets[0].Tables[0].Meter == 3 &&
                      Math.Abs(back.Sheets[0].Tables[1].Base - 1.7) < 1e-9 &&
                      Math.Abs(back.Sheets[0].Tables[1].Offset - 40) < 1e-9 &&
                      back.Sheets[0].Tables[1].Meter == 6,
                      back.Sheets.Count > 0 ? back.Sheets[0].Tables.Count.ToString() : "0");

                // 生成用的是这张表自己的参数（不是界面当前表的）
                Config cfgP = new Config();
                cfgP.Offset = 999; cfgP.BaseSpeed = 3; cfgP.Meter = 9;
                object[] genArgs = new object[] { ptA, cfgP, null };
                Result resP = (Result)typeof(MainForm).GetMethod("GenerateTable", nf)
                    .Invoke(mfP, genArgs);
                Config usedP = (Config)genArgs[2];
                List<string> linesP = resP == null || usedP == null
                    ? new List<string>() : SvEngine.ToTimingPoints(resP, usedP);
                bool lineOk = linesP.Count > 0 && linesP[0].EndsWith(",3,2,0,0,0,1", StringComparison.Ordinal);
                Check("params: generation uses the table's own basics",
                      usedP != null && Math.Abs(usedP.Offset + 12) < 1e-9 &&
                      Math.Abs(usedP.BaseSpeed - 1.25) < 1e-9 && usedP.Meter == 3 &&
                      usedP.Hide == 2 && usedP.Effects == 1 && !usedP.KeepAverage &&
                      resP != null && resP.Points.Count > 0 && lineOk,
                      usedP == null ? "null" : (usedP.Offset + "/" + usedP.BaseSpeed + "/" + usedP.Meter +
                          " line=" + (linesP.Count > 0 ? linesP[0] : "-")));

                mfP.Dispose();
            }
            catch (Exception ex)
            {
                Check("params: per-table basics", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_46()
        {
            // ---- 48. 单周期 x-t 折线（2026-10-24）--------------------------
            try
            {
                Result rr = new Result();
                rr.Rows.Add(new PatternRow(0.5, 1, 1));
                rr.Rows.Add(new PatternRow(0.3, 2, 2));
                rr.Rows.Add(new PatternRow(0.2, 4, 3));
                List<double[]> dc = PreviewCanvas.DistanceCurve(rr);
                bool startOk = dc.Count == 4 &&
                               Math.Abs(dc[0][0]) < 1e-12 && Math.Abs(dc[0][1]) < 1e-12;
                bool monoOk = true;
                for (int i = 1; i < dc.Count; i++)
                {
                    if (dc[i][0] < dc[i - 1][0] - 1e-12) monoOk = false;
                    if (dc[i][1] < dc[i - 1][1] - 1e-12) monoOk = false;
                }
                double sumLs = 0.5 * 1 + 0.3 * 2 + 0.2 * 4;
                Check("chart: x-t curve starts at the origin and is monotonic",
                      startOk && monoOk, "points=" + dc.Count);
                Check("chart: x-t curve ends at sum(length x sv)",
                      Math.Abs(dc[dc.Count - 1][0] - 1) < 1e-9 &&
                      Math.Abs(dc[dc.Count - 1][1] - sumLs) < 1e-9,
                      dc[dc.Count - 1][0] + "/" + dc[dc.Count - 1][1]);

                PreviewCanvas pc = new PreviewCanvas();
                pc.CycleMode = true;
                pc.Size = new Size(600, 420);
                pc.SetData(rr, new Config());
                pc.SetShow(false, true);
                bool modeOk = !pc.ShowSv && pc.ShowDist;
                float z0 = pc.ZoomY2;
                pc.ZoomNewIn();
                bool zin = pc.ZoomY2 > z0;
                pc.ZoomNewOut();
                bool zout = Math.Abs(pc.ZoomY2 - z0) < 1e-6;
                pc.ZoomInY();                 // 只显示距离线时 Y 按钮操作它
                bool y2ok = pc.ZoomY2 > 1.0f && Math.Abs(pc.ZoomY - 1f) < 1e-6;
                pc.ResetZoom();
                bool resetOk = Math.Abs(pc.ZoomY - 1f) < 1e-6 && Math.Abs(pc.ZoomY2 - 1f) < 1e-6;
                Check("chart: the distance curve has its own y scaling",
                      modeOk && zin && zout && y2ok && resetOk,
                      "zoomY=" + pc.ZoomY + " zoomY2=" + pc.ZoomY2);
                pc.SetShow(true, false);
                bool svOnly = pc.ShowSv && !pc.ShowDist;
                pc.ToggleDist();
                bool both = pc.ShowSv && pc.ShowDist;
                pc.ToggleSv();
                pc.ToggleDist();
                bool none = !pc.ShowSv && !pc.ShowDist;
                Check("chart: sv / distance toggles are independent",
                      svOnly && both && none, "sv=" + pc.ShowSv + " dist=" + pc.ShowDist);

                // Y 轴缩放按钮跟着对应折线显隐，位置不变
                BindingFlags pf = BindingFlags.NonPublic | BindingFlags.Instance;
                MethodInfo mR1 = typeof(PreviewCanvas).GetMethod("ButtonRects", pf);
                MethodInfo mR2 = typeof(PreviewCanvas).GetMethod("ModeRects", pf);
                pc.SetShow(true, true);
                Rectangle[] ra1 = (Rectangle[])mR1.Invoke(pc, null);
                Rectangle[] ra2 = (Rectangle[])mR2.Invoke(pc, null);
                pc.SetShow(false, true);
                bool hideY = !pc.Row1Visible(2) && !pc.Row1Visible(3) &&
                             pc.Row1Visible(0) && pc.Row2Visible(3);
                pc.SetShow(true, false);
                bool hideY2 = !pc.Row2Visible(3) && !pc.Row2Visible(4) &&
                              pc.Row2Visible(2) && pc.Row1Visible(2);
                Rectangle[] rb1 = (Rectangle[])mR1.Invoke(pc, null);
                Rectangle[] rb2 = (Rectangle[])mR2.Invoke(pc, null);
                bool samePos = ra1.Length == rb1.Length && ra2.Length == rb2.Length;
                for (int i = 0; samePos && i < ra1.Length; i++) if (ra1[i] != rb1[i]) samePos = false;
                for (int i = 0; samePos && i < ra2.Length; i++) if (ra2[i] != rb2[i]) samePos = false;
                Check("chart: y zoom buttons follow their curves", hideY && hideY2 && samePos,
                      "hideY=" + hideY + " hideY2=" + hideY2 + " pos=" + samePos);

                // 纵轴刻度：步长跟着可见范围走，小数位跟着步长走
                Check("chart: axis step follows the visible range",
                      Math.Abs(PreviewCanvas.NiceStep(1.6, 5) - 0.5) < 1e-9 &&
                      Math.Abs(PreviewCanvas.NiceStep(0.8, 5) - 0.2) < 1e-9 &&
                      Math.Abs(PreviewCanvas.NiceStep(0.16, 5) - 0.05) < 1e-9,
                      PreviewCanvas.NiceStep(1.6, 5) + "/" + PreviewCanvas.NiceStep(0.8, 5));
                Check("chart: axis labels keep enough decimals",
                      PreviewCanvas.AxisLabel(1.0, 0.5) == "1.0" &&
                      PreviewCanvas.AxisLabel(0.5, 0.5) == "0.5" &&
                      PreviewCanvas.AxisLabel(0.25, 0.25) == "0.25" &&
                      PreviewCanvas.AxisLabel(0.003, 0.001) == "0.003" &&
                      PreviewCanvas.StepDecimals(1) == 0 &&
                      PreviewCanvas.StepDecimals(0.25) == 2,
                      PreviewCanvas.AxisLabel(1.0, 0.5) + "/" + PreviewCanvas.AxisLabel(0.25, 0.25));

                pc.SetShow(true, true);
                pc.Dispose();
            }
            catch (Exception ex)
            {
                Check("chart: x-t cycle", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_47()
        {
            // ---- 49. 单周期图里选中横线 / 整体平移 SV（2026-10-25）--------
            try
            {
                BindingFlags pb = BindingFlags.NonPublic | BindingFlags.Instance;
                Result rD = new Result();
                rD.Rows.Add(new PatternRow(0.5, 1.0, 1));
                rD.Rows.Add(new PatternRow(0.5, 2.0, 2));

                PreviewCanvas cv = new PreviewCanvas();
                cv.CycleMode = true;
                cv.Editable = true;
                cv.Size = new Size(700, 420);
                cv.SetData(rD, new Config());
                int picked = -2;
                double committed = double.NaN;
                cv.RowPicked += delegate (int i) { picked = i; };
                cv.DragCommitted += delegate (double d) { committed = d; };
                cv.RangeProvider = delegate (int i) { return new double[] { 0.01, 10 }; };
                cv.BatchRangeProvider = delegate { return new double[] { -10, 10 }; };

                MethodInfo dn = typeof(PreviewCanvas).GetMethod("OnMouseDown", pb);
                MethodInfo mvm = typeof(PreviewCanvas).GetMethod("OnMouseMove", pb);
                MethodInfo up = typeof(PreviewCanvas).GetMethod("OnMouseUp", pb);
                MethodInfo kd = typeof(PreviewCanvas).GetMethod("OnKeyDown", pb);

                int px = (int)cv.XOf(0.25);        // 第一段（0..0.5）中间
                int py = (int)cv.YOf(1.0);

                // 第一步：按下只选中，松开也没有任何提交
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                Check("chart drag: first press only selects",
                      picked == 0 && cv.SelectedRow == 0, "picked=" + picked + " sel=" + cv.SelectedRow);
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(1.6), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(1.6), 0) });
                Check("chart drag: moving without the second press does nothing",
                      double.IsNaN(committed), "committed=" + committed);

                // 第二步：选中状态下再按下才开始拖；提交的是增量
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(1.6), 0) });
                Check("chart drag: value is not applied while dragging", double.IsNaN(committed),
                      "committed=" + committed);
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(1.6), 0) });
                Check("chart drag: releasing commits the delta",
                      Math.Abs(committed - 0.6) < 0.02, "delta=" + committed);

                // ESC 强制脱离拖动：不提交
                committed = double.NaN;
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(1.3), 0) });
                kd.Invoke(cv, new object[] { new KeyEventArgs(Keys.Escape) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(1.3), 0) });
                Check("chart drag: ESC aborts the drag", double.IsNaN(committed), "delta=" + committed);

                // 增量超出允许范围 → 夹到边界
                committed = double.NaN;
                cv.BatchRangeProvider = delegate { return new double[] { -0.1, 0.2 }; };
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(9.0), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(9.0), 0) });
                Check("chart drag: clamped to the feasible delta",
                      Math.Abs(committed - 0.2) < 0.001, "delta=" + committed);

                // 多选：整体平移所有选中的横线
                PreviewCanvas cm = new PreviewCanvas();
                cm.CycleMode = true;
                cm.Editable = true;
                cm.Size = new Size(700, 420);
                cm.SetData(rD, new Config());
                cm.RangeProvider = delegate (int i) { return new double[] { 0.01, 10 }; };
                cm.BatchRangeProvider = delegate { return new double[] { -0.2, 0.2 }; };
                cm.SetSelectedRows(new int[] { 0, 1 });
                double preview = double.NaN, delta2 = double.NaN;
                cm.DragPreview += delegate (double d) { preview = d; };
                cm.DragCommitted += delegate (double d) { delta2 = d; };
                int my0 = (int)cm.YOf(1.0), my1 = (int)cm.YOf(1.1);
                int mx = (int)cm.XOf(0.25);
                dn.Invoke(cm, new object[] { new MouseEventArgs(MouseButtons.Left, 1, mx, my0, 0) });
                Check("chart drag: clicking inside a multi-selection keeps it",
                      cm.SelectedCount == 2, "sel=" + cm.SelectedCount);
                dn.Invoke(cm, new object[] { new MouseEventArgs(MouseButtons.Left, 1, mx, my0, 0) });
                mvm.Invoke(cm, new object[] { new MouseEventArgs(MouseButtons.Left, 0, mx, my1, 0) });
                Check("chart drag: multi-selection previews one delta",
                      Math.Abs(preview - 0.1) < 0.02, "preview=" + preview);
                up.Invoke(cm, new object[] { new MouseEventArgs(MouseButtons.Left, 1, mx, my1, 0) });
                Check("chart drag: multi-selection commits one delta",
                      Math.Abs(delta2 - 0.1) < 0.02, "delta=" + delta2);
                cm.Dispose();

                // 刷选：在空白处拖一个框，把框里的横线都选中
                PreviewCanvas cb = new PreviewCanvas();
                cb.CycleMode = true;
                cb.Editable = true;
                cb.Size = new Size(700, 420);
                cb.SetData(rD, new Config());
                cb.RangeProvider = delegate (int i) { return new double[] { 0.01, 10 }; };
                List<int> brushSel = null;
                cb.SelectionChanged += delegate (List<int> rows) { brushSel = rows; };
                int bsx = (int)cb.XOf(0.05);
                int bsy0 = (int)cb.YOf(2.08);
                int bsy1 = (int)cb.YOf(0.8);
                dn.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bsx, bsy0, 0) });
                mvm.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 0, (int)cb.XOf(0.9), bsy1, 0) });
                up.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, (int)cb.XOf(0.9), bsy1, 0) });
                Check("chart brush: rectangle selects every line inside",
                      brushSel != null && brushSel.Count == 2 && cb.SelectedCount == 2,
                      "sel=" + (brushSel == null ? "null" : brushSel.Count.ToString()));

                // 空白处单击（框很小）= 取消选择
                dn.Invoke(cb, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cb.XOf(0.4), (int)cb.YOf(0.5), 0) });
                up.Invoke(cb, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cb.XOf(0.4), (int)cb.YOf(0.5), 0) });
                Check("chart brush: a click on empty space clears the selection",
                      cb.SelectedCount == 0, "sel=" + cb.SelectedCount);

                // Ctrl+点横线：切换这一行（多选）
                cb.CtrlOverride = true;
                int cx0 = (int)cb.XOf(0.25), cy0 = (int)cb.YOf(1.0);
                int cx1 = (int)cb.XOf(0.75), cy1 = (int)cb.YOf(2.0);
                dn.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, cx0, cy0, 0) });
                up.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, cx0, cy0, 0) });
                dn.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, cx1, cy1, 0) });
                up.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, cx1, cy1, 0) });
                Check("chart brush: Ctrl+click adds a second line", cb.SelectedCount == 2,
                      "sel=" + cb.SelectedCount);
                dn.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, cx0, cy0, 0) });
                up.Invoke(cb, new object[] { new MouseEventArgs(MouseButtons.Left, 1, cx0, cy0, 0) });
                Check("chart brush: Ctrl+click again removes it", cb.SelectedCount == 1,
                      "sel=" + cb.SelectedCount);
                cb.CtrlOverride = false;

                // B1：Ctrl 追加框选时，“选中 N 行”的实时计数必须和最终结果一致（不能重复加已选行）
                cb.SetSelectedRows(new int[] { 0, 1 });
                typeof(PreviewCanvas).GetField("_brushAdd", pb).SetValue(cb, true);
                List<int> baseSel = (List<int>)typeof(PreviewCanvas).GetField("_brushBase", pb).GetValue(cb);
                baseSel.Clear();
                baseSel.Add(0);
                baseSel.Add(1);
                Rectangle all = new Rectangle(0, 0, cb.Width, cb.Height);
                List<int> merged = (List<int>)typeof(PreviewCanvas).GetMethod("BrushSelection", pb)
                    .Invoke(cb, new object[] { all });
                Check("chart brush: Ctrl-add live count is deduplicated",
                      merged != null && merged.Count == 2 && cb.SelectedCount == 2,
                      merged == null ? "null" : "count=" + merged.Count);
                baseSel.Clear();
                typeof(PreviewCanvas).GetField("_brushAdd", pb).SetValue(cb, false);

                cb.Dispose();

                // 只读行（自动行、勾着“维持平均速度”）只能选中、不能拖
                PreviewCanvas cv2 = new PreviewCanvas();
                cv2.CycleMode = true;
                cv2.Editable = true;
                cv2.Size = new Size(700, 420);
                cv2.SetData(rD, new Config());
                cv2.RangeProvider = delegate (int i) { return null; };
                cv2.BatchRangeProvider = delegate { return null; };
                int picked2 = -2;
                cv2.RowPicked += delegate (int i) { picked2 = i; };
                dn.Invoke(cv2, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cv2.XOf(0.25), (int)cv2.YOf(1.0), 0) });
                dn.Invoke(cv2, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cv2.XOf(0.25), (int)cv2.YOf(1.0), 0) });
                mvm.Invoke(cv2, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 0, (int)cv2.XOf(0.25), (int)cv2.YOf(1.8), 0) });
                up.Invoke(cv2, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cv2.XOf(0.25), (int)cv2.YOf(1.8), 0) });
                Check("chart drag: read-only rows select but do not drag",
                      picked2 == 0 && cv2.SelectedRow == 0, "picked=" + picked2);
                cv2.Dispose();

                // 选中时纵轴量程按可行范围扩大（比例不变）→ 出现竖向内容并可滚动
                PreviewCanvas cv3 = new PreviewCanvas();
                cv3.CycleMode = true;
                cv3.Editable = true;
                cv3.Size = new Size(700, 420);
                cv3.SetData(rD, new Config());
                cv3.RangeProvider = delegate (int i) { return new double[] { 0.01, 5.0 }; };
                cv3.BatchRangeProvider = delegate { return new double[] { -5, 5 }; };
                double unit0 = cv3.YOf(0) - cv3.YOf(1);
                dn.Invoke(cv3, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cv3.XOf(0.25), (int)cv3.YOf(1.0), 0) });
                double unit1 = cv3.YOf(0) - cv3.YOf(1);
                Rectangle plot3 = (Rectangle)typeof(PreviewCanvas).GetField("_plot", pb).GetValue(cv3);
                int ch3 = (int)typeof(PreviewCanvas).GetField("_contentH", pb).GetValue(cv3);
                Check("chart drag: selection expands the range but keeps the scale",
                      Math.Abs(unit0 - unit1) < 0.6 && ch3 > plot3.Height + 1,
                      "unit0=" + unit0 + " unit1=" + unit1 + " content=" + ch3 + "/" + plot3.Height);

                // 拖动到绘图区上边缘：自动朝“更高 SV”的方向滚动（_offY 变大）
                int off0 = (int)typeof(PreviewCanvas).GetField("_offY", pb).GetValue(cv3);
                dn.Invoke(cv3, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, (int)cv3.XOf(0.25), (int)cv3.YOf(1.0), 0) });
                for (int k = 0; k < 4; k++)
                    mvm.Invoke(cv3, new object[] {
                        new MouseEventArgs(MouseButtons.Left, 0, (int)cv3.XOf(0.25), plot3.Top + 2, 0) });
                int off1 = (int)typeof(PreviewCanvas).GetField("_offY", pb).GetValue(cv3);
                Check("chart drag: dragging to the top edge scrolls to higher SV", off1 > off0, off0 + "->" + off1);
                kd.Invoke(cv3, new object[] { new KeyEventArgs(Keys.Escape) });
                up.Invoke(cv3, new object[] { new MouseEventArgs(MouseButtons.Left, 1, (int)cv3.XOf(0.25), plot3.Top + 2, 0) });

                // 滚轮向下 = 看更低的 SV（_offY 变小）；拖拽中也能用
                int off2 = (int)typeof(PreviewCanvas).GetField("_offY", pb).GetValue(cv3);
                typeof(PreviewCanvas).GetMethod("OnMouseWheel", pb).Invoke(cv3,
                    new object[] { new MouseEventArgs(MouseButtons.None, 0, 0, 0, -120) });
                int off3 = (int)typeof(PreviewCanvas).GetField("_offY", pb).GetValue(cv3);
                Check("chart drag: wheel scrolls the expanded range", off3 != off2, off2 + "->" + off3);
                cv3.Dispose();
                cv.Dispose();
            }
            catch (Exception ex)
            {
                Check("chart drag: sv", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_48()
        {
            // ---- 50. 图和表联动：选中同一行、松手写回并重算 -----------------
            try
            {
                BindingFlags nf3 = BindingFlags.NonPublic | BindingFlags.Instance;
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_chartdrag_test"));
                MainForm md = new MainForm();
                LoadPatternSample(md);
                PatternGrid gd = (PatternGrid)typeof(MainForm).GetField("_grid", nf3).GetValue(md);
                gd.CreateControl();
                gd.Rows.Clear();
                gd.Rows.Add("", "0.2", "0.5");
                gd.Rows.Add("", "0.4", "1.0");
                typeof(MainForm).GetMethod("Recompute", nf3).Invoke(md, null);

                Result cr = (Result)typeof(MainForm).GetField("_cycleRes", nf3).GetValue(md);
                PreviewCanvas cv = (PreviewCanvas)typeof(MainForm).GetField("_cycle", nf3).GetValue(md);
                List<int> map = (List<int>)typeof(MainForm).GetField("_chartRows", nf3).GetValue(md);
                Check("chart drag: normal tables are editable", cv.Editable && map.Count == cr.Rows.Count,
                      "editable=" + cv.Editable + " map=" + map.Count);

                // 第一行手动行
                int mi = 0;
                while (mi < cr.Rows.Count && cr.Rows[mi].Kind != RowKind.Manual) mi++;
                double total = 0, before = 0;
                foreach (PatternRow pr in cr.Rows) total += pr.Length;
                for (int k = 0; k < mi; k++) before += cr.Rows[k].Length;
                double midT = (before + cr.Rows[mi].Length * 0.5) / total;

                cv.Size = new Size(700, 420);
                cv.SetData(cr, new Config());
                int px = (int)cv.XOf(midT);
                int py = (int)cv.YOf(cr.Rows[mi].Sv);
                MethodInfo dn3 = typeof(PreviewCanvas).GetMethod("OnMouseDown", nf3);
                MethodInfo mv3 = typeof(PreviewCanvas).GetMethod("OnMouseMove", nf3);
                MethodInfo up3 = typeof(PreviewCanvas).GetMethod("OnMouseUp", nf3);

                dn3.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                up3.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                Check("chart drag: the chart selects the matching table row",
                      gd.CurrentCell != null && gd.CurrentCell.RowIndex == map[mi],
                      "row=" + (gd.CurrentCell == null ? -1 : gd.CurrentCell.RowIndex) + " want=" + map[mi]);

                dn3.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                mv3.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(0.8), 0) });
                up3.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(0.8), 0) });
                double got;
                double.TryParse(Convert.ToString(gd.Rows[map[mi]].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out got);
                Check("chart drag: releasing writes the SV and recomputes",
                      Math.Abs(got - 0.8) < 0.01 && gd.AutoIndex() >= 0,
                      "sv=" + got + " auto=" + gd.AutoIndex());

                // ---- 51. 多选 + SV 表头批量拖动条（2026-10-25）-----------
                gd.ClearSelection();
                gd.CurrentCell = gd.Rows[1].Cells[1];
                for (int c = 0; c < gd.Columns.Count; c++)
                {
                    gd.Rows[1].Cells[c].Selected = true;
                    gd.Rows[2].Cells[c].Selected = true;   // 第 0 行是自动行，选两行手动行
                }
                Check("chart drag: grid multi-selection highlights all chart rows",
                      cv.SelectedCount == 2, "sel=" + cv.SelectedCount);
                Check("chart drag: multi-selection shows the header batch bar",
                      gd.BatchMode && gd.BatchHi > gd.BatchLo,
                      "mode=" + gd.BatchMode + " range=" + gd.BatchLo + ".." + gd.BatchHi);

                // 表头拖动条：拖到最右 → 预览 + 松手提交
                gd.Size = new Size(760, 420);

                // A1：几何不依赖“先画一次”——Resize / SetBatchMode 时已经算好
                Rectangle bar = (Rectangle)typeof(PatternGrid).GetField("_batchBar", nf3).GetValue(gd);
                Check("chart drag: batch slider layout is ready before painting",
                      bar.Width > 10, "bar=" + bar);

                // A4：数据格沿用共享字体/键盘工厂，按批准例外融入选中单元格。
                gd.OpenInline(1, 2);
                TextBox inl = (TextBox)typeof(PatternGrid).GetField("_inline", nf3).GetValue(gd);
                Check("chart drag: inline editor uses the shared input style",
                      inl != null && !inl.AutoSize && inl.BorderStyle == BorderStyle.None &&
                      inl.BackColor == gd.Rows[1].Cells[2].InheritedStyle.SelectionBackColor &&
                      Math.Abs(inl.Font.Size - InputStyle.BoxFont.Size) < 0.01f,
                      inl == null ? "null" : "auto=" + inl.AutoSize + " border=" + inl.BorderStyle +
                      " font=" + inl.Font.Size);
                gd.CommitInline();

                // B5：没有正在编辑的格子时，CommitInline 不应多拍撤销快照；真正提交时只拍一次
                int commitStarts = 0;
                gd.CommitStarting += delegate { commitStarts++; };
                gd.CommitInline();
                Check("inline: no editor = no undo snapshot", commitStarts == 0, "starts=" + commitStarts);
                gd.OpenInline(1, 2);
                double exactLo, exactHi;
                gd.CellRange(1, 2, out exactLo, out exactHi);
                double replacement = (exactLo + exactHi) / 2;
                double originalSv = double.Parse(inl.Text, CultureInfo.InvariantCulture);
                if (Math.Abs(replacement - originalSv) < 0.0001) replacement = exactLo + (exactHi - exactLo) / 4;
                inl.Text = replacement.ToString("0.0000", CultureInfo.InvariantCulture);
                gd.CommitInline();
                Check("inline: a real commit snapshots once", commitStarts == 1, "starts=" + commitStarts);

                using (Bitmap gbmp = new Bitmap(gd.Width, gd.Height))
                    gd.DrawToBitmap(gbmp, new Rectangle(0, 0, gbmp.Width, gbmp.Height));
                bar = (Rectangle)typeof(PatternGrid).GetField("_batchBar", nf3).GetValue(gd);
                Check("chart drag: the batch slider is drawn in the merged SV header",
                      bar.Width > 10, "bar=" + bar);

                MethodInfo gDown = typeof(PatternGrid).GetMethod("OnMouseDown", nf3);
                MethodInfo gMove = typeof(PatternGrid).GetMethod("OnMouseMove", nf3);
                MethodInfo gUp = typeof(PatternGrid).GetMethod("OnMouseUp", nf3);
                string beforeRows = "";
                for (int i = 0; i < gd.Rows.Count; i++) beforeRows += gd.Rows[i].Cells[2].Value + (PatternGrid.IsAuto(gd.Rows[i]) ? "A" : "") + ",";
                double lastCommit = double.NaN;
                gd.BatchCommit += delegate (double d) { lastCommit = d; };
                gDown.Invoke(gd, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bar.Left + 2, bar.Top + 2, 0) });
                gMove.Invoke(gd, new object[] { new MouseEventArgs(MouseButtons.Left, 0, bar.Right - 1, bar.Top + 2, 0) });
                double dPreview = gd.BatchDelta;
                gUp.Invoke(gd, new object[] { new MouseEventArgs(MouseButtons.Left, 1, bar.Right - 1, bar.Top + 2, 0) });

                double v0, v1;
                double.TryParse(Convert.ToString(gd.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out v0);
                double.TryParse(Convert.ToString(gd.Rows[2].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out v1);
                Check("chart drag: the batch slider previews before committing",
                      dPreview > 0.1, "preview=" + dPreview);
                Check("chart drag: the batch slider applies one delta to every selected row",
                      v0 > 1.2 && v1 > 1.3, "v0=" + v0 + " v1=" + v1);

                // 表头输入框：输入增量 + 回车 → 同样批量应用
                // 先把两行重置到离 CellRange 边界有余量的值（ApplyBatchDelta 会逐行再夹一次）
                gd.Rows[1].Cells[2].Value = "0.8";
                gd.Rows[2].Cells[2].Value = "1.0";
                typeof(MainForm).GetMethod("Recompute", nf3).Invoke(md, null);
                gd.SetBatchRange(-1, 1);
                gd.SetBatchMode(true);
                TextBox bbox = (TextBox)typeof(PatternGrid).GetField("_batchBox", nf3).GetValue(gd);
                bbox.Text = "+0.1";
                typeof(PatternGrid).GetMethod("CommitBatchBox", nf3).Invoke(gd, null);
                double w0, w1;
                double.TryParse(Convert.ToString(gd.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out w0);
                double.TryParse(Convert.ToString(gd.Rows[2].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out w1);
                Check("chart drag: the header input applies a typed delta",
                      Math.Abs(w0 - 0.9) < 0.001 && Math.Abs(w1 - 1.1) < 0.001,
                      "w0=" + w0 + " w1=" + w1);

                // 表头数值的显示和表格里一样：无边框、4 位小数
                gd.SetBatchRange(-1, 1);
                gd.SetBatchDelta(0.1);
                Check("chart drag: the header value uses the cell format",
                      bbox.Text == "0.1000" && bbox.BorderStyle == BorderStyle.FixedSingle &&
                      bbox.Font.SizeInPoints == InputStyle.BoxFont.SizeInPoints && bbox.Height > 20,
                      "text=" + bbox.Text + " border=" + bbox.BorderStyle +
                      " font=" + bbox.Font.SizeInPoints + " h=" + bbox.Height);

                // A5：表格与引擎不同步（这里故意删掉自动行）时，映射返回 -1 并计数，不再静默错位
                int autoIx = gd.AutoIndex();
                if (autoIx >= 0)
                {
                    gd.Rows.RemoveAt(autoIx);
                    Result crNow = (Result)typeof(MainForm).GetField("_cycleRes", nf3).GetValue(md);
                    List<int> missMap = (List<int>)typeof(MainForm).GetMethod("MapChartRows", nf3)
                        .Invoke(md, new object[] { crNow });
                    int missCount = (int)typeof(MainForm).GetField("_chartMapMissing", nf3).GetValue(md);
                    Check("chart drag: missing auto row is reported instead of silently mis-mapped",
                          missMap.Contains(-1) && missCount > 0,
                          "miss=" + missCount + " map=" + string.Join(",", missMap.ConvertAll(delegate (int v) { return v.ToString(); }).ToArray()));
                    typeof(MainForm).GetMethod("Recompute", nf3).Invoke(md, null);
                }

                // 映射表不能拖
                typeof(MainForm).GetMethod("NewTableOfKind", nf3).Invoke(md, new object[] { true });
                typeof(MainForm).GetMethod("Recompute", nf3).Invoke(md, null);
                Check("chart drag: mapping tables are not editable", !cv.Editable, "" + cv.Editable);

                md.Dispose();
            }
            catch (Exception ex)
            {
                Check("chart drag: main form", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_49()
        {
            // ---- 52. 撤销上下文隔离 + 映射表不写单表状态（2026-10-26）--------
            try
            {
                BindingFlags nf5 = BindingFlags.NonPublic | BindingFlags.Instance;
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_state_test"));
                MainForm mu = new MainForm();
                OaCall(mu, "NewSheet");
                PatternGrid grid = (PatternGrid)Field(mu, "_grid", nf5);
                var notes = (TextBox)Field(mu, "_notes", nf5);
                int rows = grid.Rows.Count;
                OaCall(mu, "InsertRowAt", 0);
                OaCall(mu, "SwitchSheet", 0);
                OaCall(mu, "SwitchSheet", 1);
                OaCall(mu, "NewTableOfKind", false);
                notes.Text = "1000";
                OaCall(mu, "SwitchTable", 0);
                OaCall(mu, "NewDoc");
                OaCall(mu, "SwitchDoc", 0);
                Check("undo: sheet/table/project switches preserve edits", grid.Rows.Count == rows + 1, "");
                T295C3ProcessCmdKey(mu, Keys.Control | Keys.Z);
                Check("undo: table restore leaves shared notes intact", grid.Rows.Count == rows && notes.Text == "1000", "");
                OaCall(mu, "DeleteRowAt", -1);
                OaCall(mu, "SetAutoRowTo", -1);
                OaCall(mu, "SplitRows", new List<int>(), 1);
                OaCall(mu, "SetSecondAuto", -1);
                OaCall(mu, "CancelSecondAuto", -1);
                OaCall(mu, "SmoothSelectedRows");
                OaCall(mu, "SmoothSelectedRowsSecond");
                T295C3ProcessCmdKey(mu, Keys.Control | Keys.Shift | Keys.Z);
                Check("redo: invalid edits preserve redo", grid.Rows.Count == rows + 1, "");
                T295C3ProcessCmdKey(mu, Keys.Control | Keys.Z);
                OaCall(mu, "InsertRowAt", 0);
                T295C3ProcessCmdKey(mu, Keys.Control | Keys.Y);
                Check("redo: fresh edit abandons redo", grid.Rows.Count == rows + 1, "");
                var notesKey = notes.GetType().GetMethod("ProcessCmdKey", nf5);
                notesKey.Invoke(notes, new object[] { new Message(), Keys.Control | Keys.Z });
                Check("undo: notes history shared by sheet", notes.Text == "", notes.Text);
                notesKey.Invoke(notes, new object[] { new Message(), Keys.Control | Keys.Y });
                Check("redo: notes history independent from table", notes.Text == "1000", notes.Text);
                TextBox baseBox = (TextBox)Field(mu, "_base", nf5);
                string oldBase = baseBox.Text;
                OaCall(mu, "CaptureParamPreEdit");
                baseBox.Text = "2";
                OaCall(mu, "SwitchTable", 1);
                OaCall(mu, "CommitParamPreEdit");
                string nextBase = baseBox.Text;
                OaCall(mu, "DoUndo");
                Check("undo: late parameter blur cannot overwrite another table", nextBase == baseBox.Text, baseBox.Text);
                OaCall(mu, "SwitchTable", 0);
                var textMessage = Message.Create(baseBox.Handle, 256, IntPtr.Zero, IntPtr.Zero);
                object[] route = { textMessage, Keys.Control | Keys.Z };
                bool consumed = (bool)typeof(MainForm).GetMethod("ProcessCmdKey", nf5).Invoke(mu, route);
                Check("undo: parameter text retains native shortcuts", !consumed && baseBox.Text == "2", baseBox.Text);
                OaCall(mu, "DoUndo");
                Check("undo: switch records pending parameter against original table", baseBox.Text == oldBase, baseBox.Text);
                OaCall(mu, "DetachEditor", MainForm.EditorView.Pattern);
                var detached = (Form)Field(mu, "_patternWindow", nf5);
                mu.SwitchView(MainForm.EditorView.Beatmap);
                var patternMessage = Message.Create(grid.Handle, 256, IntPtr.Zero, IntPtr.Zero);
                object[] detachedKey = { patternMessage, Keys.Control | Keys.Y };
                bool patternRedo = (bool)detached.GetType().GetMethod("ProcessCmdKey", nf5).Invoke(detached, detachedKey);
                Check("redo: detached pattern routes by originating window", patternRedo && baseBox.Text == "2", baseBox.Text);
                detached.Close();
                mu.SwitchView(MainForm.EditorView.Pattern);

                OaCall(mu, "NewTableOfKind", true);
                mu.SvTrackProject.Dirty = true;
                typeof(MainForm).GetMethod("SaveState", nf5).Invoke(mu, new object[] { true });
                string state = System.IO.File.ReadAllText(Store.StatePath(), Encoding.UTF8);
                Check("state: mapping table does not write a stale normal pattern",
                      state.IndexOf("pattern=") < 0 && state.IndexOf("base=") < 0,
                      state.Length > 60 ? state.Substring(0, 60) : state);

                mu.Dispose();
            }
            catch (Exception ex)
            {
                Check("state: undo/state isolation", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_50()
        {
            // ---- 53. 模型/引擎/对话框审查建议（2026-10-26）------------------
            try
            {
                Check("rule: Exists distinguishes known/unknown ids",
                      MapRules.Exists("keep") && MapRules.Exists("exp") && !MapRules.Exists("no-such-rule"),
                      "");

                List<double[]> lsrc = new List<double[]>();
                lsrc.Add(new double[] { 0.5, 1.0 });
                double llo, lhi;
                bool lopen;
                bool lok = DropFrameRule.LengthRange(lsrc, 5.0, true, out llo, out lhi, out lopen);
                Check("rule: rel length upper bound from SV is closed",
                      lok && lhi < 0.99 && !lopen, "hi=" + lhi + " open=" + lopen);
                lok = DropFrameRule.LengthRange(lsrc, 1.0, true, out llo, out lhi, out lopen);
                Check("rule: rel length cap 0.99 stays open",
                      lok && Math.Abs(lhi - 0.99) < 1e-9 && lopen,
                      "hi=" + lhi + " open=" + lopen);

                Check("osu: empty note list gives empty editor text",
                      OsuFile.ToEditorText(new List<NoteInfo>()) == "", "");

                List<NoteInfo> sameTimes = new List<NoteInfo>();
                sameTimes.Add(new NoteInfo { Time = 1000, Column = 0 });
                sameTimes.Add(new NoteInfo { Time = 1000, Column = 1 });
                Check("dialog: duplicate times are not enough",
                      !OsuImportForm.HasTwoTimes(sameTimes), "same");
                sameTimes.Add(new NoteInfo { Time = 2000, Column = 0 });
                Check("dialog: two distinct times are enough",
                      OsuImportForm.HasTwoTimes(sameTimes), "distinct");
            }
            catch (Exception ex)
            {
                Check("model/engine suggestions", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_51()
        {
            // ---- 54. B4 强类型行：.svproj 文本保持不变（golden）----------------
            try
            {
                Doc gd = new Doc();
                gd.Sheets.Add(new Sheet("图案 A"));
                Sheet gs = gd.Sheets[0];
                gs.Notes = "a|b;c";
                gs.SplitRatio = 0.6f;
                gs.ParamsCollapsed = false;

                PatternTable gn = new PatternTable("普通");
                gn.Kind = TableKind.Normal;
                gn.Base = 2.5; gn.Offset = 12.5; gn.Effects = 1; gn.Meter = 7; gn.Hide = 2; gn.KeepAvg = false;
                gn.AutoPos = 1;
                gn.LastAutoSv = 1.2345;
                gn.Rows.Add(new NormalRow("0.2", "0.3"));
                gn.Rows.Add(new NormalRow("0.4", "1.2", true));
                gs.Tables.Add(gn);

                PatternTable gm = new PatternTable("映射");
                gm.Kind = TableKind.Mapping;
                gm.Base = 3;
                gm.Rows.Add(new MappingRow("普通", "1", "keep", ""));
                gm.Rows.Add(new MappingRow("普通", "2", "drop", "hi;sv;abs;0.1;0.2"));
                gs.Tables.Add(gm);
                gs.ActiveTable = 1;

                string gpath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_golden.svproj");
                ProjectFile.Save(gd, gpath);
                string got = System.IO.File.ReadAllText(gpath, Encoding.UTF8).Replace("\r\n", "\n").TrimEnd('\n');

                string want = string.Join("\n", new string[] {
                    "svproj 1",
                    "active=0",
                    "sheet=图案 A",
                    "sheetid=" + gs.Id,
                    "table=普通",
                    "kind=normal",
                    "tbase=2.5",
                    "toffset=12.5",
                    "teffects=1",
                    "tmeter=7",
                    "thide=2",
                    "tkeepavg=0",
                    "rows=0.2|0.3;0.4|1.2|2",
                    "autopos=1",
                    "tautosv=1.2345",
                    "table=映射",
                    "kind=map",
                    "tbase=3",
                    "toffset=0",
                    "teffects=0",
                    "tmeter=4",
                    "thide=0",
                    "tkeepavg=1",
                    "rows=5pmu6YCa|1|keep|;5pmu6YCa|2|drop|aGk7c3Y7YWJzOzAuMTswLjI=",
                    "tableactive=1",
                    "notes=YXxiO2M=",
                    "split=0.6",
                    "collapsed=0",
                });
                Check("rows: .svproj writes stable pattern identity and typed rows", got == want,
                      got.Length + " vs " + want.Length);

                Doc back = ProjectFile.Load(gpath);
                NormalRow nb = back.Sheets[0].Tables[0].Rows[1] as NormalRow;
                MappingRow mb2 = back.Sheets[0].Tables[1].Rows[1] as MappingRow;
                Check("rows: typed round-trip keeps NormalRow/MappingRow",
                      nb != null && nb.Second && back.Sheets[0].Tables[0].LastAutoSv == 1.2345 && mb2 != null &&
                      mb2.SourceTable == "普通" && mb2.SourceRow == "2" &&
                      mb2.RuleId == "drop" && mb2.Params == "hi;sv;abs;0.1;0.2",
                      (nb == null ? "normal null" : "second=" + nb.Second) +
                      (mb2 == null ? " map null" : " map=" + mb2.RuleId));
                System.IO.File.Delete(gpath);
            }
            catch (Exception ex)
            {
                Check("rows: typed golden", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_52()
        {
            // ---- 55. 图表行映射：空白/非法/0 行不再错位（2026-10-26）--------
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "sp_chartmap_" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                MainForm m = new MainForm();
                PatternGrid g = (PatternGrid)typeof(MainForm).GetField("_grid", nf).GetValue(m);
                g.CreateControl();
                MethodInfo recompute = typeof(MainForm).GetMethod("Recompute", nf);
                MethodInfo onChartSel = typeof(MainForm).GetMethod("OnChartSelectionChanged", nf);
                FieldInfo autoField = typeof(MainForm).GetField("_autoRowIndex", nf);

                // 用例 1：中间夹一个空白行（长度、SV 都空）
                g.Rows.Clear();
                g.Rows.Add("", "0.2", "4");
                g.Rows.Add("", "", "");
                g.Rows.Add("", "0.5", "1");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);

                Result cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                List<int> map = (List<int>)typeof(MainForm).GetField("_chartRows", nf).GetValue(m);
                int manual0 = -1, manual1 = -1;
                for (int i = 0; i < cr.Rows.Count; i++)
                {
                    if (cr.Rows[i].Kind != RowKind.Manual) continue;
                    if (manual0 < 0) manual0 = i; else manual1 = i;
                }
                Check("chart map: blank row is skipped",
                      map.Count == cr.Rows.Count && manual0 >= 0 && manual1 >= 0 &&
                      map[manual0] == 0 && map[manual1] == 2,
                      "map=" + string.Join(",", map.ConvertAll(q => q.ToString()).ToArray()));
                int missing = (int)typeof(MainForm).GetField("_chartMapMissing", nf).GetValue(m);
                Check("chart map: no false missing warning", missing == 0, "missing=" + missing);

                // 图上选第二条线 → 表格应选中真正的第 2 行（不是空白行）
                List<int> sel = new List<int>();
                sel.Add(manual1);
                onChartSel.Invoke(m, new object[] { sel });
                Check("chart map: selecting the second line selects the real row",
                      g.CurrentCell != null && g.CurrentCell.RowIndex == 2,
                      "row=" + (g.CurrentCell == null ? -1 : g.CurrentCell.RowIndex));

                // 用例 2：非法文本（abc）行
                g.Rows.Clear();
                g.Rows.Add("", "abc", "4");
                g.Rows.Add("", "0.5", "1");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                map = (List<int>)typeof(MainForm).GetField("_chartRows", nf).GetValue(m);
                manual0 = -1;
                for (int i = 0; i < cr.Rows.Count; i++)
                    if (cr.Rows[i].Kind == RowKind.Manual) { manual0 = i; break; }
                Check("chart map: invalid text row is skipped",
                      manual0 >= 0 && map.Count == cr.Rows.Count && map[manual0] == 1,
                      "map=" + string.Join(",", map.ConvertAll(q => q.ToString()).ToArray()));

                // 用例 3：0 长度行（Recompute 会收进 pattern，但引擎要求长度/SV 都 > 0，会丢掉）
                g.Rows.Clear();
                g.Rows.Add("", "0", "1");
                g.Rows.Add("", "0.5", "1");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                map = (List<int>)typeof(MainForm).GetField("_chartRows", nf).GetValue(m);
                manual0 = -1;
                for (int i = 0; i < cr.Rows.Count; i++)
                    if (cr.Rows[i].Kind == RowKind.Manual) { manual0 = i; break; }
                Check("chart map: zero-length row is skipped like the engine",
                      manual0 >= 0 && map.Count == cr.Rows.Count && map[manual0] == 1,
                      "map=" + string.Join(",", map.ConvertAll(q => q.ToString()).ToArray()));
            }
            catch (Exception ex)
            {
                Check("chart map: blank/invalid/zero rows", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_53()
        {
            // ---- 56. 选中后即可拖动：刷选/表格选中/平移后不再要求补一次点击（2026-10-26）----
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "sp_dragsel_" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                MainForm m = new MainForm();
                PatternGrid g = (PatternGrid)typeof(MainForm).GetField("_grid", nf).GetValue(m);
                g.CreateControl();
                MethodInfo recompute = typeof(MainForm).GetMethod("Recompute", nf);
                FieldInfo autoField = typeof(MainForm).GetField("_autoRowIndex", nf);
                MethodInfo dn = typeof(PreviewCanvas).GetMethod("OnMouseDown", nf);
                MethodInfo mv = typeof(PreviewCanvas).GetMethod("OnMouseMove", nf);
                MethodInfo up = typeof(PreviewCanvas).GetMethod("OnMouseUp", nf);

                g.Rows.Clear();
                g.Rows.Add("", "0.2", "1.0");
                g.Rows.Add("", "0.4", "1.0");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);

                Result cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                PreviewCanvas cv = (PreviewCanvas)typeof(MainForm).GetField("_cycle", nf).GetValue(m);
                cv.Size = new Size(700, 420);

                // 表格选中对应行（不是点图）→ 图上也选中；平移/缩放后仍保持
                g.ClearSelection();
                g.Rows[1].Cells[2].Selected = true;
                Check("drag after selection: grid selection reaches the chart",
                      cv.SelectedCount == 1, "sel=" + cv.SelectedCount);
                cv.ResetZoom();
                Check("drag after selection: selection survives reset",
                      cv.SelectedCount == 1, "sel=" + cv.SelectedCount);

                // 按表格第 1 行在 _chartRows 里的图表下标，找它对应的横线
                List<int> cmap = (List<int>)typeof(MainForm).GetField("_chartRows", nf).GetValue(m);
                double total = 0;
                foreach (PatternRow p in cr.Rows) total += p.Length;
                int mi = -1;
                for (int k = 0; k < cmap.Count && k < cr.Rows.Count; k++)
                    if (cmap[k] == 1 && cr.Rows[k].Kind == RowKind.Manual) { mi = k; break; }
                double before = 0;
                for (int k = 0; k < mi; k++) before += cr.Rows[k].Length;
                double midT = (before + cr.Rows[mi].Length * 0.5) / total;
                int px = (int)cv.XOf(midT);
                int py = (int)cv.YOf(cr.Rows[mi].Sv);

                // 不补点击，直接按下已选中的横线并拖
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(0.8), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(0.8), 0) });
                double got;
                double.TryParse(Convert.ToString(g.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out got);
                Check("drag after selection: table-selected line drags without an extra click",
                      Math.Abs(got - 0.8) < 0.05, "sv=" + got);

                // 刷选后用同一手势拖：先全选，再按其中一条线
                g.Rows[0].Cells[2].Value = "1.0";
                g.Rows[1].Cells[2].Value = "1.0";
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                cv.SetData(cr, (Config)typeof(MainForm).GetField("_cfg", nf).GetValue(m));
                total = 0;
                foreach (PatternRow p in cr.Rows) total += p.Length;
                mi = -1;
                for (int i = 0; i < cr.Rows.Count; i++)
                    if (cr.Rows[i].Kind == RowKind.Manual) { mi = i; break; }
                before = 0;
                for (int k = 0; k < mi; k++) before += cr.Rows[k].Length;
                midT = (before + cr.Rows[mi].Length * 0.5) / total;
                px = (int)cv.XOf(midT);
                py = (int)cv.YOf(cr.Rows[mi].Sv);

                Rectangle plot = (Rectangle)typeof(PreviewCanvas).GetField("_plot", nf).GetValue(cv);
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, plot.Left + 2, plot.Top + 2, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, plot.Right - 2, plot.Bottom - 2, 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, plot.Right - 2, plot.Bottom - 2, 0) });
                Check("drag after selection: brush selects both manual lines",
                      cv.SelectedCount >= 2, "sel=" + cv.SelectedCount);

                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, py, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, px, (int)cv.YOf(0.9), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, px, (int)cv.YOf(0.9), 0) });
                double v0, v1;
                double.TryParse(Convert.ToString(g.Rows[0].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out v0);
                double.TryParse(Convert.ToString(g.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out v1);
                Check("drag after selection: brush-selected lines drag together",
                      v0 < 0.99 && v1 < 0.99, "v0=" + v0 + " v1=" + v1);

                // Ctrl 多选后直接拖
                g.Rows[0].Cells[2].Value = "1.0";
                g.Rows[1].Cells[2].Value = "1.2";
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                total = 0;
                foreach (PatternRow p in cr.Rows) total += p.Length;
                int m0 = -1, m1 = -1;
                for (int i = 0; i < cr.Rows.Count; i++)
                {
                    if (cr.Rows[i].Kind != RowKind.Manual) continue;
                    if (m0 < 0) m0 = i; else if (m1 < 0) m1 = i;
                }
                double pre0 = 0;
                for (int k = 0; k < m0; k++) pre0 += cr.Rows[k].Length;
                double pre1 = 0;
                for (int k = 0; k < m1; k++) pre1 += cr.Rows[k].Length;
                int x0 = (int)cv.XOf((pre0 + cr.Rows[m0].Length * 0.5) / total);
                int x1 = (int)cv.XOf((pre1 + cr.Rows[m1].Length * 0.5) / total);
                int y0 = (int)cv.YOf(cr.Rows[m0].Sv);
                int y1 = (int)cv.YOf(cr.Rows[m1].Sv);

                cv.CtrlOverride = true;
                cv.ClearRowSelection();
                g.ClearSelection();
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x0, y0, 0) });
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x1, y1, 0) });
                cv.CtrlOverride = false;
                Check("drag after selection: Ctrl+click selects both lines",
                      cv.SelectedCount == 2, "sel=" + cv.SelectedCount);

                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x0, y0, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, x0, (int)cv.YOf(0.9), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, x0, (int)cv.YOf(0.9), 0) });
                double.TryParse(Convert.ToString(g.Rows[0].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out v0);
                double.TryParse(Convert.ToString(g.Rows[1].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out v1);
                Check("drag after selection: Ctrl-selected lines drag together",
                      v0 < 0.99 && v1 < 1.19, "v0=" + v0 + " v1=" + v1);
            }
            catch (Exception ex)
            {
                Check("drag after selection", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_54()
        {
            // ---- 57. 单周期滚动条按需 / 自动行可拖 / 第二补齐解算长度 > 1e-6（2026-10-26）----
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "sp_autodrag_" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                MainForm m = new MainForm();
                PatternGrid g = (PatternGrid)typeof(MainForm).GetField("_grid", nf).GetValue(m);
                PreviewCanvas cv = (PreviewCanvas)typeof(MainForm).GetField("_cycle", nf).GetValue(m);
                CheckBox keep = (CheckBox)typeof(MainForm).GetField("_keepAvg", nf).GetValue(m);
                g.CreateControl();
                MethodInfo recompute = typeof(MainForm).GetMethod("Recompute", nf);
                MethodInfo dn = typeof(PreviewCanvas).GetMethod("OnMouseDown", nf);
                MethodInfo mv = typeof(PreviewCanvas).GetMethod("OnMouseMove", nf);
                MethodInfo up = typeof(PreviewCanvas).GetMethod("OnMouseUp", nf);
                FieldInfo autoField = typeof(MainForm).GetField("_autoRowIndex", nf);

                // 1) No empty scrollbar; preserve navigation for real Y overflow.
                g.Rows.Clear();
                g.Rows.Add("", "0.2", "1");
                g.Rows.Add("", "0.3", "1");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                // 单独的 canvas 没有隐藏的父窗口，Visible 才是真实值（挂在未 Show 的 MainForm 上会被父级压成 false）
                PreviewCanvas solo = new PreviewCanvas();
                solo.CycleMode = true;
                solo.Size = new Size(520, 320);
                solo.Visible = true;
                solo.CreateControl();
                solo.SetData((Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m), new Config());
                VScrollBar vs = (VScrollBar)typeof(PreviewCanvas).GetField("_vs", nf).GetValue(solo);
                Check("cycle chart: no vertical scrollbar without overflow", !vs.Visible,
                      "visible=" + vs.Visible);
                solo.ZoomInY();
                Check("cycle chart: Y zoom exposes a usable scrollbar", vs.Visible && vs.Maximum >= vs.LargeChange,
                      "visible=" + vs.Visible + " max=" + vs.Maximum + " page=" + vs.LargeChange);
                solo.ResetZoom();
                Check("cycle chart: reset removes empty vertical scrollbar", !vs.Visible,
                      "visible=" + vs.Visible);
                solo.Dispose();

                // 2) 第二补齐：自动行/第二补齐行的 SV 都可写，且解出的两段长度 > 1e-6
                g.Rows.Clear();
                g.Rows.Add("", "0.2", "0.5");
                g.Rows.Add("", "0.3", "0.5");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                int autoI = g.AutoIndex();
                if (autoI >= 0) g.Rows[autoI].Cells[2].Value = "1";
                g.Rows[1].Cells[2].Value = "2";
                typeof(MainForm).GetMethod("SetSecondAuto", nf).Invoke(m, new object[] { 1 });
                recompute.Invoke(m, null);

                Result cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                autoI = g.AutoIndex();
                int secI = g.SecondIndex();
                Check("second fill: auto/second SV are editable",
                      autoI >= 0 && secI == 1 &&
                      !g.Rows[autoI].Cells[2].ReadOnly && !g.Rows[secI].Cells[2].ReadOnly,
                      "auto=" + autoI + " sec=" + secI);
                Check("second fill: solved lengths are above 1e-6",
                      cr.HasSecond && cr.AutoLength > 1e-6 && cr.SecondLength > 1e-6,
                      "autoLen=" + cr.AutoLength + " secLen=" + cr.SecondLength);

                // 取值范围本身也要把“解出的长度 > 1e-6”作为边界，不能只靠事后夹值
                double manLen = 0, manSv = 0;
                for (int i = 0; i < g.Rows.Count; i++)
                {
                    DataGridViewRow r = g.Rows[i];
                    if (r.IsNewRow || PatternGrid.IsAuto(r) || PatternGrid.IsSecond(r)) continue;
                    double dl, ds;
                    if (!double.TryParse(Convert.ToString(r.Cells[1].Value, CultureInfo.InvariantCulture),
                            NumberStyles.Float, CultureInfo.InvariantCulture, out dl)) continue;
                    if (!double.TryParse(Convert.ToString(r.Cells[2].Value, CultureInfo.InvariantCulture),
                            NumberStyles.Float, CultureInfo.InvariantCulture, out ds)) continue;
                    manLen += dl;
                    manSv += dl * ds;
                }
                double rr = 1 - manLen;
                double qq = g.BaseSpeed - manSv;
                double secSvNow, autoSvNow;
                double.TryParse(Convert.ToString(g.Rows[secI].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out secSvNow);
                double.TryParse(Convert.ToString(g.Rows[autoI].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out autoSvNow);

                double alo, ahi, slo, shi;
                g.CellRange(autoI, 2, out alo, out ahi);
                double secAtLo = (qq - rr * alo) / (secSvNow - alo);
                double secAtHi = (qq - rr * ahi) / (secSvNow - ahi);
                Check("second fill: auto SV range keeps both lengths above 1e-6",
                      ahi > alo && secAtLo > 1e-6 && rr - secAtLo > 1e-6 &&
                      secAtHi > 1e-6 && rr - secAtHi > 1e-6,
                      "range=" + alo + ".." + ahi + " secLo=" + secAtLo + " secHi=" + secAtHi);

                g.CellRange(secI, 2, out slo, out shi);
                double autoAtLo = (qq - rr * autoSvNow) / (slo - autoSvNow);
                double autoAtHi = (qq - rr * autoSvNow) / (shi - autoSvNow);
                Check("second fill: second SV range keeps both lengths above 1e-6",
                      shi > slo && autoAtLo > 1e-6 && rr - autoAtLo > 1e-6 &&
                      autoAtHi > 1e-6 && rr - autoAtHi > 1e-6,
                      "range=" + slo + ".." + shi + " autoLo=" + autoAtLo + " autoHi=" + autoAtHi);

                // 自动行的 SV 改变后，两段长度重新解且仍 > 1e-6
                List<int> map = (List<int>)typeof(MainForm).GetField("_chartRows", nf).GetValue(m);
                int autoChart = -1;
                for (int k = 0; k < map.Count; k++)
                    if (map[k] == autoI && cr.Rows[k].Kind == RowKind.Auto) { autoChart = k; break; }
                double total = 0;
                foreach (PatternRow p in cr.Rows) total += p.Length;
                double pre = 0;
                for (int k = 0; k < autoChart; k++) pre += cr.Rows[k].Length;
                int ax = (int)cv.XOf((pre + cr.Rows[autoChart].Length * 0.5) / total);
                int ay = (int)cv.YOf(cr.Rows[autoChart].Sv);

                g.ClearSelection();
                g.Rows[autoI].Cells[2].Selected = true;
                Check("second fill: selecting the auto row highlights it on the chart",
                      cv.SelectedCount == 1, "sel=" + cv.SelectedCount);

                double beforeAuto = cr.Rows[autoChart].Sv;
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, ax, ay, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, ax, (int)cv.YOf(beforeAuto + 0.2), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, ax, (int)cv.YOf(beforeAuto + 0.2), 0) });
                cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                double afterAuto;
                double.TryParse(Convert.ToString(g.Rows[autoI].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out afterAuto);
                Check("second fill: the auto line can be dragged",
                      afterAuto > beforeAuto + 0.01 && cr.AutoLength > 1e-6 && cr.SecondLength > 1e-6,
                      "before=" + beforeAuto + " after=" + afterAuto +
                      " autoLen=" + cr.AutoLength + " secLen=" + cr.SecondLength);

                // 3) 不勾维持平均速度：自动行的 SV 也可拖
                g.Rows.Clear();
                g.Rows.Add("", "0.2", "1");
                g.Rows.Add("", "0.3", "1");
                keep.Checked = false;
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);
                autoI = g.AutoIndex();
                cr = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                map = (List<int>)typeof(MainForm).GetField("_chartRows", nf).GetValue(m);
                autoChart = -1;
                for (int k = 0; k < map.Count; k++)
                    if (map[k] == autoI && cr.Rows[k].Kind == RowKind.Auto) { autoChart = k; break; }
                total = 0;
                foreach (PatternRow p in cr.Rows) total += p.Length;
                pre = 0;
                for (int k = 0; k < autoChart; k++) pre += cr.Rows[k].Length;
                ax = (int)cv.XOf((pre + cr.Rows[autoChart].Length * 0.5) / total);
                ay = (int)cv.YOf(cr.Rows[autoChart].Sv);
                g.ClearSelection();
                g.Rows[autoI].Cells[2].Selected = true;
                double before2 = cr.Rows[autoChart].Sv;
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, ax, ay, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, ax, (int)cv.YOf(before2 + 0.2), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, ax, (int)cv.YOf(before2 + 0.2), 0) });
                double after2;
                double.TryParse(Convert.ToString(g.Rows[autoI].Cells[2].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out after2);
                Check("no keep-average: the auto line can be dragged",
                      after2 > before2 + 0.01, "before=" + before2 + " after=" + after2);
                keep.Checked = true;
            }
            catch (Exception ex)
            {
                Check("cycle chart: scrollbar/auto drag/second range", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

    }
}
