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
        // T302/S1.1-06：只消费 A 投影 + B LastGeometry/draw 数据，不在测试侧重算投影。
        static string T302FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t302_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string T302CreateFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T302 base fixture", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;

            Sheet valid = SnapshotSheet("T302 Valid"); PatternTable vt = NormalTable("数据表 1", "0.25", "2", "0.75", "1");
            vt.Base = 1.75; vt.KeepAvg = false; valid.Tables.Add(vt); valid.Notes = "";
            Sheet max4 = SnapshotSheet("T302 Max4"); PatternTable m4 = NormalTable("数据表 1", "0.5", "4", "0.5", "1");
            m4.Base = 1.0; m4.KeepAvg = false; max4.Tables.Add(m4);
            Sheet max10 = SnapshotSheet("T302 Max10"); PatternTable m10 = NormalTable("数据表 1", "1", "10");
            m10.Base = 1.0; m10.KeepAvg = false; max10.Tables.Add(m10);
            Sheet empty = SnapshotSheet("T302 Empty"); empty.Tables.Add(new PatternTable("数据表 1"));
            Sheet invalid = SnapshotSheet("T302 Invalid"); invalid.Tables.Add(NormalTable("数据表 1", "abc", "2"));
            Sheet cycle = SnapshotSheet("T302 Cycle");
            cycle.Tables.Add(MappingTable("主", "循环", "1", "keep"));
            cycle.Tables.Add(MappingTable("循环", "主", "1", "keep"));
            p.Sheets.Clear();
            foreach (Sheet s in new Sheet[] { valid, max4, max10, empty, invalid, cycle }) p.Sheets.Add(s);

            SvLayerData a = new SvLayerData("t302-layer-a", "T302 A", 0, true, SvRuleKind.Restore);
            a.Bars.Add(new SvBarData("t302-target", a.Id, valid.Id, 1000, 5000) { RuleOverride = SvRuleKind.KeepBase });
            a.Bars.Add(new SvBarData("t302-off", a.Id, max4.Id, 8000, 9000) { RuleOverride = SvRuleKind.Restore });
            a.Bars.Add(new SvBarData("t302-empty", a.Id, empty.Id, 10000, 10100) { RuleOverride = SvRuleKind.Restore });
            a.Bars.Add(new SvBarData("t302-invalid", a.Id, invalid.Id, 10200, 10300) { RuleOverride = SvRuleKind.Restore });
            a.Bars.Add(new SvBarData("t302-cycle", a.Id, cycle.Id, 10400, 10500) { RuleOverride = SvRuleKind.Restore });
            a.Bars.Add(new SvBarData("t302-missing", a.Id, "t302-missing-source", 10600, 10700) { RuleOverride = SvRuleKind.Restore });

            SvLayerData b = new SvLayerData("t302-layer-b", "T302 B", 1, true, SvRuleKind.KeepBase);
            b.Bars.Add(new SvBarData("t302-other", b.Id, max10.Id, 1000, 3000) { RuleOverride = SvRuleKind.Restore });
            b.Bars.Add(new SvBarData("t302-link", b.Id, valid.Id, 3500, 5000) { RuleOverride = SvRuleKind.Restore });

            SvLayerData hidden = new SvLayerData("t302-layer-hidden", "T302 Hidden", 2, false, SvRuleKind.Restore);
            hidden.Bars.Add(new SvBarData("t302-hidden", hidden.Id, max4.Id, 1000, 2000) { RuleOverride = SvRuleKind.Restore });

            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(a); p.Beatmaps[0].SvLayers.Add(b); p.Beatmaps[0].SvLayers.Add(hidden);
            p.Dirty = false;
            string path = Path.Combine(T302FixtureDir(), "curve_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static SvBarData T302RawBar(T297Ctx c, string id) { return T298BarInDoc(c.Doc, id); }

        static PreviewBarSnapshot T302Bar(T297Ctx c, string id)
        {
            return FindBar(c.Prod.LastGeometry, id);
        }

        static void T302Refresh(T297Ctx c, int scrollMs)
        {
            c.Pv.PreviewSpanMs = 6000;
            c.Pv.ScrollToTime(scrollMs);
            c.Mf.RefreshSvTrackHost();
            Application.DoEvents();
            Paint(c.Pv);
        }

        static void T302CheckCurve(T297Ctx c, string barId, double s0, double s1, double s2, double sv0, double sv1,
            double baseSpeed, bool detached, string label)
        {
            PreviewBarSnapshot b = T302Bar(c, barId);
            SvBarCurveProjection cv = b == null ? null : b.Curve;
            bool ok = cv != null && cv.Segments != null && cv.Segments.Count == 2
                && Math.Abs(cv.Segments[0].StartMs - s0) < 1e-6
                && Math.Abs(cv.Segments[0].EndMs - s1) < 1e-6
                && Math.Abs(cv.Segments[1].StartMs - s1) < 1e-6
                && Math.Abs(cv.Segments[1].EndMs - s2) < 1e-6
                && Math.Abs(cv.Segments[0].Sv - sv0) < 1e-9
                && Math.Abs(cv.Segments[1].Sv - sv1) < 1e-9
                && Math.Abs(cv.BaseSpeed - baseSpeed) < 1e-9
                && cv.Detached == detached;
            Check("T302 curve projection " + label, ok,
                b == null ? "bar missing" : (cv == null ? "curve null" : "start=" + cv.StartMs.ToString("R")
                + " end=" + cv.EndMs.ToString("R") + " base=" + cv.BaseSpeed.ToString("R") + " detached=" + cv.Detached));
        }

        static Bitmap T302Bitmap(T297Ctx c)
        {
            Bitmap bmp = new Bitmap(Math.Max(1, c.Pv.Width), Math.Max(1, c.Pv.Height));
            c.Pv.DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
            return bmp;
        }

        static bool T302HasAccentNear(Bitmap bmp, int x, int y, int radius)
        {
            Color accent = BeatmapPreview.TempoGreenColor;
            for (int dx = -radius; dx <= radius; dx++)
                for (int dy = -radius; dy <= radius; dy++)
                {
                    int px = x + dx, py = y + dy;
                    if (px < 0 || py < 0 || px >= bmp.Width || py >= bmp.Height) continue;
                    Color p = bmp.GetPixel(px, py);
                    if (Math.Abs(p.R - accent.R) <= 18 && Math.Abs(p.G - accent.G) <= 18 && Math.Abs(p.B - accent.B) <= 18)
                        return true;
                }
            return false;
        }

        static void T302CheckPixel(T297Ctx c, string barId, int segIndex, string label)
        {
            PreviewBarSnapshot b = T302Bar(c, barId);
            if (b == null || b.Curve == null || b.CurveScaleMax <= 0)
            { Check("T302 curve pixel " + label, false, "curve/scale missing"); return; }
            SvBarCurveSegment seg = b.Curve.Segments[segIndex];
            Rectangle r = b.Rect;
            int right = Math.Max(r.Left, r.Right - 1);
            double rel = seg.Sv / b.CurveScaleMax;
            if (rel < 0) rel = 0; if (rel > 1) rel = 1;
            int x = r.Left + (int)Math.Round((right - r.Left) * rel);
            int y0 = (int)Math.Round(c.Pv.YOf(seg.StartMs));
            int y1 = (int)Math.Round(c.Pv.YOf(seg.EndMs));
            int yLo = Math.Min(y0, y1);
            int yHi = Math.Max(y0, y1);
            using (Bitmap bmp = T302Bitmap(c))
            {
                bool hit = false;
                for (int i = 0; i <= 8 && !hit; i++)
                {
                    int y = yLo + (yHi - yLo) * i / 8;
                    if (T302HasAccentNear(bmp, x, y, 3)) hit = true;
                }
                Check("T302 curve pixel " + label, hit, "x=" + x + " y=" + yLo + "–" + yHi + " rect=" + r);
            }
        }

        static void T302RunGeometry()
        {
            string fixture = T302CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T302Refresh(c, 3000);
                PreviewBarSnapshot target = T302Bar(c, "t302-target");
                Check("T302 target curve present", target != null && target.Curve != null, "");
                T302CheckCurve(c, "t302-target", 1000, 2000, 5000, 2, 1, 1.75, false, "linked 1000–5000");
                Check("T302 target CurveScaleMax unified max4",
                    target != null && Math.Abs(target.CurveScaleMax - 4) < 1e-9, target == null ? "null" : target.CurveScaleMax.ToString("R"));
                PreviewBarSnapshot off = T302Bar(c, "t302-off");
                Check("T302 off-viewport curve/scale", off != null && off.Curve != null && Math.Abs(off.CurveScaleMax - 4) < 1e-9, "");
                PreviewBarSnapshot other = T302Bar(c, "t302-other");
                Check("T302 other track independent scale10", other != null && other.Curve != null
                    && Math.Abs(other.CurveScaleMax - 10) < 1e-9, other == null ? "null" : other.CurveScaleMax.ToString("R"));
                Check("T302 invalid/empty/cycle/missing no fake curve",
                    T302Bar(c, "t302-empty").Curve == null && T302Bar(c, "t302-invalid").Curve == null
                    && T302Bar(c, "t302-cycle").Curve == null && T302Bar(c, "t302-missing").Curve == null, "");
                PreviewBarSnapshot hidden = T302Bar(c, "t302-hidden");
                Check("CR-108 closed layer keeps bar geometry at half opacity", hidden != null && hidden.Visible
                    && hidden.DrawOpacity == 0.5, "");

                // Production pixels: target step vertical at its own CurveScaleMax mapping.
                T302CheckPixel(c, "t302-target", 0, "seg0 SV2");
                T302CheckPixel(c, "t302-target", 1, "seg1 SV1");
                bool endAboveStart = c.Pv.YOf(2000) < c.Pv.YOf(1000);
                Check("T302 y End above Start", endAboveStart,
                    "y1000=" + c.Pv.YOf(1000).ToString("R") + " y2000=" + c.Pv.YOf(2000).ToString("R"));

                // Viewport changes must not readapt scale.
                T302Refresh(c, 8000);
                PreviewBarSnapshot targetAfterScroll = T302Bar(c, "t302-target");
                Check("T302 viewport scroll keeps CurveScaleMax",
                    targetAfterScroll != null && Math.Abs(targetAfterScroll.CurveScaleMax - 4) < 1e-9,
                    targetAfterScroll == null ? "null" : targetAfterScroll.CurveScaleMax.ToString("R"));
                T302Refresh(c, 3000);

                // Single bar track becomes its own MaxSv, and viewport still does not readapt.
                SvLayerData layerA = T299FindLayer(c, "t302-layer-a");
                SvBarData offRaw = T298BarInDoc(c.Doc, "t302-off");
                if (layerA != null && offRaw != null) layerA.Bars.Remove(offRaw);
                T302Refresh(c, 3000);
                PreviewBarSnapshot single = T302Bar(c, "t302-target");
                Check("T302 single bar scale=target MaxSv", single != null && Math.Abs(single.CurveScaleMax - 2) < 1e-9,
                    single == null ? "null" : single.CurveScaleMax.ToString("R"));
                T302Refresh(c, 5000);
                PreviewBarSnapshot single2 = T302Bar(c, "t302-target");
                Check("T302 single bar viewport no readapt",
                    single2 != null && Math.Abs(single2.CurveScaleMax - 2) < 1e-9, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T302RunDetachSource()
        {
            string fixture = T302CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T302Refresh(c, 3000);
                T302CheckCurve(c, "t302-target", 1000, 2000, 5000, 2, 1, 1.75, false, "before detach");
                T301DetachOk(c, "t302-target", 1, "t302 detach");
                T302Refresh(c, 3000);
                T302CheckCurve(c, "t302-target", 1000, 2000, 5000, 2, 1, 1.75, true, "detached same result");
                Check("T302 detached target curve scale still4", T302Bar(c, "t302-target").CurveScaleMax == 4, "");

                Sheet valid = c.Project.FindSheetById("no-such"); // reset below
                valid = null;
                foreach (Sheet s in c.Project.Sheets)
                    if (s != null && s.Name == "T302 Valid") { valid = s; break; }
                Check("T302 valid source found", valid != null, "");
                if (valid != null)
                {
                    valid.Current.Rows.Clear();
                    valid.Current.Base = 1.75; valid.Current.KeepAvg = false;
                    valid.Current.Rows.Add(new NormalRow("1", "3"));
                    T302Refresh(c, 3000);
                    T302CheckCurve(c, "t302-target", 1000, 2000, 5000, 2, 1, 1.75, true, "detached after source change");
                    PreviewBarSnapshot linked = T302Bar(c, "t302-link");
                    Check("T302 linked source curve follows update",
                        linked != null && linked.Curve != null && linked.Curve.Segments.Count == 1
                        && Math.Abs(linked.Curve.Segments[0].Sv - 3) < 1e-9 && !linked.Curve.Detached,
                        linked == null || linked.Curve == null ? "curve null" : "sv=" + linked.Curve.Segments[0].Sv.ToString("R"));
                }

                // Move/resize detached: production ChangeBarTimes; Curve absolute segments follow.
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                string err;
                SvBarEditSession s1 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T302 move ChangeBarTimes", s1.ChangeBarTimes("t302-target", 1500, 5500, out err) && s1.TryCommit(out err), err);
                T302Refresh(c, 3000);
                T302CheckCurve(c, "t302-target", 1500, 2500, 5500, 2, 1, 1.75, true, "moved detached");
                SvBarEditSession s2 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T302 resize ChangeBarTimes", s2.ChangeBarTimes("t302-target", 2000, 4000, out err) && s2.TryCommit(out err), err);
                T302Refresh(c, 3000);
                T302CheckCurve(c, "t302-target", 2000, 2500, 4000, 2, 1, 1.75, true, "resized detached");

                // Source empty/delete does not change detached curve.
                if (valid != null)
                {
                    valid.Current.Rows.Clear();
                    T302Refresh(c, 3000);
                    T302CheckCurve(c, "t302-target", 2000, 2500, 4000, 2, 1, 1.75, true, "source empty detached");
                    c.Project.Sheets.Remove(valid);
                    T302Refresh(c, 3000);
                    T302CheckCurve(c, "t302-target", 2000, 2500, 4000, 2, 1, 1.75, true, "source deleted detached");
                }

                // Save/reopen: curve comes from snapshot even when source is deleted.
                string savePath = Path.Combine(T302FixtureDir(), "curve_save_" + Guid.NewGuid().ToString("N") + ".svproj");
                ProjectFile.Save(c.Project, savePath);
                T297Ctx c2 = T298CreateContext(savePath);
                if (c2 != null)
                {
                    try
                    {
                        T302Refresh(c2, 3000);
                        T302CheckCurve(c2, "t302-target", 2000, 2500, 4000, 2, 1, 1.75, true, "reopen detached");
                        Check("T302 reopen curve detached", T302Bar(c2, "t302-target").Curve.Detached, "");
                    }
                    finally { T298Cleanup(c2, null); }
                }
                File.Delete(savePath);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T302RunDrawHidden()
        {
            string fixture = T302CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T302Refresh(c, 2000);
                PreviewBarSnapshot hidden = T302Bar(c, "t302-hidden");
                Check("CR-108 closed layer retains the curve at half opacity", hidden != null && hidden.Visible
                    && hidden.DrawOpacity == 0.5 && hidden.Curve != null && hidden.TrackScale != null, "");
                CompositeResult composite;
                string error;
                bool excluded = false;
                if (SvCompositeAdapter.TryCompose(c.Project, c.Doc, c.Pv.Chart, out composite, out error))
                    foreach (CompositeSkip skip in composite.Skips)
                        if (skip.LayerId == "t302-layer-hidden" && skip.Reason == CompositeSkipReason.Hidden) excluded = true;
                Check("CR-108 rendered closed layer is excluded from composition", excluded, error);
                if (hidden != null && hidden.Curve != null && hidden.TrackScale != null)
                {
                    SvBarCurveSegment seg = hidden.Curve.Segments[1];
                    Rectangle r = hidden.Rect;
                    int x = r.Left + (int)Math.Round((r.Width - 1) * hidden.TrackScale.MapNormalized(seg.Sv));
                    int y = ((int)Math.Round(c.Pv.YOf(seg.StartMs)) + (int)Math.Round(c.Pv.YOf(seg.EndMs))) / 2;
                    using (Bitmap bmp = T302Bitmap(c))
                    {
                        int fill = bmp.GetPixel(x + Ui.S(5), y).G;
                        int curve = Math.Max(bmp.GetPixel(x - 1, y).G, Math.Max(bmp.GetPixel(x, y).G, bmp.GetPixel(x + 1, y).G));
                        int expected = (int)Math.Round((fill + BeatmapPreview.TempoGreenColor.G) * 0.5);
                        Check("CR-108 closed layer curve pixels use half opacity", Math.Abs(curve - expected) <= 6,
                            "fill=" + fill + " curve=" + curve + " expected=" + expected);
                    }
                }
                Check("T302 visible target curve still present", T302Bar(c, "t302-target").Curve != null, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T302RunTabIsolation()
        {
            string fixture = T302CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T302Refresh(c, 3000);
                T302CheckCurve(c, "t302-target", 1000, 2000, 5000, 2, 1, 1.75, false, "original before duplicate");
                MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (dup != null) dup.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                // Duplicate copy is active; detach it through the production session
                // (tab isolation, not a second UI-menu assertion) and ensure the
                // original doc remains linked.
                BeatmapDoc dupDoc = c.Mf.CurrentBeatmapDoc();
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                Check("T302 duplicate detach provider", provider != null, "");
                if (provider != null && dupDoc != null)
                {
                    SvBarEditSession sess = new SvBarEditSession(c.Project, dupDoc.Id, provider);
                    string err;
                    Check("T302 duplicate detach production session",
                        sess.DetachPreservingCurrentResult("t302-target", out err) && sess.TryCommit(out err), err);
                    Application.DoEvents();
                }
                MethodInfo sw = typeof(MainForm).GetMethod("SwitchBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                if (sw != null) sw.Invoke(c.Mf, new object[] { 0 });
                Application.DoEvents();
                T302Refresh(c, 3000);
                Check("T302 original tab remains linked after duplicate detach",
                    T298BarInDoc(c.Doc, "t302-target") != null && !T298BarInDoc(c.Doc, "t302-target").Detached, "");
                T302CheckCurve(c, "t302-target", 1000, 2000, 5000, 2, 1, 1.75, false, "original tab curve after duplicate detach");
                if (sw != null) sw.Invoke(c.Mf, new object[] { 1 });
                Application.DoEvents();
                T302Refresh(c, 3000);
                PreviewBarSnapshot dupBar = T302Bar(c, "t302-target");
                Check("T302 duplicate tab detached independently", dupBar != null && dupBar.Curve != null && dupBar.Curve.Detached, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T302RunInvalidDetachedSnapshots()
        {
            string fixture = T302CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T302Refresh(c, 3000);
                T301DetachOk(c, "t302-target", 1, "invalid-snapshot setup");
                T302Refresh(c, 3000);
                SvBarData target = T302RawBar(c, "t302-target");
                Check("T302 invalid snapshot setup detached/curve",
                    target != null && target.Detached && T302Bar(c, "t302-target").Curve != null, "");
                if (target == null) return;

                // Valid curve pixel position saved before mutating the snapshot.
                PreviewBarSnapshot validBar = T302Bar(c, "t302-target");
                Rectangle vr = validBar.Rect;
                int vx = vr.Left + (int)Math.Round((vr.Right - 1 - vr.Left) * 2.0 / Math.Max(1e-9, validBar.CurveScaleMax));
                int vy = ((int)Math.Round(c.Pv.YOf(1000)) + (int)Math.Round(c.Pv.YOf(2000))) / 2;

                // Invalid Kind: snapshot.Validate must reject before B's drawing.
                target.Snapshot = new SvDetachedSnapshot(1.75, new SvSegmentData[]
                {
                    new SvSegmentData(1.0, 2.0, (RowKind)999, 0)
                });
                string err; SvBarCurveProjection proj;
                Check("T302 invalid snapshot Kind TryBuild false",
                    !SvBarCurveProjection.TryBuild(c.Project, c.Doc, target, out proj, out err)
                    && proj == null && !string.IsNullOrEmpty(err), err);
                T302Refresh(c, 3000);
                c.Prod.OnPatternTransientLost();
                T302Refresh(c, 3000);
                Check("T302 invalid snapshot Kind no Curve/draw",
                    T302Bar(c, "t302-target").Curve == null, "");
                using (Bitmap bmp = T302Bitmap(c))
                    Check("T302 invalid snapshot Kind no accent pixel",
                        !T302HasAccentNear(bmp, vx, vy, 3), "x=" + vx + " y=" + vy);

                // Invalid BaseSpeed.
                target.Snapshot = new SvDetachedSnapshot(0.0, new SvSegmentData[] { new SvSegmentData(1.0, 2.0) });
                Check("T302 invalid snapshot Base TryBuild false",
                    !SvBarCurveProjection.TryBuild(c.Project, c.Doc, target, out proj, out err)
                    && proj == null && !string.IsNullOrEmpty(err), err);
                T302Refresh(c, 3000);
                Check("T302 invalid snapshot Base no Curve", T302Bar(c, "t302-target").Curve == null, "");

                // Sum ratio != 1.
                target.Snapshot = new SvDetachedSnapshot(1.75, new SvSegmentData[]
                {
                    new SvSegmentData(0.25, 2.0), new SvSegmentData(0.50, 1.0)
                });
                Check("T302 invalid snapshot sum TryBuild false",
                    !SvBarCurveProjection.TryBuild(c.Project, c.Doc, target, out proj, out err)
                    && proj == null && !string.IsNullOrEmpty(err), err);
                T302Refresh(c, 3000);
                Check("T302 invalid snapshot sum no Curve", T302Bar(c, "t302-target").Curve == null, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static int T302CountRowColor(Bitmap bmp, int y, int x0, int x1, Color color, int tol)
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

        static void T302RunBaseDrawActual()
        {
            string fixture = T302CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                string sample = File.ReadAllText(T308SamplePath());
                OsuChart chart = OsuChart.Parse(T308WithTiming(sample, new string[]
                {
                    "0,500,4,2,0,70,1,0",
                    "1000,-100,4,2,0,70,0,0",
                    "2000,-50,4,2,0,70,0,0",
                    "4000,-25,4,2,0,70,0,0"
                }));
                c.Pv.SetChart(chart);
                T302Refresh(c, 2500);
                IList<MainFormPatternPainter.BaseCurveTestSegment> segs = c.Prod.BaseCurveSegmentsForTest;
                Check("T312 base curve segments present", segs != null && segs.Count >= 3, "");
                int transition = -1;
                for (int i = 1; i + 1 < segs.Count; i++)
                {
                    if (segs[i].YEnd == segs[i].YStart) continue;
                    if (segs[i].YEnd == segs[i - 1].YStart) continue;
                    int d0 = segs[i].X - segs[i - 1].X;
                    int d1 = segs[i + 1].X - segs[i].X;
                    if (d0 == 0 || d1 == 0 || Math.Sign(d0) != Math.Sign(d1)) continue;
                    transition = i;
                    break;
                }
                if (transition < 0)
                {
                    for (int i = 1; i < segs.Count; i++)
                    {
                        if (segs[i].YEnd == segs[i].YStart) continue;
                        if (segs[i].YEnd == segs[i - 1].YStart) continue;
                        transition = i;
                    }
                }
                Check("T312 base curve transition index", transition > 0, "");
                if (transition > 0)
                {
                    MainFormPatternPainter.BaseCurveTestSegment a = segs[transition - 1];
                    MainFormPatternPainter.BaseCurveTestSegment b = segs[transition];
                    using (Bitmap bmp = T302Bitmap(c))
                    {
                        int x0 = Math.Min(a.X, b.X) + 2;
                        int x1 = Math.Max(a.X, b.X) - 2;
                        int h = T302CountRowColor(bmp, b.HorizontalY, x0, x1, BeatmapPreview.TempoGreenColor, 18);
                        int wrong = T302CountRowColor(bmp, b.YEnd, x0, x1, BeatmapPreview.TempoGreenColor, 18);
                        Check("T312 base step horizontal at StartMs Y", b.HorizontalY == b.YStart
                            && b.YStart == (int)Math.Round(c.Pv.YOf(b.StartMs))
                            && h > 0, "h=" + h + " start=" + b.StartMs + " hor=" + b.HorizontalY);
                        Check("T312 base no wrong horizontal at next End Y", wrong <= 2,
                            "wrong=" + wrong + " end=" + b.EndMs + " y=" + b.YEnd);
                    }
                    T302Refresh(c, 8000);
                    segs = c.Prod.BaseCurveSegmentsForTest;
                    bool scrolled = true;
                    for (int i = 0; i < segs.Count; i++)
                    {
                        if (segs[i].YStart != (int)Math.Round(c.Pv.YOf(segs[i].StartMs))
                            || segs[i].YEnd != (int)Math.Round(c.Pv.YOf(segs[i].EndMs))
                            || segs[i].HorizontalY != segs[i].YStart) scrolled = false;
                    }
                    Check("T312 base step scroll Y/scale", scrolled, "");
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void RunSection_78()
        {
            Console.WriteLine("---- 78. T302 bar internal curve ----");
            T302RunGeometry();
            T302RunBaseDrawActual();
            T302RunDetachSource();
            T302RunTabIsolation();
            T302RunDrawHidden();
            T302RunInvalidDetachedSnapshots();
        }
    }
}
