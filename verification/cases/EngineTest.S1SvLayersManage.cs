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
        // T299/CR-031/032/033：真实 MainForm/BP 图层菜单与表头可见切换。
        sealed class T299LayerSnap
        {
            public string Id, Name;
            public int Order;
            public bool Visible;
            public SvRuleKind DefaultRule;
            public List<T298BarSnap> Bars = new List<T298BarSnap>();

            public static T299LayerSnap Capture(SvLayerData l)
            {
                if (l == null) return null;
                T299LayerSnap s = new T299LayerSnap();
                s.Id = l.Id; s.Name = l.Name; s.Order = l.Order; s.Visible = l.Visible; s.DefaultRule = l.DefaultRule;
                if (l.Bars != null) foreach (SvBarData b in l.Bars) s.Bars.Add(T298BarSnap.Capture(b));
                return s;
            }

            public string Diff(SvLayerData l, int expectedOrder, bool expectedVisible)
            {
                if (l == null) return "layer=null";
                List<string> bad = new List<string>();
                if (l.Id != Id) bad.Add("id");
                if (l.Name != Name) bad.Add("name");
                if (l.Order != expectedOrder) bad.Add("order=" + l.Order + "/" + expectedOrder);
                if (l.Visible != expectedVisible) bad.Add("visible");
                if (l.DefaultRule != DefaultRule) bad.Add("defaultRule");
                if (l.Bars == null || l.Bars.Count != Bars.Count) bad.Add("barCount");
                else for (int i = 0; i < Bars.Count; i++)
                {
                    string d = Bars[i].Diff(l.Bars[i]);
                    if (d.Length > 0) bad.Add("bar[" + i + "]:" + d);
                }
                return bad.Count == 0 ? "" : string.Join(",", bad.ToArray());
            }
        }

        static string T299FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t299_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string T299CreateFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T299 base fixture", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) { Check("T299 fixture load", false, ""); return null; }
            string sourceId = "";
            for (int i = 0; i < p.Beatmaps[0].SvLayers.Count; i++)
            {
                SvLayerData l = p.Beatmaps[0].SvLayers[i];
                if (l != null && l.Bars != null && l.Bars.Count > 0) { sourceId = l.Bars[0].SourceSheetId; break; }
            }
            if (string.IsNullOrEmpty(sourceId)) { Check("T299 fixture source", false, ""); return null; }

            SvLayerData a = new SvLayerData("t299-layer-a", "A层", 0, true, SvRuleKind.Restore);
            SvBarData ba = new SvBarData("t299-bar-a", a.Id, sourceId, 100, 200);
            ba.RuleOverride = SvRuleKind.KeepBase;
            ba.Detached = false; ba.Snapshot = null;
            a.Bars.Add(ba);

            SvLayerData b = new SvLayerData("t299-layer-b", "B层", 1, true, SvRuleKind.KeepBase);
            SvBarData bb = new SvBarData("t299-bar-b", b.Id, sourceId, 300, 400);
            bb.RuleOverride = SvRuleKind.Restore;
            bb.Detached = false; bb.Snapshot = null;
            b.Bars.Add(bb);

            SvLayerData empty = new SvLayerData("t299-layer-empty", "空层", 2, true, SvRuleKind.Restore);
            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(a);
            p.Beatmaps[0].SvLayers.Add(b);
            p.Beatmaps[0].SvLayers.Add(empty);
            p.Dirty = false;
            string path = Path.Combine(T299FixtureDir(), "layers_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static SvLayerData T299FindLayer(T297Ctx c, string id)
        {
            if (c == null || c.Doc == null || c.Doc.SvLayers == null) return null;
            foreach (SvLayerData l in c.Doc.SvLayers)
                if (l != null && string.Equals(l.Id, id, StringComparison.Ordinal)) return l;
            return null;
        }

        static PatternTrack T299FindTrack(T297Ctx c, string layerId)
        {
            if (c == null || c.Prod == null || c.Prod.LastGeometry == null) return null;
            PatternTrack[] tracks = c.Prod.LastGeometry.Tracks;
            for (int i = 0; i < tracks.Length; i++)
                if (tracks[i] != null && string.Equals(tracks[i].TrackId, layerId, StringComparison.Ordinal)) return tracks[i];
            return null;
        }

        static List<string> T299LayerIds(T297Ctx c)
        {
            List<string> ids = new List<string>();
            if (c != null && c.Doc != null && c.Doc.SvLayers != null)
                foreach (SvLayerData l in c.Doc.SvLayers) ids.Add(l == null ? "" : l.Id);
            return ids;
        }

        static bool T299OrdersSynced(T297Ctx c)
        {
            if (c == null || c.Doc == null || c.Doc.SvLayers == null) return false;
            for (int i = 0; i < c.Doc.SvLayers.Count; i++)
                if (c.Doc.SvLayers[i] == null || c.Doc.SvLayers[i].Order != i) return false;
            return true;
        }

        static ToolStripMenuItem T299FindMenu(ContextMenuStrip menu, string text)
        {
            if (menu == null) return null;
            foreach (ToolStripItem it in menu.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && string.Equals(mi.Text, text, StringComparison.Ordinal)) return mi;
            }
            return null;
        }

        static ContextMenuStrip T299OpenLayerMenu(T297Ctx c, string layerId, out bool selected)
        {
            selected = false;
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            Paint(c.Pv);
            PatternTrack track = T299FindTrack(c, layerId);
            if (track == null) { Check("T299 track visible " + layerId, false, ""); return null; }
            int x = track.Rect.Left + Math.Max(2, track.Rect.Width / 2);
            int y = (int)Math.Round(c.Pv.YOf(1000));
            string selectionBefore = c.Prod.SelectedTrackId;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            Application.DoEvents();
            selected = c.Prod.SelectedTrackId == selectionBefore
                && T299FindMenu(c.Host.SourceMenuForHost, "图层左移一位") != null;
            return c.Host.SourceMenuForHost;
        }

        static bool T299ClickMenu(ContextMenuStrip menu, ToolStripMenuItem item)
        {
            if (menu == null || item == null) return false;
            if (menu.Visible) { menu.Close(); Application.DoEvents(); }
            item.PerformClick();
            Application.DoEvents();
            return true;
        }

        static bool T299ClickHeader(T297Ctx c, string layerId)
        {
            Paint(c.Pv);
            PatternTrack track = T299FindTrack(c, layerId);
            if (track == null || track.HeaderButtonRect.IsEmpty) return false;
            int x = track.HeaderButtonRect.Left + track.HeaderButtonRect.Width / 2;
            int y = track.HeaderButtonRect.Top + track.HeaderButtonRect.Height / 2;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            Application.DoEvents();
            return true;
        }

        static bool T299SelectBar(T297Ctx c, string barId)
        {
            Paint(c.Pv);
            PreviewBarSnapshot b = FindBar(c.Prod.LastGeometry, barId);
            if (b == null) return false;
            int x = b.Rect.Left + b.Rect.Width / 2;
            int y = b.Rect.Top + Math.Max(2, b.Rect.Height / 2);
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            Application.DoEvents();
            return c.Prod.SelectedBarId == barId;
        }

        static bool T299DraftActive(T297Ctx c)
        {
            BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            object drag = Field(c.Prod, "_draggingBar", priv);
            object create = Field(c.Prod, "_creatingBar", priv);
            object invalid = Field(c.Prod, "_draftInvalid", priv);
            return (drag is bool && (bool)drag) || (create is bool && (bool)create) || (invalid is bool && (bool)invalid);
        }

        static bool T299PressDelete(T297Ctx c)
        {
            PreviewPatternKeyEvent del = new PreviewPatternKeyEvent();
            del.Key = Keys.Delete;
            del.PatternFocused = true;
            return c.Prod.TryHandleKey(del);
        }

        static bool T299SelectValidSource(T297Ctx c, string layerId, out string beforeSource, out string afterSource)
        {
            beforeSource = c.Mf.PatternSelectedSourceId;
            afterSource = beforeSource;
            bool selected;
            ContextMenuStrip menu = T299OpenLayerMenu(c, layerId, out selected);
            if (menu == null) return false;
            ToolStripMenuItem sourceItem = null;
            foreach (ToolStripItem it in menu.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi == null || !mi.Enabled || !(mi.Tag is string)) continue;
                SourcePatternOption o = SourcePatternCatalog.Find(c.Project, c.Doc, (string)mi.Tag);
                if (o != null && o.State == SourcePatternState.Ok) { sourceItem = mi; break; }
            }
            if (sourceItem == null) { try { menu.Close(); } catch { } return false; }
            T299ClickMenu(menu, sourceItem);
            afterSource = c.Mf.PatternSelectedSourceId;
            return !string.IsNullOrEmpty(afterSource);
        }

        static void T299Refresh(T297Ctx c)
        {
            c.Mf.RefreshSvTrackHost();
            Application.DoEvents();
            Paint(c.Pv);
        }

        static void T299CheckLayer(T297Ctx c, T299LayerSnap snap, string layerId, int order, bool visible, string label)
        {
            SvLayerData l = T299FindLayer(c, layerId);
            string diff = snap == null ? "snap=null" : snap.Diff(l, order, visible);
            Check("T299 " + label, diff == "", diff);
        }


        static ContextMenuStrip T299OpenMenuAt(T297Ctx c, Point p)
        {
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, p.X, p.Y, 0));
            Application.DoEvents();
            return c.Host.SourceMenuForHost;
        }

        static void T299RunStaleSelection()
        {
            string fixture = T299CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T299LayerSnap sa = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a"));
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirty0 = c.Project.Dirty;
                bool selected;
                // Open the menu for user layer A without changing selection.
                ContextMenuStrip aMenu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                Check("T299 stale setup targets user layer A without selecting it", selected, "");
                try { aMenu.Close(); } catch { }
                Paint(c.Pv);

                // Right-clicking the base track exposes no user layer actions.
                PatternTrack baseTrack = null;
                for (int i = 0; i < c.Prod.LastGeometry.Tracks.Length; i++)
                    if (c.Prod.LastGeometry.Tracks[i].Kind == PatternTrackKind.OsuBase)
                    { baseTrack = c.Prod.LastGeometry.Tracks[i]; break; }
                Check("T299 stale base track exists", baseTrack != null, "");
                if (baseTrack != null)
                {
                    Point bp = new Point(baseTrack.Rect.Left + baseTrack.Rect.Width / 2,
                        (int)Math.Round(c.Pv.YOf(1000)));
                    ContextMenuStrip bm = T299OpenMenuAt(c, bp);
                    Check("T299 stale base click no layer menu",
                        T299FindMenu(bm, "图层左移一位") == null
                        && T299FindMenu(bm, "图层右移一位") == null
                        && T299FindMenu(bm, "删除空图层") == null,
                        "selectedTrack=" + c.Prod.SelectedTrackId);
                    try { bm.Close(); } catch { }
                }

                // Right-click pattern blank/header area: also no layer actions.
                Rectangle pr = c.Prod.LastGeometry.PatternRect;
                Point blank = new Point(pr.Left + 5, pr.Top + 4);
                ContextMenuStrip blankMenu = T299OpenMenuAt(c, blank);
                Check("T299 stale pattern blank no layer menu",
                    T299FindMenu(blankMenu, "图层左移一位") == null
                    && T299FindMenu(blankMenu, "图层右移一位") == null
                    && T299FindMenu(blankMenu, "删除空图层") == null,
                    "selectedTrack=" + c.Prod.SelectedTrackId);
                try { blankMenu.Close(); } catch { }

                T299Refresh(c);
                Check("T299 stale base/blank leaves A list/Order/Undo/Dirty",
                    T299FindLayer(c, "t299-layer-a") != null
                    && string.Join(",", T299LayerIds(c).ToArray()) == "t299-layer-a,t299-layer-b,t299-layer-empty"
                    && T299OrdersSynced(c)
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0
                    && c.Project.Dirty == dirty0
                    && sa.Diff(T299FindLayer(c, "t299-layer-a"), 0, true) == "",
                    "ids=" + string.Join(",", T299LayerIds(c).ToArray())
                    + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undo0
                    + " dirty=" + c.Project.Dirty + "/" + dirty0);

                // A can still be targeted and moved normally after base/blank clicks.
                ContextMenuStrip again = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                Check("T299 stale recovery targets A again", selected, "");
                ToolStripMenuItem right = T299FindMenu(again, "图层右移一位");
                Check("T299 stale recovery A right enabled", right != null && right.Enabled, "");
                Check("T299 stale recovery A right clicked", T299ClickMenu(again, right), "");
                T299Refresh(c);
                Check("T299 stale recovery A right order/Undo",
                    string.Join(",", T299LayerIds(c).ToArray()) == "t299-layer-b,t299-layer-a,t299-layer-empty"
                    && T299OrdersSynced(c) && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    string.Join(",", T299LayerIds(c).ToArray()));
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T299RunHiddenDelete()
        {
            string fixture = T299CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T299LayerSnap sa = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a"));
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                Check("T299 hidden-delete selects A bar", T299SelectBar(c, "t299-bar-a"), "");
                Check("T299 hidden-delete baseline selected", c.Prod.SelectedBarId == "t299-bar-a", c.Prod.SelectedBarId);
                Check("T299 hidden-delete hide A", T299ClickHeader(c, "t299-layer-a"), "");
                T299Refresh(c);
                Check("CR-108 layer eye retains the selected bar before Delete",
                    c.Prod.SelectedBarId == "t299-bar-a" && !T299DraftActive(c),
                    "selected=" + c.Prod.SelectedBarId + " hover=" + c.Prod.HoverBarId + " draft=" + T299DraftActive(c));
                int undoBeforeDelete = c.Undo.Count(c.Project, c.Doc.Id);
                int barsBeforeDelete = T299FindLayer(c, "t299-layer-a").Bars.Count;
                bool handled = T299PressDelete(c);
                T299Refresh(c);
                SvLayerData a = T299FindLayer(c, "t299-layer-a");
                Check("CR-108 Delete of a selected muted bar commits once and preserves the layer eye",
                    handled && a != null && !a.Visible && a.Bars.Count == barsBeforeDelete - 1
                    && c.Undo.Count(c.Project, c.Doc.Id) == undoBeforeDelete + 1 && c.Project.Dirty
                    && c.Prod.SelectedBarId == "" && c.Prod.HoverBarId == "" && !T299DraftActive(c),
                    "handled=" + handled + " bars=" + (a == null ? "layer null" : a.Bars.Count.ToString())
                    + "/" + barsBeforeDelete + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undoBeforeDelete);
                Check("CR-108 Delete removes the selected stable ID", T298BarInDoc(c.Doc, "t299-bar-a") == null, "");
                Check("CR-108 Undo restores the muted bar", c.Mf.TryUndoBeatmapEdit()
                    && sa.Diff(T299FindLayer(c, "t299-layer-a"), 0, false) == ""
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1, "");
                Check("T299 hidden-delete show A", T299ClickHeader(c, "t299-layer-a"), "");
                T299Refresh(c);
                Check("T299 hidden-delete original bar visible again",
                    T299FindLayer(c, "t299-layer-a").Visible && FindBar(c.Prod.LastGeometry, "t299-bar-a") != null
                    && T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a")).Diff(T299FindLayer(c, "t299-layer-a"), 0, true) == "",
                    "visible=" + T299FindLayer(c, "t299-layer-a").Visible);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T299RunHiddenCreateAndVisible()
        {
            string fixture = T299CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                string beforeSource, afterSource;
                bool sourceSelected = T299SelectValidSource(c, "t299-layer-a", out beforeSource, out afterSource);
                Check("T299 hidden-create preselect actual valid source", sourceSelected
                    && !string.IsNullOrEmpty(afterSource)
                    && SourcePatternCatalog.Find(c.Project, c.Doc, afterSource) != null
                    && SourcePatternCatalog.Find(c.Project, c.Doc, afterSource).State == SourcePatternState.Ok,
                    "before=" + beforeSource + " after=" + afterSource);
                Paint(c.Pv);
                PatternTrack aTrack = T299FindTrack(c, "t299-layer-a");
                Check("T299 hidden-create A track exists", aTrack != null, "");
                Check("T299 hidden-create hide A", T299ClickHeader(c, "t299-layer-a"), "");
                T299Refresh(c);
                Check("T299 hidden-create selection cleared", c.Prod.SelectedBarId == "" && !T299DraftActive(c),
                    "selected=" + c.Prod.SelectedBarId + " draft=" + T299DraftActive(c));
                int barsBefore = T299FindLayer(c, "t299-layer-a").Bars.Count;
                int undoBefore = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirtyBefore = c.Project.Dirty;
                if (aTrack != null)
                {
                    int x = aTrack.Rect.Left + Math.Max(2, aTrack.Rect.Width / 2);
                    int y1 = (int)Math.Round(c.Pv.YOf(500));
                    int y2 = (int)Math.Round(c.Pv.YOf(600));
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y1, 0));
                    RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                    Application.DoEvents();
                }
                T299Refresh(c);
                Check("T299 hidden-create no new bar/no draft/no commit",
                    T299FindLayer(c, "t299-layer-a").Bars.Count == barsBefore
                    && c.Undo.Count(c.Project, c.Doc.Id) == undoBefore
                    && c.Project.Dirty == dirtyBefore
                    && !T299DraftActive(c) && c.Prod.SelectedBarId == "",
                    "bars=" + T299FindLayer(c, "t299-layer-a").Bars.Count + "/" + barsBefore
                    + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undoBefore
                    + " draft=" + T299DraftActive(c));
                Check("T299 hidden-create show A", T299ClickHeader(c, "t299-layer-a"), "");
                T299Refresh(c);
                Check("T299 hidden-create header reopens/original bar visible",
                    T299FindLayer(c, "t299-layer-a").Visible
                    && FindBar(c.Prod.LastGeometry, "t299-bar-a") != null
                    && T299FindLayer(c, "t299-layer-a").Bars.Count == barsBefore, "");

                // Other visible layer still builds/selects/Delete normally.
                PatternTrack bTrack = T299FindTrack(c, "t299-layer-b");
                Check("T299 visible B track exists", bTrack != null, "");
                int bBefore = T299FindLayer(c, "t299-layer-b").Bars.Count;
                List<string> bIdsBefore = new List<string>();
                foreach (SvBarData bb in T299FindLayer(c, "t299-layer-b").Bars)
                    if (bb != null) bIdsBefore.Add(bb.Id);
                int undoCreate = c.Undo.Count(c.Project, c.Doc.Id);
                if (bTrack != null)
                {
                    int x = bTrack.Rect.Left + Math.Max(2, bTrack.Rect.Width / 2);
                    int y1 = (int)Math.Round(c.Pv.YOf(500));
                    int y2 = (int)Math.Round(c.Pv.YOf(600));
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y1, 0));
                    RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                    Application.DoEvents();
                }
                T299Refresh(c);
                Check("T299 visible B create normal",
                    T299FindLayer(c, "t299-layer-b").Bars.Count == bBefore + 1
                    && c.Undo.Count(c.Project, c.Doc.Id) == undoCreate + 1,
                    "bars=" + T299FindLayer(c, "t299-layer-b").Bars.Count + "/" + bBefore);
                SvBarData created = null;
                foreach (SvBarData bb in T299FindLayer(c, "t299-layer-b").Bars)
                    if (bb != null && !bIdsBefore.Contains(bb.Id)) { created = bb; break; }
                Check("T299 visible B created bar", created != null, "");
                if (created != null)
                {
                    Check("T299 visible B select created", T299SelectBar(c, created.Id), "");
                    int undoDelete = c.Undo.Count(c.Project, c.Doc.Id);
                    T299PressDelete(c);
                    T299Refresh(c);
                    Check("T299 visible B Delete normal",
                        T299FindLayer(c, "t299-layer-b").Bars.Count == bBefore
                        && c.Undo.Count(c.Project, c.Doc.Id) == undoDelete + 1,
                        "bars=" + T299FindLayer(c, "t299-layer-b").Bars.Count + "/" + bBefore);
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T299RunMove()
        {
            string fixture = T299CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T299LayerSnap sa = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a"));
                T299LayerSnap sb = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-b"));
                T299LayerSnap se = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-empty"));
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool selected;
                ContextMenuStrip menu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                Check("T299 layer A targeted by real right-click without selecting it", selected, "");
                ToolStripMenuItem left = T299FindMenu(menu, "图层左移一位");
                ToolStripMenuItem right = T299FindMenu(menu, "图层右移一位");
                ToolStripMenuItem del = T299FindMenu(menu, "删除空图层");
                Check("T299 layer menu entries", left != null && right != null && del != null, "");
                Check("T299 left boundary disabled", left != null && !left.Enabled, left == null ? "missing" : "enabled");
                Check("T299 right enabled on A", right != null && right.Enabled, right == null ? "missing" : "disabled");
                Check("T299 non-empty delete disabled", del != null && !del.Enabled, del == null ? "missing" : "enabled");
                Check("T299 cancel menu zero write", T299ClickMenu(menu, null) == false
                    && T299LayerIds(c).Count == 3 && c.Undo.Count(c.Project, c.Doc.Id) == undo0,
                    "ids=" + T299LayerIds(c).Count);

                menu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                right = T299FindMenu(menu, "图层右移一位");
                Check("T299 A right move clicked", T299ClickMenu(menu, right), "");
                T299Refresh(c);
                Check("T299 A right list/order", string.Join(",", T299LayerIds(c).ToArray()) == "t299-layer-b,t299-layer-a,t299-layer-empty"
                    && T299OrdersSynced(c) && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    string.Join(",", T299LayerIds(c).ToArray()) + " synced=" + T299OrdersSynced(c));
                T299CheckLayer(c, sa, "t299-layer-a", 1, true, "A fields preserved after right move");
                T299CheckLayer(c, sb, "t299-layer-b", 0, true, "B fields preserved after right move");
                T299CheckLayer(c, se, "t299-layer-empty", 2, true, "Empty fields preserved after move");

                menu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                left = T299FindMenu(menu, "图层左移一位");
                Check("T299 A left move clicked", T299ClickMenu(menu, left), "");
                T299Refresh(c);
                Check("T299 A left list/order restored", string.Join(",", T299LayerIds(c).ToArray()) == "t299-layer-a,t299-layer-b,t299-layer-empty"
                    && T299OrdersSynced(c), string.Join(",", T299LayerIds(c).ToArray()));
                bool undoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T299Refresh(c);
                Check("T299 move Undo restores previous order", undoHandled
                    && string.Join(",", T299LayerIds(c).ToArray()) == "t299-layer-b,t299-layer-a,t299-layer-empty",
                    string.Join(",", T299LayerIds(c).ToArray()));

                // Left boundary zero write, then base no layer group.
                undoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T299Refresh(c);
                int beforeBoundary = c.Undo.Count(c.Project, c.Doc.Id);
                menu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                left = T299FindMenu(menu, "图层左移一位");
                Check("T299 left boundary disabled", left != null && !left.Enabled, "");
                T299ClickMenu(menu, left);
                T299Refresh(c);
                Check("T299 left boundary zero write", string.Join(",", T299LayerIds(c).ToArray()) == "t299-layer-a,t299-layer-b,t299-layer-empty"
                    && c.Undo.Count(c.Project, c.Doc.Id) == beforeBoundary, string.Join(",", T299LayerIds(c).ToArray()));

                // Empty layer right boundary also disabled.
                menu = T299OpenLayerMenu(c, "t299-layer-empty", out selected);
                right = T299FindMenu(menu, "图层右移一位");
                Check("T299 right boundary disabled", right != null && !right.Enabled, "");
                T299ClickMenu(menu, right);

                // base track: no layer management entry.
                Paint(c.Pv);
                PatternTrack baseTrack = null;
                for (int i = 0; i < c.Prod.LastGeometry.Tracks.Length; i++)
                    if (c.Prod.LastGeometry.Tracks[i].Kind == PatternTrackKind.OsuBase) { baseTrack = c.Prod.LastGeometry.Tracks[i]; break; }
                Check("T299 base track exists", baseTrack != null, "");
                if (baseTrack != null)
                {
                    // Select the fixed base track explicitly via its header, then
                    // right-click its body: no layer-management entry may bind.
                    int hx = baseTrack.HeaderTitleRect.IsEmpty
                        ? baseTrack.Rect.Left + Math.Max(2, baseTrack.Rect.Width / 2)
                        : baseTrack.HeaderTitleRect.Left + Math.Max(2, baseTrack.HeaderTitleRect.Width / 2);
                    int hy = baseTrack.Rect.Top + Math.Max(2, baseTrack.HeaderHeight / 2);
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx, hy, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx, hy, 0));
                    Application.DoEvents();
                    Paint(c.Pv);
                    int bx = baseTrack.Rect.Left + baseTrack.Rect.Width / 2;
                    int by = (int)Math.Round(c.Pv.YOf(1000));
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, bx, by, 0));
                    Application.DoEvents();
                    ContextMenuStrip bm = c.Host.SourceMenuForHost;
                    Check("T299 base no layer management",
                        T299FindMenu(bm, "图层左移一位") == null
                        && T299FindMenu(bm, "图层右移一位") == null
                        && T299FindMenu(bm, "删除空图层") == null, "");
                    try { bm.Close(); } catch { }
                }

                // Save/reopen order and all layer/bar fields.
                string savePath = Path.Combine(T299FixtureDir(), "layers_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                Doc reopened = ProjectFile.Load(savePath);
                Check("T299 save/reopen layer order",
                    reopened != null && reopened.Beatmaps.Count > 0 && reopened.Beatmaps[0].SvLayers.Count == 3
                    && reopened.Beatmaps[0].SvLayers[0].Id == "t299-layer-a"
                    && reopened.Beatmaps[0].SvLayers[1].Id == "t299-layer-b"
                    && reopened.Beatmaps[0].SvLayers[2].Id == "t299-layer-empty"
                    && reopened.Beatmaps[0].SvLayers[0].Order == 0
                    && reopened.Beatmaps[0].SvLayers[1].Order == 1
                    && reopened.Beatmaps[0].SvLayers[2].Order == 2,
                    reopened == null ? "null" : string.Join(",", T299LayerIdsForDoc(reopened.Beatmaps[0]).ToArray()));
                File.Delete(savePath);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static List<string> T299LayerIdsForDoc(BeatmapDoc doc)
        {
            List<string> ids = new List<string>();
            if (doc != null && doc.SvLayers != null) foreach (SvLayerData l in doc.SvLayers) ids.Add(l == null ? "" : l.Id);
            return ids;
        }

        static void T299RunVisible()
        {
            string fixture = T299CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T299LayerSnap sa = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a"));
                T299LayerSnap sb = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-b"));
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                Check("T299 select bar A", T299SelectBar(c, "t299-bar-a"), "");
                PatternTrack titleTrack = T299FindTrack(c, "t299-layer-a");
                Rectangle title = titleTrack.HeaderTitleRect;
                int titleX = title.Left + title.Width / 2;
                int titleY = title.Top + title.Height / 2;
                RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, titleX, titleY, 0));
                RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, titleX, titleY, 0));
                Check("Layer title replaces the bar selection", c.Prod.SelectedTrackId == "t299-layer-a"
                    && c.Prod.SelectedBarId == "", "");
                Check("Bar selection replaces the layer selection", T299SelectBar(c, "t299-bar-a")
                    && c.Prod.SelectedTrackId == "", "");
                string baselineSelected = c.Prod.SelectedBarId; // pre-hide baseline only
                PreviewBarSnapshot barAPos = FindBar(c.Prod.LastGeometry, "t299-bar-a");
                Check("T299 hide A via real header click", T299ClickHeader(c, "t299-layer-a"), "");
                T299Refresh(c);
                Check("T299 A hidden one Undo", !T299FindLayer(c, "t299-layer-a").Visible
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    "visible=" + T299FindLayer(c, "t299-layer-a").Visible + " undo=" + c.Undo.Count(c.Project, c.Doc.Id));
                Check("CR-108 layer eye keeps the selected bar and clears its hover and draft",
                    c.Prod.SelectedBarId == baselineSelected && baselineSelected == "t299-bar-a"
                    && c.Prod.HoverBarId == "" && !T299DraftActive(c),
                    "selected=" + c.Prod.SelectedBarId + " hover=" + c.Prod.HoverBarId
                    + " draft=" + T299DraftActive(c) + " baseline=" + baselineSelected);
                Check("Layer eye keeps the bar selected and does not select its track", c.Prod.SelectedTrackId == "",
                    "track=" + c.Prod.SelectedTrackId);
                T299CheckLayer(c, sa, "t299-layer-a", 0, false, "A bars/rule/source/times preserved when hidden");
                T299CheckLayer(c, sb, "t299-layer-b", 1, true, "B unaffected by A hide");
                int hiddenUndo = c.Undo.Count(c.Project, c.Doc.Id);
                int hiddenBars = T299FindLayer(c, "t299-layer-a").Bars.Count;
                // Layer with closed eye remains selectable. Its drag-write guard stays active.
                if (barAPos != null)
                {
                    int x = barAPos.Rect.Left + barAPos.Rect.Width / 2;
                    int y = barAPos.Rect.Top + 2;
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                    RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y - Ui.S(20), 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y - Ui.S(20), 0));
                    Application.DoEvents();
                }
                T299Refresh(c);
                Check("T299 hidden drag safe", T299FindLayer(c, "t299-layer-a").Bars.Count == hiddenBars
                    && c.Undo.Count(c.Project, c.Doc.Id) == hiddenUndo
                    && T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a")).Diff(T299FindLayer(c, "t299-layer-a"), 0, false) == "",
                    "undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + hiddenUndo);

                Check("T299 show A via header click", T299ClickHeader(c, "t299-layer-a"), "");
                T299Refresh(c);
                Check("T299 A shown one Undo", T299FindLayer(c, "t299-layer-a").Visible
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 2,
                    "visible=" + T299FindLayer(c, "t299-layer-a").Visible + " undo=" + c.Undo.Count(c.Project, c.Doc.Id));
                T299CheckLayer(c, sa, "t299-layer-a", 0, true, "A fields preserved after show");

                // Same-state visible API is a no-op; no extra Undo.
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                Check("T299 provider for same-state visible", provider != null, "");
                if (provider != null)
                {
                    SvBarEditSession session = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    string err;
                    bool changed = session.SetLayerVisible("t299-layer-a", true, out err);
                    Check("T299 same-state visible rejected/zero Undo", !changed
                        && err.IndexOf("未变化", StringComparison.Ordinal) >= 0
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 2,
                        "changed=" + changed + " err=" + err + " undo=" + c.Undo.Count(c.Project, c.Doc.Id));
                }

                // Save/reopen keeps Visible.
                string savePath = Path.Combine(T299FixtureDir(), "visible_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                Doc reopened = ProjectFile.Load(savePath);
                SvLayerData ra = reopened == null || reopened.Beatmaps.Count == 0 ? null : T299LayerById(reopened.Beatmaps[0], "t299-layer-a");
                Check("T299 save/reopen Visible", ra != null && ra.Visible, ra == null ? "null" : "visible=" + ra.Visible);
                File.Delete(savePath);

                // Undo restores hidden state then visible state.
                T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T299Refresh(c);
                Check("T299 Undo restores hidden visible flag", !T299FindLayer(c, "t299-layer-a").Visible,
                    "visible=" + T299FindLayer(c, "t299-layer-a").Visible);
                T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T299Refresh(c);
                Check("T299 Undo restores visible flag", T299FindLayer(c, "t299-layer-a").Visible,
                    "visible=" + T299FindLayer(c, "t299-layer-a").Visible);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static SvLayerData T299LayerById(BeatmapDoc doc, string id)
        {
            if (doc == null || doc.SvLayers == null) return null;
            foreach (SvLayerData l in doc.SvLayers) if (l != null && l.Id == id) return l;
            return null;
        }

        static void T299RunDeleteAndIsolation()
        {
            string fixture = T299CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                T299LayerSnap se = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-empty"));
                bool selected;
                ContextMenuStrip menu = T299OpenLayerMenu(c, "t299-layer-empty", out selected);
                Check("T299 empty layer selected", selected, "");
                ToolStripMenuItem del = T299FindMenu(menu, "删除空图层");
                Check("T299 empty delete enabled", del != null && del.Enabled, "");
                Check("T299 empty delete clicked", T299ClickMenu(menu, del), "");
                T299Refresh(c);
                Check("T299 empty layer deleted one Undo",
                    T299FindLayer(c, "t299-layer-empty") == null && T299LayerIds(c).Count == 2
                    && T299OrdersSynced(c) && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1,
                    string.Join(",", T299LayerIds(c).ToArray()));
                bool undoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T299Refresh(c);
                Check("T299 empty delete Undo restores",
                    undoHandled && T299FindLayer(c, "t299-layer-empty") != null && T299LayerIds(c).Count == 3
                    && T299OrdersSynced(c),
                    string.Join(",", T299LayerIds(c).ToArray()));

                // Non-empty delete disabled.
                menu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                del = T299FindMenu(menu, "删除空图层");
                Check("T299 non-empty delete disabled", del != null && !del.Enabled, "");
                T299ClickMenu(menu, del);
                T299Refresh(c);
                Check("T299 non-empty delete zero write", T299FindLayer(c, "t299-layer-a") != null
                    && T299FindLayer(c, "t299-layer-a").Bars.Count == 1, "");

                // Unsupported: no layer management.
                c.Doc.SvUnsupported = true;
                Paint(c.Pv);
                selected = false;
                ContextMenuStrip um = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                Check("T299 unsupported no layer management", T299FindMenu(um, "图层左移一位") == null, "");
                try { um.Close(); } catch { }
                c.Doc.SvUnsupported = false;

                // Target/tab stale: open menu, switch tab, stale click zero write.
                T299LayerSnap sa = T299LayerSnap.Capture(T299FindLayer(c, "t299-layer-a"));
                int before = c.Undo.Count(c.Project, c.Doc.Id);
                menu = T299OpenLayerMenu(c, "t299-layer-a", out selected);
                ToolStripMenuItem right = T299FindMenu(menu, "图层右移一位");
                MethodInfo newTab = typeof(MainForm).GetMethod("NewBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (newTab != null) newTab.Invoke(c.Mf, null);
                Application.DoEvents();
                try { if (right != null) right.PerformClick(); } catch { }
                T299Refresh(c);
                SvLayerData afterTabA = T299FindLayer(c, "t299-layer-a");
                Check("T299 tab switch stale zero write", afterTabA != null
                    && sa.Diff(afterTabA, 0, true) == "" && c.Undo.Count(c.Project, c.Doc.Id) == before,
                    sa.Diff(afterTabA, 0, true) + " undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + before);

                // Project stale.
                T297Ctx c2 = T298CreateContext(fixture);
                if (c2 != null)
                {
                    try
                    {
                        T299LayerSnap a2 = T299LayerSnap.Capture(T299FindLayer(c2, "t299-layer-a"));
                        int u2 = c2.Undo.Count(c2.Project, c2.Doc.Id);
                        menu = T299OpenLayerMenu(c2, "t299-layer-a", out selected);
                        right = T299FindMenu(menu, "图层右移一位");
                        MethodInfo newDoc = typeof(MainForm).GetMethod("NewDoc", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (newDoc != null) newDoc.Invoke(c2.Mf, null);
                        Application.DoEvents();
                        try { if (right != null) right.PerformClick(); } catch { }
                        SvLayerData afterProjA = T299FindLayer(c2, "t299-layer-a");
                        Check("T299 project switch stale zero write", afterProjA != null
                            && a2.Diff(afterProjA, 0, true) == "" && c2.Undo.Count(c2.Project, c2.Doc.Id) == u2,
                            a2.Diff(afterProjA, 0, true));
                    }
                    finally { T298Cleanup(c2, null); }
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void RunSection_76()
        {
            Console.WriteLine("---- 76. T299 layer management ----");
            T299RunMove();
            T299RunStaleSelection();
            T299RunVisible();
            T299RunHiddenDelete();
            T299RunHiddenCreateAndVisible();
            T299RunDeleteAndIsolation();
            CheckLayerGroups();
        }
    }
}
