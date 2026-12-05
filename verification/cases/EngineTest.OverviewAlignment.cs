using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags OaPrivate = BindingFlags.Instance | BindingFlags.NonPublic;
        static object OaCall(object target, string name, params object[] args)
        { return target.GetType().GetMethod(name, OaPrivate).Invoke(target, args); }
        static string OaChart(string timings, string notes)
        { return "osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:4\n[TimingPoints]\n" + timings + "\n[HitObjects]\n" + notes; }
        static Bitmap OaBitmap(BeatmapPreview preview)
        {
            var image = new Bitmap(preview.Width, preview.Height);
            using (Graphics graphics = Graphics.FromImage(image)) OaCall(preview, "OnPaint", new PaintEventArgs(graphics, preview.ClientRectangle));
            return image;
        }
        static bool OaYellow(Bitmap bitmap, Rectangle rect)
        {
            rect = Rectangle.Intersect(rect, new Rectangle(Point.Empty, bitmap.Size));
            for (int y = rect.Top; y < rect.Bottom; y++) for (int x = rect.Left; x < rect.Right; x++)
            { Color c = bitmap.GetPixel(x, y); if (c.R > 180 && c.G > 180 && c.B < 70) return true; }
            return false;
        }
        static Rectangle OaEndpoint(BeatmapPreview p, int column, int time)
        {
            Rectangle stage = p.StageRect;
            int x = (int)(stage.Left + (column + .5) * stage.Width / 4.0);
            int y = (int)(p.NoteBottomY(time) - p.NoteDrawHeight / 2);
            return new Rectangle(x - 2, y - 2, 5, 5);
        }

        static void TestOverviewAlignment()
        {
            Console.WriteLine("---- 90. Output overview / measure mode / endpoint alignment ----");
            string[] redCases = {
                "0,333.333333333,4,0,0,100,1,0\n1000.001,428.571428571,3,0,0,100,1,0\n",
                "0.001,333.333333333,4,0,0,100,1,0\n999.999,444.444444444,5,0,0,100,1,0\n",
                "500.125,500.5,3,0,0,100,1,0\n1000.25,400.125,7,0,0,100,1,0\n1000.75,600.001,4,0,0,100,1,0\n" };
            for (int n = 0; n < redCases.Length; n++)
            {
                OsuChart chart = OsuChart.Parse(OaChart(redCases[n], "64,192,3000,1,0,0:0:0:0:\n"));
                var reference = new HashSet<int>();
                for (int divisor = 1; divisor <= 16; divisor++) reference.UnionWith(chart.BeatLineTimes(-100, 2500, divisor));
                var query = new PreviewBeatTiming(chart);
                int wrong = 0;
                for (int ms = -100; ms <= 2500; ms++) if (query.IsAligned(ms) != reference.Contains(ms)) wrong++;
                Check("alignment matches all 1..16 exact floor grids / fractional red case " + n, wrong == 0, "mismatches=" + wrong);
            }
            OsuChart meterChart = OsuChart.Parse(OaChart("0.125,500,3,0,0,100,1,0\n1700.75,400,5,0,0,100,1,0\n", "64,192,5000,1,0,0:0:0:0:\n"));
            var measure = new PreviewBeatTiming(meterChart);
            List<double> measures = measure.Measures(-1600, 4000);
            Check("measures preserve first-red extrapolation and changed meter phase", measures.Count == 5
                && Near(measures[0], -1499.875, 1e-9) && Near(measures[1], .125, 1e-9)
                && Near(measures[2], 1500.125, 1e-9) && Near(measures[3], 1700.75, 1e-9)
                && Near(measures[4], 3700.75, 1e-9), string.Join(",", measures));
            Check("measure snap considers a new fractional red boundary", Near(measure.SnapMeasure(1610), 1700.75, 1e-9)
                && Near(measure.SnapMeasure(-1400), -1499.875, 1e-9), "");

            using (var preview = new BeatmapPreview())
            {
                preview.ClientSize = new Size(1280, 900);
                preview.SetChart(meterChart);
                preview.BeatDivisor = 0;
                preview.SpecialSubdivisions = true; preview.SpecialSubdivisions = false;
                BeatmapPreviewState state = preview.CaptureState();
                preview.BeatDivisor = 8; preview.ApplyState(state);
                Check("measure state survives special-division toggles and view-state roundtrip", preview.BeatDivisor == 0
                    && preview.DivisorLabelText == "小节" && (int)OaCall(preview, "PaintDivisor") == 0, "");
                var lines = (IEnumerable)OaCall(preview, "BuildGridLines", -1600.0, 4000.0, 0);
                int count = 0; bool allMeasure = true;
                foreach (object line in lines) { count++; allMeasure &= (int)line.GetType().GetField("Kind", OaPrivate | BindingFlags.Public).GetValue(line) == 2; }
                Check("measure-only grid contains no beat/subdivision lines", allMeasure && count == 5, "count=" + count);
                preview.ScrollToTime(1000);
                double next = (double)OaCall(preview, "SnapBeatTarget", 1, 1);
                Check("measure wheel stepping reaches next actual measure", Near(next, 1500.125, 1e-9), "next=" + next);
                float measureWidth = (float)OaCall(preview, "GridRenderWidth", 2);
                float subdivisionWidth = (float)OaCall(preview, "GridRenderWidth", 0);
                Check("measure-only white lines use subdivision thickness", measureWidth == subdivisionWidth, measureWidth.ToString(CultureInfo.InvariantCulture));
                preview.BeatDivisor = 4;
                Check("ordinary subdivision keeps thick measure lines", (float)OaCall(preview, "GridRenderWidth", 2) > subdivisionWidth, "");
            }
            OaTestEndpointRendering();
            OaTestOutputOverview();
        }

        static void OaTestEndpointRendering()
        {
            using (var preview = new BeatmapPreview())
            {
                preview.ClientSize = new Size(1280, 900);
                preview.SetChart(OsuChart.Parse(OaChart("0,500,4,0,0,100,1,0\n",
                    "64,192,250,1,0,0:0:0:0:\n192,192,257,1,0,0:0:0:0:\n320,192,500,128,0,763:0:0:0:0:\n448,192,757,128,0,1000:0:0:0:0:\n64,192,5000,1,0,0:0:0:0:\n")));
                preview.PreviewSpanMs = 2200; preview.ScrollToTime(400); preview.BeatGridVisible = false;
                Color normal = Color.FromArgb(127, 240, 240, 245);
                Check("alignment defaults off/100", !preview.NoteAlignmentVisible && preview.NoteAlignmentOpacity == 1
                    && preview.NoteAlignmentColor(257, normal) == normal, "");
                preview.SetNoteAlignmentEffect(true, 1);
                Check("yellow hint retains endpoint alpha and accepts uncommon divisor", preview.NoteAlignmentColor(257, normal).ToArgb() == Color.FromArgb(127, 255, 255, 0).ToArgb()
                    && preview.NoteAlignmentColor(OsuChart.TruncateTime(500.0 / 7), normal) == normal, "");
                preview.BeatDivisor = 0;
                Check("alignment independent of slider and special-division option", preview.NoteAlignmentColor(250, normal) == normal
                    && preview.NoteAlignmentColor(257, normal).B == 0, "");
                preview.SetNoteAlignmentEffect(true, .5);
                Color half = preview.NoteAlignmentColor(257, normal);
                Check("hint half opacity mixes color without changing alpha", half.A == normal.A && half.B > 0 && half.B < normal.B, "");
                preview.SetNoteAlignmentEffect(true, 0);
                Check("zero opacity preserves original endpoint", preview.NoteAlignmentColor(257, normal) == normal, "");
                preview.SetNoteAlignmentEffect(true, 1); preview.NotesAndHeadsVisible = false;
                Check("note parent gates hint without rewriting child state", preview.NoteAlignmentVisible && preview.NoteAlignmentColor(257, normal) == normal, "");
                preview.NotesAndHeadsVisible = true;
                preview.SetNoteAlignmentEffect(false, 1);
                using (Bitmap off = OaBitmap(preview))
                {
                    preview.SetNoteAlignmentEffect(true, 1);
                    using (Bitmap on = OaBitmap(preview))
                    {
                        Check("GDI aligned head and tail retain normal color", !OaYellow(on, OaEndpoint(preview, 0, 250))
                            && !OaYellow(on, OaEndpoint(preview, 3, 1000)), "");
                        bool headYellow = OaYellow(on, OaEndpoint(preview, 1, 257));
                        bool tailYellow = OaYellow(on, OaEndpoint(preview, 2, 763));
                        bool lnHeadYellow = OaYellow(on, OaEndpoint(preview, 3, 757));
                        Check("GDI unaligned head and LN tail are yellow independently", headYellow && tailYellow && lnHeadYellow,
                            "head=" + headYellow + " tail=" + tailYellow + " LNhead=" + lnHeadYellow + " rect=" + OaEndpoint(preview, 1, 257));
                        if (!headYellow || !tailYellow || !lnHeadYellow) on.Save(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "alignment-first-failure.png"));
                        Rectangle body = OaEndpoint(preview, 2, 650);
                        Check("alignment leaves LN body pixels unchanged", FxPixelsEqual(off, on, body), "");
                    }
                }
                // Build the real GPU frame in both modes. Device mode also executes and reads it back.
                bool hardware = Environment.GetEnvironmentVariable("SP_AUDIO_TEST") == "1";
                GpuPreviewViewport viewport;
                GpuPreviewViewport.TryCreate(preview.ClientSize, out viewport);
                var mesh = new GpuMeshFrame();
                using (var atlas = new GpuTextAtlas())
                using (GpuRenderer renderer = hardware ? new GpuRenderer(IntPtr.Zero, viewport.TargetWidth, viewport.TargetHeight, 1) : null)
                {
                    uint clear;
                    Check("production GPU alignment frame builds", preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear) && !mesh.Overflowed, "vertices=" + mesh.VertexCount);
                    if (renderer != null)
                    {
                        Console.WriteLine("OA_DEVICE=" + renderer.AdapterDescription + " FL=" + renderer.FeatureLevel + " TARGET=" + renderer.Width + "x" + renderer.Height);
                        renderer.DrawMesh(mesh, atlas.Synchronize(renderer), clear);
                        renderer.WaitForFrame();
                        byte[] pixels = renderer.ReadbackRgba();
                        Rectangle endpoint = OaEndpoint(preview, 1, 257);
                        PointF point = viewport.ClientToRender(new Point(endpoint.X + 2, endpoint.Y + 2));
                        int index = ((int)point.Y * viewport.TargetWidth + (int)point.X) * 4;
                        Check("D3D11 hardware endpoint is yellow", pixels[index] > 180 && pixels[index + 1] > 180 && pixels[index + 2] < 70, "");
                        OaBenchmarkHints(preview, viewport, mesh, atlas, renderer);
                    }
                    else Console.WriteLine("OA_DEVICE=not requested; GPU production mesh covered");
                }
            }
        }

        static void OaBenchmarkHints(BeatmapPreview preview, GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas atlas, GpuRenderer renderer)
        {
            var notes = new System.Text.StringBuilder();
            for (int t = 0; t < 5000; t += 5) for (int lane = 0; lane < 4; lane++)
                notes.Append((lane * 128 + 64) + ",192," + t + ",128,0," + (t + 303) + ":0:0:0:0:\n");
            preview.SetChart(OsuChart.Parse(OaChart("0,500,4,0,0,100,1,0\n", notes.ToString())));
            preview.PreviewSpanMs = 2200;
            const int frames = 120;
            for (int round = 0; round < 3; round++) for (int mode = 0; mode < 2; mode++)
            {
                preview.SetNoteAlignmentEffect(mode != 0, 1);
                var times = new double[frames];
                double sum = 0;
                for (int frame = -20; frame < frames; frame++)
                {
                    typeof(BeatmapPreview).GetField("_judgeTime", OaPrivate).SetValue(preview, 1500.0 + Math.Max(0, frame) * 3);
                    long start = Stopwatch.GetTimestamp();
                    uint clear;
                    if (!preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear) || mesh.Overflowed) throw new InvalidOperationException("alignment benchmark mesh");
                    renderer.DrawMesh(mesh, atlas.Synchronize(renderer), clear);
                    long end = renderer.WaitForFrame();
                    if (frame >= 0) { times[frame] = (end - start) * 1000.0 / Stopwatch.Frequency; sum += times[frame]; }
                }
                Array.Sort(times);
                Console.WriteLine(string.Format(CultureInfo.InvariantCulture, "OA_PERF round={0} hint={1} frames={2} meanMs={3:F3} p99Ms={4:F3} maxMs={5:F3} fps={6:F1}",
                    round, mode, frames, sum / frames, times[frames - 2], times[frames - 1], frames * 1000 / sum));
            }
            OaCall(preview, "RestoreGdiPreviewLayout");
        }

        static void OaTestOutputOverview()
        {
            string fixture = T304CreateFixture();
            T297Ctx c = fixture == null ? null : T298CreateContext(fixture);
            if (c == null) { Check("overview fixture", false, ""); return; }
            try
            {
                T303Refresh(c, 3000);
                int before = (int)Field(c.Pv, "_outputOverviewRevision", OaPrivate);
                int key = (int)OaCall(c.Pv, "ComputeProgressCacheKey");
                c.Doc.SvBaseVisible = false;
                c.Pv.SetSvFinalCompositeForHost(c.Project, c.Doc);
                int after = (int)Field(c.Pv, "_outputOverviewRevision", OaPrivate);
                Check("base eye invalidates output overview and GDI cache in time mode", after != before
                    && key != (int)OaCall(c.Pv, "ComputeProgressCacheKey"), "");
                Rectangle rect = c.Pv.ProgressRect;
                var actual = new byte[rect.Height];
                var expected = new byte[rect.Height];
                OaCall(c.Pv, "FillOutputOverviewAlpha", actual, rect);
                CompositeResult result = (CompositeResult)Field(c.Pv, "_svFinalPreview", OaPrivate);
                int lines = 0;
                foreach (CompositeEvent item in result.EffectiveEvents)
                {
                    if (!item.IsLine) continue;
                    lines++;
                    int row = (int)(float)OaCall(c.Pv, "ProgressY", item.TimeMs) - rect.Top;
                    if (row >= 0 && row < expected.Length) expected[row] = (byte)(255 - ((255 - expected[row]) * 55 + 127) / 255);
                }
                bool equal = true;
                for (int i = 0; i < actual.Length; i++) equal &= actual[i] == expected[i];
                Check("overview marks are exactly final output lines after composition", equal && lines > 0, "lines=" + lines);
                GpuPreviewViewport viewport; GpuPreviewViewport.TryCreate(c.Pv.ClientSize, out viewport);
                OaCall(c.Pv, "BuildGpuChromeOverviewIfNeeded", viewport, rect);
                Check("GPU overview records the same output revision", (int)Field(c.Pv, "_gpuChromeOverviewOutputRevision", OaPrivate) == after, "");
                c.Doc.SvLayers.Clear();
                c.Pv.SetSvFinalCompositeForHost(c.Project, c.Doc);
                Array.Clear(actual, 0, actual.Length); OaCall(c.Pv, "FillOutputOverviewAlpha", actual, rect);
                bool empty = true; foreach (byte alpha in actual) empty &= alpha == 0;
                Check("no participating output removes green marks despite original greens", empty && c.Pv.Chart.TimingPoints.Exists(delegate(OsuTimingPoint tp) { return !tp.Uninherited; }), "");
                OaCall(c.Pv, "BuildGpuChromeOverviewIfNeeded", viewport, rect);
                Check("GPU overview invalidates again when all output is hidden", (int)Field(c.Pv, "_gpuChromeOverviewOutputRevision", OaPrivate)
                    == (int)Field(c.Pv, "_outputOverviewRevision", OaPrivate), "");
                c.Pv.SetSvFinalCompositeForHost(null, null);
                Check("unbound/closed chart does not retain old output result", c.Pv.LastSvFinalResult == null, "");
            }
            finally { T298Cleanup(c, fixture); }
        }
    }
}
