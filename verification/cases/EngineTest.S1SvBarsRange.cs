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
        // T303/S1.1-06 剩余显示：均值线、每轨量程/对数/标签。只消费生产 A/B 数据。
        static string T303FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t303_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string T303CreateFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T303 base fixture", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;

            Sheet valid = SnapshotSheet("T303 Valid");
            PatternTable vt = NormalTable("数据表 1", "0.25", "2", "0.75", "1");
            vt.Base = 1.75; vt.KeepAvg = false; valid.Tables.Add(vt); valid.Notes = "";
            Sheet max4 = SnapshotSheet("T303 Max4");
            PatternTable m4 = NormalTable("数据表 1", "0.5", "4", "0.5", "1");
            m4.Base = 1.0; m4.KeepAvg = false; max4.Tables.Add(m4);
            Sheet logSrc = SnapshotSheet("T303 Log");
            PatternTable lg = NormalTable("数据表 1", "0.25", "0.01", "0.25", "0.1", "0.25", "1", "0.25", "10");
            lg.Base = 1.0; lg.KeepAvg = false; logSrc.Tables.Add(lg);
            Sheet empty = SnapshotSheet("T303 Empty"); empty.Tables.Add(new PatternTable("数据表 1"));
            Sheet invalid = SnapshotSheet("T303 Invalid"); invalid.Tables.Add(NormalTable("数据表 1", "abc", "2"));
            Sheet cycle = SnapshotSheet("T303 Cycle");
            cycle.Tables.Add(MappingTable("主", "循环", "1", "keep"));
            cycle.Tables.Add(MappingTable("循环", "主", "1", "keep"));
            p.Sheets.Clear();
            foreach (Sheet s in new Sheet[] { valid, max4, logSrc, empty, invalid, cycle }) p.Sheets.Add(s);

            SvLayerData a = new SvLayerData("t303-layer-a", "T303 A", 0, true, SvRuleKind.Restore);
            a.Bars.Add(new SvBarData("t303-target", a.Id, valid.Id, 1000, 5000) { RuleOverride = SvRuleKind.KeepBase });
            a.Bars.Add(new SvBarData("t303-off", a.Id, max4.Id, 8000, 9000) { RuleOverride = SvRuleKind.Restore });
            a.Bars.Add(new SvBarData("t303-invalid", a.Id, invalid.Id, 10000, 10100) { RuleOverride = SvRuleKind.Restore });

            SvLayerData b = new SvLayerData("t303-layer-b", "T303 B", 1, true, SvRuleKind.Restore);
            b.Bars.Add(new SvBarData("t303-log", b.Id, logSrc.Id, 1000, 5000) { RuleOverride = SvRuleKind.Restore });

            SvLayerData bad = new SvLayerData("t303-layer-bad", "T303 Bad", 2, true, SvRuleKind.Restore);
            bad.Bars.Add(new SvBarData("t303-empty", bad.Id, empty.Id, 1000, 2000) { RuleOverride = SvRuleKind.Restore });

            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(a); p.Beatmaps[0].SvLayers.Add(b); p.Beatmaps[0].SvLayers.Add(bad);
            p.Dirty = false;
            string path = Path.Combine(T303FixtureDir(), "range_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static SvBarData T303RawBar(T297Ctx c, string id) { return T298BarInDoc(c.Doc, id); }
        static PreviewBarSnapshot T303Bar(T297Ctx c, string id) { return FindBar(c.Prod.LastGeometry, id); }
        static PatternTrack T303Track(T297Ctx c, string id)
        {
            PreviewGeometrySnapshot g = c.Prod.LastGeometry;
            if (g == null || g.Tracks == null) return null;
            foreach (PatternTrack t in g.Tracks) if (t != null && t.TrackId == id) return t;
            return null;
        }

        static void T303Refresh(T297Ctx c, int scrollMs)
        {
            c.Pv.PreviewSpanMs = 6000;
            c.Pv.ScrollToTime(scrollMs);
            c.Mf.RefreshSvTrackHost();
            Application.DoEvents();
            Paint(c.Pv);
        }

        static string T303MenuError = "";

        static ContextMenuStrip T303OpenScaleMenu(T297Ctx c, string layerId)
        {
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            T303Refresh(c, 3000);
            PatternTrack tr = T303Track(c, layerId);
            if (tr == null) return null;
            Rectangle hr = tr.HeaderTitleRect;
            if (hr.IsEmpty) hr = tr.HeaderButtonRect;
            if (hr.IsEmpty) return null;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, hr.Left + hr.Width / 2, hr.Top + hr.Height / 2, 0));
            // Header right-click keeps the single legacy source menu; B appends the
            // four range items to host.SourceMenuForHost for the requested track.
            Application.DoEvents();
            return c.Host.SourceMenuForHost;
        }

        static ToolStripMenuItem T303FindMenu(ContextMenuStrip m, string text)
        {
            if (m == null) return null;
            foreach (ToolStripItem it in m.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.Text == text) return mi;
            }
            return null;
        }

        static bool T303ClickMenu(ContextMenuStrip m, ToolStripMenuItem it)
        {
            if (m == null || it == null) return false;
            try
            {
                // Real menu-item click (ToolStrip closes the owner menu internally);
                // B must not Dispose synchronously inside Closed.
                it.PerformClick();
                Application.DoEvents();
            }
            catch (Exception ex)
            {
                T303MenuError = ex.ToString();
                return false;
            }
            try { m.Close(); } catch (ObjectDisposedException) { }
            Application.DoEvents();
            return true;
        }

        static Bitmap T303Bitmap(T297Ctx c)
        {
            Bitmap bmp = new Bitmap(Math.Max(1, c.Pv.Width), Math.Max(1, c.Pv.Height));
            c.Pv.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            return bmp;
        }

        static bool T303HasColorNear(Bitmap bmp, int x, int y, int radius, Color color, int tol)
        {
            for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int px = x + dx, py = y + dy;
                    if (px < 0 || py < 0 || px >= bmp.Width || py >= bmp.Height) continue;
                    Color p = bmp.GetPixel(px, py);
                    if (Math.Abs(p.R - color.R) <= tol && Math.Abs(p.G - color.G) <= tol && Math.Abs(p.B - color.B) <= tol)
                        return true;
                }
            return false;
        }

        static int T303CountColor(Bitmap bmp, Rectangle r, Color color, int tol)
        {
            int n = 0;
            int left = Math.Max(0, r.Left), top = Math.Max(0, r.Top);
            int right = Math.Min(bmp.Width, r.Right), bottom = Math.Min(bmp.Height, r.Bottom);
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    Color p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.R - color.R) <= tol && Math.Abs(p.G - color.G) <= tol && Math.Abs(p.B - color.B) <= tol) n++;
                }
            return n;
        }

        static void T303CheckCurveAvg(T297Ctx c, string barId, double avg, string label)
        {
            PreviewBarSnapshot b = T303Bar(c, barId);
            bool ok = b != null && b.Curve != null && Math.Abs(b.Curve.AverageSv - avg) < 1e-9;
            Check("T303 average " + label, ok, b == null || b.Curve == null ? "curve null" : b.Curve.AverageSv.ToString("R"));
        }

        static void T303CheckTrackScale(T297Ctx c, string trackId, double min, double max, bool log, string label)
        {
            PreviewBarSnapshot b = null;
            PreviewGeometrySnapshot g = c.Prod.LastGeometry;
            if (g != null && g.Bars != null)
                foreach (PreviewBarSnapshot x in g.Bars)
                    if (x != null && x.TrackId == trackId) { b = x; break; }
            SvTrackScale s = b == null ? null : b.TrackScale;
            bool ok = s != null && Math.Abs(s.MinSv - min) < 1e-9 && Math.Abs(s.MaxSv - max) < 1e-9 && s.LogScale == log;
            Check("T303 track scale " + label, ok,
                s == null ? "scale null" : "min=" + s.MinSv.ToString("R") + " max=" + s.MaxSv.ToString("R") + " log=" + s.LogScale);
        }

        static void T303CheckLabels(T297Ctx c, string trackId, double min, double max, string label)
        {
            PatternTrack tr = T303Track(c, trackId);
            PreviewBarSnapshot b = null;
            PreviewGeometrySnapshot g = c.Prod.LastGeometry;
            if (g != null && g.Bars != null)
                foreach (PreviewBarSnapshot x in g.Bars)
                    if (x != null && x.TrackId == trackId && x.TrackScale != null) { b = x; break; }
            bool values = b != null && Math.Abs(b.TrackMinSv - min) < 1e-9 && Math.Abs(b.TrackMaxSv - max) < 1e-9;
            Check("T303 label actual scale values " + label, values,
                b == null ? "bar null" : "min=" + b.TrackMinSv.ToString("R") + " max=" + b.TrackMaxSv.ToString("R"));
            if (tr == null || tr.RangeAnchorRect.IsEmpty)
            {
                Check("T303 label anchor/pixel " + label, false, tr == null ? "track null" : "anchor empty");
                return;
            }
            using (Bitmap bmp = T303Bitmap(c))
            {
                int ink = T303CountColor(bmp, tr.RangeAnchorRect, BeatmapPreview.PatternMutedTextColor, 40);
                Check("T303 label pixel " + label, ink > 0, "ink=" + ink + " rect=" + tr.RangeAnchorRect
                    + " expected=" + min.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    + "/" + max.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        static void T303RunAverage()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                T303CheckCurveAvg(c, "t303-target", 1.25, "linked 25/75");
                T303CheckCurveAvg(c, "t303-log", 2.7775, "log source weighted average");
                // Average line pixel: production TempoGreenColor at mapped average x.
                PreviewBarSnapshot b = T303Bar(c, "t303-target");
                Rectangle r = b.Rect;
                int right = Math.Max(r.Left, r.Right - 1);
                double avgRel = b.TrackScale == null ? b.Curve.AverageSv / b.CurveScaleMax : b.TrackScale.MapNormalized(b.Curve.AverageSv);
                int ax = r.Left + (int)Math.Round((right - r.Left) * avgRel);
                int ay0 = (int)Math.Round(c.Pv.YOf(b.Curve.StartMs));
                int ay1 = (int)Math.Round(c.Pv.YOf(b.Curve.EndMs));
                using (Bitmap bmp = T303Bitmap(c))
                    Check("T303 average green line pixel", T303HasColorNear(bmp, ax, (ay0 + ay1) / 2, 3, BeatmapPreview.TempoGreenColor, 18),
                        "x=" + ax + " y=" + ((ay0 + ay1) / 2));
                // Invalid curve has no average line.
                PreviewBarSnapshot invalid = T303Bar(c, "t303-invalid");
                Check("T303 invalid no curve/no average", invalid != null && invalid.Curve == null, "");
                if (invalid != null)
                {
                    int iy = (invalid.Rect.Top + invalid.Rect.Bottom) / 2;
                    using (Bitmap bmp = T303Bitmap(c))
                        Check("T303 invalid no green average pixel", !T303HasColorNear(bmp, invalid.Rect.Left + 3, iy, 2, BeatmapPreview.TempoGreenColor, 12), "");
                }

                // Move/resize linked: average unchanged (ratios remain .25/.75).
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                string err;
                SvBarEditSession s1 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T303 move linked", s1.ChangeBarTimes("t303-target", 1500, 5500, out err) && s1.TryCommit(out err), err);
                T303Refresh(c, 3000);
                T303CheckCurveAvg(c, "t303-target", 1.25, "moved linked");
                SvBarEditSession s2 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T303 resize linked", s2.ChangeBarTimes("t303-target", 2000, 4000, out err) && s2.TryCommit(out err), err);
                T303Refresh(c, 3000);
                T303CheckCurveAvg(c, "t303-target", 1.25, "resized linked");

                // Linked source update: average/curve follow the source; then restore
                // the 25/75 source for the detached regression below.
                Sheet valid = null;
                foreach (Sheet s in c.Project.Sheets) if (s != null && s.Name == "T303 Valid") { valid = s; break; }
                Check("T303 linked source found", valid != null, "");
                if (valid != null)
                {
                    valid.Current.Rows.Clear();
                    valid.Current.Base = 1.75; valid.Current.KeepAvg = false;
                    valid.Current.Rows.Add(new NormalRow("1", "3"));
                    T303Refresh(c, 3000);
                    T303CheckCurveAvg(c, "t303-target", 3.0, "linked after source change");
                    valid.Current.Rows.Clear();
                    valid.Current.Base = 1.75; valid.Current.KeepAvg = false;
                    valid.Current.Rows.Add(new NormalRow("0.25", "2"));
                    valid.Current.Rows.Add(new NormalRow("0.75", "1"));
                    T303Refresh(c, 3000);
                    T303CheckCurveAvg(c, "t303-target", 1.25, "linked source restored");
                }

                // Detach, then source change: average stays detached 1.25.
                T301DetachOk(c, "t303-target", 1, "t303 detach");
                T303Refresh(c, 3000);
                T303CheckCurveAvg(c, "t303-target", 1.25, "detached");
                if (valid != null)
                {
                    valid.Current.Rows.Clear();
                    valid.Current.Base = 1.75; valid.Current.KeepAvg = false;
                    valid.Current.Rows.Add(new NormalRow("1", "3"));
                    T303Refresh(c, 3000);
                    T303CheckCurveAvg(c, "t303-target", 1.25, "detached after source change");
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T303RunScaleLog()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "auto linear A");
                T303CheckTrackScale(c, "t303-layer-b", 0, 10, false, "other track B default");
                PreviewBarSnapshot target = T303Bar(c, "t303-target");
                Check("T303 same-track effective range min/max includes off-viewport",
                    target.TrackMinSv == 0 && target.TrackMaxSv == 4, "min=" + target.TrackMinSv + " max=" + target.TrackMaxSv);
                Check("T303 linear mapping", Math.Abs(target.TrackScale.MapNormalized(2) - 0.5) < 1e-9
                    && Math.Abs(target.TrackScale.MapNormalized(4) - 1.0) < 1e-9
                    && Math.Abs(target.TrackScale.MapNormalized(1) - 0.25) < 1e-9
                    && target.TrackScale.MapNormalized(6) > 1.0, "");
                Check("T303 auto scale does not change model", c.Undo.Count(c.Project, c.Doc.Id) == 0, "");

                // Log via header row2 (right-click range/log/new migrated to header).
                PreviewBarSnapshot log0 = T303Bar(c, "t303-log");
                Check("T303 log default linear/header target", log0 != null && log0.TrackScale != null
                    && !log0.TrackScale.LogScale
                    && T313Target(c, T313Track(c, "t303-layer-b"), PatternHeaderButtonKind.Log) != null, "");
                bool clicked = T313ClickHeader(c, "t303-layer-b", PatternHeaderButtonKind.Log);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-b", 0.01, 10, true, "log B");
                T303CheckLabels(c, "t303-layer-b", 0.01, 10.0, "log B");
                PreviewBarSnapshot logBar = T303Bar(c, "t303-log");
                SvTrackScale logScale = logBar == null ? null : logBar.TrackScale;
                Check("T303 log header clicked", clicked && logScale != null && logScale.LogScale, "");
                if (logScale != null)
                {
                    double m001 = logScale.MapNormalized(0.01);
                    double m01 = logScale.MapNormalized(0.1);
                    double m1 = logScale.MapNormalized(1.0);
                    double m10 = logScale.MapNormalized(10.0);
                    Check("T303 log spacing 0.01/0.1/1/10", Math.Abs(m001) < 1e-9 && Math.Abs(m01 - 1.0 / 3.0) < 1e-9
                        && Math.Abs(m1 - 2.0 / 3.0) < 1e-9 && Math.Abs(m10 - 1.0) < 1e-9
                        && Math.Abs((m01 - m001) - (m1 - m01)) < 1e-9, "m=" + m001 + "," + m01 + "," + m1 + "," + m10);
                    Check("T303 log nonpositive deterministic", Math.Abs(logScale.MapNormalized(0)) < 1e-12
                        && Math.Abs(logScale.MapNormalized(-1)) < 1e-12, "");
                }
                T303Refresh(c, 3000);
                Check("T303 log state header/track", logBar != null && logBar.TrackScale != null
                    && logBar.TrackScale.LogScale
                    && T313Target(c, T313Track(c, "t303-layer-b"), PatternHeaderButtonKind.Log) != null, "");

                // A scale pure: degenerate same value and invalid non-positive.
                SvTrackScale deg; string serr;
                Check("T303 linear degenerate", SvTrackScale.TryCreate(2, 2, false, out deg, out serr)
                    && deg.IsDegenerate && Math.Abs(deg.MapNormalized(2)) < 1e-12, serr);
                Check("T303 log degenerate", SvTrackScale.TryCreate(2, 2, true, out deg, out serr)
                    && deg.IsDegenerate && Math.Abs(deg.MapNormalized(2)) < 1e-12, serr);
                Check("T303 non-positive rejected", !SvTrackScale.TryCreate(0, 2, true, out deg, out serr)
                    && !SvTrackScale.TryCreate(-1, 2, false, out deg, out serr), serr);
                Check("T303 empty curve scale rejected", !SvTrackScale.TryBuild(new List<SvBarCurveProjection>(), false, out deg, out serr), serr);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T303RunMenuState()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                string savePath = Path.Combine(T303FixtureDir(), "menu_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                byte[] before = File.ReadAllBytes(savePath);
                bool dirty0 = c.Project.Dirty;

                PatternHeaderHitTargetForTest zoomInc = T313Target(c, T313Track(c, "t303-layer-a"), PatternHeaderButtonKind.Decrease);
                Check("T303 manual zoom header entry", zoomInc != null && zoomInc.Enabled, "");
                T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Decrease);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 5, false, "manual zoom in A");
                T303CheckLabels(c, "t303-layer-a", 0, 5, "manual zoom in A");
                T303CheckTrackScale(c, "t303-layer-b", 0, 10, false, "B unchanged by A zoom");

                T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Increase);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "manual zoom out A");
                T303CheckLabels(c, "t303-layer-a", 0, 4, "manual zoom out A");
                ContextMenuStrip m3 = T303OpenScaleMenu(c, "t303-layer-a");
                ToolStripMenuItem auto = T303FindMenu(m3, "恢复自动");
                Check("T303 restore auto enabled after manual", auto != null && auto.Enabled, "");
                T303ClickMenu(m3, auto);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "restore auto A");
                T303CheckLabels(c, "t303-layer-a", 0, 4, "restore auto A");
                T303CheckTrackPan(c);

                // Menu must not change model/Dirty/Undo/save.
                Check("T303 scale menu no model/Dirty/Undo",
                    c.Undo.Count(c.Project, c.Doc.Id) == undo0 && c.Project.Dirty == dirty0,
                    "undo=" + c.Undo.Count(c.Project, c.Doc.Id) + "/" + undo0 + " dirty=" + c.Project.Dirty + "/" + dirty0);
                ProjectFile.Save(c.Project, savePath);
                byte[] after = File.ReadAllBytes(savePath);
                bool same = before.Length == after.Length;
                if (same) for (int i = 0; i < before.Length; i++) if (before[i] != after[i]) { same = false; break; }
                Check("T303 scale menu no save bytes change", same, "before=" + before.Length + " after=" + after.Length);

                // Reorder layer A: track scale state keyed by track ID persists.
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                SvBarEditSession reorder = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                string err;
                Check("T303 reorder layer", reorder.MoveLayerOne("t303-layer-a", 1, out err) && reorder.TryCommit(out err), err);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "reordered track A scale persists");
                T303CheckTrackScale(c, "t303-layer-b", 0, 10, false, "reorder B unchanged");

                // Set A to manual + log before the real cross-tab round trip.
                T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Decrease);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 5, false, "A manual zoom before tab switch");
                T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Log);
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 1, 5, true, "A manual+log before tab switch");
                T303CheckLabels(c, "t303-layer-a", 1, 5, "A manual+log before tab switch");

                // Real A -> B(duplicate tab) -> A -> B round trip:
                // per-doc UI state must be preserved, not cleared on doc switch.
                MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (dup != null) dup.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "B new tab default auto/linear");
                T303CheckLabels(c, "t303-layer-a", 0, 4, "B new tab default labels");
                MethodInfo sw = typeof(MainForm).GetMethod("SwitchBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (sw != null) sw.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 1, 5, true, "A manual+log restored after B");
                T303CheckLabels(c, "t303-layer-a", 1, 5, "A labels restored after B");
                if (sw != null) sw.Invoke(c.Mf, new object[] { 1 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "B still default/not contaminated by A");
                T303CheckLabels(c, "t303-layer-a", 0, 4, "B labels not contaminated by A");
                if (sw != null) sw.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 1, 5, true, "A manual+log restored on second return");
                File.Delete(savePath);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T303CheckTrackPan(T297Ctx c)
        {
            const string id = "t303-layer-a";
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            T313ClickHeader(c, id, PatternHeaderButtonKind.Increase);
            Paint(c.Pv);
            PatternTrack track = T313Track(c, id);
            MethodInfo layout = typeof(MainFormPatternPainter).GetMethod("TryGetTrackRangeScrollbar", priv);
            object[] args = { track, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty };
            bool visible = (bool)layout.Invoke(c.Prod, args);
            Rectangle row = (Rectangle)args[1], rail = (Rectangle)args[2], thumb = (Rectangle)args[3];
            Check("plus narrows the visible scale and adds a proportional thumb under the title", visible
                && row.Top == track.HeaderTitleRect.Bottom && Math.Abs(thumb.Width - rail.Width * 0.8) <= 1, "");
            if (!visible) return;
            T303CheckTrackScale(c, id, 0, 3.2, false, "zoom in at left");
            Point point = new Point(thumb.Left + thumb.Width / 2 - c.Prod.ScrollOffset, thumb.Top + thumb.Height / 2);
            var wheel = new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Wheel, Location = point, WheelDelta = -120 };
            Check("plain wheel over the thumb pans only its track", c.Prod.TryHandlePointer(wheel), "");
            Paint(c.Pv);
            T303CheckTrackScale(c, id, 0.08, 3.28, false, "pan by wheel");
            T303CheckTrackScale(c, "t303-layer-b", 0, 10, false, "pan leaves sibling untouched");
            wheel.Location = new Point(point.X, row.Bottom + 2);
            Check("wheel beyond the scrollbar is forwarded to the timeline", !c.Prod.TryHandlePointer(wheel), "");
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0));
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 0, point.X + rail.Width, point.Y, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, point.X + rail.Width, point.Y, 0));
            Paint(c.Pv);
            T303CheckTrackScale(c, id, 0.8, 4, false, "drag pan reaches the right endpoint");
            T313ClickHeader(c, id, PatternHeaderButtonKind.Decrease);
            Paint(c.Pv);
            args[0] = T313Track(c, id);
            Check("minus restores full span and hides the thumb", !(bool)layout.Invoke(c.Prod, args), "");
            var menu = T303OpenScaleMenu(c, id);
            T303ClickMenu(menu, T303FindMenu(menu, "恢复自动"));
            Paint(c.Pv);
        }

        static void T303RunLabelsViewport()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                PatternTrack ta = T303Track(c, "t303-layer-a");
                Check("T303 label anchor geometry present", ta != null && !ta.RangeAnchorRect.IsEmpty,
                    ta == null ? "track null" : "empty");
                PreviewBarSnapshot target = T303Bar(c, "t303-target");
                Check("T303 label effective linear min=0.00 max=4.00", target != null
                    && target.TrackMinSv.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) == "0.00"
                    && target.TrackMaxSv.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) == "4.00", "");
                T303CheckLabels(c, "t303-layer-a", 0.0, 4.0, "default linear");
                MainFormPatternPainter.TrackRangeLabelLayout baseLabel = T304Label(c, "base");
                Check("T303 base has real range label after CR-083", baseLabel != null && baseLabel.Valid
                    && baseLabel.MinText == "0.00", baseLabel == null ? "missing" : baseLabel.MinText + "/" + baseLabel.MaxText);
                Check("T303 no labels on all-invalid user track", T304Label(c, "t303-layer-bad") == null
                    && T303Bar(c, "t303-empty") != null && T303Bar(c, "t303-empty").TrackScale == null, "");

                // Horizontal scroll/viewport change keeps curve/scale semantics.
                int scaleMaxBefore = target == null ? 0 : (int)Math.Round(target.TrackScale.MaxSv);
                PreviewGeometrySnapshot geo = c.Prod.LastGeometry;
                PreviewPatternKeyEvent right = new PreviewPatternKeyEvent();
                right.Key = Keys.Right; right.PatternFocused = true;
                c.Prod.TryHandleKey(right);
                T303Refresh(c, 3000);
                PreviewBarSnapshot scrolled = T303Bar(c, "t303-target");
                Check("T303 horizontal scroll keeps scale/curve",
                    scrolled != null && scrolled.TrackScale != null && (int)Math.Round(scrolled.TrackScale.MaxSv) == scaleMaxBefore
                    && scrolled.Curve != null && scrolled.Curve.Segments.Count == 2, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T303RunRealMenuMessageLoop()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                T303MenuError = "";
                bool ok = true;
                try
                {
                    // Open / close / re-open with a real message pump.
                    ContextMenuStrip m0 = T303OpenScaleMenu(c, "t303-layer-a");
                    if (m0 == null) ok = false;
                    else { m0.Close(); Application.DoEvents(); }

                    // Header log/increase + right-click restore auto (range/log/new migrated).
                    bool logClick = T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Log);
                    T303Refresh(c, 3000);
                    ok = ok && logClick && T303Bar(c, "t303-target").TrackScale.LogScale;

                    bool logClick2 = T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Log);
                    T303Refresh(c, 3000);
                    ok = ok && logClick2 && !T303Bar(c, "t303-target").TrackScale.LogScale;

                    bool zoomClick = T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Decrease);
                    T303Refresh(c, 3000);
                    ok = ok && zoomClick && Math.Abs(T303Bar(c, "t303-target").TrackScale.MaxSv - 5.0) < 1e-9;

                    ContextMenuStrip m4 = T303OpenScaleMenu(c, "t303-layer-a");
                    ToolStripMenuItem auto = T303FindMenu(m4, "恢复自动");
                    ok = ok && auto != null && auto.Enabled;
                    ok = ok && T303ClickMenu(m4, auto);
                    T303Refresh(c, 3000);
                    ok = ok && Math.Abs(T303Bar(c, "t303-target").TrackScale.MaxSv - 4.0) < 1e-9;
                }
                catch (Exception ex)
                {
                    T303MenuError = ex.ToString();
                    ok = false;
                }
                Check("T303 real Show/Click no ObjectDisposedException", ok && T303MenuError == "",
                    T303MenuError.Length > 0 ? T303MenuError : "state mismatch");
                Check("T303 real Show/Click consecutive open/close/reopen", T303MenuError.IndexOf("ObjectDisposedException", StringComparison.Ordinal) < 0, T303MenuError);
            }
            finally { T298Cleanup(c, fixture); }
        }

        // ---------------- T304 / S1.1-06 收口 ----------------
        static string T304FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t304_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static OsuTimingPoint T304Tp(bool red, double timeExact, double beatLength)
        {
            OsuTimingPoint tp = new OsuTimingPoint();
            tp.TimeExact = timeExact;
            tp.Time = (int)Math.Floor(timeExact);
            tp.BeatLength = beatLength;
            tp.Uninherited = red;
            return tp;
        }

        static OsuTimingPoint T304Green(double timeExact, double sv)
        {
            return T304Tp(false, timeExact, -100.0 / sv);
        }

        static OsuChart T304Chart(params OsuTimingPoint[] points)
        {
            OsuChart chart = new OsuChart();
            for (int i = 0; i < points.Length; i++)
            {
                if (points[i] == null) continue;
                points[i].FileOrder = i;
                chart.TimingPoints.Add(points[i]);
            }
            return chart;
        }

        static void T304ExpectRange(OsuChart chart, double min, double max, string label)
        {
            double rmin, rmax; string err;
            bool ok = OsuSvProjection.TryBuildRange(chart, out rmin, out rmax, out err)
                && Math.Abs(rmin - min) < 1e-9 && Math.Abs(rmax - max) < 1e-9;
            Check("T304 A range " + label, ok, "min=" + rmin.ToString("R") + " max=" + rmax.ToString("R") + " err=" + err);
        }

        static void T304ExpectSegments(OsuChart chart, double vs, double ve, string label, params double[] triples)
        {
            OsuSvProjection p; string err;
            bool built = OsuSvProjection.TryBuild(chart, vs, ve, out p, out err);
            bool ok = built && p.Segments != null && p.Segments.Count == triples.Length / 3;
            string detail = built ? (p.Segments == null ? "segments null" : p.Segments.Count.ToString()) : err;
            if (ok)
            {
                for (int i = 0; i < triples.Length / 3; i++)
                {
                    OsuSvCurveSegment s = p.Segments[i];
                    if (Math.Abs(s.StartMs - triples[i * 3]) > 1e-9
                        || Math.Abs(s.EndMs - triples[i * 3 + 1]) > 1e-9
                        || Math.Abs(s.Sv - triples[i * 3 + 2]) > 1e-9
                        || !(s.EndMs > s.StartMs))
                    { ok = false; break; }
                }
                if (ok && p.Segments.Count > 0
                    && (Math.Abs(p.Segments[0].StartMs - vs) > 1e-9
                    || Math.Abs(p.Segments[p.Segments.Count - 1].EndMs - ve) > 1e-9)) ok = false;
            }
            Check("T304 A visible segments " + label, ok, detail);
        }

        static void T304RunOsuSvProjection()
        {
            OsuSvProjection nullProj; string nullErr;
            double nullMin, nullMax;
            Check("T304 A null chart rejects", !OsuSvProjection.TryBuild(null, 0, 1000, out nullProj, out nullErr)
                && !OsuSvProjection.TryBuildRange(null, out nullMin, out nullMax, out nullErr), "");

            OsuChart empty = new OsuChart();
            T304ExpectRange(empty, 1, 1, "empty no timing");
            T304ExpectSegments(empty, 0, 1000, "empty no timing", 0, 1000, 1);

            OsuChart onlyRed = T304Chart(T304Tp(true, 1000, 500));
            T304ExpectRange(onlyRed, 1, 1, "only red");
            T304ExpectSegments(onlyRed, 0, 2000, "only red", 0, 1000, 1, 1000, 2000, 1);

            OsuChart init = T304Chart(T304Green(2000, 2));
            T304ExpectRange(init, 1, 2, "initial before first green");
            T304ExpectSegments(init, 0, 3000, "initial before first green", 0, 2000, 1, 2000, 3000, 2);
            T304ExpectSegments(init, 1000, 2000, "window starts before green", 1000, 2000, 1);

            OsuChart dec = T304Chart(T304Tp(true, 1000.25, 500), T304Green(2000.75, 2));
            T304ExpectRange(dec, 1, 2, "decimal time/range");
            T304ExpectSegments(dec, 1000.5, 3000.25, "decimal time",
                1000.5, 2000.75, 1,
                2000.75, 3000.25, 2);

            OsuTimingPoint hi = T304Green(500, 15);
            OsuTimingPoint lo = T304Green(1500, 0.001);
            double hiBeat = hi.BeatLength, hiTime = hi.TimeExact;
            double loBeat = lo.BeatLength, loTime = lo.TimeExact;
            OsuChart clamp = T304Chart(hi, lo);
            T304ExpectRange(clamp, 0.01, 10, "15x/0.001x clamp");
            T304ExpectSegments(clamp, 0, 2000, "15x/0.001x clamp",
                0, 500, 1, 500, 1500, 10, 1500, 2000, 0.01);
            Check("T304 A raw BeatLength/TimeExact unchanged", hi.BeatLength == hiBeat && hi.TimeExact == hiTime
                && lo.BeatLength == loBeat && lo.TimeExact == loTime, "");

            OsuTimingPoint same1 = T304Green(1000, 2);
            OsuTimingPoint same2 = T304Green(1000, 0.5);
            OsuChart same = T304Chart(same1, same2);
            T304ExpectRange(same, 0.5, 1, "same-time last wins range");
            T304ExpectSegments(same, 0, 2000, "same-time last wins/no zero", 0, 1000, 1, 1000, 2000, 0.5);

            // Same floored integer time but fractional TimeExact in reverse list order:
            // production projection must order by TimeExact (stable), not by Time/floor.
            OsuTimingPoint fracLate = T304Green(100.9, 2);
            OsuTimingPoint fracEarly = T304Green(100.1, 0.5);
            OsuChart fractional = T304Chart(fracLate, fracEarly, T304Green(200.0, 3));
            Check("T304 fractional fixture same floor Time", fracLate.Time == 100 && fracEarly.Time == 100,
                "times=" + fracLate.Time + "/" + fracEarly.Time);
            T304ExpectRange(fractional, 0.5, 3, "fractional inverse list range");
            T304ExpectSegments(fractional, 0, 300, "fractional inverse list TimeExact order",
                0, 100.1, 1,
                100.1, 100.9, 0.5,
                100.9, 200.0, 2,
                200.0, 300.0, 3);

            OsuChart carry = T304Chart(T304Green(500, 3), T304Tp(true, 1500, 500));
            T304ExpectSegments(carry, 1000, 2000, "carry state before window", 1000, 1500, 3, 1500, 2000, 1);
            OsuChart extendAfter = T304Chart(T304Green(3000, 2));
            T304ExpectSegments(extendAfter, 1000, 2000, "extend to visibleEnd", 1000, 2000, 1);

            // Event exactly at visibleEnd: no zero-length window segment.
            OsuChart atEnd = T304Chart(T304Green(2000, 2));
            T304ExpectSegments(atEnd, 1000, 2000, "event at visibleEnd", 1000, 2000, 1);

            // Invalid window.
            OsuSvProjection badProj; string badErr;
            Check("T304 A invalid window rejects", !OsuSvProjection.TryBuild(empty, 1000, 1000, out badProj, out badErr)
                && !string.IsNullOrEmpty(badErr), badErr);
        }

        static string T304CreateFixture()
        {
            string src = T303CreateFixture();
            if (src == null) return null;
            Doc p = ProjectFile.Load(src);
            if (p == null || p.Beatmaps.Count == 0) return null;
            Sheet same = SnapshotSheet("T304 Same");
            PatternTable st = NormalTable("数据表 1", "1", "2");
            st.Base = 1.0; st.KeepAvg = false; same.Tables.Add(st);
            p.Sheets.Add(same);
            SvLayerData layer = new SvLayerData("t304-layer-same", "T304 Same", 3, true, SvRuleKind.Restore);
            layer.Bars.Add(new SvBarData("t304-same-bar", layer.Id, same.Id, 1000, 3000) { RuleOverride = SvRuleKind.Restore });
            p.Beatmaps[0].SvLayers.Add(layer);
            p.Dirty = false;
            string path = Path.Combine(T304FixtureDir(), "close_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static MainFormPatternPainter.TrackRangeLabelLayout T304Label(T297Ctx c, string trackId)
        {
            IList<MainFormPatternPainter.TrackRangeLabelLayout> list = c.Prod.TrackRangeLabelsForTest;
            if (list == null) return null;
            foreach (MainFormPatternPainter.TrackRangeLabelLayout l in list)
                if (l != null && l.TrackId == trackId) return l;
            return null;
        }

        static bool T304RectOverlap(Rectangle a, Rectangle b)
        {
            Rectangle i = Rectangle.Intersect(a, b);
            return i.Width > 0 && i.Height > 0;
        }

        static void T304CheckLayout(T297Ctx c, string trackId, string label)
        {
            MainFormPatternPainter.TrackRangeLabelLayout l = T304Label(c, trackId);
            PatternTrack tr = T303Track(c, trackId);
            bool ok = l != null && l.Valid && tr != null
                && !string.IsNullOrEmpty(l.MinText) && !string.IsNullOrEmpty(l.MaxText)
                && !T304RectOverlap(l.MinRect, l.MaxRect)
                && l.MinRect.Left <= l.MaxRect.Left
                && l.MinRect.Left >= tr.Rect.Left
                && l.MaxRect.Right <= tr.Rect.Right + 1;
            Check("T304 label layout " + label, ok,
                l == null ? "layout null" : "rects " + l.MinRect + " / " + l.MaxRect + " tr=" + (tr == null ? "null" : tr.Rect.ToString()));
            if (l != null)
                Check("T304 label two decimals " + label,
                    l.MinText == string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.00}", double.Parse(l.MinText, System.Globalization.CultureInfo.InvariantCulture))
                    && l.MaxText == string.Format(System.Globalization.CultureInfo.InvariantCulture, "{0:0.00}", double.Parse(l.MaxText, System.Globalization.CultureInfo.InvariantCulture)), l.MinText + "/" + l.MaxText);
        }

        static SvTrackScale T304BaseScale(T297Ctx c)
        {
            return Field(c.Prod, "_lastBaseScale", BindingFlags.Instance | BindingFlags.NonPublic) as SvTrackScale;
        }

        static int T304CountBars(T297Ctx c)
        {
            int n = 0;
            if (c.Doc.SvLayers == null) return 0;
            foreach (SvLayerData l in c.Doc.SvLayers) if (l != null && l.Bars != null) n += l.Bars.Count;
            return n;
        }

        static void T304RunLabelsBase()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                double baseMin, baseMax; string berr;
                Check("T304 base A range built", OsuSvProjection.TryBuildRange(c.Pv.Chart, out baseMin, out baseMax, out berr), berr);
                MainFormPatternPainter.TrackRangeLabelLayout bl = T304Label(c, "base");
                Check("T304 base has real range label", bl != null && bl.Valid
                    && bl.MinText == "0.00" && bl.MaxText == baseMax.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
                    bl == null ? "null" : bl.MinText + "/" + bl.MaxText + " range=" + baseMin + "/" + baseMax);
                if (bl != null)
                {
                    Check("T304 base label rects no overlap/left-right",
                        !T304RectOverlap(bl.MinRect, bl.MaxRect) && bl.MinRect.Left <= bl.MaxRect.Left, "");
                }
                T304CheckLayout(c, "t303-layer-a", "user A");
                T304CheckLayout(c, "t303-layer-b", "user B");
                T304CheckLayout(c, "t304-layer-same", "user same");
                bool finalNoteLabel = false;
                foreach (MainFormPatternPainter.TrackRangeLabelLayout l in c.Prod.TrackRangeLabelsForTest)
                    if (l != null && (l.TrackId == "final" || l.TrackId == "note" || l.TrackId == "final/note"))
                        finalNoteLabel = true;
                Check("T304 final/note have no range labels", !finalNoteLabel, "");
                Check("T304 invalid user track has no range label", T304Label(c, "t303-layer-bad") == null, "");

                // base curve pixel at a segment boundary using production A projection + B scale.
                T303Refresh(c, 7000);
                PatternTrack baseTrack = T303Track(c, "base");
                OsuSvProjection bp; string perr = "";
                if (baseTrack != null && OsuSvProjection.TryBuild(c.Pv.Chart,
                    c.Pv.TimeAtY(baseTrack.Rect.Bottom), c.Pv.TimeAtY(baseTrack.Rect.Top), out bp, out perr))
                {
                    SvTrackScale bs = T304BaseScale(c);
                    OsuSvCurveSegment seg = null;
                    for (int i = 0; i < bp.Segments.Count; i++)
                        if (bp.Segments[i] != null && bp.Segments[i].Sv > 1.0) { seg = bp.Segments[i]; break; }
                    if (bs != null && seg != null)
                    {
                        int left = baseTrack.Rect.Left + 1;
                        int right = Math.Max(left, baseTrack.Rect.Right - 2);
                        double rel = bs.MapNormalized(seg.Sv);
                        if (rel < 0) rel = 0; if (rel > 1) rel = 1;
                        int x = left + (int)Math.Round((right - left) * rel);
                        int y = ((int)Math.Round(c.Pv.YOf(seg.StartMs)) + (int)Math.Round(c.Pv.YOf(seg.EndMs))) / 2;
                        using (Bitmap bmp = T303Bitmap(c))
                            Check("T304 base ladder green pixel",
                                T303HasColorNear(bmp, x, y, 3, BeatmapPreview.TempoGreenColor, 20), "x=" + x + " y=" + y);
                    }
                    else Check("T304 base projection/scale available", false, "scale=" + (bs != null) + " seg=" + (seg != null));
                }
                else Check("T304 base visible projection built", false, perr);

                // base read-only: base body drag/Delete must not create/move/delete user SV bars.
                int bars0 = T304CountBars(c);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirty0 = c.Project.Dirty;
                if (baseTrack != null)
                {
                    int x = baseTrack.Rect.Left + Math.Max(2, baseTrack.Rect.Width / 2);
                    int y1 = baseTrack.Rect.Top + baseTrack.Rect.Height / 3;
                    int y2 = baseTrack.Rect.Top + baseTrack.Rect.Height / 2;
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y1, 0));
                    RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
                    Application.DoEvents();
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y2, 0));
                    Application.DoEvents();
                    try { c.Host.SourceMenuForHost.Close(); } catch { }
                    T299PressDelete(c);
                    Application.DoEvents();
                }
                Check("T304 base hit is read-only/no create-move-delete",
                    T304CountBars(c) == bars0 && c.Undo.Count(c.Project, c.Doc.Id) == undo0
                    && c.Project.Dirty == dirty0 && c.Prod.SelectedBarId == "" && !T299DraftActive(c), "");

                // base pure-display header range/log; no model/save.
                PatternHeaderHitTargetForTest blog = T313Target(c, T313Track(c, "base"), PatternHeaderButtonKind.Log);
                Check("T304 base log header entry enabled", blog != null && blog.Enabled, "");
                int undoMenu = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirtyMenu = c.Project.Dirty;
                bool baseLogClicked = T313ClickHeader(c, "base", PatternHeaderButtonKind.Log);
                T303Refresh(c, 3000);
                SvTrackScale bscale = T304BaseScale(c);
                Check("T304 base log pure display", baseLogClicked && bscale != null && bscale.LogScale
                    && c.Undo.Count(c.Project, c.Doc.Id) == undoMenu && c.Project.Dirty == dirtyMenu,
                    bscale == null ? "scale null" : "log=" + bscale.LogScale);
                Check("T304 base label after log", (T304Label(c, "base") != null) && T304Label(c, "base").Valid, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T304RunLongNarrowScroll()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                // Long manual upper bound: repeat real header zoom-in (cap factor 16).
                for (int i = 0; i < 12; i++)
                {
                    if (!T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Decrease)) break;
                    T303Refresh(c, 3000);
                }
                MainFormPatternPainter.TrackRangeLabelLayout longLabel = T304Label(c, "t303-layer-a");
                PreviewBarSnapshot longBar = T303Bar(c, "t303-target");
                Check("T304 long manual label text", longLabel != null && longBar != null && longBar.TrackScale != null
                    && longLabel.MinText == "0.00"
                    && longLabel.MaxText == longBar.TrackMaxSv.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)
                    && longBar.TrackMaxSv > 4.0,
                    longLabel == null ? "null" : longLabel.MinText + "/" + longLabel.MaxText
                    + " actual=" + (longBar == null || longBar.TrackScale == null ? "null" : longBar.TrackMaxSv.ToString("R")));
                T304CheckLayout(c, "t303-layer-a", "long manual");
                // Test the actual track width on both sides of the measured text
                // threshold. A window width alone does not imply stacking after
                // changing preview typography or the side-panel arrangement.
                c.Pv.SetLayoutDocumentKey("t304-range-label-width");
                const TextFormatFlags measureFlags = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
                MainFormPatternPainter.TrackRangeLabelLayout words = T304Label(c, "t303-layer-a");
                int minWidth = TextRenderer.MeasureText(words.MinText, c.Pv.PreviewNumberFont, Size.Empty, measureFlags).Width;
                int maxWidth = TextRenderer.MeasureText(words.MaxText, c.Pv.PreviewNumberFont, Size.Empty, measureFlags).Width;
                int threshold = minWidth + maxWidth + 2 * c.Pv.PreviewLayoutPixel(3) + c.Pv.PreviewLayoutPixel(4);
                int originalWidth = (int)Field(c.Pv, "_defaultLaneWidth", BindingFlags.Instance | BindingFlags.NonPublic);
                var settings = (PreviewWidthSettings)typeof(BeatmapPreview).GetProperty("WidthSettings",
                    BindingFlags.Instance | BindingFlags.NonPublic).GetValue(c.Pv, null);
                settings.Set(PreviewWidthSettings.TypeKey("user"), (threshold + 2.0) / originalWidth);
                typeof(BeatmapPreview).GetMethod("RefreshLayoutWidths", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(c.Pv, null);
                T303Refresh(c, 3000);
                PatternTrack referenceTrack = T303Track(c, "t303-layer-a");
                Check("T304 viewport sizing reference track exists", referenceTrack != null, "");
                if (referenceTrack == null) return;
                PreviewGeometrySnapshot geometry = c.Prod.LastGeometry;
                // Keep layer A fully visible with room to scroll one key step.
                // Side panels consume a variable share of the outer window.
                int targetViewport = referenceTrack.Rect.Right - geometry.PatternViewportRect.Left + geometry.W;
                for (int i = 0; i < 8; i++)
                {
                    int delta = targetViewport - c.Prod.LastGeometry.PatternViewportWidth;
                    if (Math.Abs(delta) <= c.Pv.PreviewLayoutPixel(4)) break;
                    c.Mf.ClientSize = new Size(c.Mf.ClientSize.Width + delta, c.Mf.ClientSize.Height);
                    c.Mf.PerformLayout();
                    T303Refresh(c, 3000);
                }
                MainFormPatternPainter.TrackRangeLabelLayout wide = T304Label(c, "t303-layer-a");
                PatternTrack wideTrack = T303Track(c, "t303-layer-a");
                Check("T304 measured wide track actually keeps one row", wide != null && wideTrack != null
                    && wideTrack.Rect.Width >= threshold && !wide.Stacked && !T304RectOverlap(wide.MinRect, wide.MaxRect),
                    "threshold=" + threshold + " actual=" + (wideTrack == null ? 0 : wideTrack.Rect.Width));
                T304CompareGpuRangeLabel(c, wide, "wide");
                settings.Set(PreviewWidthSettings.TypeKey("user"), (threshold - 2.0) / originalWidth);
                typeof(BeatmapPreview).GetMethod("RefreshLayoutWidths", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(c.Pv, null);
                T303Refresh(c, 3000);
                MainFormPatternPainter.TrackRangeLabelLayout narrow = T304Label(c, "t303-layer-a");
                PatternTrack narrowTrack = T303Track(c, "t303-layer-a");
                Check("T304 narrow track stacked or no overlap", narrow != null
                    && (!T304RectOverlap(narrow.MinRect, narrow.MaxRect))
                    && (narrow.Stacked || narrow.MaxRect.Left >= narrow.MinRect.Right), narrow == null ? "null" : "stacked=" + narrow.Stacked);
                Check("T304 narrow track actually stacks", narrow != null && narrowTrack != null && narrow.Stacked
                    && narrowTrack.Rect.Width < threshold,
                    "threshold=" + threshold + " actual=" + (narrowTrack == null ? 0 : narrowTrack.Rect.Width));
                T304CheckLayout(c, "t303-layer-a", "narrow");
                T304CompareGpuRangeLabel(c, narrow, "narrow");

                // Horizontal scroll: layout remains clipped inside its track/body rects.
                PreviewPatternKeyEvent right = new PreviewPatternKeyEvent();
                right.Key = Keys.Right; right.PatternFocused = true;
                int offsetBefore = c.Prod.ScrollOffset;
                bool scrollHandled = c.Prod.TryHandleKey(right);
                T303Refresh(c, 3000);
                MainFormPatternPainter.TrackRangeLabelLayout scrolled = T304Label(c, "t303-layer-a");
                PatternTrack ta = T303Track(c, "t303-layer-a");
                Rectangle trackView = ta == null ? Rectangle.Empty : ta.Rect;
                if (ta != null) trackView.Offset(-c.Prod.ScrollOffset, 0);
                bool clipped = scrollHandled && c.Prod.ScrollOffset > offsetBefore && scrolled != null && ta != null && scrolled.Valid
                    && !T304RectOverlap(scrolled.MinRect, scrolled.MaxRect)
                    && scrolled.MinRect.Left <= scrolled.MaxRect.Left
                    && (!Rectangle.Intersect(scrolled.MinRect, trackView).IsEmpty
                        || !Rectangle.Intersect(scrolled.MaxRect, trackView).IsEmpty);
                Check("T304 horizontal scroll label remains track-clipped", clipped,
                    scrolled == null ? "label null" : "min=" + scrolled.MinRect + " max=" + scrolled.MaxRect
                    + " tr=" + trackView + " offset=" + c.Prod.ScrollOffset);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T304CompareGpuRangeLabel(T297Ctx context, MainFormPatternPainter.TrackRangeLabelLayout gdi, string name)
        {
            GpuPreviewViewport viewport;
            GpuPreviewViewport.TryCreate(context.Pv.ClientSize, out viewport);
            using (var atlas = new StutterPro.GpuPreview.GpuTextAtlas())
            {
                var mesh = new StutterPro.GpuPreview.GpuMeshFrame();
                for (int pass = 0; pass < 2; pass++)
                {
                    uint clear;
                    bool built = context.Pv.TryBuildGpuFrame(viewport, mesh, atlas, out clear);
                    MainFormPatternPainter.TrackRangeLabelLayout gpu = T304Label(context, "t303-layer-a");
                    Check("T304 GPU/GDI range label boundary " + name + "/" + pass,
                        built && gpu != null && gdi != null && gpu.Stacked == gdi.Stacked
                        && gpu.MinRect == gdi.MinRect && gpu.MaxRect == gdi.MaxRect && gpu.Valid == gdi.Valid,
                        "gdi=" + (gdi == null ? "null" : gdi.MinRect + "/" + gdi.MaxRect)
                        + " gpu=" + (gpu == null ? "null" : gpu.MinRect + "/" + gpu.MaxRect));
                }
            }
        }

        static void T304RunWeakLog()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                // Same-value log track: use header log.
                Check("T304 same log header", T313ClickHeader(c, "t304-layer-same", PatternHeaderButtonKind.Log), "");
                T303Refresh(c, 3000);
                PreviewBarSnapshot sb = T303Bar(c, "t304-same-bar");
                Check("T304 same-value log degenerate scale", sb != null && sb.TrackScale != null
                    && sb.TrackScale.LogScale && Math.Abs(sb.TrackScale.MinSv - 2) < 1e-9 && Math.Abs(sb.TrackScale.MaxSv - 2) < 1e-9, "");
                for (int i = 0; i < 4; i++)
                {
                    T313ClickHeader(c, "t304-layer-same", PatternHeaderButtonKind.Increase);
                    T303Refresh(c, 3000);
                }
                PreviewBarSnapshot after = T303Bar(c, "t304-same-bar");
                Check("T304 log invalid shrink no-op/no factor stacking", after != null && after.TrackScale != null
                    && after.TrackScale.LogScale && Math.Abs(after.TrackScale.MinSv - 2) < 1e-9
                    && Math.Abs(after.TrackScale.MaxSv - 2) < 1e-9, after == null || after.TrackScale == null ? "null" : after.TrackScale.MaxSv.ToString("R"));
                PatternHeaderHitTargetForTest zo = T313Target(c, T313Track(c, "t304-layer-same"),
                    PatternHeaderButtonKind.Increase);
                Check("T304 invalid log shrink header disabled", zo != null && !zo.Enabled,
                    zo == null ? "missing" : "enabled=" + zo.Enabled);

                // Source degeneration: log state must deterministically return to auto/linear.
                Sheet logSheet = null;
                foreach (Sheet s in c.Project.Sheets) if (s != null && s.Name == "T303 Log") { logSheet = s; break; }
                Check("T304 log source for degeneration", logSheet != null, "");
                if (logSheet != null)
                {
                    bool logb = T313ClickHeader(c, "t303-layer-b", PatternHeaderButtonKind.Log);
                    T303Refresh(c, 3000);
                    T303CheckTrackScale(c, "t303-layer-b", 0.01, 10, true, "log before source degeneration");
                    Check("T304 log header before degeneration", logb, "");
                    List<string> lens = new List<string>(), svs = new List<string>();
                    foreach (TableRow r in logSheet.Current.Rows)
                    {
                        NormalRow nr = r as NormalRow;
                        if (nr != null) { lens.Add(nr.Length); svs.Add(nr.Sv); }
                    }
                    logSheet.Current.Rows.Clear();
                    T303Refresh(c, 3000);
                    Check("T304 source empty hides log curve/scale", T303Bar(c, "t303-log") == null
                        || T303Bar(c, "t303-log").Curve == null || T303Bar(c, "t303-log").TrackScale == null, "");
                    logSheet.Current.Rows.Clear();
                    for (int i = 0; i < lens.Count; i++) logSheet.Current.Rows.Add(new NormalRow(lens[i], svs[i]));
                    T303Refresh(c, 3000);
                    T303CheckTrackScale(c, "t303-layer-b", 0, 10, false, "log source restored deterministically auto/linear");
                }

                // Weak-key doc isolation and re-open default after duplicate.
                T313ClickHeader(c, "t303-layer-a", PatternHeaderButtonKind.Decrease);
                T303Refresh(c, 3000);
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirty0 = c.Project.Dirty;
                MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (dup != null) dup.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 4, false, "weak duplicate default");
                MethodInfo sw = typeof(MainForm).GetMethod("SwitchBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (sw != null) sw.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T303Refresh(c, 3000);
                T303CheckTrackScale(c, "t303-layer-a", 0, 5, false, "weak original retained");
                object weakTable = Field(c.Prod, "_trackScaleStatesByDoc", BindingFlags.Instance | BindingFlags.NonPublic);
                Check("T304 weak table state field present", weakTable != null, "null");
                Check("T304 weak doc switch no dirty/undo", c.Undo.Count(c.Project, c.Doc.Id) == undo0 && c.Project.Dirty == dirty0, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static Color T303BlendOver(Color bg, Color overlay)
        {
            int a = overlay.A;
            if (a <= 0) return bg;
            if (a >= 255) return Color.FromArgb(overlay.R, overlay.G, overlay.B);
            int ia = 255 - a;
            int r = (overlay.R * a + bg.R * ia) / 255;
            int g = (overlay.G * a + bg.G * ia) / 255;
            int b = (overlay.B * a + bg.B * ia) / 255;
            return Color.FromArgb(r, g, b);
        }

        static int T303CountColumnColor(Bitmap bmp, int x, int y0, int y1, Color color, int tol)
        {
            if (x < 0 || x >= bmp.Width) return 0;
            int top = Math.Max(0, Math.Min(y0, y1));
            int bottom = Math.Min(bmp.Height - 1, Math.Max(y0, y1));
            int n = 0;
            for (int y = top; y <= bottom; y++)
            {
                Color p = bmp.GetPixel(x, y);
                if (Math.Abs(p.R - color.R) <= tol && Math.Abs(p.G - color.G) <= tol
                    && Math.Abs(p.B - color.B) <= tol) n++;
            }
            return n;
        }

        static int T303CountRowColor(Bitmap bmp, int y, int x0, int x1, Color color, int tol)
        {
            if (y < 0 || y >= bmp.Height) return 0;
            int left = Math.Max(0, Math.Min(x0, x1));
            int right = Math.Min(bmp.Width - 1, Math.Max(x0, x1));
            int n = 0;
            for (int x = left; x <= right; x++)
            {
                Color p = bmp.GetPixel(x, y);
                if (Math.Abs(p.R - color.R) <= tol && Math.Abs(p.G - color.G) <= tol
                    && Math.Abs(p.B - color.B) <= tol) n++;
            }
            return n;
        }

        static string T312CreateMissingStatesFixture()
        {
            string src = T303CreateFixture();
            if (src == null) return null;
            Doc p = ProjectFile.Load(src);
            if (p == null || p.Beatmaps.Count == 0) return null;
            string cycleId = "";
            foreach (Sheet s in p.Sheets) if (s != null && s.Name == "T303 Cycle") cycleId = s.Id;
            SvLayerData layer = null;
            foreach (SvLayerData l in p.Beatmaps[0].SvLayers)
                if (l != null && l.Id == "t303-layer-a") { layer = l; break; }
            if (layer == null || cycleId.Length == 0) return null;
            layer.Bars.Add(new SvBarData("t303-missing", layer.Id, "t312-missing-source", 11000, 11100)
                { RuleOverride = SvRuleKind.Restore });
            layer.Bars.Add(new SvBarData("t303-cycle", layer.Id, cycleId, 12000, 12100)
                { RuleOverride = SvRuleKind.Restore });
            p.Dirty = false;
            string path = Path.Combine(T303FixtureDir(),
                "missing_states_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static void T303CheckNoGreenFill(T297Ctx c, PreviewBarSnapshot b, string label)
        {
            if (b == null) return;
            Rectangle rr = b.Rect;
            rr.Offset(-c.Prod.ScrollOffset, 0);
            Rectangle inner = Rectangle.Intersect(Rectangle.Inflate(rr, -5, -5),
                new Rectangle(0, 0, c.Pv.Width, c.Pv.Height));
            Color green = T303BlendOver(BeatmapPreview.PatternStageColor,
                BeatmapPreview.PreviewBarGreenFillColorForTest);
            using (Bitmap bmp = T303Bitmap(c))
            {
                int n = inner.Width > 1 && inner.Height > 1 ? T303CountColor(bmp, inner, green, 2) : 0;
                Check("T312 missing/invalid/cycle no 20% green fill " + label, n == 0,
                    "green=" + n + " inner=" + inner + " state=" + b.State);
            }
        }

        static void T303RunMissingVisuals()
        {
            string fixture = T312CreateMissingStatesFixture();
            if (fixture == null) { Check("T312 missing-states fixture", false, "null"); return; }
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                int[] scrolls = new int[] { 11000, 11000, 12000 };
                string[] ids = new string[] { "t303-missing", "t303-invalid", "t303-cycle" };
                PreviewBarSourceState[] states = new PreviewBarSourceState[]
                {
                    PreviewBarSourceState.Missing, PreviewBarSourceState.Invalid, PreviewBarSourceState.MapCycle
                };
                for (int i = 0; i < ids.Length; i++)
                {
                    T303Refresh(c, scrolls[i]);
                    PreviewBarSnapshot b = T303Bar(c, ids[i]);
                    Check("T312 missing visual state " + ids[i], b != null && b.State == states[i],
                        b == null ? "null" : b.State.ToString());
                    if (b == null) continue;
                    T303CheckNoGreenFill(c, b, ids[i]);
                    Rectangle rr = b.Rect;
                    rr.Offset(-c.Prod.ScrollOffset, 0);
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int red = T303CountColor(bmp, rr, BeatmapPreview.PatternBarMissingColor, 15);
                        Check("T312 missing red dashed border " + ids[i], red > 0, "red=" + red + " rect=" + rr);
                    }
                }

                // Selected Missing: no green body; selected frame + head/tail handles retained.
                T303Refresh(c, 11000);
                c.Prod.ClearPatternHover();
                PreviewBarSnapshot mb = T303Bar(c, "t303-missing");
                if (mb != null)
                {
                    Rectangle rr = mb.Rect;
                    rr.Offset(-c.Prod.ScrollOffset, 0);
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                        rr.Left + rr.Width / 2, rr.Top + rr.Height / 2, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1,
                        rr.Left + rr.Width / 2, rr.Top + rr.Height / 2, 0));
                    Application.DoEvents();
                    Check("T312 missing selected", c.Prod.SelectedBarId == "t303-missing", c.Prod.SelectedBarId);
                    T303CheckNoGreenFill(c, T303Bar(c, "t303-missing"), "selected missing");
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int frame = T303CountColor(bmp, rr, BeatmapPreview.PatternBarSelectedColor, 8);
                        int head = T303CountColor(bmp, mb.HeadHandleRect, BeatmapPreview.PatternBarSelectedColor, 8);
                        int tail = T303CountColor(bmp, mb.TailHandleRect, BeatmapPreview.PatternBarSelectedColor, 8);
                        Check("T312 missing selected frame/handles, no green", frame > 0 && head > 0 && tail > 0,
                            "frame=" + frame + " head=" + head + " tail=" + tail);
                    }
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T303RunBarVisuals()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                c.Prod.ClearPatternHover();
                PreviewBarSnapshot b = T303Bar(c, "t303-target");
                Check("T312 bar visual target", b != null && b.Curve != null && b.Rect.Width > 4, "");
                if (b == null) return;
                Color fill = BeatmapPreview.PreviewBarGreenFillColorForTest;
                Color normalExpected = T303BlendOver(BeatmapPreview.PatternStageColor, fill);
                Rectangle inner = Rectangle.Inflate(b.Rect, -3, -3);
                using (Bitmap bmp = T303Bitmap(c))
                {
                    int normal = T303CountColor(bmp, inner, normalExpected, 5);
                    Check("T312 bar normal 20% green fill", normal > 0
                        && Math.Abs(fill.A - (int)Math.Round(BeatmapPreview.TempoGreenColor.A * 0.20)) <= 1,
                        "normal=" + normal + " fillA=" + fill.A);
                }

                // Hover: real mouse move, same green fill over possible hovered track background.
                RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0,
                    b.Rect.Left + b.Rect.Width / 2, b.Rect.Top + Math.Max(2, b.Rect.Height / 3), 0));
                Application.DoEvents();
                Check("T312 bar hover hit", c.Prod.HoverBarId == "t303-target", c.Prod.HoverBarId);
                using (Bitmap bmp = T303Bitmap(c))
                {
                    int hoverStage = T303CountColor(bmp, inner, normalExpected, 5);
                    Color hoverExpected = T303BlendOver(BeatmapPreview.PatternTrackHoverColor, fill);
                    int hover = T303CountColor(bmp, inner, hoverExpected, 5);
                    Check("T312 bar hover 20% green fill", hoverStage > 0 || hover > 0,
                        "stage=" + hoverStage + " hover=" + hover);
                }

                // Selected: real click; fill same, frame/handles visible.
                RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                    b.Rect.Left + b.Rect.Width / 2, b.Rect.Top + b.Rect.Height / 2, 0));
                RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1,
                    b.Rect.Left + b.Rect.Width / 2, b.Rect.Top + b.Rect.Height / 2, 0));
                Application.DoEvents();
                Check("T312 bar selected", c.Prod.SelectedBarId == "t303-target", c.Prod.SelectedBarId);
                using (Bitmap bmp = T303Bitmap(c))
                {
                    int selectedFill = T303CountColor(bmp, inner, normalExpected, 5);
                    int frame = T303CountColor(bmp, b.Rect, BeatmapPreview.PatternBarSelectedColor, 6);
                    Check("T312 bar selected fill/frame", selectedFill > 0 && frame > 0,
                        "fill=" + selectedFill + " frame=" + frame);
                }

                // Green solid internal curve vs green dashed average: dash has gaps.
                PreviewBarSnapshot curveBar = T303Bar(c, "t303-target");
                if (curveBar != null && curveBar.Curve != null && curveBar.TrackScale != null
                    && curveBar.Curve.Segments != null && curveBar.Curve.Segments.Count >= 2)
                {
                    Rectangle cr = curveBar.Rect;
                    cr.Offset(-c.Prod.ScrollOffset, 0);
                    int left = cr.Left;
                    int right = Math.Max(left, cr.Right - 1);
                    SvBarCurveSegment s0 = curveBar.Curve.Segments[0];
                    SvBarCurveSegment s1 = curveBar.Curve.Segments[1];
                    double rel0 = curveBar.TrackScale.MapNormalized(s0.Sv);
                    double rel1 = curveBar.TrackScale.MapNormalized(s1.Sv);
                    if (rel0 < 0) rel0 = 0; if (rel0 > 1) rel0 = 1;
                    if (rel1 < 0) rel1 = 0; if (rel1 > 1) rel1 = 1;
                    int x0 = left + (int)Math.Round((right - left) * rel0);
                    int x1 = left + (int)Math.Round((right - left) * rel1);
                    int solidRow = (int)Math.Round(c.Pv.YOf(s1.StartMs));
                    double avgRel = curveBar.TrackScale.MapNormalized(curveBar.Curve.AverageSv);
                    if (avgRel < 0) avgRel = 0; if (avgRel > 1) avgRel = 1;
                    int ax = left + (int)Math.Round((right - left) * avgRel);
                    int avgY0 = (int)Math.Round(c.Pv.YOf(curveBar.Curve.StartMs));
                    int avgY1 = (int)Math.Round(c.Pv.YOf(curveBar.Curve.EndMs));
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int solid = T303CountRowColor(bmp, solidRow, Math.Min(x0, x1) + 2,
                            Math.Max(x0, x1) - 2, BeatmapPreview.TempoGreenColor, 20);
                        int avg = T303CountColumnColor(bmp, ax, avgY0, avgY1, BeatmapPreview.TempoGreenColor, 20);
                        int solidWidth = Math.Abs(x1 - x0) - 4;
                        int fullHeight = Math.Abs(avgY1 - avgY0) + 1;
                        Check("T312 bar green solid vs average dashed", solid > solidWidth / 2
                            && avg > 0 && avg < fullHeight - 8,
                            "solid=" + solid + " avg=" + avg + " width=" + solidWidth
                            + " full=" + fullHeight + " x=" + x0 + "/" + x1
                            + " ax=" + ax + " row=" + solidRow);
                    }
                }

                // Missing/invalid source keeps red dashed border; selected frame still visible.
                T303Refresh(c, 10000);
                PreviewBarSnapshot miss = T303Bar(c, "t303-invalid");
                Check("T312 missing bar state", miss != null
                    && (miss.State == PreviewBarSourceState.Invalid || miss.State == PreviewBarSourceState.Missing), "");
                if (miss != null)
                {
                    Rectangle mr = miss.Rect;
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int red = T303CountColor(bmp, mr, BeatmapPreview.PatternBarMissingColor, 12);
                        Check("T312 missing bar red dashed border", red > 0, "red=" + red);
                    }
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                        mr.Left + mr.Width / 2, mr.Top + mr.Height / 2, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1,
                        mr.Left + mr.Width / 2, mr.Top + mr.Height / 2, 0));
                    Application.DoEvents();
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int selected = T303CountColor(bmp, mr, BeatmapPreview.PatternBarSelectedColor, 8);
                        Check("T312 missing bar selected frame retained", selected > 0, "selected=" + selected);
                    }
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static int T304ExpectedOneX(T297Ctx c, SvTrackScale scale)
        {
            if (c.Prod.LastGeometry == null || c.Prod.LastGeometry.Tracks == null
                || c.Prod.LastGeometry.Tracks.Length == 0 || scale == null) return -1;
            PatternTrack tr = c.Prod.LastGeometry.Tracks[0];
            Rectangle tv = tr.Rect;
            tv.Offset(-c.Prod.ScrollOffset, 0);
            int left = tv.Left + 1;
            int right = Math.Max(left, tv.Right - 2);
            double rel = scale.MapNormalized(1.0);
            if (rel < 0 || rel > 1) return -1;
            return left + (int)Math.Round((right - left) * rel);
        }

        static void T304RunOneXReference()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                SvTrackScale scale = T304BaseScale(c);
                int expected = T304ExpectedOneX(c, scale);
                int got = c.Prod.BaseOneXForTest("base");
                Check("T312 base 1x visible/x same mapping", scale != null && expected >= 0
                    && c.Prod.BaseOneXVisibleForTest("base") && got == expected,
                    "scale=" + (scale == null ? "null" : scale.MapNormalized(1).ToString("R"))
                    + " expected=" + expected + " got=" + got);
                PatternTrack baseTrack = T303Track(c, "base");
                if (baseTrack != null && got >= 0)
                {
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int ink = T303CountColumnColor(bmp, got, baseTrack.Rect.Top + 2,
                            baseTrack.Rect.Bottom - 2, BeatmapPreview.BaseOneXLineColorForTest, 22);
                        Check("T312 base 1x dashed pixel", ink > 0, "ink=" + ink + " x=" + got);
                    }
                }

                // Log scale via header: 1 still at same MapNormalized mapping; dashed line remains.
                bool logClick = T313ClickHeader(c, "base", PatternHeaderButtonKind.Log);
                T303Refresh(c, 3000);
                SvTrackScale logScale = T304BaseScale(c);
                int logExpected = T304ExpectedOneX(c, logScale);
                Check("T312 base 1x log mapping/visible", logClick && logScale != null && logScale.LogScale
                    && logExpected >= 0 && c.Prod.BaseOneXVisibleForTest("base")
                    && c.Prod.BaseOneXForTest("base") == logExpected,
                    "expected=" + logExpected + " got=" + c.Prod.BaseOneXForTest("base"));

                // Scroll keeps x derived from current track view/scale.
                T303Refresh(c, 8000);
                SvTrackScale scrollScale = T304BaseScale(c);
                int scrollExpected = T304ExpectedOneX(c, scrollScale);
                Check("T312 base 1x scroll mapping", c.Prod.BaseOneXVisibleForTest("base")
                    && c.Prod.BaseOneXForTest("base") == scrollExpected,
                    "expected=" + scrollExpected + " got=" + c.Prod.BaseOneXForTest("base"));

                // All-effective-SV=2 chart: base projection always includes initial 1, so this
                // run verifies the in-range mapping; the out-of-range guard is covered by
                // the scale predicate below (base range cannot exclude 1 without a manual
                // range feature). A non-drawn/empty base reports no line.
                T297Ctx oc = T298CreateContext(fixture);
                if (oc != null)
                {
                    try
                    {
                        string sample = File.ReadAllText(T308SamplePath());
                        OsuChart high = OsuChart.Parse(T308WithTiming(sample, new string[]
                        {
                            "0,-50,4,2,0,70,0,0",
                            "2000,-50,4,2,0,70,0,0"
                        }));
                        oc.Pv.SetChart(high);
                        T303Refresh(oc, 1000);
                        T313ClickHeader(oc, "base", PatternHeaderButtonKind.Log);
                        T303Refresh(oc, 1000);
                        SvTrackScale hs = T304BaseScale(oc);
                        Check("T312 base 1x range predicate", hs != null
                            && hs.MapNormalized(1.0) >= 0 && hs.MapNormalized(1.0) <= 1,
                            hs == null ? "null" : hs.MapNormalized(1.0).ToString("R"));
                        Check("T312 base 1x outside/hidden hook consistent",
                            (hs != null && hs.MapNormalized(1.0) >= 0 && hs.MapNormalized(1.0) <= 1)
                            ? oc.Prod.BaseOneXVisibleForTest("base")
                            : !oc.Prod.BaseOneXVisibleForTest("base"),
                            "visible=" + oc.Prod.BaseOneXVisibleForTest("base"));
                    }
                    finally { T298Cleanup(oc, null); }
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static bool P1SameBaseProjection(OsuSvProjection a, OsuSvProjection b)
        {
            if (a == null || b == null || a.MinSv != b.MinSv || a.MaxSv != b.MaxSv
                || a.VisibleStartMs != b.VisibleStartMs || a.VisibleEndMs != b.VisibleEndMs
                || a.Segments.Count != b.Segments.Count) return false;
            for (int i = 0; i < a.Segments.Count; i++)
                if (a.Segments[i].StartMs != b.Segments[i].StartMs
                    || a.Segments[i].EndMs != b.Segments[i].EndMs
                    || a.Segments[i].Sv != b.Segments[i].Sv) return false;
            return true;
        }

        static void P1CheckBaseViewCache()
        {
            // Deliberately not TimeExact sorted; same-floor and same-time are distinct cases.
            OsuChart chart = T304Chart(T304Green(0.9, 2), T304Green(-20.5, 0.001),
                T304Green(0.1, 3), T304Green(10.25, 20), T304Tp(true, 10.25, 500),
                T304Green(30.75, 4), T304Green(30.75, 5), T304Green(40, 5));
            chart.TimingPoints.Add(null);
            chart.TimingPoints.Add(T304Green(double.NaN, 7));
            OsuSvProjection.ViewCache cache = new OsuSvProjection.ViewCache();
            double[] edges = { -100, -20.5, -20.49, 0, 0.1, 0.10000001, 0.9, 10.25, 30.75, 40, 100 };
            bool same = true; string error; OsuSvProjection a, b;
            for (int i = 0; i < edges.Length - 1; i++)
                for (int j = i + 1; j < edges.Length; j++)
                    same &= OsuSvProjection.TryBuild(chart, edges[i], edges[j], out a, out error)
                        && cache.TryBuild(chart, 1, edges[i], edges[j], out b, out error)
                        && P1SameBaseProjection(a, b);
            Check("P1 base cached negative/fractional/ties/red/clamp/all windows exact", same, "");
            Check("P1 base hot windows build one index", cache.BuildCount == 1, "count=" + cache.BuildCount);
            cache.TryBuild(chart, 1, 30.75, 40, out b, out error);
            Check("P1 base same-time last and whole-chart range", b != null && b.Segments.Count == 1
                && b.Segments[0].Sv == 5 && b.MinSv == 0.01 && b.MaxSv == 5, error);
            chart.TimingPoints[6].BeatLength = -100.0 / 8;
            OsuSvProjection.TryBuild(chart, 30.75, 40, out a, out error);
            Check("P1 base public API observes mutable chart", a != null && a.Segments[0].Sv == 8, error);
            cache.TryBuild(chart, 2, 30.75, 40, out b, out error);
            Check("P1 base generation reload same chart rebuilds values/range", cache.BuildCount == 2
                && P1SameBaseProjection(a, b) && b.MaxSv == 8, error);
            OsuChart empty = T304Chart();
            cache.TryBuild(empty, 2, -10, 10, out b, out error);
            Check("P1 base chart identity change no prior values", cache.BuildCount == 3
                && b.Segments.Count == 1 && b.Segments[0].Sv == 1 && b.MinSv == 1 && b.MaxSv == 1, error);
            Check("P1 base invalid/null inputs", !cache.TryBuild(null, 2, 0, 1, out b, out error)
                && b == null && !cache.TryBuild(chart, 2, double.NaN, 1, out b, out error)
                && b == null && !cache.TryBuild(chart, 2, 1, 1, out b, out error), error);
            cache.TryBuild(chart, 2, -100, 100, out b, out error);
            Check("P1 base recovers after null", cache.BuildCount == 4 && b != null, error);
        }

        static void RunSection_80()
        {
            Console.WriteLine("---- 80. T304 osu SV/base/labels close ----");
            P1CheckBaseViewCache();
            T304RunOsuSvProjection();
            T304RunLabelsBase();
            T304RunOneXReference();
            T304RunLongNarrowScroll();
            T304RunWeakLog();
        }


        static void RunSection_79()
        {
            Console.WriteLine("---- 79. T303 average/range ----");
            T303RunAverage();
            T303RunBarVisuals();
            T303RunMissingVisuals();
            T303RunScaleLog();
            T303RunMenuState();
            T303RunLabelsViewport();
            T303RunRealMenuMessageLoop();
        }
    }
}
