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
        static void RunSection_14()
        {
            // ---- 16. 退出时保存未保存的项目（C9/C10）-------------------------
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_exit_test");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                MainForm mf2 = new MainForm();
                BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;

                FieldInfo fDocs = typeof(MainForm).GetField("_docs", priv);
                FieldInfo fIdx = typeof(MainForm).GetField("_docIndex", priv);
                FieldInfo fBase = typeof(MainForm).GetField("_base", priv);
                MethodInfo mDirty = typeof(MainForm).GetMethod("DirtyDocs", priv);
                MethodInfo mSaveAll = typeof(MainForm).GetMethod("SaveDirtyDocs", priv);
                MethodInfo mSaveDoc = typeof(MainForm).GetMethod("SaveDoc", priv);
                MethodInfo mConfirm = typeof(MainForm).GetMethod("ConfirmExit", priv);

                List<Doc> docs = (List<Doc>)fDocs.GetValue(mf2);
                TextBox initialNotes = (TextBox)typeof(MainForm).GetField("_notes", priv).GetValue(mf2);
                PatternGrid initialGrid = (PatternGrid)typeof(MainForm).GetField("_grid", priv).GetValue(mf2);
                Func<int> manualRows = delegate
                {
                    return initialGrid.Rows.Cast<DataGridViewRow>()
                        .Count(r => !r.IsNewRow && !PatternGrid.IsAuto(r));
                };
                Check("pattern defaults: clean startup has no sample rows or notes",
                      manualRows() == 0 && initialNotes.Text.Length == 0 &&
                      docs[0].Current.Rows.Count == 0 && docs[0].Current.Notes.Length == 0 && !docs[0].Dirty, "");
                Check("pattern defaults: blank NOTE remains editable",
                      initialNotes.Enabled && !initialNotes.ReadOnly, "");

                typeof(MainForm).GetMethod("InsertRowAt", priv).Invoke(mf2, new object[] { 0 });
                DataGridViewRow firstInput = initialGrid.Rows.Cast<DataGridViewRow>()
                    .First(r => !r.IsNewRow && !PatternGrid.IsAuto(r));
                Check("pattern defaults: a blank pattern accepts an editable manual row",
                      !firstInput.Cells[1].ReadOnly && !firstInput.Cells[2].ReadOnly, "");
                firstInput.Cells[1].Value = "0.25";
                firstInput.Cells[2].Value = "2";
                initialNotes.Text = "00:01:000 (1000|0,1500|1) - ";
                typeof(MainForm).GetMethod("NewSheet", priv).Invoke(mf2, null);
                Check("pattern defaults: new pattern has empty data and NOTE",
                      manualRows() == 0 && initialNotes.Text.Length == 0 &&
                      docs[0].Current.Rows.Count == 0 && docs[0].Current.Notes.Length == 0, "");
                typeof(MainForm).GetMethod("SwitchSheet", priv).Invoke(mf2, new object[] { 0 });
                NormalRow previousInput = docs[0].Current.Rows[0] as NormalRow;
                Check("pattern defaults: returning to the previous pattern keeps edits",
                      manualRows() == 1 && initialNotes.Text.Contains("1000|0") &&
                      previousInput != null && double.Parse(previousInput.Length, CultureInfo.InvariantCulture) == 0.25 && previousInput.Sv == "2", "");
                typeof(MainForm).GetMethod("NewDoc", priv).Invoke(mf2, null);
                Check("pattern defaults: new project has empty data and NOTE",
                      manualRows() == 0 && initialNotes.Text.Length == 0 &&
                      docs[1].Current.Rows.Count == 0 && docs[1].Current.Notes.Length == 0 && !docs[1].Dirty, "");
                LoadPatternSample(mf2);
                Check("pattern defaults: explicit sample still loads its data and NOTE",
                      manualRows() == 3 && initialNotes.Text.Contains("142948|3"), "");

                // 下方保存用例显式使用示例夹具，不依赖首启自动载入示例。
                docs.Clear();

                // 当前项目 + 后台项目（后台这个有未保存修改）
                Doc cur = new Doc();
                cur.Sheets.Add(new Sheet("当前"));
                cur.Sheets[0].Rows.Add(new NormalRow("0.5", "2"));
                cur.Path = System.IO.Path.Combine(dir, "cur.svproj");

                Doc back = new Doc();
                back.Sheets.Add(new Sheet("后台"));
                back.Sheets[0].Rows.Add(new NormalRow("0.25", "3"));
                back.Sheets[0].Notes = "后台 note";
                back.Path = System.IO.Path.Combine(dir, "back.svproj");
                back.Dirty = true;

                docs.Add(cur);
                docs.Add(back);
                fIdx.SetValue(mf2, 0);

                List<Doc> dirty = (List<Doc>)mDirty.Invoke(mf2, null);
                Check("exit: only the dirty doc is listed",
                      dirty.Count == 1 && dirty[0] == back, "dirty=" + dirty.Count);

                bool saved = (bool)mSaveAll.Invoke(mf2, null);
                Check("exit: save-all returns true", saved, null);
                Check("exit: dirty flag cleared after save-all", !back.Dirty, null);
                Check("exit: save-all does not write the active doc",
                      !System.IO.File.Exists(cur.Path), cur.Path);

                Doc backOnDisk = ProjectFile.Load(back.Path);
                Check("exit: background doc keeps its own content",
                      backOnDisk.Sheets[0].Name == "后台" &&
                      backOnDisk.Sheets[0].Notes == "后台 note" &&
                      backOnDisk.Sheets[0].Rows.Count == 1 &&
                      ((NormalRow)backOnDisk.Sheets[0].Rows[0]).Length == "0.25" &&
                      ((NormalRow)backOnDisk.Sheets[0].Rows[0]).Sv == "3",
                      backOnDisk.Sheets[0].Name + " rows=" + backOnDisk.Sheets[0].Rows.Count);

                // 普通保存仍然先把界面收进当前项目（SaveDoc 的原有行为）
                TextBox baseBox = (TextBox)fBase.GetValue(mf2);
                baseBox.Text = "1.25";
                bool okCur = (bool)mSaveDoc.Invoke(mf2, new object[] { false });
                Doc curOnDisk = ProjectFile.Load(cur.Path);
                Check("exit: save current captures the UI",
                      okCur && Math.Abs(curOnDisk.Sheets[0].Base - 1.25) < 1e-9 &&
                      curOnDisk.Sheets[0].Rows.Count == 3,
                      "base=" + curOnDisk.Sheets[0].Base + " rows=" + curOnDisk.Sheets[0].Rows.Count);

                // 没有未保存的项目：ConfirmExit 直接放行（不弹窗）
                bool canExit = (bool)mConfirm.Invoke(mf2, new object[] { null });
                Check("exit: no dirty docs -> exit without prompt", canExit, null);

                string stateText = System.IO.File.Exists(Store.StatePath())
                    ? System.IO.File.ReadAllText(Store.StatePath(), Encoding.UTF8) : "";
                Check("exit: state remembers both open projects",
                      stateText.IndexOf(cur.Path, StringComparison.OrdinalIgnoreCase) >= 0 &&
                      stateText.IndexOf(back.Path, StringComparison.OrdinalIgnoreCase) >= 0 &&
                      !stateText.Contains("pattern=") && !stateText.Contains("notes="),
                      stateText);

                docs.Insert(0, new Doc());
                fIdx.SetValue(mf2, 1);
                typeof(MainForm).GetMethod("SaveState", priv).Invoke(mf2, new object[] { false });
                using (MainForm reopened = new MainForm())
                {
                    var restoredDocs = (List<Doc>)fDocs.GetValue(reopened);
                    int active = (int)fIdx.GetValue(reopened);
                    Check("exit: restart restores the saved active project even after an unnamed tab",
                          restoredDocs.Count == 2 && restoredDocs[active].Path == cur.Path, "");
                }
                docs.RemoveAt(0);

                // 关掉后台项目后再退出：状态里不能再留着它（否则下次启动会“复活”）
                docs.RemoveAt(1);
                fIdx.SetValue(mf2, 0);
                bool stillExits = (bool)mConfirm.Invoke(mf2, new object[] { null });
                Check("exit: still exits after closing a project", stillExits, null);
                stateText = System.IO.File.ReadAllText(Store.StatePath(), Encoding.UTF8);
                Check("exit: closed project is not remembered",
                      stateText.IndexOf(back.Path, StringComparison.OrdinalIgnoreCase) < 0,
                      stateText);
                mf2.Dispose();

                System.IO.File.WriteAllText(Store.StatePath(),
                    "keeppitch=0\nundolimit=3\npattern=0.5:9\nnotes=b2xk\n", Encoding.UTF8);
                System.IO.File.Delete(GlobalSettings.SettingsPath());
                GlobalSettings.Load();
                Check("settings: state.ini cannot supply global settings",
                      GlobalSettings.KeepPitchOnSpeed &&
                      GlobalSettings.UndoLimit == GlobalSettings.UndoLimitDefault &&
                      !System.IO.File.Exists(GlobalSettings.SettingsPath()), "");
                FieldInfo fNotes = typeof(MainForm).GetField("_notes", priv);
                const string draftNotes = "emergency draft";
                using (MainForm draft = new MainForm())
                {
                    TextBox notes = (TextBox)fNotes.GetValue(draft);
                    Check("exit: startup ignores unmarked pattern fields", notes.Text.Length == 0, "");

                    ((TextBox)fBase.GetValue(draft)).Text = "1.75";
                    notes.Text = draftNotes;
                    draft.SvTrackProject.Dirty = true;
                    bool emergencyExit = (bool)mConfirm.Invoke(draft,
                        new object[] { new FormClosingEventArgs(CloseReason.WindowsShutDown, false) });
                    Check("exit: system shutdown records a marked emergency draft",
                          emergencyExit && System.IO.File.ReadAllText(Store.StatePath(), Encoding.UTF8).Contains("draft=1"), "");
                }
                using (MainForm recovered = new MainForm())
                {
                    Check("exit: restart recovers the emergency draft as unsaved",
                          ((TextBox)fNotes.GetValue(recovered)).Text == draftNotes &&
                          ((TextBox)fBase.GetValue(recovered)).Text == "1.75" &&
                          recovered.SvTrackProject.Dirty, "");
                }
            }
            catch (Exception ex)
            {
                Check("exit: save dirty docs on quit", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_15()
        {
            // ---- 17. 输出折线图跟着控件大小重排（下半部分不缩放的老问题）-------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_chart_test"));
                MainForm mf3 = new MainForm();
                LoadPatternSample(mf3);
                BindingFlags priv3 = BindingFlags.NonPublic | BindingFlags.Instance;

                PreviewCanvas cv = (PreviewCanvas)typeof(MainForm)
                    .GetField("_canvas", priv3).GetValue(mf3);
                FieldInfo fPlot = typeof(PreviewCanvas).GetField("_plot", priv3);
                FieldInfo fCW = typeof(PreviewCanvas).GetField("_contentW", priv3);
                FieldInfo fOX = typeof(PreviewCanvas).GetField("_offX", priv3);

                Rectangle pl0 = (Rectangle)fPlot.GetValue(cv);
                int w0 = cv.Width, h0 = cv.Height;
                Check("chart: plot matches the canvas at startup",
                      pl0.Width == w0 - Ui.S(52) - Ui.S(14) &&
                      pl0.Height == h0 - Ui.S(32) - Ui.S(84),
                      "plot=" + pl0 + " canvas=" + w0 + "x" + h0);

                // 把窗口拉大：图表要跟着变大（以前只有上半部分的单周期折线图会重算）
                mf3.ClientSize = new Size(Ui.S(1500), Ui.S(980));
                Rectangle pl1 = (Rectangle)fPlot.GetValue(cv);
                Check("chart: plot follows the window size",
                      cv.Width > w0 && pl1.Width == cv.Width - Ui.S(52) - Ui.S(14),
                      "plot=" + pl1 + " canvas=" + cv.Width);

                using (Bitmap bmp = new Bitmap(cv.Width, cv.Height))
                {
                    cv.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    int right = RightmostColor(bmp, Color.FromArgb(88, 166, 255), 24);
                    Check("chart: curve reaches the right edge",
                          right >= bmp.Width - Ui.S(30),
                          "rightmost=" + right + " width=" + bmp.Width);

                    // 橙色只能出现在自动段的水平线上：任何一列橙色像素数都不该达到一条竖线的量
                    int maxOrange = MaxColumnCount(bmp, Color.FromArgb(240, 136, 62), 24);
                    Check("chart: auto colour never runs vertically",
                          maxOrange <= Ui.S(8), "maxOrangeInColumn=" + maxOrange);
                }

                // 放大后再改窗口大小：缩放比例不变，滚动偏移重新夹回范围内
                cv.ZoomInX();
                int zoomedW = (int)fCW.GetValue(cv);
                Check("chart: zoom 1.25x",
                      Math.Abs(zoomedW - Math.Round(pl1.Width * 1.25)) <= 1,
                      "cw=" + zoomedW + " plot=" + pl1.Width);

                mf3.ClientSize = new Size(Ui.S(1300), Ui.S(980));
                Rectangle pl2 = (Rectangle)fPlot.GetValue(cv);
                int cw2 = (int)fCW.GetValue(cv);
                int ox = (int)fOX.GetValue(cv);
                Check("chart: resize keeps the zoom factor",
                      Math.Abs(cw2 - Math.Round(pl2.Width * 1.25)) <= 1,
                      "cw=" + cw2 + " plot=" + pl2.Width);
                Check("chart: offset stays inside the content",
                      ox >= 0 && ox <= Math.Max(0, cw2 - pl2.Width),
                      "off=" + ox + " max=" + (cw2 - pl2.Width));

            }
            catch (Exception ex)
            {
                Check("chart: timeline relayout on resize", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_16()
        {
            // ---- 18. 界面改名 / 分隔条 / 单周期折线图缩放 ---------------------
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_ui2_test");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                MainForm mf4 = new MainForm();
                BindingFlags priv4 = BindingFlags.NonPublic | BindingFlags.Instance;

                List<string> titles = CardTitles(mf4);
                string joined = string.Join(" | ", titles.ToArray());
                Check("ui: card 基本参数", titles.Contains("基本参数"), joined);
                Check("ui: card 数据表",
                      titles.Exists(delegate (string s) { return s.StartsWith("数据表"); }), joined);
                Check("ui: card NOTE 输入",
                      titles.Contains("NOTE 输入（粘贴从 osu!editor 界面复制的 note）"), joined);
                Check("ui: card 输出绿线", titles.Contains("输出绿线"), joined);

                PreviewCanvas cyc = (PreviewCanvas)typeof(MainForm).GetField("_cycle", priv4).GetValue(mf4);
                PreviewCanvas outC = (PreviewCanvas)typeof(MainForm).GetField("_canvas", priv4).GetValue(mf4);
                Check("ui: 单周期折线图标题",
                      cyc.Title == "单周期折线图（横轴 = 长度比例）", cyc.Title);
                Check("ui: 输出折线图标题", outC.Title == "输出折线图", outC.Title);

                FieldInfo fCW = typeof(PreviewCanvas).GetField("_contentW", priv4);
                FieldInfo fPlot = typeof(PreviewCanvas).GetField("_plot", priv4);
                int w0 = (int)fCW.GetValue(cyc);
                cyc.ZoomInX();
                Rectangle zplot = (Rectangle)fPlot.GetValue(cyc);
                int w1 = (int)fCW.GetValue(cyc);
                Check("ui: cycle zoom = 1.25x", Math.Abs(cyc.ZoomX - 1.25f) < 1e-3f, "" + cyc.ZoomX);
                Check("ui: cycle content grows with zoom",
                      w1 > w0 && Math.Abs(w1 - Math.Round(zplot.Width * 1.25)) <= 1,
                      "w0=" + w0 + " w1=" + w1 + " plot=" + zplot.Width);
                HScrollBar cycHs = (HScrollBar)typeof(PreviewCanvas).GetField("_hs", priv4).GetValue(cyc);
                // 窗口没显示时 Visible 恒为 false，只能看 UpdateLayout 是否真的按“要滚动条”排过版
                Check("ui: cycle scrollbar armed when zoomed",
                      cycHs.LargeChange == zplot.Width &&
                      cycHs.Maximum == Math.Max(cycHs.LargeChange, w1 - 1),
                      "large=" + cycHs.LargeChange + " max=" + cycHs.Maximum + " plot=" + zplot.Width);

                using (Bitmap bmp = new Bitmap(cyc.Width, cyc.Height))
                {
                    cyc.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    int blue = CountColor(bmp, Color.FromArgb(88, 166, 255), 24);
                    Check("ui: cycle chart paints when zoomed", blue > 20, "blue=" + blue);

                    Rectangle[] btns = (Rectangle[])typeof(PreviewCanvas)
                        .GetMethod("ButtonRects", priv4).Invoke(cyc, null);
                    int fill = btns.Length > 1
                        ? CountColorIn(bmp, btns[1], Ui.ButtonBg, 8) : 0;
                    Rectangle[] mbtns = (Rectangle[])typeof(PreviewCanvas)
                        .GetMethod("ModeRects", priv4).Invoke(cyc, null);
                    Check("ui: cycle chart draws the zoom buttons",
                          btns.Length == 4 && mbtns.Length == 5 && fill > 100,
                          "buttons=" + btns.Length + " modes=" + mbtns.Length + " fill=" + fill);
                }

                // 分隔条：拖出来的占比写到 RowStyles，并夹在 18%~82%
                TableLayoutPanel charts = (TableLayoutPanel)typeof(MainForm)
                    .GetField("_charts", priv4).GetValue(mf4);
                ChartSplitter cs = (ChartSplitter)typeof(MainForm)
                    .GetField("_chartSplit", priv4).GetValue(mf4);
                MethodInfo mApply = typeof(MainForm).GetMethod("ApplyChartSplit", priv4);

                mApply.Invoke(mf4, new object[] { 0.3f });
                Check("ui: split 30/70",
                      Math.Abs(charts.RowStyles[0].Height - 30f) < 1e-3 &&
                      Math.Abs(charts.RowStyles[2].Height - 70f) < 1e-3,
                      charts.RowStyles[0].Height + "/" + charts.RowStyles[2].Height);
                Check("ui: splitter ratio follows", Math.Abs(cs.Ratio - 0.3f) < 1e-3, "" + cs.Ratio);

                cs.Nudge(0.1f);
                Check("ui: dragging moves the divider to 40%",
                      Math.Abs(charts.RowStyles[0].Height - 40f) < 1e-3, "" + charts.RowStyles[0].Height);

                cs.Nudge(1f);
                Check("ui: divider clamps at 82%",
                      Math.Abs(charts.RowStyles[0].Height - 82f) < 1e-3, "" + charts.RowStyles[0].Height);
                cs.Nudge(-1f);
                Check("ui: divider clamps at 18%",
                      Math.Abs(charts.RowStyles[0].Height - 18f) < 1e-3, "" + charts.RowStyles[0].Height);

                // 拖动换算用屏幕坐标（控件会跟着边界移动），这里单测公式
                Check("ui: drag math 0.5 + 100/400 = 0.75",
                      Math.Abs(ChartSplitter.RatioAfterDrag(0.5f, 100, 400) - 0.75f) < 1e-4f,
                      "" + ChartSplitter.RatioAfterDrag(0.5f, 100, 400));
                Check("ui: drag math clamps",
                      Math.Abs(ChartSplitter.RatioAfterDrag(0.5f, 1000, 400) - 0.82f) < 1e-4f &&
                      Math.Abs(ChartSplitter.RatioAfterDrag(0.5f, -1000, 400) - 0.18f) < 1e-4f, null);
                Check("ui: drag math guards zero height",
                      Math.Abs(ChartSplitter.RatioAfterDrag(0.4f, 50, 0) - 0.4f) < 1e-4f, null);

                mApply.Invoke(mf4, new object[] { 0.4f });
                typeof(MainForm).GetMethod("CaptureUi", priv4).Invoke(mf4, null);
                System.Collections.IList docs4 = (System.Collections.IList)typeof(MainForm)
                    .GetField("_docs", priv4).GetValue(mf4);
                Doc doc4 = (Doc)docs4[0];
                Check("ui: split ratio saved to the sheet",
                      Math.Abs(doc4.Current.SplitRatio - 0.4f) < 1e-3, "" + doc4.Current.SplitRatio);
            }
            catch (Exception ex)
            {
                Check("ui: renamed cards / splitter / cycle zoom",
                      false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_17()
        {
            // ---- 19. 基本参数卡：三行两列 + “?” 悬停说明 ---------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_params_test"));
                MainForm mf5 = new MainForm();
                BindingFlags priv5 = BindingFlags.NonPublic | BindingFlags.Instance;

                TextBox tbBase = (TextBox)typeof(MainForm).GetField("_base", priv5).GetValue(mf5);
                TextBox tbMeter = (TextBox)typeof(MainForm).GetField("_meter", priv5).GetValue(mf5);
                TextBox tbOffset = (TextBox)typeof(MainForm).GetField("_offset", priv5).GetValue(mf5);
                TextBox tbHide = (TextBox)typeof(MainForm).GetField("_hide", priv5).GetValue(mf5);
                CheckBox cbKiai = (CheckBox)typeof(MainForm).GetField("_kiai", priv5).GetValue(mf5);
                CheckBox cbKeep = (CheckBox)typeof(MainForm).GetField("_keepAvg", priv5).GetValue(mf5);

                Check("params: row1 = 基准速度 + 维持平均速度",
                      tbBase.Top == cbKeep.Top, tbBase.Top + " vs " + cbKeep.Top);
                Check("params: row2 = meter + kiai",
                      tbMeter.Top == cbKiai.Top, tbMeter.Top + " vs " + cbKiai.Top);
                Check("params: row3 = 偏移 + 删除尾段",
                      tbOffset.Top == tbHide.Top, tbOffset.Top + " vs " + tbHide.Top);
                Check("params: rows top to bottom",
                      tbBase.Top < tbMeter.Top && tbMeter.Top < tbOffset.Top,
                      tbBase.Top + " / " + tbMeter.Top + " / " + tbOffset.Top);
                Check("params: left column aligned",
                      tbBase.Left == tbMeter.Left && tbMeter.Left == tbOffset.Left,
                      tbBase.Left + " / " + tbMeter.Left + " / " + tbOffset.Left);

                Control paramsCard = tbBase.Parent;
                bool hasHint = false;
                foreach (Control c in paramsCard.Controls)
                {
                    Label l = c as Label;
                    if (l != null && (l.Text.IndexOf("Σ长度") >= 0 ||
                                      l.Text.IndexOf("整段结束时回归") >= 0)) hasHint = true;
                }
                Check("params: two hint lines removed", !hasHint, null);

                ToolTip tip = (ToolTip)typeof(MainForm).GetField("_tip", priv5).GetValue(mf5);
                List<string> texts = new List<string>();
                int marks = 0;
                HelpMark markBase = null, markKeep = null;
                foreach (Control c in paramsCard.Controls)
                {
                    HelpMark h = c as HelpMark;
                    if (h == null) continue;
                    marks++;
                    string t = tip.GetToolTip(h);
                    texts.Add(t);
                    if (t.StartsWith("整段结束时")) markBase = h;
                    if (t.StartsWith("总长度")) markKeep = h;
                }
                Check("params: two help marks", marks == 2, "marks=" + marks);
                Check("params: help text 1",
                      texts.Contains("整段结束时回归的速度，同时也是自动生成sv值时的目标平均速度，通常为1"),
                      string.Join(" | ", texts.ToArray()));
                Check("params: help text 2",
                      texts.Contains("总长度<1时自动补齐所缺时段，若勾选此选项，则在该时段自动求出SV值，使区间平均速度=基准速度"),
                      string.Join(" | ", texts.ToArray()));
                Check("params: tooltip delay = 500ms", tip.InitialDelay == 500, "" + tip.InitialDelay);

                Label labBase = null;
                foreach (Control c in paramsCard.Controls)
                {
                    Label l = c as Label;
                    if (l != null && l.Text == "基准速度") labBase = l;
                }
                Check("params: ? sits between 基准速度 and its box",
                      markBase != null && labBase != null &&
                      markBase.Left >= labBase.Right && markBase.Right <= tbBase.Left,
                      "lab=" + (labBase == null ? -1 : labBase.Right) +
                      " mark=" + (markBase == null ? -1 : markBase.Left) +
                      " box=" + tbBase.Left);
                Check("params: ? follows 维持平均速度",
                      markKeep != null && markKeep.Left >= cbKeep.Right &&
                      markKeep.Right <= paramsCard.ClientSize.Width,
                      "keep=" + cbKeep.Right + " mark=" + (markKeep == null ? -1 : markKeep.Left));

                Check("params: data boxes share one width",
                      tbBase.Width == tbMeter.Width && tbMeter.Width == tbOffset.Width &&
                      tbOffset.Width == tbHide.Width,
                      tbBase.Width + " / " + tbMeter.Width + " / " + tbOffset.Width + " / " + tbHide.Width);
                Check("params: data text is left aligned",
                      tbBase.TextAlign == HorizontalAlignment.Left &&
                      tbMeter.TextAlign == HorizontalAlignment.Left &&
                      tbOffset.TextAlign == HorizontalAlignment.Left &&
                      tbHide.TextAlign == HorizontalAlignment.Left,
                      tbBase.TextAlign + " / " + tbMeter.TextAlign);

                Label labKiai = null;
                foreach (Control c in paramsCard.Controls)
                {
                    Label l = c as Label;
                    if (l != null && l.Text == "kiai") labKiai = l;
                }
                Check("params: kiai box before its label",
                      labKiai != null && cbKiai.Left < labKiai.Left && cbKiai.Right <= labKiai.Left,
                      "box=" + cbKiai.Left + ".." + cbKiai.Right +
                      " label=" + (labKiai == null ? -1 : labKiai.Left));
                Check("params: kiai text hugs the box",
                      labKiai != null && labKiai.Left - cbKiai.Right <= Ui.S(2),
                      "gap=" + (labKiai == null ? -1 : labKiai.Left - cbKiai.Right));

                // 第一行抬到标题那一行
                Check("params: first row on the title line",
                      tbBase.Top <= Ui.S(10) && tbBase.Top == cbKeep.Top,
                      "top=" + tbBase.Top);

                // meter / 删除尾段SV段数 只收数字（连粘贴进来的符号也要清掉）
                tbMeter.Text = "1a2";
                Check("params: meter strips non-digits", tbMeter.Text == "12", tbMeter.Text);
                tbHide.Text = "-3";
                Check("params: hide strips the minus sign", tbHide.Text == "3", tbHide.Text);
                tbBase.Text = "=1+2";
                Check("params: base still accepts formulas", tbBase.Text == "=1+2", tbBase.Text);
                tbMeter.Text = "4";
                tbHide.Text = "0";

                // ---- 收起 / 展开 ----------------------------------------
                Label btnCol = (Label)typeof(MainForm).GetField("_collapseBtn", priv5).GetValue(mf5);
                RowStyle prs = (RowStyle)typeof(MainForm).GetField("_paramsRowStyle", priv5).GetValue(mf5);
                TableLayoutPanel leftPanel = (TableLayoutPanel)typeof(MainForm)
                    .GetField("_leftPanel", priv5).GetValue(mf5);
                List<Control> extra = (List<Control>)typeof(MainForm)
                    .GetField("_paramExtra", priv5).GetValue(mf5);
                MethodInfo mCollapse = typeof(MainForm).GetMethod("SetParamsCollapsed", priv5);

                // 默认收起：只剩标题行 + 基准速度 + 维持平均速度
                int collapsedH = (int)prs.Height;
                Check("params: collapsed by default",
                      btnCol.Text == "展开" && collapsedH == Ui.S(42) && !tbMeter.Visible,
                      btnCol.Text + " h=" + collapsedH);

                mCollapse.Invoke(mf5, new object[] { false });   // 展开后再做位置检查
                Check("params: collapse button sits in the left rail",
                      btnCol != null && btnCol.Text == "收起" && btnCol.Right <= labBase.Left,
                      btnCol == null ? "null"
                      : ("btn=" + btnCol.Left + ".." + btnCol.Right + " label=" + labBase.Left));
                Check("params: left column moved 3 chars right",
                      labBase != null && labBase.Left >= btnCol.Right + Ui.S(30),
                      "label=" + (labBase == null ? -1 : labBase.Left) +
                      " btnRight=" + btnCol.Right);
                Check("params: row2/3 controls tracked",
                      extra.Count == 8 && extra.Contains(tbMeter) && extra.Contains(tbHide),
                      "n=" + extra.Count);

                int expandedH = (int)prs.Height;
                mCollapse.Invoke(mf5, new object[] { true });
                Check("params: collapsed -> 展开 + shorter card",
                      btnCol.Text == "展开" && prs.Height == Ui.S(42) && prs.Height < expandedH,
                      btnCol.Text + " h=" + prs.Height + " was=" + expandedH);
                Check("params: table row takes the freed space",
                      leftPanel.RowStyles[1].SizeType == SizeType.Percent,
                      "" + leftPanel.RowStyles[1].SizeType);
                mCollapse.Invoke(mf5, new object[] { false });
                Check("params: expand restores the card",
                      btnCol.Text == "收起" && prs.Height == expandedH,
                      btnCol.Text + " h=" + prs.Height + " want=" + expandedH);
            }
            catch (Exception ex)
            {
                Check("params: 3x2 layout + help marks", false, ex.GetType().Name + ": " + ex.Message);
            }

            // ---- 布局：两列 + 上下可拖分隔条 + 图案级布局状态 ----------------
            try
            {
                BindingFlags nl = BindingFlags.NonPublic | BindingFlags.Instance;
                MainForm ml = new MainForm();
                TableLayoutPanel content = (TableLayoutPanel)typeof(MainForm).GetField("_charts", nl).GetValue(ml);
                ChartSplitter sp = (ChartSplitter)typeof(MainForm).GetField("_chartSplit", nl).GetValue(ml);
                PreviewCanvas cyc = (PreviewCanvas)typeof(MainForm).GetField("_cycle", nl).GetValue(ml);
                PreviewCanvas can = (PreviewCanvas)typeof(MainForm).GetField("_canvas", nl).GetValue(ml);
                TableLayoutPanel leftTop = (TableLayoutPanel)typeof(MainForm).GetField("_leftPanel", nl).GetValue(ml);
                System.Collections.IList docsL = (System.Collections.IList)typeof(MainForm).GetField("_docs", nl).GetValue(ml);
                Doc dd = (Doc)docsL[0];
                Sheet shl = dd.Current;

                Check("layout: two editing columns with an adjustable divider and three rows",
                      content.ColumnCount == 3 && content.GetControlFromPosition(1,0) is WorkspaceGrip && content.RowCount == 3,
                      content.ColumnCount + "x" + content.RowCount);
                Check("layout: splitter spans both columns",
                      sp.Parent == content && content.GetColumnSpan(sp) == 3 && content.GetRow(sp) == 1,
                      "span=" + content.GetColumnSpan(sp) + " row=" + content.GetRow(sp));
                Check("layout: data table left, cycle chart bottom-left",
                      leftTop.Parent == content && content.GetColumn(leftTop) == 0 && content.GetRow(leftTop) == 0 &&
                      cyc.Parent == content && content.GetColumn(cyc) == 0 && content.GetRow(cyc) == 2,
                      null);
                Check("layout: output chart bottom-right",
                      can.Parent == content && content.GetColumn(can) == 2 && content.GetRow(can) == 2, null);

                // note 区固定 150，输出绿线在它下面
                TextBox notesBox = (TextBox)typeof(MainForm).GetField("_notes", nl).GetValue(ml);
                TableLayoutPanel rightTop = (TableLayoutPanel)notesBox.Parent.Parent.Parent;
                Check("layout: note area keeps its fixed height",
                      rightTop.RowStyles[0].SizeType == SizeType.Absolute &&
                      rightTop.RowStyles[0].Height == Ui.S(150) &&
                      rightTop.GetRow(notesBox.Parent.Parent) == 0,
                      rightTop.RowStyles[0].SizeType + "/" + rightTop.RowStyles[0].Height);

                Check("layout: default split is 50/50 and params collapsed",
                      Math.Abs(shl.SplitRatio - 0.5f) < 1e-3 && shl.ParamsCollapsed,
                      shl.SplitRatio + "/" + shl.ParamsCollapsed);

                // 改过之后写进当前图案
                typeof(MainForm).GetMethod("ApplyChartSplit", nl).Invoke(ml, new object[] { 0.3f });
                typeof(MainForm).GetMethod("SetParamsCollapsed", nl).Invoke(ml, new object[] { false });
                typeof(MainForm).GetMethod("CaptureUi", nl).Invoke(ml, null);
                Check("layout: layout is stored on the sheet",
                      Math.Abs(shl.SplitRatio - 0.3f) < 1e-3 && !shl.ParamsCollapsed,
                      shl.SplitRatio + "/" + shl.ParamsCollapsed);

                // 存档往返
                string ldir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_layout_test");
                System.IO.Directory.CreateDirectory(ldir);
                string lfile = System.IO.Path.Combine(ldir, "layout.svproj");
                Doc one = new Doc();
                one.Sheets.Add(shl.Clone("图案"));
                one.Active = 0;
                ProjectFile.Save(one, lfile);
                Doc backL = ProjectFile.Load(lfile);
                Check("layout: split/collapsed survive save/load",
                      backL.Sheets.Count == 1 &&
                      Math.Abs(backL.Sheets[0].SplitRatio - 0.3f) < 1e-3 &&
                      !backL.Sheets[0].ParamsCollapsed,
                      backL.Sheets.Count > 0 ? (backL.Sheets[0].SplitRatio + "/" + backL.Sheets[0].ParamsCollapsed) : "0");

                // 切到别的图案时按它自己的布局恢复
                Sheet other = new Sheet("图案 2");
                other.SplitRatio = 0.7f;
                other.ParamsCollapsed = true;
                typeof(MainForm).GetMethod("ApplySheet", nl).Invoke(ml, new object[] { other });
                float appliedRatio = (float)typeof(MainForm).GetField("_chartRatio", nl).GetValue(ml);
                bool appliedCollapsed = (bool)typeof(MainForm).GetField("_paramsCollapsed", nl).GetValue(ml);
                Check("layout: switching sheets restores each layout",
                      Math.Abs(appliedRatio - 0.7f) < 1e-3 && appliedCollapsed,
                      appliedRatio + "/" + appliedCollapsed);

                ml.Dispose();
            }
            catch (Exception ex)
            {
                Check("layout: two columns", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_18()
        {
            // ---- 20. note 卡顶部按钮 / 输出卡「全选复制」 ---------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_note_test"));
                MainForm mf6 = new MainForm();
                BindingFlags priv6 = BindingFlags.NonPublic | BindingFlags.Instance;

                TextBox notesBox = (TextBox)typeof(MainForm).GetField("_notes", priv6).GetValue(mf6);
                Control notesWrap = notesBox.Parent;
                Control notesCard = notesWrap.Parent;
                List<Button> nb = Buttons(notesCard);
                Button bPaste = null, bClear = null;
                foreach (Button b in nb)
                {
                    if (b.Text == "粘贴") bPaste = b;
                    if (b.Text == "清空") bClear = b;
                }
                Check("notes: 粘贴/清空 exist", bPaste != null && bClear != null,
                      "count=" + nb.Count);
                Check("notes: old bottom buttons removed",
                      !nb.Exists(delegate (Button b) { return b.Text.StartsWith("从 .osu"); }) &&
                      !nb.Exists(delegate (Button b) { return b.Text == "载入示例"; }),
                      "count=" + nb.Count);
                Check("notes: buttons share the title row, right aligned",
                      bPaste != null && bClear != null &&
                      bPaste.Top <= Ui.S(8) && bPaste.Bottom <= notesWrap.Top &&
                      bClear.Left > bPaste.Left &&
                      bClear.Right >= bClear.Parent.ClientSize.Width - Ui.S(16),
                      bPaste == null ? "null"
                      : ("top=" + bPaste.Top + " bottom=" + bPaste.Bottom +
                         " boxTop=" + notesWrap.Top + " clearRight=" + bClear.Right +
                         " card=" + bClear.Parent.ClientSize.Width));
                bool hasCountLabel = false;
                foreach (Control c in notesCard.Controls)
                {
                    Label l = c as Label;
                    if (l != null && l.Text.StartsWith("note ")) hasCountLabel = true;
                }
                Check("notes: stats line removed", !hasCountLabel, null);

                notesBox.Text = "1|2";
                typeof(MainForm).GetMethod("ClearNotes", priv6).Invoke(mf6, null);
                Check("notes: clear empties the box", notesBox.Text == "", notesBox.Text);

                bool clipOk = true;
                try { Clipboard.SetText("11|0,12|1"); }
                catch { clipOk = false; }
                if (clipOk)
                {
                    typeof(MainForm).GetMethod("PasteNotes", priv6).Invoke(mf6, null);
                    Check("notes: paste replaces the content", notesBox.Text == "11|0,12|1", notesBox.Text);
                }

                Button bCopy = (Button)typeof(MainForm).GetField("_copy", priv6).GetValue(mf6);
                TextBox outBox = (TextBox)typeof(MainForm).GetField("_output", priv6).GetValue(mf6);
                Check("output: button says 全选复制", bCopy.Text == "全选复制", bCopy.Text);
                if (clipOk && outBox.Text.Length > 0)
                {
                    typeof(MainForm).GetMethod("CopyOutput", priv6).Invoke(mf6, null);
                    string clipOut = Clipboard.GetText();
                    Check("output: copies the whole box",
                          clipOut == outBox.Text,
                          "clip=" + clipOut.Length + " box=" + outBox.Text.Length);
                }
            }
            catch (Exception ex)
            {
                Check("notes/output: top-right buttons", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_19()
        {
            // ---- 21. 高 DPI：Ui.Apply 之后手工布局要重算，按钮不能被挤出容器 ----
            try
            {
                float oldScale = Ui.Scale;
                Ui.Scale = 1.5f;
                try
                {
                    Environment.SetEnvironmentVariable("SP_DATA",
                        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_dpi_test"));
                    MainForm mf7 = new MainForm();
                    BindingFlags priv7 = BindingFlags.NonPublic | BindingFlags.Instance;

                    TextBox notesBox7 = (TextBox)typeof(MainForm).GetField("_notes", priv7).GetValue(mf7);
                    List<Button> nb = Buttons(notesBox7.Parent.Parent);
                    Button bPaste = null, bClear = null;
                    foreach (Button b in nb)
                    {
                        if (b.Text == "粘贴") bPaste = b;
                        if (b.Text == "清空") bClear = b;
                    }
                    Check("dpi: 粘贴 stays inside its row",
                          bPaste != null && bPaste.Right <= bPaste.Parent.ClientSize.Width,
                          bPaste == null ? "null"
                          : (bPaste.Right + " > row " + bPaste.Parent.ClientSize.Width));
                    Check("dpi: 清空 stays inside its row",
                          bClear != null && bClear.Right <= bClear.Parent.ClientSize.Width,
                          bClear == null ? "null"
                          : (bClear.Right + " > row " + bClear.Parent.ClientSize.Width));

                    Button bCopy7 = (Button)typeof(MainForm).GetField("_copy", priv7).GetValue(mf7);
                    Check("dpi: 全选复制 stays inside the card",
                          bCopy7.Right <= bCopy7.Parent.ClientSize.Width,
                          bCopy7.Right + " > card " + bCopy7.Parent.ClientSize.Width);
                }
                finally { Ui.Scale = oldScale; }
            }
            catch (Exception ex)
            {
                Check("dpi: post-apply layout", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_20()
        {
            // ---- 22. 数据表：多选 / 复制粘贴 / 溢出标红 ----------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_grid_test"));
                MainForm mg = new MainForm();
                LoadPatternSample(mg);
                BindingFlags pv = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid g = (PatternGrid)typeof(MainForm).GetField("_grid", pv).GetValue(mg);
                MethodInfo mSel = typeof(PatternGrid).GetMethod("SelectRowForClick", pv);
                MethodInfo mCopy = typeof(MainForm).GetMethod("CopyRows", pv);
                MethodInfo mPaste = typeof(MainForm).GetMethod("PasteRows", pv);
                MethodInfo mRe = typeof(MainForm).GetMethod("Recompute", pv);
                Label stLen = (Label)typeof(MainForm).GetField("_statsLenPrefix", pv).GetValue(mg);
                Label stUsed = (Label)typeof(MainForm).GetField("_statsLenUsed", pv).GetValue(mg);
                Label stRest = (Label)typeof(MainForm).GetField("_statsLenRest", pv).GetValue(mg);
                Label stSv = (Label)typeof(MainForm).GetField("_statsSv", pv).GetValue(mg);
                Label stAvg = (Label)typeof(MainForm).GetField("_statsAvg", pv).GetValue(mg);

                // 样例：0=自动行，1..3=手动 0.2/0.3、0.2/0.9、0.4/1.5
                Check("grid: sample has 4 rows incl. auto", g.Rows.Count == 4 && g.AutoIndex() == 0,
                      g.Rows.Count + " auto=" + g.AutoIndex());

                g.CurrentCell = g.Rows[1].Cells[2];
                mSel.Invoke(g, new object[] { 3, false });     // Ctrl+点第 3 行
                List<int> ids = g.SelectedRowIndices();
                Check("grid: ctrl+click selects whole rows",
                      ids.Count == 2 && ids.Contains(1) && ids.Contains(3),
                      string.Join(",", ids.ConvertAll(q => q.ToString()).ToArray()));
                Check("grid: multi-row mode turns on", g.MultiRowSelected, null);
                Check("grid: whole rows selected (all cells)",
                      g.Rows[1].Cells[4].Selected && g.Rows[3].Cells[0].Selected, null);

                g.CurrentCell = g.Rows[1].Cells[2];
                mSel.Invoke(g, new object[] { 3, true });      // Shift+点第 3 行
                ids = g.SelectedRowIndices();
                Check("grid: shift extends to a row range",
                      ids.Count == 3 && ids.Contains(1) && ids.Contains(2) && ids.Contains(3),
                      string.Join(",", ids.ConvertAll(q => q.ToString()).ToArray()));

                // 单格：范围条模式
                g.CurrentCell = g.Rows[2].Cells[1];
                Check("grid: single cell turns multi-row off", !g.MultiRowSelected, null);

                bool clipOk = true;
                try { Clipboard.Clear(); } catch { clipOk = false; }
                if (clipOk) clipOk = SetClip("__clip_probe__") && ReadClip() == "__clip_probe__";

                if (clipOk)
                {
                    // 复制两行（含自动行）：自动行拷贝的是当前显示出来的数值
                    g.Rows.Clear();
                    g.Rows.Add("", "0.2", "0.3");
                    g.Rows.Add("", "0.4", "0.7");
                    g.Rows[1].Tag = PatternGrid.AutoTag;
                    g.CurrentCell = g.Rows[0].Cells[2];
                    mSel.Invoke(g, new object[] { 1, false });
                    string copied = "";
                    for (int i = 0; i < 3 && copied.Length == 0; i++)   // 剪贴板偶发被占用，重试
                    {
                        mCopy.Invoke(mg, null);
                        copied = Clipboard.GetText();
                        if (copied.Length == 0) System.Threading.Thread.Sleep(50);
                    }
                    Check("grid: copy uses the shown values (auto row included)",
                          copied == "0.2|0.3\r\n0.4|0.7",
                          copied.Replace("\r\n", "<CRLF>"));
                    Check("clip: data rows are marked on the clipboard",
                          Clipboard.ContainsData(ClipFormats.DataRow), null);

                    // 单行粘贴：插在当前行下面
                    g.Rows.Clear();
                    g.Rows.Add("", "0.2", "3");
                    g.Rows.Add("", "0.2", "4");
                    g.CurrentCell = g.Rows[0].Cells[1];
                    if (SetClip("0.29|2.5"))
                    {
                        mPaste.Invoke(mg, null);
                        string dump1 = DumpRows(g);
                        Check("grid: paste inserts below the current row",
                              dump1.IndexOf("0.2|3;0.29|2.5") >= 0, dump1);
                    }
                    else Console.WriteLine("SKIP  grid: paste inserts below the current row (clipboard busy)");
                    string dump = DumpRows(g);

                    // 多行粘贴：按复制的顺序依次插入
                    g.Rows.Clear();
                    g.Rows.Add("", "0.2", "3");
                    g.Rows.Add("", "0.2", "4");
                    g.CurrentCell = g.Rows[0].Cells[1];
                    if (SetClip("0.1|1.1\r\n0.15|0.5"))
                    {
                        mPaste.Invoke(mg, null);
                        dump = DumpRows(g);
                        Check("grid: multi-row paste keeps the order",
                              dump.IndexOf("0.2|3;0.1|1.1;0.15|0.5") >= 0, dump);
                    }
                    else Console.WriteLine("SKIP  grid: multi-row paste keeps the order (clipboard busy)");

                    // 键盘路径：Ctrl+C 复制、Ctrl+V 粘贴（ProcessCmdKey）
                    g.Rows.Clear();
                    g.Rows.Add("", "0.5", "1");
                    g.CurrentCell = g.Rows[0].Cells[1];
                    MethodInfo mKey = typeof(PatternGrid).GetMethod("ProcessCmdKey", pv);
                    mKey.Invoke(g, new object[] { new Message(), Keys.Control | Keys.C });
                    string kbd = ReadClip();
                    if (kbd.Length == 0)          // 剪贴板偶尔被别的程序占用，再试一次
                    {
                        mKey.Invoke(g, new object[] { new Message(), Keys.Control | Keys.C });
                        kbd = ReadClip();
                    }
                    if (kbd.Length > 0)
                        Check("grid: Ctrl+C copies the current row", kbd == "0.5|1", kbd);
                    else Console.WriteLine("SKIP  grid: Ctrl+C copies the current row (clipboard busy)");
                    bool handled = false;
                    for (int i = 0; i < 3; i++)      // 剪贴板偶尔被别的程序占用：重来一遍
                    {
                        handled = (bool)mKey.Invoke(g, new object[] { new Message(), Keys.Control | Keys.V });
                        if (DumpRows(g).IndexOf("0.5|1;0.5|1") >= 0) break;
                        mKey.Invoke(g, new object[] { new Message(), Keys.Control | Keys.C });
                    }
                    if (ReadClip().Length > 0)
                        Check("grid: Ctrl+V pastes below the row",
                              handled && DumpRows(g).IndexOf("0.5|1;0.5|1") >= 0, DumpRows(g));
                    else Console.WriteLine("SKIP  grid: Ctrl+V pastes below the row (clipboard busy)");
                }

                // 溢出：两行 0.7 加起来 > 1，最后一行被丢弃并标红，Σ长度(手动) 标红
                g.Rows.Clear();
                g.Rows.Add("", "0.7", "0.2");
                g.Rows.Add("", "0.2", "0.2");
                g.Rows.Add("", "0.7", "0.2");
                g.CurrentCell = g.Rows[2].Cells[1];
                mRe.Invoke(mg, null);
                Result rr = (Result)typeof(MainForm).GetField("_result", pv).GetValue(mg);
                Check("overflow: dropped row reported",
                      rr.DroppedOrders.Count == 1 && Math.Abs(rr.SumLength - 0.9) < 1e-9,
                      rr.DroppedOrders.Count + " sum=" + rr.SumLength);
                int redRow = -1;
                for (int i = 0; i < g.Rows.Count; i++)
                    if (g.Rows[i].Cells[1].Style.BackColor == Ui.ErrorRowBg) { redRow = i; break; }
                Check("overflow: the dropped (last manual) row is red",
                      redRow == g.Rows.Count - 1 &&
                      Convert.ToString(g.Rows[redRow].Cells[1].Value) == "0.7" &&
                      g.Rows[redRow].Cells[0].Style.BackColor == Ui.ErrorRowBg,
                      "redRow=" + redRow + " rows=" + g.Rows.Count);
                Check("overflow: Σ长度 shows used + overflow = total",
                      stUsed.Text == "0.9" && stRest.Text == "+ 0.7 = 1.6",
                      stUsed.Text + " | " + stRest.Text);
                Check("overflow: only the used part stays black",
                      stLen.ForeColor == Ui.Warn && stUsed.ForeColor == Ui.Subtle &&
                      stRest.ForeColor == Ui.Warn,
                      stLen.ForeColor + " / " + stUsed.ForeColor + " / " + stRest.ForeColor);
                Check("overflow: Σ(长度×SV) not red for length overflow",
                      stSv.ForeColor == Ui.Subtle && stAvg.ForeColor == Ui.Subtle, null);

                // 自动 SV 出界：0.9@10 会让自动段解出 -80 → 用基准速度代替，SV 列标红
                g.Rows.Clear();
                g.Rows.Add("", "0.9", "10");
                g.CurrentCell = g.Rows[0].Cells[1];
                mRe.Invoke(mg, null);
                Result rc = (Result)typeof(MainForm).GetField("_result", pv).GetValue(mg);
                int autoRow = g.AutoIndex();
                Check("clamp: auto sv = base speed",
                      rc.AutoSvClamped && Math.Abs(rc.AutoSv - 1) < 1e-9, "" + rc.AutoSv);
                Check("clamp: SV column turns red",
                      autoRow >= 0 && g.Rows[autoRow].Cells[2].Style.BackColor == Ui.ErrorCellBg &&
                      g.Rows[0].Cells[2].Style.BackColor == Ui.ErrorCellBg,
                      autoRow < 0 ? "no auto" : ("" + g.Rows[autoRow].Cells[2].Style.BackColor));
                Check("clamp: Σ(长度×SV) and 平均 turn red",
                      stSv.ForeColor == Ui.Warn && stAvg.ForeColor == Ui.Warn &&
                      stLen.ForeColor == Ui.Subtle && stRest.Text.Length == 0,
                      stSv.ForeColor + " / " + stAvg.ForeColor + " / rest=" + stRest.Text);

                // 没有有效 note 时：自动补齐行照常出现，单周期折线图照常画
                g.Rows.Clear();
                g.Rows.Add("", "0.3", "2");
                TextBox noNotes = (TextBox)typeof(MainForm).GetField("_notes", pv).GetValue(mg);
                noNotes.Text = "";
                mRe.Invoke(mg, null);
                Result rn = (Result)typeof(MainForm).GetField("_result", pv).GetValue(mg);
                Check("no notes: auto row appears in the table",
                      g.AutoIndex() >= 0 && rn.HasAuto, "auto=" + g.AutoIndex());
                Check("no notes: rows ready for the cycle chart",
                      rn.Rows.Count == 2 && rn.Points.Count == 0,
                      "rows=" + rn.Rows.Count + " pts=" + rn.Points.Count);
                PreviewCanvas cyc = (PreviewCanvas)typeof(MainForm).GetField("_cycle", pv).GetValue(mg);
                int painted = 0;
                using (Bitmap bmp = new Bitmap(cyc.Width, cyc.Height))
                {
                    cyc.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                    painted = CountColor(bmp, Color.FromArgb(88, 166, 255), 24);
                }
                Check("no notes: cycle chart still draws the pattern", painted > 20, "blue=" + painted);
            }
            catch (Exception ex)
            {
                Check("grid: multi-select / copy / paste / overflow", false,
                      ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_21()
        {
            // ---- 23. 一个图案多个数据表 --------------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_tables_test"));
                MainForm mt2 = new MainForm();
                LoadPatternSample(mt2);
                BindingFlags pv2 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid g2 = (PatternGrid)typeof(MainForm).GetField("_grid", pv2).GetValue(mt2);
                SheetTabs tabs = (SheetTabs)typeof(MainForm).GetField("_tableTabs", pv2).GetValue(mt2);
                MethodInfo mNew = typeof(MainForm).GetMethod("NewTable", pv2);
                MethodInfo mSwitch = typeof(MainForm).GetMethod("SwitchTable", pv2);
                MethodInfo mDup = typeof(MainForm).GetMethod("DuplicateTable", pv2);
                MethodInfo mDel = typeof(MainForm).GetMethod("DeleteTable", pv2);
                MethodInfo mRe = typeof(MainForm).GetMethod("Recompute", pv2);
                TextBox out2 = (TextBox)typeof(MainForm).GetField("_output", pv2).GetValue(mt2);

                g2.Rows.Clear();
                g2.Rows.Add("", "0.3", "2");
                g2.Rows.Add("", "0.15", "0.6");
                mRe.Invoke(mt2, null);

                Check("tables: one table by default", tabs.Names.Count == 1, "" + tabs.Names.Count + " " + tabs.Names[0]);
                Check("tables: main tag is the trapezoid label",
                      tabs.ShowMainTag && tabs.MainTagText == "主数据表", tabs.MainTagText);
                Check("tables: tag font is underlined and ~15% bigger",
                      Ui.MarkFontBig.Underline && Ui.MarkFontBig.Size > Ui.SmallFont.Size,
                      Ui.MarkFontBig.Size + " vs " + Ui.SmallFont.Size);

                mNew.Invoke(mt2, null);
                Check("tables: add creates a tab and selects it",
                      tabs.Names.Count == 2 && tabs.Active == 1, tabs.Names.Count + " active=" + tabs.Active);
                Check("tables: new table starts empty", g2.Rows.Count == 0, "" + g2.Rows.Count);

                g2.Rows.Add("", "0.1", "0.5");
                g2.Rows.Add("", "0.2", "4");
                mRe.Invoke(mt2, null);

                Result mainR = (Result)typeof(MainForm).GetField("_result", pv2).GetValue(mt2);
                Result cycleR = (Result)typeof(MainForm).GetField("_cycleRes", pv2).GetValue(mt2);
                Check("tables: output result stays on the main table",
                      mainR != null && mainR.Rows.Exists(q => q.Kind == RowKind.Manual && Math.Abs(q.Sv - 2) < 1e-9),
                      mainR == null ? "null" : DumpRowsOf(mainR));
                Check("tables: cycle result follows the selected table",
                      cycleR != null && cycleR.Rows.Exists(q => q.Kind == RowKind.Manual && Math.Abs(q.Sv - 0.5) < 1e-9),
                      cycleR == null ? "null" : DumpRowsOf(cycleR));
                Check("tables: 输出绿线 is generated from the main table",
                      out2.Text.IndexOf(",-50,") >= 0,
                      out2.Text.Length > 40 ? out2.Text.Substring(0, 40) : out2.Text);

                // 切回主表：行还在
                mSwitch.Invoke(mt2, new object[] { 0 });
                Check("tables: switching back restores the rows",
                      g2.Rows.Count == 3 && HasCell(g2, 1, "0.3") && HasCell(g2, 2, "2"),
                      g2.Rows.Count + " rows");

                // 创建副本
                mDup.Invoke(mt2, new object[] { 0 });
                Check("tables: duplicate inserts after the source",
                      tabs.Names.Count == 3 && tabs.Active == 1, tabs.Names.Count + " active=" + tabs.Active);
                Check("tables: duplicate copies the rows",
                      g2.Rows.Count == 3 && HasCell(g2, 1, "0.3") && HasCell(g2, 2, "0.6"),
                      g2.Rows.Count + " rows");
                Check("tables: duplicate gets its own name",
                      tabs.Names[1].EndsWith("副本"), tabs.Names[1]);

                // 删除
                mDel.Invoke(mt2, new object[] { 1 });
                Check("tables: delete removes the tab", tabs.Names.Count == 2, "" + tabs.Names.Count);
                Check("tables: deleting the active tab selects its neighbour",
                      tabs.Active == 1 && HasCell(g2, 2, "0.5"), "active=" + tabs.Active);

                // 上限 5
                for (int i = 0; i < 6; i++) mNew.Invoke(mt2, null);
                Check("tables: at most 5", tabs.Names.Count == 5, "" + tabs.Names.Count);
                while (tabs.Names.Count > 1) mDel.Invoke(mt2, new object[] { tabs.Names.Count - 1 });
                mDel.Invoke(mt2, new object[] { 0 });
                Check("tables: keeps at least one", tabs.Names.Count == 1, "" + tabs.Names.Count);

                // 拖动排序：拖到最左槽位 = 成为主数据表；把主表拖走 = 下一张顺延
                PropertyInfo propCur = typeof(MainForm).GetProperty("Current", pv2);
                MethodInfo mReorder = typeof(MainForm).GetMethod("ReorderTable", pv2);
                Doc dcur = (Doc)propCur.GetValue(mt2, null);

                g2.Rows.Clear();
                g2.Rows.Add("", "0.2", "1");          // 表 A
                mNew.Invoke(mt2, null);
                g2.Rows.Clear();
                g2.Rows.Add("", "0.3", "2");          // 表 B
                mNew.Invoke(mt2, null);
                g2.Rows.Clear();
                g2.Rows.Add("", "0.4", "3");          // 表 C
                mRe.Invoke(mt2, null);
                Check("tables: three tables ready", dcur.Current.Tables.Count == 3,
                      "" + dcur.Current.Tables.Count);

                mReorder.Invoke(mt2, new object[] { 2, 0 });                    // C → 最左槽位
                Check("tables: dropping into slot 0 makes it main",
                      ((NormalRow)dcur.Current.Tables[0].Rows[0]).Sv == "3" &&
                      Convert.ToString(g2.Rows[0].Cells[2].Value) == "3",
                      ((NormalRow)dcur.Current.Tables[0].Rows[0]).Sv);
                Result rr3 = (Result)typeof(MainForm).GetField("_result", pv2).GetValue(mt2);
                Check("tables: output follows the new main table",
                      rr3.Rows.Exists(q => q.Kind == RowKind.Manual && Math.Abs(q.Sv - 3) < 1e-9),
                      DumpRowsOf(rr3));

                mReorder.Invoke(mt2, new object[] { 0, 2 });                    // 主表 C → 最后
                Check("tables: dragging the main away promotes the next one",
                      ((NormalRow)dcur.Current.Tables[0].Rows[0]).Sv == "1" &&
                      ((NormalRow)dcur.Current.Tables[2].Rows[0]).Sv == "3",
                      ((NormalRow)dcur.Current.Tables[0].Rows[0]).Sv + " / " + ((NormalRow)dcur.Current.Tables[2].Rows[0]).Sv);
                Result rr4 = (Result)typeof(MainForm).GetField("_result", pv2).GetValue(mt2);
                Check("tables: output recomputed for the promoted main",
                      rr4.Rows.Exists(q => q.Kind == RowKind.Manual && Math.Abs(q.Sv - 1) < 1e-9),
                      DumpRowsOf(rr4));

                // 拖动的动画状态：SheetTabs 允许拖、且会画跟手幽灵
                Check("tables: tabs allow dragging", tabs.AllowDrag, null);

                // 梯形标签：淡黄填充、右边 45°、文字距左边 6px、悬停 0.5s 说明
                Timer markTimer = (Timer)typeof(SheetTabs).GetField("_markTimer", pv2).GetValue(tabs);
                Check("tables: main mark tooltip delay is 500ms",
                      markTimer != null && markTimer.Interval == 500,
                      markTimer == null ? "null" : "" + markTimer.Interval);

                using (Bitmap tb = new Bitmap(tabs.Width, tabs.Height))
                {
                    tabs.DrawToBitmap(tb, new Rectangle(0, 0, tb.Width, tb.Height));
                    Rectangle markRect = (Rectangle)typeof(SheetTabs).GetField("_mainMarkRect", pv2).GetValue(tabs);
                    Check("tables: main tag text sits 4px from the left edge",
                          markRect.Width > 0 && Math.Abs(markRect.X - Ui.S(4)) <= 2,
                          "x=" + markRect.X + " expected=" + Ui.S(4));
                    Rectangle firstTab = (Rectangle)typeof(SheetTabs).GetMethod("TabRect",
                        BindingFlags.NonPublic | BindingFlags.Instance).Invoke(tabs, new object[] { 0 });
                    Check("tables: tabs start 4px right of the tag text",
                          markRect.Width > 0 && Math.Abs(firstTab.X - (markRect.Right + Ui.S(4))) <= 2,
                          "tabX=" + firstTab.X + " textRight=" + markRect.Right);

                    // 45° 角：只把标签画到一张空图上量（页签和 + 按钮会盖住斜角）
                    SheetTabs tagOnly = new SheetTabs();
                    tagOnly.ShowMainTag = true;
                    tagOnly.MainTagText = "主数据表";
                    tagOnly.Size = new Size(Ui.S(240), Ui.S(26));
                    using (Bitmap t2b = new Bitmap(tagOnly.Width, tagOnly.Height))
                    using (Graphics gg = Graphics.FromImage(t2b))
                    {
                        gg.Clear(Color.White);
                        typeof(SheetTabs).GetMethod("DrawMainTag", BindingFlags.NonPublic | BindingFlags.Instance)
                            .Invoke(tagOnly, new object[] { gg });
                        int topRight = -1, botRight = -1;
                        for (int x = 0; x < t2b.Width; x++)
                        {
                            Color ct = t2b.GetPixel(x, 1);
                            Color cb = t2b.GetPixel(x, t2b.Height - 3);
                            if (ct.ToArgb() == Ui.WarningCellBg.ToArgb()) topRight = x;
                            if (cb.ToArgb() == Ui.WarningCellBg.ToArgb()) botRight = x;
                        }
                        Check("tables: tag has a 45-degree right corner",
                              botRight > topRight && Math.Abs((botRight - topRight) - t2b.Height) <= Ui.S(6),
                              "top=" + topRight + " bottom=" + botRight + " h=" + t2b.Height);
                    }

                    // 淡黄填充（左边贴边处一定在标签里）
                    Color tagPixel = tb.GetPixel(Ui.S(2), tb.Height / 2);
                    Check("tables: main tag uses the amber role",
                          tagPixel.ToArgb() == Ui.WarningCellBg.ToArgb(),
                          tagPixel.ToString());
                }
            }
            catch (Exception ex)
            {
                Check("tables: multiple data tables", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_22()
        {
            TestPatternTableUi();
            // ---- 24. 多数据表的存档往返 --------------------------------------
            try
            {
                Doc d2 = new Doc();
                Sheet s2 = new Sheet("图案 1");
                PatternTable t1 = s2.Current;
                t1.Rows.Add(new NormalRow("0.2", "1.5"));
                t1.AutoPos = 0;
                PatternTable tt2 = new PatternTable("第二个");
                tt2.Rows.Add(new NormalRow("0.4", "0.75"));
                tt2.AutoPos = 1;
                s2.Tables.Add(tt2);
                s2.ActiveTable = 1;
                s2.Notes = "abc";
                d2.Sheets.Add(s2);

                string tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_tables_roundtrip.svproj");
                ProjectFile.Save(d2, tmp);
                Doc back = ProjectFile.Load(tmp);
                Sheet bs = back.Sheets[0];
                Check("tables: save keeps every table", bs.Tables.Count == 2, "" + bs.Tables.Count);
                Check("tables: save keeps table names", bs.Tables[1].Name == "第二个", bs.Tables[1].Name);
                Check("tables: save keeps rows + autopos",
                      bs.Tables[0].Rows.Count == 1 && bs.Tables[0].AutoPos == 0 &&
                      ((NormalRow)bs.Tables[1].Rows[0]).Sv == "0.75" && bs.Tables[1].AutoPos == 1, null);
                Check("tables: save keeps the active table", bs.ActiveTable == 1, "" + bs.ActiveTable);
                Check("tables: clone copies all tables",
                      bs.Clone("x").Tables.Count == 2, "" + bs.Clone("x").Tables.Count);
                System.IO.File.Delete(tmp);
            }
            catch (Exception ex)
            {
                Check("tables: project round-trip", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_23()
        {
            // ---- 25. 右键“将该行设为自动补齐行” ------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_setauto_test"));
                MainForm ma = new MainForm();
                LoadPatternSample(ma);
                BindingFlags pv3 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid ga = (PatternGrid)typeof(MainForm).GetField("_grid", pv3).GetValue(ma);
                MethodInfo mCan = typeof(MainForm).GetMethod("CanSetAutoRow", pv3);
                MethodInfo mSet = typeof(MainForm).GetMethod("SetAutoRowTo", pv3);
                MethodInfo mRe3 = typeof(MainForm).GetMethod("Recompute", pv3);
                MethodInfo mSel3 = typeof(PatternGrid).GetMethod("SelectRowForClick", pv3);

                ga.CurrentCell = ga.Rows[0].Cells[1];

                ContextMenuStrip cm = ga.ContextMenuStrip;
                bool hasItem = false;
                foreach (ToolStripItem it in cm.Items)
                    if (it.Text == "将该行设为自动补齐行") hasItem = true;
                Check("auto row: context menu has the command", hasItem, null);

                Check("auto row: auto row lands at the top", ga.AutoIndex() == 0, "" + ga.AutoIndex());
                Check("auto row: a normal row is eligible",
                      (bool)mCan.Invoke(ma, new object[] { 1 }), null);
                Check("auto row: the auto row itself is not eligible",
                      !(bool)mCan.Invoke(ma, new object[] { ga.AutoIndex() }), null);

                mSet.Invoke(ma, new object[] { 2 });      // 点第 2 行（0.2|0.9）
                Check("auto row: the clicked row becomes the auto row",
                      ga.Rows.Count == 4 && ga.AutoIndex() == 2 &&
                      Convert.ToString(ga.Rows[2].Tag) == PatternGrid.AutoTag,
                      "rows=" + ga.Rows.Count + " auto=" + ga.AutoIndex());
                Check("auto row: the old auto row becomes a normal row with its numbers",
                      ga.Rows[0].Tag == null &&
                      Convert.ToString(ga.Rows[0].Cells[1].Value) == "0.2" &&
                      Convert.ToString(ga.Rows[0].Cells[2].Value) == "0.8",
                      "tag=" + ga.Rows[0].Tag + " " + ga.Rows[0].Cells[1].Value + "|" + ga.Rows[0].Cells[2].Value);

                Result rAuto = (Result)typeof(MainForm).GetField("_cycleRes", pv3).GetValue(ma);
                Check("auto row: engine recomputes the new auto segment",
                      rAuto.HasAuto && rAuto.AutoSlot == 3 &&
                      Math.Abs(rAuto.AutoLength - 0.2) < 1e-9 && Math.Abs(rAuto.AutoSv - 0.9) < 1e-9,
                      "slot=" + rAuto.AutoSlot + " len=" + rAuto.AutoLength + " sv=" + rAuto.AutoSv);

                // 新自动行必须是橙色底（不能残留普通行的白底单元格样式）
                Color autoBack = Ui.AutoRowBg;
                Check("auto row: new auto row inherits the orange background",
                      ga.Rows[2].Cells[1].Style.BackColor == Color.Empty &&
                      ga.Rows[2].Cells[1].InheritedStyle.BackColor == autoBack,
                      "cell=" + ga.Rows[2].Cells[1].Style.BackColor +
                      " inher=" + ga.Rows[2].Cells[1].InheritedStyle.BackColor);

                // 选到别的格子以后，自动行那格的底色/选中色仍然按自动行来
                ga.CurrentCell = ga.Rows[0].Cells[1];
                Check("auto row: still orange after selecting another cell",
                      ga.Rows[2].Cells[1].InheritedStyle.BackColor == autoBack &&
                      ga.Rows[2].Cells[1].InheritedStyle.SelectionBackColor == Ui.AutoRowSelectedBg,
                      ga.Rows[2].Cells[1].InheritedStyle.BackColor + " / " +
                      ga.Rows[2].Cells[1].InheritedStyle.SelectionBackColor);

                // 多选时不允许
                ga.CurrentCell = ga.Rows[0].Cells[1];
                mSel3.Invoke(ga, new object[] { 2, false });
                Check("auto row: hidden in multi-select mode",
                      !(bool)mCan.Invoke(ma, new object[] { 1 }), null);
                ga.ClearSelection();
                ga.CurrentCell = ga.Rows[0].Cells[1];
                Check("auto row: eligible again after collapsing the selection",
                      !ga.MultiRowSelected && (bool)mCan.Invoke(ma, new object[] { 1 }),
                      "multi=" + ga.MultiRowSelected + " auto=" + ga.AutoIndex());

                // 溢出（标红）的行不允许，未溢出的行可以
                ga.Rows.Clear();
                ga.Rows.Add("", "0.7", "0.2");
                ga.Rows.Add("", "0.2", "0.2");
                ga.Rows.Add("", "0.7", "0.2");
                ga.CurrentCell = ga.Rows[0].Cells[1];
                mRe3.Invoke(ma, null);
                Check("auto row: overflow row is not eligible",
                      !(bool)mCan.Invoke(ma, new object[] { ga.Rows.Count - 1 }), "rows=" + ga.Rows.Count);
                Check("auto row: non-overflow row is still eligible",
                      (bool)mCan.Invoke(ma, new object[] { 0 }), null);

                // 自动 SV 解出界时不允许
                ga.Rows.Clear();
                ga.Rows.Add("", "0.9", "10");
                ga.CurrentCell = ga.Rows[0].Cells[1];
                mRe3.Invoke(ma, null);
                Check("auto row: hidden when the auto SV was clamped",
                      !(bool)mCan.Invoke(ma, new object[] { 0 }), null);

                // 自动段长度为 0（Σ=1）时仍然允许——否则就没法把别的行设成自动行
                ga.Rows.Clear();
                ga.Rows.Add("", "0.5", "1");
                ga.Rows.Add("", "0.5", "1");
                ga.CurrentCell = ga.Rows[0].Cells[1];
                mRe3.Invoke(ma, null);
                Check("auto row: still available when the auto segment has zero length",
                      (bool)mCan.Invoke(ma, new object[] { 0 }), null);
            }
            catch (Exception ex)
            {
                Check("auto row: context menu command", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_24()
        {
            // ---- 26. 第二补齐格（两段长度都求解）-----------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_second_test"));
                MainForm mb = new MainForm();
                BindingFlags pv4 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gb = (PatternGrid)typeof(MainForm).GetField("_grid", pv4).GetValue(mb);
                MethodInfo mCan2 = typeof(MainForm).GetMethod("CanSetSecondAuto", pv4);
                MethodInfo mSet2 = typeof(MainForm).GetMethod("SetSecondAuto", pv4);
                MethodInfo mCancel2 = typeof(MainForm).GetMethod("CancelSecondAuto", pv4);
                MethodInfo mRe4 = typeof(MainForm).GetMethod("Recompute", pv4);
                MethodInfo mCap = typeof(MainForm).GetMethod("CaptureUi", pv4);
                MethodInfo mApply = typeof(MainForm).GetMethod("ApplySheet", pv4);
                FieldInfo fCycle = typeof(MainForm).GetField("_cycleRes", pv4);
                Label stUsed2 = (Label)typeof(MainForm).GetField("_statsLenUsed", pv4).GetValue(mb);

                gb.Rows.Clear();
                gb.Rows.Add("", "0.4", "0.5");
                gb.Rows.Add("", "0.2", "0.9");
                gb.CurrentCell = gb.Rows[0].Cells[1];
                mRe4.Invoke(mb, null);

                // 自动行可能被插在任意位置：按内容找行，别写死行号
                int rowSec = -1;
                for (int i = 0; i < gb.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gb.Rows[i]) && !PatternGrid.IsSecond(gb.Rows[i]) &&
                        Convert.ToString(gb.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture) == "0.9")
                        rowSec = i;
                int rowKnown = -1;
                for (int i = 0; i < gb.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gb.Rows[i]) && i != rowSec) rowKnown = i;

                Check("second: only the length column offers the command",
                      !(bool)mCan2.Invoke(mb, new object[] { rowKnown, 2 }) &&
                      (bool)mCan2.Invoke(mb, new object[] { rowKnown, 1 }),
                      "rows=" + gb.Rows.Count + " known=" + rowKnown + " sec=" + rowSec);

                mSet2.Invoke(mb, new object[] { rowSec });
                Check("second: row is marked and its length is read-only",
                      PatternGrid.IsSecond(gb.Rows[rowSec]) && gb.Rows[rowSec].Cells[1].ReadOnly, null);
                Check("second: auto row's SV becomes a normal editable cell",
                      !gb.Rows[gb.AutoIndex()].Cells[2].ReadOnly &&
                      gb.Rows[gb.AutoIndex()].Cells[2].Style.BackColor == Ui.FieldBg,
                      "ro=" + gb.Rows[gb.AutoIndex()].Cells[2].ReadOnly);

                Result rSec = (Result)fCycle.GetValue(mb);
                Check("second: solved from the current auto SV",
                      rSec.HasSecond && Math.Abs(rSec.AutoLength - 0.4) < 1e-6 &&
                      Math.Abs(rSec.SecondLength - 0.2) < 1e-6,
                      "A=" + rSec.AutoLength + " B=" + rSec.SecondLength);

                // 改“给定的自动 SV” → 重新解
                gb.Rows[gb.AutoIndex()].Cells[2].Value = "2";
                mRe4.Invoke(mb, null);
                rSec = (Result)fCycle.GetValue(mb);
                Check("second: changing the given SV re-solves both lengths",
                      Math.Abs(rSec.AutoLength - 0.236363636) < 1e-6 &&
                      Math.Abs(rSec.SecondLength - 0.363636364) < 1e-6,
                      "A=" + rSec.AutoLength + " B=" + rSec.SecondLength);
                Check("second: solved length is written back into the cell",
                      Convert.ToString(gb.Rows[rowSec].Cells[1].Value, CultureInfo.InvariantCulture) ==
                      SvEngine.Num(rSec.SecondLength),
                      "" + gb.Rows[rowSec].Cells[1].Value);
                // 折线图：第二补齐段用异色（橙），竖线统一蓝色
                PreviewCanvas cyc2 = (PreviewCanvas)typeof(MainForm).GetField("_cycle", pv4).GetValue(mb);
                using (Bitmap cb = new Bitmap(cyc2.Width, cyc2.Height))
                {
                    cyc2.DrawToBitmap(cb, new Rectangle(0, 0, cb.Width, cb.Height));
                    Color orange = Color.FromArgb(240, 136, 62);
                    int rightOrange = RightmostColor(cb, orange, 24);
                    Rectangle plotArea = (Rectangle)typeof(PreviewCanvas).GetField("_plot", pv4).GetValue(cyc2);
                    int maxOrangeCol = MaxColumnCount(cb, plotArea, orange, 24);
                    Check("second: cycle chart draws the second fill in the auto colour",
                          rightOrange >= cb.Width * 0.8, "right=" + rightOrange + " w=" + cb.Width);
                    Check("second: cycle chart verticals are all blue",
                          maxOrangeCol <= Ui.S(6), "maxOrangeCol=" + maxOrangeCol);
                }

                Check("second: lengths display 6 decimals",
                      Convert.ToString(gb.Rows[gb.AutoIndex()].Cells[1].Value, CultureInfo.InvariantCulture) == "0.236364" &&
                      Convert.ToString(gb.Rows[rowSec].Cells[1].Value, CultureInfo.InvariantCulture) == "0.363636" &&
                      Convert.ToString(gb.Rows[rowKnown].Cells[1].Value, CultureInfo.InvariantCulture) == "0.4",
                      gb.Rows[gb.AutoIndex()].Cells[1].Value + " / " + gb.Rows[rowSec].Cells[1].Value +
                      " / " + gb.Rows[rowKnown].Cells[1].Value);
                Check("second: Σ长度(手动) shows only the manual rows",
                      stUsed2.Text == "0.4", stUsed2.Text);
                Check("second: three lengths add up to 1",
                      Math.Abs(rSec.SumLength + rSec.SecondLength + rSec.AutoLength - 1) < 1e-9,
                      rSec.SumLength + " + " + rSec.SecondLength + " + " + rSec.AutoLength);

                // 存档：行里带上标记
                mCap.Invoke(mb, null);
                Doc db = (Doc)typeof(MainForm).GetProperty("Current", pv4).GetValue(mb, null);
                PatternTable tb = db.Current.Tables[0];
                int flagged = 0;
                for (int i = 0; i < tb.Rows.Count; i++)
                {
                    NormalRow r0 = tb.Rows[i] as NormalRow;
                    if (r0 != null && r0.Second) flagged++;
                }
                Check("second: saved row carries the flag", tb.Rows.Count == 2 && flagged == 1,
                      tb.Rows.Count + " rows, flagged=" + flagged);

                // 从存档恢复
                foreach (DataGridViewRow r0 in gb.Rows) r0.Tag = null;
                mApply.Invoke(mb, new object[] { db.Current });
                Check("second: restored from saved rows", gb.SecondIndex() >= 0, null);

                // 项目文件往返
                string tmp2 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_second.svproj");
                mCap.Invoke(mb, null);
                ProjectFile.Save(db, tmp2);
                Doc back2 = ProjectFile.Load(tmp2);
                int flagged2 = 0;
                foreach (TableRow tr in back2.Sheets[0].Tables[0].Rows)
                {
                    NormalRow r0 = tr as NormalRow;
                    if (r0 != null && r0.Second) flagged2++;
                }
                Check("second: project file keeps the flag", flagged2 == 1, "" + flagged2);
                System.IO.File.Delete(tmp2);

                // 取消
                // 取消勾选“维持平均速度”：第二补齐格变普通可编辑白格，只剩自动段长度要解
                CheckBox keepBox = (CheckBox)typeof(MainForm).GetField("_keepAvg", pv4).GetValue(mb);
                keepBox.Checked = false;
                mRe4.Invoke(mb, null);
                Check("second: disabling averaging restores the ordinary editable cell style",
                      !gb.Rows[rowSec].Cells[1].ReadOnly &&
                      gb.Rows[rowSec].Cells[1].Style.BackColor == Ui.FieldBg,
                      "ro=" + gb.Rows[rowSec].Cells[1].ReadOnly +
                      " back=" + gb.Rows[rowSec].Cells[1].Style.BackColor);
                Result rNo = (Result)fCycle.GetValue(mb);
                double minManualLength, maxManualLength;
                gb.CellRange(rowSec, 1, out minManualLength, out maxManualLength);
                Check("second: inactive marker follows manual length limits and permits splitting",
                      minManualLength == 0 && Math.Abs(maxManualLength - 0.6) < 1e-8 &&
                      (bool)OaCall(mb, "CanSplitRow", rowSec), maxManualLength.ToString());
                Check("second: inactive marker maps the ordinary chart segment to its editable grid row",
                      rNo.Rows.FindAll(r => r.Kind == RowKind.Second).Count == 0 &&
                      ((List<int>)Field(mb, "_chartRows", pv4))[rNo.Rows.FindIndex(r => r.Sv == 0.9)] == rowSec, "");
                double shownSum;
                bool parsed = double.TryParse(stUsed2.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out shownSum);
                Check("second: Σ长度(手动) includes the second fill without the average",
                      parsed && Math.Abs(shownSum - (0.4 + 0.363636)) < 1e-4,
                      stUsed2.Text + " expected≈" + (0.4 + 0.363636));
                Check("second: only the auto length is solved without the average",
                      !rNo.HasSecond && Math.Abs(rNo.AutoLength - (1 - 0.4 - 0.363636)) < 1e-6 &&
                      Convert.ToString(gb.Rows[rowSec].Cells[1].Value, CultureInfo.InvariantCulture) == "0.363636",
                      "has=" + rNo.HasSecond + " A=" + rNo.AutoLength +
                      " B=" + gb.Rows[rowSec].Cells[1].Value);

                gb.Rows[rowSec].Cells[1].Value = "0";
                mRe4.Invoke(mb, null);
                Check("second: manual zero length is allowed while averaging is off",
                      !((Result)fCycle.GetValue(mb)).HasSecond && !gb.Rows[rowSec].Cells[1].ReadOnly, "");
                keepBox.Checked = true;
                mRe4.Invoke(mb, null);
                Check("second: solved again after re-checking 维持平均速度",
                      gb.Rows[rowSec].Cells[1].ReadOnly && ((Result)fCycle.GetValue(mb)).HasSecond &&
                      Math.Abs(((Result)fCycle.GetValue(mb)).SecondLength - 0.363636) < 1e-8, null);

                int secNow = gb.SecondIndex();
                mCancel2.Invoke(mb, new object[] { secNow });
                Check("second: cancel restores a normal row",
                      gb.SecondIndex() < 0 && !gb.Rows[secNow].Cells[1].ReadOnly, null);
                int autoNow = gb.AutoIndex();
                Check("second: cancel returns the auto SV to the auto style",
                      autoNow >= 0 && gb.Rows[autoNow].Cells[2].Style.BackColor == Color.Empty,
                      autoNow < 0 ? "missing auto row" : "" + gb.Rows[autoNow].Cells[2].Style.BackColor);
            }
            catch (Exception ex)
            {
                Check("second fill: two unknowns", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_25()
        {
            // ---- 27. 铺满时保留 0 长度自动行（界面）--------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_full_test"));
                MainForm mc = new MainForm();
                BindingFlags pv5 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gc = (PatternGrid)typeof(MainForm).GetField("_grid", pv5).GetValue(mc);
                MethodInfo mRe5 = typeof(MainForm).GetMethod("Recompute", pv5);
                FieldInfo fCycle5 = typeof(MainForm).GetField("_cycleRes", pv5);

                gc.Rows.Clear();
                gc.Rows.Add("", "0.6", "2");
                gc.Rows.Add("", "0.4", "2");
                gc.CurrentCell = gc.Rows[0].Cells[1];
                mRe5.Invoke(mc, null);

                Result rFull = (Result)fCycle5.GetValue(mc);
                Check("full: auto row kept with zero length",
                      rFull.HasAuto && rFull.ZeroFill && Math.Abs(rFull.AutoLength) < 1e-9,
                      "auto=" + rFull.AutoLength + " zero=" + rFull.ZeroFill);

                int ai = gc.AutoIndex();
                Check("full: zero-length auto row shows 0 and is red",
                      ai >= 0 && Convert.ToString(gc.Rows[ai].Cells[1].Value, CultureInfo.InvariantCulture) == "0" &&
                      gc.Rows[ai].Cells[1].Style.BackColor == Ui.ErrorRowBg,
                      ai < 0 ? "no auto" : ("" + gc.Rows[ai].Cells[1].Value));
                Check("full: auto SV falls back to the base speed",
                      Math.Abs(rFull.AutoSv - 1) < 1e-9, "" + rFull.AutoSv);
                Check("full: no duplicate-time warning from the zero-length row",
                      !rFull.Warnings.Exists(q => q.Contains("重合")), null);

                // 缩短一行后恢复正常（红底要清掉）
                int row06 = -1;
                for (int i = 0; i < gc.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gc.Rows[i]) &&
                        Convert.ToString(gc.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture) == "0.6") row06 = i;
                gc.Rows[row06].Cells[1].Value = "0.5";
                mRe5.Invoke(mc, null);
                Result rBack = (Result)fCycle5.GetValue(mc);
                int ai2 = gc.AutoIndex();
                Check("full: back to normal after shrinking a row",
                      !rBack.ZeroFill && Math.Abs(rBack.AutoLength - 0.1) < 1e-9 &&
                      gc.Rows[ai2].Cells[1].Style.BackColor != Ui.ErrorRowBg,
                      "auto=" + rBack.AutoLength);
            }
            catch (Exception ex)
            {
                Check("full: zero-length auto row", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_26()
        {
            // ---- 28. 拆分一行 -------------------------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_split_test"));
                MainForm ms = new MainForm();
                BindingFlags pv6 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gs = (PatternGrid)typeof(MainForm).GetField("_grid", pv6).GetValue(ms);
                MethodInfo mCanS = typeof(MainForm).GetMethod("CanSplitRow", pv6);
                MethodInfo mSplit = typeof(MainForm).GetMethod("SplitRow", pv6);
                MethodInfo mRe6 = typeof(MainForm).GetMethod("Recompute", pv6);
                FieldInfo fCycle6 = typeof(MainForm).GetField("_cycleRes", pv6);

                gs.Rows.Clear();
                gs.Rows.Add("", "0.4", "0.5");
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);

                bool hasSplit = false;
                foreach (ToolStripItem it in gs.ContextMenuStrip.Items)
                    if (it.Text == "拆分") hasSplit = true;
                Check("split: context menu has the command", hasSplit, null);
                Check("split: auto row is not splittable",
                      !(bool)mCanS.Invoke(ms, new object[] { gs.AutoIndex() }), null);

                int rowNormal = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i])) { rowNormal = i; break; }
                Check("split: normal row is splittable",
                      (bool)mCanS.Invoke(ms, new object[] { rowNormal }), null);

                int beforeCount = gs.Rows.Count;
                Result before = (Result)fCycle6.GetValue(ms);
                mSplit.Invoke(ms, new object[] { rowNormal });
                Result after = (Result)fCycle6.GetValue(ms);

                Check("split: one row becomes two",
                      gs.Rows.Count == beforeCount + 1, beforeCount + " -> " + gs.Rows.Count);
                Check("split: halves are equal and keep the SV",
                      Convert.ToString(gs.Rows[rowNormal].Cells[1].Value, CultureInfo.InvariantCulture) == "0.2" &&
                      Convert.ToString(gs.Rows[rowNormal + 1].Cells[1].Value, CultureInfo.InvariantCulture) == "0.2" &&
                      Convert.ToString(gs.Rows[rowNormal + 1].Cells[2].Value, CultureInfo.InvariantCulture) == "0.5",
                      gs.Rows[rowNormal].Cells[1].Value + " / " + gs.Rows[rowNormal + 1].Cells[1].Value);
                Check("split: total manual length unchanged",
                      Math.Abs(after.SumLength - before.SumLength) < 1e-9,
                      before.SumLength + " -> " + after.SumLength);

                // 奇数长度：余数给第二行，两行之和严格等于原值
                gs.Rows.Clear();
                gs.Rows.Add("", "0.333333", "1.5");
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);
                int rn = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i])) { rn = i; break; }
                mSplit.Invoke(ms, new object[] { rn });
                Check("split: odd length keeps the exact sum",
                      Convert.ToString(gs.Rows[rn].Cells[1].Value, CultureInfo.InvariantCulture) == "0.166667" &&
                      Convert.ToString(gs.Rows[rn + 1].Cells[1].Value, CultureInfo.InvariantCulture) == "0.166666",
                      gs.Rows[rn].Cells[1].Value + " + " + gs.Rows[rn + 1].Cells[1].Value);

                // 第二补齐行不能拆
                gs.Rows.Clear();
                gs.Rows.Add("", "0.4", "0.5");
                gs.Rows.Add("", "0.2", "0.9");
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);
                int rsec = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i]) &&
                        Convert.ToString(gs.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture) == "0.9") rsec = i;
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[rsec].Cells[1];
                typeof(MainForm).GetMethod("SetSecondAuto", pv6).Invoke(ms, new object[] { rsec });
                Check("split: second fill row is set for the test", gs.SecondIndex() >= 0, "sec=" + gs.SecondIndex());                Check("split: second fill row is not splittable",
                      gs.SecondIndex() >= 0 &&
                      !(bool)mCanS.Invoke(ms, new object[] { gs.SecondIndex() }),
                      "sec=" + gs.SecondIndex());                // 多选拆分：两条普通行一起拆
                MethodInfo mSelRow = typeof(PatternGrid).GetMethod("SelectRowForClick", BindingFlags.NonPublic | BindingFlags.Instance);
                MethodInfo mRowsToSplit = typeof(MainForm).GetMethod("RowsToSplit", pv6);
                MethodInfo mCanRows = typeof(MainForm).GetMethod("CanSplitRows", pv6);
                MethodInfo mSplitSel = typeof(MainForm).GetMethod("SplitSelectedRows", pv6);

                gs.Rows.Clear();
                gs.Rows.Add("", "0.4", "0.5");
                gs.Rows.Add("", "0.2", "0.9");
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);
                int rA = -1, rB = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i])) { if (rA < 0) rA = i; else rB = i; }
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[rA].Cells[1];
                gs.Rows[rA].Cells[1].Selected = true;      // 代码里设 CurrentCell 不会顺带选中，这里手动选
                mSelRow.Invoke(gs, new object[] { rB, false });
                Check("split: multi-selected normal rows are splittable",
                      gs.MultiRowSelected &&
                      (bool)mCanRows.Invoke(ms, new object[] { mRowsToSplit.Invoke(ms, null) }),
                      "multi=" + gs.MultiRowSelected);

                int cntBefore = gs.Rows.Count;
                mSplitSel.Invoke(ms, new object[] { 2 });
                Check("split: every selected row is split",
                      gs.Rows.Count == cntBefore + 2, cntBefore + " -> " + gs.Rows.Count);
                int half04 = 0, half02 = 0;
                for (int i = 0; i < gs.Rows.Count; i++)
                {
                    if (PatternGrid.IsAuto(gs.Rows[i])) continue;
                    string v = Convert.ToString(gs.Rows[i].Cells[1].Value, CultureInfo.InvariantCulture);
                    if (v == "0.2") half04++;
                    if (v == "0.1") half02++;
                }
                Check("split: halves are correct", half04 == 2 && half02 == 2, half04 + " / " + half02);

                // 多选里含自动行 → 不允许
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[gs.AutoIndex()].Cells[1];
                gs.Rows[gs.AutoIndex()].Cells[1].Selected = true;
                int someNormal = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i])) { someNormal = i; break; }
                mSelRow.Invoke(gs, new object[] { someNormal, false });
                Check("split: selection containing the auto row is rejected",
                      !(bool)mCanRows.Invoke(ms, new object[] { mRowsToSplit.Invoke(ms, null) }), null);

                // 多选里含第二补齐行 → 不允许
                gs.Rows.Clear();
                gs.Rows.Add("", "0.4", "0.5");
                gs.Rows.Add("", "0.2", "0.9");
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);
                int rsec2 = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i]) &&
                        Convert.ToString(gs.Rows[i].Cells[2].Value, CultureInfo.InvariantCulture) == "0.9") rsec2 = i;
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[rsec2].Cells[1];
                typeof(MainForm).GetMethod("SetSecondAuto", pv6).Invoke(ms, new object[] { rsec2 });
                int normal2 = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i]) && !PatternGrid.IsSecond(gs.Rows[i])) { normal2 = i; break; }
                gs.ClearSelection();
                gs.CurrentCell = gs.Rows[rsec2].Cells[1];
                gs.Rows[rsec2].Cells[1].Selected = true;
                mSelRow.Invoke(gs, new object[] { normal2, false });
                Check("split: selection containing the second fill row is rejected",
                      gs.SecondIndex() >= 0 && gs.MultiRowSelected &&
                      !(bool)mCanRows.Invoke(ms, new object[] { mRowsToSplit.Invoke(ms, null) }),
                      "sec=" + gs.SecondIndex() + " multi=" + gs.MultiRowSelected);
                // T115：InputStyle 统一 Ui.UiFont（9pt）；侧栏变体仍 Ui.UiFont/Ui.S(22)
                Check("ui: InputStyle.BoxFont is the single Ui.UiFont entry (T115)",
                      ReferenceEquals(InputStyle.BoxFont, Ui.UiFont) &&
                      ReferenceEquals(InputStyle.SidebarFont, Ui.UiFont) &&
                      InputStyle.SidebarHeight == Ui.S(22) &&
                      InputStyle.BoxHeight >= 14,
                      "boxFontRef=" + ReferenceEquals(InputStyle.BoxFont, Ui.UiFont) +
                      " sidebarFontRef=" + ReferenceEquals(InputStyle.SidebarFont, Ui.UiFont) +
                      " h=" + InputStyle.BoxHeight);
                using (TextBox stdBox = new TextBox())
                {
                    InputStyle.Apply(stdBox);
                    Check("ui: InputStyle.Apply sets UiFont/BoxHeight/FixedSingle/no-autosize (T115/T121)",
                          ReferenceEquals(stdBox.Font, Ui.UiFont) &&
                          stdBox.Height == InputStyle.BoxHeight &&
                          !stdBox.AutoSize && stdBox.BorderStyle == BorderStyle.FixedSingle &&
                          stdBox.Font.Height == Ui.UiFont.Height,
                          "fontRef=" + ReferenceEquals(stdBox.Font, Ui.UiFont) +
                          " font=" + stdBox.Font.Size + " h=" + stdBox.Height +
                          "/" + InputStyle.BoxHeight + " auto=" + stdBox.AutoSize +
                          " border=" + stdBox.BorderStyle);
                }
                // T121：迁移表单的输入框统一入口/尺寸/边框（PromptForm / OsuImportForm / DropFrameForm）
                BindingFlags pvd121 = BindingFlags.NonPublic | BindingFlags.Instance;
                using (PromptForm pf = new PromptForm("标题", "名称：", "abc"))
                {
                    TextBox t = (TextBox)typeof(PromptForm).GetField("_text", pvd121).GetValue(pf);
                    Check("ui: PromptForm input uses InputStyle standard (T121)",
                          t != null && ReferenceEquals(t.Font, Ui.UiFont) && !t.AutoSize &&
                          t.BorderStyle == BorderStyle.FixedSingle &&
                          Math.Abs(t.Height - InputStyle.BoxHeight) <= 2,
                          t == null ? "no box" : ("h=" + t.Height + "/" + InputStyle.BoxHeight +
                          " auto=" + t.AutoSize + " border=" + t.BorderStyle +
                          " fontRef=" + ReferenceEquals(t.Font, Ui.UiFont)));
                }
                using (OsuImportForm oif = new OsuImportForm(null))
                {
                    TextBox path = (TextBox)typeof(OsuImportForm).GetField("_path", pvd121).GetValue(oif);
                    TextBox from = (TextBox)typeof(OsuImportForm).GetField("_from", pvd121).GetValue(oif);
                    TextBox to = (TextBox)typeof(OsuImportForm).GetField("_to", pvd121).GetValue(oif);
                    bool ok = path != null && from != null && to != null;
                    foreach (TextBox b in new TextBox[] { path, from, to })
                    {
                        if (b == null) { ok = false; continue; }
                        ok = ok && ReferenceEquals(b.Font, Ui.UiFont) && !b.AutoSize &&
                             b.BorderStyle == BorderStyle.FixedSingle &&
                             Math.Abs(b.Height - InputStyle.BoxHeight) <= 2;
                    }
                    Check("ui: OsuImportForm path/from/to inputs use InputStyle standard (T121)",
                          ok, "path=" + (path == null ? "null" : path.Height + "/" + path.AutoSize + "/" + path.BorderStyle) +
                          " from=" + (from == null ? "null" : from.Height + "/" + from.AutoSize + "/" + from.BorderStyle) +
                          " to=" + (to == null ? "null" : to.Height + "/" + to.AutoSize + "/" + to.BorderStyle));
                }
                using (DropFrameForm dff = new DropFrameForm(new System.Collections.Generic.List<double[]>(), ""))
                {
                    bool ok = true;
                    string detail = "";
                    foreach (string fn in new string[] { "_hiBox", "_loBox", "_lenBox", "_svBox" })
                    {
                        TextBox b = (TextBox)typeof(DropFrameForm).GetField(fn, pvd121).GetValue(dff);
                        if (b == null) { ok = false; detail += fn + "=null;"; continue; }
                        bool good = ReferenceEquals(b.Font, Ui.UiFont) && !b.AutoSize &&
                                    b.BorderStyle == BorderStyle.FixedSingle &&
                                    Math.Abs(b.Height - InputStyle.BoxHeight) <= 2 &&
                                    b.Height <= InputStyle.BoxHeight + 2;   // 不得二次缩放（66px 坏态）
                        ok = ok && good;
                        detail += fn + "=" + b.Height + "/" + b.AutoSize + "/" + b.BorderStyle + ";";
                    }
                    Check("ui: DropFrameForm inputs are styled after Ui.Apply (no double scaling) (T121)",
                          ok, detail);
                }

                using (TextBox sidebarBox = new TextBox())
                {
                    InputStyle.ApplySidebar(sidebarBox, Ui.S(22));
                    Check("ui: InputStyle.ApplySidebar uses Ui.UiFont and Ui.S(22) height",
                          !sidebarBox.AutoSize && sidebarBox.BorderStyle == BorderStyle.FixedSingle &&
                          sidebarBox.Font.Name == Ui.UiFont.Name &&
                          sidebarBox.Font.Size == Ui.UiFont.Size &&
                          sidebarBox.Height == Ui.S(22) &&
                          Math.Abs(Ui.UiFont.Height - TextRenderer.MeasureText("0", Ui.UiFont).Height) <= 4,
                          "auto=" + sidebarBox.AutoSize + " border=" + sidebarBox.BorderStyle +
                          " font=" + sidebarBox.Font.Size + " h=" + sidebarBox.Height);
                }

                // 多级拆分：弹窗校验 + 平均拆分
                using (SplitCountForm dlg = new SplitCountForm())
                {
                    BindingFlags pvd = BindingFlags.NonPublic | BindingFlags.Instance;
                    TextBox box = (TextBox)typeof(SplitCountForm).GetField("_box", pvd).GetValue(dlg);
                    Button okBtn = (Button)typeof(SplitCountForm).GetField("_ok", pvd).GetValue(dlg);

                    Check("split multi: input box uses the standard font and InputStyle box (T121)",
                          box.Font.Size == InputStyle.BoxFont.Size &&
                          ReferenceEquals(box.Font, Ui.UiFont) && !box.AutoSize &&
                          box.BorderStyle == BorderStyle.FixedSingle &&
                          Math.Abs(box.Height - InputStyle.BoxHeight) <= 2,
                          box.Font.Size + " vs " + InputStyle.BoxFont.Size +
                          " h=" + box.Height + "/" + InputStyle.BoxHeight +
                          " auto=" + box.AutoSize + " border=" + box.BorderStyle);
                    box.Text = "1";
                    Check("split multi: 1 is rejected", !okBtn.Enabled, null);
                    box.Text = "2";
                    Check("split multi: 2 is accepted", okBtn.Enabled && dlg.Count == 2, "" + dlg.Count);
                    box.Text = "64";
                    Check("split multi: 64 is accepted", okBtn.Enabled && dlg.Count == 64, "" + dlg.Count);
                    box.Text = "65";
                    Check("split multi: 65 is rejected", !okBtn.Enabled, null);
                    box.Text = "";
                    Check("split multi: empty is rejected", !okBtn.Enabled, null);
                    box.Text = "a1";
                    Check("split multi: non-digits are stripped", box.Text == "1" && !okBtn.Enabled, box.Text);
                }

                MethodInfo mSplitInto = typeof(MainForm).GetMethod("SplitRowInto", pv6);
                gs.Rows.Clear();
                gs.Rows.Add("", "0.4", "0.5");
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);
                int rParts4 = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i])) { rParts4 = i; break; }
                int cnt4 = gs.Rows.Count;
                mSplitInto.Invoke(ms, new object[] { rParts4, 4 });
                Check("split multi: four equal parts",
                      gs.Rows.Count == cnt4 + 3 &&
                      Convert.ToString(gs.Rows[rParts4].Cells[1].Value, CultureInfo.InvariantCulture) == "0.1" &&
                      Convert.ToString(gs.Rows[rParts4 + 1].Cells[1].Value, CultureInfo.InvariantCulture) == "0.1" &&
                      Convert.ToString(gs.Rows[rParts4 + 2].Cells[1].Value, CultureInfo.InvariantCulture) == "0.1" &&
                      Convert.ToString(gs.Rows[rParts4 + 3].Cells[1].Value, CultureInfo.InvariantCulture) == "0.1",
                      gs.Rows.Count + " rows");

                gs.Rows.Clear();
                gs.Rows.Add("", "0.1", "2");
                gs.CurrentCell = gs.Rows[0].Cells[1];
                mRe6.Invoke(ms, null);
                int rParts3 = -1;
                for (int i = 0; i < gs.Rows.Count; i++)
                    if (!PatternGrid.IsAuto(gs.Rows[i])) { rParts3 = i; break; }
                mSplitInto.Invoke(ms, new object[] { rParts3, 3 });
                Check("split multi: remainder goes to the last part",
                      Convert.ToString(gs.Rows[rParts3].Cells[1].Value, CultureInfo.InvariantCulture) == "0.033333" &&
                      Convert.ToString(gs.Rows[rParts3 + 1].Cells[1].Value, CultureInfo.InvariantCulture) == "0.033333" &&
                      Convert.ToString(gs.Rows[rParts3 + 2].Cells[1].Value, CultureInfo.InvariantCulture) == "0.033334",
                      gs.Rows[rParts3].Cells[1].Value + " / " + gs.Rows[rParts3 + 2].Cells[1].Value);

                Check("split: context menu has the multi-level command",
                      HasMenuItem(gs.ContextMenuStrip, "多级拆分"), null);

            }
            catch (Exception ex)
            {
                Check("split: row splitting", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

        static void RunSection_27()
        {
            // ---- 29. 按长度拆分 ---------------------------------------------
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA",
                    System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_bylen_test"));
                MainForm ml = new MainForm();
                BindingFlags pv7 = BindingFlags.NonPublic | BindingFlags.Instance;
                PatternGrid gl = (PatternGrid)typeof(MainForm).GetField("_grid", pv7).GetValue(ml);
                MethodInfo mRe7 = typeof(MainForm).GetMethod("Recompute", pv7);
                MethodInfo mByLen = typeof(MainForm).GetMethod("SplitRowsByLength", pv7);

                using (SplitLengthForm dlg = new SplitLengthForm(0.4))
                {
                    TextBox box = (TextBox)typeof(SplitLengthForm).GetField("_box", pv7).GetValue(dlg);
                    Button ok = (Button)typeof(SplitLengthForm).GetField("_ok", pv7).GetValue(dlg);

                    box.Text = "0.0009";
                    Check("split length: below 0.001 is rejected", !ok.Enabled, null);
                    box.Text = "0.001";
                    Check("split length: 0.001 is accepted", ok.Enabled, null);
                    box.Text = "0.4";
                    Check("split length: the original length is rejected", !ok.Enabled, null);
                    box.Text = "0.399999";
                    Check("split length: just below the original is accepted", ok.Enabled, null);

                    RadioButton first = (RadioButton)typeof(SplitLengthForm).GetField("_first", pv7).GetValue(dlg);
                    RadioButton keep = (RadioButton)typeof(SplitLengthForm).GetField("_keep", pv7).GetValue(dlg);
                    box.Text = "0.13";
                    first.Checked = true;
                    keep.Checked = true;
                    typeof(SplitLengthForm).GetMethod("Done", pv7).Invoke(dlg, null);
                    Check("split length: dialog returns the choices",
                          Math.Abs(dlg.Part - 0.13) < 1e-9 && dlg.RemainderFirst && dlg.MergeMode == 1,
                          dlg.Part + " / " + dlg.RemainderFirst + " / " + dlg.MergeMode);
                }

                // 余数更接近 0（0.01 < 0.065）→ 视余数时并入尾段
                gl.Rows.Clear();
                gl.Rows.Add("", "0.4", "2");
                gl.CurrentCell = gl.Rows[0].Cells[1];
                mRe7.Invoke(ml, null);
                int row0 = -1;
                for (int i = 0; i < gl.Rows.Count; i++) if (!PatternGrid.IsAuto(gl.Rows[i])) { row0 = i; break; }
                List<int> one = new List<int>();
                one.Add(row0);
                mByLen.Invoke(ml, new object[] { one, 0.13, false, 2 });
                Check("split length: small remainder merges into the tail",
                      ManualLens(gl) == "0.13,0.13,0.14", ManualLens(gl));

                // 并入 + 首段
                ResetOneRow(gl, mRe7, ml, "0.4", "2");
                row0 = FirstManual(gl);
                one = new List<int>();
                one.Add(row0);
                mByLen.Invoke(ml, new object[] { one, 0.13, true, 0 });
                Check("split length: merge into the first part",
                      ManualLens(gl) == "0.14,0.13,0.13", ManualLens(gl));

                // 不并入 + 尾段 → 余数单独一段
                ResetOneRow(gl, mRe7, ml, "0.4", "2");
                row0 = FirstManual(gl);
                one = new List<int>();
                one.Add(row0);
                mByLen.Invoke(ml, new object[] { one, 0.13, false, 1 });
                Check("split length: remainder becomes its own last segment",
                      ManualLens(gl) == "0.13,0.13,0.13,0.01", ManualLens(gl));

                // 余数更接近 part（0.1 > 0.075）→ 视余数时不并入
                ResetOneRow(gl, mRe7, ml, "0.4", "2");
                row0 = FirstManual(gl);
                one = new List<int>();
                one.Add(row0);
                mByLen.Invoke(ml, new object[] { one, 0.15, false, 2 });
                Check("split length: large remainder stays separate",
                      ManualLens(gl) == "0.15,0.15,0.1", ManualLens(gl));

                // 多选：两行分别按同一个 part 拆
                gl.Rows.Clear();
                gl.Rows.Add("", "0.4", "2");
                gl.Rows.Add("", "0.2", "1");
                gl.CurrentCell = gl.Rows[0].Cells[1];
                mRe7.Invoke(ml, null);
                List<int> two = new List<int>();
                for (int i = 0; i < gl.Rows.Count; i++) if (!PatternGrid.IsAuto(gl.Rows[i])) two.Add(i);
                mByLen.Invoke(ml, new object[] { two, 0.13, false, 2 });
                Check("split length: every selected row is split",
                      ManualLens(gl) == "0.13,0.13,0.14,0.13,0.07", ManualLens(gl));

                Check("split length: context menu has the command",
                      HasMenuItem(gl.ContextMenuStrip, "按长度拆分"), null);
            }
            catch (Exception ex)
            {
                Check("split length: split by part length", false, ex.GetType().Name + ": " + ex.Message);
            }
        }

    }
}
