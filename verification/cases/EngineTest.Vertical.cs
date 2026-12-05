using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_55()
        {
            // ---- 58. 单周期竖线：单选/拖动/范围/取消（2026-10-26）------------
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                Result r = new Result();
                r.Rows.Add(new PatternRow(0.5, 1.0, 1));
                r.Rows.Add(new PatternRow(0.5, 2.0, 2));

                PreviewCanvas cv = new PreviewCanvas();
                cv.CycleMode = true;
                cv.Editable = true;
                cv.Size = new Size(700, 420);
                cv.SetData(r, new Config());
                cv.VLineRangeProvider = delegate (int l, int rr) { return new double[] { -0.2, 0.2 }; };
                cv.VLineLengthsProvider = delegate (int l, int rr, double d)
                {
                    return new double[] { r.Rows[l].Length + d, r.Rows[rr].Length - d };
                };
                int commitL = -1, commitR = -1;
                double commitD = double.NaN;
                cv.VLineCommitted += delegate (int l, int rr, double d) { commitL = l; commitR = rr; commitD = d; };
                List<int> selHook = null;
                cv.SelectionChanged += delegate (List<int> rows) { selHook = rows; };

                MethodInfo dn = typeof(PreviewCanvas).GetMethod("OnMouseDown", nf);
                MethodInfo mvm = typeof(PreviewCanvas).GetMethod("OnMouseMove", nf);
                MethodInfo up = typeof(PreviewCanvas).GetMethod("OnMouseUp", nf);
                MethodInfo kd = typeof(PreviewCanvas).GetMethod("OnKeyDown", nf);

                int vx = (int)cv.XOf(0.5);
                int vy = (int)cv.YOf(1.5);
                int hx = (int)cv.XOf(0.25);
                int hy = (int)cv.YOf(1.0);

                // 单击竖线：单选；横线清空；数据表映射钩子收到空选择
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                int vl = (int)typeof(PreviewCanvas).GetField("_vLineLeft", nf).GetValue(cv);
                int vr = (int)typeof(PreviewCanvas).GetField("_vLineRight", nf).GetValue(cv);
                Check("vline: click selects a single vertical boundary",
                      vl == 0 && vr == 1 && cv.SelectedCount == 0 &&
                      selHook != null && selHook.Count == 0,
                      "left=" + vl + " right=" + vr + " sel=" + cv.SelectedCount);

                // Ctrl 不能选竖线；已选中时 Ctrl 立即取消
                cv.CtrlOverride = true;
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                cv.CtrlOverride = false;
                vl = (int)typeof(PreviewCanvas).GetField("_vLineLeft", nf).GetValue(cv);
                Check("vline: Ctrl cancels a selected vertical line and cannot select it",
                      vl < 0 && cv.SelectedCount == 0, "left=" + vl);

                // 点横线会清竖线；再点竖线会清横线
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, hx, hy, 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, hx, hy, 0) });
                vl = (int)typeof(PreviewCanvas).GetField("_vLineLeft", nf).GetValue(cv);
                Check("vline: horizontal click clears the vertical selection",
                      vl < 0 && cv.SelectedCount == 1, "left=" + vl + " sel=" + cv.SelectedCount);
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                Check("vline: vertical click clears horizontal rows",
                      cv.SelectedCount == 0, "sel=" + cv.SelectedCount);

                // 第二次按住才拖：拖动中不提交，松手才提交
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                int mx = (int)cv.XOf(0.6);
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, mx, vy, 0) });
                double dragD = (double)typeof(PreviewCanvas).GetField("_vDragDelta", nf).GetValue(cv);
                Check("vline: dragging previews a length delta without committing",
                      dragD > 0.05 && double.IsNaN(commitD), "delta=" + dragD + " commit=" + commitD);
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, mx, vy, 0) });
                Check("vline: releasing commits left/right and delta",
                      commitL == 0 && commitR == 1 && Math.Abs(commitD - dragD) < 1e-9,
                      "l=" + commitL + " r=" + commitR + " d=" + commitD);

                // Esc 取消：不提交，竖线仍选中
                commitD = double.NaN;
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, mx, vy, 0) });
                kd.Invoke(cv, new object[] { new KeyEventArgs(Keys.Escape) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, mx, vy, 0) });
                vl = (int)typeof(PreviewCanvas).GetField("_vLineLeft", nf).GetValue(cv);
                Check("vline: Esc aborts the drag and keeps the selection",
                      double.IsNaN(commitD) && vl == 0, "commit=" + commitD + " left=" + vl);

                // 框选：开始刷选即取消竖线，只保留横线
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                    (int)cv.XOf(0.05), (int)cv.YOf(1.5), 0) });
                mvm.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0,
                    (int)cv.XOf(0.95), (int)cv.YOf(2.5), 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1,
                    (int)cv.XOf(0.95), (int)cv.YOf(2.5), 0) });
                vl = (int)typeof(PreviewCanvas).GetField("_vLineLeft", nf).GetValue(cv);
                Check("vline: brush clears the vertical line and selects rows",
                      vl < 0 && cv.SelectedCount >= 1, "left=" + vl + " sel=" + cv.SelectedCount);
                cv.Dispose();
            }
            catch (Exception ex)
            {
                Check("vline: select/drag/cancel", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_56()
        {
            // ---- 59. 竖线在主窗体：不映射表格 + 拖动改两段长度（2026-10-26）----
            try
            {
                BindingFlags nf = BindingFlags.NonPublic | BindingFlags.Instance;
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(),
                    "sp_vline_" + Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                MainForm m = new MainForm();
                PatternGrid g = (PatternGrid)typeof(MainForm).GetField("_grid", nf).GetValue(m);
                PreviewCanvas cv = (PreviewCanvas)typeof(MainForm).GetField("_cycle", nf).GetValue(m);
                g.CreateControl();
                MethodInfo recompute = typeof(MainForm).GetMethod("Recompute", nf);
                MethodInfo dn = typeof(PreviewCanvas).GetMethod("OnMouseDown", nf);
                MethodInfo mv = typeof(PreviewCanvas).GetMethod("OnMouseMove", nf);
                MethodInfo up = typeof(PreviewCanvas).GetMethod("OnMouseUp", nf);
                FieldInfo autoField = typeof(MainForm).GetField("_autoRowIndex", nf);

                g.Rows.Clear();
                g.Rows.Add("", "0.45", "1");
                g.Rows.Add("", "0.45", "2");
                autoField.SetValue(m, -1);
                recompute.Invoke(m, null);

                cv.Size = new Size(700, 420);
                cv.CreateControl();
                cv.SetData((Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m),
                           (Config)typeof(MainForm).GetField("_cfg", nf).GetValue(m));

                int vx = (int)cv.XOf(0.45);
                int vy = (int)cv.YOf(1.5);
                int hitRight;
                int hitLeft = cv.HitVLine(new Point(vx, vy), out hitRight);

                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0) });
                int vl = (int)typeof(PreviewCanvas).GetField("_vLineLeft", nf).GetValue(cv);
                Check("vline: selecting a vertical line leaves the table unselected",
                      hitLeft == 0 && hitRight == 1 && vl == 0 &&
                      g.SelectedCells.Count == 0 && cv.SelectedCount == 0,
                      "hit=" + hitLeft + "/" + hitRight + " left=" + vl +
                      " cells=" + g.SelectedCells.Count + " sel=" + cv.SelectedCount);

                // 再按住往右拖：左段 +、右段 -，松手才重算
                double beforeL = 0.45, beforeR = 0.45;
                int mx = (int)cv.XOf(0.6);
                dn.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, vx + 4, vy, 0) });
                mv.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 0, mx, vy, 0) });
                double dragDelta = (double)typeof(PreviewCanvas).GetField("_vDragDelta", nf).GetValue(cv);
                double[] preview = cv.VLineLengthsProvider == null ? null : cv.VLineLengthsProvider(0, 1, dragDelta);
                double totalLen = 0;
                foreach (PatternRow pr in ((Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m)).Rows)
                    totalLen += pr.Length;
                float lineX = preview == null ? -1 : cv.XOf(preview[0] / totalLen);
                Check("vline: preview line follows the cursor",
                      preview != null && Math.Abs(lineX - mx) <= 2.5,
                      "lineX=" + lineX + " mx=" + mx + " d=" + dragDelta +
                      " lens=" + (preview == null ? "null" : preview[0] + "/" + preview[1]));
                double midL;
                double.TryParse(Convert.ToString(g.Rows[0].Cells[1].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out midL);
                Check("vline: data is not changed during the drag",
                      Math.Abs(midL - beforeL) < 1e-9, "mid=" + midL);

                up.Invoke(cv, new object[] { new MouseEventArgs(MouseButtons.Left, 1, mx, vy, 0) });
                double afterL, afterR;
                double.TryParse(Convert.ToString(g.Rows[0].Cells[1].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out afterL);
                double.TryParse(Convert.ToString(g.Rows[1].Cells[1].Value, CultureInfo.InvariantCulture),
                    NumberStyles.Float, CultureInfo.InvariantCulture, out afterR);
                Result after = (Result)typeof(MainForm).GetField("_cycleRes", nf).GetValue(m);
                Check("vline: releasing moves length from the right row to the left row",
                      (afterL > beforeL + 0.02 && afterR < beforeR - 0.02) ||
                      (afterL < beforeL - 0.02 && afterR > beforeR + 0.02),
                      "left=" + afterL + " right=" + afterR);
                Check("vline: both sides stay above 1e-6 and auto recalculates",
                      afterL > 1e-6 && afterR > 1e-6 &&
                      (!after.HasAuto || after.AutoLength > 1e-6),
                      "auto=" + after.AutoLength);
                cv.Dispose();
                m.Dispose();
            }
            catch (Exception ex)
            {
                Check("vline: main form", false, ex.GetType().Name + ": " + ex.Message);
            }
        }
    }
}
