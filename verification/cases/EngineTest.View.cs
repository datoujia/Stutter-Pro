using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // ==================================================================
        // 阶段 4 · T1：项目页签上移到菜单栏 + 页签内关闭键 + 「图案 / 谱面」单选视图
        // ------------------------------------------------------------------
        // 窗口不显示时 Control.Visible 恒为 false，所以本节把主窗体挪到屏幕外再 Show()，
        // 按真实可见性/真实菜单排版断言（不会在用户屏幕上闪现）。
        // ==================================================================
        static void RunSection_59()
        {
            TestBeatDockPolishLayout();
            TestPatternWindowLayout();
            TestWorkspaceMenuLifecycle();
            // ---- 57. 项目页签上移、关闭键、图案 / 谱面视图切换 ----
            MainForm mf = null;
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "sp_view_test");
                if (System.IO.Directory.Exists(dir)) System.IO.Directory.Delete(dir, true);
                System.IO.Directory.CreateDirectory(dir);
                Environment.SetEnvironmentVariable("SP_DATA", dir);

                mf = new MainForm();
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);   // 屏幕外，测试不抢焦点
                mf.Show();
                Application.DoEvents();

                BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;

                MenuStrip menu = (MenuStrip)Field(mf, "_menu", priv);
                Panel topBar = (Panel)Field(mf, "_topBar", priv);
                ProjectTabs tabs = (ProjectTabs)Field(mf, "_docTabs", priv);
                ToolStripLabel clip = (ToolStripLabel)Field(mf, "_clipLabel", priv);
                List<Doc> docs = (List<Doc>)Field(mf, "_docs", priv);
                int docIndex = (int)Field(mf, "_docIndex", priv);
                MethodInfo refreshTabs = typeof(MainForm).GetMethod("RefreshDocTabs", priv);
                MethodInfo makeDoc = typeof(MainForm).GetMethod("MakeDoc", priv);

                Check("view: menu bar row still holds the top bar",
                      menu != null && topBar != null && tabs != null &&
                      tabs.Parent == topBar && menu.Parent == topBar &&
                      topBar.Parent is TableLayoutPanel &&
                      ((TableLayoutPanel)topBar.Parent).GetRow(topBar) == 0,
                      tabs == null ? "no tabs" : ("tabsParent=" +
                          (tabs.Parent == null ? "null" : tabs.Parent.GetType().Name)));

                Check("view: project tabs are drawn above the menu strip",
                      tabs != null && topBar != null && menu != null &&
                      topBar.Controls.GetChildIndex(tabs) < topBar.Controls.GetChildIndex(menu),
                      tabs == null || topBar == null ? "missing" :
                      ("tabZ=" + topBar.Controls.GetChildIndex(tabs) +
                       " menuZ=" + topBar.Controls.GetChildIndex(menu)));

                // 「设置」右侧到「剪贴板：xxx」左侧之间的空白区
                ToolStripItem setItem = null;
                foreach (ToolStripItem it in menu.Items)
                    if (it.Text == "全局设置") { setItem = it; break; }
                int menuX = menu.Left;
                bool afterSettings = setItem != null && tabs.Left > menuX + setItem.Bounds.Right;
                bool beforeClip = clip != null && clip.Bounds.Width > 0 &&
                                  tabs.Right <= menuX + clip.Bounds.Left;
                Check("view: project tabs sit right of the settings item",
                      afterSettings, setItem == null ? "no 设置" :
                      ("tabs.Left=" + tabs.Left + " set.Right=" + (menuX + setItem.Bounds.Right)));
                Check("view: project tabs stop before the clipboard hint",
                      beforeClip, clip == null ? "no clip label" :
                      ("tabs.Right=" + tabs.Right + " clip.Left=" + (menuX + clip.Bounds.Left)));

                Check("view: tabs stay inside the menu row",
                      tabs.Height == Ui.S(24) &&
                      tabs.Top > 0 && tabs.Bottom <= topBar.Height &&
                      Math.Abs(tabs.Top - (topBar.Height - tabs.Height) / 2) <= Ui.S(2),
                      "top=" + tabs.Top + " bottom=" + tabs.Bottom + " row=" + topBar.Height);

                // ---- P0 回归：最小化时 LayoutTopBar 必须直接返回，绝不能在布局回调里
                //      再 BeginInvoke 排“下一轮校正”（那会消息循环自激：CPU 满核 + 内存线性涨）。
                // 做法：最小化后把页签宽度改成哨兵值，同步调一次 LayoutTopBar；
                // 只有“最小化直接 return”才会保持哨兵值不变。
                {
                    MethodInfo layoutTopBar = typeof(MainForm).GetMethod("LayoutTopBar", priv);
                    Rectangle before = tabs.Bounds;
                    Rectangle sentinel = new Rectangle(before.X, before.Y,
                        Math.Max(Ui.S(40), before.Width - Ui.S(40)), before.Height);
                    tabs.Bounds = sentinel;

                    mf.WindowState = FormWindowState.Minimized;
                    layoutTopBar.Invoke(mf, null);          // 不 DoEvents：旧实现会在这里排队 BeginInvoke
                    bool untouched = tabs.Bounds == sentinel;
                    Check("view: a minimized window never re-lays the top bar (P0)", untouched,
                          "before=" + before + " now=" + tabs.Bounds);

                    mf.WindowState = FormWindowState.Normal;
                    layoutTopBar.Invoke(mf, null);
                    Application.DoEvents();
                    Check("view: restoring the window re-lays the project tabs",
                          tabs.Width > sentinel.Width && tabs.Height == Ui.S(24),
                          "width=" + tabs.Width + " sentinel=" + sentinel.Width);
                }

                Check("view: one tab per open project",
                      tabs.Names.Count == docs.Count && tabs.Active == docIndex,
                      "tabs=" + tabs.Names.Count + " docs=" + docs.Count + " active=" + tabs.Active);

                // 页签自带关闭键：在页签内、贴右边
                bool closeInside = true;
                string closeDetail = "";
                for (int i = 0; i < tabs.Names.Count; i++)
                {
                    Rectangle tr = tabs.TabRect(i);
                    Rectangle cr = tabs.CloseRect(i);
                    if (cr.Width <= 0 || cr.Height <= 0 ||
                        cr.Right != tr.Right || cr.Left <= tr.Left + tr.Width / 2)
                    {
                        closeInside = false;
                        closeDetail = "#" + i + " tab=" + tr + " close=" + cr;
                        break;
                    }
                }
                Check("view: each project tab has a close key on its right", closeInside, closeDetail);

                // 多开一个项目：点页签正文切换、点页签右侧关闭键关闭
                if (docs.Count == 1 && makeDoc != null)
                {
                    docs.Add((Doc)makeDoc.Invoke(mf, null));
                    refreshTabs.Invoke(mf, null);
                    Application.DoEvents();
                }
                Check("view: a second tab appears for the second project",
                      tabs.Names.Count == 2, "tabs=" + tabs.Names.Count);

                Click(tabs, BodyPoint(tabs, 1));
                Application.DoEvents();
                int nowIndex = (int)Field(mf, "_docIndex", priv);
                Check("view: clicking a project tab switches to it",
                      nowIndex == 1, "docIndex=" + nowIndex);

                // 关闭页签测试只验证关闭键行为；先清掉 dirty，避免进入产品真实的“保存吗”模态框。
                docs[0].Dirty = false;
                refreshTabs.Invoke(mf, null);
                Click(tabs, ClosePoint(tabs, 0));
                Application.DoEvents();
                int leftDocs = ((List<Doc>)Field(mf, "_docs", priv)).Count;
                int leftIndex = (int)Field(mf, "_docIndex", priv);
                Check("view: clicking the close key closes that project",
                      leftDocs == 1 && leftIndex == 0 && tabs.Names.Count == 1,
                      "docs=" + leftDocs + " index=" + leftIndex + " tabs=" + tabs.Names.Count);

                // 未保存的项目在页签文字后带 " *"
                docs[0].Dirty = true;
                refreshTabs.Invoke(mf, null);
                bool star = tabs.Names.Count > 0 && tabs.Names[0].EndsWith(" *", StringComparison.Ordinal);
                docs[0].Dirty = false;
                refreshTabs.Invoke(mf, null);
                Check("view: unsaved project shows the * marker in its tab", star,
                      tabs.Names.Count == 0 ? "no tabs" : tabs.Names[0]);

                // ---- 图案 / 谱面 单选视图 ----
                Control charts = (Control)Field(mf, "_charts", priv);
                Panel beatHost = (Panel)Field(mf, "_beatmapHost", priv);
                Panel beatBody = (Panel)Field(mf, "_beatmapBody", priv);
                var patternManager = (MappingManagerPanel)Field(mf, "_patternManager", priv);
                SheetTabs beatTabs = (SheetTabs)Field(mf, "_beatmapTabs", priv);
                RowStyle sheetRow = (RowStyle)Field(mf, "_sheetTabsRow", priv);
                Button btnPattern = (Button)Field(mf, "_viewPatternBtn", priv);
                Button btnBeatmap = (Button)Field(mf, "_viewBeatmapBtn", priv);
                MethodInfo switchView = typeof(MainForm).GetMethod("SwitchView",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                object viewPattern = Enum.Parse(
                    typeof(MainForm).GetNestedType("EditorView", BindingFlags.NonPublic | BindingFlags.Public), "Pattern");
                object viewBeatmap = Enum.Parse(
                    typeof(MainForm).GetNestedType("EditorView", BindingFlags.NonPublic | BindingFlags.Public), "Beatmap");

                Check("view: two state buttons are labelled 图案 / 谱面",
                      btnPattern != null && btnBeatmap != null &&
                      btnPattern.Text == "图案" && btnBeatmap.Text == "谱面" &&
                      btnPattern.Left < btnBeatmap.Left && btnPattern.Top == btnBeatmap.Top,
                      btnPattern == null ? "no buttons" :
                      (btnPattern.Text + "@" + btnPattern.Bounds + " " + btnBeatmap.Text + "@" + btnBeatmap.Bounds));

                Check("view: the pattern editor is the default view",
                      charts.Visible && !beatHost.Visible && patternManager.Visible && !patternManager.ShowSourcePlot &&
                      patternManager.Parent == charts.Parent && patternManager.Left >= charts.Right && sheetRow.Height == 0 &&
                      btnPattern.BackColor == Ui.SelectedBg &&
                      btnPattern.FlatAppearance.BorderColor == Ui.AccentBorder,
                      "charts=" + charts.Visible + " host=" + beatHost.Visible +
                      " rowH=" + sheetRow.Height + " btn=" + btnPattern.BackColor);

                foreach (Button target in new[] { btnPattern, btnBeatmap })
                {
                    bool isPattern = target == btnPattern;
                    Control editor = isPattern ? charts : beatHost;
                    Control companion = isPattern ? (Control)patternManager : beatTabs;
                    target.ContextMenuStrip.Items[0].PerformClick();
                    Application.DoEvents();
                    Form child = editor.FindForm();
                    Check("detached editor keeps its original controls: " + target.Text,
                        child != null && child != mf && child.Owner == null && !child.TopMost && companion.FindForm() == child
                        && charts.Visible && beatHost.Visible, "");
                    if (child != null && child != mf) child.Close();
                    Check("detached editor close restores its controls: " + target.Text,
                        editor.FindForm() == mf && companion.FindForm() == mf && !editor.IsDisposed, "");
                }
                switchView.Invoke(mf, new object[] { viewBeatmap });
                Application.DoEvents();
                Check("view: the beatmap view hides the pattern editor and shows its own tabs",
                      !charts.Visible && beatHost.Visible && !patternManager.Visible &&
                      beatTabs != null && beatTabs.Visible && sheetRow.Height == Ui.S(28),
                      "charts=" + charts.Visible + " host=" + beatHost.Visible +
                      " patternManager=" + patternManager.Visible +
                      " beatTabs=" + (beatTabs == null ? "null" : beatTabs.Visible.ToString()) +
                      " rowH=" + sheetRow.Height);

                Check("view: the state buttons follow the active view",
                      btnBeatmap.BackColor == Ui.SelectedBg &&
                      btnBeatmap.FlatAppearance.BorderColor == Ui.AccentBorder &&
                      btnPattern.BackColor != Ui.SelectedBg,
                      "pat=" + btnPattern.BackColor + " beat=" + btnBeatmap.BackColor);

                Action restore = (Action)typeof(MainForm).GetMethod("LockMappingEditorControls", priv).Invoke(mf, null);
                Check("mapping editor locks both view buttons", !btnPattern.Enabled && !btnBeatmap.Enabled, "");
                restore();
                btnPattern.PerformClick();
                btnBeatmap.PerformClick();
                Check("mapping editor restores both view buttons", btnPattern.Enabled && btnBeatmap.Enabled && beatHost.Visible, "");
                Button layout = (Button)Field(mf, "_layoutMenuButton", priv);
                layout.PerformClick();
                var layoutMenu = (ContextMenuStrip)Field(mf, "_workspaceMenu", priv);
                Check("only layout dropdown is exposed", layout.Parent.Controls.Count == 1 && layoutMenu.Items.Count >= 3, "");
                layoutMenu.Close();
                var presets = layoutMenu.Items;
                Control previewArea = (Control)Field(mf, "_workspaceCanvas", priv);
                Control toolbar = (Control)Field(mf, "_mappingTools", priv);
                Control sidebarViewport = (Control)Field(mf, "_sidebarViewport", priv);
                Control manager = (Control)Field(mf, "_mappingPane", priv);
                for (int preset = 0; preset < 2; preset++)
                {
                    presets[preset].PerformClick();
                    bool docked = preset == 0 ? sidebarViewport.Right <= previewArea.Left :
                        sidebarViewport.Top >= previewArea.Bottom;
                    bool treeDocked = manager.Visible && manager.Left >= toolbar.Right && manager.Top == previewArea.Top;
                    Check("workspace: " + presets[preset].Text + " docks its panels around the same preview",
                        GlobalSettings.Workspace.Index == preset && docked && treeDocked &&
                        toolbar.Top == previewArea.Top && toolbar.Left >= previewArea.Right &&
                        object.ReferenceEquals(previewArea, Field(mf, "_workspaceCanvas", priv)),
                        "preview=" + previewArea.Bounds + " toolbar=" + toolbar.Bounds + " sidebar=" + sidebarViewport.Bounds);
                }
                presets[0].PerformClick();

                // 谱面视图的占位 host 要能接收 B 的预览控件（T2 完成后 A 嵌入）
                Panel dummy = new Panel();
                MethodInfo embed = typeof(MainForm).GetMethod("EmbedBeatmapView",
                    BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                embed.Invoke(mf, new object[] { dummy });
                Application.DoEvents();
                Check("view: the beatmap host accepts an embedded control",
                      dummy.Parent == beatBody && dummy.Visible,
                      dummy.Parent == null ? "no parent" : dummy.Parent.GetType().Name);

                switchView.Invoke(mf, new object[] { viewPattern });
                Application.DoEvents();
                Check("view: switching back restores the pattern editor",
                      charts.Visible && !beatHost.Visible && patternManager.Visible &&
                      beatTabs != null && !beatTabs.Visible &&
                      sheetRow.Height == 0 && !dummy.Visible &&
                      btnPattern.BackColor == Ui.SelectedBg,
                      "charts=" + charts.Visible + " host=" + beatHost.Visible +
                      " rowH=" + sheetRow.Height);

                // ---- T14：谱面编辑器底部页签 + 设置菜单「倍速播放时保持音高」 ----
                Check("beatmap tabs: a tab strip exists with one blank tab by default",
                      beatTabs != null && beatTabs.Names.Count == 1 && beatTabs.Active == 0 &&
                      beatTabs.Names[0] == "谱面 1",
                      beatTabs == null ? "no tab control" :
                      ("n=" + beatTabs.Names.Count + " active=" + beatTabs.Active +
                       " name=" + (beatTabs.Names.Count > 0 ? beatTabs.Names[0] : "-")));

                MethodInfo newBeatTab = typeof(MainForm).GetMethod("NewBeatmapTab", priv);
                MethodInfo switchBeatTab = typeof(MainForm).GetMethod("SwitchBeatmapTab", priv);
                MethodInfo reorderBeatTab = typeof(MainForm).GetMethod("ReorderBeatmapTab", priv);
                MethodInfo deleteBeatTab = typeof(MainForm).GetMethod("DeleteBeatmapTabAt", priv);
                MethodInfo renameBeatTabTo = typeof(MainForm).GetMethod("RenameBeatmapTabTo", priv);
                MethodInfo beatTabMenu = typeof(MainForm).GetMethod("BeatmapTabMenu", priv);

                switchView.Invoke(mf, new object[] { viewBeatmap });
                Application.DoEvents();
                newBeatTab.Invoke(mf, null);
                Application.DoEvents();
                Check("beatmap tabs: the + button adds a blank tab and switches to it",
                      beatTabs.Names.Count == 2 && beatTabs.Active == 1,
                      "n=" + beatTabs.Names.Count + " active=" + beatTabs.Active);

                renameBeatTabTo.Invoke(mf, new object[] { 1, "自定义谱面" });
                Application.DoEvents();
                Check("beatmap tabs: tabs can be renamed",
                      beatTabs.Names[1] == "自定义谱面", beatTabs.Names[1]);

                reorderBeatTab.Invoke(mf, new object[] { 1, 0 });
                Application.DoEvents();
                Check("beatmap tabs: tabs can be dragged/reordered",
                      beatTabs.Names[0] == "自定义谱面" && beatTabs.Active == 0,
                      "names=" + string.Join(",", beatTabs.Names.ToArray()) + " active=" + beatTabs.Active);

                ContextMenuStrip bm = (ContextMenuStrip)beatTabMenu.Invoke(mf, null);
                string bmText = "";
                foreach (ToolStripItem it in bm.Items)
                    if (it.Text.Length > 0) bmText += it.Text + "|";
                Check("beatmap tabs: context menu has rename/duplicate/delete and no import/export",
                      bmText.IndexOf("重命名", StringComparison.Ordinal) >= 0 &&
                      bmText.IndexOf("创建副本", StringComparison.Ordinal) >= 0 &&
                      bmText.IndexOf("删除", StringComparison.Ordinal) >= 0 &&
                      bmText.IndexOf("导入", StringComparison.Ordinal) < 0 &&
                      bmText.IndexOf("导出", StringComparison.Ordinal) < 0,
                      bmText);

                deleteBeatTab.Invoke(mf, new object[] { 0 });
                Application.DoEvents();
                Check("beatmap tabs: delete removes the tab and keeps at least one",
                      beatTabs.Names.Count == 1 && beatTabs.Active == 0,
                      "n=" + beatTabs.Names.Count + " active=" + beatTabs.Active);

                // 载入谱面：空白页签改名为文件名；已有文件时再开会新开页签（模拟「打开谱面…」分支）
                string osuSample = SampleChartPath;
                if (System.IO.File.Exists(osuSample))
                {
                    MethodInfo loadBeat = typeof(MainForm).GetMethod("LoadBeatmapFile",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    loadBeat.Invoke(mf, new object[] { osuSample });
                    Application.DoEvents();
                    Check("beatmap tabs: loading a chart names the blank tab after the file",
                          beatTabs.Names.Count == 1 && beatTabs.Names[0] == "sample_4k",
                          "n=" + beatTabs.Names.Count +
                          " name=" + (beatTabs.Names.Count > 0 ? beatTabs.Names[0] : "-"));

                    newBeatTab.Invoke(mf, null);
                    Application.DoEvents();
                    loadBeat.Invoke(mf, new object[] { osuSample });
                    Application.DoEvents();
                    Check("beatmap tabs: opening another chart uses a second tab",
                          beatTabs.Names.Count == 2 && beatTabs.Active == 1,
                          "n=" + beatTabs.Names.Count + " active=" + beatTabs.Active);
                    deleteBeatTab.Invoke(mf, new object[] { 1 });
                    Application.DoEvents();

                    // ---- T15 接线：缩放区间写回/读回项目里的谱面级数据（C 的 BeatmapDoc）----
                    BeatmapPreview pvT = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    Doc curDoc = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                    bool docCreated = curDoc.CurrentBeatmap != null &&
                        string.Equals(curDoc.CurrentBeatmap.ChartPath, osuSample, StringComparison.OrdinalIgnoreCase);
                    Check("beatmap view: loading a chart registers a project beatmap entry (T15)",
                          docCreated,
                          curDoc.CurrentBeatmap == null ? "no beatmap doc" : curDoc.CurrentBeatmap.ChartPath);

                    bool dirtyBefore = curDoc.Dirty;
                    double spanBefore = pvT.PreviewSpanMs;
                    pvT.ZoomIn();          // 用户点一次缩放 +/−（方向以 B 的 21 级梯级为准）
                    Application.DoEvents();
                    double spanAfter = pvT.PreviewSpanMs;
                    Check("beatmap view: zooming writes the span back to the project (T15)",
                          Math.Abs(spanAfter - spanBefore) > 0.5 &&
                          curDoc.CurrentBeatmap != null &&
                          Math.Abs(curDoc.CurrentBeatmap.ZoomSpanMs - spanAfter) < 0.5 &&
                          curDoc.Dirty,
                          "before=" + spanBefore + " after=" + spanAfter + " dirtyBefore=" + dirtyBefore +
                          " dirty=" + curDoc.Dirty +
                          " docSpan=" + (curDoc.CurrentBeatmap == null ? -1 : curDoc.CurrentBeatmap.ZoomSpanMs));

                    loadBeat.Invoke(mf, new object[] { osuSample });   // 重新载入同一张谱面
                    Application.DoEvents();
                    Check("beatmap view: reloading a chart restores its saved zoom span (T15)",
                          Math.Abs(pvT.PreviewSpanMs - spanAfter) < 0.5,
                          "expected=" + spanAfter + " actual=" + pvT.PreviewSpanMs);
                }
                else
                {
                    Console.WriteLine("SKIP  beatmap tabs: sample_4k.osu not found (" + osuSample + ")");
                }

                // ---- T24：全局设置（菜单更名 / 统一 settings.ini / 音量 / 时间显示格式）----
                GlobalSettings.Load();   // 归零到当前 SP_DATA 的设置（前序 B 的 T25/T26 用例可能改过静态值）
                ToolStripMenuItem globalMenu = null;
                foreach (ToolStripItem top in menu.Items)
                {
                    ToolStripMenuItem tm = top as ToolStripMenuItem;
                    if (tm != null && tm.Text == "全局设置") { globalMenu = tm; break; }
                }
                Check("settings: the top menu is renamed to 全局设置", globalMenu != null,
                      globalMenu == null ? "menu not found" : globalMenu.Text);

                ToolStripMenuItem keepItem = null, undoItem = null, volumeItem = null, specialItem = null;
                ToolStripMenuItem fpsItem = null, formatMenu = null, audioAdvance = null;
                if (globalMenu != null)
                {
                    foreach (ToolStripItem sub in globalMenu.DropDownItems)
                    {
                        if (sub.Text == "倍速播放时保持音高") keepItem = sub as ToolStripMenuItem;
                        else if (sub.Text == "撤销次数上限…") undoItem = sub as ToolStripMenuItem;
                        else if (sub.Text == "音量…") volumeItem = sub as ToolStripMenuItem;
                        else if (sub.Text == "音频延迟补偿…") audioAdvance = sub as ToolStripMenuItem;
                        else if (sub.Text == "特殊节拍细分") specialItem = sub as ToolStripMenuItem;
                        else if (sub.Text == "目标播放帧率") fpsItem = sub as ToolStripMenuItem;
                        else if (sub.Text == "时间显示格式") formatMenu = sub as ToolStripMenuItem;
                    }
                }
                // Separators do not count as commands. The time format is toggled on the timeline.
                Check("settings: global menu includes language and audio latency compensation",
                      globalMenu != null && globalMenu.DropDownItems.OfType<ToolStripMenuItem>().Count() == 7 &&
                      globalMenu.DropDownItems.OfType<ToolStripMenuItem>().Any(item => item.Text == "语言 / Language") && audioAdvance != null &&
                      keepItem != null && undoItem != null && volumeItem != null &&
                      specialItem != null && fpsItem != null && formatMenu == null,
                      "count=" + (globalMenu == null ? -1 : globalMenu.DropDownItems.Count) +
                      " keep=" + (keepItem != null) + " undo=" + (undoItem != null) +
                      " vol=" + (volumeItem != null) + " special=" + (specialItem != null) +
                      " fps=" + (fpsItem != null) + " fmtMenuItem=" + (formatMenu != null));

                Check("settings: defaults are keep-pitch on / undo 20 / volume 100 / clock / special off / fps 240",
                      keepItem != null && keepItem.Checked && GlobalSettings.KeepPitchOnSpeed &&
                      GlobalSettings.UndoLimit == GlobalSettings.UndoLimitDefault &&
                      GlobalSettings.VolumePercent == GlobalSettings.VolumeDefault &&
                      GlobalSettings.TimeFormat == TimeDisplayFormat.Clock &&
                      !GlobalSettings.SpecialBeatDivision &&
                      GlobalSettings.TargetFrameRate == GlobalSettings.TargetFrameRateDefault &&
                      fpsItem != null && fpsItem.DropDownItems.Count == 6 &&
                      specialItem != null && !specialItem.Checked &&
                      GlobalSettings.FormatTime(61001) == "01:01.001" &&
                      GlobalSettings.FormatTime(0) == "00:00.000",
                      "keep=" + GlobalSettings.KeepPitchOnSpeed + " undo=" + GlobalSettings.UndoLimit +
                      " vol=" + GlobalSettings.VolumePercent + " fmt=" + GlobalSettings.TimeFormat +
                      " special=" + GlobalSettings.SpecialBeatDivision +
                      " fps=" + GlobalSettings.TargetFrameRate +
                      " t61001=" + GlobalSettings.FormatTime(61001));

                if (keepItem != null)
                {
                    keepItem.PerformClick();
                    Application.DoEvents();
                    bool off = !keepItem.Checked && !GlobalSettings.KeepPitchOnSpeed;
                    keepItem.PerformClick();
                    Application.DoEvents();
                    Check("settings: keep-pitch toggle updates the global API",
                          off && keepItem.Checked && GlobalSettings.KeepPitchOnSpeed, "off=" + off);
                }

                // 撤销上限：主窗体属性直读全局设置；越界夹紧；修改即写
                GlobalSettings.UndoLimit = 33;
                int undoViaMain = (int)typeof(MainForm).GetProperty("_undoLimit", priv).GetValue(mf, null);
                GlobalSettings.UndoLimit = 999;
                bool undoClamped = GlobalSettings.UndoLimit == GlobalSettings.UndoLimitMax;
                GlobalSettings.UndoLimit = GlobalSettings.UndoLimitDefault;
                Check("settings: the undo limit lives in the global settings (3~50 clamp)",
                      undoViaMain == 33 && undoClamped,
                      "viaMain=" + undoViaMain + " clamped=" + undoClamped);

                // T35：特殊节拍细分默认不勾选；勾选即写设置 + 触发事件（B 的细分条订阅）
                bool specialEvent = false;
                Action specialHandler = delegate { specialEvent = true; };
                GlobalSettings.SpecialBeatDivisionChanged += specialHandler;
                bool specialToggle = false;
                if (specialItem != null)
                {
                    specialItem.PerformClick();
                    Application.DoEvents();
                    specialToggle = specialItem.Checked && GlobalSettings.SpecialBeatDivision;
                    specialItem.PerformClick();
                    Application.DoEvents();
                    specialToggle = specialToggle && !specialItem.Checked && !GlobalSettings.SpecialBeatDivision;
                }
                GlobalSettings.SpecialBeatDivisionChanged -= specialHandler;
                Check("settings: the special beat division toggle updates the global API",
                      specialToggle && specialEvent,
                      "toggle=" + specialToggle + " event=" + specialEvent);

                // T56/T70：目标播放帧率 60/120/144/180/240/480（默认 240、单选、改即写 + 事件 + 非法值回退）
                bool fpsOk = fpsItem != null && fpsItem.DropDownItems.Count == 6;
                bool fpsEvent = false;
                Action fpsHandler = delegate { fpsEvent = true; };
                GlobalSettings.TargetFrameRateChanged += fpsHandler;
                if (fpsItem != null)
                {
                    string fpsPath = GlobalSettings.SettingsPath();
                    int[] expectedFps = { 60, 120, 144, 180, 240, 480 };
                    for (int i = 0; i < fpsItem.DropDownItems.Count && i < expectedFps.Length; i++)
                    {
                        ToolStripMenuItem fi = fpsItem.DropDownItems[i] as ToolStripMenuItem;
                        bool ok = fi != null &&
                                  fi.Text == expectedFps[i].ToString(System.Globalization.CultureInfo.InvariantCulture);
                        if (ok) fi.PerformClick();
                        Application.DoEvents();
                        string fpsText = System.IO.File.Exists(fpsPath)
                            ? System.IO.File.ReadAllText(fpsPath, System.Text.Encoding.UTF8) : "";
                        ok = ok && GlobalSettings.TargetFrameRate == expectedFps[i] &&
                             fpsText.IndexOf("targetfps=" + expectedFps[i], StringComparison.Ordinal) >= 0;
                        // 单选：只有当前帧率项勾选
                        for (int j = 0; j < fpsItem.DropDownItems.Count; j++)
                        {
                            ToolStripMenuItem aj = fpsItem.DropDownItems[j] as ToolStripMenuItem;
                            if (aj == null) continue;
                            bool should = Convert.ToInt32(aj.Tag) == expectedFps[i];
                            if (aj.Checked != should) ok = false;
                        }
                        fpsOk = fpsOk && ok;
                        if (!ok) break;
                    }
                    GlobalSettings.TargetFrameRate = 123;   // 非法值 → 回退 240
                    fpsOk = fpsOk && GlobalSettings.TargetFrameRate == GlobalSettings.TargetFrameRateDefault &&
                             GlobalSettings.NormalizeFrameRate(999) == GlobalSettings.TargetFrameRateDefault &&
                             GlobalSettings.NormalizeFrameRate(480) == 480;
                    GlobalSettings.TargetFrameRate = GlobalSettings.TargetFrameRateDefault;
                    Application.DoEvents();
                    // T56 P1：写盘健康度（测试环境下 SP_DATA 可写，应为成功）
                    fpsOk = fpsOk && GlobalSettings.LastSaveError.Length == 0 &&
                             GlobalSettings.LastSavePath.Length > 0;
                }
                GlobalSettings.TargetFrameRateChanged -= fpsHandler;
                Check("settings: target frame rate 60/120/144/180/240/480 is persisted live with an event (T56/T70)",
                      fpsOk && fpsEvent, "ok=" + fpsOk + " event=" + fpsEvent +
                      " fps=" + GlobalSettings.TargetFrameRate +
                      " saveErr=" + GlobalSettings.LastSaveError);

                // 音量对话框：0–100 拖动条、1% 精度、拖动即时写设置
                using (VolumeForm vf = new VolumeForm(GlobalSettings.VolumePercent))
                {
                    vf.Bar.Value = 37;
                    Application.DoEvents();
                    Check("settings: the volume dialog applies 0-100% live",
                          vf.Bar.Minimum == GlobalSettings.VolumeMin &&
                          vf.Bar.Maximum == GlobalSettings.VolumeMax &&
                          GlobalSettings.VolumePercent == 37,
                          "vol=" + GlobalSettings.VolumePercent);
                }
                GlobalSettings.VolumePercent = GlobalSettings.VolumeDefault;

                // 时间显示格式：不占菜单项，只走 GlobalSettings API/事件 + settings.ini 持久化（B 的单击时间用）
                bool fmtOk = GlobalSettings.TimeFormat == TimeDisplayFormat.Clock &&
                             GlobalSettings.FormatTime(61001) == "01:01.001";
                GlobalSettings.TimeFormat = TimeDisplayFormat.Milliseconds;
                fmtOk = fmtOk && GlobalSettings.FormatTime(61001) == "61001";
                bool fmtEvent = false;
                Action timeHandler = delegate { fmtEvent = true; };
                GlobalSettings.TimeFormatChanged += timeHandler;
                GlobalSettings.TimeFormat = TimeDisplayFormat.Clock;
                GlobalSettings.TimeFormatChanged -= timeHandler;
                fmtOk = fmtOk && fmtEvent && GlobalSettings.FormatTime(61001) == "01:01.001";
                Check("settings: the time format is API-only (settings.ini, no menu item)",
                      fmtOk, "fmt=" + GlobalSettings.TimeFormat + " t=" + GlobalSettings.FormatTime(61001) +
                      " event=" + fmtEvent);

                // T26 接线：谱面视图空格入口存在；图案视图不拦截（控件内部行为由 B 的用例覆盖）
                MethodInfo spaceKey = typeof(MainForm).GetMethod("HandleBeatmapSpaceKey", priv);
                switchView.Invoke(mf, new object[] { viewPattern });
                Application.DoEvents();
                bool patternBlocked = spaceKey != null && !(bool)spaceKey.Invoke(mf, null);
                switchView.Invoke(mf, new object[] { viewBeatmap });
                Application.DoEvents();
                Check("settings: the space-key hook exists and is gated to the beatmap view",
                      patternBlocked, "spaceKey=" + (spaceKey != null));

                // 统一设置文件：六项都写进同一个 settings.ini；重新 Load（等价重启）仍保留
                GlobalSettings.KeepPitchOnSpeed = false;
                GlobalSettings.UndoLimit = 30;
                GlobalSettings.VolumePercent = 55;
                GlobalSettings.TimeFormat = TimeDisplayFormat.Milliseconds;
                GlobalSettings.SpecialBeatDivision = true;
                GlobalSettings.TargetFrameRate = 120;
                GlobalSettings.Load();
                Check("settings: all six values survive a reload",
                      !GlobalSettings.KeepPitchOnSpeed && GlobalSettings.UndoLimit == 30 &&
                      GlobalSettings.VolumePercent == 55 &&
                      GlobalSettings.TimeFormat == TimeDisplayFormat.Milliseconds &&
                      GlobalSettings.SpecialBeatDivision &&
                      GlobalSettings.TargetFrameRate == 120,
                      "keep=" + GlobalSettings.KeepPitchOnSpeed + " undo=" + GlobalSettings.UndoLimit +
                      " vol=" + GlobalSettings.VolumePercent + " fmt=" + GlobalSettings.TimeFormat +
                      " special=" + GlobalSettings.SpecialBeatDivision +
                      " fps=" + GlobalSettings.TargetFrameRate);

                string setPath = GlobalSettings.SettingsPath();
                string setText = System.IO.File.Exists(setPath)
                    ? System.IO.File.ReadAllText(setPath, System.Text.Encoding.UTF8) : "";
                Check("settings: one settings.ini holds all items",
                      setText.IndexOf("keeppitch=0", StringComparison.Ordinal) >= 0 &&
                      setText.IndexOf("undolimit=30", StringComparison.Ordinal) >= 0 &&
                      setText.IndexOf("volume=55", StringComparison.Ordinal) >= 0 &&
                      setText.IndexOf("timeformat=ms", StringComparison.Ordinal) >= 0 &&
                      setText.IndexOf("specialdivision=1", StringComparison.Ordinal) >= 0 &&
                      setText.IndexOf("targetfps=120", StringComparison.Ordinal) >= 0,
                      setText.Replace("\r", " ").Replace("\n", " "));

                // 还原默认值并清理设置文件，避免影响后续用例/其它窗体
                GlobalSettings.KeepPitchOnSpeed = true;
                GlobalSettings.UndoLimit = GlobalSettings.UndoLimitDefault;
                GlobalSettings.VolumePercent = GlobalSettings.VolumeDefault;
                GlobalSettings.TimeFormat = TimeDisplayFormat.Clock;
                GlobalSettings.SpecialBeatDivision = false;
                GlobalSettings.TargetFrameRate = GlobalSettings.TargetFrameRateDefault;
                try { System.IO.File.Delete(setPath); } catch { }

                // ---- T35：谱面级状态（细分/位置/倍速/缩放）Capture/Apply、切页签保留、保存写入 .svproj ----
                if (System.IO.File.Exists(osuSample))
                {
                    MethodInfo loadBeat2 = typeof(MainForm).GetMethod("LoadBeatmapFile",
                        BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                    MethodInfo captureBeatState = typeof(MainForm).GetMethod("CaptureActiveBeatmapStateToDoc", priv);
                    BeatmapPreview pv2 = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    string dir35 = Store.Dir();
                    string chartA = System.IO.Path.Combine(dir35, "t35_a.osu");
                    string chartB = System.IO.Path.Combine(dir35, "t35_b.osu");
                    System.IO.File.Copy(osuSample, chartA, true);
                    System.IO.File.Copy(osuSample, chartB, true);

                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    newBeatTab.Invoke(mf, null);
                    Application.DoEvents();
                    loadBeat2.Invoke(mf, new object[] { chartA });
                    Application.DoEvents();
                    int idxA = (int)Field(mf, "_beatmapTabActive", priv);

                    BeatmapPreviewState stA = new BeatmapPreviewState();
                    stA.PositionMs = 1500;
                    stA.PlaybackSpeed = 0.7;
                    stA.BeatDivisor = 6;
                    stA.ZoomSpanMs = 3000;
                    pv2.ApplyState(stA);
                    Application.DoEvents();
                    captureBeatState.Invoke(mf, null);
                    double spanA = BeatmapZoom.SnapSpan(3000);

                    Doc d35 = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                    BeatmapDoc bmA = null;
                    foreach (BeatmapDoc cand in d35.Beatmaps)
                        if (string.Equals(cand.ChartPath, chartA, StringComparison.OrdinalIgnoreCase)) { bmA = cand; break; }
                    Check("beatmap state: capture writes subdivision/position/speed/zoom into the doc (T35)",
                          bmA != null && bmA.BeatDivisor == 6 && bmA.PositionMs == 1500 &&
                          Math.Abs(bmA.PlaybackSpeed - 0.7) < 1e-6 && Math.Abs(bmA.ZoomSpanMs - spanA) < 0.5,
                          bmA == null ? "no doc" : ("sub=" + bmA.BeatDivisor + " pos=" + bmA.PositionMs +
                          " speed=" + bmA.PlaybackSpeed + " span=" + bmA.ZoomSpanMs));

                    string proj35 = System.IO.Path.Combine(dir35, "t35_state.svproj");
                    ProjectFile.Save(d35, proj35);
                    string projText = System.IO.File.ReadAllText(proj35, System.Text.Encoding.UTF8);
                    Doc re35 = ProjectFile.Load(proj35);
                    BeatmapDoc bmR = null;
                    foreach (BeatmapDoc cand in re35.Beatmaps)
                        if (string.Equals(cand.ChartPath, chartA, StringComparison.OrdinalIgnoreCase)) { bmR = cand; break; }
                    Check("beatmap state: saving the project writes bmpsub/bmppos/bmpspeed (T35)",
                          projText.IndexOf("bmpsub=", StringComparison.Ordinal) >= 0 &&
                          projText.IndexOf("bmppos=", StringComparison.Ordinal) >= 0 &&
                          projText.IndexOf("bmpspeed=", StringComparison.Ordinal) >= 0 &&
                          bmR != null && bmR.BeatDivisor == 6 && bmR.PositionMs == 1500 &&
                          Math.Abs(bmR.PlaybackSpeed - 0.7) < 1e-6 && Math.Abs(bmR.ZoomSpanMs - spanA) < 0.5,
                          bmR == null ? "reload missing" : ("keys=" +
                          (projText.IndexOf("bmpsub=", StringComparison.Ordinal) >= 0) + "/" +
                          (projText.IndexOf("bmppos=", StringComparison.Ordinal) >= 0) + "/" +
                          (projText.IndexOf("bmpspeed=", StringComparison.Ordinal) >= 0) +
                          " sub=" + bmR.BeatDivisor + " pos=" + bmR.PositionMs + " speed=" + bmR.PlaybackSpeed));

                    // 谱面1 → 谱面2 → 谱面1：各自状态保留（v6 §4.2 切页签不丢）
                    newBeatTab.Invoke(mf, null);
                    Application.DoEvents();
                    loadBeat2.Invoke(mf, new object[] { chartB });
                    Application.DoEvents();
                    BeatmapPreviewState stB = new BeatmapPreviewState();
                    stB.PositionMs = 2000;
                    stB.PlaybackSpeed = 0.5;
                    stB.BeatDivisor = 8;
                    stB.ZoomSpanMs = 4000;
                    pv2.ApplyState(stB);
                    Application.DoEvents();
                    double spanB = BeatmapZoom.SnapSpan(4000);
                    captureBeatState.Invoke(mf, null);

                    switchBeatTab.Invoke(mf, new object[] { idxA });
                    Application.DoEvents();
                    BeatmapPreviewState backA = pv2.CaptureState();
                    switchBeatTab.Invoke(mf, new object[] { idxA + 1 });
                    Application.DoEvents();
                    BeatmapPreviewState backB = pv2.CaptureState();
                    Check("beatmap state: chart1 -> chart2 -> chart1 keeps each state (T35)",
                          Math.Abs(backA.PositionMs - 1500) <= 2 &&
                          Math.Abs(backA.PlaybackSpeed - 0.7) < 1e-6 && backA.BeatDivisor == 6 &&
                          Math.Abs(backA.ZoomSpanMs - spanA) < 0.5 &&
                          Math.Abs(backB.PositionMs - 2000) <= 2 &&
                          Math.Abs(backB.PlaybackSpeed - 0.5) < 1e-6 && backB.BeatDivisor == 8 &&
                          Math.Abs(backB.ZoomSpanMs - spanB) < 0.5,
                          "A=" + backA.PositionMs + "/" + backA.PlaybackSpeed + "/" + backA.BeatDivisor +
                          "/" + backA.ZoomSpanMs + " B=" + backB.PositionMs + "/" + backB.PlaybackSpeed +
                          "/" + backB.BeatDivisor + "/" + backB.ZoomSpanMs);

                    // 切项目：各项目按 ChartPath 各自记状态（切到新项目回默认，切回旧项目保留）
                    MethodInfo switchDoc35 = typeof(MainForm).GetMethod("SwitchDoc", priv);
                    MethodInfo makeDoc35 = typeof(MainForm).GetMethod("MakeDoc", priv);
                    if (switchDoc35 != null && makeDoc35 != null)
                    {
                        Doc dNew = (Doc)makeDoc35.Invoke(mf, null);
                        List<Doc> liveDocs = (List<Doc>)Field(mf, "_docs", priv);
                        liveDocs.Add(dNew);
                        typeof(MainForm).GetMethod("RefreshDocTabs", priv).Invoke(mf, null);
                        Application.DoEvents();
                        switchDoc35.Invoke(mf, new object[] { liveDocs.Count - 1 });
                        Application.DoEvents();
                        BeatmapPreviewState inNew = pv2.CaptureState();
                        switchDoc35.Invoke(mf, new object[] { liveDocs.Count - 2 });
                        Application.DoEvents();
                        BeatmapPreviewState inOld = pv2.CaptureState();
                        Check("beatmap state: switching projects keeps the active chart state per project (T35)",
                              inNew.BeatDivisor == BeatmapDoc.DefaultBeatDivisor &&
                              inNew.PositionMs == BeatmapDoc.DefaultPositionMs &&
                              Math.Abs(inOld.PositionMs - 2000) <= 2 &&
                              inOld.BeatDivisor == 8 &&
                              Math.Abs(inOld.PlaybackSpeed - 0.5) < 1e-6,
                              "new=" + inNew.PositionMs + "/" + inNew.BeatDivisor + "/" + inNew.PlaybackSpeed +
                              " old=" + inOld.PositionMs + "/" + inOld.BeatDivisor + "/" + inOld.PlaybackSpeed);
                    }
                }
                else
                {
                    Console.WriteLine("SKIP  beatmap state: sample_4k.osu not found (" + osuSample + ")");
                }

                // ---- T57：左侧「谱面控件」栏（框架 + 文件选项 + 预览效果谱面级状态）----
                {
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    SidebarHost side = (SidebarHost)Field(mf, "_chartSidebar", priv);
                    SidebarChild fileC = (SidebarChild)Field(mf, "_fileOptionsChild", priv);
                    SidebarChild fxChild = (SidebarChild)Field(mf, "_previewEffectsChild", priv);
                    SidebarChild tempoC = (SidebarChild)Field(mf, "_tempoChild", priv);
                    CheckBox[] fxChecks = (CheckBox[])Field(mf, "_previewChecks", priv);
                    TrackBar[] fxBars = (TrackBar[])Field(mf, "_previewSliders", priv);
                    BeatmapPreview pvFx = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    bool rowsOk = side != null && fileC != null && fxChild != null && tempoC != null &&
                                  fxChecks != null && fxChecks.Length == 4 && fxBars != null && fxBars.Length == 4;
                    Check("sidebar: three children (文件选项, 预览效果, 变速设置) with collapse arrows (T57/T94)",
                          rowsOk && side.Items.Count == 3 && side.Items[0] == fileC && side.Items[1] == fxChild &&
                          side.Items[2] == tempoC &&
                          fxChild.TitleLabel.Text == "预览效果" && tempoC.TitleLabel.Text == "变速设置" &&
                          fileC.ArrowLabel.Text == "∨" && fxChild.ArrowLabel.Text == "∨" &&
                          tempoC.ArrowLabel.Text == "∨" &&
                          fxChecks[0].Text == "note和面头" && fxBars[0].Minimum == 0 && fxBars[0].Value == 100,
                          rowsOk ? ("n=" + side.Items.Count + " t0=" + fileC.TitleLabel.Text +
                                    " t1=" + fxChild.TitleLabel.Text + " t2=" + tempoC.TitleLabel.Text) : "missing");

                    bool collapse = false;
                    if (rowsOk)
                    {
                        WaitSidebarAnimation(side);
                        int full = fxChild.Height;
                        fxChild.ToggleCollapsed();
                        WaitSidebarAnimation(side);
                        collapse = fxChild.Collapsed && fxChild.ArrowLabel.Text == ">" &&
                                   fxChild.Height < full && !fxBars[0].Visible;
                        fxChild.ToggleCollapsed();
                        WaitSidebarAnimation(side);
                        collapse = collapse && !fxChild.Collapsed && fxChild.Height == full;
                    }
                    Check("sidebar: title click collapses (>) and expands (∨) a child (T57)",
                          collapse, "collapse=" + collapse);

                    bool resizeOk = false;
                    if (rowsOk)
                    {
                        int old = fxChild.Height;
                        int oldTempo = tempoC.Height;
                        DragSidebarBoundary(fxChild, -Ui.S(18));
                        resizeOk = fxChild.Height == old - Ui.S(18) && tempoC.Height == oldTempo + Ui.S(18)
                            && fxChild.ScrollBar.Visible;
                        DragSidebarBoundary(fxChild, old - fxChild.Height);
                    }
                    Check("sidebar: child resizes and keeps a persistent scrollbar (T57)",
                          resizeOk, "resize=" + resizeOk);
                    if (rowsOk) CheckSidebarBoundaryCases(mf, side);

                    bool reorderOk = false;
                    if (rowsOk)
                    {
                        string before = string.Join(",", side.OrderKeys);
                        MethodInfo reorderByMouse = typeof(SidebarHost).GetMethod("ReorderByMouse", priv);
                        if (reorderByMouse != null)
                        {
                            reorderByMouse.Invoke(side, new object[] { fxChild, 0 });   // 模拟把“预览效果”拖到最上
                            Application.DoEvents();
                        }
                        reorderOk = string.Join(",", side.OrderKeys) == "effects,file,tempo" && side.Items[0] == fxChild;
                        side.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                        reorderOk = reorderOk && string.Join(",", side.OrderKeys) == before;
                    }
                    Check("sidebar: child order can be changed by the handle and restored (T57)",
                          reorderOk, "reorder=" + reorderOk);

                    bool aligned = false, slid = false, chartLevel = false;
                    if (rowsOk)
                    {
                        int rightEdge = fxChild.ContentWidth - Ui.S(2);
                        aligned = Math.Abs(fxBars[3].Right - rightEdge) <= 2;
                        fxBars[2].Value = 35;   // 面尾半透明
                        Application.DoEvents();
                        slid = Math.Abs(pvFx.HoldTailsOpacity - 0.35) < 1e-6;
                        fxChecks[1].Checked = false;   // 面身隐藏
                        Application.DoEvents();
                        slid = slid && !pvFx.HoldBodiesVisible && !fxBars[1].Visible;
                        Doc cur57 = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                        string path57 = (string)typeof(MainForm).GetProperty("CurrentBeatmapTabPath", priv).GetValue(mf, null);
                        BeatmapDoc bm57 = null;
                        if (!string.IsNullOrEmpty(path57))
                            foreach (BeatmapDoc cand in cur57.Beatmaps)
                                if (string.Equals(cand.ChartPath, path57, StringComparison.OrdinalIgnoreCase)) { bm57 = cand; break; }
                        chartLevel = bm57 != null && bm57.ControlLayout.StartsWith("A1;", StringComparison.Ordinal) &&
                                     bm57.ControlLayout.IndexOf("layers=", StringComparison.Ordinal) >= 0 &&
                                     bm57.ControlLayout.IndexOf(":100", StringComparison.Ordinal) >= 0;
                    }
                    Check("preview effects: chart-level layers apply live and persist into the doc (T57)",
                          aligned && slid && chartLevel,
                          "aligned=" + aligned + " slid=" + slid + " doc=" + chartLevel);

                    bool keep = false;
                    if (rowsOk)
                    {
                        int oldIdx = (int)Field(mf, "_beatmapTabActive", priv);
                        newBeatTab.Invoke(mf, null);   // 空白页签 = 默认布局
                        Application.DoEvents();
                        bool blankDefault = fileC.TitleLabel.Text == "文件选项" || fxChecks[1].Checked;
                        switchBeatTab.Invoke(mf, new object[] { oldIdx });
                        Application.DoEvents();
                        keep = blankDefault && !fxChecks[1].Checked && fxBars[2].Value == 35 &&
                               !pvFx.HoldBodiesVisible && Math.Abs(pvFx.HoldTailsOpacity - 0.35) < 1e-6;
                    }
                    Check("sidebar: layout/layer state survives a tab round-trip (chart-level, T57)",
                          keep, "keep=" + keep);

                    bool noNewTab = false;
                    if (System.IO.File.Exists(osuSample) && beatTabs != null)
                    {
                        MethodInfo load57 = typeof(MainForm).GetMethod("LoadBeatmapFile",
                            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        int tabsBefore = beatTabs.Names.Count;
                        string copy57 = System.IO.Path.Combine(Store.Dir(), "t57_other.osu");
                        System.IO.File.Copy(osuSample, copy57, true);
                        load57.Invoke(mf, new object[] { copy57 });
                        Application.DoEvents();
                        noNewTab = beatTabs.Names.Count == tabsBefore && pvFx.HasBeatmap &&
                                   fileC.TitleLabel.Text.IndexOf("t57_other", StringComparison.OrdinalIgnoreCase) >= 0;
                    }
                    Check("file options: loading a file stays in the current tab (no new tab) (T57)",
                          noNewTab, "noNewTab=" + noNewTab);

                    // 同目录其它 .osu 列在子标题下方，缩进一个全角字符，双击进入替换确认。
                    bool fileListOk = false;
                    if (System.IO.File.Exists(osuSample) && fileC != null)
                    {
                        MethodInfo load57b = typeof(MainForm).GetMethod("LoadBeatmapFile",
                            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
                        string dir57 = System.IO.Path.Combine(Store.Dir(), "t57_dir");
                        System.IO.Directory.CreateDirectory(dir57);
                        string a57 = System.IO.Path.Combine(dir57, "t57_a.osu");
                        string b57 = System.IO.Path.Combine(dir57, "t57_b.osu");
                        System.IO.File.Copy(osuSample, a57, true);
                        System.IO.File.Copy(osuSample, b57, true);
                        load57b.Invoke(mf, new object[] { a57 });
                        Application.DoEvents();
                        List<Label> fileRows = (List<Label>)Field(mf, "_fileLabels", priv);
                        Label subHeader = (Label)Field(mf, "_fileListHeader", priv);
                        fileListOk = fileRows != null && fileRows.Count == 1 &&
                                     fileRows[0].Text == "t57_b" && subHeader != null && subHeader.Visible &&
                                     fileRows[0].Left > subHeader.Left &&
                                     fileRows[0].Left - subHeader.Left == Ui.S(13) &&   // 一个全角字符缩进
                                     fileRows[0].Width < fileC.ContentWidth;
                    }
                    Check("file options: sibling .osu rows are listed under a sub-header with one full-width indent (T57)",
                          fileListOk, "fileList=" + fileListOk);

                    // 还原默认层状态
                    if (rowsOk)
                    {
                        fxChecks[1].Checked = true;
                        fxBars[2].Value = 100;
                        fxBars[3].Value = 100;
                        Application.DoEvents();
                    }
                }

                // ---- T123：预览效果第 5 子项「note线」（默认关闭/即时生效/谱面级持久化/旧项目兼容）----
                {
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    CheckBox nl123 = (CheckBox)Field(mf, "_noteLinesCheck", priv);
                    CheckBox[] checks123 = (CheckBox[])Field(mf, "_previewChecks", priv);
                    TrackBar[] bars123 = (TrackBar[])Field(mf, "_previewSliders", priv);
                    BeatmapPreview pv123 = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    SidebarChild fx123 = (SidebarChild)Field(mf, "_previewEffectsChild", priv);
                    bool defOk = nl123 != null && checks123 != null && bars123 != null && pv123 != null &&
                                 nl123.Text == "note线" && nl123.Font.Size == Ui.SmallFont.Size &&
                                 !nl123.Checked && !pv123.NoteLinesVisible &&
                                 nl123.Enabled &&   // T134 P0：有谱面时父项默认可点击（不能绑自身 Checked）
                                 checks123.Length == 4 && bars123.Length == 4 &&
                                 nl123.Top > checks123[3].Bottom - 1;   // 位于 4 层之后（第 5 行）
                    Check("preview effects: note-line is the 5th row after the 4 layers, unchecked by default (T123)",
                          defOk, "nl=" + (nl123 == null ? "null" : nl123.Text + "/" + nl123.Checked) +
                          " top=" + (nl123 == null ? -1 : nl123.Top) + " last=" + (checks123 == null ? -1 : checks123[3].Bottom));

                    bool toggleOk = false, independentOk = false, persistOk = false, defaultOff = false, restoreOk = false;
                    if (defOk)
                    {
                        bool c0 = checks123[0].Checked, c1 = checks123[1].Checked, c2 = checks123[2].Checked, c3 = checks123[3].Checked;
                        int b0 = bars123[0].Value, b1 = bars123[1].Value, b2 = bars123[2].Value, b3 = bars123[3].Value;
                        nl123.Checked = true;
                        Application.DoEvents();
                        toggleOk = pv123.NoteLinesVisible && nl123.Checked;
                        independentOk = checks123[0].Checked == c0 && checks123[1].Checked == c1 &&
                                        checks123[2].Checked == c2 && checks123[3].Checked == c3 &&
                                        bars123[0].Value == b0 && bars123[1].Value == b1 &&
                                        bars123[2].Value == b2 && bars123[3].Value == b3;

                        // 谱面级持久化：切换后立即写入当前谱面 doc 的 ControlLayout
                        // note线打开，面尾线、左右SV和平均速度偏差保留默认值。
                        BeatmapDoc bm123 = null;
                        Doc cur123 = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                        string path123 = (string)typeof(MainForm).GetProperty("CurrentBeatmapTabPath", priv).GetValue(mf, null);
                        if (!string.IsNullOrEmpty(path123))
                            foreach (BeatmapDoc cand in cur123.Beatmaps)
                                if (string.Equals(cand.ChartPath, path123, StringComparison.OrdinalIgnoreCase)) { bm123 = cand; break; }
                        persistOk = bm123 != null && bm123.ControlLayout.StartsWith("A1;", StringComparison.Ordinal) &&
                                    bm123.ControlLayout.IndexOf("layers=", StringComparison.Ordinal) >= 0 &&
                                    bm123.ControlLayout.EndsWith(",1:100,0:100,1:100,1:100,0:100,1:100,0:100,1:100,0:100,0:100,0:0", StringComparison.Ordinal);

                        MethodInfo apply123 = typeof(MainForm).GetMethod("ApplyChartSidebarLayout", priv);
                        apply123.Invoke(mf, new object[] { "" });
                        Application.DoEvents();
                        defaultOff = !nl123.Checked && !pv123.NoteLinesVisible;

                        // 保存的布局重新应用 → 恢复勾选
                        if (bm123 != null)
                            apply123.Invoke(mf, new object[] { bm123.ControlLayout });
                        Application.DoEvents();
                        restoreOk = nl123.Checked && pv123.NoteLinesVisible;

                        // 切页签往返：新空白页签默认关，切回原页签恢复勾选（谱面级持久化）
                        bool tabOk = false;
                        if (restoreOk && newBeatTab != null && switchBeatTab != null)
                        {
                            int oldIdx123 = (int)Field(mf, "_beatmapTabActive", priv);
                            newBeatTab.Invoke(mf, null);
                            Application.DoEvents();
                            bool blankOff = !nl123.Checked && !pv123.NoteLinesVisible;
                            switchBeatTab.Invoke(mf, new object[] { oldIdx123 });
                            Application.DoEvents();
                            tabOk = blankOff && nl123.Checked && pv123.NoteLinesVisible;
                        }
                        restoreOk = restoreOk && tabOk;
                        nl123.Checked = false;
                        Application.DoEvents();
                    }
                    Check("preview effects: note-line toggles live, is chart-level and independent of the 4 layers (T123)",
                          toggleOk && independentOk && persistOk, "toggle=" + toggleOk + " indep=" + independentOk + " persist=" + persistOk);
                    Check("preview effects: note-line defaults off and restores its saved chart state (T123)",
                          defaultOff && restoreOk, "defaultOff=" + defaultOff + " restore=" + restoreOk);

                    // T123：低分辨率侧栏宽度自适应（纯计算 + 实际窗口一致）
                    int[] clients123 = { 1090, 1280, 1440, 1600, 1900, 2240, 2560, 3840 };
                    bool widthFormulaOk = true;
                    string widthDetail = "";
                    for (int i = 0; i < clients123.Length; i++)
                    {
                        int cw = clients123[i];
                        int sw = MainForm.ComputeChartSidebarWidth(cw);
                        int minWant = Ui.S(170), maxWant = Ui.S(380);
                        bool good = sw >= minWant && sw <= maxWant && sw <= (int)Math.Round(cw * 0.28) + 1;
                        widthFormulaOk = widthFormulaOk && good;
                        widthDetail += cw + "->" + sw + ";";
                    }
                    float oldScale123 = Ui.Scale;
                    bool scaledOk = false;
                    try
                    {
                        Ui.Scale = 1.75f;
                        int w1080 = MainForm.ComputeChartSidebarWidth(1907);   // 1080p@175 可用客户宽
                        int w4k = MainForm.ComputeChartSidebarWidth(3840);     // 4K@175
                        scaledOk = w1080 >= Ui.S(170) && w1080 <= Ui.S(380) && w4k >= w1080 &&
                                   w4k <= Ui.S(380) && w4k >= 441;   // 不小于旧双缩放宽度，4K 不回退
                    }
                    finally { Ui.Scale = oldScale123; }
                    Panel host123 = (Panel)Field(mf, "_beatmapHost", priv);
                    SidebarHost side123 = (SidebarHost)Field(mf, "_chartSidebar", priv);
                    int hostW123 = host123 == null ? 0 : host123.ClientSize.Width;
                    int actualW123 = side123 == null || side123.Parent == null ? -1 : side123.Parent.Width;
                    bool actualOk = hostW123 > 0 && actualW123 > 0 &&
                                    actualW123 == MainForm.ComputeChartSidebarWidth(hostW123) &&
                                    actualW123 >= Ui.S(170) && actualW123 > 144;   // 不再是被 double-scale 的固定 144
                    Check("sidebar: adaptive width formula (min/ratio/cap, 1080p–4K; 175% no regression) (T123)",
                          widthFormulaOk && scaledOk && actualOk,
                          widthDetail + " scaled=" + scaledOk + " actual=" + actualW123 + "/host=" + hostW123);
                }

                // ---- T129/R-0270：note线不透明度 + 面尾线附属项（默认关/灰化/恢复/6对持久化/旧格式迁移）----
                {
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    CheckBox nl129 = (CheckBox)Field(mf, "_noteLinesCheck", priv);
                    TrackBar nls129 = (TrackBar)Field(mf, "_noteLinesOpacitySlider", priv);
                    CheckBox tl129 = (CheckBox)Field(mf, "_noteTailLinesCheck", priv);
                    TrackBar tls129 = (TrackBar)Field(mf, "_noteTailLinesOpacitySlider", priv);
                    BeatmapPreview pv129 = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    SidebarChild fx129 = (SidebarChild)Field(mf, "_previewEffectsChild", priv);
                    bool defOk = nl129 != null && nls129 != null && tl129 != null && tls129 != null && pv129 != null &&
                                 nl129.Text == "note线" && tl129.Text == "面尾线" &&
                                 nl129.Font.Size == Ui.SmallFont.Size && tl129.Font.Size == Ui.SmallFont.Size &&
                                 !nl129.Checked && nls129.Value == 100 && !nls129.Visible &&
                                 // T134 P0：父项只受 hasChart 门控（有谱面默认可点击）；子项才随父灰化
                                 nl129.Enabled && !tl129.Enabled && tl129.ForeColor != Ui.Text &&
                                 !tl129.Checked && tls129.Value == 100 && !tls129.Visible &&
                                 // T134/T135：6 行内容完整（不裁剪第6行；高度可拖低，内容高由 Rows 保证）
                                 fx129 != null &&
                                 fx129.Rows.Height >= GlobalSettings.PreviewEffectCount * Ui.S(26) + Ui.S(2) &&
                                 tl129.Bottom <= fx129.Rows.Height &&
                                 Math.Abs(pv129.NoteLinesOpacity - 1.0) < 1e-9 &&
                                 !pv129.NoteTailLinesVisible && Math.Abs(pv129.NoteTailLinesOpacity - 1.0) < 1e-9 &&
                                 tl129.Top > nl129.Top && tl129.Left > nl129.Left;   // 第6行/缩进
                    Check("preview effects: note-line opacity slider + tail child defaults (unchecked/gray) (T129)",
                          defOk, "nl=" + (nl129 == null ? "null" : nl129.Checked + "/" + nl129.Top) +
                          " tl=" + (tl129 == null ? "null" : tl129.Checked + "/" + tl129.Top + "/en=" + tl129.Enabled) +
                          " pv=" + (pv129 == null ? "null" : pv129.NoteLinesOpacity + "/" + pv129.NoteTailLinesOpacity));

                    bool linkOk = false, opacityOk = false, grayOk = false, restoreOk = false;
                    if (defOk)
                    {
                        nl129.Checked = true;
                        Application.DoEvents();
                        linkOk = nls129.Visible && tl129.Enabled && !tls129.Visible;   // 父开：子行可改；子未勾选→滑块隐藏
                        nls129.Value = 50;
                        Application.DoEvents();
                        opacityOk = Math.Abs(pv129.NoteLinesOpacity - 0.5) < 1e-9;
                        tl129.Checked = true;
                        Application.DoEvents();
                        tls129.Value = 40;
                        Application.DoEvents();
                        opacityOk = opacityOk && Math.Abs(pv129.NoteTailLinesOpacity - 0.4) < 1e-9 && pv129.NoteTailLinesVisible;
                        linkOk = linkOk && tls129.Visible;

                        nl129.Checked = false;   // 父关：灰化不可改、预览不显示；子状态保留
                        Application.DoEvents();
                        grayOk = !tl129.Enabled && tl129.ForeColor != Ui.Text && !tls129.Enabled && tls129.Visible &&
                                 tl129.Checked && !pv129.NoteLinesVisible && pv129.NoteTailLinesVisible;
                        nl129.Checked = true;    // 父恢复：子状态/透明度原样生效
                        Application.DoEvents();
                        restoreOk = tl129.Enabled && tls129.Enabled && tls129.Visible && tl129.Checked &&
                                    Math.Abs(tls129.Value - 40) <= 1 &&
                                    Math.Abs(pv129.NoteLinesOpacity - 0.5) < 1e-9 &&
                                    Math.Abs(pv129.NoteTailLinesOpacity - 0.4) < 1e-9 && pv129.NoteTailLinesVisible;
                    }
                    Check("preview effects: note-line opacity + tail child link/gray/restore (T129)",
                          linkOk && opacityOk && grayOk && restoreOk,
                          "link=" + linkOk + " op=" + opacityOk + " gray=" + grayOk + " restore=" + restoreOk);

                    bool persisted = false, zeroOpacity = false, defaults = false, tabRound = false;
                    BeatmapDoc bm129 = null;
                    Doc cur129 = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                    string path129 = (string)typeof(MainForm).GetProperty("CurrentBeatmapTabPath", priv).GetValue(mf, null);
                    if (!string.IsNullOrEmpty(path129))
                        foreach (BeatmapDoc cand in cur129.Beatmaps)
                            if (string.Equals(cand.ChartPath, path129, StringComparison.OrdinalIgnoreCase)) { bm129 = cand; break; }
                    string saved129 = bm129 == null ? null : bm129.ControlLayout;
                    MethodInfo apply129 = typeof(MainForm).GetMethod("ApplyChartSidebarLayout", priv);
                    if (defOk && saved129 != null)
                    {
                        // note on/50、tail on/40，左右 SV 和全谱轨默认开启。
                        persisted = saved129.EndsWith(",1:50,1:40,1:100,1:100,0:100,1:100,0:100,1:100,0:100,0:100,0:0", StringComparison.Ordinal);

                        apply129.Invoke(mf, new object[] { saved129.Replace(",1:50,1:40,", ",1:0,1:0,") });
                        Application.DoEvents();
                        zeroOpacity = nl129.Checked && nls129.Value == 0 && tl129.Checked && tls129.Value == 0 &&
                                      pv129.NoteLinesOpacity == 0 && pv129.NoteTailLinesOpacity == 0;

                        apply129.Invoke(mf, new object[] { "" });
                        Application.DoEvents();
                        defaults = !nl129.Checked && nls129.Value == 100 && !tl129.Checked && tls129.Value == 100 &&
                                   !pv129.NoteLinesVisible && !pv129.NoteTailLinesVisible;

                        // 恢复保存布局，再切页签往返（新空白页签无谱面→全部禁用；切回恢复 note/tail 状态）
                        apply129.Invoke(mf, new object[] { saved129 });
                        Application.DoEvents();
                        int oldIdx129 = (int)Field(mf, "_beatmapTabActive", priv);
                        newBeatTab.Invoke(mf, null);
                        Application.DoEvents();
                        bool blankOff = !nl129.Checked && !tl129.Checked && !nl129.Enabled && !tl129.Enabled &&
                                        !nls129.Enabled && !tls129.Enabled && !pv129.NoteTailLinesVisible;
                        switchBeatTab.Invoke(mf, new object[] { oldIdx129 });
                        Application.DoEvents();
                        tabRound = blankOff && nl129.Checked && tl129.Checked &&
                                   nls129.Value == 50 && tls129.Value == 40 && pv129.NoteTailLinesVisible;
                    }
                    Check("preview effects: opacity persistence, default state and tab restore (T129)",
                          persisted && zeroOpacity && defaults && tabRound,
                          "saved=" + persisted + " zero=" + zeroOpacity + " defaults=" + defaults + " tab=" + tabRound);

                    // 还原默认状态，避免影响后续 T62 用例
                    if (defOk)
                    {
                        nl129.Checked = false;
                        tl129.Checked = false;
                        nls129.Value = 100;
                        tls129.Value = 100;
                        Application.DoEvents();
                    }
                }

                // ---- T135/R-0275：面身/面尾子项缩进+父灰化；高度可拖低+滚轮；拖动实时跟随；settings.ini 即时写 ----
                {
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    SidebarHost side135 = (SidebarHost)Field(mf, "_chartSidebar", priv);
                    SidebarChild file135 = (SidebarChild)Field(mf, "_fileOptionsChild", priv);
                    SidebarChild fx135 = (SidebarChild)Field(mf, "_previewEffectsChild", priv);
                    SidebarChild tempo135 = (SidebarChild)Field(mf, "_tempoChild", priv);
                    CheckBox[] checks135 = (CheckBox[])Field(mf, "_previewChecks", priv);
                    BeatmapPreview pv135 = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);

                    // 1) 缩进/父灰化：面身(1)/面尾(2) 与面尾线同样式缩进；节拍细分格线仍顶层
                    bool indentOk = checks135 != null && checks135.Length == 4 &&
                                    checks135[1].Left > checks135[0].Left &&
                                    checks135[2].Left > checks135[0].Left &&
                                    checks135[1].Left == checks135[2].Left &&
                                    checks135[3].Left == checks135[0].Left;
                    bool gateOk = false, restoreOk = false;
                    if (indentOk)
                    {
                        bool bodyChecked = checks135[1].Checked;
                        bool tailChecked = checks135[2].Checked;
                        bool notesOld = checks135[0].Checked;
                        checks135[0].Checked = false;
                        Application.DoEvents();
                        gateOk = !checks135[1].Enabled && !checks135[2].Enabled &&
                                 checks135[1].ForeColor != Ui.Text && checks135[2].ForeColor != Ui.Text &&
                                 checks135[1].Checked == bodyChecked && checks135[2].Checked == tailChecked &&
                                 checks135[3].Enabled && pv135.HoldBodiesVisible == bodyChecked &&
                                 pv135.HoldTailsVisible == tailChecked;
                        checks135[0].Checked = true;
                        Application.DoEvents();
                        restoreOk = checks135[1].Enabled && checks135[2].Enabled &&
                                    pv135.HoldBodiesVisible == bodyChecked && pv135.HoldTailsVisible == tailChecked;
                        if (!notesOld) { checks135[0].Checked = false; Application.DoEvents(); }
                    }
                    Check("sidebar: body/tail indented as notes-heads children, grayed+hidden under parent off, restore (T135)",
                          indentOk && gateOk && restoreOk,
                          "indent=" + indentOk + " gate=" + gateOk + " restore=" + restoreOk);

                    // 2) 高度可拖低：内容高保持 6 行；滚动条范围/滚轮/拖动柄状态正确
                    bool scrollOk = false;
                    if (fx135 != null)
                    {
                        side135.SetOrder(new string[] { "file", "effects", "tempo" });
                        int oldH = fx135.Height;
                        DragSidebarBoundary(fx135, Ui.S(100) - oldH);
                        int max = fx135.ScrollBar.Maximum - fx135.ScrollBar.LargeChange + 1;
                        bool baseOk = fx135.ScrollBar.Enabled && fx135.ScrollBar.Visible && max > 0 &&
                                      fx135.Rows.Height >= GlobalSettings.PreviewEffectCount * Ui.S(26);
                        int before = fx135.ScrollBar.Value;
                        fx135.ScrollByWheel(-1);
                        bool wheelDown = fx135.ScrollBar.Value > before;
                        fx135.ScrollByWheel(1);
                        bool wheelBack = fx135.ScrollBar.Value == before;
                        scrollOk = fx135.Height == Ui.S(100) && baseOk && wheelDown && wheelBack;
                        DragSidebarBoundary(fx135, oldH - fx135.Height);
                    }
                    Check("sidebar: preview-effects height can go below content; scrollbar+wheel reveal rows (T135)",
                          scrollOk, "scroll=" + scrollOk);

                    // 3) 拖动调高时相邻控件实时跟随（不等松开/动画）
                    bool liveOk = false;
                    if (side135 != null && file135 != null && fx135 != null && tempo135 != null)
                    {
                        for (int i = 0; i < 80 && side135.AnimRunning; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                        side135.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                        int oldFileH = file135.Height;
                        int topFx = fx135.Top, topTempo = tempo135.Top;
                        int delta = Ui.S(40);
                        file135.BeginResize();
                        file135.ResizeBy(delta);
                        liveOk = Math.Abs(fx135.Top - topFx - delta) <= 1 && tempo135.Top == topTempo
                            && tempo135.Bottom == side135.ClientSize.Height;
                        file135.EndResize();
                        Application.DoEvents();
                        DragSidebarBoundary(file135, oldFileH - file135.Height);
                        Application.DoEvents();
                        for (int i = 0; i < 80 && side135.AnimRunning; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                    }
                    Check("sidebar: neighbors follow live while dragging a child height (T135)",
                          liveOk, "live=" + liveOk);

                    // 4) 排序/高度/折叠即时写 settings.ini；项目文件只存 layers；重启恢复；旧值清洗
                    bool settingsOk = false, docOk = false, reloadOk = false;
                    if (side135 != null && fx135 != null && file135 != null)
                    {
                        side135.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                        side135.ReorderByMouse(fx135, 0);   // 改变顺序 → 立即写 settings.ini
                        Application.DoEvents();
                        string settingsPath = GlobalSettings.SettingsPath();
                        string text = System.IO.File.Exists(settingsPath)
                            ? System.IO.File.ReadAllText(settingsPath, System.Text.Encoding.UTF8) : "";
                        settingsOk = text.IndexOf("chartsidebar=A1;", StringComparison.Ordinal) >= 0 &&
                                     text.IndexOf("order=effects,file,tempo", StringComparison.Ordinal) >= 0;

                        BeatmapDoc bm135 = null;
                        Doc cur135 = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                        string path135 = (string)typeof(MainForm).GetProperty("CurrentBeatmapTabPath", priv).GetValue(mf, null);
                        if (!string.IsNullOrEmpty(path135))
                            foreach (BeatmapDoc cand in cur135.Beatmaps)
                                if (string.Equals(cand.ChartPath, path135, StringComparison.OrdinalIgnoreCase)) { bm135 = cand; break; }
                        docOk = bm135 != null && bm135.ControlLayout.StartsWith("A1;layers=", StringComparison.Ordinal) &&
                                bm135.ControlLayout.IndexOf(";order=", StringComparison.Ordinal) < 0 &&
                                bm135.ControlLayout.IndexOf(";h=", StringComparison.Ordinal) < 0 &&
                                bm135.ControlLayout.IndexOf(";c=", StringComparison.Ordinal) < 0;

                        // 重启恢复：新 MainForm 按 settings.ini 布局初始化
                        using (MainForm mf2 = new MainForm())
                        {
                            SidebarHost side2 = (SidebarHost)Field(mf2, "_chartSidebar", priv);
                            reloadOk = side2 != null &&
                                       string.Join(",", side2.OrderKeys) == "effects,file,tempo";
                        }
                        // 旧/损坏值清洗
                        bool clean = GlobalSettings.SanitizeChartSidebarLayout("A1;order=file") == "A1;order=file" &&
                                     GlobalSettings.SanitizeChartSidebarLayout("bad") == "" &&
                                     GlobalSettings.SanitizeChartSidebarLayout(null) == "";
                        settingsOk = settingsOk && clean;

                        side135.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                        for (int i = 0; i < 80 && side135.AnimRunning; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
                    }
                    Check("sidebar: order/height/collapse persist immediately to settings.ini; project keeps layers only; restart restores (T135)",
                          settingsOk && docOk && reloadOk,
                          "settings=" + settingsOk + " doc=" + docOk + " reload=" + reloadOk);
                }

                {
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    SidebarHost side62 = (SidebarHost)Field(mf, "_chartSidebar", priv);
                    SidebarChild fx62 = (SidebarChild)Field(mf, "_previewEffectsChild", priv);
                    CheckBox[] checks62 = (CheckBox[])Field(mf, "_previewChecks", priv);
                    TrackBar[] bars62 = (TrackBar[])Field(mf, "_previewSliders", priv);
                    Button[] fileBtns62 = (Button[])Field(mf, "_fileButtons", priv);
                    bool btnOk = false, txtOk = false;
                    if (fileBtns62 != null && fileBtns62.Length == 3)
                    {
                        string[] titles = { "刷新note", "刷新sv", "TXT" };
                        btnOk = true;
                        for (int i = 0; i < fileBtns62.Length; i++)
                        {
                            int required = TextRenderer.MeasureText(titles[i], fileBtns62[i].Font).Width + Ui.S(6);
                            btnOk &= fileBtns62[i].Text == titles[i] && fileBtns62[i].Width >= required
                                && fileBtns62[i].Right <= side62.ClientSize.Width + 2;
                            for (int j = 0; j < i; j++)
                                btnOk &= !fileBtns62[i].Bounds.IntersectsWith(fileBtns62[j].Bounds);
                        }
                        txtOk = fileBtns62[2].Visible && fileBtns62[2].Enabled;
                    }
                    Check("file options: 刷新note/刷新sv/TXT fit without overlap (CR-159)",
                          btnOk, "btn=" + btnOk);
                    Check("file options: the TXT button is available for the opened chart (T94)",
                          txtOk, "txt=" + txtOk);

                    bool ellOk = false;
                    if (System.IO.File.Exists(osuSample))
                    {
                        string d62 = System.IO.Path.Combine(Store.Dir(), "t62_dir");
                        System.IO.Directory.CreateDirectory(d62);
                        string cur62 = System.IO.Path.Combine(d62, "t62_current.osu");
                        string long62 = System.IO.Path.Combine(d62, new string('长', 90) + "_tail.osu");
                        System.IO.File.Copy(osuSample, cur62, true);
                        System.IO.File.Copy(osuSample, long62, true);
                        MethodInfo load62 = typeof(MainForm).GetMethod("LoadBeatmapFile", priv);
                        load62.Invoke(mf, new object[] { cur62 });
                        Application.DoEvents();
                        List<Label> rows62 = (List<Label>)Field(mf, "_fileLabels", priv);
                        ellOk = rows62 != null && rows62.Count == 1 &&
                                rows62[0].Text.IndexOf("…", StringComparison.Ordinal) >= 0 &&
                                rows62[0].Text.StartsWith("长", StringComparison.Ordinal) &&
                                rows62[0].Text.EndsWith("tail", StringComparison.Ordinal);
                    }
                    Check("file options: long sibling names omit middle and keep head+tail (T62)",
                          ellOk, "ellipsis=" + ellOk);

                    bool grayOk = false, restoreOk = false;
                    if (checks62 != null && bars62 != null && checks62.Length == 4)
                    {
                        bool oldBodyChecked = checks62[1].Checked;
                        int oldTailAlpha = bars62[2].Value;
                        checks62[0].Checked = false;
                        Application.DoEvents();
                        grayOk = !checks62[1].Enabled && !checks62[2].Enabled &&
                                 !bars62[1].Enabled && !bars62[2].Enabled &&
                                 checks62[1].Checked == oldBodyChecked && bars62[2].Value == oldTailAlpha;
                        checks62[0].Checked = true;
                        Application.DoEvents();
                        restoreOk = checks62[1].Enabled && checks62[2].Enabled &&
                                    bars62[1].Enabled && bars62[2].Enabled &&
                                    checks62[1].Checked == oldBodyChecked && bars62[2].Value == oldTailAlpha;
                    }
                    Check("preview effects: notes off grays+freezes body/tail rows but keeps values (T62)",
                          grayOk && restoreOk, "gray=" + grayOk + " restore=" + restoreOk);

                    bool biOk = false;
                    if (side62 != null && fx62 != null)
                    {
                        side62.ReorderByMouse(fx62, 0);                              // 下→上
                        biOk = string.Join(",", side62.OrderKeys) == "effects,file,tempo";
                        side62.ReorderByMouse(fx62, side62.ClientSize.Height);       // 上→下
                        biOk = biOk && string.Join(",", side62.OrderKeys) == "file,tempo,effects";
                        side62.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                    }
                    Check("sidebar: reorder works both upward and downward (T62)", biOk, "bi=" + biOk);

                    bool dragOk = false, settleOk = false;
                    if (side62 != null && fx62 != null)
                    {
                        SidebarChild file62 = side62.Find("file");
                        SidebarChild tempo62 = side62.Find("tempo");
                        side62.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                        int fileTopBefore = file62 == null ? 0 : file62.Top;

                        // 第一段：下→上（effects 拖到顶），松手后必须精确落定且 Timer 停
                        side62.DebugDragStart(fx62, Ui.S(5));
                        side62.DebugDragMoveTo(Ui.S(4));
                        Application.DoEvents();
                        bool following = side62.IsDragging && fx62.Top < Ui.S(20);
                        for (int i = 0; i < 25; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        bool pushed = file62 == null || file62.Top > fileTopBefore;
                        dragOk = following && pushed;
                        side62.DebugDragEnd();
                        for (int i = 0; i < 50; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        bool upSettled = !side62.IsDragging && !side62.AnimRunning &&
                                         string.Join(",", side62.OrderKeys) == "effects,file,tempo" &&
                                         fx62.Top == 0 &&
                                         (file62 == null || file62.Top == fx62.VisibleHeight + Ui.S(2));

                        // 第二段：上→下（effects 再拖到底，反向），同样要求精确落定/Timer 停
                        side62.DebugDragStart(fx62, Ui.S(5));
                        side62.DebugDragMoveTo(side62.ClientSize.Height - Ui.S(2));
                        for (int i = 0; i < 6; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        side62.DebugDragEnd();
                        for (int i = 0; i < 50; i++) { Application.DoEvents(); System.Threading.Thread.Sleep(20); }
                        bool downSettled = !side62.IsDragging && !side62.AnimRunning &&
                                           string.Join(",", side62.OrderKeys) == "file,tempo,effects" &&
                                           (file62 == null || file62.Top == 0) &&
                                           fx62.Top == (file62 == null || tempo62 == null ? 0 :
                                               file62.VisibleHeight + Ui.S(2) + tempo62.VisibleHeight + Ui.S(2));
                        settleOk = upSettled && downSettled;
                        side62.SetOrder(new string[] { "file", "effects", "tempo" });
                        Application.DoEvents();
                    }
                    Check("sidebar: dragging follows cursor, pushes others and settles exactly both ways (T62)",
                          dragOk && settleOk, "drag=" + dragOk + " settle=" + settleOk);

                    // ---- T73：UI 动画独立 60fps 时钟，完成时长不随播放目标帧率升高而变慢 ----
                    bool clockOk = SidebarHost.AnimIntervalMs == 16 &&
                                   SidebarHost.AnimDurationMs == 170;
                    double t60 = 0, t240 = 0;
                    int ticks = 0;
                    if (side62 != null && fx62 != null)
                    {
                        Func<double> measureCollapse = delegate
                        {
                            fx62.ToggleCollapsed();
                            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                            int guard = 0;
                            while (side62.AnimRunning && sw.ElapsedMilliseconds < 2000 && guard++ < 600)
                            { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
                            double ms60 = sw.ElapsedMilliseconds;
                            ticks = side62.AnimTickCount;
                            fx62.ToggleCollapsed();
                            sw = System.Diagnostics.Stopwatch.StartNew();
                            guard = 0;
                            while (side62.AnimRunning && sw.ElapsedMilliseconds < 2000 && guard++ < 600)
                            { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
                            return ms60;
                        };
                        GlobalSettings.TargetFrameRate = 60;
                        t60 = measureCollapse();
                        GlobalSettings.TargetFrameRate = GlobalSettings.TargetFrameRateDefault;
                        t240 = measureCollapse();
                    }
                    Check("sidebar: UI animation clock is 60fps and finish time does not grow with playback fps (T73)",
                          clockOk && t60 >= 60 && t60 <= 800 && t240 >= 60 && t240 <= 800 &&
                          Math.Abs(t60 - t240) < 220 && ticks >= 2,
                          "interval=" + SidebarHost.AnimIntervalMs + " t60=" + t60 +
                          " t240=" + t240 + " ticks=" + ticks);

                    // ---- T77：60fps 节流仅播放时；暂停不限速；动画期间 UiActivity.Busy；展开布局耗时 ----
                    bool pausedCfg = false, playCfg = false, busyOk = false;
                    double pauseMs = 0, playMs = 0, layoutMs = 0;
                    if (side62 != null && fx62 != null)
                    {
                        Func<bool> origProvider = side62.IsPlayingProvider;
                        Func<double> oneAnim = delegate
                        {
                            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
                            fx62.ToggleCollapsed();
                            bool busyStart = UiActivity.Busy;
                            int guard = 0;
                            while (side62.AnimRunning && sw.ElapsedMilliseconds < 2000 && guard++ < 3000)
                            { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
                            double ms = sw.ElapsedMilliseconds;
                            if (busyStart && !UiActivity.Busy) busyOk = true;
                            // 复原到展开态并等第二段动画结束
                            fx62.ToggleCollapsed();
                            sw = System.Diagnostics.Stopwatch.StartNew();
                            guard = 0;
                            while (side62.AnimRunning && sw.ElapsedMilliseconds < 2000 && guard++ < 3000)
                            { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
                            return ms;
                        };
                        side62.IsPlayingProvider = delegate { return false; };
                        pauseMs = oneAnim();
                        pausedCfg = !side62.PlayingAnimMode &&
                                    side62.CurrentAnimIntervalMs == SidebarHost.AnimPausedIntervalMs &&
                                    side62.CurrentAnimDurationMs == SidebarHost.AnimPausedDurationMs;
                        side62.IsPlayingProvider = delegate { return true; };
                        playMs = oneAnim();
                        playCfg = side62.PlayingAnimMode &&
                                  side62.CurrentAnimIntervalMs == SidebarHost.AnimIntervalMs &&
                                  side62.CurrentAnimDurationMs == SidebarHost.AnimDurationMs;
                        // 展开布局耗时（同步折叠+展开，不含动画收尾）：播放中要求 <100ms 级
                        if (fx62.Collapsed) { fx62.Collapsed = false; Application.DoEvents(); }
                        System.Diagnostics.Stopwatch swL = System.Diagnostics.Stopwatch.StartNew();
                        fx62.Collapsed = true;
                        fx62.Collapsed = false;
                        layoutMs = swL.ElapsedMilliseconds;
                        side62.IsPlayingProvider = origProvider;
                        // 等收起动画自然结束，避免影响后续用例
                        int g = 0;
                        while (side62.AnimRunning && g++ < 400) { Application.DoEvents(); System.Threading.Thread.Sleep(1); }
                    }
                    Check("sidebar: 60fps throttle only while playing; paused animations run faster (T77)",
                          SidebarHost.AnimPausedIntervalMs < SidebarHost.AnimIntervalMs &&
                          SidebarHost.AnimPausedDurationMs < SidebarHost.AnimDurationMs &&
                          pausedCfg && playCfg && pauseMs <= playMs + 120,
                          "pauseCfg=" + pausedCfg + " playCfg=" + playCfg +
                          " pauseMs=" + pauseMs + " playMs=" + playMs);
                    Check("sidebar: expanding while playing lays out quickly (<100ms class) (T77)",
                          layoutMs <= 150, "layoutMs=" + layoutMs);
                    Check("sidebar: UI animation raises/lowers UiActivity.Busy for the playback loop to yield (T77)",
                          busyOk, "busyOk=" + busyOk);

                    // T77 兜底：拖动中捕获丢失（Alt+Tab/失焦）应取消拖动并清 Busy，避免预览一直让路冻结
                    bool cancelOk = false;
                    if (side62 != null && fx62 != null && side62.Find("file") != null)
                    {
                        SidebarChild fileC77 = side62.Find("file");
                        side62.DebugDragStart(fx62, Ui.S(4));
                        bool busyDrag = UiActivity.Busy && side62.IsDragging;
                        side62.DebugCancelDragByCaptureLoss();
                        Application.DoEvents();
                        cancelOk = busyDrag && !side62.IsDragging && !UiActivity.Busy &&
                                   !side62.AnimRunning &&
                                   string.Join(",", side62.OrderKeys) == "file,effects,tempo" &&
                                   fileC77.Top == 0 &&
                                   fx62.Top == fileC77.VisibleHeight + Ui.S(2);
                    }
                    Check("sidebar: losing mouse capture mid-drag clears drag state and Busy (T77)",
                          cancelOk, "cancel=" + cancelOk);
                }

                // ---- T94：TXT 按钮 + 变速设置（基准BPM/选取红线/持久化）----
                {
                    switchView.Invoke(mf, new object[] { viewBeatmap });
                    Application.DoEvents();
                    MethodInfo load94 = typeof(MainForm).GetMethod("LoadBeatmapFile", priv);
                    if (System.IO.File.Exists(osuSample)) { load94.Invoke(mf, new object[] { osuSample }); Application.DoEvents(); }
                    SidebarHost side94 = (SidebarHost)Field(mf, "_chartSidebar", priv);
                    SidebarChild tempo94 = (SidebarChild)Field(mf, "_tempoChild", priv);
                    Label baseLabel94 = (Label)Field(mf, "_baseBpmLabel", priv);
                    TextBox box94 = (TextBox)Field(mf, "_baseBpmBox", priv);
                    Button pick94 = (Button)Field(mf, "_pickRedLineButton", priv);
                    BeatmapPreview pv94 = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    Func<double, string> fmt = delegate (double v)
                    {
                        return v.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);
                    };
                    Func<string, double> parse = delegate (string t)
                    {
                        double v;
                        double.TryParse((t ?? "").Trim(), System.Globalization.NumberStyles.Float,
                            System.Globalization.CultureInfo.InvariantCulture, out v);
                        return v;
                    };
                    BeatmapDoc doc94 = side94 == null ? null :
                        (BeatmapDoc)typeof(MainForm).GetMethod("CurrentBeatmapDoc", priv).Invoke(mf, null);
                    OsuChart chart94 = pv94 == null ? null : pv94.Chart;
                    bool tempoUiOk = side94 != null && tempo94 != null && box94 != null && pick94 != null &&
                                     baseLabel94 != null && doc94 != null && chart94 != null &&
                                     side94.Items.Count == 3 &&
                                     side94.OrderKeys[0] == "file" && side94.OrderKeys[1] == "effects" &&
                                     side94.OrderKeys[2] == "tempo" &&
                                     tempo94.TitleLabel.Text == "变速设置";
                    double defBpm94 = chart94 == null ? 0 : chart94.ComputeDefaultBaseBpm();
                    if (tempoUiOk)
                    {
                        tempoUiOk = chart94.UninheritedPoints.Count > 0 && defBpm94 > 0 &&
                                    Math.Abs(parse(box94.Text) - defBpm94) <= 0.001 &&
                                    Math.Abs(doc94.BaseBpm) < 1e-9 && box94.Enabled && pick94.Enabled &&
                                    pv94 != null && Math.Abs(pv94.BaseBpm - defBpm94) <= 0.001;
                    }
                    Check("tempo: sidebar has 变速设置 with auto default BaseBpm from longest red-line interval (T94)",
                          tempoUiOk, "ui=" + tempoUiOk + " def=" + defBpm94 +
                          " n=" + (side94 == null ? -1 : side94.Items.Count) +
                          " order=" + (side94 == null ? "" : string.Join(",", side94.OrderKeys)) +
                          " docBpm=" + (doc94 == null ? -1 : doc94.BaseBpm) +
                          " box=" + (box94 == null ? "?" : box94.Text) +
                          " pvBase=" + (pv94 == null ? -1 : pv94.BaseBpm) +
                          " boxEn=" + (box94 == null || box94.Enabled) +
                          " pickEn=" + (pick94 == null || pick94.Enabled) +
                          " reds=" + (chart94 == null ? -1 : chart94.UninheritedPoints.Count));

                    // 基准 BPM 保持同一行，平均速度偏差样式放在其下。
                    bool rowOk = false, metricsOk = false;
                    if (tempoUiOk)
                    {
                        int btnTextW = TextRenderer.MeasureText(pick94.Text, pick94.Font).Width;
                        rowOk = Math.Abs(pick94.Top - box94.Top) <= 1 &&
                                pick94.Left >= box94.Right &&
                                Math.Abs(baseLabel94.Top - box94.Top) <= 1 &&
                                box94.Left >= baseLabel94.Right &&
                                pick94.Right <= tempo94.ContentWidth + 1 &&
                                box94.Width >= Ui.S(18) &&
                                pick94.Width >= btnTextW &&
                                ((Control)Field(mf, "_averageSpeedStyleLabel", priv)).Top > box94.Bottom &&
                                box94.Font.Name == Ui.UiFont.Name && box94.Font.Size == Ui.UiFont.Size &&
                                pick94.Font.Name == Ui.SmallFont.Name && pick94.Font.Size == Ui.SmallFont.Size &&
                                baseLabel94.Font.Name == Ui.SmallFont.Name && baseLabel94.Font.Size == Ui.SmallFont.Size &&
                                box94.Height >= Ui.S(22) - 1 && pick94.Height >= Ui.S(22) - 1 &&
                                box94.Font.Height == Ui.UiFont.Height;
                        int labelFullW = TextRenderer.MeasureText("基准BPM", Ui.SmallFont).Width;
                        int labelShortW = TextRenderer.MeasureText("BPM", Ui.SmallFont).Width;
                        int gap = Ui.S(2);
                        int btnMin = Math.Max(Ui.S(40), btnTextW + Ui.S(6));
                        int minBox = Ui.S(24);
                        // T107：按 12pt 字体动态构造 普通/窄/极窄 内容宽，验证三级降级不裁切
                        int wideContent = labelFullW + gap + minBox + gap + btnMin + Ui.S(30);
                        int narrowContent = labelShortW + gap + minBox + gap + btnMin + Ui.S(10);
                        int extremeContent = minBox + gap + btnMin + Ui.S(10);
                        int lw, bw, btw; bool shortL;
                        MainForm.ComputeTempoRowMetrics(wideContent, labelFullW, labelShortW, btnTextW,
                            out lw, out bw, out btw, out shortL);
                        bool wideFit = !shortL && lw + bw + btw + gap * 2 <= wideContent &&
                                       bw >= minBox && btw >= btnTextW;
                        int lw2, bw2, btw2; bool shortL2;
                        MainForm.ComputeTempoRowMetrics(narrowContent, labelFullW, labelShortW, btnTextW,
                            out lw2, out bw2, out btw2, out shortL2);
                        bool narrowFit = shortL2 && lw2 + bw2 + btw2 + gap * 2 <= narrowContent &&
                                         bw2 >= Ui.S(16) && btw2 >= btnTextW;
                        int lw3, bw3, btw3; bool shortL3;
                        MainForm.ComputeTempoRowMetrics(extremeContent, labelFullW, labelShortW, btnTextW,
                            out lw3, out bw3, out btw3, out shortL3);
                        bool extremeFit = lw3 == 0 && btw3 >= btnTextW &&
                                          bw3 + btw3 + gap <= extremeContent;
                        metricsOk = wideFit && narrowFit && extremeFit;
                    }
                    Check("tempo: label/input/pick button share one row with Ui-standard font (T102)",
                          rowOk, "row=" + rowOk + " controls=" + (tempo94 == null ? -1 : tempo94.Rows.Controls.Count) +
                          " box=" + (box94 == null ? "" : (box94.Left + "/" + box94.Width)) +
                          " pick=" + (pick94 == null ? "" : (pick94.Left + "/" + pick94.Width)));
                    Check("tempo: row layout math fits narrow and normal widths without clipping (T102)",
                          metricsOk, "metrics=" + metricsOk);

                    bool editOk = false;
                    if (tempoUiOk)
                    {
                        box94.Text = "180.5";
                        Application.DoEvents();
                        typeof(MainForm).GetMethod("CommitTempoInputToDoc", priv).Invoke(mf, null);
                        Application.DoEvents();
                        editOk = Math.Abs(doc94.BaseBpm - 180.5) < 1e-9 &&
                                 pv94 != null && Math.Abs(pv94.BaseBpm - 180.5) < 1e-9 &&
                                 Math.Abs((double)typeof(MainForm).GetMethod("EffectiveBaseBpm", priv)
                                     .Invoke(mf, new object[] { doc94, chart94 }) - 180.5) < 1e-9;
                    }
                    Check("tempo: editing BaseBpm (decimal) persists into the doc and is the effective BPM (T94)",
                          editOk, "edit=" + editOk + " docBpm=" + (doc94 == null ? -1 : doc94.BaseBpm) +
                          " box=" + (box94 == null ? "?" : box94.Text) +
                          " pvBase=" + (pv94 == null ? -1 : pv94.BaseBpm));

                    bool keepOk = false, invalidOk = false;
                    if (editOk)
                    {
                        int oldIdx94 = (int)Field(mf, "_beatmapTabActive", priv);
                        newBeatTab.Invoke(mf, null);
                        Application.DoEvents();
                        bool emptyState = !box94.Enabled && box94.Text.Length == 0 && !pick94.Enabled;
                        switchBeatTab.Invoke(mf, new object[] { oldIdx94 });
                        Application.DoEvents();
                        doc94 = (BeatmapDoc)typeof(MainForm).GetMethod("CurrentBeatmapDoc", priv).Invoke(mf, null);
                        chart94 = pv94 == null ? null : pv94.Chart;
                        keepOk = emptyState && doc94 != null && Math.Abs(doc94.BaseBpm - 180.5) < 1e-9 &&
                                 Math.Abs(parse(box94.Text) - 180.5) <= 0.001;
                        box94.Text = "abc";
                        typeof(MainForm).GetMethod("CommitTempoInputToDoc", priv).Invoke(mf, null);
                        Application.DoEvents();
                        invalidOk = Math.Abs(parse(box94.Text) - 180.5) <= 0.001 &&
                                    Math.Abs(doc94.BaseBpm - 180.5) < 1e-9;
                    }
                    Check("tempo: BaseBpm restores across tab switch; invalid input reverts (T94)",
                          keepOk && invalidOk, "keep=" + keepOk + " invalid=" + invalidOk);

                    bool pickerOk = false;
                    string pickerDetail = "nochart";
                    if (chart94 != null && chart94.UninheritedPoints.Count > 0)
                    {
                        bool sorted = true;
                        bool cells = false, selectedOk = false;
                        bool pickerFontOk = false;
                        int pickerItemH = -1;
                        double rowBpm0 = 0;
                        using (RedLinePickerForm dlg = new RedLinePickerForm(chart94.UninheritedPoints))
                        {
                            for (int i = 1; i < dlg.RowCount; i++)
                                if (dlg.RowTimeAt(i) < dlg.RowTimeAt(i - 1)) { sorted = false; break; }
                            cells = dlg.RowCount == chart94.UninheritedPoints.Count &&
                                    dlg.CellText(0, 1) == dlg.RowTimeAt(0).ToString(System.Globalization.CultureInfo.InvariantCulture) &&
                                    dlg.CellText(0, 2).Length > 0;
                            rowBpm0 = dlg.RowBpmAt(0);
                            dlg.SelectRow(0);
                            int itemH = 0;
                            try
                            {
                                dlg.ListViewForTest.CreateControl();
                                if (dlg.ListViewForTest.Items.Count > 0)
                                    itemH = dlg.ListViewForTest.GetItemRect(0).Height;
                            }
                            catch { }
                            bool fontOk = dlg.Font.Name == Ui.UiFont.Name && dlg.Font.Size == Ui.UiFont.Size &&
                                          dlg.ListViewForTest.Font.Name == Ui.UiFont.Name &&
                                          dlg.ListViewForTest.Font.Size == Ui.UiFont.Size &&
                                          dlg.OkButtonForTest.Font.Size == Ui.UiFont.Size &&
                                          Math.Abs(dlg.ListViewForTest.Font.Height - Ui.UiFont.Height) <= 1 &&
                                          itemH >= Math.Max(1, dlg.ListViewForTest.Font.Height) &&
                                          dlg.ClientSize.Width >= Ui.S(460) - 1 &&
                                          dlg.ClientSize.Height >= Ui.S(400) - 1 &&
                                          dlg.ListViewForTest.Height <= dlg.ClientSize.Height - Ui.S(44) + 1 &&
                                          dlg.ColumnWidthForTest(0) >= Ui.S(180) - 1 &&
                                          dlg.ColumnWidthForTest(1) >= Ui.S(100) - 1 &&
                                          dlg.ColumnWidthForTest(2) >= Ui.S(100) - 1;
                            typeof(RedLinePickerForm).GetMethod("Accept", priv).Invoke(dlg, null);
                            selectedOk = Math.Abs(dlg.SelectedBpm - rowBpm0) < 1e-9;
                            pickerOk = sorted && cells && selectedOk && fontOk;
                            pickerFontOk = fontOk;
                            pickerItemH = itemH;
                        }
                        double firstBpm = chart94.UninheritedPoints[0].Bpm;
                        doc94.SetBaseBpm(firstBpm);
                        typeof(MainForm).GetMethod("NotifyPreviewBaseBpm", priv).Invoke(mf, null);
                        typeof(MainForm).GetMethod("SyncTempoPanel", priv).Invoke(mf, null);
                        Application.DoEvents();
                        bool applied = doc94 != null && Math.Abs(doc94.BaseBpm - firstBpm) < 1e-9 &&
                                       Math.Abs(parse(box94.Text) - firstBpm) <= 0.001 &&
                                       pv94 != null && Math.Abs(pv94.BaseBpm - firstBpm) < 1e-9;
                        pickerOk = pickerOk && applied;
                        pickerDetail = "sorted=" + sorted + " cells=" + cells + " sel=" + selectedOk +
                                       " fontOk=" + pickerFontOk + " itemH=" + pickerItemH +
                                       " rowBpm=" + rowBpm0 + " firstBpm=" + firstBpm +
                                       " applied=" + applied + " doc=" + doc94.BaseBpm +
                                       " box=" + box94.Text + " pv=" + (pv94 == null ? -1 : pv94.BaseBpm);
                    }
                    Check("tempo: red-line picker lists 时间/毫秒数/BPM sorted by ms and applies the row (T94)",
                          pickerOk, pickerDetail);

                    bool layoutOk = false;
                    if (side94 != null)
                    {
                        string settings94 = GlobalSettings.ChartSidebarLayout;
                        string layout94 = mf.SerializeChartSidebarForDoc();
                        string order94 = string.Join(",", side94.OrderKeys);
                        mf.ApplyChartSidebarLayout(layout94 + ";order=tempo,file,effects;h=60,60,60;c=1,1,1");
                        Application.DoEvents();
                        layoutOk = side94.Items.Count == 3 && string.Join(",", side94.OrderKeys) == order94 &&
                                   GlobalSettings.ChartSidebarLayout == settings94 && mf.SerializeChartSidebarForDoc() == layout94;
                    }
                    Check("tempo: chart layout leaves software sidebar order and settings intact (T94)",
                          layoutOk, "layout=" + layoutOk);

                    // 还原显式值为自动，避免影响后续用例
                    if (doc94 != null) { doc94.SetBaseBpm(0); typeof(MainForm).GetMethod("SyncTempoPanel", priv).Invoke(mf, null); }
                    Application.DoEvents();
                }

                // ---- T43：全局设置全部项“改即写”+ 启动应用 + 损坏容错审计 ----
                {
                    string path43 = GlobalSettings.SettingsPath();
                    try { System.IO.File.Delete(path43); } catch { }
                    GlobalSettings.Load();   // 默认
                    GlobalSettings.KeepPitchOnSpeed = false;
                    GlobalSettings.UndoLimit = 27;
                    GlobalSettings.VolumePercent = 42;
                    GlobalSettings.AudioAdvanceMs = -85;
                    GlobalSettings.SpecialBeatDivision = true;
                    GlobalSettings.TimeFormat = TimeDisplayFormat.Milliseconds;
                    GlobalSettings.TargetFrameRate = 180;
                    string t43 = System.IO.File.Exists(path43)
                        ? System.IO.File.ReadAllText(path43, System.Text.Encoding.UTF8) : "";
                    Check("settings audit: every global setting writes settings.ini immediately (T43/T56)",
                          t43.IndexOf("keeppitch=0", StringComparison.Ordinal) >= 0 &&
                          t43.IndexOf("undolimit=27", StringComparison.Ordinal) >= 0 &&
                          t43.IndexOf("audioadvancems=-85", StringComparison.Ordinal) >= 0 && t43.IndexOf("volume=42", StringComparison.Ordinal) >= 0 &&
                          t43.IndexOf("specialdivision=1", StringComparison.Ordinal) >= 0 &&
                          t43.IndexOf("timeformat=ms", StringComparison.Ordinal) >= 0 &&
                          t43.IndexOf("targetfps=180", StringComparison.Ordinal) >= 0 &&
                          t43.IndexOf("pveff", StringComparison.Ordinal) < 0 &&
                          GlobalSettings.LastSaveError.Length == 0,
                          t43.Replace("\r", " ").Replace("\n", " "));
                    GlobalSettings.Load();
                    Check("settings audit: reload applies every saved value (T43/T56)",
                          !GlobalSettings.KeepPitchOnSpeed && GlobalSettings.UndoLimit == 27 &&
                          GlobalSettings.VolumePercent == 42 && GlobalSettings.AudioAdvanceMs == -85 && GlobalSettings.SpecialBeatDivision &&
                          GlobalSettings.TimeFormat == TimeDisplayFormat.Milliseconds &&
                          GlobalSettings.TargetFrameRate == 180,
                          "keep=" + GlobalSettings.KeepPitchOnSpeed + " undo=" + GlobalSettings.UndoLimit +
                          " vol=" + GlobalSettings.VolumePercent + " special=" + GlobalSettings.SpecialBeatDivision +
                          " fmt=" + GlobalSettings.TimeFormat + " fps=" + GlobalSettings.TargetFrameRate);

                    // 损坏/越界/未知 key：不抛异常、越界夹紧、未知忽略（含 targetfps 非法→240）
                    System.IO.File.WriteAllText(path43,
                        "garbage line\nvolume=999\nundolimit=abc\nkeeppitch=xyz\ntargetfps=abc\nunknownkey=1\n",
                        System.Text.Encoding.UTF8);
                    bool tolerant = true;
                    try { GlobalSettings.Load(); }
                    catch { tolerant = false; }
                    Check("settings audit: a corrupt settings.ini falls back safely (T43/T56)",
                          tolerant && GlobalSettings.VolumePercent == GlobalSettings.VolumeMax &&
                          GlobalSettings.UndoLimit == GlobalSettings.UndoLimitDefault &&
                          GlobalSettings.TargetFrameRate == GlobalSettings.TargetFrameRateDefault &&
                          GlobalSettings.KeepPitchOnSpeed,
                          "vol=" + GlobalSettings.VolumePercent + " undo=" + GlobalSettings.UndoLimit +
                          " fps=" + GlobalSettings.TargetFrameRate +
                          " keep=" + GlobalSettings.KeepPitchOnSpeed);

                    // 设置文件不存在（首次运行/被删）→ 全默认，不抛异常（T56）
                    try { System.IO.File.Delete(path43); } catch { }
                    bool missingOk = true;
                    try { GlobalSettings.Load(); }
                    catch { missingOk = false; }
                    Check("settings audit: a missing settings.ini falls back to defaults (T56)",
                          missingOk && GlobalSettings.TargetFrameRate == GlobalSettings.TargetFrameRateDefault &&
                          GlobalSettings.VolumePercent == GlobalSettings.VolumeDefault &&
                          GlobalSettings.UndoLimit == GlobalSettings.UndoLimitDefault &&
                          GlobalSettings.KeepPitchOnSpeed,
                          "fps=" + GlobalSettings.TargetFrameRate + " vol=" + GlobalSettings.VolumePercent);

                    string unsupportedSettings = "keeppitch=0\nvolume=42\ntargetfps=481\npveffgrid=0\n";
                    System.IO.File.WriteAllText(path43, unsupportedSettings, System.Text.Encoding.UTF8);
                    GlobalSettings.Load();
                    Check("settings: unsupported FPS uses the default without rewriting settings on startup",
                          GlobalSettings.TargetFrameRate == GlobalSettings.TargetFrameRateDefault &&
                          !GlobalSettings.KeepPitchOnSpeed && GlobalSettings.VolumePercent == 42 &&
                          System.IO.File.ReadAllText(path43, System.Text.Encoding.UTF8) == unsupportedSettings, "");
                    GlobalSettings.VolumePercent = 43;
                    string savedSettings = System.IO.File.ReadAllText(path43, System.Text.Encoding.UTF8);
                    Check("settings: changing a setting writes the current settings keys",
                          savedSettings.Contains("targetfps=240") && !savedSettings.Contains("pveff"), "");

                    // 还原默认并清理
                    GlobalSettings.KeepPitchOnSpeed = true;
                    GlobalSettings.UndoLimit = GlobalSettings.UndoLimitDefault;
                    GlobalSettings.VolumePercent = GlobalSettings.VolumeDefault;
                    GlobalSettings.SpecialBeatDivision = false;
                    GlobalSettings.TimeFormat = TimeDisplayFormat.Clock;
                    GlobalSettings.TargetFrameRate = GlobalSettings.TargetFrameRateDefault;
                    try { System.IO.File.Delete(path43); } catch { }
                }

                // ---- 回归：窗口 Dispose 后重算防抖定时器必须停掉 -----------------
                // 不停的话它还会响一次 → Recompute → 映射表/控件已释放 →
                // 「不能向没有列的 DataGridView 控件添加行」线程异常弹窗（阶段 4 用户报过）。
                MainForm dead = new MainForm();
                Timer deb = (Timer)Field(dead, "_debounce", priv);
                TextBox deadBase = (TextBox)Field(dead, "_base", priv);
                typeof(MainForm).GetMethod("NewTableOfKind", priv)
                    .Invoke(dead, new object[] { true });      // 当前表 = 映射表
                deadBase.Text = "1.5";                          // TextChanged → Schedule() 启动定时器
                bool ticking = deb != null && deb.Enabled;
                dead.Dispose();
                Check("view: disposing the window stops the debounce timer",
                      ticking && deb != null && !deb.Enabled,
                      "wasEnabled=" + ticking + " now=" +
                      (deb == null ? "null" : deb.Enabled.ToString()));
            }
            catch (Exception ex)
            {
                Check("view: T1 tab skeleton works end to end", false,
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

        static object Field(object o, string name, BindingFlags flags)
        {
            FieldInfo f = o.GetType().GetField(name, flags);
            return f == null ? null : f.GetValue(o);
        }

        /// <summary>页签正文（避开右侧关闭键）的点击点。</summary>
        static Point BodyPoint(ProjectTabs tabs, int index)
        {
            Rectangle r = tabs.TabRect(index);
            return new Point(r.Left + Ui.S(6), r.Top + r.Height / 2);
        }

        /// <summary>页签右侧关闭键的点击点。</summary>
        static Point ClosePoint(ProjectTabs tabs, int index)
        {
            Rectangle c = tabs.CloseRect(index);
            return new Point(c.Left + c.Width / 2, c.Top + c.Height / 2);
        }

        /// <summary>模拟一次左键单击（OnMouseDown/OnMouseUp 是 protected，走反射）。</summary>
        static void Click(Control c, Point p)
        {
            BindingFlags nb = BindingFlags.NonPublic | BindingFlags.Instance;
            MethodInfo down = c.GetType().GetMethod("OnMouseDown", nb);
            MethodInfo up = c.GetType().GetMethod("OnMouseUp", nb);
            if (down != null)
                down.Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0) });
            if (up != null)
                up.Invoke(c, new object[] { new MouseEventArgs(MouseButtons.Left, 1, p.X, p.Y, 0) });
        }
    }
}
