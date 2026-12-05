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
        static void RunSection_28()
        {
            // ---- 30. 一级平滑 -------------------------------------------------
            try
            {
                double NaN = double.NaN;
                string whyS;
                double[] sA = SvEngine.SmoothFirstOrder(new double[] { 1, 2 }, new double[] { 0, 2 }, 0, 0, 1);
                Check("smooth: hand case A (both ends fixed)",
                      SmoothOk(new double[] { 1, 2 }, sA, 4, out whyS) &&
                      Math.Abs(sA[0] - 4.0 / 3) < 3e-4 && Math.Abs(sA[1] - 4.0 / 3) < 3e-4,
                      whyS + " " + DumpVals(sA));

                double[] sB = SvEngine.SmoothFirstOrder(new double[] { 1, 1 }, new double[] { 0, 2 }, 0, NaN, 0);
                Check("smooth: hand case B (no next row)",
                      SmoothOk(new double[] { 1, 1 }, sB, 2, out whyS) &&
                      Math.Abs(sB[0] - 2.0 / 3) < 3e-4 && Math.Abs(sB[1] - 4.0 / 3) < 3e-4,
                      whyS + " " + DumpVals(sB));

                double[] sC = SvEngine.SmoothFirstOrder(new double[] { 1, 1, 1 }, new double[] { 0, 3, 0 }, NaN, NaN, 0);
                Check("smooth: no neighbours flattens the block",
                      Math.Abs(sC[0] - 1) < 1e-9 && Math.Abs(sC[1] - 1) < 1e-9 && Math.Abs(sC[2] - 1) < 1e-9,
                      DumpVals(sC));

                double[] sD = SvEngine.SmoothFirstOrder(new double[] { 1, 1, 1 },
                                                        new double[] { 0.5, 2, 0.5 }, 0, 0, 1);
                Check("smooth: hand case D (three rows)",
                      Math.Abs(sD[0] - 0.75) < 1e-5 && Math.Abs(sD[1] - 1.5) < 1e-5 && Math.Abs(sD[2] - 0.75) < 1e-5,
                      sD[0].ToString("0.######") + "," + sD[1].ToString("0.######") + "," + sD[2].ToString("0.######"));

                double[] sE = SvEngine.SmoothFirstOrder(new double[] { 2, 1 }, new double[] { 3, 3 }, 1, NaN, 0);
                Check("smooth: hand case E (uneven lengths)",
                      SmoothOk(new double[] { 2, 1 }, sE, 9, out whyS) &&
                      Math.Abs(sE[0] - 2.7143) < 3e-4 && Math.Abs(sE[1] - 3.5714) < 3e-4,
                      whyS + " " + DumpVals(sE));

                // 带上界 [0.01,10]：原来会冲到 13.49 的例子，现在峰值贴住 10
                double[] sBox = SvEngine.SmoothFirstOrder(new double[] { 1, 1, 1 },
                                                          new double[] { 9, 9, 9 }, 0.02, 0.02, 1);
                Check("smooth: upper bound caps the peak",
                      SmoothOk(new double[] { 1, 1, 1 }, sBox, 27, out whyS) &&
                      Math.Abs(sBox[1] - 10) < 1e-9 && Math.Abs(sBox[0] - 8.5) < 3e-4,
                      whyS + " " + DumpVals(sBox));

                // 段内平均本身就超过 10：无解
                double[] sNone = SvEngine.SmoothFirstOrder(new double[] { 1, 1, 1 },
                                                           new double[] { 12, 12, 12 }, 1, 1, 1);
                Check("smooth: average beyond the bound has no solution", sNone == null, null);

                // Σ(长度×SV) 不变
                double sum0 = 0, sum1 = 0;
                double[] lenS = new double[] { 1, 2, 3 };
                double[] svS = new double[] { 3, 0.5, 4 };
                for (int i = 0; i < lenS.Length; i++) sum0 += lenS[i] * svS[i];
                double[] sF = SvEngine.SmoothFirstOrder(lenS, svS, 1, 2, 1);
                for (int i = 0; i < lenS.Length; i++) sum1 += lenS[i] * sF[i];
                Check("smooth: weighted sum is preserved", Math.Abs(sum0 - sum1) < 1e-9,
                      sum0 + " -> " + sum1);

                // 界面：连续多行才行
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_smooth_test"));
                MainForm msm = new MainForm();
                BindingFlags pv8 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gm = (PatternGrid)typeof(MainForm).GetField("_grid", pv8).GetValue(msm);
                MethodInfo mRe8 = typeof(MainForm).GetMethod("Recompute", pv8);
                MethodInfo mCanSmooth = typeof(MainForm).GetMethod("CanSmoothRows", pv8);
                MethodInfo mRows2 = typeof(MainForm).GetMethod("RowsToSplit", pv8);
                MethodInfo mSel8 = typeof(PatternGrid).GetMethod("SelectRowForClick", BindingFlags.NonPublic | BindingFlags.Instance);
                MethodInfo mSmooth = typeof(MainForm).GetMethod("SmoothSelectedRows", pv8);

                gm.Rows.Clear();
                gm.Rows.Add("", "0.2", "1");
                gm.Rows.Add("", "0.2", "4");
                gm.Rows.Add("", "0.2", "1");
                gm.CurrentCell = gm.Rows[0].Cells[1];
                mRe8.Invoke(msm, null);

                int m0 = -1, m1 = -1, m2 = -1;
                for (int i = 0; i < gm.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(gm.Rows[i])) continue;
                    if (m0 < 0) m0 = i; else if (m1 < 0) m1 = i; else m2 = i;
                }

                gm.ClearSelection();
                gm.CurrentCell = gm.Rows[m0].Cells[1];
                gm.Rows[m0].Cells[1].Selected = true;
                mSel8.Invoke(gm, new object[] { m1, false });
                Check("smooth: contiguous rows are smoothable",
                      gm.MultiRowSelected && (bool)mCanSmooth.Invoke(msm, new object[] { mRows2.Invoke(msm, null) }),
                      "multi=" + gm.MultiRowSelected);

                // 非连续（m0 + m2）→ 不允许
                gm.ClearSelection();
                gm.CurrentCell = gm.Rows[m0].Cells[1];
                gm.Rows[m0].Cells[1].Selected = true;
                mSel8.Invoke(gm, new object[] { m2, false });
                Check("smooth: non-contiguous rows are rejected",
                      !(bool)mCanSmooth.Invoke(msm, new object[] { mRows2.Invoke(msm, null) }), null);

                // 含自动行 → 不允许
                gm.ClearSelection();
                gm.CurrentCell = gm.Rows[m0].Cells[1];
                gm.Rows[m0].Cells[1].Selected = true;
                mSel8.Invoke(gm, new object[] { gm.AutoIndex(), false });
                Check("smooth: selection containing the auto row is rejected",
                      !(bool)mCanSmooth.Invoke(msm, new object[] { mRows2.Invoke(msm, null) }), null);

                // 真正平滑一次：加权和不变
                gm.ClearSelection();
                gm.CurrentCell = gm.Rows[m0].Cells[1];
                gm.Rows[m0].Cells[1].Selected = true;
                mSel8.Invoke(gm, new object[] { m1, false });
                double before0 = 0;
                for (int i = m0; i <= m1; i++)
                    before0 += Convert.ToDouble(gm.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture) *
                               Convert.ToDouble(gm.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture);
                mSmooth.Invoke(msm, null);
                double after0 = 0;
                for (int i = m0; i <= m1; i++)
                    after0 += Convert.ToDouble(gm.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture) *
                              Convert.ToDouble(gm.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("smooth: UI keeps the block weighted sum",
                      Math.Abs(before0 - after0) < 2e-6, before0 + " -> " + after0);
                // 0 长度行：不计数、计算时剔除、应用后不改
                gm.Rows.Clear();
                gm.Rows.Add("", "0.2", "0.5");
                gm.Rows.Add("", "0", "4");
                gm.Rows.Add("", "0.2", "6");
                gm.Rows.Add("", "0.2", "0.4");
                gm.CurrentCell = gm.Rows[0].Cells[1];
                mRe8.Invoke(msm, null);

                int zRow1 = -1;
                List<int> nrm1 = new List<int>();
                for (int i = 0; i < gm.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(gm.Rows[i])) continue;
                    if (Convert.ToString(gm.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture) == "0") zRow1 = i;
                    else nrm1.Add(i);
                }
                Check("smooth: test table has a zero-length row", zRow1 >= 0 && nrm1.Count == 3,
                      "z=" + zRow1);

                // 0 长度行 + 一行普通行 → 只算一行
                gm.ClearSelection();
                gm.CurrentCell = gm.Rows[zRow1].Cells[1];
                gm.Rows[zRow1].Cells[1].Selected = true;
                mSel8.Invoke(gm, new object[] { nrm1[0], false });
                Check("smooth: zero-length row does not count",
                      gm.MultiRowSelected &&
                      !(bool)mCanSmooth.Invoke(msm, new object[] { mRows2.Invoke(msm, null) }), null);

                // 找一对“中间只夹着 0 长度行”的普通行 → 应当允许平滑
                int pa = -1, pb = -1;
                for (int k = 1; k < nrm1.Count && pa < 0; k++)
                {
                    bool onlyZero = true;
                    for (int r = nrm1[k - 1] + 1; r < nrm1[k]; r++)
                    {
                        if (PatternGrid.IsAuto(gm.Rows[r])) { onlyZero = false; break; }
                        double L1;
                        if (double.TryParse(Convert.ToString(gm.Rows[r].Cells[1].Value, CultureInfo.InvariantCulture),
                                            NumberStyles.Float, CultureInfo.InvariantCulture, out L1) && L1 > 0)
                        { onlyZero = false; break; }
                    }
                    if (onlyZero) { pa = nrm1[k - 1]; pb = nrm1[k]; }
                }
                Check("smooth: found a pair separated only by zero-length rows", pa >= 0, "pa=" + pa);

                if (pa >= 0)
                {
                    gm.ClearSelection();
                    gm.CurrentCell = gm.Rows[pa].Cells[1];
                    gm.Rows[pa].Cells[1].Selected = true;
                    mSel8.Invoke(gm, new object[] { pb, false });
                    Check("smooth: zero-length row in between still allows smoothing",
                          (bool)mCanSmooth.Invoke(msm, new object[] { mRows2.Invoke(msm, null) }), null);

                    double b1 = 0.2 * Convert.ToDouble(gm.Rows[pa].Cells[2].Value, CultureInfo.InvariantCulture)
                              + 0.2 * Convert.ToDouble(gm.Rows[pb].Cells[2].Value, CultureInfo.InvariantCulture);
                    mSmooth.Invoke(msm, null);
                    double a1 = 0.2 * Convert.ToDouble(gm.Rows[pa].Cells[2].Value, CultureInfo.InvariantCulture)
                              + 0.2 * Convert.ToDouble(gm.Rows[pb].Cells[2].Value, CultureInfo.InvariantCulture);
                    Check("smooth: zero-length row keeps its SV",
                          Convert.ToString(gm.Rows[zRow1].Cells[2].Value, CultureInfo.InvariantCulture) == "4",
                          Convert.ToString(gm.Rows[zRow1].Cells[2].Value));
                    Check("smooth: sum preserved with a zero-length row", Math.Abs(a1 - b1) < 2e-6,
                          b1 + " -> " + a1);
                }

                Check("smooth: UI changed the SV values",
                      Convert.ToString(gm.Rows[m0].Cells[2].Value, CultureInfo.InvariantCulture) != "1", null);
                Check("smooth: context menu has the command",
                      HasMenuItem(gm.ContextMenuStrip, "一级平滑"), null);
            }
            catch (Exception ex)
            {
                Check("smooth: first-order smoothing", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_29()
        {
            // ---- 31. 二级平滑 ------------------------------------------------
            try
            {
                double[] L5 = new double[] { 0.2, 0.2, 0.2, 0.2, 0.2 };
                string why2 = "";

                bool[] fr1 = new bool[5]; fr1[1] = fr1[2] = fr1[3] = true;
                bool[] ob1 = new bool[5]; ob1[1] = ob1[2] = ob1[3] = ob1[4] = true;
                double[] s2a = SvEngine.SmoothSecondOrder(L5, new double[] { 1, 0.5, 3, 1, 1 }, fr1, ob1);
                Check("second order: hand case A",
                      s2a != null && SmoothOkSub(L5, s2a, fr1, 0.9, out why2) &&
                      Math.Abs(s2a[1] - 1.45) < 5e-3 && Math.Abs(s2a[2] - 1.60) < 5e-3 &&
                      Math.Abs(s2a[3] - 1.45) < 5e-3,
                      why2 + " " + DumpVals(s2a));

                bool[] fr2 = new bool[5]; fr2[1] = fr2[2] = fr2[3] = true;
                bool[] ob2 = new bool[5]; ob2[2] = ob2[3] = ob2[4] = true;
                double[] s2b = SvEngine.SmoothSecondOrder(L5, new double[] { 0.2, 1, 1, 1, 9 }, fr2, ob2);
                Check("second order: hand case B (box active)",
                      s2b != null && SmoothOkSub(L5, s2b, fr2, 0.6, out why2) &&
                      Math.Abs(s2b[1] - 0.01) < 1e-9 && Math.Abs(s2b[2] - 0.01) < 1e-9 &&
                      Math.Abs(s2b[3] - 2.98) < 5e-3,
                      why2 + " " + DumpVals(s2b));

                double[] Lc = new double[] { 0.1, 0.25, 0.1, 0.3, 0.2 };
                bool[] fr3 = new bool[5]; fr3[1] = fr3[2] = fr3[3] = true;
                double[] s2c = SvEngine.SmoothSecondOrder(Lc, new double[] { 1.5, 0.8, 2.5, 0.9, 0.5 }, fr3, ob2);
                Check("second order: uneven lengths",
                      s2c != null && SmoothOkSub(Lc, s2c, fr3, 0.25 * 0.8 + 0.1 * 2.5 + 0.3 * 0.9, out why2) &&
                      Math.Abs(s2c[1] - 1.3482) < 5e-3 && Math.Abs(s2c[2] - 1.2684) < 5e-3,
                      why2 + " " + DumpVals(s2c));

                double[] s2d = SvEngine.SmoothSecondOrder(L5, new double[] { 1, 1, 1, 1, 1 }, fr1, ob1);
                Check("second order: flat stays flat",
                      s2d != null && Math.Abs(s2d[1] - 1) < 1e-9 && Math.Abs(s2d[2] - 1) < 1e-9,
                      DumpVals(s2d));

                double[] s2e = SvEngine.SmoothSecondOrder(L5, new double[] { 0.02, 9, 9, 9, 0.02 }, fr1, ob1);
                Check("second order: peak capped at 10",
                      s2e != null && Math.Abs(s2e[2] - 10) < 1e-9 && Math.Abs(s2e[1] - 8.5) < 5e-3,
                      DumpVals(s2e));

                // 固定中间行（解族）：应当留在原值附近，且加权和不变
                bool[] fr6 = new bool[5]; fr6[1] = fr6[3] = true;
                bool[] ob6 = new bool[5]; ob6[1] = ob6[2] = ob6[3] = ob6[4] = true;
                double[] s2f = SvEngine.SmoothSecondOrder(L5, new double[] { 1, 0.5, 3, 1, 1 }, fr6, ob6);
                Check("second order: pinned row keeps the weighted sum",
                      s2f != null && SmoothOkSub(L5, s2f, fr6, 0.2 * 1.5, out why2),
                      why2 + " " + DumpVals(s2f));

                // 平均越界 → 无解
                double[] s2g = SvEngine.SmoothSecondOrder(L5, new double[] { 1, 12, 12, 12, 1 }, fr1, ob1);
                Check("second order: average beyond the bound has no solution", s2g == null, null);

                // 界面：菜单可见性与应用
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_second_test"));
                MainForm m2 = new MainForm();
                BindingFlags pv9 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid g9 = (PatternGrid)typeof(MainForm).GetField("_grid", pv9).GetValue(m2);
                MethodInfo mRe9 = typeof(MainForm).GetMethod("Recompute", pv9);
                MethodInfo mCan2 = typeof(MainForm).GetMethod("CanSmoothSecond", pv9);
                MethodInfo mRows9 = typeof(MainForm).GetMethod("RowsToSplit", pv9);
                MethodInfo mSel9 = typeof(PatternGrid).GetMethod("SelectRowForClick", BindingFlags.NonPublic | BindingFlags.Instance);
                MethodInfo mApply2 = typeof(MainForm).GetMethod("SmoothSelectedRowsSecond", pv9);

                g9.Rows.Clear();
                g9.Rows.Add("", "0.2", "0.5");
                g9.Rows.Add("", "0.2", "4");
                g9.Rows.Add("", "0.2", "0.8");
                g9.Rows.Add("", "0.2", "2");
                g9.CurrentCell = g9.Rows[0].Cells[1];
                mRe9.Invoke(m2, null);

                List<int> man = new List<int>();
                for (int i = 0; i < g9.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(g9.Rows[i])) man.Add(i);

                Check("second order: menu entry exists",
                      HasMenuItem(g9.ContextMenuStrip, "二级平滑"), null);

                // 只选一行普通行 → 不允许
                g9.ClearSelection();
                g9.CurrentCell = g9.Rows[man[0]].Cells[1];
                g9.Rows[man[0]].Cells[1].Selected = true;
                Check("second order: one normal row is not enough",
                      !(bool)mCan2.Invoke(m2, new object[] { mRows9.Invoke(m2, null) }), null);

                // 选两行不连续的普通行 → 允许
                g9.ClearSelection();
                g9.CurrentCell = g9.Rows[man[0]].Cells[1];
                g9.Rows[man[0]].Cells[1].Selected = true;
                mSel9.Invoke(g9, new object[] { man[2], false });
                Check("second order: two non-contiguous normal rows are enough",
                      g9.MultiRowSelected &&
                      (bool)mCan2.Invoke(m2, new object[] { mRows9.Invoke(m2, null) }), null);

                // 应用：选中行的加权和不变，且值变成 4 位小数
                double k0 = 0.2 * 0.5 + 0.2 * 0.8;
                mApply2.Invoke(m2, null);
                double k1 = 0.2 * Convert.ToDouble(g9.Rows[man[0]].Cells[2].Value, CultureInfo.InvariantCulture)
                          + 0.2 * Convert.ToDouble(g9.Rows[man[2]].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("second order: UI keeps the weighted sum", Math.Abs(k1 - k0) < 2e-6,
                      k0 + " -> " + k1);
                Check("second order: UI values are 4dp and in range",
                      IsFourDp(g9.Rows[man[0]].Cells[2].Value) && IsFourDp(g9.Rows[man[2]].Cells[2].Value),
                      Convert.ToString(g9.Rows[man[0]].Cells[2].Value) + " / " +
                      Convert.ToString(g9.Rows[man[2]].Cells[2].Value));
                // 0 长度行：不计数、计算时剔除、应用后不改
                g9.Rows.Clear();
                g9.Rows.Add("", "0.2", "0.5");
                g9.Rows.Add("", "0", "4");
                g9.Rows.Add("", "0.2", "6");
                g9.Rows.Add("", "0.2", "0.4");
                g9.CurrentCell = g9.Rows[0].Cells[1];
                mRe9.Invoke(m2, null);

                int zRow = -1;
                List<int> nrm = new List<int>();
                for (int i = 0; i < g9.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(g9.Rows[i])) continue;
                    if (Convert.ToString(g9.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture) == "0") zRow = i;
                    else nrm.Add(i);
                }
                Check("second order: test table has a zero-length row", zRow >= 0 && nrm.Count == 3,
                      "z=" + zRow + " normal=" + nrm.Count);

                // 0 长度行 + 一行普通行 → 只算一行，不满足条件
                g9.ClearSelection();
                g9.CurrentCell = g9.Rows[zRow].Cells[1];
                g9.Rows[zRow].Cells[1].Selected = true;
                mSel9.Invoke(g9, new object[] { nrm[0], false });
                Check("second order: zero-length row does not count",
                      g9.MultiRowSelected &&
                      !(bool)mCan2.Invoke(m2, new object[] { mRows9.Invoke(m2, null) }), null);

                // 两行普通行（中间夹着 0 长度行）→ 可以算；算完 0 长度行不动
                g9.ClearSelection();
                g9.CurrentCell = g9.Rows[nrm[0]].Cells[1];
                g9.Rows[nrm[0]].Cells[1].Selected = true;
                mSel9.Invoke(g9, new object[] { nrm[2], false });
                double sumBefore = 0.2 * Convert.ToDouble(g9.Rows[nrm[0]].Cells[2].Value, CultureInfo.InvariantCulture)
                                 + 0.2 * Convert.ToDouble(g9.Rows[nrm[2]].Cells[2].Value, CultureInfo.InvariantCulture);
                mApply2.Invoke(m2, null);
                double sumAfter = 0.2 * Convert.ToDouble(g9.Rows[nrm[0]].Cells[2].Value, CultureInfo.InvariantCulture)
                                + 0.2 * Convert.ToDouble(g9.Rows[nrm[2]].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("second order: zero-length row keeps its SV",
                      Convert.ToString(g9.Rows[zRow].Cells[2].Value, CultureInfo.InvariantCulture) == "4",
                      Convert.ToString(g9.Rows[zRow].Cells[2].Value));
                Check("second order: sum still preserved with a zero-length row",
                      Math.Abs(sumAfter - sumBefore) < 2e-6, sumBefore + " -> " + sumAfter);
            }
            catch (Exception ex)
            {
                Check("second order: smoothing", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_30()
        {
            // ---- 32. 撤销 / 自动行 SV 精度 -----------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_undo_test"));
                MainForm mu = new MainForm();
                BindingFlags pvA = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gu = (PatternGrid)typeof(MainForm).GetField("_grid", pvA).GetValue(mu);
                MethodInfo mReA = typeof(MainForm).GetMethod("Recompute", pvA);
                MethodInfo mSelA = typeof(PatternGrid).GetMethod("SelectRowForClick", BindingFlags.NonPublic | BindingFlags.Instance);
                MethodInfo mSmoothA = typeof(MainForm).GetMethod("SmoothSelectedRows", pvA);
                MethodInfo mUndoA = typeof(MainForm).GetMethod("DoUndo", pvA);

                gu.Rows.Clear();
                gu.Rows.Add("", "0.2", "0.5");
                gu.Rows.Add("", "0.2", "4");
                gu.Rows.Add("", "0.2", "0.8");
                gu.Rows.Add("", "0.2", "2");
                gu.CurrentCell = gu.Rows[0].Cells[1];
                mReA.Invoke(mu, null);

                // 自动行 SV 只保留 4 位小数
                int autoRow = gu.AutoIndex();
                string autoSv = Convert.ToString(gu.Rows[autoRow].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("undo: auto row SV is rounded to 4dp", IsFourDp(autoSv), autoSv);

                int rA = -1, rB = -1;
                for (int i = 0; i < gu.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(gu.Rows[i])) continue;
                    if (rA < 0) rA = i;
                    else if (rB < 0) { rB = i; break; }
                }
                gu.ClearSelection();
                gu.CurrentCell = gu.Rows[rA].Cells[1];
                gu.Rows[rA].Cells[1].Selected = true;
                mSelA.Invoke(gu, new object[] { rB, false });

                string before = Convert.ToString(gu.Rows[rA].Cells[2].Value, CultureInfo.InvariantCulture) + "/" +
                                Convert.ToString(gu.Rows[rB].Cells[2].Value, CultureInfo.InvariantCulture);
                mSmoothA.Invoke(mu, null);
                string smoothed = Convert.ToString(gu.Rows[rA].Cells[2].Value, CultureInfo.InvariantCulture) + "/" +
                                  Convert.ToString(gu.Rows[rB].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("undo: smoothing changed the values", before != smoothed, before + " -> " + smoothed);

                mUndoA.Invoke(mu, null);
                string undone = Convert.ToString(gu.Rows[rA].Cells[2].Value, CultureInfo.InvariantCulture) + "/" +
                                Convert.ToString(gu.Rows[rB].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("undo: restores the previous state", undone == before, before + " -> " + undone + " (undo " + undone + ")");

                mUndoA.Invoke(mu, null);   // 再撤一次：栈空，应当什么都不改
                string undone2 = Convert.ToString(gu.Rows[rA].Cells[2].Value, CultureInfo.InvariantCulture) + "/" +
                                 Convert.ToString(gu.Rows[rB].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("undo: empty stack is a no-op", undone2 == before, undone2);
            }
            catch (Exception ex)
            {
                Check("undo: undo stack", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_31()
        {
            // ---- 33. 有第二补齐格时的取值范围 --------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_range_test"));
                MainForm mr2 = new MainForm();
                BindingFlags pvB = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gr2 = (PatternGrid)typeof(MainForm).GetField("_grid", pvB).GetValue(mr2);
                MethodInfo mReB = typeof(MainForm).GetMethod("Recompute", pvB);
                MethodInfo mSetB = typeof(MainForm).GetMethod("SetSecondAuto", pvB);
                FieldInfo fResB = typeof(MainForm).GetField("_cycleRes", pvB);

                gr2.Rows.Clear();
                gr2.Rows.Add("", "0.4", "0.5");
                gr2.Rows.Add("", "0.2", "0.9");
                gr2.CurrentCell = gr2.Rows[0].Cells[1];
                mReB.Invoke(mr2, null);

                int secRow = -1, normalRow = -1;
                for (int i = 0; i < gr2.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(gr2.Rows[i])) continue;
                    if (Convert.ToString(gr2.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture) == "0.9") secRow = i;
                    else normalRow = i;
                }
                mSetB.Invoke(mr2, new object[] { secRow });
                gr2.Rows[gr2.AutoIndex()].Cells[2].Value = "2";
                mReB.Invoke(mr2, null);
                Check("range: second fill is set", gr2.SecondIndex() >= 0 && normalRow >= 0,
                      "sec=" + gr2.SecondIndex());

                // 长度列：两个端点都必须仍然有解（A、B 都不为负）
                double lo, hi;
                gr2.CellRange(normalRow, 1, out lo, out hi);
                Check("range: length range is bounded", hi - lo > 1e-6 && hi < 1 - 1e-9,
                      lo.ToString("0.######") + " .. " + hi.ToString("0.######"));

                string keep = Convert.ToString(gr2.Rows[normalRow].Cells[1].Value, CultureInfo.InvariantCulture);
                bool bothOk = true;
                string why = "";
                foreach (double v in new double[] { lo, hi })
                {
                    gr2.Rows[normalRow].Cells[1].Value = SvEngine.NumLen(v);
                    mReB.Invoke(mr2, null);
                    Result rr = (Result)fResB.GetValue(mr2);
                    bool ok = rr.HasSecond && rr.HasAuto && rr.SecondLength >= -1e-9 && rr.AutoLength >= -1e-9;
                    if (!ok)
                    {
                        bothOk = false;
                        why = "v=" + v + " A=" + rr.AutoLength + " B=" + rr.SecondLength;
                    }
                    gr2.Rows[normalRow].Cells[1].Value = keep;
                    mReB.Invoke(mr2, null);
                }
                Check("range: both length endpoints stay solvable", bothOk, why);

                // SV 列同理
                gr2.CellRange(normalRow, 2, out lo, out hi);
                string keepSv = Convert.ToString(gr2.Rows[normalRow].Cells[2].Value, CultureInfo.InvariantCulture);
                bothOk = true;
                why = "";
                foreach (double v in new double[] { lo, hi })
                {
                    gr2.Rows[normalRow].Cells[2].Value = v.ToString("0.0000", CultureInfo.InvariantCulture);
                    mReB.Invoke(mr2, null);
                    Result rr = (Result)fResB.GetValue(mr2);
                    bool ok = rr.HasSecond && rr.HasAuto && rr.SecondLength >= -1e-9 && rr.AutoLength >= -1e-9;
                    if (!ok)
                    {
                        bothOk = false;
                        why = "sv=" + v + " A=" + rr.AutoLength + " B=" + rr.SecondLength;
                    }
                    gr2.Rows[normalRow].Cells[2].Value = keepSv;
                    mReB.Invoke(mr2, null);
                }
                Check("range: both SV endpoints stay solvable", bothOk, why);
                // 自动段 / 第二补齐段的“给定 SV”也有可行区间
                int autoRow2 = gr2.AutoIndex();
                int secRow2 = gr2.SecondIndex();
                double loA, hiA, loS, hiS;
                gr2.CellRange(autoRow2, 2, out loA, out hiA);
                gr2.CellRange(secRow2, 2, out loS, out hiS);
                Check("range: auto SV range is restricted",
                      hiA - loA < 10 - 0.01 - 1e-6, loA.ToString("0.####") + " .. " + hiA.ToString("0.####"));
                Check("range: second SV range is restricted",
                      hiS - loS < 10 - 0.01 - 1e-6, loS.ToString("0.####") + " .. " + hiS.ToString("0.####"));

                bool okA = true, okS = true;
                string whyA = "", whyS = "";
                string keepA = Convert.ToString(gr2.Rows[autoRow2].Cells[2].Value, CultureInfo.InvariantCulture);
                foreach (double v in new double[] { loA, hiA })
                {
                    gr2.Rows[autoRow2].Cells[2].Value = v.ToString("0.####", CultureInfo.InvariantCulture);
                    mReB.Invoke(mr2, null);
                    Result rr = (Result)fResB.GetValue(mr2);
                    if (!(rr.HasSecond && rr.HasAuto && rr.SecondLength >= -1e-9 && rr.AutoLength >= -1e-9))
                    { okA = false; whyA = "v=" + v + " A=" + rr.AutoLength + " B=" + rr.SecondLength; }
                    gr2.Rows[autoRow2].Cells[2].Value = keepA;
                    mReB.Invoke(mr2, null);
                }
                string keepS = Convert.ToString(gr2.Rows[secRow2].Cells[2].Value, CultureInfo.InvariantCulture);
                foreach (double v in new double[] { loS, hiS })
                {
                    gr2.Rows[secRow2].Cells[2].Value = v.ToString("0.####", CultureInfo.InvariantCulture);
                    mReB.Invoke(mr2, null);
                    Result rr = (Result)fResB.GetValue(mr2);
                    if (!(rr.HasSecond && rr.HasAuto && rr.SecondLength >= -1e-9 && rr.AutoLength >= -1e-9))
                    { okS = false; whyS = "v=" + v + " A=" + rr.AutoLength + " B=" + rr.SecondLength; }
                    gr2.Rows[secRow2].Cells[2].Value = keepS;
                    mReB.Invoke(mr2, null);
                }
                Check("range: auto SV endpoints stay solvable", okA, whyA);
                Check("range: second SV endpoints stay solvable", okS, whyS);
            }
            catch (Exception ex)
            {
                Check("range: second-fill aware ranges", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_32()
        {
            // ---- 34. 撤销覆盖插入/删除 + 范围边界收紧 -------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_undo2_test"));
                MainForm mo = new MainForm();
                BindingFlags pvC = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid go = (PatternGrid)typeof(MainForm).GetField("_grid", pvC).GetValue(mo);
                MethodInfo mReC = typeof(MainForm).GetMethod("Recompute", pvC);
                MethodInfo mIns = typeof(MainForm).GetMethod("InsertRowAt", pvC);
                MethodInfo mDel = typeof(MainForm).GetMethod("DeleteRowAt", pvC);
                MethodInfo mUndoC = typeof(MainForm).GetMethod("DoUndo", pvC);

                go.Rows.Clear();
                go.Rows.Add("", "0.2", "1");
                go.Rows.Add("", "0.2", "2");
                go.CurrentCell = go.Rows[0].Cells[1];
                mReC.Invoke(mo, null);
                int before = go.Rows.Count;

                mIns.Invoke(mo, new object[] { 1 });
                int afterIns = go.Rows.Count;
                mUndoC.Invoke(mo, null);
                Check("undo: insert row is undoable",
                      afterIns == before + 1 && go.Rows.Count == before,
                      before + " -> " + afterIns + " -> " + go.Rows.Count);

                int manual = -1;
                for (int i = 0; i < go.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(go.Rows[i])) { manual = i; break; }
                int cnt0 = go.Rows.Count;
                if (manual >= 0)
                {
                    mDel.Invoke(mo, new object[] { manual });
                    int cnt1 = go.Rows.Count;
                    mUndoC.Invoke(mo, null);
                    Check("undo: delete row is undoable",
                          cnt1 == cnt0 - 1 && go.Rows.Count == cnt0,
                          cnt0 + " -> " + cnt1 + " -> " + go.Rows.Count);
                }

                // 范围上下界必须是“贴着可行边界”的：边界值本身可解，且比它再远一点就不满足 A≥0/B≥0
                // （注意引擎对越界会夹紧，所以这里直接问 FeasibleWithSecond，不经过引擎）
                go.Rows.Clear();
                go.Rows.Add("", "0.4", "0.5");
                go.Rows.Add("", "0.2", "0.9");
                go.CurrentCell = go.Rows[0].Cells[1];
                mReC.Invoke(mo, null);
                int secRow = -1, nrmRow = -1;
                for (int i = 0; i < go.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(go.Rows[i])) continue;
                    if (Convert.ToString(go.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture) == "0.9") secRow = i;
                    else nrmRow = i;
                }
                typeof(MainForm).GetMethod("SetSecondAuto", pvC).Invoke(mo, new object[] { secRow });
                go.Rows[go.AutoIndex()].Cells[2].Value = "2";
                mReC.Invoke(mo, null);

                MethodInfo mFeas = typeof(PatternGrid).GetMethod("FeasibleWithSecond",
                    BindingFlags.NonPublic | BindingFlags.Instance);
                double lo, hi;
                go.CellRange(nrmRow, 1, out lo, out hi);
                bool inOk = (bool)mFeas.Invoke(go, new object[] { nrmRow, 1, lo }) &&
                            (bool)mFeas.Invoke(go, new object[] { nrmRow, 1, hi });
                bool outOk = !(bool)mFeas.Invoke(go, new object[] { nrmRow, 1, hi + 0.05 });
                Check("range: bounds sit exactly on the feasible edge", inOk && outOk,
                      lo.ToString("0.######") + " .. " + hi.ToString("0.######"));
            }
            catch (Exception ex)
            {
                Check("undo/range: optimisation round", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_33()
        {
            // ---- 35. 二级平滑：自由选行 / 中间夹固定行 ------------------------
            try
            {
                double[] L5 = new double[] { 0.2, 0.2, 0.2, 0.2, 0.2 };
                bool[] frA = new bool[5]; frA[1] = true; frA[3] = true;      // 只选第 1、3 行
                bool[] obA = new bool[5]; obA[1] = obA[2] = obA[3] = obA[4] = true;
                double[] rA = SvEngine.SmoothSecondOrder(L5, new double[] { 1, 0.5, 3, 1, 1 }, frA, obA);
                string whyA = "";
                Check("second order: free rows keep the weighted sum (pinned row in between)",
                      rA != null && SmoothOkSub(L5, rA, frA, 0.2 * 1.5, out whyA),
                      whyA + " " + DumpVals(rA));
                Check("second order: pinned row itself is not moved",
                      rA != null && Math.Abs(rA[2] - 3) < 1e-12, rA == null ? "null" : DumpVals(rA));

                // 箱约束：峰值被顶在 10（引擎层）
                bool[] frB = new bool[5]; frB[1] = frB[2] = frB[3] = true;
                bool[] obB = new bool[5]; obB[2] = obB[3] = obB[4] = true;
                double[] rB = SvEngine.SmoothSecondOrder(L5, new double[] { 0.02, 9, 9, 9, 0.02 }, frB, obB);
                Check("second order: result stays inside [0.01, 10]",
                      rB != null && SmoothOkSub(L5, rB, frB, 0.2 * 27, out whyA) &&
                      rB[1] <= 10 + 1e-12 && rB[2] <= 10 + 1e-12 && rB[3] <= 10 + 1e-12,
                      whyA + " " + DumpVals(rB));
            }
            catch (Exception ex)
            {
                Check("second order: free selection", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_34()
        {
            // ---- 36. 参数卡进撤销栈 -------------------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_param_undo"));
                MainForm mp = new MainForm();
                BindingFlags pvE = BindingFlags.NonPublic | BindingFlags.Instance;
                TextBox baseBox = (TextBox)typeof(MainForm).GetField("_base", pvE).GetValue(mp);
                MethodInfo mCapturePre = typeof(MainForm).GetMethod("CaptureParamPreEdit", pvE);
                MethodInfo mCommitPre = typeof(MainForm).GetMethod("CommitParamPreEdit", pvE);
                MethodInfo mUndoE = typeof(MainForm).GetMethod("DoUndo", pvE);
                PatternGrid gp = (PatternGrid)typeof(MainForm).GetField("_grid", pvE).GetValue(mp);

                gp.Rows.Clear();
                gp.Rows.Add("", "0.5", "2");
                gp.CurrentCell = gp.Rows[0].Cells[1];
                typeof(MainForm).GetMethod("Recompute", pvE).Invoke(mp, null);

                string before = baseBox.Text;
                mCapturePre.Invoke(mp, null);          // 相当于点进输入框
                baseBox.Text = "2";
                mCommitPre.Invoke(mp, null);           // 相当于离开输入框
                mUndoE.Invoke(mp, null);
                Check("undo: parameter change can be undone", baseBox.Text == before,
                      before + " -> " + baseBox.Text);
            }
            catch (Exception ex)
            {
                Check("undo: parameter change", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_35()
        {
            // ---- 37. 行数上限 997（+自动行+第二补齐行 = 999，行序刚好 3 位）------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_rows_test"));
                MainForm mg = new MainForm();
                BindingFlags pvD = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gg = (PatternGrid)typeof(MainForm).GetField("_grid", pvD).GetValue(mg);
                MethodInfo mInsD = typeof(MainForm).GetMethod("InsertRowAt", pvD);

                MethodInfo mCountD = typeof(MainForm).GetMethod("ManualRowCount", pvD);
                gg.Rows.Clear();
                for (int i = 0; i < 997; i++) gg.Rows.Add("", "0.001", "1");
                int n0 = (int)mCountD.Invoke(mg, null);
                mInsD.Invoke(mg, new object[] { 0 });
                Check("rows: inserting beyond 997 is refused", (int)mCountD.Invoke(mg, null) == n0,
                      n0 + " -> " + (int)mCountD.Invoke(mg, null));

                gg.Rows.RemoveAt(0);
                int n1 = (int)mCountD.Invoke(mg, null);
                mInsD.Invoke(mg, new object[] { 0 });
                Check("rows: inserting under the limit still works",
                      (int)mCountD.Invoke(mg, null) == n1 + 1,
                      n1 + " -> " + (int)mCountD.Invoke(mg, null));
            }
            catch (Exception ex)
            {
                Check("rows: 997-row limit", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_36()
        {
            // ---- 38. 行序列（最左列，2026-10-22）-----------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_ord_test"));
                MainForm mo = new MainForm();
                BindingFlags pvO = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid go = (PatternGrid)typeof(MainForm).GetField("_grid", pvO).GetValue(mo);
                MethodInfo mRecO = typeof(MainForm).GetMethod("Recompute", pvO);
                go.CreateControl();

                DataGridViewColumn ordCol = go.Columns[PatternGrid.OrdColumn];
                Check("ord: column is displayed leftmost",
                      ordCol.DisplayIndex == 0 && ordCol.HeaderText == "行序" && ordCol.ReadOnly,
                      "display=" + ordCol.DisplayIndex + " header=" + ordCol.HeaderText + " ro=" + ordCol.ReadOnly);

                // 2026-10-22 布局：行序刚好 3 位数、删除键 -6px、添加列贴删除键
                Check("layout: row-number column fits 3 digits",
                      ordCol.Width == Ui.S(28), "w=" + ordCol.Width + " want=" + Ui.S(28));
                Check("layout: delete column narrowed by 6px",
                      go.Columns[3].Width == Ui.S(32), "w=" + go.Columns[3].Width);
                Check("layout: add column hugs the delete column",
                      go.Columns[4].Width == Ui.S(22), "w=" + go.Columns[4].Width);

                go.Rows.Clear();
                go.Rows.Add("", "0.2", "0.3");
                go.Rows.Add("", "0.2", "0.9");
                go.Rows.Add("", "0.4", "1.5");
                mRecO.Invoke(mo, null);

                bool seqOk = go.Rows.Count > 0;
                for (int i = 0; i < go.Rows.Count; i++)
                    if (PatternGrid.OrdinalOf(i) != i + 1) seqOk = false;
                Check("ord: numbers run 1..n top to bottom", seqOk,
                      "rows=" + go.Rows.Count + " auto=" + go.AutoIndex());

                Check("ord: lookup by ordinal returns that row",
                      go.RowByOrdinal(2) == go.Rows[1] && go.RowByOrdinal(go.Rows.Count) == go.Rows[go.Rows.Count - 1],
                      null);
                Check("ord: out-of-range lookup is null",
                      go.RowByOrdinal(0) == null && go.RowByOrdinal(go.Rows.Count + 1) == null, null);

                // 行序列的格子本身不存值（号码永远按位置现算），不会被写进 .svproj
                Check("ord: cell itself stays empty",
                      string.IsNullOrEmpty(Convert.ToString(go.Rows[0].Cells[PatternGrid.OrdColumn].Value)),
                      "value=" + go.Rows[0].Cells[PatternGrid.OrdColumn].Value);

                // 拖动排序后：号码还是 1..n，但指向的内容跟着行一起换位置
                string firstPair = Convert.ToString(go.Rows[0].Cells[1].Value, CultureInfo.InvariantCulture) + "|" +
                                   Convert.ToString(go.Rows[0].Cells[2].Value, CultureInfo.InvariantCulture);
                go.MoveRow(0, go.Rows.Count);
                bool seq2 = true;
                for (int i = 0; i < go.Rows.Count; i++)
                    if (PatternGrid.OrdinalOf(i) != i + 1) seq2 = false;
                string lastPair = Convert.ToString(go.Rows[go.Rows.Count - 1].Cells[1].Value, CultureInfo.InvariantCulture) + "|" +
                                  Convert.ToString(go.Rows[go.Rows.Count - 1].Cells[2].Value, CultureInfo.InvariantCulture);
                Check("ord: reorder renumbers 1..n and keeps the row data",
                      seq2 && lastPair == firstPair, "last=" + lastPair + " want=" + firstPair);

                // 行序列显示在最左：列坐标从 0 开始（窗口没显示时走 CellRect 的兜底计算）
                Check("ord: cell rect starts at the far left",
                      go.CellRect(PatternGrid.OrdColumn, 0).Left == 0,
                      "left=" + go.CellRect(PatternGrid.OrdColumn, 0).Left);
                Check("ord: value column rect follows the ord column",
                      go.CellRect(2, 0).Left == DisplayLeft(go, 2),
                      "rect=" + go.CellRect(2, 0) + " want=" + DisplayLeft(go, 2));
            }
            catch (Exception ex)
            {
                Check("ord: row ordinal column", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_37()
        {
            // ---- 39. 时间列（行首位置，2026-10-22）---------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_time_test"));
                MainForm mt = new MainForm();
                LoadPatternSample(mt);
                BindingFlags pvT = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gt = (PatternGrid)typeof(MainForm).GetField("_grid", pvT).GetValue(mt);
                MethodInfo mRecT = typeof(MainForm).GetMethod("Recompute", pvT);
                gt.CreateControl();

                DataGridViewColumn tcol = gt.Columns[PatternGrid.TimeColumn];
                Check("time: column sits between the handle and the length column",
                      tcol.DisplayIndex == 2 && tcol.HeaderText == "时间" && tcol.ReadOnly,
                      "disp=" + tcol.DisplayIndex + " hdr=" + tcol.HeaderText);

                string t0 = Convert.ToString(gt.Rows[0].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                string t1 = Convert.ToString(gt.Rows[1].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                string t2 = Convert.ToString(gt.Rows[2].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                string t3 = Convert.ToString(gt.Rows[3].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                Check("time: first row is 0 and the rest add up the lengths above",
                      t0 == "0" && t1 == "0.2" && t2 == "0.4" && t3 == "0.6",
                      t0 + "," + t1 + "," + t2 + "," + t3);

                // 改一行的长度：自动段长度跟着变，后面的时间也要跟着走
                gt.Rows[1].Cells[1].Value = "0.1";
                mRecT.Invoke(mt, null);          // 自动段 = 1-0.1-0.2-0.4 = 0.3
                string u1 = Convert.ToString(gt.Rows[1].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                string u2 = Convert.ToString(gt.Rows[2].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                string u3 = Convert.ToString(gt.Rows[3].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                Check("time: follows length edits (auto row included)",
                      u1 == "0.3" && u2 == "0.4" && u3 == "0.6", u1 + "," + u2 + "," + u3);

                // 空白行按 0 算，不打断累加
                gt.Rows.Insert(2, "", "", "1");
                mRecT.Invoke(mt, null);
                string v2 = Convert.ToString(gt.Rows[2].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                string v3 = Convert.ToString(gt.Rows[3].Cells[PatternGrid.TimeColumn].Value, CultureInfo.InvariantCulture);
                Check("time: blank rows count as 0", v2 == v3, v2 + " vs " + v3);
            }
            catch (Exception ex)
            {
                Check("time: column", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_38()
        {
            // ---- 40. 映射数据表（2026-10-22）---------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_map_test"));
                TestGenerateMappingFromTab();
                MainForm mm = new MainForm();
                LoadPatternSample(mm);
                BindingFlags pvM = BindingFlags.NonPublic | BindingFlags.Instance;
                MethodInfo mRecM = typeof(MainForm).GetMethod("Recompute", pvM);
                MethodInfo mNewKind = typeof(MainForm).GetMethod("NewTableOfKind", pvM);
                MethodInfo mSwitch = typeof(MainForm).GetMethod("SwitchTable", pvM);
                PatternGrid gm = (PatternGrid)typeof(MainForm).GetField("_grid", pvM).GetValue(mm);
                MappingGrid mmg = (MappingGrid)typeof(MainForm).GetField("_mapGrid", pvM).GetValue(mm);
                Doc doc = (Doc)typeof(MainForm).GetProperty("Current", pvM).GetValue(mm, null);
                Sheet sh = doc.Current;

                mNewKind.Invoke(mm, new object[] { true });      // 第 2 张：映射表，并成为当前表
                Check("map: new mapping table has the nine columns",
                      mmg.Columns.Count == 9 && mmg.Model.Count >= 1 &&
                      mmg.Columns[MappingGrid.ColGrip].HeaderText == "" &&
                      mmg.Columns[MappingGrid.ColGrip].ReadOnly &&
                      mmg.Columns[MappingGrid.ColSource].HeaderText == "源数据表" &&
                      mmg.Columns[MappingGrid.ColRow].HeaderText == "源行序" &&
                      mmg.Columns[MappingGrid.ColRule].HeaderText == "变换规则" &&
                      mmg.Columns[MappingGrid.ColSv].HeaderText == "SV值" &&
                      mmg.Columns[MappingGrid.ColOrdinal].HeaderText == "行序",
                      "cols=" + mmg.Columns.Count);
                mmg.Model[0].SourceTable = "数据表 1";
                mmg.Model[0].SourceRow = "1";
                mRecM.Invoke(mm, null);                          // 源表第 1 行 = 自动补齐行 0.2 / 0.8
                string sl = Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColSrcLen].Value, CultureInfo.InvariantCulture);
                string ss = Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColSrcSv].Value, CultureInfo.InvariantCulture);
                string ol = Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColLen].Value, CultureInfo.InvariantCulture);
                string osv = Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColSv].Value, CultureInfo.InvariantCulture);
                Check("map: source row resolves, auto row included",
                      sl == "0.2" && ss == "0.8" && ol == "0.2" && osv == "0.8",
                      sl + "/" + ss + " -> " + ol + "/" + osv);

                // 造一张有“空 SV”的源表：第 3 张普通表，写两行（第一行 SV 空）
                mNewKind.Invoke(mm, new object[] { false });
                gm.Rows.Clear();
                gm.Rows.Add("", "0.5", "");
                gm.Rows.Add("", "0.5", "2");
                gm.Rows.Add("", "0", "1");          // 长度 0：生成映射表时也要剔除
                string blankTable = sh.Tables[2].Name;
                mSwitch.Invoke(mm, new object[] { 1 });          // 回到映射表
                mRecM.Invoke(mm, null);

                mmg.Model[0].SourceTable = blankTable;
                mmg.Model[0].SourceRow = "1";
                mmg.Model[0].RuleId = "keep";
                mRecM.Invoke(mm, null);
                Check("map: blank source data gives blank output (before the rule)",
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColLen].Value) == "" &&
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColSv].Value) == "" &&
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColSrcLen].Value) == "0.5",
                      "len=" + mmg.Rows[0].Cells[MappingGrid.ColLen].Value +
                      " src=" + mmg.Rows[0].Cells[MappingGrid.ColSrcLen].Value);

                // 一对多：注册临时规则，一条源数据拆两行
                MapRules.Register(new TwoRowTestRule());
                try
                {
                    mmg.Model[0].SourceTable = "数据表 1";
                    mmg.Model[0].SourceRow = "1";
                    mmg.Model[0].RuleId = "test2";
                    mRecM.Invoke(mm, null);
                    Check("map: one source row can output several rows",
                          mmg.Model[0].Count == 2 && mmg.Rows.Count == 3 &&
                          Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColLen].Value) == "0.1" &&
                          Convert.ToString(mmg.Rows[1].Cells[MappingGrid.ColSv].Value) == "1.6" &&
                          mmg.Rows[1].Cells[MappingGrid.ColSource].Value == null,
                          "count=" + mmg.Model[0].Count + " rows=" + mmg.Rows.Count);

                    mmg.Model[0].SourceTable = blankTable;
                    mmg.Model[0].SourceRow = "1";
                    mRecM.Invoke(mm, null);
                    Check("map: blank source wins over a multi-row rule",
                          mmg.Model[0].Count == 1 &&
                          Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColLen].Value) == "",
                          "count=" + mmg.Model[0].Count);
                }
                finally { MapRules.Unregister("test2"); }

                // 生成映射表：参数对话框的范围只看有效源行（空 SV / 长度 0 剔除）
                var sourceRows = (List<string[]>)OaCall(mm, "GenerationSourceRows", sh.Tables[2], Cfg());
                List<double[]> eff = MainForm.EffectiveSources(sourceRows);
                Check("map: parameter ranges only use effective source rows",
                      sourceRows.Count == 4 && eff.Count == 2 &&
                      eff[0].SequenceEqual(sourceRows[1].Select(s => double.Parse(s, CultureInfo.InvariantCulture))) &&
                      eff[1].SequenceEqual(sourceRows[3].Select(s => double.Parse(s, CultureInfo.InvariantCulture))),
                      "n=" + eff.Count);

                // 空映射行：输出为空，但规则照常显示；源数据恢复后自动恢复计算
                mmg.Model[0].SourceTable = blankTable;
                mmg.Model[0].SourceRow = "1";
                mmg.Model[0].RuleId = "keep";
                mmg.Model[0].Params = "";
                mRecM.Invoke(mm, null);
                Check("map: blank mapping row keeps the rule but no output",
                      mmg.Model[0].Blank && mmg.Model[0].Outs.Count == 0 &&
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColRule].Value) == "保留原值" &&
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColLen].Value) == "",
                      "blank=" + mmg.Model[0].Blank + " rule=" + mmg.Rows[0].Cells[MappingGrid.ColRule].Value);

                ((NormalRow)sh.Tables[2].Rows[0]).Sv = "2";        // 源数据恢复有效
                mRecM.Invoke(mm, null);
                Check("map: blank mapping row heals when the source becomes valid",
                      !mmg.Model[0].Blank && mmg.Model[0].Outs.Count == 1 &&
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColLen].Value) == "0.5" &&
                      Convert.ToString(mmg.Rows[0].Cells[MappingGrid.ColSv].Value) == "2",
                      "blank=" + mmg.Model[0].Blank + " out=" + mmg.Rows[0].Cells[MappingGrid.ColLen].Value);

                // 拖动把手：一次移动一整个变换（多行输出的块整体走）
                mmg.Model.Clear();
                mmg.Model.Add(new MapRow());
                mmg.Model.Add(new MapRow());
                mmg.Model.Add(new MapRow());
                mmg.Model[0].SourceTable = "数据表 1";
                mmg.Model[0].SourceRow = "1";
                mmg.Model[0].RuleId = "drop";
                mmg.Model[0].Params = DropFrameRule.Encode("hi", "sv", "", 4, 0.5);
                mmg.Model[1].SourceTable = "数据表 1";
                mmg.Model[1].SourceRow = "2";
                mmg.Model[2].SourceTable = "数据表 1";
                mmg.Model[2].SourceRow = "3";
                mRecM.Invoke(mm, null);
                int blockRows = mmg.Model[0].Count;
                mmg.MoveLogicalRow(0, 3);             // 第 1 条（两行输出）拖到最后
                Check("map: dragging moves the whole multi-row transform",
                      blockRows == 2 && mmg.Model.Count >= 4 &&
                      mmg.Model[0].SourceRow == "2" &&
                      mmg.Model[1].SourceRow == "3" &&
                      mmg.Model[2].SourceRow == "1" &&
                      mmg.Model[2].Count == 2,
                      "rows=" + mmg.Rows.Count + " first=" + mmg.Model[0].SourceRow +
                      " last=" + mmg.Model[2].SourceRow + " count=" + mmg.Model[2].Count);

                // 连着拖两次：第一次松手后（鼠标没点别处）再按另一个把手也要能拖
                BindingFlags pvD = BindingFlags.NonPublic | BindingFlags.Instance;
                MappingGrid dg2 = new MappingGrid();
                dg2.Size = new Size(900, 400);
                dg2.CreateControl();
                dg2.Model.Clear();
                for (int i = 0; i < 3; i++)
                {
                    MapRow mr = new MapRow();
                    mr.SourceTable = "表";
                    mr.SourceRow = (i + 1).ToString();
                    dg2.Model.Add(mr);
                }
                dg2.Rebuild();
                dg2.CreateControl();
                Application.DoEvents();

                MethodInfo onDown = typeof(MappingGrid).GetMethod("OnCellMouseDown", pvD);
                MethodInfo onMove = typeof(MappingGrid).GetMethod("OnMouseMove", pvD);
                MethodInfo onUp = typeof(MappingGrid).GetMethod("OnMouseUp", pvD);
                FieldInfo fdragging = typeof(MappingGrid).GetField("_dragging", pvD);

                Rectangle g0 = dg2.GetCellDisplayRectangle(MappingGrid.ColGrip, 0, false);
                int gy0 = g0.Top + g0.Height / 2;
                Rectangle g2r = dg2.GetCellDisplayRectangle(MappingGrid.ColGrip, 2, false);
                int gy2 = g2r.Bottom - 2;

                onDown.Invoke(dg2, new object[] {
                    new DataGridViewCellMouseEventArgs(MappingGrid.ColGrip, 0, 4, gy0,
                        new MouseEventArgs(MouseButtons.Left, 1, 4, gy0, 0)) });
                onMove.Invoke(dg2, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 4, gy2, 0) });
                onUp.Invoke(dg2, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 4, gy2, 0) });
                string afterFirst = dg2.Model[0].SourceRow + dg2.Model[1].SourceRow + dg2.Model[2].SourceRow;

                Rectangle h0 = dg2.GetCellDisplayRectangle(MappingGrid.ColGrip, 0, false);
                int hy0 = h0.Top + h0.Height / 2;
                Rectangle h2r = dg2.GetCellDisplayRectangle(MappingGrid.ColGrip, 2, false);
                int hy2 = h2r.Bottom - 2;
                onDown.Invoke(dg2, new object[] {
                    new DataGridViewCellMouseEventArgs(MappingGrid.ColGrip, 0, 4, hy0,
                        new MouseEventArgs(MouseButtons.Left, 1, 4, hy0, 0)) });
                bool secondStarted = (bool)fdragging.GetValue(dg2);
                onMove.Invoke(dg2, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 4, hy2, 0) });
                onUp.Invoke(dg2, new object[] { new MouseEventArgs(MouseButtons.Left, 0, 4, hy2, 0) });
                string afterSecond = dg2.Model[0].SourceRow + dg2.Model[1].SourceRow + dg2.Model[2].SourceRow;

                Check("map: a second drag starts without an extra click",
                      secondStarted && afterFirst == "231" && afterSecond == "312",
                      "started=" + secondStarted + " first=" + afterFirst + " second=" + afterSecond);
                Check("map: dropping a dragged row selects it",
                      dg2.BlockSelected(dg2.Model[2]), null);
                dg2.Dispose();

                // 合并块的选中 + 源行数自绘输入框（大小 / 字号和基本参数一致）
                MappingGrid dg3 = new MappingGrid();
                dg3.Size = new Size(900, 400);
                dg3.RowTemplate.Height = 42;
                dg3.CreateControl();
                dg3.Model.Clear();
                MapRow ma = new MapRow(); ma.SourceTable = "表"; ma.SourceRow = "1";
                MapRow mb = new MapRow(); mb.SourceTable = "表"; mb.SourceRow = "2";
                dg3.Model.Add(ma); dg3.Model.Add(mb);
                dg3.Rebuild();
                ma.Outs.Add(new double[] { 0.5, 2 }); ma.Outs.Add(new double[] { 0.5, 1 });
                mb.Outs.Add(new double[] { 1, 1 });
                dg3.Rebuild();
                dg3.CreateControl();
                Application.DoEvents();

                Check("map: source row column is read-only",
                      dg3.Columns[MappingGrid.ColRow].ReadOnly, null);

                dg3.ClearSelection();
                dg3.CurrentCell = dg3.Rows[1].Cells[MappingGrid.ColRow];   // 块里的第二行
                Check("map: a merged block counts as selected",
                      dg3.IsBlockSelected(ma, MappingGrid.ColRow), null);
                Check("map: the whole merged block is one selected unit",
                      dg3.BlockSelected(ma), null);

                dg3.OpenInline(1);                                        // 双击块里第二行
                FieldInfo fin = typeof(MappingGrid).GetField("_inline", pvD);
                TextBox ib = (TextBox)fin.GetValue(dg3);
                MethodInfo bcr = typeof(MappingGrid).GetMethod("BlockCellRect", pvD);
                Rectangle br = (Rectangle)bcr.Invoke(dg3, new object[] { MappingGrid.ColRow, ma });
                bool inside = ib != null && ib.Visible && br.Height > 0 &&
                              ib.Top >= br.Top && ib.Bottom <= br.Bottom + 2 &&
                              ib.Left >= br.Left && ib.Right <= br.Right;
                Check("map: source row editor is sized and placed like the param boxes",
                      inside && ib.Height == InputStyle.BoxHeight &&
                      Math.Abs(ib.Font.Size - InputStyle.BoxFont.Size) < 0.01,
                      "vis=" + (ib != null && ib.Visible) + " h=" + (ib == null ? -1 : ib.Height) +
                      "/" + InputStyle.BoxHeight +
                      " font=" + (ib == null ? -1 : ib.Font.Size) + "/" + InputStyle.BoxFont.Size +
                      " box=" + (ib == null ? Rectangle.Empty : ib.Bounds) + " cell=" + br);

                string ord0 = Convert.ToString(dg3.Rows[0].Cells[MappingGrid.ColOrdinal].Value, CultureInfo.InvariantCulture);
                string ord1 = Convert.ToString(dg3.Rows[1].Cells[MappingGrid.ColOrdinal].Value, CultureInfo.InvariantCulture);
                string ord2 = Convert.ToString(dg3.Rows[2].Cells[MappingGrid.ColOrdinal].Value, CultureInfo.InvariantCulture);
                string ord3 = Convert.ToString(dg3.Rows[3].Cells[MappingGrid.ColOrdinal].Value, CultureInfo.InvariantCulture);
                Check("map: ordinal column numbers the output rows 1..n",
                      ord0 == "1" && ord1 == "2" && ord2 == "3" && ord3 == "",
                      ord0 + "," + ord1 + "," + ord2 + "," + ord3);

                Check("map: single-row source columns are centered",
                      dg3.Columns[MappingGrid.ColSource].DefaultCellStyle.Alignment ==
                          DataGridViewContentAlignment.MiddleCenter &&
                      dg3.Columns[MappingGrid.ColRule].DefaultCellStyle.Alignment ==
                          DataGridViewContentAlignment.MiddleCenter &&
                      dg3.Columns[MappingGrid.ColSource].HeaderCell.Style.Alignment ==
                          DataGridViewContentAlignment.MiddleCenter &&
                      dg3.Columns[MappingGrid.ColRule].HeaderCell.Style.Alignment ==
                          DataGridViewContentAlignment.MiddleCenter,
                      dg3.Columns[MappingGrid.ColSource].DefaultCellStyle.Alignment.ToString());

                int mRow = TextRenderer.MeasureText("源行序", Ui.UiFont).Width;
                int mLen = TextRenderer.MeasureText("源长度占比", Ui.UiFont).Width;
                Check("map: source row / length columns fit their headers",
                      dg3.Columns[MappingGrid.ColRow].Width >= mRow + 4 &&
                      dg3.Columns[MappingGrid.ColRow].Width <= mRow + 12 &&
                      dg3.Columns[MappingGrid.ColSrcLen].Width >= mLen + 4 &&
                      dg3.Columns[MappingGrid.ColSrcLen].Width <= mLen + 12,
                      "row=" + dg3.Columns[MappingGrid.ColRow].Width + "/" + mRow +
                      " len=" + dg3.Columns[MappingGrid.ColSrcLen].Width + "/" + mLen);

                int mSv = TextRenderer.MeasureText("0.0571", Ui.UiFont).Width;
                Check("map: sv output column fits four decimals",
                      dg3.Columns[MappingGrid.ColSv].Width >= mSv + 8,
                      dg3.Columns[MappingGrid.ColSv].Width + " vs " + mSv);

                ib.Text = "3";
                dg3.CommitInline();
                Check("map: committing the source row editor updates the row",
                      ma.SourceRow == "3", "row=" + ma.SourceRow);

                // 第二次点击才弹菜单：先看“按下前该格是不是已选中”
                dg3.CurrentCell = dg3.Rows[0].Cells[MappingGrid.ColSource];
                Rectangle sc = dg3.GetCellDisplayRectangle(MappingGrid.ColSource, 0, false);
                MethodInfo mDown = typeof(MappingGrid).GetMethod("OnMouseDown", pvD);
                FieldInfo fWas = typeof(MappingGrid).GetField("_wasCurrentCell", pvD);
                mDown.Invoke(dg3, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, sc.Left + sc.Width / 2, sc.Top + sc.Height / 2, 0) });
                bool again = (bool)fWas.GetValue(dg3);
                Check("map: source/rule menus open only on the second click", again, "again=" + again);

                // 整行已选中时，点同一行另一列（例如变换规则）一次就该算“再点一次”
                dg3.ClearSelection();
                dg3.SelectBlockForClick(ma, false);
                dg3.CurrentCell = dg3.Rows[ma.Start].Cells[MappingGrid.ColSource];
                Rectangle rcRule = dg3.GetCellDisplayRectangle(MappingGrid.ColRule, ma.Start, false);
                mDown.Invoke(dg3, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 1, rcRule.Left + 5, rcRule.Top + 5, 0) });
                bool againOther = (bool)fWas.GetValue(dg3);
                Check("map: a different cell of the selected row counts as a repeat click",
                      againOther, "again=" + againOther);

                // 未选中时直接双击“变换规则”/“源数据表” → 立刻弹菜单
                dg3.ClearSelection();
                dg3.CurrentCell = null;
                MethodInfo dbl = typeof(MappingGrid).GetMethod("OnCellDoubleClick", pvD);
                FieldInfo fMenu = typeof(MappingGrid).GetField("_openMenu", pvD);
                dbl.Invoke(dg3, new object[] {
                    new DataGridViewCellEventArgs(MappingGrid.ColRule, ma.Start) });
                ContextMenuStrip opened = (ContextMenuStrip)fMenu.GetValue(dg3);
                Check("map: double-clicking the rule cell opens its menu at once",
                      opened != null && opened.Items.Count > 0,
                      opened == null ? "null" : opened.Items.Count.ToString());
                if (opened != null) { opened.Close(); opened.Dispose(); }
                fMenu.SetValue(dg3, null);

                dbl.Invoke(dg3, new object[] {
                    new DataGridViewCellEventArgs(MappingGrid.ColSource, ma.Start) });
                opened = (ContextMenuStrip)fMenu.GetValue(dg3);
                Check("map: double-clicking the source cell opens its menu at once",
                      opened != null && opened.Items.Count > 0,
                      opened == null ? "null" : opened.Items.Count.ToString());
                if (opened != null) { opened.Close(); opened.Dispose(); }
                fMenu.SetValue(dg3, null);

                // 整条映射：任意一格选中 → 8 列 × 全部视觉行一起选中；取消也是整条
                dg3.ClearSelection();
                dg3.Rows[0].Cells[MappingGrid.ColSource].Selected = true;
                bool wholeA = true, noneB = true;
                for (int k = 0; k < ma.Count; k++)
                    for (int c = 0; c < dg3.Columns.Count; c++)
                        if (!dg3.Rows[ma.Start + k].Cells[c].Selected) wholeA = false;
                for (int k = 0; k < mb.Count; k++)
                    for (int c = 0; c < dg3.Columns.Count; c++)
                        if (dg3.Rows[mb.Start + k].Cells[c].Selected) noneB = false;
                Check("map: selecting any cell selects the whole mapping row",
                      wholeA && noneB, "A=" + wholeA + " otherEmpty=" + noneB);

                dg3.SelectBlockForClick(ma, false);            // Ctrl 再点一次：整条取消
                bool noneA = true;
                for (int k = 0; k < ma.Count; k++)
                    for (int c = 0; c < dg3.Columns.Count; c++)
                        if (dg3.Rows[ma.Start + k].Cells[c].Selected) noneA = false;
                Check("map: ctrl-click toggles the whole mapping row", noneA, null);

                // Shift：从当前行整条刷到目标行
                dg3.SelectBlockForClick(ma, false);            // Ctrl 加回第一条
                dg3.CurrentCell = dg3.Rows[ma.Start].Cells[MappingGrid.ColRow];
                dg3.SelectBlockForClick(mb, true);             // Shift 刷到第二条
                bool rangeOk = true;
                for (int k = 0; k < ma.Count; k++)
                    for (int c = 0; c < dg3.Columns.Count; c++)
                        if (!dg3.Rows[ma.Start + k].Cells[c].Selected) rangeOk = false;
                for (int k = 0; k < mb.Count; k++)
                    for (int c = 0; c < dg3.Columns.Count; c++)
                        if (!dg3.Rows[mb.Start + k].Cells[c].Selected) rangeOk = false;
                Check("map: shift-click selects a range of mapping rows", rangeOk, null);

                // 多选右键菜单：设置源数据表 / 源行序 / 变换规则，一次应用到全部选中行
                dg3.ClearSelection();
                dg3.SelectBlockForClick(ma, false);
                dg3.SelectBlockForClick(mb, false);
                ContextMenuStrip multiMenu = dg3.BuildMapMenu();
                bool hasSetSrc = false, hasSetRow = false, hasSetRule = false;
                foreach (ToolStripItem it in multiMenu.Items)
                {
                    if (it.Text == "设置源数据表") hasSetSrc = true;
                    if (it.Text == "设置源行序…") hasSetRow = true;
                    if (it.Text == "设置变换规则") hasSetRule = true;
                }
                multiMenu.Dispose();
                Check("map: multi-row menu offers set source/row/rule",
                      hasSetSrc && hasSetRow && hasSetRule,
                      "src=" + hasSetSrc + " row=" + hasSetRow + " rule=" + hasSetRule);

                dg3.ApplySourceToSelected("新表");
                Check("map: setting the source applies to every selected row",
                      ma.SourceTable == "新表" && mb.SourceTable == "新表",
                      ma.SourceTable + "/" + mb.SourceTable);

                dg3.SetSelectedSourceRow("7");
                Check("map: setting the source row applies to every selected row",
                      ma.SourceRow == "7" && mb.SourceRow == "7",
                      ma.SourceRow + "/" + mb.SourceRow);

                ma.RuleId = "drop";
                mb.RuleId = "drop";
                typeof(MappingGrid).GetMethod("RequestRuleForSelected", pvD)
                    .Invoke(dg3, new object[] { "keep" });
                Check("map: setting the rule applies to every selected row",
                      ma.RuleId == "keep" && mb.RuleId == "keep",
                      ma.RuleId + "/" + mb.RuleId);
                dg3.Dispose();

                // 数据表页签右键菜单里有「生成映射表」
                ContextMenuStrip tabMenu = (ContextMenuStrip)typeof(MainForm)
                    .GetMethod("TableMenu", pvM).Invoke(mm, null);
                bool hasGen = false;
                foreach (ToolStripItem it in tabMenu.Items)
                    if (it.Text == "生成映射表…") hasGen = true;
                Check("map: table tab menu offers generate-mapping", hasGen, tabMenu.Items.Count.ToString());

                // 页签虚线 / “+”下拉菜单
                SheetTabs tabs = (SheetTabs)typeof(MainForm).GetField("_tableTabs", pvM).GetValue(mm);
                bool[] dashed = (bool[])typeof(SheetTabs)
                    .GetField("_dashed", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(tabs);
                Check("map: mapping tab uses a dashed frame",
                      dashed != null && dashed.Length == 3 && dashed[1] && !dashed[0] && !dashed[2],
                      dashed == null ? "null" : "len=" + dashed.Length);

                ContextMenuStrip addMenu = (ContextMenuStrip)typeof(MainForm)
                    .GetMethod("TableAddMenu", pvM).Invoke(mm, null);
                Check("map: the tab '+' menu offers both table kinds",
                      addMenu.Items.Count == 2 &&
                      addMenu.Items[0].Text == "添加数据表" &&
                      addMenu.Items[1].Text == "添加映射数据表",
                      addMenu.Items.Count.ToString());

                // 存档往返：表类型 + 源坐标（名字里带 | ; 也要能存）
                Doc pd = new Doc();
                Sheet ps = new Sheet("图案 1");
                PatternTable sn = new PatternTable("源|表;1");
                sn.Rows.Add(new NormalRow("0.5", "2"));
                ps.Tables.Add(sn);
                PatternTable pmt = new PatternTable("映射 1");
                pmt.Kind = TableKind.Mapping;
                pmt.Rows.Add(new MappingRow("源|表;1", "3", "keep", ""));
                ps.Tables.Add(pmt);
                pd.Sheets.Add(ps);
                string ppath = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_map_roundtrip.svproj");
                ProjectFile.Save(pd, ppath);
                Doc back = ProjectFile.Load(ppath);
                Check("map: project file keeps table kind and source coordinates",
                      back.Sheets[0].Tables.Count == 2 &&
                      back.Sheets[0].Tables[1].Kind == TableKind.Mapping &&
                      ((MappingRow)back.Sheets[0].Tables[1].Rows[0]).SourceTable == "源|表;1" &&
                      ((MappingRow)back.Sheets[0].Tables[1].Rows[0]).SourceRow == "3" &&
                      ((MappingRow)back.Sheets[0].Tables[1].Rows[0]).RuleId == "keep",
                      "tables=" + back.Sheets[0].Tables.Count);

                // 普通表改名：映射里的引用跟着改
                typeof(MainForm).GetMethod("RenameSourceReferences",
                    BindingFlags.NonPublic | BindingFlags.Static)
                    .Invoke(null, new object[] { ps, "源|表;1", "新名字" });
                Check("map: renaming a source table follows mapping references",
                      ((MappingRow)pmt.Rows[0]).SourceTable == "新名字", ((MappingRow)pmt.Rows[0]).SourceTable);

                // 带参数的默认值也存在映射行里（掉帧）
                pmt.Rows.Add(new MappingRow("新名字", "1", "drop", "hi;sv;;4;0.5"));
                ProjectFile.Save(pd, ppath);
                Doc back2 = ProjectFile.Load(ppath);
                Check("map: rule parameters survive the project file",
                      back2.Sheets[0].Tables[1].Rows.Count == 2 &&
                      ((MappingRow)back2.Sheets[0].Tables[1].Rows[1]).Params == "hi;sv;;4;0.5",
                      back2.Sheets[0].Tables[1].Rows.Count.ToString());

                // 兜底：规则无解时，规则格 + 两行输出标红
                mmg.Model[0].SourceTable = "数据表 1";
                mmg.Model[0].SourceRow = "1";
                mmg.Model[0].RuleId = "drop";
                mmg.Model[0].Params = DropFrameRule.Encode("hi", "sv", "", 0.5, 0.6);
                mRecM.Invoke(mm, null);
                Check("map: fallback result is marked red",
                      mmg.Model[0].Count == 2 && mmg.Model[0].Fallback &&
                      mmg.Rows[0].Cells[MappingGrid.ColRule].Style.BackColor == MappingGrid.FallbackBack &&
                      mmg.Rows[0].Cells[MappingGrid.ColLen].Style.BackColor == MappingGrid.FallbackBack &&
                      mmg.Rows[1].Cells[MappingGrid.ColSv].Style.BackColor == MappingGrid.FallbackBack,
                      "count=" + mmg.Model[0].Count + " fb=" + mmg.Model[0].Fallback);
            }
            catch (Exception ex)
            {
                Check("map: mapping table", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_39()
        {
            // ---- 41. 掉帧规则的数值（2026-10-22）----------------------------
            try
            {
                DropFrameRule drop = new DropFrameRule();
                bool fb = false;

                // 按两组 SV：L1 = L(S-Lo)/(H-Lo)
                string prmHiSv = DropFrameRule.Encode("hi", "sv", "", 4, 0.5);
                List<double[]> o1 = drop.Apply(0.6, 1.0, prmHiSv, out fb);
                Check("drop: two-SV split keeps length and weighted sum",
                      o1.Count == 2 && !fb &&
                      Math.Abs(o1[0][0] + o1[1][0] - 0.6) < 1e-12 &&
                      Math.Abs(o1[0][0] * o1[0][1] + o1[1][0] * o1[1][1] - 0.6) < 1e-12 &&
                      o1[0][1] == 4 && o1[1][1] == 0.5,
                      o1[0][0] + "/" + o1[0][1] + " + " + o1[1][0] + "/" + o1[1][1]);

                string prmLoFirst = DropFrameRule.Encode("lo", "sv", "", 4, 0.5);
                List<double[]> o2 = drop.Apply(0.6, 1.0, prmLoFirst, out fb);
                Check("drop: low-first swaps the two output rows",
                      !fb && o2[0][1] == 0.5 && o2[1][1] == 4,
                      o2[0][1] + " / " + o2[1][1]);

                // 源 SV 已经到 10：高速段没有空间 → 等分兜底
                string prmBad = DropFrameRule.Encode("hi", "sv", "", 4, 0.5);
                List<double[]> o3 = drop.Apply(0.6, 10.0, prmBad, out fb);
                Check("drop: impossible two-SV params fall back to equal split",
                      fb && o3.Count == 2 && Math.Abs(o3[0][0] - 0.3) < 1e-12 &&
                      o3[0][0] == o3[1][0] && o3[0][1] == 10 && o3[1][1] == 10,
                      fb + " " + o3[0][0] + "/" + o3[0][1]);

                // 按一组长度+SV：L1=0.2, S1=2 → S2=0.5
                string prmLenAbs = DropFrameRule.Encode("hi", "len", "abs", 0.2, 2);
                List<double[]> o4 = drop.Apply(0.6, 1.0, prmLenAbs, out fb);
                Check("drop: length+SV split solves the other SV",
                      !fb && Math.Abs(o4[0][0] - 0.2) < 1e-12 &&
                      Math.Abs(o4[1][0] - 0.4) < 1e-12 &&
                      Math.Abs(o4[1][1] - 0.5) < 1e-12,
                      o4[0][0] + "/" + o4[0][1] + " + " + o4[1][0] + "/" + o4[1][1]);

                // 低速在前：解出来两段是 (0.2,2)/(0.4,0.5)，按 SV 定高低后交换输出
                string prmLoSecond = DropFrameRule.Encode("lo", "len", "abs", 0.2, 2);
                List<double[]> o7 = drop.Apply(0.6, 1.0, prmLoSecond, out fb);
                Check("drop: low-first orders the solved pair by SV",
                      !fb && Math.Abs(o7[0][0] - 0.4) < 1e-12 && Math.Abs(o7[0][1] - 0.5) < 1e-12 &&
                      Math.Abs(o7[1][0] - 0.2) < 1e-12 && Math.Abs(o7[1][1] - 2) < 1e-12,
                      o7[0][0] + "/" + o7[0][1] + " + " + o7[1][0] + "/" + o7[1][1]);

                // 手输的其实是低速段：另一段反解成 1.25，比较后高速在前
                string prmLowInput = DropFrameRule.Encode("hi", "len", "abs", 0.2, 0.5);
                List<double[]> o8 = drop.Apply(0.6, 1.0, prmLowInput, out fb);
                Check("drop: entered SV is compared with the solved SV",
                      !fb && Math.Abs(o8[0][0] - 0.4) < 1e-12 && Math.Abs(o8[0][1] - 1.25) < 1e-12 &&
                      Math.Abs(o8[1][0] - 0.2) < 1e-12 && Math.Abs(o8[1][1] - 0.5) < 1e-12,
                      o8[0][0] + "/" + o8[0][1] + " + " + o8[1][0] + "/" + o8[1][1]);

                // 无解：取长度临界值，让另一段 SV 正好落到 0.01
                string prmLenBad = DropFrameRule.Encode("hi", "len", "abs", 0.2, 3);
                List<double[]> o5 = drop.Apply(0.6, 1.0, prmLenBad, out fb);
                Check("drop: boundary fallback clamps the length and marks red",
                      fb && o5.Count == 2 &&
                      Math.Abs(o5[1][1] - 0.01) < 1e-9 &&
                      Math.Abs(o5[0][0] + o5[1][0] - 0.6) < 1e-9 &&
                      Math.Abs(o5[0][0] * 3 + o5[1][0] * o5[1][1] - 0.6) < 1e-9,
                      o5[0][0] + "/3 + " + o5[1][0] + "/" + o5[1][1]);

                // 相对长度：0.2 × 0.6 = 0.12 → S2 = 0.75
                string prmRel = DropFrameRule.Encode("hi", "len", "rel", 0.2, 2);
                List<double[]> o6 = drop.Apply(0.6, 1.0, prmRel, out fb);
                Check("drop: relative length is a ratio of the source length",
                      !fb && Math.Abs(o6[0][0] - 0.12) < 1e-12 &&
                      Math.Abs(o6[1][1] - 0.75) < 1e-12,
                      o6[0][0] + " / " + o6[1][1]);

                // 区间：多行取交集
                List<double[]> src = new List<double[]>();
                src.Add(new double[] { 0.5, 1 });
                src.Add(new double[] { 0.5, 3 });
                double lo, hi; bool open;
                bool okH = DropFrameRule.HighRange(src, out lo, out hi, out open);
                Check("drop: high range is (maxSV, 10]",
                      okH && Math.Abs(lo - 3) < 1e-12 && Math.Abs(hi - 10) < 1e-12 && open,
                      lo + ".." + hi);
                bool okL = DropFrameRule.LowRange(src, out lo, out hi, out open);
                Check("drop: low range is [0.01, minSV)",
                      okL && Math.Abs(lo - 0.01) < 1e-12 && Math.Abs(hi - 1) < 1e-12 && open,
                      lo + ".." + hi);

                // 参数编码往返
                string enc = DropFrameRule.Encode("lo", "len", "rel", 0.35, 2.5);
                string order, mode, sub; double a, b;
                Check("drop: parameters encode and decode",
                      DropFrameRule.Decode(enc, out order, out mode, out sub, out a, out b) &&
                      order == "lo" && mode == "len" && sub == "rel" &&
                      Math.Abs(a - 0.35) < 1e-12 && Math.Abs(b - 2.5) < 1e-12,
                      enc);
            }
            catch (Exception ex)
            {
                Check("drop: rule math", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_40()
        {
            // ---- 42. 拖动：幽灵跟手 + 多行让位动画（2026-10-22）-------------
            try
            {
                BindingFlags pvG = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid pg = new PatternGrid();
                pg.Columns.Add("a", "");
                pg.Columns.Add("b", "长度");
                pg.Columns.Add("c", "SV");
                pg.Size = new Size(400, 400);
                pg.RowTemplate.Height = 24;
                pg.AllowUserToAddRows = false;
                pg.CreateControl();
                for (int i = 0; i < 6; i++) pg.Rows.Add("", ((char)('A' + i)).ToString(), "1");

                int h = pg.Rows[0].Height;
                int top = pg.ColumnHeadersHeight;
                FieldInfo fDrag = typeof(PatternGrid).GetField("_dragRow", pvG);
                FieldInfo fGhost = typeof(PatternGrid).GetField("_ghostY", pvG);
                FieldInfo fPh = typeof(PatternGrid).GetField("_phRow", pvG);
                FieldInfo fAnim = typeof(PatternGrid).GetField("_rowAnimOn", pvG);
                MethodInfo mBegin = typeof(PatternGrid).GetMethod("BeginDrag", pvG);
                MethodInfo mUpd = typeof(PatternGrid).GetMethod("UpdateDrag", pvG);
                MethodInfo mFin = typeof(PatternGrid).GetMethod("FinishRowAnim", pvG);
                MethodInfo mMove = typeof(PatternGrid).GetMethod("OnMouseMove", pvG);

                fDrag.SetValue(pg, 0);
                mBegin.Invoke(pg, new object[] { top + h / 2 });

                // 幽灵卡片的 Y 直接跟光标：鼠标猛甩也不该滞后
                int ghostY = top + h * 3 + 7;
                mMove.Invoke(pg, new object[] {
                    new MouseEventArgs(MouseButtons.Left, 0, 20, ghostY, 0) });
                float gy = (float)fGhost.GetValue(pg);
                Check("drag: ghost follows the cursor directly",
                      Math.Abs(gy - ghostY) < 0.01f, "ghostY=" + gy + " want=" + ghostY);
                mFin.Invoke(pg, null);
                Check("drag: ghost movement does not corrupt the placeholder",
                      (int)fPh.GetValue(pg) == 3 || (int)fPh.GetValue(pg) == 4,
                      "ph=" + fPh.GetValue(pg));
                pg.Dispose();

                // 一次跨多行：直接一步动画，中间的行一起让位
                PatternGrid pm = new PatternGrid();
                pm.Columns.Add("a", "");
                pm.Columns.Add("b", "长度");
                pm.Columns.Add("c", "SV");
                pm.Size = new Size(400, 400);
                pm.RowTemplate.Height = 24;
                pm.AllowUserToAddRows = false;
                pm.CreateControl();
                for (int i = 0; i < 6; i++) pm.Rows.Add("", ((char)('A' + i)).ToString(), "1");
                int h2 = pm.Rows[0].Height;
                int top2 = pm.ColumnHeadersHeight;

                fDrag.SetValue(pm, 0);
                typeof(PatternGrid).GetMethod("BeginDrag", pvG).Invoke(pm, new object[] { top2 + h2 / 2 });
                typeof(PatternGrid).GetMethod("UpdateDrag", pvG)
                    .Invoke(pm, new object[] { top2 + h2 * 5 + h2 / 2 });

                bool anim = (bool)typeof(PatternGrid).GetField("_rowAnimOn", pvG).GetValue(pm);
                int phNow = (int)typeof(PatternGrid).GetField("_phRow", pvG).GetValue(pm);
                Check("drag: a multi-row jump still animates",
                      anim && phNow == 0 && pm.Rows.Count == 7,
                      "anim=" + anim + " ph=" + phNow + " rows=" + pm.Rows.Count);

                typeof(PatternGrid).GetMethod("FinishRowAnim", pvG).Invoke(pm, null);
                int phEnd = (int)typeof(PatternGrid).GetField("_phRow", pvG).GetValue(pm);
                bool order = pm.Rows.Count == 6 &&
                             Convert.ToString(pm.Rows[0].Cells[1].Value) == "B" &&
                             Convert.ToString(pm.Rows[4].Cells[1].Value) == "F" &&
                             Convert.ToString(pm.Rows[5].Cells[1].Value) == "";
                Check("drag: a multi-row jump lands the placeholder at the target",
                      phEnd == 5 && order && pm.Rows[5].Height == h2,
                      "ph=" + phEnd + " rows=" + pm.Rows.Count +
                      " first=" + pm.Rows[0].Cells[1].Value + " last=" + pm.Rows[5].Cells[1].Value);
                pm.Dispose();

                // 反方向：从最后一行往上拖 5 行
                PatternGrid pu = new PatternGrid();
                pu.Columns.Add("a", "");
                pu.Columns.Add("b", "长度");
                pu.Columns.Add("c", "SV");
                pu.Size = new Size(400, 400);
                pu.RowTemplate.Height = 24;
                pu.AllowUserToAddRows = false;
                pu.CreateControl();
                for (int i = 0; i < 6; i++) pu.Rows.Add("", ((char)('A' + i)).ToString(), "1");
                int h3 = pu.Rows[0].Height;
                int top3 = pu.ColumnHeadersHeight;
                fDrag.SetValue(pu, 5);
                typeof(PatternGrid).GetMethod("BeginDrag", pvG).Invoke(pu, new object[] { top3 + h3 * 5 + h3 / 2 });
                typeof(PatternGrid).GetMethod("UpdateDrag", pvG)
                    .Invoke(pu, new object[] { top3 + h3 / 2 });
                typeof(PatternGrid).GetMethod("FinishRowAnim", pvG).Invoke(pu, null);
                int phUp = (int)typeof(PatternGrid).GetField("_phRow", pvG).GetValue(pu);
                Check("drag: a multi-row jump upwards lands at the top",
                      phUp == 0 && pu.Rows.Count == 6 &&
                      Convert.ToString(pu.Rows[0].Cells[1].Value) == "" &&
                      Convert.ToString(pu.Rows[1].Cells[1].Value) == "A" &&
                      Convert.ToString(pu.Rows[5].Cells[1].Value) == "E",
                      "ph=" + phUp + " rows=" + pu.Rows.Count +
                      " first=" + pu.Rows[0].Cells[1].Value + " second=" + pu.Rows[1].Cells[1].Value);
                pu.Dispose();
            }
            catch (Exception ex)
            {
                Check("drag: ghost/animation", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_41()
        {
            // ---- 43. 剪贴板：四种类型 / 映射行复制粘贴（2026-10-22）----------
            try
            {
                string cmTable, cmRow, cmId, cmPrm;
                string encMap = ClipFormats.EncodeMapRow("源|表;1", "3", "drop", "hi;sv;;4;0.5");
                bool okMap = ClipFormats.DecodeMapRow(encMap, out cmTable, out cmRow, out cmId, out cmPrm);
                Check("clip: map row encode/decode roundtrip",
                      okMap && cmTable == "源|表;1" && cmRow == "3" && cmId == "drop" &&
                      cmPrm == "hi;sv;;4;0.5", encMap);

                string csTable, csRow;
                string encSrc = ClipFormats.EncodeSource("源|表", "12");
                Check("clip: source ref encode/decode roundtrip",
                      ClipFormats.DecodeSource(encSrc, out csTable, out csRow) &&
                      csTable == "源|表" && csRow == "12", encSrc);

                string crId, crPrm;
                string encRule = ClipFormats.EncodeRule("drop", "hi;len;abs;0.2;2");
                Check("clip: rule encode/decode roundtrip",
                      ClipFormats.DecodeRule(encRule, out crId, out crPrm) &&
                      crId == "drop" && crPrm == "hi;len;abs;0.2;2", encRule);

                Check("clip: broken payloads are rejected",
                      !ClipFormats.DecodeMapRow("garbage", out cmTable, out cmRow, out cmId, out cmPrm) &&
                      !ClipFormats.DecodeSource("", out csTable, out csRow), null);

                bool clipSet = false;
                for (int i = 0; i < 6 && !clipSet; i++)
                {
                    clipSet = ClipFormats.Set(ClipFormats.MapRow, encMap, "映射行");
                    if (!clipSet) System.Threading.Thread.Sleep(40);
                }
                if (!clipSet) Console.WriteLine("DBG clipboard set failed: " + ClipFormats.LastError);
                if (clipSet)
                {
                    Check("clip: clipboard type is detected",
                          ClipFormats.Detect() == ClipFormats.Kind.MapRow,
                          ClipFormats.Detect().ToString());
                    Check("clip: type names",
                          ClipFormats.Name(ClipFormats.Kind.MapRow) == "映射行" &&
                          ClipFormats.Name(ClipFormats.Kind.SourceRef) == "源坐标" &&
                          ClipFormats.Name(ClipFormats.Kind.Text) == "普通文本", null);
                }

                // 顶部菜单栏的类型提示
                MainForm mfc = new MainForm();
                ToolStripLabel lbl = (ToolStripLabel)typeof(MainForm)
                    .GetField("_clipLabel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(mfc);
                bool lblOk = lbl != null && lbl.Text.StartsWith("剪贴板：");
                string lblText = lbl == null ? "null" : lbl.Text;
                mfc.Dispose();
                Check("clip: menu bar shows the clipboard type", lblOk, lblText);

                // 映射表：粘贴源坐标 / 规则 / 插入复制的行 / 菜单项
                MappingGrid cg = new MappingGrid();
                cg.Size = new Size(900, 400);
                cg.RowTemplate.Height = 42;
                cg.AllowUserToAddRows = false;
                cg.CreateControl();
                cg.Model.Clear();
                MapRow cma = new MapRow(); cma.SourceTable = "A"; cma.SourceRow = "1";
                MapRow cmb = new MapRow(); cmb.SourceTable = "B"; cmb.SourceRow = "2";
                cg.Model.Add(cma); cg.Model.Add(cmb);
                cg.Rebuild();
                cg.CreateControl();
                Application.DoEvents();

                cg.ClearSelection();
                cg.SelectBlockForClick(cma, false);
                cg.CurrentCell = cg.Rows[0].Cells[MappingGrid.ColRow];

                bool setSrc = false;
                for (int i = 0; i < 6 && !setSrc; i++)
                {
                    setSrc = ClipFormats.Set(ClipFormats.SourceRef,
                        ClipFormats.EncodeSource("表X", "7"), "表X\t7");
                    if (!setSrc) System.Threading.Thread.Sleep(40);
                }
                if (setSrc)
                {
                    cg.PasteSourceRef();
                    Check("clip: paste source ref applies to the selected row",
                          cma.SourceTable == "表X" && cma.SourceRow == "7",
                          cma.SourceTable + "/" + cma.SourceRow);
                }

                bool setRule = false;
                for (int i = 0; i < 6 && !setRule; i++)
                {
                    setRule = ClipFormats.Set(ClipFormats.MapRule,
                        ClipFormats.EncodeRule("drop", "hi;sv;;4;0.5"), "掉帧");
                    if (!setRule) System.Threading.Thread.Sleep(40);
                }
                if (setRule)
                {
                    cg.PasteRule();
                    Check("clip: paste rule (with params) applies to the selected row",
                          cma.RuleId == "drop" && cma.Params == "hi;sv;;4;0.5",
                          cma.RuleId + "/" + cma.Params);
                }

                // 多选：源坐标贴到全部选中的行
                cg.ClearSelection();
                cg.SelectBlockForClick(cma, false);
                cg.SelectBlockForClick(cmb, false);
                bool setSrc2 = false;
                for (int i = 0; i < 6 && !setSrc2; i++)
                {
                    setSrc2 = ClipFormats.Set(ClipFormats.SourceRef,
                        ClipFormats.EncodeSource("表Y", "9"), "表Y\t9");
                    if (!setSrc2) System.Threading.Thread.Sleep(40);
                }
                if (setSrc2)
                {
                    cg.PasteSourceRef();
                    Check("clip: paste source ref applies to every selected row",
                          cma.SourceTable == "表Y" && cma.SourceRow == "9" &&
                          cmb.SourceTable == "表Y" && cmb.SourceRow == "9",
                          cma.SourceTable + "/" + cmb.SourceTable);
                }

                // 插入复制的映射行（在选中行下方，多条按顺序）
                string two = ClipFormats.EncodeMapRow("T", "1", "keep", "") + "\n" +
                             ClipFormats.EncodeMapRow("T", "2", "drop", "hi;sv;;4;0.5");
                bool setRows = false;
                for (int i = 0; i < 6 && !setRows; i++)
                {
                    setRows = ClipFormats.Set(ClipFormats.MapRow, two, "T\t1\nT\t2");
                    if (!setRows) System.Threading.Thread.Sleep(40);
                }
                if (setRows)
                {
                    cg.ClearSelection();
                    cg.CurrentCell = cg.Rows[0].Cells[MappingGrid.ColRow];
                    int before = cg.Model.Count;
                    cg.InsertCopiedRows();
                    Check("clip: insert copied mapping rows below the selection",
                          cg.Model.Count == before + 2 &&
                          cg.Model[1].SourceTable == "T" && cg.Model[1].SourceRow == "1" &&
                          cg.Model[2].RuleId == "drop" && cg.Model[2].Params == "hi;sv;;4;0.5",
                          "n=" + cg.Model.Count + " second=" + cg.Model[1].SourceTable);
                }

                // 菜单项：单选 / 多选
                cg.ClearSelection();
                cg.SelectBlockForClick(cma, false);
                bool setMenuClip = false;
                for (int i = 0; i < 6 && !setMenuClip; i++)
                {
                    setMenuClip = ClipFormats.Set(ClipFormats.MapRow, two, "T\t1\nT\t2");
                    if (!setMenuClip) System.Threading.Thread.Sleep(40);
                }
                if (setMenuClip)
                {
                    ContextMenuStrip menu1 = cg.BuildMapMenu();
                    string[] texts1 = new string[menu1.Items.Count];
                    for (int i = 0; i < menu1.Items.Count; i++) texts1[i] = menu1.Items[i].Text;
                    menu1.Dispose();
                    bool m1 = Array.IndexOf(texts1, "复制映射行") >= 0 &&
                              Array.IndexOf(texts1, "复制源坐标") >= 0 &&
                              Array.IndexOf(texts1, "复制变换规则") >= 0 &&
                              Array.IndexOf(texts1, "在下方插入复制的映射行") >= 0;
                    Check("clip: single-row menu offers copy row/source/rule + insert", m1,
                          string.Join(",", texts1));
                }

                cg.ClearSelection();
                cg.SelectBlockForClick(cma, false);
                cg.SelectBlockForClick(cmb, false);
                bool setSrc3 = false;
                for (int i = 0; i < 6 && !setSrc3; i++)
                {
                    setSrc3 = ClipFormats.Set(ClipFormats.SourceRef,
                        ClipFormats.EncodeSource("表Z", "3"), "表Z\t3");
                    if (!setSrc3) System.Threading.Thread.Sleep(40);
                }
                if (setSrc3)
                {
                    ContextMenuStrip menu2 = cg.BuildMapMenu();
                    string[] texts2 = new string[menu2.Items.Count];
                    for (int i = 0; i < menu2.Items.Count; i++) texts2[i] = menu2.Items[i].Text;
                    menu2.Dispose();
                    bool m2 = Array.IndexOf(texts2, "复制映射行") >= 0 &&
                              Array.IndexOf(texts2, "粘贴源坐标") >= 0 &&
                              Array.IndexOf(texts2, "复制源坐标") < 0 &&
                              Array.IndexOf(texts2, "复制变换规则") < 0;
                    Check("clip: multi-row menu offers copy + paste source ref only", m2,
                          string.Join(",", texts2));
                }
                cg.Dispose();
            }
            catch (Exception ex)
            {
                Check("clip: mapping clipboard", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

    }
}
