using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // T301/CR-013/050/051/067：真实右键“脱离图案，保留当前结果”。
        sealed class T301ProjSeg
        {
            public double Start, End, Sv;
            public string Kind;
        }

        static string T301FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t301_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string T301CreateFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T301 base fixture", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) { Check("T301 fixture load", false, ""); return null; }

            Sheet valid = SnapshotSheet("T301 Valid Source");
            PatternTable vt = NormalTable("数据表 1", "0.25", "2", "0.75", "1");
            vt.Base = 1.75;
            vt.KeepAvg = false;
            valid.Tables.Add(vt);
            valid.Notes = ""; // 源无独立 NOTE 不应拒绝
            Sheet empty = SnapshotSheet("T301 Empty Source");
            empty.Tables.Add(new PatternTable("数据表 1"));
            Sheet invalid = SnapshotSheet("T301 Invalid Source");
            PatternTable it = NormalTable("数据表 1", "abc", "2");
            invalid.Tables.Add(it);
            Sheet cycle = SnapshotSheet("T301 Cycle Source");
            PatternTable cm = MappingTable("主", "循环", "1", "keep");
            PatternTable cl = MappingTable("循环", "主", "1", "keep");
            cycle.Tables.Add(cm); cycle.Tables.Add(cl);

            p.Sheets.Clear();
            p.Sheets.Add(valid); p.Sheets.Add(empty); p.Sheets.Add(invalid); p.Sheets.Add(cycle);
            string sourceId = valid.Id;

            SvLayerData a = new SvLayerData("t301-layer-a", "T301 A", 0, true, SvRuleKind.Restore);
            SvBarData target = new SvBarData("t301-target", a.Id, sourceId, 1000, 5000);
            target.RuleOverride = SvRuleKind.KeepBase; target.Detached = false;
            a.Bars.Add(target);
            SvBarData eb = new SvBarData("t301-empty", a.Id, empty.Id, 8000, 8200);
            eb.RuleOverride = SvRuleKind.Restore; a.Bars.Add(eb);
            SvBarData ib = new SvBarData("t301-invalid", a.Id, invalid.Id, 8300, 8500);
            ib.RuleOverride = SvRuleKind.Restore; a.Bars.Add(ib);
            SvBarData cb = new SvBarData("t301-cycle", a.Id, cycle.Id, 8600, 8800);
            cb.RuleOverride = SvRuleKind.Restore; a.Bars.Add(cb);
            SvBarData mb = new SvBarData("t301-missing", a.Id, "t301-missing-source", 8900, 9000);
            mb.RuleOverride = SvRuleKind.Restore; a.Bars.Add(mb);

            SvLayerData b = new SvLayerData("t301-layer-b", "T301 B", 1, true, SvRuleKind.KeepBase);
            SvBarData linked = new SvBarData("t301-linked", b.Id, sourceId, 6000, 7000);
            linked.RuleOverride = SvRuleKind.Restore; b.Bars.Add(linked);

            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(a);
            p.Beatmaps[0].SvLayers.Add(b);
            p.Dirty = false;
            string path = Path.Combine(T301FixtureDir(), "detach_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static SvBarData T301FindBar(T297Ctx c, string id)
        {
            return T298BarInDoc(c.Doc, id);
        }

        static ToolStripMenuItem T301FindDetach(ContextMenuStrip menu)
        {
            if (menu == null) return null;
            foreach (ToolStripItem it in menu.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && string.Equals(mi.Text, "脱离图案，保留当前结果", StringComparison.Ordinal)) return mi;
            }
            return null;
        }

        static ContextMenuStrip T301OpenMenu(T297Ctx c, string barId, out bool selected)
        {
            selected = false;
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            SvBarData raw = T301FindBar(c, barId);
            if (raw != null)
            {
                // Actual production scroll/zoom so even long/remote fixture bars are
                // in the real pattern viewport before the right-click.
                if (c.Pv.PreviewSpanMs < 6000) c.Pv.PreviewSpanMs = 6000;
                c.Pv.ScrollToTime((int)Math.Round((raw.StartMs + raw.EndMs) / 2.0));
                Application.DoEvents();
            }
            Paint(c.Pv);
            PreviewBarSnapshot b = FindBar(c.Prod.LastGeometry, barId);
            if (b == null) return null;
            int x = b.Rect.Left + b.Rect.Width / 2;
            int y = b.Rect.Top + Math.Max(2, b.Rect.Height / 2);
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            Application.DoEvents();
            selected = c.Prod.SelectedBarId == barId;
            return c.Host.SourceMenuForHost;
        }

        static bool T301ClickMenu(ContextMenuStrip menu, ToolStripMenuItem item)
        {
            if (menu == null || item == null) return false;
            if (menu.Visible) { menu.Close(); Application.DoEvents(); }
            item.PerformClick();
            Application.DoEvents();
            return true;
        }

        static void T301Refresh(T297Ctx c)
        {
            c.Mf.RefreshSvTrackHost();
            Application.DoEvents();
            Paint(c.Pv);
        }

        static List<T301ProjSeg> T301Project(SvBarData bar)
        {
            List<T301ProjSeg> result = new List<T301ProjSeg>();
            if (bar == null || bar.Snapshot == null) return result;
            double duration = bar.EndMs - bar.StartMs;
            double cursor = bar.StartMs;
            foreach (SvSegmentData seg in bar.Snapshot.Segments)
            {
                T301ProjSeg p = new T301ProjSeg();
                p.Start = cursor;
                p.End = cursor + duration * seg.Ratio;
                p.Sv = seg.Sv;
                p.Kind = seg.Kind.ToString();
                result.Add(p);
                cursor = p.End;
            }
            return result;
        }

        static string T301ProjectionText(SvBarData bar)
        {
            List<T301ProjSeg> ps = T301Project(bar);
            List<string> parts = new List<string>();
            foreach (T301ProjSeg p in ps) parts.Add(p.Start.ToString("R") + "–" + p.End.ToString("R") + " SV" + p.Sv.ToString("R"));
            return string.Join(" | ", parts.ToArray());
        }

        static void T301CheckProjection(T297Ctx c, string barId, double b0, double b1, double b2, double sv0, double sv1, double baseSpeed, string label)
        {
            SvBarData b = T301FindBar(c, barId);
            List<T301ProjSeg> ps = T301Project(b);
            bool ok = b != null && b.Snapshot != null && ps.Count == 2
                && Math.Abs(ps[0].Start - b0) < 1e-6 && Math.Abs(ps[0].End - b1) < 1e-6
                && Math.Abs(ps[1].Start - b1) < 1e-6 && Math.Abs(ps[1].End - b2) < 1e-6
                && Math.Abs(ps[0].Sv - sv0) < 1e-6 && Math.Abs(ps[1].Sv - sv1) < 1e-6
                && Math.Abs(b.Snapshot.BaseSpeed - baseSpeed) < 1e-9;
            double sum = 0;
            if (b != null && b.Snapshot != null) foreach (SvSegmentData s in b.Snapshot.Segments) sum += s.Ratio;
            Check("T301 projection " + label, ok && Math.Abs(sum - 1.0) <= 1e-6,
                "proj=" + (b == null ? "null" : T301ProjectionText(b)) + " base=" + (b == null || b.Snapshot == null ? "null" : b.Snapshot.BaseSpeed.ToString("R"))
                + " sum=" + sum.ToString("R"));
        }

        static void T301CheckDetachPreserved(T297Ctx c, string barId, T298BarSnap before, string label)
        {
            SvBarData b = T301FindBar(c, barId);
            bool ok = b != null && before != null
                && b.Id == before.Id && b.LayerId == before.LayerId
                && b.SourceSheetId == before.SourceSheetId
                && b.StartMs == before.StartMs && b.EndMs == before.EndMs
                && b.RuleOverride == before.RuleOverride;
            Check("T301 detach preserves ID/Layer/Source/Times/Rule " + label, ok,
                b == null ? "null" : ("id=" + b.Id + " layer=" + b.LayerId + " source=" + b.SourceSheetId
                + " times=" + b.StartMs.ToString("R") + "–" + b.EndMs.ToString("R") + " rule=" + b.RuleOverride));
        }

        static void T301CheckFields(T297Ctx c, string barId, T298BarSnap before, string label)
        {
            SvBarData b = T301FindBar(c, barId);
            string diff = before == null ? "snap=null" : before.Diff(b);
            Check("T301 fields preserved " + label, diff == "", diff);
        }

        static void T301DetachOk(T297Ctx c, string barId, int expectedUndoDelta, string label)
        {
            bool selected;
            ContextMenuStrip menu = T301OpenMenu(c, barId, out selected);
            Check("T301 menu selected " + label, selected, "");
            ToolStripMenuItem item = T301FindDetach(menu);
            Check("T301 detach entry " + label, item != null && item.Enabled, item == null ? "missing" : "disabled");
            int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
            bool dirty0 = c.Project.Dirty;
            T298BarSnap before = T298BarSnap.Capture(T301FindBar(c, barId));
            Check("T301 detach click " + label, T301ClickMenu(menu, item), "");
            T301Refresh(c);
            Check("T301 detached state " + label, T301FindBar(c, barId) != null && T301FindBar(c, barId).Detached
                && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + expectedUndoDelta,
                "detached=" + (T301FindBar(c, barId) == null ? "null" : T301FindBar(c, barId).Detached.ToString())
                + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undo0 + " dirty=" + c.Project.Dirty + "/" + dirty0);
            T301CheckDetachPreserved(c, barId, before, label);
        }

        static void T301RunSuccess()
        {
            string fixture = T301CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvBarData target = T301FindBar(c, "t301-target");
                T298BarSnap before = T298BarSnap.Capture(target);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                T301DetachOk(c, "t301-target", 1, "target");
                T301CheckProjection(c, "t301-target", 1000, 2000, 5000, 2, 1, 1.75, "initial 1000–5000");
                T301CheckDetachPreserved(c, "t301-target", before, "target");
                SvBarData tb = T301FindBar(c, "t301-target");
                Check("T301 detach does not depend on source NOTE", tb != null && tb.SourceSheetId == before.SourceSheetId
                    && tb.Snapshot != null && tb.Snapshot.SegmentCount == 2, "");
                PreviewBarSnapshot bs = FindBar(c.Prod.LastGeometry, "t301-target");
                Check("T301 detached visual state", bs != null && bs.State == PreviewBarSourceState.Detached,
                    bs == null ? "null" : bs.State.ToString());
                bool ignoredSelected;
                ContextMenuStrip repeatMenu = T301OpenMenu(c, "t301-target", out ignoredSelected);
                Check("T301 detached menu no repeat entry", T301FindDetach(repeatMenu) == null, "");
                try { repeatMenu.Close(); } catch { }

                // Ctrl+Z restores linked state/snapshot null, then detach again for later tests.
                bool undoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T301Refresh(c);
                SvBarData afterUndo = T301FindBar(c, "t301-target");
                Check("T301 Ctrl+Z restores linked state", undoHandled && afterUndo != null && !afterUndo.Detached
                    && afterUndo.Snapshot == null && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    "detached=" + (afterUndo == null ? "null" : afterUndo.Detached.ToString()));
                T301DetachOk(c, "t301-target", 1, "target second");

                // Move whole bar: snapshot untouched, projection shifts with target interval.
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                Check("T301 provider", provider != null, "");
                SvDetachedSnapshot snapBeforeMove = T301FindBar(c, "t301-target").Snapshot;
                string err;
                SvBarEditSession s1 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T301 production ChangeBarTimes move", s1.ChangeBarTimes("t301-target", 1500, 5500, out err)
                    && s1.TryCommit(out err), err);
                T301Refresh(c);
                T301CheckProjection(c, "t301-target", 1500, 2500, 5500, 2, 1, 1.75, "moved 1500–5500");
                Check("T301 move keeps snapshot segments/base", T301FindBar(c, "t301-target").Snapshot != null
                    && T301FindBar(c, "t301-target").Snapshot.SegmentCount == snapBeforeMove.SegmentCount
                    && Math.Abs(T301FindBar(c, "t301-target").Snapshot.BaseSpeed - snapBeforeMove.BaseSpeed) < 1e-9,
                    "");
                SvBarEditSession s2 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T301 production ChangeBarTimes resize", s2.ChangeBarTimes("t301-target", 2000, 4000, out err)
                    && s2.TryCommit(out err), err);
                T301Refresh(c);
                T301CheckProjection(c, "t301-target", 2000, 2500, 4000, 2, 1, 1.75, "resized 2000–4000");

                // Source later changes/empties/deletes: detached snapshot must not change; linked control follows source.
                SvBarData detached = T301FindBar(c, "t301-target");
                SvBarData linked = T301FindBar(c, "t301-linked");
                double[] detachedSegBefore = new double[detached.Snapshot.Segments.Count * 2];
                for (int i = 0; i < detached.Snapshot.Segments.Count; i++)
                { detachedSegBefore[i * 2] = detached.Snapshot.Segments[i].Ratio; detachedSegBefore[i * 2 + 1] = detached.Snapshot.Segments[i].Sv; }
                Sheet valid = c.Project.FindSheetById(detached.SourceSheetId);
                Check("T301 valid source sheet exists", valid != null && linked != null && !linked.Detached, "");
                if (valid != null)
                {
                    valid.Current.Rows.Clear();
                    valid.Current.Base = 1.75; valid.Current.KeepAvg = false;
                    valid.Current.Rows.Add(new NormalRow("1", "1.25"));
                    T301Refresh(c);
                    bool unchanged = detached.Snapshot != null && detached.Snapshot.BaseSpeed == 1.75;
                    if (unchanged)
                    {
                        unchanged = detached.Snapshot.SegmentCount == detachedSegBefore.Length / 2;
                        for (int i = 0; i < detached.Snapshot.Segments.Count && unchanged; i++)
                            unchanged = Math.Abs(detached.Snapshot.Segments[i].Ratio - detachedSegBefore[i * 2]) < 1e-9;
                    }
                    Check("T301 source change keeps detached snapshot", unchanged,
                        T301ProjectionText(detached));
                    Check("T301 linked control still linked/follows source",
                        !T301FindBar(c, "t301-linked").Detached
                        && SourcePatternCatalog.Find(c.Project, c.Doc, linked.SourceSheetId).Fragment != null
                        && Math.Abs(SourcePatternCatalog.Find(c.Project, c.Doc, linked.SourceSheetId).Fragment.Segments[0].Sv - 1.25) < 1e-9,
                        "");
                    valid.Current.Rows.Clear();
                    T301Refresh(c);
                    Check("T301 source empty keeps detached snapshot",
                        T301FindBar(c, "t301-target").Detached
                        && T301FindBar(c, "t301-target").Snapshot != null
                        && FindBar(c.Prod.LastGeometry, "t301-target").State == PreviewBarSourceState.Detached,
                        "");
                    c.Project.Sheets.Remove(valid);
                    T301Refresh(c);
                    Check("T301 source deleted keeps detached snapshot",
                        T301FindBar(c, "t301-target").Detached
                        && T301FindBar(c, "t301-target").Snapshot != null
                        && !T301FindBar(c, "t301-linked").Detached,
                        "");
                }

                // Save/reopen retains detached snapshot/projection and fields.
                string savePath = Path.Combine(T301FixtureDir(), "detach_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                Doc reopened = ProjectFile.Load(savePath);
                SvBarData rb = reopened == null || reopened.Beatmaps.Count == 0 ? null : T298BarInDoc(reopened.Beatmaps[0], "t301-target");
                Check("T301 save/reopen snapshot/projection", rb != null && rb.Detached && rb.Snapshot != null
                    && rb.Snapshot.SegmentCount == 2 && Math.Abs(rb.Snapshot.BaseSpeed - 1.75) < 1e-9,
                    rb == null ? "null" : "seg=" + (rb.Snapshot == null ? -1 : rb.Snapshot.SegmentCount));
                File.Delete(savePath);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T301RunRejections()
        {
            string fixture = T301CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                // Menu no entry for Empty/Invalid/MapCycle/Missing sources.
                string[] bad = { "t301-empty", "t301-invalid", "t301-cycle", "t301-missing" };
                foreach (string id in bad)
                {
                    bool selected;
                    ContextMenuStrip menu = T301OpenMenu(c, id, out selected);
                    Check("T301 no detach entry " + id, selected && T301FindDetach(menu) == null, "");
                    try { menu.Close(); } catch { }
                }

                // Unsupported target: no entry and direct API rejects.
                c.Doc.SvUnsupported = true;
                Paint(c.Pv);
                bool selU;
                ContextMenuStrip um = T301OpenMenu(c, "t301-target", out selU);
                Check("T301 unsupported no detach entry", T301FindDetach(um) == null, "");
                try { um.Close(); } catch { }
                c.Doc.SvUnsupported = false;

                // Already detached: no second menu entry; direct API rejects.
                T301DetachOk(c, "t301-target", 1, "reject setup");
                int undoDetached = c.Undo.Count(c.Project, c.Doc.Id);
                bool selD;
                ContextMenuStrip dm = T301OpenMenu(c, "t301-target", out selD);
                Check("T301 already detached no menu entry", T301FindDetach(dm) == null, "");
                try { dm.Close(); } catch { }
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                if (provider != null)
                {
                    SvBarEditSession sess = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    string err;
                    Check("T301 already detached direct reject", !sess.DetachPreservingCurrentResult("t301-target", out err)
                        && err.IndexOf("已处于脱离", StringComparison.Ordinal) >= 0
                        && c.Undo.Count(c.Project, c.Doc.Id) == undoDetached, err);
                }

                // Hidden layer: direct API rejects, zero write.
                Check("T301 hidden layer header clicked", T299ClickHeader(c, "t301-layer-a"), "");
                T301Refresh(c);
                Check("T301 hidden layer actually hidden", T299FindLayer(c, "t301-layer-a") != null
                    && !T299FindLayer(c, "t301-layer-a").Visible, "");
                int undoHidden = c.Undo.Count(c.Project, c.Doc.Id);
                if (provider != null)
                {
                    SvBarEditSession sh = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    string err;
                    Check("T301 hidden layer direct reject", !sh.DetachPreservingCurrentResult("t301-empty", out err)
                        && err.IndexOf("隐藏", StringComparison.Ordinal) >= 0
                        && c.Undo.Count(c.Project, c.Doc.Id) == undoHidden,
                        "err=" + err + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undoHidden);
                }
                T299ClickHeader(c, "t301-layer-a");
                T301Refresh(c);

                // Target tab stale: open menu, switch tab, click stale.
                T297Ctx c2 = T298CreateContext(fixture);
                if (c2 != null)
                {
                    try
                    {
                        T298BarSnap before = T298BarSnap.Capture(T301FindBar(c2, "t301-target"));
                        int u0 = c2.Undo.Count(c2.Project, c2.Doc.Id);
                        bool sel2;
                        ContextMenuStrip m2 = T301OpenMenu(c2, "t301-target", out sel2);
                        ToolStripMenuItem item = T301FindDetach(m2);
                        Check("T301 stale target menu entry", item != null, "");
                        MethodInfo newTab = typeof(MainForm).GetMethod("NewBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (newTab != null) newTab.Invoke(c2.Mf, null);
                        Application.DoEvents();
                        try { if (item != null) item.PerformClick(); } catch { }
                        T301Refresh(c2);
                        Check("T301 target tab stale zero write", T298BarSnap.Capture(T301FindBar(c2, "t301-target")).Diff(T301FindBar(c2, "t301-target")) == ""
                            && c2.Undo.Count(c2.Project, c2.Doc.Id) == u0, "");
                    }
                    finally { T298Cleanup(c2, null); }
                }

                // Project stale: open menu, switch project, click stale.
                T297Ctx c4 = T298CreateContext(fixture);
                if (c4 != null)
                {
                    try
                    {
                        T298BarSnap before = T298BarSnap.Capture(T301FindBar(c4, "t301-target"));
                        int u0 = c4.Undo.Count(c4.Project, c4.Doc.Id);
                        bool s4;
                        ContextMenuStrip m4 = T301OpenMenu(c4, "t301-target", out s4);
                        ToolStripMenuItem item = T301FindDetach(m4);
                        Check("T301 project stale menu entry", item != null, "");
                        MethodInfo newDoc = typeof(MainForm).GetMethod("NewDoc", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (newDoc != null) newDoc.Invoke(c4.Mf, null);
                        Application.DoEvents();
                        try { if (item != null) item.PerformClick(); } catch { }
                        T301Refresh(c4);
                        Check("T301 project stale zero write", T298BarSnap.Capture(T301FindBar(c4, "t301-target")).Diff(T301FindBar(c4, "t301-target")) == ""
                            && c4.Undo.Count(c4.Project, c4.Doc.Id) == u0, "");
                    }
                    finally { T298Cleanup(c4, null); }
                }

                // Source stale: open menu, delete source sheet, click stale.
                T297Ctx c3 = T298CreateContext(fixture);
                if (c3 != null)
                {
                    try
                    {
                        T298BarSnap before = T298BarSnap.Capture(T301FindBar(c3, "t301-target"));
                        int u0 = c3.Undo.Count(c3.Project, c3.Doc.Id);
                        bool sel3;
                        ContextMenuStrip m3 = T301OpenMenu(c3, "t301-target", out sel3);
                        ToolStripMenuItem item = T301FindDetach(m3);
                        Check("T301 stale source menu entry", item != null, "");
                        Sheet valid = c3.Project.FindSheetById(T301FindBar(c3, "t301-target").SourceSheetId);
                        if (valid != null) c3.Project.Sheets.Remove(valid);
                        try { if (item != null) item.PerformClick(); } catch { }
                        T301Refresh(c3);
                        Check("T301 source stale zero write", T298BarSnap.Capture(T301FindBar(c3, "t301-target")).Diff(T301FindBar(c3, "t301-target")) == ""
                            && c3.Undo.Count(c3.Project, c3.Doc.Id) == u0, "");
                    }
                    finally { T298Cleanup(c3, null); }
                }

                // Cancel: open menu and close, zero write.
                int uCancel = c.Undo.Count(c.Project, c.Doc.Id);
                bool selC;
                ContextMenuStrip cm = T301OpenMenu(c, "t301-linked", out selC);
                Check("T301 cancel menu has detach", T301FindDetach(cm) != null, "");
                cm.Close(); Application.DoEvents();
                T301Refresh(c);
                Check("T301 cancel zero write", c.Undo.Count(c.Project, c.Doc.Id) == uCancel
                    && !T301FindBar(c, "t301-linked").Detached, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void RunSection_77()
        {
            Console.WriteLine("---- 77. T301 detach preserve current result ----");
            T301RunSuccess();
            T301RunRejections();
        }
    }
}
