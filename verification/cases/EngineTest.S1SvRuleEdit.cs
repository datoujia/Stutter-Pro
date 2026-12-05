using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // S1.2-02 C：真实 bar 右键规则菜单 / A 规则事务 / T305 合成适配回归。
        static string T306FixtureDir()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "t306_visual");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }

        static string T306CreateFixture()
        {
            string baseFixture = System.IO.Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!System.IO.File.Exists(baseFixture))
            { Check("T306 base fixture", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;

            Sheet target = SnapshotSheet("T306 Target");
            PatternTable tt = NormalTable("数据表 1", "0.25", "2", "0.75", "1");
            tt.Base = 1.75; tt.KeepAvg = false; target.Tables.Add(tt); target.Notes = "";
            Sheet lower = SnapshotSheet("T306 Lower");
            PatternTable lt = NormalTable("数据表 1", "1", "1");
            lt.Base = 0.5; lt.KeepAvg = false; lower.Tables.Add(lt);
            Sheet empty = SnapshotSheet("T306 Empty");
            empty.Tables.Add(new PatternTable("数据表 1"));
            p.Sheets.Clear(); p.Sheets.Add(target); p.Sheets.Add(lower); p.Sheets.Add(empty);

            SvLayerData b = new SvLayerData("t306-layer-b", "T306 B", 0, true, SvRuleKind.KeepBase);
            b.Bars.Add(new SvBarData("t306-lower", b.Id, lower.Id, 0, 4000) { RuleOverride = SvRuleKind.KeepBase });
            SvLayerData a = new SvLayerData("t306-layer-a", "T306 A", 1, true, SvRuleKind.KeepBase);
            a.Bars.Add(new SvBarData("t306-target", a.Id, target.Id, 1000, 5000) { RuleOverride = SvRuleKind.KeepBase });
            a.Bars.Add(new SvBarData("t306-missing", a.Id, "t306-missing-source", 6000, 6500) { RuleOverride = SvRuleKind.KeepBase });
            a.Bars.Add(new SvBarData("t306-empty", a.Id, empty.Id, 7000, 7500) { RuleOverride = SvRuleKind.KeepBase });
            SvLayerData cLayer = new SvLayerData("t306-layer-c", "T306 C", 2, true, SvRuleKind.Restore);
            SvLayerData hidden = new SvLayerData("t306-hidden", "T306 Hidden", 3, false, SvRuleKind.Restore);
            hidden.Bars.Add(new SvBarData("t306-hidden-bar", hidden.Id, target.Id, 1000, 2000) { RuleOverride = SvRuleKind.Restore });
            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(b); p.Beatmaps[0].SvLayers.Add(a);
            p.Beatmaps[0].SvLayers.Add(cLayer); p.Beatmaps[0].SvLayers.Add(hidden);
            p.Dirty = false;
            string path = System.IO.Path.Combine(T306FixtureDir(), "rules_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static SvBarData T306Bar(T297Ctx c, string id) { return T298BarInDoc(c.Doc, id); }

        static CompositeResult T306Compose(T297Ctx c, string label)
        {
            CompositeResult r; string err;
            bool ok = SvCompositeAdapter.TryCompose(c.Project, c.Doc, c.Pv.Chart, out r, out err);
            Check("T306 adapter compose " + label, ok && r != null, err);
            return r;
        }

        static ToolStripMenuItem T306RuleRoot(ContextMenuStrip m)
        {
            if (m == null) return null;
            foreach (ToolStripItem it in m.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.Text == "规则") return mi;
            }
            return null;
        }

        static ToolStripMenuItem T306RuleItem(ToolStripMenuItem root, SvRuleKind kind)
        {
            if (root == null) return null;
            string[] texts = { "① 恢复底层当前状态", "② 保留上层基准速度", "③ 合并绿线" };
            for (int i = 0; i < root.DropDownItems.Count; i++)
            {
                ToolStripMenuItem mi = root.DropDownItems[i] as ToolStripMenuItem;
                if (mi != null && mi.Text == texts[(int)kind]) return mi;
            }
            return null;
        }

        static int T306CheckedRuleCount(ToolStripMenuItem root)
        {
            int n = 0;
            for (int i = 0; i < root.DropDownItems.Count; i++)
            {
                ToolStripMenuItem mi = root.DropDownItems[i] as ToolStripMenuItem;
                if (mi != null && mi.Checked) n++;
            }
            return n;
        }

        static ContextMenuStrip T306OpenBarMenu(T297Ctx c, string barId, out bool selected)
        {
            return T301OpenMenu(c, barId, out selected);
        }

        static ContextMenuStrip T306OpenTrackMenu(T297Ctx c, string trackId)
        {
            T303Refresh(c, 3000);
            PatternTrack tr = T303Track(c, trackId);
            if (tr == null) return null;
            Rectangle r = tr.Rect;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1,
                r.Left + Math.Max(2, r.Width / 2), r.Top + Math.Max(2, Math.Min(r.Height - 2, r.Height / 2)), 0));
            Application.DoEvents();
            return c.Host.SourceMenuForHost;
        }

        static bool T306ChangeRule(T297Ctx c, string barId, SvRuleKind kind, string label)
        {
            bool selected;
            ContextMenuStrip menu = T306OpenBarMenu(c, barId, out selected);
            ToolStripMenuItem root = T306RuleRoot(menu);
            Check("T306 rule menu present " + label, selected && root != null, root == null ? "missing" : "");
            ToolStripMenuItem item = T306RuleItem(root, kind);
            Check("T306 rule item present " + label, item != null, "");
            bool clicked = T303ClickMenu(menu, item);
            T303Refresh(c, 3000);
            return clicked;
        }

        static void T306RunMenuBasics()
        {
            string fixture = T306CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                SvBarData target = T306Bar(c, "t306-target");
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirty0 = c.Project.Dirty;
                bool selected;
                ContextMenuStrip m = T306OpenBarMenu(c, "t306-target", out selected);
                ToolStripMenuItem root = T306RuleRoot(m);
                Check("T306 rule submenu exists", selected && root != null, "");
                Check("T306 rule current checked one", root != null && T306CheckedRuleCount(root) == 1
                    && T306RuleItem(root, SvRuleKind.KeepBase).Checked
                    && !T306RuleItem(root, SvRuleKind.Restore).Checked
                    && !T306RuleItem(root, SvRuleKind.Merge).Checked, "");
                // Pointing current rule: zero write/Undo/Dirty.
                bool pointCurrent = T303ClickMenu(m, T306RuleItem(root, SvRuleKind.KeepBase));
                T303Refresh(c, 3000);
                Check("T306 point current rule zero write", pointCurrent
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0
                    && c.Project.Dirty == dirty0
                    && T306Bar(c, "t306-target").RuleOverride == SvRuleKind.KeepBase, "");

                // Cancel menu zero write.
                ContextMenuStrip cancel = T306OpenBarMenu(c, "t306-target", out selected);
                if (cancel != null) { cancel.Close(); Application.DoEvents(); }
                T303Refresh(c, 3000);
                Check("T306 cancel menu zero write", c.Undo.Count(c.Project, c.Doc.Id) == undo0
                    && c.Project.Dirty == dirty0, "");

                // Change Restore exactly once.
                T306ChangeRule(c, "t306-target", SvRuleKind.Restore, "to restore");
                Check("T306 change restore one undo", c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1
                    && T306Bar(c, "t306-target").RuleOverride == SvRuleKind.Restore, "");
                CompositeResult r1 = T306Compose(c, "rule restore");
                if (r1 != null)
                    C81Expect(r1,
                        "0:1[BarStart];1000:2[BarStart];2000:1[BarSegment];5000:0.5[Restore];6333:2[BaseGreen];11666:2[BaseGreen];17000:2[BaseGreen];22333:2[BaseGreen]",
                        "0:1;1000:2;2000:1;5000:0.5;6333:2;11666:2;17000:2;22333:2",
                        "0:1[Initial]{t306-lower};1000:1[BaseRed]{t306-lower};4000:0.5[KeepBaseSpeed]{t306-target}",
                        "rule restore");

                // Change Merge exactly once; composite lower unique event retained.
                int undo1 = c.Undo.Count(c.Project, c.Doc.Id);
                T306ChangeRule(c, "t306-target", SvRuleKind.Merge, "to merge");
                Check("T306 change merge one undo", c.Undo.Count(c.Project, c.Doc.Id) == undo1 + 1
                    && T306Bar(c, "t306-target").RuleOverride == SvRuleKind.Merge, "");
                CompositeResult r3 = T306Compose(c, "rule merge");
                if (r3 != null)
                    C81Expect(r3,
                        "0:1[BarStart];1000:2[BarStart];2000:1[BarSegment];4000:0.5[KeepBaseSpeed];5000:1.75[MergeEndBase];6333:2[BaseGreen];11666:2[BaseGreen];17000:2[BaseGreen];22333:2[BaseGreen]",
                        "0:1;1000:2;2000:1;4000:0.5;5000:1.75;6333:2;11666:2;17000:2;22333:2",
                        "0:1[Initial]{t306-lower};1000:1[BaseRed]{t306-lower}",
                        "rule merge");

                // Undo restores previous Restore rule and its composite.
                T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T303Refresh(c, 3000);
                Check("T306 undo restores restore rule", T306Bar(c, "t306-target").RuleOverride == SvRuleKind.Restore
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo1, "");
                CompositeResult ru = T306Compose(c, "undo restore");
                if (ru != null)
                    C81Expect(ru,
                        "0:1[BarStart];1000:2[BarStart];2000:1[BarSegment];5000:0.5[Restore];6333:2[BaseGreen];11666:2[BaseGreen];17000:2[BaseGreen];22333:2[BaseGreen]",
                        "0:1;1000:2;2000:1;5000:0.5;6333:2;11666:2;17000:2;22333:2",
                        "0:1[Initial]{t306-lower};1000:1[BaseRed]{t306-lower};4000:0.5[KeepBaseSpeed]{t306-target}",
                        "undo rule");

                // Rule②: actual menu click commits once; endpoint uses own BaseSpeed.
                int undo2 = c.Undo.Count(c.Project, c.Doc.Id);
                T306ChangeRule(c, "t306-target", SvRuleKind.KeepBase, "to keepbase");
                Check("T306 change keepbase one undo", c.Undo.Count(c.Project, c.Doc.Id) == undo2 + 1
                    && T306Bar(c, "t306-target").RuleOverride == SvRuleKind.KeepBase, "");
                CompositeResult r2 = T306Compose(c, "rule keepbase");
                if (r2 != null)
                    C81Expect(r2,
                        "0:1[BarStart];1000:2[BarStart];2000:1[BarSegment];5000:1.75[KeepBaseSpeed];6333:2[BaseGreen];11666:2[BaseGreen];17000:2[BaseGreen];22333:2[BaseGreen]",
                        "0:1;1000:2;2000:1;5000:1.75;6333:2;11666:2;17000:2;22333:2",
                        "0:1[Initial]{t306-lower};1000:1[BaseRed]{t306-lower};4000:0.5[KeepBaseSpeed]{t306-target}",
                        "rule keepbase");
                bool checkedSelected;
                ContextMenuStrip cm = T306OpenBarMenu(c, "t306-target", out checkedSelected);
                ToolStripMenuItem cr = T306RuleRoot(cm);
                Check("T306 rule checked follows change", cr != null && T306RuleItem(cr, SvRuleKind.KeepBase).Checked
                    && T306CheckedRuleCount(cr) == 1, "");
                try { cm.Close(); } catch { }

                // Save/reopen keeps rule and composite.
                string save = System.IO.Path.Combine(T306FixtureDir(), "rules_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, save);
                Doc reopened = ProjectFile.Load(save);
                BeatmapDoc targetDoc = reopened == null || reopened.Beatmaps.Count == 0 ? null : reopened.Beatmaps[0];
                CompositeResult rr = null; string err = "";
                bool reopenedOk = targetDoc != null && SvCompositeAdapter.TryCompose(reopened, targetDoc, c.Pv.Chart,
                    out rr, out err);
                Check("T306 save/reopen rule/composite", reopenedOk && T298BarInDoc(targetDoc, "t306-target").RuleOverride == SvRuleKind.KeepBase
                    && rr != null && C81EffValues(rr.EffectiveEvents).IndexOf("5000:1.75") >= 0, err);
                System.IO.File.Delete(save);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T306RunDenyAndSkip()
        {
            string fixture = T306CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                // Base/no-bar menus have no rule root.
                bool sel;
                ContextMenuStrip bm = T306OpenTrackMenu(c, "base");
                Check("T306 base no rule menu", T306RuleRoot(bm) == null, "");
                try { bm.Close(); } catch { }
                c.Prod.OnPatternTransientLost();
                ContextMenuStrip nm = c.Host.CreateSourceMenuForTest();
                Check("T306 no-bar menu no rule", T306RuleRoot(nm) == null, "");
                try { nm.Close(); } catch { }
                Check("T306 base/no-bar deny zero write", c.Undo.Count(c.Project, c.Doc.Id) == undo0, "");

                // Hidden layer: select target then hide A; menu no rule and zero write.
                ContextMenuStrip hm = T306OpenBarMenu(c, "t306-target", out sel);
                try { hm.Close(); } catch { }
                T299ClickHeader(c, "t306-layer-a");
                T303Refresh(c, 3000);
                int hiddenAfterHide = c.Undo.Count(c.Project, c.Doc.Id);
                ContextMenuStrip hmenu = c.Host.CreateSourceMenuForTest();
                Check("T306 hidden layer no rule menu", T306RuleRoot(hmenu) == null, "");
                try { hmenu.Close(); } catch { }
                Check("T306 hidden deny zero write", c.Undo.Count(c.Project, c.Doc.Id) == hiddenAfterHide
                    && T306Bar(c, "t306-target").RuleOverride == SvRuleKind.KeepBase, "");
                T299ClickHeader(c, "t306-layer-a");
                T303Refresh(c, 3000);

                // Unsupported target: no rule menu, no write.
                int unsupportedUndo = c.Undo.Count(c.Project, c.Doc.Id);
                c.Doc.SvUnsupported = true;
                ContextMenuStrip um = c.Host.CreateSourceMenuForTest();
                Check("T306 unsupported no rule menu", T306RuleRoot(um) == null, "");
                try { um.Close(); } catch { }
                c.Doc.SvUnsupported = false;
                T303Refresh(c, 3000);
                Check("T306 unsupported deny zero write", c.Undo.Count(c.Project, c.Doc.Id) == unsupportedUndo, "");

                // Missing/Empty bar rule editable; composite still skips.
                int undo1 = c.Undo.Count(c.Project, c.Doc.Id);
                T306ChangeRule(c, "t306-missing", SvRuleKind.Restore, "missing rule");
                Check("T306 missing rule edit one undo", c.Undo.Count(c.Project, c.Doc.Id) == undo1 + 1
                    && T306Bar(c, "t306-missing").RuleOverride == SvRuleKind.Restore, "");
                T306ChangeRule(c, "t306-empty", SvRuleKind.Restore, "empty rule");
                Check("T306 empty rule edit one undo", c.Undo.Count(c.Project, c.Doc.Id) == undo1 + 2
                    && T306Bar(c, "t306-empty").RuleOverride == SvRuleKind.Restore, "");
                CompositeResult rs = T306Compose(c, "missing/empty skip");
                Check("T306 missing/empty still source skip", rs != null
                    && C81FindSkip(rs, "t306-layer-a", "t306-missing") != null
                    && C81FindSkip(rs, "t306-layer-a", "t306-empty").Reason == CompositeSkipReason.Empty, "");

                // Cross-layer move preserves rule.
                SvRuleKind ruleBeforeMove = T306Bar(c, "t306-target").RuleOverride ?? SvRuleKind.Restore;
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                SvBarEditSession move = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                string err;
                Check("T306 cross-layer move", move.MoveBarToLayer("t306-target", "t306-layer-c", out err)
                    && move.TryCommit(out err), err);
                T303Refresh(c, 3000);
                SvBarData moved = T306Bar(c, "t306-target");
                Check("T306 cross-layer move keeps rule", moved != null && moved.LayerId == "t306-layer-c"
                    && moved.RuleOverride == ruleBeforeMove, moved == null ? "null" : "layer=" + moved.LayerId + " rule=" + moved.RuleOverride);

                // Stale menu: open then delete bar; click must not write.
                T297Ctx c2 = T298CreateContext(fixture);
                if (c2 != null)
                {
                    try
                    {
                        T303Refresh(c2, 3000);
                        int u0 = c2.Undo.Count(c2.Project, c2.Doc.Id);
                        bool sel2;
                        ContextMenuStrip sm = T306OpenBarMenu(c2, "t306-target", out sel2);
                        ToolStripMenuItem sr = T306RuleRoot(sm);
                        ToolStripMenuItem item = T306RuleItem(sr, SvRuleKind.Restore);
                        SvLayerData layer = T299FindLayer(c2, "t306-layer-a");
                        SvBarData raw = T306Bar(c2, "t306-target");
                        if (layer != null && raw != null) layer.Bars.Remove(raw);
                        try { if (item != null) item.PerformClick(); } catch { }
                        T303Refresh(c2, 3000);
                        Check("T306 stale/deleted menu zero write", c2.Undo.Count(c2.Project, c2.Doc.Id) == u0
                            && T306Bar(c2, "t306-target") == null, "");
                    }
                    finally { T298Cleanup(c2, null); }
                }

                // Stale menu: open, switch target tab, click must not write original bar.
                T297Ctx c3 = T298CreateContext(fixture);
                if (c3 != null)
                {
                    try
                    {
                        T303Refresh(c3, 3000);
                        bool sel3;
                        ContextMenuStrip sm3 = T306OpenBarMenu(c3, "t306-target", out sel3);
                        ToolStripMenuItem sr3 = T306RuleRoot(sm3);
                        ToolStripMenuItem item3 = T306RuleItem(sr3, SvRuleKind.Restore);
                        SvRuleKind before = T306Bar(c3, "t306-target").RuleOverride ?? SvRuleKind.Restore;
                        MethodInfo dup2 = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (dup2 != null) dup2.Invoke(c3.Mf, new object[] { 0 });
                        Application.DoEvents();
                        try { if (item3 != null) item3.PerformClick(); } catch { }
                        T303Refresh(c3, 3000);
                        Check("T306 stale switched-target menu zero write",
                            T306Bar(c3, "t306-target") != null
                            && T306Bar(c3, "t306-target").RuleOverride == before, "");
                    }
                    finally { T298Cleanup(c3, null); }
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T306RunTabAndUndo()
        {
            string fixture = T306CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                T306ChangeRule(c, "t306-target", SvRuleKind.Merge, "tab original merge");
                Check("T306 tab original rule", T306Bar(c, "t306-target").RuleOverride == SvRuleKind.Merge, "");
                MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (dup != null) dup.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                Check("T306 copied tab has same rule initially",
                    T298BarInDoc(c.Mf.CurrentBeatmapDoc(), "t306-target") != null
                    && T298BarInDoc(c.Mf.CurrentBeatmapDoc(), "t306-target").RuleOverride == SvRuleKind.Merge, "");
                T306ChangeRule(c, "t306-target", SvRuleKind.Restore, "tab copy restore");
                Check("T306 copy tab rule independent", T298BarInDoc(c.Mf.CurrentBeatmapDoc(), "t306-target").RuleOverride == SvRuleKind.Restore
                    && T306Bar(c, "t306-target").RuleOverride == SvRuleKind.Merge, "");
                MethodInfo sw = typeof(MainForm).GetMethod("SwitchBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (sw != null) sw.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                Check("T306 original tab rule not cross-contaminated", T306Bar(c, "t306-target").RuleOverride == SvRuleKind.Merge, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T306RunLegacyNull()
        {
            string fixture = T306CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                SvLayerData layer = T299FindLayer(c, "t306-layer-a");
                Sheet targetSheet = C81SheetByName(c.Project, "T306 Target");
                Check("T306 legacy source", layer != null && targetSheet != null, "");
                if (layer == null || targetSheet == null) return;
                layer.Bars.Add(new SvBarData("t306-legacy", layer.Id, targetSheet.Id, 8000, 8500));
                T303Refresh(c, 3000);
                SvBarData legacy = T306Bar(c, "t306-legacy");
                Check("T306 legacy null initial", legacy != null && !legacy.RuleOverride.HasValue
                    && layer.DefaultRule == SvRuleKind.KeepBase, "");
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirty0 = c.Project.Dirty;
                bool selected;
                ContextMenuStrip m = T306OpenBarMenu(c, "t306-legacy", out selected);
                ToolStripMenuItem root = T306RuleRoot(m);
                Check("T306 legacy menu checked old layer rule", root != null
                    && T306RuleItem(root, SvRuleKind.KeepBase).Checked
                    && T306CheckedRuleCount(root) == 1, "");
                bool same = T303ClickMenu(m, T306RuleItem(root, SvRuleKind.KeepBase));
                T303Refresh(c, 3000);
                Check("T306 legacy same old rule zero write/materialize", same
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0 && c.Project.Dirty == dirty0
                    && !T306Bar(c, "t306-legacy").RuleOverride.HasValue, "");

                T306ChangeRule(c, "t306-legacy", SvRuleKind.Restore, "legacy explicit restore");
                SvBarData after = T306Bar(c, "t306-legacy");
                Check("T306 legacy explicit rule materializes", after != null
                    && after.RuleOverride == SvRuleKind.Restore
                    && layer.DefaultRule == SvRuleKind.KeepBase
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void RunSection_82()
        {
            Console.WriteLine("---- 82. S1.2-02 rule edit ----");
            T306RunMenuBasics();
            T306RunDenyAndSkip();
            T306RunLegacyNull();
            T306RunTabAndUndo();
        }
    }
}
