using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    static partial class EngineTest
    {
        static string BsChart(string image)
        {
            return "osu file format v14\n[General]\nMode:3\n[Metadata]\nTitle:Background shape fixture\n[Difficulty]\nCircleSize:4\n[Events]\n"
                + "Video,0,\"unrelated.mp4\"\n0,0,\"" + image + "\",0,0\n[TimingPoints]\n0,500,4,0,0,100,1,0\n[HitObjects]\n"
                + "64,192,500,1,0,0:0:0:0:\n192,192,750,128,0,1100:0:0:0:0:\n64,192,5000,1,0,0:0:0:0:\n";
        }

        static bool BsNear(Color color, int r, int g, int b, int tolerance)
        { return Math.Abs(color.R - r) <= tolerance && Math.Abs(color.G - g) <= tolerance && Math.Abs(color.B - b) <= tolerance; }

        static void TestBackgroundShape()
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            string dir = Path.Combine(Path.GetTempPath(), "background-shape"); Directory.CreateDirectory(dir);
            string imagePath = Path.Combine(dir, "background, sample.png"), chartPath = Path.Combine(dir, "fixture.osu");
            using (var image = new Bitmap(80, 60))
            {
                using (Graphics g = Graphics.FromImage(image)) g.Clear(Color.FromArgb(180, 100, 40));
                image.Save(imagePath, ImageFormat.Png);
                image.Save(Path.Combine(dir, "fixture.jpg"), ImageFormat.Jpeg);
            }
            File.WriteAllText(chartPath, BsChart("background, sample.png"));
            OsuChart chart = OsuChart.Load(chartPath);
            Check("background Events parser keeps commas inside quoted paths", chart.BackgroundFileName == "background, sample.png"
                && chart.BackgroundPath == imagePath, chart.BackgroundPath);
            OsuChart named = OsuChart.Parse(BsChart("fixture.jpg").Replace("0,0,\"fixture.jpg\"", "Background,0,\"fixture.jpg\""), chartPath);
            Check("background accepts named Events type and JPEG", named.BackgroundFileName == "fixture.jpg", "");
            Check("malformed quoted background safely has no reference", OsuChart.Parse(BsChart("bad").Replace("\"bad\",0,0", "\"bad,0,0"), chartPath).BackgroundFileName == "", "");
            PointF[] head = BeatmapPreview.NoteHeadPolygon(10, 40, 100, 20);
            Check("note trapezoid keeps full lower anchor and 70 percent upper edge", head.Length == 4
                && head[0] == new PointF(25, 20) && head[1] == new PointF(95, 20)
                && head[2] == new PointF(110, 40) && head[3] == new PointF(10, 40), "");
            RectangleF headBounds = new RectangleF(10, 20, 100, 20);
            Check("trapezoid hit and box selection exclude empty upper corners", !BeatmapPreview.NoteHeadContains(headBounds, new PointF(12, 22))
                && BeatmapPreview.NoteHeadContains(headBounds, new PointF(12, 39))
                && !BeatmapPreview.NoteHeadIntersects(headBounds, new RectangleF(10, 20, 5, 2))
                && BeatmapPreview.NoteHeadIntersects(headBounds, new RectangleF(10, 38, 5, 2)), "");
            Size limited = BeatmapPreview.LimitBackgroundImageSize(new Size(8192, 8192));
            Check("large decoded-image caches keep bounded side length and pixel area", limited.Width <= 4096 && limited.Height <= 4096
                && (long)limited.Width * limited.Height <= 8388608 && limited.Width == limited.Height, limited.ToString());

            using (var preview = new BeatmapPreview())
            {
                preview.ClientSize = new Size(960, 720); preview.SetChart(chart); preview.ScrollToTime(500); preview.BeatGridVisible = false;
                Check("background defaults off and brightness 100", !preview.BackgroundImageVisible && preview.BackgroundBrightness == 1, "");
                Color[] samples = new Color[3];
                for (int i = 0; i < 3; i++)
                {
                    preview.SetBackgroundImageEffect(true, i / 2.0);
                    using (Bitmap bitmap = OaBitmap(preview)) samples[i] = bitmap.GetPixel(preview.Width - 30, preview.Height / 2);
                }
                Check("GDI brightness is RGB multiplication at 0/50/100", BsNear(samples[0], 0, 0, 0, 1)
                    && BsNear(samples[1], 90, 50, 20, 1) && BsNear(samples[2], 180, 100, 40, 1), string.Join(",", samples));
                Check("background leaves stage partially transparent but preserves foreground colors", preview.BackgroundSurfaceColor(Color.Black).A < 255, "");
                using (Bitmap bitmap = OaBitmap(preview))
                {
                    Rectangle stage = preview.StageRect;
                    float width = stage.Width / 4f, bottom = preview.NoteBottomY(500), height = preview.NoteDrawHeight;
                    int x = (int)(stage.Left + width * .04f), top = (int)(bottom - height + 2);
                    Color corner = bitmap.GetPixel(x, top), center = bitmap.GetPixel((int)(stage.Left + width / 2), top);
                    Check("GDI actual note head keeps tapered upper corners and full bottom", center.R > 220 && center.G > 220
                        && (corner.R < 200 || corner.G < 200), "corner=" + corner + " center=" + center);
                }
                int decodes = (int)Field(preview, "_backgroundDecodeCount", priv);
                GpuPreviewViewport viewport; GpuPreviewViewport.TryCreate(preview.ClientSize, out viewport);
                var mesh = new GpuMeshFrame();
                using (var atlas = new GpuTextAtlas())
                {
                    uint clear = 0;
                    for (int i = 0; i < 20; i++) preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear);
                    Check("hot frames reuse decoded background and publish its texture batch", (int)Field(preview, "_backgroundDecodeCount", priv) == decodes
                        && mesh.Background != null && mesh.Batches[0].TextureSlot == 1, "");
                    OsuChart edited = OsuChart.Parse(chart.SourceText.Replace(",500,1,", ",501,1,"), chart.Path);
                    preview.ApplyEditedNoteChart(edited);
                    preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear);
                    Check("Note edits reuse the same resolved background image", (int)Field(preview, "_backgroundDecodeCount", priv) == decodes, "");
                    if (Environment.GetEnvironmentVariable("SP_AUDIO_TEST") == "1") BsHardwareBackground(preview, viewport, mesh, atlas);
                }
                OaCall(preview, "RestoreGdiPreviewLayout");
                preview.SetChart(named); preview.SetBackgroundImageEffect(true, 1);
                using (Bitmap bitmap = OaBitmap(preview)) Check("JPEG background decodes through the same fallback path", BsNear(bitmap.GetPixel(930, 360), 180, 100, 40, 4), "");
                using (var wide = new Bitmap(8192, 4)) wide.Save(Path.Combine(dir, "wide.png"), ImageFormat.Png);
                preview.SetChart(OsuChart.Parse(BsChart("wide.png"), chartPath));
                var scaled = (Bitmap)Field(preview, "_backgroundBitmap", priv);
                Check("oversized image is actually downsampled once before GPU caching", scaled != null && scaled.Width == 4096 && scaled.Height == 2, "");
                string broken = Path.Combine(dir, "broken.png"); File.WriteAllText(broken, "not an image");
                foreach (string missing in new[] { "broken.png", "missing.jpg" })
                {
                    preview.SetChart(OsuChart.Parse(BsChart(missing), chartPath));
                    using (Bitmap bitmap = OaBitmap(preview)) Check("bad background leaves chart editing/rendering available " + missing,
                        preview.HasBeatmap && Field(preview, "_backgroundBitmap", priv) == null && bitmap.Width == 960, "");
                }
                OaCall(preview, "ClearData");
                Check("chart close releases decoded image and texture owner", Field(preview, "_backgroundBitmap", priv) == null
                    && Field(preview, "_backgroundRaster", priv) == null, "");
            }
            BsTestSidebar(chartPath);
            TestHoldShortening();
        }

        static void BsHardwareBackground(BeatmapPreview preview, GpuPreviewViewport viewport, GpuMeshFrame mesh, GpuTextAtlas atlas)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            GpuRasterImage image = null;
            for (int device = 0; device < 2; device++)
            using (var renderer = new GpuRenderer(IntPtr.Zero, viewport.TargetWidth, viewport.TargetHeight, 1))
            {
                Console.WriteLine("BACKGROUND_DEVICE=" + renderer.AdapterDescription + " FL=" + renderer.FeatureLevel);
                for (int i = 0; i < 3; i++)
                {
                    preview.SetBackgroundImageEffect(true, i / 2.0); uint clear;
                    preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear); image = mesh.Background;
                    renderer.DrawMesh(mesh, atlas.Synchronize(renderer), clear); renderer.WaitForFrame();
                    byte[] pixels = renderer.ReadbackRgba();
                    PointF sample = viewport.ClientToRender(new PointF(preview.Width - 30, preview.Height / 2));
                    int at = ((int)sample.Y * viewport.TargetWidth + (int)sample.X) * 4;
                    Check("hardware background RGB brightness device " + device + " value " + i,
                        Math.Abs(pixels[at] - 90 * i) <= 2 && Math.Abs(pixels[at + 1] - 50 * i) <= 2 && Math.Abs(pixels[at + 2] - 20 * i) <= 2, "");
                }
                int uploads = image.UploadCount;
                uint lastClear; preview.TryBuildGpuFrame(viewport, mesh, atlas, out lastClear);
                renderer.DrawMesh(mesh, atlas.Synchronize(renderer), lastClear); renderer.WaitForFrame();
                Check("one texture upload per device and no hot-frame decode", image.UploadCount == uploads && image.UploadCount == device + 1, "uploads=" + image.UploadCount);
                using (var invalid = new GpuRasterImage(20000, 1, new byte[4]))
                {
                    mesh.Begin(viewport.TargetWidth, viewport.TargetHeight); mesh.AddBackground(invalid, 1);
                    mesh.AddRect(0, 0, 20, 20, 0xff0000ffu);
                    renderer.DrawMesh(mesh, null, 0xff000000u); renderer.WaitForFrame();
                    byte[] pixels = renderer.ReadbackRgba();
                    Check("background texture failure skips only its batch and preserves foreground", pixels[0] == 255 && pixels[1] == 0 && pixels[2] == 0, "");
                }
                OaCall(preview, "RestoreGdiPreviewLayout");
            }
            Check("disposed device invalidates its background texture safely", image != null && Field(preview, "_backgroundRaster", priv) == image, "");
        }

        static void TestHoldShortening()
        {
            string text = OaChart("0,500,4,0,0,100,1,0\n700,250,4,0,0,100,1,0\n",
                "64,192,500,128,0,850:0:0:0:0:\n192,192,500,128,0,510:0:0:0:0:\n"
                + "320,192,500,1,0,0:0:0:0:\n64,192,5000,1,0,0:0:0:0:\n");
            OsuChart chart = OsuChart.Parse(text);
            using (var preview = new BeatmapPreview())
            using (var atlas = new GpuTextAtlas())
            {
                preview.ClientSize = new Size(1280, 900);
                GpuPreviewViewport viewport;
                GpuPreviewViewport.TryCreate(preview.ClientSize, out viewport);
                bool hardware = Environment.GetEnvironmentVariable("SP_AUDIO_TEST") == "1";
                using (var renderer = hardware ? new GpuRenderer(IntPtr.Zero, viewport.TargetWidth, viewport.TargetHeight, 1) : null)
                {
                    if (hardware) Console.WriteLine("HOLD_SHORTENING_DEVICE=" + renderer.AdapterDescription + " FL=" + renderer.FeatureLevel);
                    foreach (bool distance in new[] { false, true })
                        BsHoldShorteningInMode(preview, chart, distance, viewport, atlas, renderer);
                }
            }
        }

        static void BsHoldShorteningInMode(BeatmapPreview preview, OsuChart chart, bool distance,
            GpuPreviewViewport viewport, GpuTextAtlas atlas, GpuRenderer renderer)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            string mode = distance ? "distance mode" : "time mode";
            preview.SetChart(chart);
            preview.PreviewSpanMs = 1600; preview.ScrollToTime(450);
            OaCall(preview, "ApplyDistanceMode", distance);
            preview.NoteLinesVisible = true; preview.NoteTailLinesVisible = true;
            preview.SetHoldShorteningEffect(false, 100);
            using (Bitmap original = OaBitmap(preview))
            {
                Rectangle stage = preview.StageRect;
                float height = preview.NoteDrawHeight, tail = preview.NoteBottomY(850), head = preview.NoteBottomY(500);
                float lane = stage.Width / 4f;
                int x = (int)(stage.Left + lane / 2);
                Rectangle emptyLane = Rectangle.FromLTRB((int)(stage.Right - lane) + 2, stage.Top + 1, stage.Right - 2, stage.Bottom - 1);
                for (int steps = 0; steps <= 2; steps++)
                {
                    preview.SetHoldShorteningEffect(true, steps * 50);
                    int newY = (int)(tail + (steps - .5f) * height);
                    int priorY = (int)(tail - .5f * height);
                    int bodyY = (int)(tail + (steps + .5f) * height);
                    using (Bitmap current = OaBitmap(preview))
                    {
                        Color body = current.GetPixel(x, bodyY);
                        Check("GDI hold tail and body at " + steps * 50 + "% in " + mode,
                            current.GetPixel(x, newY).R >= 250 && body.R > 110 && body.R < 240
                            && (steps == 0 || current.GetPixel(x, priorY).R < 240),
                            "tail=" + current.GetPixel(x, newY) + " body=" + body + " old tail=" + current.GetPixel(x, priorY));
                        Check("GDI hold shortening leaves grids and real tail lines fixed in " + mode,
                            FxPixelsEqual(original, current, emptyLane) && preview.NoteBottomY(850) == tail
                            && preview.NoteTailLineCountAtForTest(850) == 1, "");
                        if (steps == 0) Check("GDI checked zero matches off in " + mode, FxPixelsEqual(original, current, stage), "");
                        if (steps == 2)
                        {
                            int shortX = (int)(stage.Left + lane * 1.5f), tapX = (int)(stage.Left + lane * 2.5f);
                            int upperY = (int)Math.Floor(head - height - 1), headY = (int)(head - height / 2);
                            Check("GDI short hold keeps only the note head in " + mode,
                                current.GetPixel(shortX, upperY) == current.GetPixel(tapX, upperY)
                                && current.GetPixel(shortX, headY) == current.GetPixel(tapX, headY)
                                && current.GetPixel(shortX, headY).R >= 250, "");
                        }
                    }

                    var mesh = new GpuMeshFrame();
                    uint clear;
                    bool built = preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear);
                    bool tipFound = false, oldTipFound = false, shortTipFound = false;
                    PointF tip = viewport.ClientToRender(new PointF(stage.Left + lane / 2, tail + (steps - 1) * height));
                    PointF originalTip = viewport.ClientToRender(new PointF(stage.Left + lane / 2, tail - height));
                    PointF shortTip = viewport.ClientToRender(new PointF(stage.Left + lane * 1.5f,
                        preview.NoteBottomY(510) + (steps - 1) * height));
                    for (int i = 0; i < mesh.VertexCount; i++)
                    {
                        GpuVertex vertex = mesh.Vertices[i];
                        if (vertex.U >= 0 || vertex.Rgba != 0xffffffffu) continue;
                        tipFound |= Near(vertex.X, tip.X, .01) && Near(vertex.Y, tip.Y, .01);
                        oldTipFound |= Near(vertex.X, originalTip.X, .01) && Near(vertex.Y, originalTip.Y, .01);
                        shortTipFound |= Near(vertex.X, shortTip.X, .01) && Near(vertex.Y, shortTip.Y, .01);
                    }
                    Check("GPU draws shifted long tail and omits too-short extension at " + steps * 50 + "% in " + mode,
                        built && !mesh.Overflowed && tipFound && (steps == 0 ? oldTipFound && shortTipFound : !oldTipFound && !shortTipFound), "");
                    if (renderer != null)
                    {
                        renderer.DrawMesh(mesh, atlas.Synchronize(renderer), clear);
                        renderer.WaitForFrame();
                        byte[] pixels = renderer.ReadbackRgba();
                        PointF sample = viewport.ClientToRender(new PointF(x, newY));
                        int at = ((int)sample.Y * viewport.TargetWidth + (int)sample.X) * 4;
                        sample = viewport.ClientToRender(new PointF(x, priorY));
                        int before = ((int)sample.Y * viewport.TargetWidth + (int)sample.X) * 4;
                        Check("D3D11 renders shortened hold pixels at " + steps * 50 + "% in " + mode,
                            pixels[at] >= 250 && (steps == 0 || pixels[before] < 240), "");
                    }
                    OaCall(preview, "RestoreGdiPreviewLayout");
                }

                preview.SetNoteTool(SvMappingTool.SelectEdit);
                string changed = null;
                preview.CommitNotes = delegate(OsuChart expected, string edited, out string error)
                { changed = edited; error = ""; return ReferenceEquals(expected, chart); };
                Point realTail = new Point(x, (int)(tail - .5f * height));
                Point visualTail = new Point(x, (int)(tail + 1.5f * height));
                preview.TryNotePointerDown(realTail, MouseButtons.Left, Keys.None);
                preview.FinishNotePointer(realTail, MouseButtons.Left, false);
                bool hitVisual = preview.TryNotePointerDown(visualTail, MouseButtons.Left, Keys.None);
                string visualGesture = Field(preview, "_noteGesture", priv).ToString();
                preview.FinishNotePointer(visualTail, MouseButtons.Left, false);
                bool hitReal = preview.TryNotePointerDown(realTail, MouseButtons.Left, Keys.Shift);
                string realGesture = Field(preview, "_noteGesture", priv).ToString();
                preview.FinishNotePointer(new Point(realTail.X, realTail.Y - 15), MouseButtons.Left, true);
                OsuHitObject editedHold = changed == null ? null : OsuChart.Parse(changed).HitObjects[0];
                Check("only the real tail starts endpoint resizing in " + mode,
                    hitVisual && visualGesture == "Move" && hitReal && realGesture == "ResizeTail"
                    && editedHold != null && editedHold.Time == 500 && editedHold.EndTime > 850,
                    "visual=" + visualGesture + " real=" + realGesture + " saved=" + (editedHold == null ? "-" : editedHold.EndTime.ToString()));
            }
        }

        static void BsTestSidebar(string path)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            string original = GlobalSettings.ChartSidebarLayout;
            try
            {
                GlobalSettings.ChartSidebarLayout = "";
                using (var form = new MainForm())
                {
                    var effects = (SidebarChild)Field(form, "_previewEffectsChild", priv);
                    Check("new effects sidebar defaults to 2.5 times its old height", effects.ExpandedHeight == Ui.S(465), "height=" + effects.ExpandedHeight);
                    form.ApplyChartSidebarSettings("A1;order=tempo,effects,file");
                    Check("missing saved heights use defaults by section key", effects.ExpandedHeight == Ui.S(465), "");
                    form.ApplyChartSidebarSettings("A1;order=file,effects,tempo;h=200");
                    Check("partial saved heights keep missing effects at its new default", effects.ExpandedHeight == Ui.S(465), "");
                    form.ApplyChartSidebarSettings("A1;order=file,effects,tempo;h=180,186,96");
                    Check("all legal saved heights remain unchanged including old 186", effects.ExpandedHeight == Ui.S(186), "");
                    form.SwitchView(MainForm.EditorView.Beatmap); form.LoadBeatmapFile(path);
                    var checks = (CheckBox[])Field(form, "_svEffectChecks", priv);
                    var sliders = (TrackBar[])Field(form, "_svEffectSliders", priv);
                    checks[7].Checked = true; sliders[7].Value = 50;
                    string layout = form.SerializeChartSidebarForDoc();
                    Check("background stays at per-chart effect index 13", layout.EndsWith(",1:50,0:0", StringComparison.Ordinal)
                        && layout.Split(new[] { "layers=" }, StringSplitOptions.None)[1].Split(';')[0].Split(',').Length == 15, layout);
                    form.ApplyChartSidebarLayout("A1;layers=1:100,1:100,1:100,1:100,0:100,0:100,1:100,1:100,0:100,1:100,0:100,1:100,0:100");
                    Check("old 13-effect layout defaults background off at full brightness", !checks[7].Checked && sliders[7].Value == 100, "");
                    form.ApplyChartSidebarLayout(layout);
                    var preview = (BeatmapPreview)Field(form, "_beatmapPreview", priv);
                    Check("background chart layout roundtrip uses brightness without changing note opacity", preview.BackgroundImageVisible
                        && Near(preview.BackgroundBrightness, .5, 1e-9) && preview.NotesAndHeadsOpacity == 1, "");
                    BsHoldShorteningSidebar(form, path, layout);
                    effects.ExpandedHeight = Ui.S(465); effects.Collapsed = true;
                    var sidebar = (SidebarHost)Field(form, "_chartSidebar", priv); sidebar.LayoutItems();
                    WaitSidebarAnimation(sidebar);
                    var tempo = (SidebarChild)Field(form, "_tempoChild", priv);
                    Check("collapsing tall effects keeps following tempo settings reachable",
                        effects.Height == Ui.S(SidebarChild.DesignHeaderHeight) && tempo.Top == effects.Bottom + Ui.S(2)
                        && tempo.Bottom == sidebar.ClientSize.Height && tempo.Height >= Ui.S(48), "bounds=" + tempo.Bounds);
                }
            }
            finally { GlobalSettings.ChartSidebarLayout = original; }
        }

        static void BsHoldShorteningSidebar(MainForm form, string chartPath, string layout)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            int index = GlobalSettings.PreviewLayerHoldShortening - GlobalSettings.PreviewLayerLeftSv;
            CheckBox shortening = ((CheckBox[])Field(form, "_svEffectChecks", priv))[index];
            TrackBar slider = ((TrackBar[])Field(form, "_svEffectSliders", priv))[index];
            CheckBox parent = ((CheckBox[])Field(form, "_previewChecks", priv))[0];
            form.ApplyChartSidebarLayout(layout.Substring(0, layout.LastIndexOf(',')));
            Check("old 14-effect layout keeps shortening off and preserves background brightness",
                shortening.Text == "投机取巧" && shortening.Left == parent.Left + Ui.S(16) && shortening.Enabled
                && !shortening.Checked && slider.Value == 0, "");
            shortening.Checked = true;
            slider.Value = 67;
            parent.Checked = false;
            Check("disabled note parent preserves shortening amount and switch", !shortening.Enabled && !slider.Enabled
                && shortening.Checked && slider.Value == 67, "");
            parent.Checked = true;
            Check("note parent restores shortening controls", shortening.Enabled && slider.Enabled, "");
            OaCall(form, "NewBeatmapTab");
            Check("empty tab disables shortening and uses default", !shortening.Enabled && !shortening.Checked && slider.Value == 0, "");
            form.LoadBeatmapFileIntoCurrentTab(chartPath);
            shortening.Checked = true;
            slider.Value = 25;
            shortening.Checked = false;
            OaCall(form, "SwitchBeatmapTab", 0);
            Check("switching chart tabs restores the first shortening setting", shortening.Checked && slider.Value == 67, "");
            OaCall(form, "SwitchBeatmapTab", 1);
            Check("switching chart tabs retains the second chart's disabled amount", !shortening.Checked && slider.Value == 25, "");
            var project = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(form, null);
            string saved = Path.Combine(Path.GetTempPath(), "hold_shortening.svproj");
            ProjectFile.Save(project, saved);
            Doc loaded = ProjectFile.Load(saved);
            form.ApplyChartSidebarLayout(loaded.Beatmaps[0].ControlLayout);
            Check("project reload restores enabled shortening per chart", shortening.Checked && slider.Value == 67
                && loaded.Beatmaps[0].ControlLayout.EndsWith(",1:67", StringComparison.Ordinal)
                && loaded.Beatmaps[1].ControlLayout.EndsWith(",0:25", StringComparison.Ordinal), "");
        }
    }
}
