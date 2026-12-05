using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // T298/CR-060/065/066：真实 MainForm/BP 右键 Missing bar -> “更换源图案”。
        sealed class T298BarSnap
        {
            public string Id, LayerId, SourceSheetId;
            public double StartMs, EndMs;
            public SvRuleKind? RuleOverride;
            public bool Detached;
            public double SnapshotBase;
            public int SnapshotSegments = -1;

            public static T298BarSnap Capture(SvBarData b)
            {
                if (b == null) return null;
                T298BarSnap s = new T298BarSnap();
                s.Id = b.Id; s.LayerId = b.LayerId; s.SourceSheetId = b.SourceSheetId;
                s.StartMs = b.StartMs; s.EndMs = b.EndMs; s.RuleOverride = b.RuleOverride;
                s.Detached = b.Detached;
                if (b.Snapshot != null) { s.SnapshotBase = b.Snapshot.BaseSpeed; s.SnapshotSegments = b.Snapshot.SegmentCount; }
                return s;
            }

            public string Diff(SvBarData b)
            {
                if (b == null) return "bar=null";
                List<string> bad = new List<string>();
                if (b.Id != Id) bad.Add("id");
                if (b.LayerId != LayerId) bad.Add("layer");
                if (b.StartMs != StartMs) bad.Add("start");
                if (b.EndMs != EndMs) bad.Add("end");
                if (b.RuleOverride != RuleOverride) bad.Add("rule");
                if (b.Detached != Detached) bad.Add("detached");
                int seg = b.Snapshot == null ? -1 : b.Snapshot.SegmentCount;
                double bs = b.Snapshot == null ? 0 : b.Snapshot.BaseSpeed;
                if (seg != SnapshotSegments) bad.Add("snapshot.segments");
                if (bs != SnapshotBase) bad.Add("snapshot.base");
                return bad.Count == 0 ? "" : string.Join(",", bad.ToArray());
            }
        }

        static string T298FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t298_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static Sheet T298OkSheet()
        {
            Sheet s = new Sheet("T298 Ok Source");
            PatternTable t = new PatternTable("数据表 1");
            t.Base = 1.0;
            t.KeepAvg = false;
            t.Rows.Add(new NormalRow("1", "2"));
            s.Tables.Add(t);
            return s;
        }

        static Sheet T298EmptySheet()
        {
            Sheet s = new Sheet("T298 Empty Source");
            s.Tables.Add(new PatternTable("数据表 1"));
            return s;
        }

        static Sheet T298InvalidSheet()
        {
            Sheet s = new Sheet("T298 Invalid Source");
            PatternTable t = new PatternTable("数据表 1");
            t.Base = 1.0;
            t.KeepAvg = false;
            t.Rows.Add(new NormalRow("abc", "2"));
            s.Tables.Add(t);
            return s;
        }

        static Sheet T298CycleSheet()
        {
            Sheet s = new Sheet("T298 Cycle Source");
            PatternTable main = new PatternTable("主");
            main.Kind = TableKind.Mapping;
            main.Base = 1.0;
            main.Rows.Add(new MappingRow("循环", "1", "keep", ""));
            PatternTable loop = new PatternTable("循环");
            loop.Kind = TableKind.Mapping;
            loop.Base = 1.0;
            loop.Rows.Add(new MappingRow("主", "1", "keep", ""));
            s.Tables.Add(main);
            s.Tables.Add(loop);
            return s;
        }

        // 一次性合法 fixture：从合法 short-only fixture 生成，替换为本次专用源集合；
        // 不沿用 host_bars 的 invalid detached snapshot。写入只用生产 ProjectFile.Save。
        static string T298CreateFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T298 base fixture exists", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0)
            { Check("T298 base fixture load", false, ""); return null; }
            if (p.Sheets == null) p.Sheets = new List<Sheet>();
            p.Sheets.Clear();
            p.Sheets.Add(T298OkSheet());
            p.Sheets.Add(T298EmptySheet());
            p.Sheets.Add(T298InvalidSheet());
            p.Sheets.Add(T298CycleSheet());

            SvBarData bar = null;
            if (p.Beatmaps[0].SvLayers != null)
                foreach (SvLayerData l in p.Beatmaps[0].SvLayers)
                    if (l != null && l.Bars != null)
                        foreach (SvBarData b in l.Bars)
                        { if (b != null && b.Id == "bar-short-only") { bar = b; break; } if (bar != null) break; }
            if (bar == null) { Check("T298 fixture bar", false, ""); return null; }
            bar.SourceSheetId = "t298-missing-source-id";
            bar.Detached = false;
            bar.Snapshot = null;
            bar.RuleOverride = SvRuleKind.KeepBase; // 显式规则，便于验证换源不改 Rule
            p.Dirty = false;
            string path = Path.Combine(T298FixtureDir(), "missing_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            if (!File.Exists(path)) { Check("T298 fixture save", false, path); return null; }
            return path;
        }

        static T297Ctx T298CreateContext(string fixturePath)
        {
            string sample = SampleChartPath;
            MainForm mf = new MainForm();
            try
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);
                mf.MinimumSize = Size.Empty;
                mf.Show();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                mf.LoadBeatmapFile(sample);
                Application.DoEvents();
                Doc fx = ProjectFile.Load(fixturePath);
                Doc project = mf.SvTrackProject;
                BeatmapDoc doc = mf.CurrentBeatmapDoc();
                if (fx == null || project == null || doc == null || fx.Beatmaps.Count == 0)
                { Check("T298 context setup", false, ""); return null; }
                if (project.Sheets == null) project.Sheets = new List<Sheet>();
                project.Sheets.Clear();
                project.Sheets.AddRange(fx.Sheets);
                doc.SvLayers = fx.Beatmaps[0].SvLayers;
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout();
                Application.DoEvents();
                project.Dirty = false;
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                if (pv == null || prod == null || host == null || undo == null)
                { Check("T298 context host", false, ""); return null; }
                Paint(pv);
                return new T297Ctx { Mf = mf, Project = project, Doc = doc, Pv = pv, Prod = prod, Host = host, Undo = undo };
            }
            catch (Exception ex)
            {
                Check("T298 context exception", false, ex.GetType().Name + ": " + ex.Message);
                try { mf.Dispose(); } catch { }
                return null;
            }
        }

        static SvBarData T298BarInDoc(BeatmapDoc doc, string id)
        {
            if (doc == null || doc.SvLayers == null) return null;
            foreach (SvLayerData l in doc.SvLayers)
            {
                if (l == null || l.Bars == null) continue;
                foreach (SvBarData b in l.Bars)
                    if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) return b;
            }
            return null;
        }

        static SvBarData T298ActiveBar(T297Ctx c, string id)
        {
            return T298BarInDoc(c.Mf.CurrentBeatmapDoc(), id);
        }

        static ToolStripMenuItem T298FindItem(ToolStripItemCollection items, string text)
        {
            if (items == null) return null;
            foreach (ToolStripItem it in items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && string.Equals(mi.Text, text, StringComparison.Ordinal)) return mi;
            }
            return null;
        }

        static ContextMenuStrip T298OpenMenu(T297Ctx c, string barId, out bool selected)
        {
            selected = false;
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            Paint(c.Pv);
            PreviewBarSnapshot b = FindBar(c.Prod.LastGeometry, barId);
            if (b == null) { Check("T298 bar visible (" + barId + ")", false, ""); return null; }
            int x = b.Rect.Left + b.Rect.Width / 2;
            int y = b.Rect.Top + Math.Max(2, b.Rect.Height / 2);
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            Application.DoEvents();
            selected = c.Prod.SelectedBarId == barId;
            return c.Host.SourceMenuForHost;
        }

        static ToolStripMenuItem T298RecoverParent(ContextMenuStrip menu)
        {
            return T298FindItem(menu.Items, "更换源图案");
        }

        static List<string> T298Candidates(T297Ctx c, out List<string> excluded)
        {
            List<string> ok = new List<string>();
            excluded = new List<string>();
            if (c == null || c.Project == null || c.Doc == null) return ok;
            IList<SourcePatternOption> opts = SourcePatternCatalog.List(c.Project, c.Doc);
            foreach (SourcePatternOption o in opts)
            {
                if (o == null) continue;
                if (o.State == SourcePatternState.Ok || o.State == SourcePatternState.Empty) ok.Add(o.SheetId);
                else excluded.Add(o.SheetId);
            }
            return ok;
        }

        static void T298CheckCandidates(T297Ctx c, ToolStripMenuItem parent, bool expectEnabled)
        {
            List<string> excluded;
            List<string> expected = T298Candidates(c, out excluded);
            bool hasMissing = false, hasInvalid = false, hasCycle = false;
            IList<SourcePatternOption> all = SourcePatternCatalog.List(c.Project, c.Doc);
            foreach (SourcePatternOption o in all)
            {
                if (o == null) continue;
                if (o.State == SourcePatternState.Missing) hasMissing = true;
                if (o.State == SourcePatternState.Invalid) hasInvalid = true;
                if (o.State == SourcePatternState.MapCycle) hasCycle = true;
            }
            Check("T298 fixture has Missing/Invalid/MapCycle states", hasMissing && hasInvalid && hasCycle,
                "missing=" + hasMissing + " invalid=" + hasInvalid + " cycle=" + hasCycle);
            List<string> actual = new List<string>();
            if (parent != null)
                foreach (ToolStripItem it in parent.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Tag is string) actual.Add((string)mi.Tag);
                }
            bool allExpected = true;
            foreach (string id in expected) if (!actual.Contains(id)) allExpected = false;
            bool anyExcluded = false;
            foreach (string id in excluded) if (actual.Contains(id)) anyExcluded = true;
            Check("T298 candidate parent exists", parent != null, parent == null ? "missing" : "");
            Check("T298 candidates Ok/Empty", allExpected && actual.Count == expected.Count,
                "expected=" + string.Join(",", expected.ToArray()) + " actual=" + string.Join(",", actual.ToArray()));
            Check("T298 candidates exclude Missing/Invalid/MapCycle", !anyExcluded,
                "excluded=" + string.Join(",", excluded.ToArray()) + " actual=" + string.Join(",", actual.ToArray()));
            if (parent != null)
                Check("T298 candidate parent enabled=" + expectEnabled, parent.Enabled == expectEnabled,
                    "enabled=" + parent.Enabled);
        }

        static bool T298MenuClosedBeforeClick;
        static bool T298ClickCandidate(ToolStripMenuItem parent, string sheetId)
        {
            if (parent == null) return false;
            T298MenuClosedBeforeClick = false;
            // Real WinForms menu click order: the parent ContextMenu closes (and its
            // Closed handler clears SvTrackHost._recoverSession) before the child
            // Click executes. Simulate that order explicitly; B's child must use the
            // session/barId captured when the item was built, not the field.
            ContextMenuStrip menu = parent.Owner as ContextMenuStrip;
            if (menu != null && menu.Visible)
            {
                menu.Close();
                Application.DoEvents();
                T298MenuClosedBeforeClick = true;
            }
            foreach (ToolStripItem it in parent.DropDownItems)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.Tag is string && (string)mi.Tag == sheetId)
                { mi.PerformClick(); Application.DoEvents(); return true; }
            }
            return false;
        }

        static void T298Refresh(T297Ctx c)
        {
            c.Mf.RefreshSvTrackHost();
            c.Mf.RefreshPatternBarsOnly();
            Application.DoEvents();
            Paint(c.Pv);
        }

        static void T298CheckPreserved(T297Ctx c, string barId, T298BarSnap snap, string expectedSource)
        {
            SvBarData b = T298ActiveBar(c, barId);
            Check("T298 bar exists", b != null, barId);
            if (b == null) return;
            string diff = snap.Diff(b);
            Check("T298 bar ID/Layer/Start/End/Rule/Snapshot/Detached preserved", diff == "", diff);
            Check("T298 bar SourceSheetId updated", b.SourceSheetId == expectedSource,
                "source=" + b.SourceSheetId + " expected=" + expectedSource);
        }

        static void T298Cleanup(T297Ctx c, string fixture, params string[] extraFiles)
        {
            if (c != null && c.Mf != null) T297Cleanup(c);
            foreach (string f in extraFiles)
                if (!string.IsNullOrEmpty(f) && File.Exists(f)) { try { File.Delete(f); } catch { } }
            if (!string.IsNullOrEmpty(fixture) && File.Exists(fixture)) { try { File.Delete(fixture); } catch { } }
        }

        static void T298RunRecoverOk()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData bar = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                Check("T298 missing bar selected by real right-click", selected, "selected=" + selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                List<string> excluded;
                List<string> candidates = T298Candidates(c, out excluded);
                string okId = candidates[0];
                bool clicked = T298ClickCandidate(parent, okId);
                Check("T298 choose Ok source clicked", clicked, "");
                Check("T298 real menu Closed before Ok child click", T298MenuClosedBeforeClick, "");
                T298Refresh(c);
                T298CheckPreserved(c, "bar-short-only", snap, okId);
                Check("T298 Ok recovery Dirty/Undo+1",
                    c.Project.Dirty && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    "dirty=" + c.Project.Dirty + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undo0);
                bool undoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T298Refresh(c);
                SvBarData afterUndo = T298ActiveBar(c, "bar-short-only");
                Check("T298 Ctrl+Z restores Missing source",
                    undoHandled && afterUndo != null && afterUndo.SourceSheetId == "t298-missing-source-id"
                    && afterUndo.Detached == false && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    "handled=" + undoHandled + " source=" + (afterUndo == null ? "null" : afterUndo.SourceSheetId));

                // Recover again after undo; save/reopen must keep the recovered source, not just Missing.
                bool selected2;
                ContextMenuStrip menu2 = T298OpenMenu(c, "bar-short-only", out selected2);
                ToolStripMenuItem parent2 = T298RecoverParent(menu2);
                T298CheckCandidates(c, parent2, true);
                Check("T298 second recovery clicked", T298ClickCandidate(parent2, okId), "");
                Check("T298 real menu Closed before second recover click", T298MenuClosedBeforeClick, "");
                T298Refresh(c);
                SvBarData afterSecond = T298ActiveBar(c, "bar-short-only");
                T298BarSnap secondSnap = T298BarSnap.Capture(bar);
                Check("T298 second recovery source/Dirty/Undo",
                    afterSecond != null && afterSecond.SourceSheetId == okId && c.Project.Dirty
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1
                    && secondSnap.Diff(afterSecond) == "",
                    afterSecond == null ? "null" : "source=" + afterSecond.SourceSheetId
                    + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + (undo0 + 1));
                string savePath = Path.Combine(T298FixtureDir(), "save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                Doc reopened = ProjectFile.Load(savePath);
                SvBarData rb = reopened == null || reopened.Beatmaps.Count == 0 ? null : T298BarInDoc(reopened.Beatmaps[0], "bar-short-only");
                Check("T298 save/reopen keeps source recovery",
                    rb != null && rb.SourceSheetId == okId && rb.Detached == false
                    && secondSnap.Diff(rb) == "",
                    rb == null ? "reopened null" : ("source=" + rb.SourceSheetId + " diff=" + secondSnap.Diff(rb)));
                File.Delete(savePath);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunEmptyRestore()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData bar = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                string emptyId = null;
                foreach (ToolStripItem it in parent.DropDownItems)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi == null || !(mi.Tag is string)) continue;
                    SourcePatternOption o = SourcePatternCatalog.Find(c.Project, c.Doc, (string)mi.Tag);
                    if (o != null && o.State == SourcePatternState.Empty) { emptyId = o.SheetId; break; }
                }
                Check("T298 empty candidate exists", emptyId != null, "");
                if (emptyId == null) return;
                Check("T298 choose Empty source clicked", T298ClickCandidate(parent, emptyId), "");
                Check("T298 real menu Closed before Empty child click", T298MenuClosedBeforeClick, "");
                T298Refresh(c);
                T298CheckPreserved(c, "bar-short-only", snap, emptyId);
                SvBarData afterEmpty = T298ActiveBar(c, "bar-short-only");
                PreviewBarSnapshot bs = FindBar(c.Prod.LastGeometry, "bar-short-only");
                Check("T298 empty source state text", afterEmpty != null && !afterEmpty.Detached
                    && bs != null && bs.State == PreviewBarSourceState.Empty
                    && bs.StatusText.IndexOf("源图案为空", StringComparison.Ordinal) >= 0,
                    bs == null ? "bar snapshot null" : ("state=" + bs.State + " status=" + bs.StatusText));
                int undoAfterEmpty = c.Undo.Count(c.Project, c.Doc.Id);
                Sheet emptySheet = c.Project.FindSheetById(emptyId);
                Check("T298 empty sheet exists", emptySheet != null, "");
                if (emptySheet != null)
                {
                    PatternTable main = emptySheet.Current;
                    main.Base = 1.0;
                    main.KeepAvg = false;
                    main.Rows.Add(new NormalRow("1", "2"));
                    MethodInfo recompute = typeof(MainForm).GetMethod("Recompute", BindingFlags.Instance | BindingFlags.NonPublic);
                    if (recompute != null) recompute.Invoke(c.Mf, null);
                    T298Refresh(c);
                    SvBarData afterRestore = T298ActiveBar(c, "bar-short-only");
                    bs = FindBar(c.Prod.LastGeometry, "bar-short-only");
                    Check("T298 real main table restore makes Linked without bar write",
                        afterRestore != null && afterRestore.SourceSheetId == emptyId && !afterRestore.Detached
                        && bs != null && bs.State == PreviewBarSourceState.Linked
                        && c.Undo.Count(c.Project, c.Doc.Id) == undoAfterEmpty,
                        bs == null ? "bar snapshot null" : ("state=" + bs.State + " source=" + afterRestore.SourceSheetId));
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunCancelAndUnsupported()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData bar0 = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar0);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                menu.Close();
                Application.DoEvents();
                T298Refresh(c);
                SvBarData afterClose = T298ActiveBar(c, "bar-short-only");
                Check("T298 menu close zero write", snap.Diff(afterClose) == ""
                    && afterClose.SourceSheetId == "t298-missing-source-id"
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    snap.Diff(afterClose) + " source=" + (afterClose == null ? "null" : afterClose.SourceSheetId));

                // Esc actual key while menu open.
                menu = T298OpenMenu(c, "bar-short-only", out selected);
                parent = T298RecoverParent(menu);
                bool escSent = false;
                PostMessage(menu.Handle, 0x0100, (IntPtr)(int)Keys.Escape, IntPtr.Zero);
                PostMessage(menu.Handle, 0x0101, (IntPtr)(int)Keys.Escape, IntPtr.Zero);
                Application.DoEvents();
                escSent = !menu.Visible;
                if (menu.Visible)
                {
                    try { menu.Close(ToolStripDropDownCloseReason.Keyboard); } catch { try { menu.Close(); } catch { } }
                }
                bool menuClosed = !menu.Visible;
                T298Refresh(c);
                SvBarData afterEsc = T298ActiveBar(c, "bar-short-only");
                Check("T298 Esc/menu cancel close", menuClosed,
                    "escSent=" + escSent + " closed=" + menuClosed);
                Check("T298 Esc/menu close preserves bar/Undo", snap.Diff(afterEsc) == ""
                    && afterEsc.SourceSheetId == "t298-missing-source-id"
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    snap.Diff(afterEsc));

                // Unsupported: no recovery entry.
                c.Doc.SvUnsupported = true;
                Paint(c.Pv);
                bool selectedUnsupported;
                ContextMenuStrip um = T298OpenMenu(c, "bar-short-only", out selectedUnsupported);
                Check("T298 unsupported no recovery parent", T298RecoverParent(um) == null,
                    T298RecoverParent(um) == null ? "" : "parent present");
                try { um.Close(); } catch { }
                c.Doc.SvUnsupported = false;

                // Empty selection/base: clear the committed selection, create actual menu.
                c.Mf.SetSelectedMappings(null);
                Paint(c.Pv);
                ContextMenuStrip emptyMenu = c.Host.CreateSourceMenuForTest();
                Check("T298 empty/base selection no recovery parent", T298RecoverParent(emptyMenu) == null,
                    T298RecoverParent(emptyMenu) == null ? "" : "parent present");
                try { emptyMenu.Close(); } catch { }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunTargetAndSourceStale()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData bar0 = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar0);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                List<string> excluded;
                List<string> candidates = T298Candidates(c, out excluded);
                string okId = candidates[0];
                MethodInfo newTab = typeof(MainForm).GetMethod("NewBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (newTab != null) newTab.Invoke(c.Mf, null);
                Application.DoEvents();
                try { T298ClickCandidate(parent, okId); } catch { }
                T298Refresh(c);
                SvBarData afterTab = T298BarInDoc(c.Doc, "bar-short-only");
                Check("T298 target tab switch stale zero write", snap.Diff(afterTab) == ""
                    && afterTab.SourceSheetId == "t298-missing-source-id"
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    snap.Diff(afterTab) + " source=" + (afterTab == null ? "null" : afterTab.SourceSheetId));

                // Source invalidation after menu open: remove candidate sheet, click stale candidate.
                T297Ctx c2 = T298CreateContext(fixture);
                if (c2 == null) { T298Cleanup(null, fixture); return; }
                try
                {
                    SvBarData b2 = T298ActiveBar(c2, "bar-short-only");
                    T298BarSnap snap2 = T298BarSnap.Capture(b2);
                    int undo2 = c2.Undo.Count(c2.Project, c2.Doc.Id);
                    bool sel2;
                    ContextMenuStrip m2 = T298OpenMenu(c2, "bar-short-only", out sel2);
                    ToolStripMenuItem p2 = T298RecoverParent(m2);
                    T298CheckCandidates(c2, p2, true);
                    List<string> ex2;
                    List<string> cand2 = T298Candidates(c2, out ex2);
                    string victim = cand2[0];
                    if (c2.Project.FindSheetById(victim) != null)
                        c2.Project.Sheets.Remove(c2.Project.FindSheetById(victim));
                    try { T298ClickCandidate(p2, victim); } catch { }
                    T298Refresh(c2);
                    SvBarData afterInvalid = T298ActiveBar(c2, "bar-short-only");
                    Check("T298 source invalid after open zero write", snap2.Diff(afterInvalid) == ""
                        && afterInvalid.SourceSheetId == "t298-missing-source-id"
                        && c2.Undo.Count(c2.Project, c2.Doc.Id) == undo2,
                        snap2.Diff(afterInvalid) + " source=" + (afterInvalid == null ? "null" : afterInvalid.SourceSheetId));
                }
                finally { T298Cleanup(c2, null); }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunDuplicateTabIsolation()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData original = T298ActiveBar(c, "bar-short-only");
                string originalSource = original.SourceSheetId;
                int originalUndo = c.Undo.Count(c.Project, c.Doc.Id);
                MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (dup != null) dup.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                BeatmapDoc active = c.Mf.CurrentBeatmapDoc();
                Check("T298 duplicate tab active", active != null && !ReferenceEquals(active, c.Doc), "");
                if (active == null) return;
                SvBarData activeBar = T298BarInDoc(active, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(activeBar);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                Check("T298 duplicate tab recovery parent", parent != null, "");
                List<string> candidates = new List<string>();
                IList<SourcePatternOption> opts = SourcePatternCatalog.List(c.Project, active);
                foreach (SourcePatternOption o in opts)
                    if (o != null && (o.State == SourcePatternState.Ok || o.State == SourcePatternState.Empty)) candidates.Add(o.SheetId);
                string okId = candidates.Count > 0 ? candidates[0] : null;
                Check("T298 duplicate tab candidate", okId != null, "");
                if (okId != null)
                {
                    Check("T298 duplicate tab click", T298ClickCandidate(parent, okId), "");
                    Check("T298 real menu Closed before duplicate child click", T298MenuClosedBeforeClick, "");
                    T298Refresh(c);
                    SvBarData activeAfter = T298BarInDoc(active, "bar-short-only");
                    SvBarData origAfter = T298BarInDoc(c.Doc, "bar-short-only");
                    Check("T298 duplicate tab changes only active doc",
                        activeAfter != null && activeAfter.SourceSheetId == okId && snap.Diff(activeAfter) == ""
                        && origAfter != null && origAfter.SourceSheetId == originalSource
                        && c.Undo.Count(c.Project, c.Doc.Id) == originalUndo,
                        "active=" + (activeAfter == null ? "null" : activeAfter.SourceSheetId)
                        + " original=" + (origAfter == null ? "null" : origAfter.SourceSheetId));
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunProjectStale()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData bar = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                List<string> excluded;
                List<string> candidates = T298Candidates(c, out excluded);
                string okId = candidates[0];
                MethodInfo newDoc = typeof(MainForm).GetMethod("NewDoc", BindingFlags.Instance | BindingFlags.NonPublic);
                if (newDoc != null) newDoc.Invoke(c.Mf, null);
                Application.DoEvents();
                try { T298ClickCandidate(parent, okId); } catch { }
                SvBarData after = T298BarInDoc(c.Doc, "bar-short-only");
                Check("T298 project switch stale zero write", snap.Diff(after) == ""
                    && after.SourceSheetId == "t298-missing-source-id"
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    snap.Diff(after) + " source=" + (after == null ? "null" : after.SourceSheetId));
            }
            finally { T298Cleanup(c, fixture); }
        }

        static string T298CreateSameNameFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T298 same-name base fixture exists", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;
            p.Sheets.Clear();
            Sheet ok = new Sheet("T298 Same Source");
            PatternTable okTable = new PatternTable("数据表 1");
            okTable.Base = 1.0; okTable.KeepAvg = false;
            okTable.Rows.Add(new NormalRow("1", "2"));
            ok.Tables.Add(okTable);
            Sheet empty = new Sheet("T298 Same Source");
            empty.Tables.Add(new PatternTable("数据表 1"));
            p.Sheets.Add(ok);
            p.Sheets.Add(empty);
            p.Sheets.Add(T298InvalidSheet());
            p.Sheets.Add(T298CycleSheet());

            SvBarData bar = null;
            foreach (SvLayerData l in p.Beatmaps[0].SvLayers)
                if (l != null && l.Bars != null)
                    foreach (SvBarData b in l.Bars)
                        if (b != null && b.Id == "bar-short-only") { bar = b; break; }
            if (bar == null) { Check("T298 same-name fixture bar", false, ""); return null; }
            bar.SourceSheetId = "t298-same-missing-source";
            bar.Detached = false; bar.Snapshot = null; bar.RuleOverride = SvRuleKind.KeepBase;
            p.Dirty = false;
            string path = Path.Combine(T298FixtureDir(), "same_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static void T298SameIds(T297Ctx c, out string okId, out string emptyId)
        {
            okId = null; emptyId = null;
            if (c == null || c.Project == null || c.Project.Sheets == null) return;
            foreach (Sheet s in c.Project.Sheets)
            {
                if (s == null || !string.Equals(s.Name, "T298 Same Source", StringComparison.Ordinal)) continue;
                SourcePatternOption o = SourcePatternCatalog.Find(c.Project, c.Doc, s.Id);
                if (o == null) continue;
                if (o.State == SourcePatternState.Ok) okId = s.Id;
                else if (o.State == SourcePatternState.Empty) emptyId = s.Id;
            }
        }

        static ToolStripMenuItem T298FindByTag(ToolStripItemCollection items, string tag)
        {
            if (items == null) return null;
            foreach (ToolStripItem it in items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.Tag is string && (string)mi.Tag == tag) return mi;
            }
            return null;
        }

        static void T298RunSameNameMenu()
        {
            string fixture = T298CreateSameNameFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                string okId, emptyId;
                T298SameIds(c, out okId, out emptyId);
                Check("T298 same-name fixture has Ok/Empty", okId != null && emptyId != null,
                    "ok=" + okId + " empty=" + emptyId);
                if (okId == null || emptyId == null) return;
                string shortOk = okId.Length <= 8 ? okId : okId.Substring(0, 8);
                string shortEmpty = emptyId.Length <= 8 ? emptyId : emptyId.Substring(0, 8);
                SvBarData bar = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem normalOk = T298FindByTag(menu.Items, okId);
                ToolStripMenuItem normalEmpty = T298FindByTag(menu.Items, emptyId);
                Check("T298 normal source menu two same-name rows",
                    normalOk != null && normalEmpty != null && normalOk.Text != normalEmpty.Text,
                    "ok=" + (normalOk == null ? "null" : normalOk.Text)
                    + " empty=" + (normalEmpty == null ? "null" : normalEmpty.Text));
                Check("T298 normal source rows include short IDs",
                    normalOk != null && normalOk.Text.IndexOf(shortOk, StringComparison.Ordinal) >= 0
                    && normalEmpty != null && normalEmpty.Text.IndexOf(shortEmpty, StringComparison.Ordinal) >= 0,
                    "shortOk=" + shortOk + " shortEmpty=" + shortEmpty);
                Check("T298 normal Empty row has empty marker",
                    normalEmpty != null && normalEmpty.Text.IndexOf("源图案为空", StringComparison.Ordinal) >= 0,
                    normalEmpty == null ? "null" : normalEmpty.Text);

                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                List<string> excluded;
                List<string> expected = T298Candidates(c, out excluded);
                bool orderOk = parent != null && parent.DropDownItems.Count == expected.Count;
                for (int i = 0; orderOk && i < expected.Count; i++)
                {
                    ToolStripMenuItem mi = parent.DropDownItems[i] as ToolStripMenuItem;
                    orderOk = mi != null && mi.Tag is string && (string)mi.Tag == expected[i];
                }
                Check("T298 recovery candidate order/IDs complete", orderOk,
                    "expected=" + string.Join(",", expected.ToArray()));
                ToolStripMenuItem recOk = T298FindByTag(parent == null ? null : parent.DropDownItems, okId);
                ToolStripMenuItem recEmpty = T298FindByTag(parent == null ? null : parent.DropDownItems, emptyId);
                Check("T298 recovery same-name rows distinguishable",
                    recOk != null && recEmpty != null && recOk.Text != recEmpty.Text,
                    "ok=" + (recOk == null ? "null" : recOk.Text) + " empty=" + (recEmpty == null ? "null" : recEmpty.Text));
                Check("T298 recovery same-name rows include short IDs",
                    recOk != null && recOk.Text.IndexOf(shortOk, StringComparison.Ordinal) >= 0
                    && recEmpty != null && recEmpty.Text.IndexOf(shortEmpty, StringComparison.Ordinal) >= 0,
                    "shortOk=" + shortOk + " shortEmpty=" + shortEmpty);
                Check("T298 recovery Empty row has empty marker",
                    recEmpty != null && recEmpty.Text.IndexOf("源图案为空", StringComparison.Ordinal) >= 0,
                    recEmpty == null ? "null" : recEmpty.Text);

                menu.Close();
                Application.DoEvents();
                T298Refresh(c);
                SvBarData afterCancel = T298ActiveBar(c, "bar-short-only");
                Check("T298 same-name cancel zero write", snap.Diff(afterCancel) == ""
                    && afterCancel.SourceSheetId == "t298-same-missing-source"
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    snap.Diff(afterCancel));
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunSameNameSelect(string which)
        {
            string fixture = T298CreateSameNameFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                string okId, emptyId;
                T298SameIds(c, out okId, out emptyId);
                if (okId == null || emptyId == null) { Check("T298 same-name select fixture", false, ""); return; }
                string target = which == "Empty" ? emptyId : okId;
                string other = which == "Empty" ? okId : emptyId;
                SvBarData bar = T298ActiveBar(c, "bar-short-only");
                T298BarSnap snap = T298BarSnap.Capture(bar);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, true);
                Check("T298 same-name " + which + " clicked", T298ClickCandidate(parent, target), "");
                Check("T298 real menu Closed before same-name " + which + " click", T298MenuClosedBeforeClick, "");
                T298Refresh(c);
                SvBarData after = T298ActiveBar(c, "bar-short-only");
                Check("T298 same-name " + which + " writes exact full SheetId",
                    after != null && after.SourceSheetId == target && after.SourceSheetId != other
                    && snap.Diff(after) == "",
                    after == null ? "null" : ("source=" + after.SourceSheetId + " other=" + other));
                PreviewBarSnapshot bs = FindBar(c.Prod.LastGeometry, "bar-short-only");
                if (which == "Empty")
                    Check("T298 same-name Empty shows Empty",
                        bs != null && bs.State == PreviewBarSourceState.Empty
                        && bs.StatusText.IndexOf("源图案为空", StringComparison.Ordinal) >= 0,
                        bs == null ? "bar snapshot null" : ("state=" + bs.State + " status=" + bs.StatusText));
                else
                    Check("T298 same-name Ok shows Linked",
                        bs != null && bs.State == PreviewBarSourceState.Linked,
                        bs == null ? "bar snapshot null" : ("state=" + bs.State + " status=" + bs.StatusText));
                Check("T298 same-name " + which + " Dirty/Undo+1",
                    c.Project.Dirty && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    "dirty=" + c.Project.Dirty + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undo0);
                string savePath = Path.Combine(T298FixtureDir(), "same_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                Doc reopened = ProjectFile.Load(savePath);
                SvBarData rb = reopened == null || reopened.Beatmaps.Count == 0 ? null : T298BarInDoc(reopened.Beatmaps[0], "bar-short-only");
                Check("T298 same-name " + which + " save/reopen exact SheetId",
                    rb != null && rb.SourceSheetId == target && rb.SourceSheetId != other,
                    rb == null ? "reopened null" : ("source=" + rb.SourceSheetId));
                File.Delete(savePath);
                bool undoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T298Refresh(c);
                SvBarData afterUndo = T298ActiveBar(c, "bar-short-only");
                Check("T298 same-name " + which + " Ctrl+Z restores Missing",
                    undoHandled && afterUndo != null && afterUndo.SourceSheetId == "t298-same-missing-source"
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    "handled=" + undoHandled + " source=" + (afterUndo == null ? "null" : afterUndo.SourceSheetId));
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T298RunSameNameRegression()
        {
            T298RunSameNameMenu();
            T298RunSameNameSelect("Empty");
            T298RunSameNameSelect("Ok");
        }

        static void T298RunNoCandidates()
        {
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                List<Sheet> keep = new List<Sheet>();
                foreach (Sheet s in c.Project.Sheets)
                {
                    SourcePatternOption o = s == null ? null : SourcePatternCatalog.Find(c.Project, c.Doc, s.Id);
                    if (o != null && (o.State == SourcePatternState.Ok || o.State == SourcePatternState.Empty)) continue;
                    keep.Add(s);
                }
                c.Project.Sheets.Clear();
                c.Project.Sheets.AddRange(keep);
                T298Refresh(c);
                bool selected;
                ContextMenuStrip menu = T298OpenMenu(c, "bar-short-only", out selected);
                ToolStripMenuItem parent = T298RecoverParent(menu);
                T298CheckCandidates(c, parent, false);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void RunSection_75()
        {
            Console.WriteLine("---- 75. T298 missing source recovery ----");
            T298RunRecoverOk();
            T298RunEmptyRestore();
            T298RunCancelAndUnsupported();
            T298RunTargetAndSourceStale();
            T298RunProjectStale();
            T298RunDuplicateTabIsolation();
            T298RunSameNameRegression();
            T298RunNoCandidates();
        }
    }
}
