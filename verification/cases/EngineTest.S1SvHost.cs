using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {


        [DllImport("user32.dll")]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        static void SendMouseMessage(IntPtr hWnd, int msg, int x, int y)
        {
            IntPtr lp = (IntPtr)((y << 16) | (x & 0xFFFF));
            IntPtr wp = (IntPtr)(msg == 0x0201 || msg == 0x0200 ? 0x0001 : 0);
            SendMessage(hWnd, msg, wp, lp);
        }

        // ==================================================================
        // 68. S1.1-04A：右侧 SV 轨道宿主 / 三档宽度 / 选源菜单 / 生产 provider
        // ==================================================================
        static void RunSection_68()
        {
            bool t215Evidence = Environment.GetEnvironmentVariable("SP_T215_EVIDENCE") == "1";
            string sample = SampleChartPath;
            if (!File.Exists(sample))
            {
                Console.WriteLine("SKIP 04A host: sample_4k.osu not found");
                return;
            }
            RunT280Bars();
            if (Environment.GetEnvironmentVariable("SP_T276_MATRIX") == "1") RunT276Matrix();
            RunHostProjectTransitions(sample);
            string dir = Path.Combine(Path.GetTempPath(), "s104ahost_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            MainForm mf = new MainForm();
            try
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);
                mf.MinimumSize = Size.Empty;
                mf.Show();
                Application.DoEvents();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();

                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                MethodInfo load = typeof(MainForm).GetMethod("LoadBeatmapFile",
                    BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
                load.Invoke(mf, new object[] { sample });
                Application.DoEvents();

                Doc project = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                BeatmapDoc target = mf.CurrentBeatmapDoc();
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                BeatmapPreview preview = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                Button collapse = (Button)Field(mf, "_svTrackCollapseButton", priv);
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                Check("04A host: host exists", host != null && collapse != null && target != null && project != null, "");
                if (host == null || collapse == null || target == null || project == null) return;

                // 空谱面/空层宿主只显示空态，不自动建层、不标 Dirty、不写新键。
                target.SvLayers.Clear(); // Model an existing page whose last user layer was removed.
                int layersBefore = target.SvLayers == null ? 0 : target.SvLayers.Count;
                project.Dirty = false;
                host.RefreshFromDoc();
                string emptyText = host.EmptyStateTextForTest();
                Check("04A host: empty chart/layer stays empty, no auto layer",
                    target.SvLayers.Count == layersBefore && layersBefore == 0 && !project.Dirty,
                    "layers=" + layersBefore + " dirty=" + project.Dirty);
                Check("04A host: empty state has no fake drag copy",
                    emptyText.Length > 0 && emptyText.IndexOf("拖动", StringComparison.Ordinal) < 0
                    && emptyText.IndexOf("未打开", StringComparison.Ordinal) < 0,
                    emptyText);
                string emptySave = Path.Combine(dir, "empty_host.svproj");
                ProjectFile.Save(project, emptySave);
                string emptyTextFile = File.ReadAllText(emptySave, System.Text.Encoding.UTF8);
                Check("04A host: empty host writes no SV keys",
                    emptyTextFile.IndexOf("bmpsv=", StringComparison.Ordinal) < 0
                    && emptyTextFile.IndexOf("bmpsvl=", StringComparison.Ordinal) < 0,
                    "");

                // 三档宽度公式与宿主实际布局。
                SvTrackLayout normal = MainForm.ComputeSvTrackLayout(
                    Ui.S(420) + Ui.S(120), 1, false);
                SvTrackLayout min = MainForm.ComputeSvTrackLayout(
                    Ui.S(300) + Ui.S(120), 1, false);
                SvTrackLayout closed = MainForm.ComputeSvTrackLayout(
                    Ui.S(300) + Ui.S(120) - 1, 1, false);
                SvTrackLayout forced = MainForm.ComputeSvTrackLayout(
                    Ui.S(300) + Ui.S(120) - 1, 1, true);
                Check("04A host: three width modes computed",
                    normal.Mode == SvTrackWidthMode.Normal && normal.TrackWidth >= Ui.S(120)
                    && min.Mode == SvTrackWidthMode.MinTrack && min.TrackWidth == Ui.S(120)
                    && closed.Mode == SvTrackWidthMode.Collapsed && closed.TrackWidth == 0
                    && forced.Mode == SvTrackWidthMode.ForcedOverlay && forced.TrackWidth > 0,
                    normal.Mode + "/" + min.Mode + "/" + closed.Mode + "/" + forced.Mode);

                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout();
                Application.DoEvents();
                preview.Invalidate();
                preview.Update();
                Application.DoEvents();
                using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                {
                    preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                }
                Check("04A host: production pattern painter attached on BP",
                    !host.Visible && mf.PatternPainterForHost != null
                    && mf.PatternPainterForHost.TrackCount >= 1
                    && !preview.PatternBoundsForHost.IsEmpty,
                    "hostVis=" + host.Visible + " tracks=" + (mf.PatternPainterForHost == null ? -1 : mf.PatternPainterForHost.TrackCount));
                Rectangle patternRect = preview.PatternBoundsForHost;
                Rectangle bpStage = preview.StageRect;
                Check("04A host: pattern area right of stage without overlap",
                    patternRect.Left >= bpStage.Right
                    && patternRect.Top == bpStage.Top
                    && patternRect.Height == bpStage.Height
                    && patternRect.Right <= preview.ClientSize.Width,
                    "pattern=" + patternRect + " stage=" + bpStage + " client=" + preview.ClientSize);

                mf.ClientSize = new Size(Ui.S(560), Ui.S(620));
                mf.PerformLayout();
                Application.DoEvents();
                bool collapsed = host.LayoutMode == SvTrackWidthMode.Collapsed;
                Check("04A host: extreme narrow keeps BP pattern host, no old sibling",
                    collapsed && !host.Visible,
                    "mode=" + host.LayoutMode + " hostVis=" + host.Visible + " pattern=" + preview.PatternBoundsForHost);
                if (collapsed)
                {
                    host.ToggleForcedOpen();
                    Application.DoEvents();
                    Check("04A host: forced overlay state remains hidden behind BP pattern",
                        host.LayoutMode == SvTrackWidthMode.ForcedOverlay && !host.Visible,
                        "mode=" + host.LayoutMode + " vis=" + host.Visible);
                    mf.SetSvTrackForcedOpenForHost(false);
                    Application.DoEvents();
                    Check("04A host: forced overlay closes back, BP pattern remains",
                        host.LayoutMode == SvTrackWidthMode.Collapsed && !host.Visible
                        && !host.Visible,
                        "mode=" + host.LayoutMode + " vis=" + host.Visible);

                    // P2：极窄临时打开是瞬态；reset 必须回 collapsed 且非强制。
                    host.ToggleForcedOpen();
                    Application.DoEvents();
                    Check("04A host: transient reset setup forced overlay",
                        mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.ForcedOverlay && !host.Visible,
                        "force=" + mf.SvTrackForceOpen + " mode=" + host.LayoutMode);
                    mf.ResetSvTrackTransientState();
                    mf.UpdateSvTrackWidth(); // explicit layout only after the target context is stable
                    Application.DoEvents();
                    Check("04A host: reset clears forced overlay to collapsed",
                        !mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.Collapsed && !host.Visible,
                        "force=" + mf.SvTrackForceOpen + " mode=" + host.LayoutMode + " vis=" + host.Visible);
                    host.ToggleForcedOpen();
                    Application.DoEvents();
                    Check("04A host: manual reopen works after reset",
                        mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.ForcedOverlay && !host.Visible,
                        "force=" + mf.SvTrackForceOpen + " mode=" + host.LayoutMode);
                    mf.SetSvTrackForcedOpenForHost(false);
                    Application.DoEvents();
                }

                // 生产 provider 只实现 03B 生产入口，不使用测试 provider。
                ISvBarEditProvider provider = host.CreateEditProviderForTest();
                Check("04A host: production provider wired",
                    provider != null && provider.GetType().Name == "MainFormSvEditProvider"
                    && object.ReferenceEquals(provider.Project, project)
                    && object.ReferenceEquals(provider.CurrentBeatmap, target),
                    provider == null ? "null" : provider.GetType().Name);

                // T211 P1-A：provider 绑定 target；错 candidate/切页签/同 Id 替换均拒绝，Undo 历史不丢。
                string perr;
                BeatmapDoc providerCand = target.Clone("provider");
                SvLayerData providerLayer = new SvLayerData("provider-layer", "provider层", 1, true, SvRuleKind.Restore);
                providerCand.SvLayers.Add(providerLayer);
                Check("04A host: bound provider commit", provider.TryCommit(providerCand, out perr), perr);
                Check("04A host: bound provider undo", provider.TryUndo(), "");
                BeatmapDoc wrongId = target.Clone("wrongId");
                wrongId.Id = "not-bound-target-id";
                wrongId.SvLayers.Add(new SvLayerData("wrong-layer", "错层", 1, true, SvRuleKind.Restore));
                Check("04A host: provider rejects wrong candidate target",
                    !provider.TryCommit(wrongId, out perr) && !string.IsNullOrEmpty(perr) && target.Id != wrongId.Id, perr);

                BeatmapDoc histCand = target.Clone("hist");
                histCand.SvLayers.Add(new SvLayerData("hist-layer", "历史层", 1, true, SvRuleKind.Restore));
                Check("04A host: provider history commit", provider.TryCommit(histCand, out perr), perr);
                // Direct production-provider Undo must honor read-only even without a session wrapper.
                project.Dirty = false;
                int readOnlyUndo = undo.Count(project, target.Id);
                List<SvLayerData> readOnlyLayers = target.SvLayers;
                target.SvUnsupported = true;
                Check("04A host: direct provider unsupported undo preserves model/history",
                    !provider.TryUndo() && object.ReferenceEquals(target.SvLayers, readOnlyLayers)
                    && !project.Dirty && undo.Count(project, target.Id) == readOnlyUndo, "");
                target.SvUnsupported = false;
                MethodInfo newTab66 = typeof(MainForm).GetMethod("NewBeatmapTab", priv);
                MethodInfo switchTab66 = typeof(MainForm).GetMethod("SwitchBeatmapTab", priv);
                if (newTab66 != null) newTab66.Invoke(mf, null);
                Application.DoEvents();
                Check("04A host: provider refuses after tab switch", !provider.TryUndo(), "");
                if (switchTab66 != null) switchTab66.Invoke(mf, new object[] { 0 });
                Application.DoEvents();
                Check("04A host: provider undo history retained after returning",
                    provider.TryUndo() && target.SvLayers.Count == 0, "");

                BeatmapDoc hist2 = target.Clone("hist2");
                hist2.SvLayers.Add(new SvLayerData("hist2-layer", "历史2层", 1, true, SvRuleKind.Restore));
                Check("04A host: provider second history commit", provider.TryCommit(hist2, out perr), perr);
                provider = host.CreateEditProviderForTest();
                int targetIndex = project.Beatmaps.IndexOf(target);
                BeatmapDoc sameIdReplacement = target.Clone("sameIdReplacement");
                sameIdReplacement.Id = target.Id;
                if (targetIndex >= 0)
                {
                    project.Beatmaps[targetIndex] = sameIdReplacement;
                    Check("04A host: provider rejects same-Id replacement",
                        !provider.TryCommit(target.Clone("sameTarget"), out perr) && !provider.TryUndo(), perr);
                    project.Beatmaps[targetIndex] = target;
                    Check("04A host: provider history survives same-Id replacement restore",
                        provider.TryUndo() && target.SvLayers.Count == 0, "");
                }
                else Check("04A host: provider same-Id test setup", false, "target not in Beatmaps");

                // 源菜单：Ok/Empty 可选；Invalid/MapCycle/Missing 不可选；重名带短 Id；主表进 tooltip。
                Sheet ok = new Sheet("有源");
                PatternTable okMain = new PatternTable("主表");
                okMain.Base = 1.75;
                okMain.Rows.Add(new NormalRow("0.25", "2"));
                okMain.Rows.Add(new NormalRow("0.75", "1"));
                ok.Tables.Add(okMain);
                Sheet empty = new Sheet("空源");
                empty.Tables.Add(new PatternTable("空主表"));
                Sheet bad = new Sheet("坏源");
                PatternTable badTable = new PatternTable("坏主表");
                badTable.Rows.Add(new NormalRow("abc", "2"));
                bad.Tables.Add(badTable);
                Sheet cycle = new Sheet("环源");
                PatternTable cyc = new PatternTable("映射");
                cyc.Kind = TableKind.Mapping;
                cyc.Rows.Add(new MappingRow("映射", "1", "keep", ""));
                cycle.Tables.Add(cyc);
                Sheet dup1 = new Sheet("同名源");
                PatternTable d1 = new PatternTable("主表");
                d1.Rows.Add(new NormalRow("1", "1"));
                dup1.Tables.Add(d1);
                Sheet dup2 = new Sheet("同名源");
                PatternTable d2 = new PatternTable("主表");
                d2.Rows.Add(new NormalRow("1", "1"));
                dup2.Tables.Add(d2);
                project.Sheets.Add(ok);
                project.Sheets.Add(empty);
                project.Sheets.Add(bad);
                project.Sheets.Add(cycle);
                project.Sheets.Add(dup1);
                project.Sheets.Add(dup2);

                SvLayerData menuLayer = new SvLayerData("host-layer", "宿主层", 1, true, SvRuleKind.Restore);
                menuLayer.Bars.Add(new SvBarData("host-bar", "host-layer", "missing-source", 0, 100));
                target.SvLayers.Add(menuLayer);
                project.Dirty = false;
                int layerCountBefore = target.SvLayers.Count;
                int undoBefore = undo.Count(project, target.Id);
                host.RefreshFromDoc();

                ContextMenuStrip menu = host.CreateSourceMenuForTest();
                Check("04A host: source menu uses existing small menu font",
                    menu != null && object.ReferenceEquals(menu.Font, Ui.SmallFont)
                    && menu.ShowItemToolTips, "");
                ToolStripMenuItem okItem = FindMenuItem(menu, ok.Id);
                ToolStripMenuItem emptyItem = FindMenuItem(menu, empty.Id);
                ToolStripMenuItem badItem = FindMenuItem(menu, bad.Id);
                ToolStripMenuItem cycleItem = FindMenuItem(menu, cycle.Id);
                ToolStripMenuItem missingItem = FindMenuItem(menu, "missing-source");
                ToolStripMenuItem dup1Item = FindMenuItem(menu, dup1.Id);
                ToolStripMenuItem dup2Item = FindMenuItem(menu, dup2.Id);
                Check("04A host: source menu states and feedback",
                    okItem != null && okItem.Enabled
                    && emptyItem != null && emptyItem.Enabled
                    && badItem != null && !badItem.Enabled
                    && cycleItem != null && !cycleItem.Enabled
                    && missingItem != null && !missingItem.Enabled,
                    MenuDebug(okItem, emptyItem, badItem, cycleItem, missingItem));
                Check("04A host: duplicate names get short Id",
                    dup1Item != null && dup2Item != null
                    && dup1Item.Text.IndexOf("同名源", StringComparison.Ordinal) >= 0
                    && dup2Item.Text.IndexOf("同名源", StringComparison.Ordinal) >= 0
                    && dup1Item.Text != dup2Item.Text,
                    (dup1Item == null ? "?" : dup1Item.Text) + " / " + (dup2Item == null ? "?" : dup2Item.Text));
                Check("04A host: tooltip exposes main table + state",
                    okItem != null && okItem.ToolTipText.IndexOf("主表", StringComparison.Ordinal) >= 0
                    && badItem != null && badItem.ToolTipText.IndexOf("主表", StringComparison.Ordinal) >= 0
                    && (badItem.ToolTipText.IndexOf("无效", StringComparison.Ordinal) >= 0
                        || badItem.ToolTipText.IndexOf("图案为空", StringComparison.Ordinal) >= 0),
                    okItem == null ? "" : okItem.ToolTipText + " / " + (badItem == null ? "?" : badItem.ToolTipText));
                Check("04A host: menu has no internal type labels",
                    !MenuContains(menu, "04A") && !MenuContains(menu, "SourcePattern")
                    && !MenuContains(menu, "EngineTest") && !MenuContains(menu, "SvBarEdit"),
                    "");

                int selectedBefore = host.SelectedSourceId == null ? 0 : 1;
                if (okItem != null) okItem.PerformClick();
                Application.DoEvents();
                Check("04A host: selecting source is transient only",
                    host.SelectedSourceId == ok.Id
                    && target.SvLayers.Count == layerCountBefore
                    && !project.Dirty
                    && undo.Count(project, target.Id) == undoBefore,
                    "sel=" + host.SelectedSourceId + " layers=" + target.SvLayers.Count +
                    " dirty=" + project.Dirty + " undo=" + undo.Count(project, target.Id));

                // 取消菜单：不点击，选择/模型/Dirty/Undo 不变。
                ContextMenuStrip menu2 = host.CreateSourceMenuForTest();
                Check("04A host: menu cancel no model change",
                    menu2 != null && host.SelectedSourceId == ok.Id
                    && target.SvLayers.Count == layerCountBefore
                    && !project.Dirty && undo.Count(project, target.Id) == undoBefore,
                    "sel=" + host.SelectedSourceId + " dirty=" + project.Dirty);

                if (t215Evidence) SaveT215Evidence(mf, host);

                // Unsupported 仅可见只读说明；不可编辑、不改模型。
                target.SvUnsupported = true;
                host.RefreshFromDoc();
                Check("04A host: unsupported visible read-only",
                    host.EmptyStateTextForTest().IndexOf("只读", StringComparison.Ordinal) >= 0,
                    host.EmptyStateTextForTest());
                ContextMenuStrip roMenu = host.CreateSourceMenuForTest();
                Check("04A host: unsupported menu read-only",
                    roMenu.Items.Count > 0 && !roMenu.Items[0].Enabled
                    && roMenu.Items[0].Text.IndexOf("只读", StringComparison.Ordinal) >= 0,
                    roMenu.Items.Count == 0 ? "empty" : roMenu.Items[0].Text);
                target.SvUnsupported = false;

                // 切视图取消临时选择（模型/Undo 不变）。
                project.Dirty = false;
                mf.SwitchView(MainForm.EditorView.Pattern);
                Application.DoEvents();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                Check("04A host: view switch clears transient selection",
                    host.SelectedSourceId == "" && !project.Dirty
                    && target.SvLayers.Count == layerCountBefore,
                    "sel=[" + host.SelectedSourceId + "] dirty=" + project.Dirty);

                // 切页签也清空瞬态选择；不写模型/Undo。
                if (okItem != null) okItem.PerformClick();
                MethodInfo newTab = typeof(MainForm).GetMethod("NewBeatmapTab", priv);
                if (newTab != null) newTab.Invoke(mf, null);
                Application.DoEvents();
                Check("04A host: tab change clears transient selection",
                    host.SelectedSourceId == "",
                    "sel=[" + host.SelectedSourceId + "] dirty=" + project.Dirty);

                // P2：无谱面（新建空白页签）时临时覆盖状态也必须被 reset 清掉。
                mf.SetSvTrackForcedOpenForHost(true);
                Application.DoEvents();
                Check("04A host: no-chart forced overlay setup",
                    mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.ForcedOverlay,
                    "force=" + mf.SvTrackForceOpen + " mode=" + host.LayoutMode);
                mf.ResetSvTrackTransientState();
                mf.UpdateSvTrackWidth(); // reset itself must not resolve a target during transitions
                Application.DoEvents();
                Check("04A host: no-chart reset clears forced overlay",
                    !mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.Collapsed && !host.Visible,
                    "force=" + mf.SvTrackForceOpen + " mode=" + host.LayoutMode + " vis=" + host.Visible);

                BeatmapDoc blankTab = project.FindBeatmapById(project.BeatmapTabs[project.ActiveBeatmapTab].BeatmapId);
                string missingChart = Path.Combine(dir, "missing_chart.osu");
                mf.SetSvTrackForcedOpenForHost(true);
                bool failedEmptyLoad = mf.LoadBeatmapFile(missingChart);
                Application.DoEvents();
                Check("04A host: failed first import keeps the blank target and clears the overlay",
                    !failedEmptyLoad && !preview.HasBeatmap && !mf.SvTrackForceOpen
                    && host.LayoutMode == SvTrackWidthMode.Collapsed && !host.Visible
                    && mf.CurrentBeatmapDoc() == null && blankTab != null
                    && ReferenceEquals(project.FindBeatmapById(project.BeatmapTabs[project.ActiveBeatmapTab].BeatmapId), blankTab)
                    && string.IsNullOrEmpty(blankTab.ChartPath) && string.IsNullOrEmpty(blankTab.ChartText)
                    && mf.StatusTextForTest.Contains("打开谱面失败"), mf.StatusTextForTest);

                // Deleting a noncurrent tab refreshes its surviving target.
                mf.LoadBeatmapFile(sample);
                typeof(MainForm).GetMethod("DuplicateBeatmapTab", priv).Invoke(mf,
                    new object[] { (int)Field(mf, "_beatmapTabActive", priv) });
                Application.DoEvents();
                BeatmapDoc remaining = mf.CurrentBeatmapDoc();
                int remainingUndo = undo.Count(project, remaining.Id);
                int mapsBeforeDelete = project.Beatmaps.Count;
                mf.SetSvTrackForcedOpenForHost(true);
                Check("04A host: noncurrent delete forced overlay setup",
                    mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.ForcedOverlay, "");
                typeof(MainForm).GetMethod("DeleteBeatmapTabAt", priv).Invoke(mf, new object[] { 0 });
                Application.DoEvents();
                Check("04A host: noncurrent delete refreshes stable target and collapses",
                    !mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.Collapsed && !host.Visible
                    && object.ReferenceEquals(mf.CurrentBeatmapDoc(), remaining)
                    && project.Beatmaps.Count == mapsBeforeDelete - 1
                    && undo.Count(project, remaining.Id) == remainingUndo, "");

                project.Dirty = false;
                List<SvLayerData> failedLoadLayers = remaining.SvLayers;
                OsuChart currentChart = preview.Chart;
                string currentText = remaining.ChartText;
                string currentPath = remaining.ChartPath;
                int mapsBeforeFail = project.Beatmaps.Count;
                mf.SetSvTrackForcedOpenForHost(true);
                Check("04A host: failed load forced overlay setup",
                    mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.ForcedOverlay, "");
                bool failedLoad = mf.LoadBeatmapFile(missingChart);
                Application.DoEvents();
                Check("04A host: failed replacement preserves chart, overlay, target and Undo",
                    !failedLoad && mf.SvTrackForceOpen && host.LayoutMode == SvTrackWidthMode.ForcedOverlay
                    && preview.HasBeatmap && ReferenceEquals(preview.Chart, currentChart)
                    && !project.Dirty && project.Beatmaps.Count == mapsBeforeFail
                    && object.ReferenceEquals(mf.CurrentBeatmapDoc(), remaining)
                    && object.ReferenceEquals(remaining.SvLayers, failedLoadLayers)
                    && remaining.ChartPath == currentPath && remaining.ChartText == currentText
                    && undo.Count(project, remaining.Id) == remainingUndo
                    && mf.StatusTextForTest.Contains("继续使用当前快照"), mf.StatusTextForTest);

                Check("04A host: successful import clears failure and overlay",
                    mf.LoadBeatmapFile(sample) && preview.HasBeatmap && !mf.SvTrackForceOpen
                    && !mf.StatusTextForTest.Contains("打开谱面失败"), mf.StatusTextForTest);

                // T265：真实 MainForm 生产路径：doc.SvLayers -> BP tracks -> production painter.
                mf.ClientSize = new Size(Ui.S(1000), Ui.S(700));
                mf.PerformLayout();
                Application.DoEvents();
                if (remaining.SvLayers == null) remaining.SvLayers = new List<SvLayerData>();
                remaining.SvLayers.Clear(); // This geometry fixture owns exactly two user tracks.
                remaining.SvLayers.Add(new SvLayerData("host-visible", "生产可见层", 0, true, SvRuleKind.Restore));
                remaining.SvLayers.Add(new SvLayerData("host-hidden", "生产隐藏层", 1, false, SvRuleKind.Restore));
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                preview.Invalidate();
                preview.Update();
                Application.DoEvents();
                using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                {
                    preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                }
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                PreviewGeometrySnapshot pgeo = prod == null ? null : prod.LastGeometry;
                Rectangle pr = preview.PatternBoundsForHost;
                if (pgeo != null)
                    Console.WriteLine("T265 pattern geometry: client=" + preview.ClientSize
                        + " stage=" + preview.StageRect + " pattern=" + pr
                        + " viewport=" + pgeo.PatternViewportWidth + " content=" + pgeo.PatternContentWidth
                        + " W=" + (pgeo.Tracks.Length == 0 ? 0 : pgeo.Tracks[0].Rect.Width));
                Check("T265 production: actual doc layers become BP tracks (base+visible+hidden)",
                    prod != null && pgeo != null && pgeo.Tracks != null && pgeo.Tracks.Length == 3
                    && pgeo.Tracks[0].TrackId == "base"
                    && pgeo.Tracks[1].FullTitle == "生产可见层" && pgeo.Tracks[1].Visible
                    && pgeo.Tracks[2].FullTitle == "生产隐藏层" && !pgeo.Tracks[2].Visible
                    && pgeo.Tracks[0].Rect.Left == pr.Left
                    && pgeo.Tracks[1].Rect.Left == pgeo.Tracks[0].Rect.Right
                    && pgeo.Tracks[2].Rect.Left == pgeo.Tracks[1].Rect.Right
                    && pgeo.Tracks[1].HeaderRow1Rect.Top == pgeo.Tracks[1].Rect.Top
                    && pgeo.Tracks[1].HeaderRow1Rect.Bottom == pgeo.Tracks[1].HeaderRow2Rect.Top
                    && pgeo.Tracks[1].HeaderRow2Rect.Bottom == pgeo.Tracks[1].HeaderTitleRect.Top
                    && pgeo.Tracks[1].HeaderButtonRect.Equals(pgeo.Tracks[1].HeaderVisibleRect)
                    && pgeo.Tracks[1].HeaderRow1Rect.Width == pgeo.Tracks[1].Rect.Width
                    && pgeo.Tracks[1].HeaderRow2Rect.Width == pgeo.Tracks[1].Rect.Width
                    && pgeo.Tracks[1].HeaderTitleRect.Width == pgeo.Tracks[1].Rect.Width
                    && !pgeo.Tracks[1].RangeAnchorRect.IsEmpty
                    && pgeo.Tracks[1].RangeAnchorRect.Bottom <= pgeo.JudgeY
                    && pgeo.PatternViewportWidth == pr.Width
                    && pgeo.PatternContentWidth == 3 * pgeo.Tracks[0].Rect.Width,
                    prod == null ? "null painter" : (pgeo == null ? "null geometry" : "tracks=" + pgeo.Tracks.Length + " view=" + pr + " content=" + pgeo.PatternContentWidth));
                int wBefore = preview.DefaultLaneWidth;
                Rectangle stageBefore = preview.StageRect;
                int judgeBefore = pgeo == null ? 0 : pgeo.JudgeY;
                Check("T265 geometry: W unchanged, pattern begins at stage.Right+W/2, group outside",
                    pgeo != null && pgeo.Tracks.Length > 0 && pgeo.Tracks[0].Rect.Width == wBefore
                    && pr.Left == stageBefore.Right + Math.Max(1, wBefore / 2)
                    && pr.Top == stageBefore.Top && pr.Height == stageBefore.Height
                    && pr.Left >= stageBefore.Right,
                    "W=" + wBefore + " pattern=" + pr + " stage=" + stageBefore);
                Check("T265 geometry: header status upper / title lower",
                    pgeo.Tracks[0].Status == "只读" && pgeo.Tracks[1].Status == "空轨"
                    && pgeo.Tracks[2].Status == "隐藏"
                    && pgeo.Tracks[0].FullTitle == "osu 数据轨"
                    && pgeo.Tracks[1].FullTitle == "生产可见层"
                    && pgeo.Tracks[2].FullTitle == "生产隐藏层"
                    && pgeo.Tracks[1].HeaderRow1Rect.Top == pgeo.Tracks[1].Rect.Top
                    && pgeo.Tracks[1].HeaderRow1Rect.Bottom == pgeo.Tracks[1].HeaderRow2Rect.Top
                    && pgeo.Tracks[1].HeaderRow2Rect.Bottom == pgeo.Tracks[1].HeaderTitleRect.Top
                    && pgeo.Tracks[1].HeaderButtonRect.Equals(pgeo.Tracks[1].HeaderVisibleRect)
                    && prod.LastHeaderUpper.Length == 3 && prod.LastHeaderLower.Length == 3
                    && prod.LastHeaderUpper[0] == "只读" && prod.LastHeaderUpper[1] == "空轨"
                    && prod.LastHeaderUpper[2] == "隐藏"
                    && prod.LastHeaderLower[0] == "osu 数据轨" && prod.LastHeaderLower[1] == "生产可见层"
                    && prod.LastHeaderLower[2] == "生产隐藏层",
                    "s0=" + pgeo.Tracks[0].Status + " s1=" + pgeo.Tracks[1].Status + " s2=" + pgeo.Tracks[2].Status);
                // ---- T276：BP 是几何唯一来源；all-fit / overflow / boundary / 固定区不变 ----
                mf.Location = new Point(0, 0);
                mf.Show();
                Application.DoEvents();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout();
                Application.DoEvents();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                using (Bitmap wideShot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(wideShot, new Rectangle(0, 0, wideShot.Width, wideShot.Height));
                PreviewGeometrySnapshot wideGeo = prod == null ? null : prod.LastGeometry;
                bool wideAllFit = wideGeo != null && wideGeo.Tracks.Length == 3
                    && wideGeo.PatternContentWidth == 3 * wideGeo.Tracks[0].Rect.Width
                    && wideGeo.PatternViewportWidth == wideGeo.PatternContentWidth
                    && !wideGeo.PatternViewportOperable
                    && prod.ScrollOffset == 0
                    && wideGeo.PatternRect.Left == preview.StageRect.Right + Math.Max(1, preview.DefaultLaneWidth / 2);

                Check("T276 wide: all 3 tracks fit, viewport=content, offset 0, scroll disabled",
                    wideAllFit, wideGeo == null ? "null" : "viewport=" + wideGeo.PatternViewportWidth
                    + " content=" + wideGeo.PatternContentWidth + " oper=" + wideGeo.PatternViewportOperable
                    + " offset=" + prod.ScrollOffset + " rect=" + wideGeo.PatternRect);
                // all-fit tooltip/menu：第一/末/隐藏轨 FullTitle；菜单不写 Dirty/Undo/不 capture。
                string[] tipTitles = new string[3];
                bool tipHitsOk = true;
                for (int ti = 0; ti < 3; ti++)
                {
                    // Drain real window/focus/layout messages BEFORE the synthetic
                    // event. The real desktop pointer is not moved by RaiseMouse;
                    // pumping afterwards may legitimately deliver MouseLeave or
                    // Deactivate and clear the hover we are trying to inspect.
                    Application.DoEvents();
                    PreviewGeometrySnapshot hoverGeo = prod.LastGeometry;
                    PatternTrack expectedTrack = hoverGeo.Tracks[ti];
                    Rectangle tRect = expectedTrack.Rect;
                    Point tipPoint = new Point(tRect.Left + 4 - prod.ScrollOffset,
                        tRect.Top + expectedTrack.HeaderHeight + 30);
                    Point contentPoint = new Point(tipPoint.X + prod.ScrollOffset, tipPoint.Y);
                    PatternTrack actualHit = hoverGeo.TrackAtContent(contentPoint);
                    bool trackHit = hoverGeo.PatternRect.Contains(tipPoint) && actualHit != null
                        && actualHit.TrackId == expectedTrack.TrackId
                        && !expectedTrack.HeaderRow1Rect.Contains(contentPoint)
                        && !expectedTrack.HeaderRow2Rect.Contains(contentPoint)
                        && !expectedTrack.HeaderTitleRect.Contains(contentPoint)
                        && !hoverGeo.HScrollBarRect.Contains(tipPoint);
                    RaiseMouse(preview, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, tipPoint.X, tipPoint.Y, 0));
                    // Observe the synchronous production dispatch atomically.
                    tipTitles[ti] = prod.TipTextForTest;
                    tipHitsOk &= trackHit && (string)Field(prod, "_hoverId", BindingFlags.Instance | BindingFlags.NonPublic) == expectedTrack.TrackId;
                    Console.WriteLine("T276 hover dispatch index=" + ti + " point=" + tipPoint
                        + " hit=" + (actualHit == null ? "null" : actualHit.TrackId)
                        + " expected=" + expectedTrack.TrackId + " revision=" + hoverGeo.GeometryRevision
                        + " current=" + prod.LastGeometry.GeometryRevision + " tip=" + tipTitles[ti]);
                }
                bool tipsOk = tipHitsOk && tipTitles[0] == wideGeo.Tracks[0].FullTitle
                    && tipTitles[1] == wideGeo.Tracks[1].FullTitle
                    && tipTitles[2] == wideGeo.Tracks[2].FullTitle
                    && tipTitles[2].Length > 0;
                // Deterministically exercise the exact asynchronous ordering that
                // invalidated the previous Move -> DoEvents -> TipText assertion.
                PatternTrack cleanupTrack = prod.LastGeometry.Tracks[0];
                Point cleanupPoint = new Point(cleanupTrack.Rect.Left + 4 - prod.ScrollOffset,
                    cleanupTrack.Rect.Top + cleanupTrack.HeaderHeight + 30);
                RaiseMouse(preview, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, cleanupPoint.X, cleanupPoint.Y, 0));
                string beforeLeave = prod.TipTextForTest;
                long beforeLeaveRevision = prod.LastGeometry.GeometryRevision;
                bool queuedLeaveRan = false;
                string afterQueuedLeave = null;
                long afterLeaveRevision = -1;
                preview.BeginInvoke((MethodInvoker)delegate
                {
                    typeof(BeatmapPreview).GetMethod("OnMouseLeave", BindingFlags.Instance | BindingFlags.NonPublic)
                        .Invoke(preview, new object[] { EventArgs.Empty });
                    afterQueuedLeave = prod.TipTextForTest;
                    afterLeaveRevision = prod.LastGeometry.GeometryRevision;
                    queuedLeaveRan = true;
                });
                Application.DoEvents();
                Check("T276 queued MouseLeave clears a valid synthetic hover without layout drift",
                    beforeLeave == cleanupTrack.FullTitle && queuedLeaveRan && afterQueuedLeave == ""
                    && beforeLeaveRevision == afterLeaveRevision,
                    "before=" + beforeLeave + " after=" + afterQueuedLeave + " queued=" + queuedLeaveRan
                    + " revision=" + beforeLeaveRevision + "/" + afterLeaveRevision);
                RaiseMouse(preview, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, cleanupPoint.X, cleanupPoint.Y, 0));
                Check("T276 next Move restores the exact first-track hover after MouseLeave",
                    prod.TipTextForTest == cleanupTrack.FullTitle, prod.TipTextForTest);
                typeof(BeatmapPreview).GetMethod("OnLostFocus", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(preview, new object[] { EventArgs.Empty });
                bool lostFocusCleared = prod.TipTextForTest == "";
                RaiseMouse(preview, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, cleanupPoint.X, cleanupPoint.Y, 0));
                Check("T276 lost focus clears stale hover and next Move restores exact text",
                    lostFocusCleared && prod.TipTextForTest == cleanupTrack.FullTitle, prod.TipTextForTest);
                int menuDirtyBefore = project.Dirty ? 1 : 0;
                int menuUndoBefore = undo.Count(project, remaining.Id);
                Point menuPt = new Point(wideGeo.Tracks[1].Rect.Left + 4, wideGeo.Tracks[1].Rect.Top + wideGeo.Tracks[1].HeaderHeight + 25);
                Application.DoEvents();
                RaiseMouse(preview, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, menuPt.X, menuPt.Y, 0));
                ContextMenuStrip allFitMenu = host.SourceMenuForHost;
                bool menuOk = allFitMenu != null && allFitMenu.Visible && !preview.PatternCaptureForTest;
                if (allFitMenu != null) allFitMenu.Close();
                Application.DoEvents();
                Check("T276 all-fit: tooltip first/last/hidden + source menu visible, no Dirty/Undo/capture",
                    tipsOk && menuOk && (project.Dirty ? 1 : 0) == menuDirtyBefore
                    && undo.Count(project, remaining.Id) == menuUndoBefore,
                    "tips=" + string.Join("|", tipTitles) + " menu=" + menuOk + " dirty=" + project.Dirty);
                // 0 轨 host：disabled/empty 时清旧 pattern/tip/selection/offset，不保留旧提示。
                preview.SetPatternTracksForHost(new string[0], new string[0], new bool[0], new string[0]);
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                using (Bitmap zeroTrackShot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(zeroTrackShot, new Rectangle(0, 0, zeroTrackShot.Width, zeroTrackShot.Height));
                Check("T276 0 tracks: host clears old pattern/tip/capture/offset",
                    preview.PatternBoundsForHost.IsEmpty && prod.LastGeometry != null
                    && prod.LastGeometry.Tracks.Length == 0
                    && prod.LastGeometry.PatternBoundaryReason == PatternBoundaryReason.None
                    && prod.ScrollOffset == 0 && prod.SelectedTrackId == ""
                    && prod.TipTextForTest == "" && !preview.PatternCaptureForTest,
                    "rect=" + preview.PatternBoundsForHost + " tracks=" + (prod.LastGeometry == null ? -1 : prod.LastGeometry.Tracks.Length)
                    + " off=" + prod.ScrollOffset + " sel=" + prod.SelectedTrackId + " tip=" + prod.TipTextForTest);
                mf.RefreshPatternHostData();
                mf.UpdateSvTrackWidth();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                int wideW = preview.DefaultLaneWidth;
                Rectangle wideStage = preview.StageRect;
                int wideJudge = wideGeo.JudgeY;
                Rectangle wideFinal = wideGeo.FinalRect;
                Rectangle wideNote = wideGeo.NoteRect;

                // 可滚窄窗：overflow 时 viewport=available、content=内容宽；固定区/W/judge 不变。
                mf.ClientSize = new Size(Ui.S(1200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                using (Bitmap narrowShot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(narrowShot, new Rectangle(0, 0, narrowShot.Width, narrowShot.Height));
                PreviewGeometrySnapshot narrowGeo = prod == null ? null : prod.LastGeometry;
                bool narrowOverflow = narrowGeo != null && narrowGeo.Tracks.Length == 3
                    && narrowGeo.PatternContentWidth == 3 * narrowGeo.Tracks[0].Rect.Width
                    && narrowGeo.PatternViewportWidth < narrowGeo.PatternContentWidth
                    && narrowGeo.PatternViewportOperable
                    && narrowGeo.PatternRect.Width == narrowGeo.PatternViewportWidth
                    && narrowGeo.PatternRect.Left == preview.StageRect.Right + Math.Max(1, preview.DefaultLaneWidth / 2)
                    && preview.DefaultLaneWidth == wideW
                    && preview.StageRect.Width == wideStage.Width && preview.StageRect.Height == wideStage.Height
                    && narrowGeo.JudgeY == wideJudge
                    && narrowGeo.FinalRect.Size == wideFinal.Size && narrowGeo.NoteRect.Size == wideNote.Size;
                Check("T276 narrow: overflow viewport=available, W/final/note/judge fixed", narrowOverflow,
                    narrowGeo == null ? "null" : "viewport=" + narrowGeo.PatternViewportWidth
                    + " content=" + narrowGeo.PatternContentWidth + " rect=" + narrowGeo.PatternRect + " W=" + preview.DefaultLaneWidth + "/" + wideW + " oper=" + narrowGeo.PatternViewportOperable + " stage=" + preview.StageRect + "/" + wideStage + " judge=" + narrowGeo.JudgeY + "/" + wideJudge + " final=" + narrowGeo.FinalRect.Equals(wideFinal) + " note=" + narrowGeo.NoteRect.Equals(wideNote));
                // 溢出时真实 Shift+wheel 可滚动，offset clamp；恢复宽回 0。
                if (narrowGeo != null && narrowGeo.PatternViewportOperable)
                {
                    byte[] shift = new byte[256]; shift[0x10] = 0x80; SetKeyboardState(shift);
                    try
                    {
                        RaiseMouse(preview, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0,
                            narrowGeo.PatternRect.Left + 5, narrowGeo.PatternRect.Top + 40, 120));
                    }
                    finally { SetKeyboardState(new byte[256]); }
                    Application.DoEvents();
                }
                int narrowOffset = prod == null ? 0 : prod.ScrollOffset;
                bool offsetClamped = narrowOffset >= 0
                    && (narrowGeo == null || narrowOffset <= Math.Max(0, narrowGeo.PatternContentWidth - narrowGeo.PatternViewportWidth));
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                PreviewGeometrySnapshot restoreGeo = prod == null ? null : prod.LastGeometry;
                Check("T276 resize: offset clamped then reset 0 on all-fit restore",
                    offsetClamped && restoreGeo != null && restoreGeo.PatternContentWidth == restoreGeo.PatternViewportWidth
                    && !restoreGeo.PatternViewportOperable && prod.ScrollOffset == 0,
                    "narrowOff=" + narrowOffset + " restoreOff=" + (prod == null ? -1 : prod.ScrollOffset) + " bp=" + preview.ClientSize + " mf=" + mf.ClientSize + " geo=" + (restoreGeo == null ? "null" : restoreGeo.PatternViewportWidth + "/" + restoreGeo.PatternContentWidth + " reason=" + restoreGeo.PatternBoundaryReason));

                // 多层 + 长标题/隐藏层：内容变宽，fixed 区不变，overflow 可到末层。
                int t276LayersBefore = remaining.SvLayers == null ? 0 : remaining.SvLayers.Count;
                if (remaining.SvLayers == null) remaining.SvLayers = new List<SvLayerData>();
                remaining.SvLayers.Add(new SvLayerData("long-visible", "这是一个非常非常长的可见图层标题用于检查裁剪", 1, true, SvRuleKind.Restore));
                remaining.SvLayers.Add(new SvLayerData("long-hidden", "这是一个非常非常长的隐藏图层标题", 2, false, SvRuleKind.Restore));
                remaining.SvLayers.Add(new SvLayerData("long-visible2", "第七轨长标题可见层", 3, true, SvRuleKind.Restore));
                remaining.SvLayers.Add(new SvLayerData("long-hidden2", "第七轨长标题隐藏层", 4, false, SvRuleKind.Restore));
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(1200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                using (Bitmap multiShot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(multiShot, new Rectangle(0, 0, multiShot.Width, multiShot.Height));
                PreviewGeometrySnapshot multiGeo = prod == null ? null : prod.LastGeometry;
                bool multiOk = multiGeo != null && multiGeo.Tracks.Length == t276LayersBefore + 5
                    && multiGeo.PatternContentWidth == (t276LayersBefore + 5) * preview.DefaultLaneWidth
                    && preview.DefaultLaneWidth == wideW
                    && multiGeo.JudgeY == wideJudge
                    && multiGeo.FinalRect.Size == wideFinal.Size && multiGeo.NoteRect.Size == wideNote.Size;
                int multiOffset = prod == null ? 0 : prod.ScrollOffset;
                // 尝试到末层：Shift+wheel 多次
                for (int wi = 0; wi < 8 && multiGeo != null && multiGeo.PatternViewportOperable; wi++)
                {
                    byte[] shift = new byte[256]; shift[0x10] = 0x80; SetKeyboardState(shift);
                    try { RaiseMouse(preview, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0,
                        multiGeo.PatternRect.Left + 5, multiGeo.PatternRect.Top + 40, -120)); }
                    finally { SetKeyboardState(new byte[256]); }
                }
                Application.DoEvents();
                int multiEndOffset = prod == null ? 0 : prod.ScrollOffset;
                Check("T276 multilayer: +long/hidden tracks overflow, fixed unchanged, scroll reaches end",
                    multiOk && multiGeo.PatternViewportOperable
                    && multiGeo.PatternViewportWidth <= multiGeo.PatternContentWidth
                    && multiEndOffset >= multiOffset
                    && multiEndOffset == Math.Max(0, multiGeo.PatternContentWidth - multiGeo.PatternViewportWidth),
                    multiGeo == null ? "null" : "tracks=" + multiGeo.Tracks.Length + " viewport=" + multiGeo.PatternViewportWidth
                    + " content=" + multiGeo.PatternContentWidth + " off=" + multiOffset + "->" + multiEndOffset);
                if (remaining.SvLayers != null && remaining.SvLayers.Count >= t276LayersBefore + 4)
                    remaining.SvLayers.RemoveRange(t276LayersBefore, 4);
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();

                // 真实物理边界：极窄窗 status-only；toolbar WM 仍工作；首帧 pattern rect 空。
                PreviewGeometrySnapshot boundaryGeo = null;
                int[] boundaryWidths = new int[] { Ui.S(320), Ui.S(260), Ui.S(200) };
                for (int bi = 0; bi < boundaryWidths.Length; bi++)
                {
                    mf.ClientSize = new Size(boundaryWidths[bi], Ui.S(900));
                    mf.PerformLayout(); Application.DoEvents();
                    preview.RefreshHostPatternLayout();
                    mf.RefreshStatusForHost();
                    preview.Invalidate(); preview.Update(); Application.DoEvents();
                    using (Bitmap bShot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                        preview.DrawToBitmap(bShot, new Rectangle(0, 0, bShot.Width, bShot.Height));
                    boundaryGeo = prod == null ? null : prod.LastGeometry;
                    if (boundaryGeo != null && boundaryGeo.PatternBoundaryReason != PatternBoundaryReason.None) break;
                }
                bool boundaryOk = boundaryGeo != null && boundaryGeo.PatternRect.IsEmpty
                    && boundaryGeo.PatternBoundaryReason != PatternBoundaryReason.None
                    && !boundaryGeo.PatternViewportOperable
                    && preview.DefaultLaneWidth == wideW
                    && mf.StatusTextForTest.IndexOf("图案区") >= 0
                    && !preview.ToolbarRect.IsEmpty;
                Check("T276 physical boundary: pattern empty/status-only, W/toolbar intact", boundaryOk,
                    boundaryGeo == null ? "null" : "reason=" + boundaryGeo.PatternBoundaryReason + " rect=" + boundaryGeo.PatternRect
                    + " status=" + mf.StatusTextForTest);
                if (boundaryOk)
                {
                    IntPtr bpHandle = preview.Handle;
                    int wmDivBefore = preview.BeatDivisor;
                    Rectangle wmSlider = preview.SliderTrackRect;
                    int wmX = wmSlider.Left + wmSlider.Width * 3 / 4;
                    if (preview.DivisorAtX(wmX) == wmDivBefore) wmX = wmSlider.Left + 2;
                    SendMouseMessage(bpHandle, 0x0201, wmX, wmSlider.Top + wmSlider.Height / 2);
                    SendMouseMessage(bpHandle, 0x0200, wmX + 2, wmSlider.Top + wmSlider.Height / 2);
                    SendMouseMessage(bpHandle, 0x0202, wmX + 2, wmSlider.Top + wmSlider.Height / 2);
                    int wmDivAfter = preview.BeatDivisor;
                    int wmSpanBefore = (int)Math.Round(preview.PreviewSpanMs);
                    Rectangle wmZoom = preview.ZoomOutButtonRect;
                    SendMouseMessage(bpHandle, 0x0201, wmZoom.Left + wmZoom.Width / 2, wmZoom.Top + wmZoom.Height / 2);
                    SendMouseMessage(bpHandle, 0x0202, wmZoom.Left + wmZoom.Width / 2, wmZoom.Top + wmZoom.Height / 2);
                    Application.DoEvents();
                    int wmSpanAfter = (int)Math.Round(preview.PreviewSpanMs);
                    mf.RefreshStatusForHost();
                    Check("T276 boundary WM toolbar: slider/zoom change, no pattern capture, status kept",
                        wmDivAfter != wmDivBefore && wmSpanAfter != wmSpanBefore && !preview.PatternCaptureForTest
                        && mf.StatusTextForTest.IndexOf("图案区") >= 0,
                        "div=" + wmDivBefore + "->" + wmDivAfter + " span=" + wmSpanBefore + "->" + wmSpanAfter
                        + " status=" + mf.StatusTextForTest);
                }
                mf.ClientSize = new Size(Ui.S(1200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                preview.RefreshHostPatternLayout();
                preview.Invalidate(); preview.Update(); Application.DoEvents();
                pr = preview.PatternBoundsForHost;
                pgeo = prod == null ? null : prod.LastGeometry;
                bool pixelInPattern = false;
                if (!pr.IsEmpty)
                {
                    using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    {
                        preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                        Color c = pshot.GetPixel(pr.Left + Math.Min(4, Math.Max(0, pr.Width - 1)), pr.Top + Math.Min(4, Math.Max(0, pr.Height - 1)));
                        pixelInPattern = c.A > 0;
                    }
                }
                Check("T265 production: pattern area has actual WM_PAINT pixels", pixelInPattern, "");
                // T265 P1：commit/undo success must refresh BP tracks immediately.
                int undoBeforeImmediate = undo.Count(project, remaining.Id);
                BeatmapDoc commitCand = remaining.Clone("commit-pattern");
                commitCand.SvLayers.Add(new SvLayerData("commit-layer", "提交层", 2, true, SvRuleKind.Restore));
                string commitErr;
                bool commitOk = mf.TryCommitBeatmapEdit(commitCand, out commitErr);
                preview.Invalidate();
                preview.Update();
                Application.DoEvents();
                using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                Check("T265 production: commit refreshes BP tracks immediately",
                    commitOk && mf.PatternPainterForHost != null && mf.PatternPainterForHost.TrackCount == 4
                    && mf.PatternPainterForHost.LastGeometry.Tracks[3].FullTitle == "提交层",
                    commitErr + " tracks=" + (mf.PatternPainterForHost == null ? -1 : mf.PatternPainterForHost.TrackCount));
                bool undoOk = mf.TryUndoBeatmapEdit();
                preview.Invalidate();
                preview.Update();
                Application.DoEvents();
                using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                Check("T265 production: undo refreshes BP tracks immediately",
                    undoOk && mf.PatternPainterForHost != null && mf.PatternPainterForHost.TrackCount == 3
                    && mf.PatternPainterForHost.LastGeometry.Tracks[2].FullTitle == "生产隐藏层"
                    && undo.Count(project, remaining.Id) == undoBeforeImmediate,
                    "tracks=" + (mf.PatternPainterForHost == null ? -1 : mf.PatternPainterForHost.TrackCount));
                int undoAfterUndo = undo.Count(project, remaining.Id);

                // T265 P1：生产 pattern 区使用同次 grid/lines 快照绘制；grid 关不影响 note/tail。
                preview.PreviewSpanMs = 20000;
                preview.ScrollToTime(0);
                preview.NoteLinesVisible = true;
                preview.NoteTailLinesVisible = true;
                preview.NotesAndHeadsVisible = false;
                preview.BeatGridVisible = true;
                preview.Invalidate();
                preview.Update();
                Application.DoEvents();
                using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                MainFormPatternPainter gp = mf.PatternPainterForHost;
                bool gridDrawn = gp != null && gp.LastGrid != null && gp.LastGrid.GridVisible
                    && gp.LastGrid.HasValidLines && gp.LastGrid.Lines != null && gp.LastGrid.Lines.Count > 0
                    && gp.LastGrid.GridColors != null;
                bool notesDrawn = gp != null && gp.LastLines != null && gp.LastLines.RenderNotes
                    && gp.LastLines.NotePrimitives.Count > 0;
                bool tailsDrawn = gp != null && gp.LastLines != null && gp.LastLines.RenderTails
                    && gp.LastLines.TailPrimitives.Count > 0;
                Check("T265 production: pattern draws grid + note/tail from same snapshots",
                    gridDrawn && notesDrawn && tailsDrawn,
                    "grid=" + gridDrawn + " notes=" + notesDrawn + " tails=" + tailsDrawn
                    + " gv=" + (gp == null || gp.LastGrid == null ? "null" : gp.LastGrid.GridVisible + "/" + gp.LastGrid.HasValidLines + "/" + (gp.LastGrid.Lines == null ? -1 : gp.LastGrid.Lines.Count))
                    + " lv=" + (gp == null || gp.LastLines == null ? "null" : gp.LastLines.RenderNotes + "/" + gp.LastLines.RenderTails + "/" + (gp.LastLines.NotePrimitives == null ? -1 : gp.LastLines.NotePrimitives.Count)));
                CheckHostTimelinePixels(preview, gp);
                preview.BeatGridVisible = false;
                using (Bitmap gridOffFrame = OaBitmap(preview))
                {
                    bool gridOff = gp.LastGrid != null && !gp.LastGrid.GridVisible;
                    bool linesStill = gp.LastLines != null && gp.LastLines.RenderNotes
                        && gp.LastLines.RenderTails && gp.LastLines.NotePrimitives.Count > 0;
                    Check("T265 production: grid off does not suppress note/tail", gridOff && linesStill,
                        "gridOff=" + gridOff + " lines=" + linesStill);
                }
                preview.BeatGridVisible = true;
                preview.NotesAndHeadsVisible = true;
                // The idle palette excludes the white outline of a selected track.
                mf.ResetSvTrackTransientState();
                mf.RefreshSvTrackHost();
                CheckHostPatternPalette(preview, gp);
                Paint(preview);
                pgeo = gp.LastGeometry;
                pr = pgeo.PatternRect;

                // T269：Unsupported 可见只读提示，输入禁用。
                if (remaining != null && remaining.SvLayers != null)
                {
                    remaining.SvUnsupported = true;
                    mf.RefreshSvTrackHost();
                    preview.Invalidate(); preview.Update(); Application.DoEvents();
                    int usOff = gp.ScrollOffset;
                    RaiseMouse(preview, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, pr.Left + 5, pr.Top + 5, 120));
                    Application.DoEvents();
                    Check("T269 production: unsupported SV visible read-only message, input disabled",
                        gp.UnsupportedMessageForTest.IndexOf("未知 SV 数据版本") >= 0
                        && gp.ScrollOffset == usOff, "msg=" + gp.UnsupportedMessageForTest);
                    remaining.SvUnsupported = false;
                    mf.RefreshSvTrackHost();
                    preview.Invalidate(); preview.Update(); Application.DoEvents();
                }
                preview.BeatGridVisible = true;

                // Use the current body, below the header buttons and range controls.
                // Display settings changed during fixture setup. Start the input checks clean.
                project.Dirty = false;
                List<SvLayerData> inputLayers = remaining.SvLayers;
                string inputLayout = remaining.ControlLayout;
                Paint(preview);
                pgeo = prod.LastGeometry;
                Rectangle inputBody = HostPatternBody(pgeo);
                Point bodyPoint = new Point(inputBody.Left + inputBody.Width / 2,
                    inputBody.Top + inputBody.Height / 2);
                int undoBeforeMenu = undo.Count(project, remaining.Id);
                bool dirtyBeforeMenu = project.Dirty;
                RaiseMouse(preview, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, bodyPoint.X, bodyPoint.Y, 0));
                Application.DoEvents();
                ContextMenuStrip sourceMenu = host.SourceMenuForHost;
                bool menuOpen = sourceMenu != null && sourceMenu.Visible;
                if (sourceMenu != null) sourceMenu.Close();
                Application.DoEvents();
                Check("T265 production: scrollable pattern body opens its source menu, no capture/Dirty/Undo",
                    menuOpen && !preview.PatternCaptureForTest
                    && project.Dirty == dirtyBeforeMenu && undo.Count(project, remaining.Id) == undoBeforeMenu,
                    "menu=" + menuOpen + " capture=" + preview.PatternCaptureForTest);

                preview.SeekMappingTime(2000);
                int timeBefore = preview.TimeAtJudgeLine;
                int offsetBefore = prod.ScrollOffset;
                byte[] shiftState = new byte[256]; shiftState[0x10] = 0x80; SetKeyboardState(shiftState);
                try { RaiseMouse(preview, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, bodyPoint.X, bodyPoint.Y, -120)); }
                finally { SetKeyboardState(new byte[256]); }
                Application.DoEvents();
                int shiftedOffset = prod.ScrollOffset;
                int shiftedTime = preview.TimeAtJudgeLine;
                RaiseMouse(preview, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, bodyPoint.X, bodyPoint.Y, 120));
                Application.DoEvents();
                Check("T265 production: Shift+wheel scrolls tracks, plain wheel seeks the chart",
                    shiftedOffset > offsetBefore && shiftedTime == timeBefore
                    && prod.ScrollOffset == shiftedOffset && preview.TimeAtJudgeLine < timeBefore,
                    "offset=" + offsetBefore + "->" + shiftedOffset + "->" + prod.ScrollOffset
                    + " time=" + timeBefore + "->" + shiftedTime + "->" + preview.TimeAtJudgeLine);
                Check("T265 production: painting/scrolling writes no model/Dirty/Undo",
                    !project.Dirty && ReferenceEquals(remaining.SvLayers, inputLayers)
                    && remaining.ControlLayout == inputLayout && undo.Count(project, remaining.Id) == undoAfterUndo,
                    "dirty=" + project.Dirty + " undo=" + undo.Count(project, remaining.Id));
                Check("T265 production: commit/undo change exactly one history step",
                    undoAfterUndo == undoBeforeImmediate, "undo=" + undoAfterUndo + " base=" + undoBeforeImmediate);
                string patternProject = Path.Combine(dir, "host_pattern.svproj");
                ProjectFile.Save(project, patternProject);
                Doc reopened = ProjectFile.Load(patternProject);
                bool layerPersisted = false;
                if (reopened != null && reopened.Beatmaps != null)
                    foreach (BeatmapDoc b in reopened.Beatmaps)
                        if (b.SvLayers != null)
                            foreach (SvLayerData l in b.SvLayers)
                                if (l.Id == "host-visible" && l.Name == "生产可见层") layerPersisted = true;
                Check("T265 production: actual layers save/reopen", layerPersisted, "");
                Check("T265 production: scrollable viewport marked operable",
                    pgeo != null && pgeo.PatternContentWidth > pgeo.PatternViewportWidth
                    && pgeo.PatternViewportOperable, "operable=" + (pgeo == null ? "null" : pgeo.PatternViewportOperable + "/" + pgeo.PatternContentWidth + ">" + pgeo.PatternViewportWidth + " reason=" + pgeo.PatternBoundaryReason));
                // T265 P2：真实 reembed：旧 BP detach/停止，新 BP 复用同一 painter 并重建 tracks。
                BeatmapPreview oldPreview = preview;
                MainFormPatternPainter oldPainter = prod;
                Paint(oldPreview);
                PreviewGeometrySnapshot oldGeometry = oldPainter.LastGeometry;
                Point statePoint = Point.Empty;
                string selectedTrack = "";
                foreach (PatternTrack stateTrack in oldGeometry.Tracks)
                {
                    if (stateTrack.Kind != PatternTrackKind.Layer) continue;
                    Rectangle title = stateTrack.HeaderTitleRect;
                    title.Offset(-oldPainter.ScrollOffset, 0);
                    title = Rectangle.Intersect(oldGeometry.PatternRect, title);
                    if (title.Width <= 0 || title.Height <= 0) continue;
                    statePoint = new Point(title.Left + title.Width / 2, title.Top + title.Height / 2);
                    selectedTrack = stateTrack.TrackId;
                    break;
                }
                RaiseMouse(oldPreview, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, statePoint.X, statePoint.Y, 0));
                RaiseMouse(oldPreview, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, statePoint.X, statePoint.Y, 0));
                Application.DoEvents();
                int stateOffset = oldPainter.ScrollOffset;
                string stateSelected = oldPainter.SelectedTrackId;
                BeatmapPreview fresh = new BeatmapPreview();
                mf.EmbedBeatmapView(fresh);
                Application.DoEvents();
                fresh.Invalidate();
                fresh.Update();
                Application.DoEvents();
                using (Bitmap rshot = new Bitmap(Math.Max(1, fresh.Width), Math.Max(1, fresh.Height)))
                    fresh.DrawToBitmap(rshot, new Rectangle(0, 0, rshot.Width, rshot.Height));
                int oldPaintCount = oldPainter.PaintCount;
                bool oldDetached = oldPreview.PatternPainter == null && oldPreview.IsDisposed;
                bool samePainter = fresh.PatternPainter == oldPainter && mf.PatternPainterForHost == oldPainter;
                bool detachCleared = oldPainter.ScrollOffset == 0 && oldPainter.SelectedTrackId == "";
                oldPreview.Invalidate();
                oldPreview.Update();
                Application.DoEvents();
                Check("T265 production: reembed detaches old BP painter, clears state, stops callbacks",
                    oldDetached && samePainter && oldPainter.PaintCount == oldPaintCount
                    && detachCleared && stateOffset > 0 && selectedTrack.Length > 0 && stateSelected == selectedTrack
                    && fresh.PatternBoundsForHost.Width > 0
                    && oldPainter.LastGeometry != null
                    && oldPainter.LastGeometry.Tracks.Any(track => track.TrackId == "host-visible"),
                    "oldDetached=" + oldDetached + " same=" + samePainter + " state=" + stateOffset + "/" + stateSelected
                    + " cleared=" + detachCleared);
                Point freshMenuPoint = new Point(fresh.PatternBoundsForHost.Left + Math.Min(5, Math.Max(0, fresh.PatternBoundsForHost.Width - 1)),
                    fresh.PatternBoundsForHost.Top + Math.Min(5, Math.Max(0, fresh.PatternBoundsForHost.Height - 1)));
                RaiseMouse(fresh, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, freshMenuPoint.X, freshMenuPoint.Y, 0));
                Application.DoEvents();
                ContextMenuStrip reMenu = host.SourceMenuForHost;
                bool reMenuOpen = reMenu != null && reMenu.Visible;
                if (reMenu != null) reMenu.Close();
                Application.DoEvents();
                Check("T265 production: reembed keeps hidden host parent and source menu open",
                    host.Parent != null && !host.Visible && reMenuOpen && !fresh.PatternCaptureForTest,
                    "parent=" + (host.Parent == null ? "null" : "ok") + " menu=" + reMenuOpen);
                preview = fresh;
                MethodInfo newTabPattern = typeof(MainForm).GetMethod("NewBeatmapTab", priv);
                if (newTabPattern != null) newTabPattern.Invoke(mf, null);
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                preview.Invalidate();
                preview.Update();
                Application.DoEvents();
                using (Bitmap pshot = new Bitmap(Math.Max(1, preview.Width), Math.Max(1, preview.Height)))
                    preview.DrawToBitmap(pshot, new Rectangle(0, 0, pshot.Width, pshot.Height));
                Check("T265 production: new tab shows only base track, old layers cleared",
                    mf.PatternPainterForHost != null && mf.PatternPainterForHost.TrackCount == 1
                    && mf.PatternPainterForHost.LastGeometry != null
                    && !mf.PatternPainterForHost.LastGeometry.PatternViewportOperable,
                    "tracks=" + (mf.PatternPainterForHost == null ? -1 : mf.PatternPainterForHost.TrackCount));
                MainFormPatternPainter tipPainter = mf.PatternPainterForHost;
                mf.Dispose();
                Check("T269 production: MainForm Dispose releases painter ToolTip",
                    tipPainter != null && tipPainter.TipDisposedForTest, "");

            RunT287EditFlow();
                Console.WriteLine("---- 68. S1.1-04A host/menu/provider ----");
            }
            finally
            {
                try
                {
                    BindingFlags p = BindingFlags.Instance | BindingFlags.NonPublic;
                    List<Doc> docs = (List<Doc>)typeof(MainForm).GetField("_docs", p).GetValue(mf);
                    foreach (Doc d in docs) if (d != null) d.Dirty = false;
                }
                catch { }
                try { mf.Dispose(); } catch { }
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        static void CheckHostTimelinePixels(BeatmapPreview preview, MainFormPatternPainter painter)
        {
            // Read the production GDI paint directly. DrawToBitmap can capture the GPU
            // child window over the parent's GDI result when hardware preview is active.
            preview.BeatGridVisible = false;
            preview.NoteLinesOpacity = 0;
            preview.NoteTailLinesOpacity = 0;
            using (Bitmap off = OaBitmap(preview))
            {
                PreviewGeometrySnapshot geo = painter.LastGeometry;
                Rectangle body = HostPatternBody(geo);
                preview.BeatGridVisible = true;
                bool gridInk;
                using (Bitmap grid = OaBitmap(preview))
                    gridInk = HostTimelineInk(preview, geo, body, painter.LastGrid.Lines.Select(line => line.Time),
                        p => off.GetPixel(p.X, p.Y).ToArgb() != grid.GetPixel(p.X, p.Y).ToArgb());
                preview.BeatGridVisible = false;
                preview.NoteLinesOpacity = .5;
                bool headInk, tailInk;
                using (Bitmap halfHead = OaBitmap(preview))
                {
                    bool halfAlpha = painter.LastDrawnAlphas.Contains(100);
                    preview.NoteLinesOpacity = 1;
                    using (Bitmap fullHead = OaBitmap(preview))
                    {
                        headInk = halfAlpha && painter.LastDrawnAlphas.Contains(200)
                            && HostLineOpacity(preview, geo, body, painter.LastLines.NotePrimitives, off, halfHead, fullHead);
                        preview.NoteTailLinesOpacity = .5;
                        using (Bitmap halfTail = OaBitmap(preview))
                        {
                            bool halfTailAlpha = painter.LastLines.TailPrimitives.Any(line => line.Alpha == 100);
                            preview.NoteTailLinesOpacity = 1;
                            using (Bitmap fullTail = OaBitmap(preview))
                                tailInk = halfTailAlpha && painter.LastLines.TailPrimitives.Any(line => line.Alpha == 200)
                                    && HostLineOpacity(preview, geo, body, painter.LastLines.TailPrimitives, fullHead, halfTail, fullTail);
                        }
                    }
                }
                Check("T265 production: pattern pixels contain grid/note/tail ink", gridInk && headInk && tailInk,
                    "grid=" + gridInk + " note=" + headInk + " tail=" + tailInk + " body=" + body);
                Check("T269 production: note-line ink scales at 0/50/100 and follows preview time", headInk, "");
                Check("T269 production: tail-line ink scales independently at 0/50/100", tailInk, "");
            }
            preview.BeatGridVisible = true;
        }

        static Rectangle HostPatternBody(PreviewGeometrySnapshot geo)
        {
            Rectangle view = geo.PatternRect;
            int top = view.Top + geo.Tracks[0].HeaderHeight;
            int bottom = geo.HScrollBarRect.IsEmpty ? view.Bottom : geo.HScrollBarRect.Top;
            return Rectangle.FromLTRB(view.Left, top, view.Right, bottom);
        }

        static bool HostTimelineInk(BeatmapPreview preview, PreviewGeometrySnapshot geo,
            Rectangle body, IEnumerable<double> times, Func<Point, bool> pixel)
        {
            foreach (double time in times)
            {
                double y = preview.YOf(time);
                if (Math.Abs(y - geo.YOf(time)) > 1 || y <= body.Top + 3 || y >= body.Bottom - 3) continue;
                int center = (int)Math.Round(y);
                for (int x = body.Left + 4; x < body.Right - 4; x += 3)
                    for (int row = center - 2; row <= center + 2; row++)
                        if (pixel(new Point(x, row))) return true;
            }
            return false;
        }

        static int HostColorDistance(Color a, Color b)
        {
            return Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
        }

        static bool HostLineOpacity(BeatmapPreview preview, PreviewGeometrySnapshot geo, Rectangle body,
            IEnumerable<PreviewLinePrimitive> lines, Bitmap off, Bitmap half, Bitmap full)
        {
            foreach (PreviewLinePrimitive line in lines)
            {
                if (HostTimelineInk(preview, geo, body, new[] { line.TimeMs }, p =>
                {
                    Color background = off.GetPixel(p.X, p.Y);
                    Color halfInk = half.GetPixel(p.X, p.Y);
                    Color fullInk = full.GetPixel(p.X, p.Y);
                    int halfChange = HostColorDistance(background, halfInk);
                    return halfChange > 4 && HostColorDistance(background, fullInk) > halfChange
                        && HostColorDistance(fullInk, line.Color) < HostColorDistance(halfInk, line.Color);
                })) return true;
            }
            return false;
        }

        static bool HostDarkPatternPalette(Bitmap image, PreviewGeometrySnapshot geo, Rectangle body, int offset,
            out string detail)
        {
            detail = "body=" + body + " scrollbar=" + geo.HScrollBarRect;
            Color[] fills = { BeatmapPreview.PatternStageColor, BeatmapPreview.PatternTrackHoverColor,
                BeatmapPreview.PatternTrackSelectedColor };
            Rectangle header = geo.Tracks[0].HeaderRow2Rect;
            header.Offset(-offset, 0);
            header = Rectangle.Intersect(header, geo.PatternRect);
            bool headerFill = false;
            for (int x = header.Left + 1; x < header.Right - 1; x++)
                if (fills.Any(fill => fill.ToArgb() == image.GetPixel(x, header.Top + 1).ToArgb()))
                { headerFill = true; break; }

            Rectangle scroll = geo.HScrollBarRect;
            if (scroll.IsEmpty) return false;
            Color scrollPixel = image.GetPixel(scroll.Left + scroll.Width / 2, scroll.Top + scroll.Height / 2);
            bool scrollFill = scrollPixel.ToArgb() == BeatmapPreview.PatternScrollTrackColor.ToArgb()
                || scrollPixel.ToArgb() == BeatmapPreview.PatternScrollThumbColor.ToArgb();

            int boundaryX = geo.Tracks[1].Rect.Left - offset;
            if (boundaryX < body.Left + 4 || boundaryX >= body.Right - 4) return false;
            Color leftFill = HostIdleTrackColor(geo.Tracks[0].Visible);
            Color rightFill = HostIdleTrackColor(geo.Tracks[1].Visible);
            int clean = 0, sampled = 0;
            for (int y = body.Top + 4; y < body.Bottom - 4; y += 7)
            {
                sampled++;
                Color left = image.GetPixel(boundaryX - 3, y);
                Color right = image.GetPixel(boundaryX + 3, y);
                Color leftEdge = image.GetPixel(boundaryX - 1, y);
                Color rightEdge = image.GetPixel(boundaryX, y);
                // GDI can blend a fill's outer pixel. Compare the edge to the
                // neighboring track surface and reject a distinct divider color.
                if (HostColorDistance(leftFill, left) <= 3 && HostColorDistance(rightFill, right) <= 3
                    && HostColorDistance(left, leftEdge) <= 9
                    && HostColorDistance(right, rightEdge) <= 9
                    && leftEdge.ToArgb() != BeatmapPreview.PatternStageEdgeColor.ToArgb()
                    && rightEdge.ToArgb() != BeatmapPreview.PatternStageEdgeColor.ToArgb()) clean++;
            }
            detail += " header=" + headerFill + " scrollPixel=" + scrollPixel.ToArgb()
                + " clean boundary=" + clean + "/" + sampled
                + " boundary samples=" + image.GetPixel(boundaryX - 1, body.Top + 4).ToArgb()
                + "/" + image.GetPixel(boundaryX, body.Top + 4).ToArgb();
            return headerFill && scrollFill && sampled > 0 && clean * 2 > sampled;
        }

        static Color HostIdleTrackColor(bool visible)
        {
            if (visible) return BeatmapPreview.PatternStageColor;
            Color hidden = BeatmapPreview.PatternHiddenTrackColor;
            Color background = BeatmapPreview.PatternBgColor;
            int opacity = hidden.A;
            int inverse = 255 - opacity;
            return Color.FromArgb(
                (hidden.R * opacity + background.R * inverse + 127) / 255,
                (hidden.G * opacity + background.G * inverse + 127) / 255,
                (hidden.B * opacity + background.B * inverse + 127) / 255);
        }

        static void CheckHostPatternPalette(BeatmapPreview preview, MainFormPatternPainter painter)
        {
            preview.BeatGridVisible = false;
            preview.NoteLinesOpacity = 0;
            using (Bitmap frame = OaBitmap(preview))
            {
                PreviewGeometrySnapshot geo = painter.LastGeometry;
                Rectangle body = HostPatternBody(geo);
                string detail;
                bool palette = HostDarkPatternPalette(frame, geo, body, painter.ScrollOffset, out detail);
                Check("T269 production: pattern body, header and scrollbar use their dark palette", palette, detail);
            }
            preview.NoteLinesOpacity = 1;
            preview.BeatGridVisible = true;
        }

        // Exercise the real MainForm transition methods. Layout/reset must never resolve
        // the new Current against the previous project's still-loaded tab arrays.
        static void RunHostProjectTransitions(string sample)
        {
            BindingFlags p = BindingFlags.Instance | BindingFlags.NonPublic;
            OsuChart chart = OsuChart.Load(sample);
            for (int scenario = 0; scenario < 5; scenario++)
            {
                MainForm mf = new MainForm();
                List<Doc> docs = (List<Doc>)Field(mf, "_docs", p);
                try
                {
                    mf.StartPosition = FormStartPosition.Manual;
                    mf.Location = new Point(-20000, -20000);
                    mf.Show();
                    mf.SwitchView(MainForm.EditorView.Beatmap);
                    mf.LoadBeatmapFile(sample);
                    Doc a = mf.SvTrackProject;
                    BeatmapDoc aMap = mf.CurrentBeatmapDoc();
                    aMap.SvLayers.Add(new SvLayerData("project-a-only", "A 独有图层", 0, true, SvRuleKind.Restore));
                    mf.RefreshSvTrackHost();
                    // Eliminate unrelated restore state; all fixtures stay in this isolated process.
                    docs.Clear();
                    docs.Add(a);
                    typeof(MainForm).GetField("_docIndex", p).SetValue(mf, 0);
                    Doc b = HostTransitionDoc("B", chart);
                    Doc c = HostTransitionDoc("C", chart);
                    if (scenario != 4) { docs.Add(b); docs.Add(c); }
                    int initial = scenario == 2 ? 2 : scenario == 3 ? 1 : 0;
                    typeof(MainForm).GetField("_docIndex", p).SetValue(mf, initial);
                    typeof(MainForm).GetMethod("LoadBeatmapTabsFromDoc", p).Invoke(mf, null);
                    typeof(MainForm).GetMethod("LoadBeatmapPreviewForCurrentTab", p).Invoke(mf, null);
                    Application.DoEvents();
                    BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", p);
                    List<Doc> before = new List<Doc>(docs);
                    List<BeatmapDoc[]> maps = new List<BeatmapDoc[]>();
                    List<string[]> ids = new List<string[]>();
                    List<int> active = new List<int>();
                    foreach (Doc d in before)
                    {
                        d.Dirty = false;
                        maps.Add(d.Beatmaps.ToArray());
                        List<string> docIds = new List<string>();
                        foreach (BeatmapDoc bm in d.Beatmaps) docIds.Add(bm.Id);
                        ids.Add(docIds.ToArray());
                        active.Add(d.ActiveBeatmap);
                        undo.Push(d, d.Beatmaps[0]);
                    }
                    string label;
                    Doc expected;
                    Doc closed = null;
                    if (scenario == 0)
                    {
                        label = "switch A to B";
                        expected = b;
                        typeof(MainForm).GetMethod("SwitchDoc", p).Invoke(mf, new object[] { 1 });
                    }
                    else if (scenario == 1)
                    {
                        label = "new project after loaded A";
                        typeof(MainForm).GetMethod("NewDoc", p).Invoke(mf, null);
                        expected = docs[docs.Count - 1];
                        bool ownBlank = expected.Beatmaps.Count == 1
                            && string.IsNullOrEmpty(expected.Beatmaps[0].ChartPath)
                            && expected.Beatmaps[0].Id != aMap.Id && !expected.Dirty;
                        Check("04A host transitions: new project remains own blank", ownBlank,
                            "maps=" + expected.Beatmaps.Count + " dirty=" + expected.Dirty
                            + " path=" + (expected.Beatmaps.Count == 0 ? "" : expected.Beatmaps[0].ChartPath)
                            + " id=" + expected.Beatmaps[0].Id + " old=" + aMap.Id);
                    }
                    else
                    {
                        int closeIndex = scenario == 3 ? 1 : 0;
                        closed = docs[closeIndex];
                        label = scenario == 2 ? "close preceding noncurrent" : scenario == 3 ? "close current middle" : "close last project";
                        expected = scenario == 2 || scenario == 3 ? c : null;
                        bool ok = (bool)typeof(MainForm).GetMethod("CloseDocAt", p).Invoke(mf, new object[] { closeIndex });
                        Check("04A host transitions: " + label + " succeeds", ok, "");
                        if (scenario == 4)
                        {
                            expected = docs[0];
                            Check("04A host transitions: final close creates one own blank project",
                                docs.Count == 1 && !object.ReferenceEquals(expected, a)
                                && expected.Beatmaps.Count == 1 && string.IsNullOrEmpty(expected.Beatmaps[0].ChartPath)
                                && !expected.Dirty, "maps=" + expected.Beatmaps.Count);
                        }
                    }
                    Application.DoEvents();
                    Check("04A host transitions: " + label + " current identity",
                        object.ReferenceEquals(mf.SvTrackProject, expected), "");
                    BeatmapPreview hpv = (BeatmapPreview)Field(mf, "_beatmapPreview", p);
                    if (hpv != null) Paint(hpv);
                    MainFormPatternPainter painter = mf.PatternPainterForHost;
                    PreviewGeometrySnapshot live = hpv == null ? null : hpv.BuildPatternGeometrySnapshot();
                    bool ownHost = hpv != null && painter != null && ReferenceEquals(hpv.PatternPainter, painter)
                        && live.PatternContentWidth == live.W && painter.ScrollOffset == 0 && painter.SelectedTrackId == ""
                        && live.Tracks.All(track => track.Kind == PatternTrackKind.OsuBase) && live.BarCount == 0;
                    BeatmapDoc activeMap = mf.CurrentBeatmapDoc();
                    if (scenario == 1 || scenario == 4)
                    {
                        BeatmapDoc blankMap = expected.CurrentBeatmap;
                        Check("04A host transitions: " + label + " shows its own blank chart and clears old layers",
                            ownHost && !hpv.HasBeatmap && activeMap == null && blankMap != null && blankMap.Id != aMap.Id
                            && blankMap.SvLayers.Count == 1 && blankMap.SvLayers[0].Name == "图层1"
                            && blankMap.SvLayers[0].MappingItemCount == 0 && string.IsNullOrEmpty(blankMap.ChartText)
                            && !live.PatternViewportOperable && mf.StatusTextForTest.Contains("空白页签"),
                            "ownHost=" + ownHost + " status=" + mf.StatusTextForTest);
                    }
                    else
                    {
                        Check("04A host transitions: " + label + " keeps production pattern painter/base",
                            ownHost && hpv.HasBeatmap && live.Tracks.Length == 1 && painter.TrackCount == 1
                            && !live.PatternRect.IsEmpty && ReferenceEquals(activeMap, expected.CurrentBeatmap)
                            && hpv.Chart.SourceText == activeMap.ChartText && hpv.Chart.SourceText != aMap.ChartText,
                            "tracks=" + (painter == null ? -1 : painter.TrackCount) + " status=" + mf.StatusTextForTest);
                    }
                    bool intact = true;
                    string intactDetail = "";
                    for (int i = 0; i < before.Count; i++)
                    {
                        Doc d = before[i];
                        bool isClosed = object.ReferenceEquals(d, closed);
                        if (!isClosed)
                        {
                            bool docOk = d.Beatmaps.Count == maps[i].Length && d.ActiveBeatmap == active[i] && !d.Dirty;
                            intact &= docOk;
                            if (!docOk) intactDetail += "doc" + i + ":maps=" + d.Beatmaps.Count + "/" + maps[i].Length
                                + ",active=" + d.ActiveBeatmap + "/" + active[i] + ",dirty=" + d.Dirty + ";";
                            for (int j = 0; j < maps[i].Length && j < d.Beatmaps.Count; j++)
                            {
                                bool mapOk = object.ReferenceEquals(d.Beatmaps[j], maps[i][j])
                                    && d.Beatmaps[j].Id == ids[i][j];
                                intact &= mapOk;
                                if (!mapOk) intactDetail += "map" + i + "." + j + " ref/id;";
                            }
                        }
                        bool undoOk = undo.Count(d, maps[i][0].Id) == (isClosed ? 0 : 1);
                        intact &= undoOk;
                        if (!undoOk) intactDetail += "undo" + i + "=" + undo.Count(d, maps[i][0].Id) + ";";
                    }
                    Check("04A host transitions: " + label + " preserves maps/active/dirty/undo", intact, intactDetail);
                }
                finally
                {
                    foreach (Doc d in docs) if (d != null) d.Dirty = false;
                    BeatmapPreview disposedPreview = (BeatmapPreview)Field(mf, "_beatmapPreview", p);
                    mf.Dispose();
                    Check("04A host transitions: Dispose detaches production pattern painter",
                        disposedPreview == null || disposedPreview.PatternPainter == null, "");
                }
            }
        }

        static Doc HostTransitionDoc(string name, OsuChart chart)
        {
            Doc d = new Doc();
            d.Sheets.Add(new Sheet(name));
            BeatmapDoc bm = new BeatmapDoc(name);
            bm.ChartPath = chart.Path;
            bm.ChartText = chart.SourceText + "\n// project " + name;
            bm.AudioFilename = chart.AudioFilename;
            d.Beatmaps.Add(bm);
            d.BeatmapTabs.Add(new BeatmapTabRef(bm.Id, name, chart.Path));
            return d;
        }

        /// <summary>T215 取证专用（仅 env=1 时调用）：真实可见窗口 175% screen-copy；不改产品语义。</summary>
        static void SaveT215Evidence(MainForm mf, SvTrackHost host)
        {
            string outDir = Path.Combine(System.IO.Path.GetTempPath(), "screenshots", "t215_menu");
            Directory.CreateDirectory(outDir);
            mf.StartPosition = FormStartPosition.Manual;
            mf.Location = new Point(20, 20);
            mf.ClientSize = new Size(Ui.S(1100), Ui.S(800));
            mf.TopMost = true;
            mf.Show();
            mf.Activate();
            Application.DoEvents();
            mf.UpdateSvTrackWidth();
            Application.DoEvents();
            System.Threading.Thread.Sleep(300);

            BindingFlags p = BindingFlags.Instance | BindingFlags.NonPublic;
            BeatmapPreview preview = (BeatmapPreview)Field(mf, "_beatmapPreview", p);
            Rectangle hs = host.StageAreaForTest();
            Rectangle bp = preview.StageRect;
            Rectangle app = mf.RectangleToScreen(mf.ClientRectangle);
            Point hostTop = host.PointToScreen(new Point(0, hs.Top));
            Point hostBottom = host.PointToScreen(new Point(0, hs.Bottom));
            Point bpLeft = preview.PointToScreen(new Point(bp.Left, bp.Top));
            Point hostLeft = host.PointToScreen(new Point(0, 0));
            Point hostRight = host.PointToScreen(new Point(host.Width, 0));
            int left = Math.Min(bpLeft.X, hostLeft.X);
            int right = Math.Max(hostRight.X, bpLeft.X + bp.Width);
            Rectangle shotRect = new Rectangle(app.Left, app.Top, app.Width, app.Height);
            using (Bitmap b = new Bitmap(Math.Max(1, shotRect.Width), Math.Max(1, shotRect.Height)))
            {
                using (Graphics g = Graphics.FromImage(b))
                {
                    g.CopyFromScreen(shotRect.Left, shotRect.Top, 0, 0, b.Size);
                    using (Pen pen = new Pen(Color.Red, Math.Max(2f, Ui.Sf(1f))))
                    {
                        int y1 = hostTop.Y - shotRect.Top;
                        int y2 = hostBottom.Y - shotRect.Top;
                        int x1 = Math.Max(0, left - shotRect.Left);
                        int x2 = Math.Min(b.Width - 1, right - shotRect.Left);
                        g.DrawLine(pen, x1, y1, x2, y1);
                        g.DrawLine(pen, x1, y2, x2, y2);
                    }
                }
                b.Save(Path.Combine(outDir, "t215_stage_alignment.png"), System.Drawing.Imaging.ImageFormat.Png);
            }

            ContextMenuStrip menu = host.CreateSourceMenuForTest();
            menu.Show(host.PointToScreen(new Point(0, Ui.S(80))));
            Application.DoEvents();
            System.Threading.Thread.Sleep(300);
            Rectangle mr = menu.Bounds;
            Rectangle display = Rectangle.Union(app, mr);
            display.Inflate(Ui.S(8), Ui.S(8));
            Rectangle screenBounds = Screen.PrimaryScreen.Bounds;
            int dx = Math.Max(screenBounds.Left, display.Left);
            int dy = Math.Max(screenBounds.Top, display.Top);
            int dr = Math.Min(screenBounds.Right, display.Right);
            int db = Math.Min(screenBounds.Bottom, display.Bottom);
            Rectangle menuShot = new Rectangle(dx, dy, Math.Max(1, dr - dx), Math.Max(1, db - dy));
            using (Bitmap b = new Bitmap(menuShot.Width, menuShot.Height))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.CopyFromScreen(menuShot.Left, menuShot.Top, 0, 0, b.Size);
                b.Save(Path.Combine(outDir, "t215_source_menu.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            menu.Close();
            Application.DoEvents();
            using (Bitmap b = new Bitmap(app.Width, app.Height))
            using (Graphics g = Graphics.FromImage(b))
            {
                g.CopyFromScreen(app.Left, app.Top, 0, 0, b.Size);
                b.Save(Path.Combine(outDir, "t215_source_menu_cancelled.png"), System.Drawing.Imaging.ImageFormat.Png);
            }
            mf.TopMost = false;
            mf.Location = new Point(-20000, -20000);
            Application.DoEvents();
        }

        static void RaiseMouse(Control c, string method, MouseEventArgs e)
        {
            MethodInfo m = typeof(Control).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic);
            if (m != null) m.Invoke(c, new object[] { e });
        }

        static ToolStripMenuItem FindMenuItem(ContextMenuStrip menu, string id)
        {
            if (menu == null || string.IsNullOrEmpty(id)) return null;
            foreach (ToolStripItem item in menu.Items)
            {
                ToolStripMenuItem mi = item as ToolStripMenuItem;
                if (mi != null && string.Equals(mi.Tag as string, id, StringComparison.Ordinal)) return mi;
            }
            return null;
        }

        static bool MenuContains(ContextMenuStrip menu, string text)
        {
            foreach (ToolStripItem item in menu.Items)
                if (item.Text != null && item.Text.IndexOf(text, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static string MenuDebug(ToolStripMenuItem ok, ToolStripMenuItem empty, ToolStripMenuItem bad,
            ToolStripMenuItem cycle, ToolStripMenuItem missing)
        {
            return (ok == null ? "ok=?" : "ok=" + ok.Enabled) + "/" +
                   (empty == null ? "empty=?" : "empty=" + empty.Enabled) + "/" +
                   (bad == null ? "bad=?" : "bad=" + bad.Enabled) + "/" +
                   (cycle == null ? "cycle=?" : "cycle=" + cycle.Enabled) + "/" +
                   (missing == null ? "missing=?" : "missing=" + missing.Enabled);
        }
    }
}
