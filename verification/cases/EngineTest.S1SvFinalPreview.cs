using System;
using System.Collections.Generic;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // S1.3-01 C：最终合成 runtime + 生产 BeatmapPreview 绿列/状态/像素回归。
        static string T307FixtureDir()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "t307_visual");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }

        static string T307CreateCr057Fixture()
        {
            string baseFixture = T303CreateFixture();
            if (baseFixture == null) return null;
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0) return null;
            Sheet lower = SnapshotSheet("T307 Lower");
            PatternTable lt = NormalTable("数据表 1", "0.25", "3", "0.75", "0.75");
            lt.Base = 1.5; lt.KeepAvg = false; lower.Tables.Add(lt);
            Sheet upper = SnapshotSheet("T307 Upper");
            PatternTable ut = NormalTable("数据表 1", "0.25", "4", "0.75", "1");
            ut.Base = 1.2; ut.KeepAvg = false; upper.Tables.Add(ut);
            p.Sheets.Clear(); p.Sheets.Add(lower); p.Sheets.Add(upper);
            SvLayerData b = new SvLayerData("t307-b", "B", 0, true, SvRuleKind.KeepBase);
            b.Bars.Add(new SvBarData("t307-lower", b.Id, lower.Id, 200, 400) { RuleOverride = SvRuleKind.KeepBase });
            SvLayerData cLayer = new SvLayerData("t307-c", "C", 1, true, SvRuleKind.KeepBase);
            cLayer.Bars.Add(new SvBarData("t307-upper", cLayer.Id, upper.Id, 300, 600) { RuleOverride = SvRuleKind.Restore });
            p.Beatmaps[0].SvLayers.Clear();
            p.Beatmaps[0].SvLayers.Add(b); p.Beatmaps[0].SvLayers.Add(cLayer);
            p.Dirty = false;
            string path = System.IO.Path.Combine(T307FixtureDir(), "cr057_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            return path;
        }

        static CompositeEvent T307Evt(double time, double sv, int order, string layer, CompositeEventKind kind)
        {
            CompositeEvent e = new CompositeEvent();
            e.TimeMs = time; e.Sv = sv; e.Order = order; e.LayerId = layer ?? "";
            e.Kind = kind; e.IsLine = true; e.SourceIdentity = "t307:" + layer + ":" + time;
            return e;
        }

        static CompositeResult T307MakeResult(params CompositeEvent[] effective)
        {
            List<CompositeEvent> list = new List<CompositeEvent>(effective);
            return new CompositeResult(new List<CompositeEvent>(list), list,
                new List<CompositeEvent>(), new List<CompositeSkip>());
        }

        static string T307VisibleSummary(SvFinalVisibleProjection p)
        {
            if (p == null) return "null";
            List<string> parts = new List<string>();
            for (int i = 0; i < p.Events.Count; i++)
            {
                SvFinalVisibleEvent e = p.Events[i];
                parts.Add(C81F(e.TimeMs) + ":" + C81F(e.Sv) + "["
                    + (e.IsSynthetic ? "syn" : "act")
                    + (e.IsWindowStart ? "/s" : "") + (e.IsWindowEnd ? "/e" : "") + "]");
            }
            return string.Join(";", parts.ToArray());
        }

        static CompositeResult T307RuntimeBuild(T297Ctx c, string label)
        {
            string err;
            CompositeResult r;
            SvFinalCompositeRuntime rt = new SvFinalCompositeRuntime();
            bool ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out r, out err);
            Check("T307 runtime build " + label, ok && r != null, err);
            return r;
        }

        static void T307CheckRuntimeCache()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvFinalCompositeRuntime rt = new SvFinalCompositeRuntime();
                CompositeResult r1, r2; string err;
                bool ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out r1, out err);
                Check("T307 runtime first success", ok && r1 != null && rt.HasCachedResult
                    && rt.LastBuildSucceeded && rt.CompositionBuildCount == 1
                    && rt.LastBuildMs >= 0 && rt.LastError == "", err);
                Check("T307 runtime result type/effective", r1 != null && r1.GetType() == typeof(CompositeResult)
                    && r1.EffectiveEvents != null && r1.EffectiveEvents.Count > 0, "");
                ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out r2, out err);
                Check("T307 runtime cache same object/no rebuild", ok && object.ReferenceEquals(r1, r2)
                    && rt.CompositionBuildCount == 1, "");
                // Repeated paint/scroll/zoom must not call adapter or rebuild.
                Paint(c.Pv);
                SvFinalCompositeRuntime paintRuntime = Field(c.Pv, "_svFinalRuntime", BindingFlags.Instance | BindingFlags.NonPublic) as SvFinalCompositeRuntime;
                OsuSvProjection.ViewCache paintBase = Field(c.Prod, "_baseViewCache", BindingFlags.Instance | BindingFlags.NonPublic) as OsuSvProjection.ViewCache;
                int visibleBuilds = paintRuntime == null ? -1 : paintRuntime.VisibleIndexBuildCount;
                int baseBuilds = paintBase == null ? -1 : paintBase.BuildCount;
                c.Pv.ScrollToTime(2500);
                c.Pv.PreviewSpanMs = 4000;
                Paint(c.Pv);
                c.Pv.Play();
                Application.DoEvents();
                c.Pv.Pause();
                Application.DoEvents();
                Paint(c.Pv);
                Check("T307 runtime paint/scroll/zoom/play no rebuild", rt.CompositionBuildCount == 1
                    && rt.HasCachedResult, "count=" + rt.CompositionBuildCount);
                Check("P1 production paint/scroll/zoom reuses base and final indexes",
                    visibleBuilds > 0 && baseBuilds > 0 && paintRuntime.VisibleIndexBuildCount == visibleBuilds
                    && paintBase.BuildCount == baseBuilds, "base=" + baseBuilds + " final=" + visibleBuilds);
                c.Pv.SetChart(c.Pv.Chart);
                Paint(c.Pv);
                Check("P1 production SetChart same reference rebuilds base generation",
                    paintBase != null && paintBase.BuildCount == baseBuilds + 1, "");
                rt.Invalidate();
                Check("T307 runtime invalidate clears cache", !rt.HasCachedResult, "");
                CompositeResult r3; ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out r3, out err);
                Check("T307 runtime invalidate rebuild", ok && r3 != null && !object.ReferenceEquals(r1, r3)
                    && rt.CompositionBuildCount == 2, err);

                // List-reference change forces rebuild (in-place edits require explicit Invalidate).
                c.Doc.SvLayers = new List<SvLayerData>(c.Doc.SvLayers);
                CompositeResult r4; ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out r4, out err);
                Check("T307 runtime layers list ref rebuild", ok && rt.CompositionBuildCount == 3, err);

                // Failure clears old cache/result; no old result retained.
                c.Doc.SvUnsupported = true;
                int buildsBeforeFail = rt.CompositionBuildCount;
                CompositeResult rf; string ferr;
                ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out rf, out ferr);
                Check("T307 runtime unsupported failure clears old", !ok && rf == null && !rt.HasCachedResult
                    && !rt.LastBuildSucceeded && !string.IsNullOrEmpty(rt.LastError)
                    && rt.CompositionBuildCount == buildsBeforeFail, "");
                c.Doc.SvUnsupported = false;
                CompositeResult rr; ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out rr, out err);
                Check("T307 runtime recovers after failure", ok && rr != null && rt.LastError == ""
                    && rt.LastBuildSucceeded && rt.HasCachedResult, err);
                CompositeResult nullResult; string nullErr;
                Check("T307 runtime null chart failure", !rt.TryGet(c.Project, c.Doc, null, out nullResult, out nullErr)
                    && nullResult == null && !string.IsNullOrEmpty(nullErr), nullErr);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T307CheckVisibleProjection()
        {
            CompositeResult r = T307MakeResult(
                T307Evt(0, 1, 1, "base", CompositeEventKind.Initial),
                T307Evt(100, 2, 2, "L", CompositeEventKind.BarStart),
                T307Evt(200, 0.5, 3, "L", CompositeEventKind.BarSegment));
            SvFinalVisibleProjection p; string err;
            Check("T307 visible carry before", SvFinalCompositeRuntime.TryBuildVisible(r, 50, 150, out p, out err)
                && T307VisibleSummary(p) == "50:1[syn/s];100:2[act];150:2[syn/e]", err + " got=" + T307VisibleSummary(p));
            Check("T307 visible start/end actual", SvFinalCompositeRuntime.TryBuildVisible(r, 100, 200, out p, out err)
                && T307VisibleSummary(p) == "100:2[act/s];200:0.5[act/e]", err + " got=" + T307VisibleSummary(p));
            Check("T307 visible decimal/boundaries", SvFinalCompositeRuntime.TryBuildVisible(r, 100.25, 199.75, out p, out err)
                && T307VisibleSummary(p) == "100.25:2[syn/s];199.75:2[syn/e]", err + " got=" + T307VisibleSummary(p));
            Check("T307 visible clip interior/end", SvFinalCompositeRuntime.TryBuildVisible(r, 90, 200, out p, out err)
                && T307VisibleSummary(p) == "90:1[syn/s];100:2[act];200:0.5[act/e]", err + " got=" + T307VisibleSummary(p));

            // Same-time defensive pick: last Order wins.
            CompositeResult same = T307MakeResult(
                T307Evt(100, 2, 1, "L", CompositeEventKind.BarStart),
                T307Evt(100, 0.25, 2, "L", CompositeEventKind.BarSegment));
            Check("T307 visible same-time last order", SvFinalCompositeRuntime.TryBuildVisible(same, 50, 150, out p, out err)
                && T307VisibleSummary(p) == "50:1[syn/s];100:0.25[act];150:0.25[syn/e]", err + " got=" + T307VisibleSummary(p));
            Check("T307 visible invalid window", !SvFinalCompositeRuntime.TryBuildVisible(r, 100, 100, out p, out err)
                && p == null && !string.IsNullOrEmpty(err), "");
            Check("T307 visible null result", !SvFinalCompositeRuntime.TryBuildVisible(null, 0, 1, out p, out err)
                && p == null && !string.IsNullOrEmpty(err), "");
        }

        static Rectangle T307GreenRect(T297Ctx c) { return c.Pv.GreenColumnRect; }

        static bool UsesGpuPreviewLayout(BeatmapPreview preview)
        {
            return (bool)Field(preview, "_gpuLayoutActive", BindingFlags.Instance | BindingFlags.NonPublic);
        }

        static SvFinalVisibleProjection T307BProjection(T297Ctx c, out Rectangle rc)
        {
            rc = T307GreenRect(c);
            CompositeResult r = c.Pv.LastSvFinalResult;
            if (r == null || rc.Width < 2 || rc.Height < 2) return null;
            double from = Math.Min(c.Pv.TimeAtY(rc.Bottom), c.Pv.TimeAtY(rc.Top));
            double to = Math.Max(c.Pv.TimeAtY(rc.Bottom), c.Pv.TimeAtY(rc.Top));
            SvFinalVisibleProjection p; string err;
            if (!SvFinalCompositeRuntime.TryBuildVisible(r, from, to, out p, out err)) return null;
            return p;
        }

        static bool T307InsideAny(int x, int y, Rectangle[] regions)
        {
            for (int i = 0; i < regions.Length; i++)
                if (regions[i].Contains(x, y)) return true;
            return false;
        }

        static int T307DiffRegion(Bitmap a, Bitmap b, Rectangle r)
        {
            int diff = 0;
            int left = Math.Max(0, Math.Min(Math.Max(0, r.Left), Math.Min(a.Width, b.Width)));
            int top = Math.Max(0, Math.Min(Math.Max(0, r.Top), Math.Min(a.Height, b.Height)));
            int right = Math.Min(Math.Min(a.Width, b.Width), Math.Max(0, r.Right));
            int bottom = Math.Min(Math.Min(a.Height, b.Height), Math.Max(0, r.Bottom));
            for (int y = top; y < bottom; y++)
                for (int x = left; x < right; x++)
                {
                    Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
                    if (Math.Abs(ca.R - cb.R) > 3 || Math.Abs(ca.G - cb.G) > 3 || Math.Abs(ca.B - cb.B) > 3) diff++;
                }
            return diff;
        }

        static int T307CountGreenOutside(Bitmap bmp, Rectangle green, Color color, int tol)
        {
            int n = 0;
            for (int y = 0; y < bmp.Height; y++)
                for (int x = 0; x < bmp.Width; x++)
                {
                    if (green.Contains(x, y)) continue;
                    Color p = bmp.GetPixel(x, y);
                    if (Math.Abs(p.R - color.R) <= tol && Math.Abs(p.G - color.G) <= tol
                        && Math.Abs(p.B - color.B) <= tol) n++;
                }
            return n;
        }

        static int T307DiffOutside(Bitmap a, Bitmap b, params Rectangle[] regions)
        {
            int diff = 0;
            int w = Math.Min(a.Width, b.Width), h = Math.Min(a.Height, b.Height);
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    if (T307InsideAny(x, y, regions)) continue;
                    Color ca = a.GetPixel(x, y), cb = b.GetPixel(x, y);
                    if (Math.Abs(ca.R - cb.R) > 3 || Math.Abs(ca.G - cb.G) > 3 || Math.Abs(ca.B - cb.B) > 3) diff++;
                }
            return diff;
        }

        static void T307CheckOverviewMarkers(Bitmap success, Bitmap failed, Rectangle progress,
            CompositeResult output, BeatmapPreview preview)
        {
            var expectedRows = new HashSet<int>();
            foreach (CompositeEvent item in output.WithPreviewRedResets(preview.Chart).EffectiveEvents)
            {
                if (!item.IsLine) continue;
                double fraction = Math.Max(0, Math.Min(1, item.TimeMs / preview.TimelineEndMs));
                expectedRows.Add(progress.Bottom - 1 - (int)Math.Round(fraction * (progress.Height - 1)));
            }

            var changedRows = new HashSet<int>();
            int otherChanges = 0;
            int staleGreen = 0;
            Rectangle pixels = Rectangle.Intersect(progress, new Rectangle(Point.Empty, success.Size));
            for (int y = pixels.Top; y < pixels.Bottom; y++)
                for (int x = pixels.Left; x < pixels.Right; x++)
                {
                    Color before = success.GetPixel(x, y), after = failed.GetPixel(x, y);
                    if (after.G - after.R > 35 && after.G - after.B > 35) staleGreen++;
                    if (Math.Abs(before.R - after.R) <= 3 && Math.Abs(before.G - after.G) <= 3
                        && Math.Abs(before.B - after.B) <= 3) continue;
                    // GDI antialiasing may affect the pixel next to a marker's center row.
                    if (x > progress.Left && x < progress.Right - 1 && before.G - before.R > after.G - after.R + 3
                        && (expectedRows.Contains(y) || expectedRows.Contains(y - 1) || expectedRows.Contains(y + 1)))
                        changedRows.Add(y);
                    else otherChanges++;
                }

            // The overview viewport outline is painted over the markers.
            Rectangle viewport = (Rectangle)typeof(BeatmapPreview).GetMethod("CalcProgressViewportRect",
                BindingFlags.Instance | BindingFlags.NonPublic).Invoke(preview, null);
            float outlineRadius = BeatmapPreview.GridLineWidth(true) / 2;
            var missingRows = new List<int>();
            int visibleRows = 0;
            foreach (int y in expectedRows)
            {
                if (!viewport.IsEmpty && (Math.Abs(y - viewport.Top) <= outlineRadius
                    || Math.Abs(y - (viewport.Bottom - 1)) <= outlineRadius)) continue;
                visibleRows++;
                if (changedRows.Contains(y) || changedRows.Contains(y - 1) || changedRows.Contains(y + 1)) continue;
                missingRows.Add(y);
            }
            Check("T307 overview clears output SV markers and preserves BPM and other pixels",
                !preview.DistanceMode && visibleRows > 0 && missingRows.Count == 0
                && otherChanges == 0 && staleGreen == 0, "expected=" + string.Join(",", expectedRows)
                + " visible=" + visibleRows + " changed=" + string.Join(",", changedRows)
                + " missing=" + string.Join(",", missingRows)
                + " viewport=" + viewport + " other pixels=" + otherChanges + " stale green pixels=" + staleGreen);
        }

        static void T307CheckPreviewPixelsAndLayout()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                Rectangle green = T307GreenRect(c), red = c.Pv.RedColumnRect;
                Rectangle tempo = c.Pv.TempoRect, stage = c.Pv.StageRect, progress = c.Pv.ProgressRect;
                int w = green.Width;
                Check("T307 preview green column geometry", green.Width > 0 && green.Height > 0
                    && red.Right == green.Left && red.Width == green.Width
                    && tempo.Left == red.Left && tempo.Right == green.Right
                    && tempo.Width == 2 * w, "green=" + green + " red=" + red + " tempo=" + tempo);
                bool gpuLayout = UsesGpuPreviewLayout(c.Pv);
                float scale = c.Pv.PreviewLayoutPixel(1f);
                int designWidth = gpuLayout ? (int)Math.Round(w / (double)scale) : w;
                int halfWidth = Math.Max(1, (int)Math.Round(designWidth * 0.5));
                int gap = gpuLayout ? Math.Max(1, c.Pv.PreviewLayoutPixel(halfWidth)) : halfWidth;
                Check("T307 preview W/W2/areas/judge", stage.Width == 4 * w
                    && stage.Left == tempo.Right + gap
                    && tempo.Left == progress.Right + gap
                    && c.Pv.JudgeY == stage.Top + (int)Math.Round(stage.Height * (1.0 - BeatmapPreview.JudgeBottomRatio))
                    && progress.Left == c.Pv.HeaderRect.Left, "gap=" + gap + " stage=" + stage + " tempo=" + tempo
                    + " progress=" + progress + " header=" + c.Pv.HeaderRect + " judge=" + c.Pv.JudgeY
                    + " gpu layout=" + gpuLayout + " scale=" + scale);
                Check("T307 preview chart bound", c.Pv.LastSvFinalResult != null
                    && c.Pv.LastSvFinalError == "" && !c.Pv.SvFinalShowsFailureStatus
                    && c.Pv.SvFinalStatusText == "" && c.Pv.SvFinalHasCachedResult, "");
                Rectangle rc;
                SvFinalVisibleProjection p = T307BProjection(c, out rc);
                Check("T307 preview visible projection", p != null && p.Events.Count >= 2, "");
                if (p != null)
                {
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int greenCount = T303CountColor(bmp, green, BeatmapPreview.TempoGreenColor, 35);
                        Check("T307 preview green drawn", greenCount > 0, "green=" + greenCount);
                        int checkedPoints = 0;
                        for (int i = 0; i < p.Events.Count && checkedPoints < 8; i++)
                        {
                            SvFinalVisibleEvent e = p.Events[i];
                            int x = c.Pv.OutputSvXForDisplay(e.Sv);
                            int y = (int)Math.Round((double)c.Pv.YOf(e.TimeMs));
                            if (!green.Contains(x, y) || y < green.Top + Ui.S(32)) continue;
                            Check("T307 preview green x/y event " + i,
                                T303HasColorNear(bmp, x, y, 4, BeatmapPreview.TempoGreenColor, 45),
                                "t=" + e.TimeMs.ToString("R") + " sv=" + e.Sv.ToString("R") + " x=" + x + " y=" + y);
                            checkedPoints++;
                        }
                        Check("T307 preview green endpoints sampled", checkedPoints >= 2, "points=" + checkedPoints);
                    }
                }

                // Success bitmap for failure/no-old/no-pollution comparison.
                Bitmap success = T303Bitmap(c);
                CompositeResult output = c.Pv.LastSvFinalResult;
                int oldGreen = T303CountColor(success, green, BeatmapPreview.TempoGreenColor, 35);
                int openForms = Application.OpenForms.Count;
                c.Doc.SvUnsupported = true;
                T303Refresh(c, 3000);
                using (Bitmap failed = T303Bitmap(c))
                {
                    Check("T307 failure status accessors", c.Pv.LastSvFinalResult == null
                        && !string.IsNullOrEmpty(c.Pv.LastSvFinalError)
                        && c.Pv.SvFinalShowsFailureStatus && c.Pv.SvFinalStatusText == "合成失败", c.Pv.LastSvFinalError);
                    Check("T307 failure no old green", oldGreen > 0
                        && T303CountColor(failed, green, BeatmapPreview.TempoGreenColor, 35) == 0, "old=" + oldGreen);
                    Check("T307 failure lightweight text", T303CountColor(failed, green,
                        BeatmapPreview.PatternMutedTextColor, 45) > 0, "");
                    int successGreenOutside = T307CountGreenOutside(success, green, BeatmapPreview.TempoGreenColor, 35);
                    int failedGreenOutside = T307CountGreenOutside(failed, green, BeatmapPreview.TempoGreenColor, 35);
                    int finalLeakRed = T303CountColor(success, c.Pv.RedColumnRect, BeatmapPreview.TempoGreenColor, 35);
                    int diffRed = T307DiffRegion(success, failed, c.Pv.RedColumnRect);
                    int diffStage = T307DiffRegion(success, failed, c.Pv.StageRect);
                    int diffHeader = T307DiffRegion(success, failed, c.Pv.HeaderRect);
                    Check("T307 final draw preserves BPM column pixels", diffRed == 0, "red=" + diffRed);
                    if (output != null) T307CheckOverviewMarkers(success, failed, progress, output, c.Pv);
                    Check("T307 final draw no note/grid/header pollution", diffStage == 0 && diffHeader == 0,
                        "stage=" + diffStage + " header=" + diffHeader);
                    // CTempoGreen also exists in the host osu/base track; only the B tempo columns
                    // belong to final draw. Final must not leak into red column and failure must
                    // not leave old line in green column (checked above).
                    Check("T307 final draw clip/no green leak into red column", finalLeakRed == 0,
                        "redLeak=" + finalLeakRed + " hostGreenSuccess=" + successGreenOutside
                        + " hostGreenFailed=" + failedGreenOutside);
                    Check("T307 failure no modal form", Application.OpenForms.Count == openForms, "");
                }
                c.Doc.SvUnsupported = false;
                T303Refresh(c, 3000);
                Check("T307 recovery clears status", c.Pv.LastSvFinalResult != null
                    && c.Pv.LastSvFinalError == "" && !c.Pv.SvFinalShowsFailureStatus, "");

                // Structural failure: visible bar Start>=End. Old green must be removed.
                SvBarData bar = T298BarInDoc(c.Doc, "t303-target");
                if (bar != null)
                {
                    double oldEnd = bar.EndMs;
                    bar.EndMs = bar.StartMs;
                    T303Refresh(c, 3000);
                    using (Bitmap failed = T303Bitmap(c))
                        Check("T307 structural failure no old green/status",
                            c.Pv.LastSvFinalResult == null && c.Pv.SvFinalShowsFailureStatus
                            && T303CountColor(failed, green, BeatmapPreview.TempoGreenColor, 35) == 0, "");
                    bar.EndMs = oldEnd;
                    T303Refresh(c, 3000);
                    Check("T307 structural recovery", c.Pv.LastSvFinalResult != null
                        && !c.Pv.SvFinalShowsFailureStatus, c.Pv.LastSvFinalError);
                }
                success.Dispose();
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T307CheckCr057AndRules()
        {
            string fixture = T307CreateCr057Fixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                CompositeResult r = c.Pv.LastSvFinalResult;
                Check("T307 CR-057 bound result", r != null && r.EffectiveEvents != null, c.Pv.LastSvFinalError);
                if (r != null)
                {
                    double at600 = T307EffectiveValueAt(r, 600);
                    Check("T307 CR-057 upper restore lower state 1.5", Math.Abs(at600 - 1.5) < 1e-9,
                        "at600=" + at600.ToString("R"));
                    bool order = false;
                    for (int i = 1; i < r.EffectiveEvents.Count; i++)
                        if (r.EffectiveEvents[i - 1].LayerId == "t307-b"
                            && r.EffectiveEvents[i].LayerId == "t307-c") order = true;
                    Check("T307 multi-layer order B then C", order, "");
                }
                Rectangle rc;
                c.Pv.ScrollToTime(600);
                Paint(c.Pv);
                SvFinalVisibleProjection p = T307BProjection(c, out rc);
                if (p != null)
                {
                    using (Bitmap bmp = T303Bitmap(c))
                    {
                        int x = c.Pv.OutputSvXForDisplay(1.5);
                        int y = (int)Math.Round((double)c.Pv.YOf(600));
                        bool found = T303HasColorNear(bmp, x, y, 4, BeatmapPreview.TempoGreenColor, 45);
                        int rowGreen = T303CountColor(bmp, new Rectangle(rc.Left, Math.Max(0, y - 4), rc.Width,
                            Math.Min(bmp.Height - Math.Max(0, y - 4), 9)), BeatmapPreview.TempoGreenColor, 45);
                        Check("T307 CR-057 green 600 x=1.5", rc.Contains(x, y) && found,
                            "x=" + x + " y=" + y + " rc=" + rc + " greenRow=" + rowGreen);
                    }
                }

                // Change C rule through the production rule transaction; B refresh must update final.
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                SvBarEditSession session = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                bool changed; string err;
                Check("T307 rule transaction exists", session.TryChangeBarRule("t307-upper", SvRuleKind.KeepBase, out changed, out err)
                    && changed && session.TryCommit(out err), err);
                T303Refresh(c, 3000);
                CompositeResult r2 = c.Pv.LastSvFinalResult;
                Check("T307 rule② final at600=1.2", r2 != null && Math.Abs(T307EffectiveValueAt(r2, 600) - 1.2) < 1e-9, "");
                SvBarEditSession session3 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                Check("T307 rule merge transaction", session3.TryChangeBarRule("t307-upper", SvRuleKind.Merge, out changed, out err)
                    && changed && session3.TryCommit(out err), err);
                T303Refresh(c, 3000);
                CompositeResult r3 = c.Pv.LastSvFinalResult;
                Check("T307 rule③ final at600=1.2/lower retained", r3 != null
                    && Math.Abs(T307EffectiveValueAt(r3, 600) - 1.2) < 1e-9, "");
                Check("T307 rule changes increased build count", c.Pv.SvFinalCompositionBuildCount >= 3, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static double T307EffectiveValueAt(CompositeResult r, double time)
        {
            if (r == null || r.EffectiveEvents == null) return double.NaN;
            double v = 1.0;
            for (int i = 0; i < r.EffectiveEvents.Count; i++)
                if (r.EffectiveEvents[i].TimeMs <= time + 1e-9) v = r.EffectiveEvents[i].Sv;
            return v;
        }

        static string T307Sig(CompositeResult r)
        {
            return r == null ? "null" : C81EffValues(r.EffectiveEvents);
        }

        static Sheet T307SheetById(Doc p, string id)
        {
            if (p == null || p.Sheets == null) return null;
            for (int i = 0; i < p.Sheets.Count; i++)
                if (p.Sheets[i] != null && p.Sheets[i].Id == id) return p.Sheets[i];
            return null;
        }

        static void T307CheckMutations()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                int b0 = c.Pv.SvFinalCompositionBuildCount;
                string sig0 = T307Sig(c.Pv.LastSvFinalResult);
                // Layer visibility: hide/show forces one rebuild per refresh, no paint rebuild.
                T299ClickHeader(c, "t303-layer-a");
                T303Refresh(c, 3000);
                int b1 = c.Pv.SvFinalCompositionBuildCount;
                string sigHidden = T307Sig(c.Pv.LastSvFinalResult);
                Check("T307 layer hide refresh rebuild", b1 > b0 && sigHidden != sig0,
                    "b=" + b0 + "->" + b1);
                int paintBuild = b1;
                Paint(c.Pv); c.Pv.ScrollToTime(1200); Paint(c.Pv);
                Check("T307 layer paint/scroll no extra build", c.Pv.SvFinalCompositionBuildCount == paintBuild, "");
                T299ClickHeader(c, "t303-layer-a");
                T303Refresh(c, 3000);
                Check("T307 layer restore result", c.Pv.LastSvFinalResult != null
                    && T307Sig(c.Pv.LastSvFinalResult) == sig0, "");

                // Bar edit + undo: builds once per refresh; undo restores effective sequence.
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                SvBarEditSession edit = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                string err;
                bool editOk = edit.ChangeBarTimes("t303-target", 1500, 5500, out err) && edit.TryCommit(out err);
                T303Refresh(c, 3000);
                Check("T307 bar edit rebuild/result change", editOk && c.Pv.LastSvFinalResult != null
                    && T307Sig(c.Pv.LastSvFinalResult) != sig0, err);
                T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                T303Refresh(c, 3000);
                Check("T307 bar edit undo restores composite", c.Pv.LastSvFinalResult != null
                    && T307Sig(c.Pv.LastSvFinalResult) == sig0, "");

                // Source empty -> target bar skip; restore source -> composite returns.
                SvBarData targetBar = T298BarInDoc(c.Doc, "t303-target");
                Sheet targetSource = targetBar == null ? null : T307SheetById(c.Project, targetBar.SourceSheetId);
                Check("T307 source fixture", targetBar != null && targetSource != null, "");
                if (targetBar != null && targetSource != null)
                {
                    List<TableRow> rows = new List<TableRow>();
                    foreach (TableRow row in targetSource.Current.Rows) rows.Add(row);
                    int bEmpty = c.Pv.SvFinalCompositionBuildCount;
                    targetSource.Current.Rows.Clear();
                    T303Refresh(c, 3000);
                    CompositeResult rEmpty = c.Pv.LastSvFinalResult;
                    Check("T307 source empty refresh/skip", c.Pv.SvFinalCompositionBuildCount > bEmpty
                        && rEmpty != null && C81FindSkip(rEmpty, "t303-layer-a", "t303-target") != null, "");
                    for (int i = 0; i < rows.Count; i++) targetSource.Current.Rows.Add(rows[i]);
                    T303Refresh(c, 3000);
                    Check("T307 source restore returns composite", c.Pv.LastSvFinalResult != null
                        && T307Sig(c.Pv.LastSvFinalResult) == sig0, "");
                }

                // Chart reference switch forces rebuild through B setter.
                OsuChart other = OsuChart.Load(SampleChartPath);
                int bChart = c.Pv.SvFinalCompositionBuildCount;
                if (other != null)
                {
                    c.Pv.SetChart(other);
                    T303Refresh(c, 3000);
                    Check("T307 chart switch refresh", c.Pv.SvFinalCompositionBuildCount > bChart
                        && c.Pv.LastSvFinalResult != null, "");
                }

                // Reload fixture into a fresh context: real reload path binds/rebuilds and
                // yields the same final sequence (no dependence on old preview cache).
                T297Ctx reload = T298CreateContext(fixture);
                if (reload != null)
                {
                    try
                    {
                        T303Refresh(reload, 3000);
                        Check("T307 reload final preview", reload.Pv.LastSvFinalResult != null
                            && T307Sig(reload.Pv.LastSvFinalResult) == sig0, "");
                    }
                    finally { T298Cleanup(reload, null); }
                }

                // Missing/Empty actual skips from T304 fixture.
                T303Refresh(c, 3000);
                CompositeResult rm = c.Pv.LastSvFinalResult;
                Check("T307 missing/empty actual skip", rm != null && rm.Skips != null
                    && C81FindSkip(rm, "t303-layer-bad", "t303-empty") != null
                    && C81FindSkip(rm, "t303-layer-a", "t303-invalid") != null, "");

                // Detach then mutate original source: detached final stays usable.
                T297Ctx dc = T298CreateContext(fixture);
                if (dc != null)
                {
                    try
                    {
                        T303Refresh(dc, 3000);
                        bool selected;
                        ContextMenuStrip dm = T301OpenMenu(dc, "t303-target", out selected);
                        ToolStripMenuItem det = T301FindDetach(dm);
                        bool detached = det != null && T301ClickMenu(dm, det);
                        T303Refresh(dc, 3000);
                        Check("T307 detach production menu", detached
                            && T298BarInDoc(dc.Doc, "t303-target") != null
                            && T298BarInDoc(dc.Doc, "t303-target").Detached
                            && dc.Pv.LastSvFinalResult != null, "");
                        string detSig = T307Sig(dc.Pv.LastSvFinalResult);
                        SvBarData db = T298BarInDoc(dc.Doc, "t303-target");
                        Sheet ds = db == null ? null : T307SheetById(dc.Project, db.SourceSheetId);
                        if (ds != null)
                        {
                            List<TableRow> rows = new List<TableRow>();
                            foreach (TableRow row in ds.Current.Rows) rows.Add(row);
                            ds.Current.Rows.Clear();
                            T303Refresh(dc, 3000);
                            Check("T307 detached survives source empty", dc.Pv.LastSvFinalResult != null
                                && T307Sig(dc.Pv.LastSvFinalResult) == detSig, "");
                            for (int i = 0; i < rows.Count; i++) ds.Current.Rows.Add(rows[i]);
                        }
                    }
                    finally { T298Cleanup(dc, null); }
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T307CheckPerformance()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                SvFinalCompositeRuntime rt = new SvFinalCompositeRuntime();
                CompositeResult r; string err;
                bool ok = rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out r, out err);
                double cold = rt.LastBuildMs;
                int count = rt.CompositionBuildCount;
                double warmTotal = 0;
                for (int i = 0; i < 6; i++)
                {
                    rt.Invalidate();
                    CompositeResult x;
                    if (!rt.TryGet(c.Project, c.Doc, c.Pv.Chart, out x, out err)) break;
                    warmTotal += rt.LastBuildMs;
                }
                Check("T307 performance cold/warm build", ok && r != null && cold >= 0 && warmTotal >= 0
                    && rt.CompositionBuildCount == count + 6, "cold=" + cold.ToString("R")
                    + " warmTotal=" + warmTotal.ToString("R"));
                Check("T307 performance build count no frame work", rt.CompositionBuildCount == 7, "");
                double largeMs = -1;

                // T305 restore large-scale observation (not a strict UI SLA).
                string large = System.IO.Path.Combine(FixtureRoot, "projects", "close_multi_175.svproj");
                if (System.IO.File.Exists(large))
                {
                    Doc p2 = ProjectFile.Load(large);
                    BeatmapDoc t2 = p2 == null || p2.Beatmaps.Count == 0 ? null : p2.Beatmaps[0];
                    OsuChart ch = OsuChart.Load(SampleChartPath);
                    SvFinalCompositeRuntime rt2 = new SvFinalCompositeRuntime();
                    CompositeResult r2 = null; string e2 = "";
                    bool ok2 = t2 != null && ch != null && rt2.TryGet(p2, t2, ch, out r2, out e2);
                    largeMs = rt2.LastBuildMs;
                    Check("T307 large fixture runtime observation", ok2 && r2 != null
                        && rt2.LastBuildMs >= 0 && rt2.LastBuildMs < 3000.0,
                        "ms=" + rt2.LastBuildMs.ToString("R") + " err=" + e2);
                }
                Console.WriteLine("T307 PERF cold=" + cold.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + " warm6=" + warmTotal.ToString("R", System.Globalization.CultureInfo.InvariantCulture)
                    + " large=" + largeMs.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T307RunFinalFillActual()
        {
            string fixture = T304CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                Rectangle rc = T307GreenRect(c);
                SvFinalVisibleProjection p = T307BProjection(c, out rc);
                Check("T312 final fill projection", p != null && p.Events.Count >= 2 && rc.Width > 4, "");
                if (p == null || p.Events.Count < 2) return;
                Color rawFill = BeatmapPreview.SvFinalFillColorForTest;
                Color expectedFill = T303BlendOver(BeatmapPreview.PatternStageColor, rawFill);
                int axisX = rc.Left;
                int oneX = c.Pv.OutputSvXForDisplay(1.0);
                Check("T312 final 1x is inside the automatic linear range", oneX > rc.Left && oneX < rc.Right - 1,
                    "one=" + oneX + " range=" + rc);
                using (Bitmap bmp = T303Bitmap(c))
                {
                    int oneInk = T303CountColumnColor(bmp, oneX, rc.Top + 2, rc.Bottom - 2,
                        BeatmapPreview.SvFinalOneXColorForTest, 22);
                    Check("T312 final 1x dashed visible", oneInk > 0, "oneInk=" + oneInk);
                    int x0 = c.Pv.OutputSvXForDisplay(p.Events[0].Sv);
                    int y0 = (int)Math.Round((double)c.Pv.YOf(p.Events[0].TimeMs));
                    SvFinalVisibleEvent next = p.Events[1];
                    int y1 = (int)Math.Round((double)c.Pv.YOf(next.TimeMs));
                    int top = Math.Max(rc.Top + 1, Math.Min(y0, y1) + 1);
                    int bottom = Math.Min(rc.Bottom - 2, Math.Max(y0, y1) - 1);
                    Rectangle band = Rectangle.FromLTRB(Math.Min(axisX, x0) + 2, top,
                        Math.Max(axisX, x0) - 2, bottom);
                    int fillCount = band.Width > 1 && band.Height > 1 ? T303CountColor(bmp, band, expectedFill, 6) : 0;
                    Check("T312 final fill 0-axis to step", fillCount > 0,
                        "fill=" + fillCount + " band=" + band + " expected=" + expectedFill);
                    // The step must remain visible above fill at its event point.
                    Check("T312 final step visible above fill", T303HasColorNear(bmp,
                        c.Pv.OutputSvXForDisplay(p.Events[1].Sv), y1, 4, BeatmapPreview.TempoGreenColor, 35), "");
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static bool P1SameFinalProjection(SvFinalVisibleProjection a, SvFinalVisibleProjection b)
        {
            if (a == null || b == null || a.VisibleStartMs != b.VisibleStartMs
                || a.VisibleEndMs != b.VisibleEndMs || a.Events.Count != b.Events.Count) return false;
            for (int i = 0; i < a.Events.Count; i++)
            {
                SvFinalVisibleEvent x = a.Events[i], y = b.Events[i];
                if (x.TimeMs != y.TimeMs || x.Sv != y.Sv || x.Kind != y.Kind
                    || x.IsSynthetic != y.IsSynthetic || x.IsWindowStart != y.IsWindowStart
                    || x.IsWindowEnd != y.IsWindowEnd || !object.ReferenceEquals(x.SourceEvent, y.SourceEvent)) return false;
            }
            return true;
        }

        static void P1CheckFinalViewCache()
        {
            CompositeResult result = T307MakeResult(
                T307Evt(30.75, 2, 3, "L", CompositeEventKind.BarSegment),
                T307Evt(-20.5, 3, 1, "base", CompositeEventKind.Initial),
                T307Evt(0.9, 4, 2, "L", CompositeEventKind.BarStart),
                T307Evt(0.1, 5, 1, "L", CompositeEventKind.BarSegment),
                T307Evt(30.75, 6, 4, "L", CompositeEventKind.BarSegment));
            SvFinalCompositeRuntime cache = new SvFinalCompositeRuntime();
            double[] edges = { -100, -20.5, -20.49, 0, 0.1, 0.10000001, 0.9, 10.25, 30.75, 40, 100 };
            bool same = true; string error; SvFinalVisibleProjection a, b;
            for (int i = 0; i < edges.Length - 1; i++)
                for (int j = i + 1; j < edges.Length; j++)
                    same &= SvFinalCompositeRuntime.TryBuildVisible(result, edges[i], edges[j], out a, out error)
                        && cache.TryBuildCachedVisible(result, edges[i], edges[j], out b, out error)
                        && P1SameFinalProjection(a, b);
            Check("P1 final cached windows exact incl metadata and source identity", same, "");
            Check("P1 final warm projection builds one index", cache.VisibleIndexBuildCount == 1, "");
            cache.TryBuildCachedVisible(result, 30.75, 100, out b, out error);
            Check("P1 final cached same-time last Order", b != null && b.Events[0].Sv == 6 && !b.Events[0].IsSynthetic, error);
            CompositeResult empty = T307MakeResult();
            cache.TryBuildCachedVisible(empty, -100, 100, out b, out error);
            Check("P1 final new result clears prior state", cache.VisibleIndexBuildCount == 2
                && b.Events.Count == 2 && b.Events[0].Sv == 1 && b.Events[1].Sv == 1, error);
            cache.TryBuildCachedVisible(result, 0, 100, out b, out error);
            result.EffectiveEvents[0].Sv = double.NaN;
            Check("P1 final public API still validates mutable result", !SvFinalCompositeRuntime.TryBuildVisible(result, 0, 100, out a, out error) && a == null, error);
            cache.Invalidate();
            Check("P1 final invalidate revalidates defect", !cache.TryBuildCachedVisible(result, 0, 100, out b, out error) && b == null, error);
            result.EffectiveEvents[0].Sv = 2;
            cache.TryBuildCachedVisible(result, 0, 100, out b, out error);
            Check("P1 final defect repair recovers", b != null && cache.VisibleIndexBuildCount == 4, error);
            Check("P1 final invalid window rejected", !cache.TryBuildCachedVisible(result, 0, double.PositiveInfinity, out b, out error) && b == null, error);
            Check("P1 final null clears cached binding", !cache.TryBuildCachedVisible(null, 0, 100, out b, out error) && b == null, error);
            cache.TryBuildCachedVisible(result, 0, 100, out b, out error);
            Check("P1 final recovers after null/rebind", cache.VisibleIndexBuildCount == 5 && b != null, error);
        }

        static void RunSection_83()
        {
            Console.WriteLine("---- 83. S1.3-01 final composite preview ----");
            P1CheckFinalViewCache();
            T307CheckRuntimeCache();
            T307CheckVisibleProjection();
            T307CheckPreviewPixelsAndLayout();
            T307CheckCr057AndRules();
            T307CheckMutations();
            T307CheckPerformance();
            T307RunFinalFillActual();
        }
    }
}
