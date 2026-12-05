using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // ==================================================================
        // 阶段 4 · T6：谱面视图集成（B 的 BeatmapPreview + 「打开谱面…」入口 + 状态栏）
        // ------------------------------------------------------------------
        // 和 T1 一样把主窗体挪到屏幕外 Show()：Visible 才能按真实值断言。
        // 样例谱面按“exe 在 dist 时”的约定找 `..\tests\sample_4k.osu`；找不到只打 SKIP。
        // ==================================================================
        static void RunSection_60()
        {
            MainForm mf = null;
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_beatmap_view_test");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                mf = new MainForm();
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);   // 屏幕外，测试不抢焦点
                mf.Show();
                Application.DoEvents();

                BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
                BindingFlags any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Instance;

                Panel beatHost = (Panel)Field(mf, "_beatmapHost", priv);
                Panel beatBody = (Panel)Field(mf, "_beatmapBody", priv);
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                SidebarHost sidebar = (SidebarHost)Field(mf, "_chartSidebar", priv);
                SidebarChild fileChild = (SidebarChild)Field(mf, "_fileOptionsChild", priv);
                Button noChartBtn = (Button)Field(mf, "_fileNoChartButton", priv);
                MethodInfo refreshFileOptions = typeof(MainForm).GetMethod("RefreshFileOptions", priv);
                Label status = (Label)Field(mf, "_status", priv);
                Control charts = (Control)Field(mf, "_charts", priv);
                MethodInfo switchView = typeof(MainForm).GetMethod("SwitchView", any);
                MethodInfo loadFile = typeof(MainForm).GetMethod("LoadBeatmapFile", any);
                object viewPattern = Enum.Parse(
                    typeof(MainForm).GetNestedType("EditorView", BindingFlags.NonPublic | BindingFlags.Public), "Pattern");
                object viewBeatmap = Enum.Parse(
                    typeof(MainForm).GetNestedType("EditorView", BindingFlags.NonPublic | BindingFlags.Public), "Beatmap");

                // ---- 控件已经嵌进占位 host（不用切视图也建好，切过去直接用）----
                Check("beatmap view: BeatmapPreview is embedded in the view host",
                      pv != null && beatBody != null && pv.Parent == beatBody &&
                      pv.Anchor == (AnchorStyles.Top | AnchorStyles.Left) && pv.Width > 0 && pv.Right <= beatBody.ClientSize.Width,
                      pv == null ? "no preview" : ("parent=" + (pv.Parent == null ? "null" : pv.Parent.GetType().Name) +
                                                   " dock=" + pv.Dock));

                // ---- T57：左侧「谱面控件」栏替代原顶部工具条 ----
                Check("beatmap view: the left '谱面控件' sidebar replaces the old top toolbar",
                      sidebar != null && fileChild != null && sidebar.Parent is Panel && sidebar.Parent.Parent == beatBody &&
                      sidebar.Parent.Right <= pv.Left && !((Panel)sidebar.Parent).AutoScroll
                      && sidebar.Dock == DockStyle.Fill && sidebar.Bounds == sidebar.Parent.ClientRectangle && sidebar.Items.Count == 3 &&
                      sidebar.Find("file") != null && sidebar.Find("effects") != null,
                      sidebar == null ? "no sidebar" : ("parent=" +
                          (sidebar.Parent == null ? "null" : sidebar.Parent.GetType().Name) +
                          " dock=" + sidebar.Dock + " items=" + sidebar.Items.Count));
                Check("beatmap view: file options start with the open-chart button",
                      fileChild != null && noChartBtn != null &&
                      noChartBtn.Text == "打开谱面..." && !pv.HasBeatmap,
                      noChartBtn == null ? "no button" : ("text=" + noChartBtn.Text + " vis=" + noChartBtn.Visible));

                // ---- 切到谱面视图：预览可见、图案编辑器隐藏、状态栏给提示 ----
                switchView.Invoke(mf, new object[] { viewBeatmap });
                Application.DoEvents();
                Check("beatmap view: the embedded preview is visible in the beatmap view",
                      beatHost.Visible && pv.Visible && !charts.Visible,
                      "host=" + beatHost.Visible + " pv=" + pv.Visible + " charts=" + charts.Visible);
                Check("beatmap view: empty state hints at opening a chart",
                      !pv.HasBeatmap && status.Text.IndexOf("打开谱面", StringComparison.Ordinal) >= 0 &&
                      noChartBtn != null && noChartBtn.Visible,
                      status.Text);

                const string emptyChartText =
                    "osu file format v14\n\n[General]\nMode: 3\n\n[Metadata]\nTitle:Empty\nVersion:Test\n\n" +
                    "[Difficulty]\nCircleSize:4\n\n[TimingPoints]\n0,500,4,0,0,100,1,0\n\n[HitObjects]\n";
                string emptyOsu = Path.Combine(dir, "empty_chart.osu");
                File.WriteAllText(emptyOsu, emptyChartText, Encoding.UTF8);
                string[] invalidNames = { "blank.osu", "invalid_note.osu", "wrong_mode.osu" };
                string[] invalidCharts = { "", emptyChartText + "damaged object\n",
                    emptyChartText.Replace("Mode: 3", "Mode: 0") };
                for (int i = 0; i < invalidNames.Length; i++)
                {
                    string invalidPath = Path.Combine(dir, invalidNames[i]);
                    File.WriteAllText(invalidPath, invalidCharts[i], Encoding.UTF8);
                    bool rejected = !mf.LoadBeatmapFile(invalidPath);
                    Application.DoEvents();
                    Check("beatmap view: rejects " + invalidNames[i] + " from a blank tab with a clear reason",
                          rejected && !pv.HasBeatmap && status.ForeColor == Ui.Warn &&
                          status.Text.Contains("没有可显示的 note"), status.Text);
                }
                bool openedEmpty = mf.LoadBeatmapFile(emptyOsu);
                Application.DoEvents();
                Check("beatmap view: a blank tab opens a valid zero-note mania chart",
                      openedEmpty && pv.HasBeatmap && pv.NoteCount == 0 && status.ForeColor == Ui.Subtle &&
                      status.Text.Contains("empty_chart.osu") && status.Text.Contains("0 notes"), status.Text);

                // ---- 载入样例谱面（找不到就 SKIP 依赖文件的用例）----
                string osu = SampleChartPath;
                bool haveSample = System.IO.File.Exists(osu);
                if (haveSample)
                {
                    bool ok = (bool)loadFile.Invoke(mf, new object[] { osu });
                    Application.DoEvents();
                    Check("beatmap view: loading sample_4k succeeds",
                          ok && pv.HasBeatmap && pv.Keys == 4 && pv.NoteCount > 0,
                          "ok=" + ok + " keys=" + pv.Keys + " notes=" + pv.NoteCount +
                          " err=" + pv.LastError);

                    refreshFileOptions.Invoke(mf, null);
                    Application.DoEvents();
                    Check("beatmap view: file options show the opened file name (T57)",
                          fileChild != null && !noChartBtn.Visible &&
                          fileChild.TitleLabel.Text.IndexOf("sample_4k", StringComparison.OrdinalIgnoreCase) >= 0,
                          fileChild == null ? "no child" : ("title=" + fileChild.TitleLabel.Text +
                          " noChartBtn=" + noChartBtn.Visible));

                    Check("beatmap view: the judge line starts at the audio origin 0:00.000 (T32)",
                          pv.TimeAtJudgeLine == 0 && pv.FirstTimeMs > 0 &&
                          pv.LastTimeMs >= 0,
                          "judge=" + pv.TimeAtJudgeLine + " first=" + pv.FirstTimeMs +
                          " last=" + pv.LastTimeMs);

                    Check("beatmap view: status bar reports the opened chart",
                          status.Text.IndexOf("已打开谱面", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("4K", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("sample_4k.osu", StringComparison.OrdinalIgnoreCase) >= 0,
                          status.Text);

                    // ViewChanged → 状态栏：滚动改变判定线时间，状态栏跟着变
                    int judgeBefore = pv.TimeAtJudgeLine;
                    pv.ScrollToTime(judgeBefore + 400);
                    Application.DoEvents();
                    Check("beatmap view: scrolling fires ViewChanged and updates the status line",
                          pv.TimeAtJudgeLine != judgeBefore &&
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("判定线", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("细分", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf(pv.TimeAtJudgeLine.ToString(), StringComparison.Ordinal) >= 0,
                          "before=" + judgeBefore + " after=" + pv.TimeAtJudgeLine + " status=" + status.Text);

                    // 缩放同样走 ViewChanged（T15 起状态栏显示“显示 X ms”，不再有 Zoom 倍率）
                    int judgeZoom = pv.TimeAtJudgeLine;
                    pv.ZoomIn();
                    Application.DoEvents();
                    Check("beatmap view: zooming keeps the status line in sync",
                          status.Text.IndexOf("显示", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("缩放", StringComparison.Ordinal) < 0,
                          status.Text);

                    // 切回图案视图再切回来：预览与已载入的谱面都保留
                    switchView.Invoke(mf, new object[] { viewPattern });
                    Application.DoEvents();
                    bool patternBack = charts.Visible && !beatHost.Visible;
                    string patternStatus = status.Text;
                    Check("beatmap view: switching back restores the pattern status line",
                          patternStatus.IndexOf("谱面预览", StringComparison.Ordinal) < 0,
                          patternStatus);
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    Check("beatmap view: the loaded chart survives a view switch",
                          patternBack && pv.HasBeatmap && pv.Parent == beatBody &&
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0,
                          "patternBack=" + patternBack + " has=" + pv.HasBeatmap +
                          " patternStatus=" + patternStatus);

                    // ---- P2：谱面视图下切项目 / 撤销 / 图案菜单不能把状态栏覆盖成图案文案 ----
                    MethodInfo refreshTabs2 = typeof(MainForm).GetMethod("RefreshDocTabs", priv);
                    MethodInfo makeDoc2 = typeof(MainForm).GetMethod("MakeDoc", priv);
                    MethodInfo switchDoc2 = typeof(MainForm).GetMethod("SwitchDoc", priv);
                    MethodInfo doUndo2 = typeof(MainForm).GetMethod("DoUndo", priv);
                    List<Doc> docsP2 = (List<Doc>)Field(mf, "_docs", priv);

                    docsP2.Add((Doc)makeDoc2.Invoke(mf, null));
                    refreshTabs2.Invoke(mf, null);
                    switchDoc2.Invoke(mf, new object[] { docsP2.Count - 1 });
                    Application.DoEvents();
                    Check("beatmap view: switching project keeps the beatmap status line (P2)",
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("自动补齐", StringComparison.Ordinal) < 0 &&
                          status.Text.IndexOf("就绪 ·", StringComparison.Ordinal) < 0,
                          status.Text);

                    switchDoc2.Invoke(mf, new object[] { 0 });
                    Application.DoEvents();
                    doUndo2.Invoke(mf, null);   // 空撤销栈：走“没有可撤销的操作”分支，也要恢复谱面状态
                    Application.DoEvents();
                    Check("beatmap view: undo keeps the beatmap status line (P2)",
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0 &&
                          status.Text.IndexOf("没有可撤销", StringComparison.Ordinal) < 0,
                          status.Text);

                    // 图案菜单同类覆盖点：创建副本 / 删除图案 / Ctrl+Enter 复制输出 的守卫
                    MethodInfo dupSheet2 = typeof(MainForm).GetMethod("DuplicateSheet", priv);
                    MethodInfo delSheet2 = typeof(MainForm).GetMethod("DeleteSheetAt", priv);
                    MethodInfo copyOut2 = typeof(MainForm).GetMethod("CopyOutput", priv);

                    dupSheet2.Invoke(mf, new object[] { 0 });
                    Application.DoEvents();
                    Check("beatmap view: duplicating a sheet keeps the beatmap status line (P2)",
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0,
                          status.Text);

                    delSheet2.Invoke(mf, new object[] { 1 });
                    Application.DoEvents();
                    Check("beatmap view: deleting a sheet keeps the beatmap status line (P2)",
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0,
                          status.Text);

                    copyOut2.Invoke(mf, null);   // 剪贴板忙时走 catch 分支，同样要被守卫恢复
                    Application.DoEvents();
                    Check("beatmap view: copying the output keeps the beatmap status line (P2)",
                          status.Text.IndexOf("谱面预览", StringComparison.Ordinal) >= 0,
                          status.Text);

                    // ---- T57：超长文件名 + 窄窗时，文件选项标题单行 + 中间省略（替代旧工具条 T13 用例）----
                    string longName = new string('长', 110) + "_sample_4k.osu";
                    string longPath = System.IO.Path.Combine(dir, longName);
                    System.IO.File.Copy(osu, longPath, true);
                    mf.Size = mf.MinimumSize;
                    Application.DoEvents();
                    loadFile.Invoke(mf, new object[] { longPath });
                    Application.DoEvents();
                    refreshFileOptions.Invoke(mf, null);
                    Application.DoEvents();
                    bool titleEllipsis = fileChild != null &&
                                         fileChild.TitleLabel.Text.IndexOf("…", StringComparison.Ordinal) >= 0 &&
                                         fileChild.TitleLabel.Text.IndexOf("\n", StringComparison.Ordinal) < 0 &&
                                         fileChild.TitleLabel.Height > 0;
                    Check("file options: long file names use a single-line middle ellipsis (T57)",
                          titleEllipsis,
                          fileChild == null ? "no title" : ("title=" + fileChild.TitleLabel.Text +
                          " h=" + fileChild.TitleLabel.Height + " win=" + mf.Size));
                }
                else
                {
                    Console.WriteLine("SKIP  beatmap view: sample_4k.osu not found (" + osu + ")");
                }

                // ---- 失败路径：不存在的文件 → 状态栏红字，不弹模态框 ----
                string missing = System.IO.Path.Combine(dir, "no_such_chart.osu");
                OsuChart previousChart = pv.Chart;
                bool bad = (bool)loadFile.Invoke(mf, new object[] { missing });
                Application.DoEvents();
                Check("beatmap view: a bad chart path is reported on the status bar",
                      !bad && ReferenceEquals(pv.Chart, previousChart) &&
                      status.ForeColor == Ui.Warn &&
                      status.Text.IndexOf("打开谱面失败", StringComparison.Ordinal) >= 0,
                      "bad=" + bad + " status=" + status.Text);

                bool badReplacement = !mf.LoadBeatmapFile(Path.Combine(dir, invalidNames[1]));
                Application.DoEvents();
                Check("beatmap view: a damaged replacement keeps the previous chart and gives a reason",
                      badReplacement && ReferenceEquals(pv.Chart, previousChart) &&
                      status.ForeColor == Ui.Warn && status.Text.Contains("没有可显示的 note"), status.Text);
                bool replacingNotes = pv.HasBeatmap && pv.NoteCount > 0;
                bool emptyOk = mf.LoadBeatmapFile(emptyOsu);
                Application.DoEvents();
                Check("beatmap view: replacing a populated chart with a valid empty one reports zero notes",
                      replacingNotes && emptyOk && pv.HasBeatmap && pv.NoteCount == 0 &&
                      status.ForeColor == Ui.Subtle && status.Text.Contains("0 notes"), status.Text);

                string saved = Path.Combine(dir, "empty_chart.svproj");
                ProjectFile.Save(mf.SvTrackProject, saved);
                File.Delete(emptyOsu);
                File.WriteAllText(Store.StatePath(), "docs=" + saved + "\ndocactive=0\n", Encoding.UTF8);
                using (MainForm reopened = new MainForm())
                {
                    reopened.StartPosition = FormStartPosition.Manual;
                    reopened.Location = new Point(-20000, -20000);
                    reopened.Show();
                    reopened.SwitchView(MainForm.EditorView.Beatmap);
                    Application.DoEvents();
                    BeatmapPreview loaded = (BeatmapPreview)Field(reopened, "_beatmapPreview", priv);
                    Check("beatmap view: reopening the project restores the embedded empty chart",
                          loaded.HasBeatmap && loaded.NoteCount == 0 && loaded.Chart.Mode == 3 &&
                          loaded.Chart.SourceText == emptyChartText, loaded.LastError);

                    reopened.SetMappingTool(SvMappingTool.Note);
                    Point at = new Point(loaded.StageRect.Left + loaded.StageRect.Width / 8, (int)loaded.YOf(500));
                    bool down = loaded.TryNotePointerDown(at, MouseButtons.Left, Keys.None);
                    bool up = loaded.FinishNotePointer(at, MouseButtons.Left, false);
                    Doc project = reopened.SvTrackProject;
                    BeatmapDoc target = project.Beatmaps[project.ActiveBeatmap];
                    Check("beatmap view: the first Note can be added to the reopened empty chart",
                          down && up && loaded.NoteCount == 1 && loaded.Chart.HitObjects[0].Time == 500 &&
                          OsuChart.Parse(target.ChartText).HitObjects.Count == 1 && project.Dirty,
                          "down=" + down + " up=" + up + " notes=" + loaded.NoteCount);
                }

                // ---- 载入后再关窗：不能有未处理异常（Dispose 后定时器回声已在 T1 修掉）----
                if (haveSample)
                {
                    loadFile.Invoke(mf, new object[] { osu });
                    Application.DoEvents();
                }
                mf.Hide();
                mf.Dispose();
                mf = null;
                Check("beatmap view: closing the window with a chart loaded is clean", true, null);
            }
            catch (Exception ex)
            {
                Check("beatmap view: T6 integration works end to end", false,
                      ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (mf != null)
                {
                    try { mf.Hide(); } catch { }
                    try { mf.Dispose(); } catch { }
                }
            }
        }
    }
}
