using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;
using StutterPro.GpuPreview;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags BvpPrivate = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;

        sealed class BvpPreview : BeatmapPreview
        {
            internal void Down(Point point) { OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)); }
            internal void MovePointer(Point point) { OnMouseMove(new MouseEventArgs(MouseButtons.Left, 0, point.X, point.Y, 0)); }
            internal void Up(Point point) { OnMouseUp(new MouseEventArgs(MouseButtons.Left, 1, point.X, point.Y, 0)); }
        }

        static object BvpGet(object value, string name)
        {
            for (Type type = value.GetType(); type != null; type = type.BaseType)
            {
                FieldInfo field = type.GetField(name, BvpPrivate);
                if (field != null) return field.GetValue(value);
            }
            throw new MissingFieldException(name);
        }

        static object BvpCall(object value, string name, params object[] args)
        {
            for (Type type = value.GetType(); type != null; type = type.BaseType)
            {
                MethodInfo method = type.GetMethod(name, BvpPrivate);
                if (method != null) return method.Invoke(value, args);
            }
            throw new MissingMethodException(name);
        }

        static Point BvpCenter(Rectangle rectangle)
        { return new Point(rectangle.Left + rectangle.Width / 2, rectangle.Top + rectangle.Height / 2); }

        static void BvpClick(BvpPreview preview, Rectangle rectangle)
        { Point point = BvpCenter(rectangle); preview.Down(point); preview.Up(point); }

        static void TestBeatVisualPolish()
        {
            Console.WriteLine("---- 98. Beat preview visual polish ----");
            string oldProbe = Environment.GetEnvironmentVariable("SP_GPU_PREVIEW_PROBE");
            try
            {
                Environment.SetEnvironmentVariable("SP_GPU_PREVIEW_PROBE", "0");
                using (var preview = new BvpPreview())
                {
                    preview.SetChart(OsuChart.Parse(OaChart("0,500,4,0,0,100,1,0\n", "64,192,30000,1,0,0:0:0:0:\n")));
                    Size[] sizes = { new Size(320, 480), new Size(640, 720), new Size(960, 720),
                        new Size(1920, 1440), new Size(2560, 1440), new Size(1401, 967) };
                    foreach (Size size in sizes)
                    {
                        preview.ClientSize = size;
                        preview.RecalcLayout();
                        Rectangle axis = (Rectangle)BvpGet(preview, "_axis");
                        Rectangle play = (Rectangle)BvpGet(preview, "_playBtn");
                        Rectangle speed = preview.SpeedTrackRect;
                        Rectangle label = (Rectangle)BvpGet(preview, "_speedLabel");
                        Check("BVP axis order and bounded speed " + size, axis.Contains(play) && axis.Contains(label)
                            && speed.Left >= play.Right && label.Left > speed.Right
                            && preview.TimelineHitRect.Right <= play.Left, "play=" + play + " speed=" + speed);
                        Check("BVP normal speed is 1.5 times 80 or contracts " + size,
                            speed.Width <= preview.PreviewLayoutPixel(120) && speed.Width >= preview.PreviewLayoutPixel(24)
                            && (size.Width < size.Height * 4 / 3 || speed.Width == preview.PreviewLayoutPixel(120)), "width=" + speed.Width);
                        GpuPreviewViewport viewport;
                        GpuPreviewViewport.TryCreate(size, out viewport);
                        float expected = GpuTextAtlas.PixelSize(BeatmapPreview.PreviewTextPixels, viewport.TargetHeight)
                            * size.Height / (float)viewport.TargetHeight;
                        Font labels = preview.PreviewLabelFont, numbers = preview.PreviewNumberFont;
                        Check("BVP GDI and GPU share font size " + size, Math.Abs(labels.Size - expected) < .01
                            && Math.Abs(numbers.Size - expected) < .01 && labels.Unit == GraphicsUnit.Pixel
                            && labels.FontFamily.Name == "Segoe UI" && numbers.FontFamily.Name == "Consolas", "pixels=" + expected);
                        Check("BVP stable font cache " + size, object.ReferenceEquals(labels, preview.PreviewLabelFont)
                            && object.ReferenceEquals(numbers, preview.PreviewNumberFont), "");
                        using (var image = new Bitmap(size.Width, size.Height))
                        using (Graphics graphics = Graphics.FromImage(image))
                            BvpCall(preview, "OnPaint", new PaintEventArgs(graphics, preview.ClientRectangle));
                        var geometry = preview.BuildPatternGeometrySnapshot();
                        using (var atlas = new GpuTextAtlas())
                        {
                            var mesh = new GpuMeshFrame(); uint clear;
                            Check("BVP GPU frame and cold geometry " + size,
                                preview.TryBuildGpuFrame(viewport, mesh, atlas, out clear) && !mesh.Overflowed, "vertices=" + mesh.VertexCount);
                            var warm = preview.BuildPatternGeometrySnapshot();
                            Check("BVP cached geometry matches GDI " + size, geometry.NoteRect == warm.NoteRect
                                && geometry.FinalRect == warm.FinalRect && geometry.JudgeY == warm.JudgeY, "");
                        }
                    }
                    preview.ClientSize = new Size(1280, 900);
                    preview.RecalcLayout();
                    Rectangle speedTrack = preview.SpeedTrackRect;
                    Point start = BvpCenter(speedTrack), end = new Point(speedTrack.Right, start.Y);
                    preview.Down(start);
                    double middleSpeed = preview.PlaybackSpeed;
                    preview.MovePointer(end); preview.Up(end);
                    Check("BVP speed drag remains functional", middleSpeed < 1 && preview.PlaybackSpeed == 1 && !preview.Capture,
                        "middle=" + middleSpeed + " end=" + preview.PlaybackSpeed);
                    preview.ScrollToTime(1000);
                    Rectangle[] bookmarkButtons = (Rectangle[])BvpGet(preview, "_bookmarkButtons");
                    BvpClick(preview, bookmarkButtons[1]);
                    preview.ScrollToTime(2000); BvpClick(preview, bookmarkButtons[1]);
                    BvpClick(preview, bookmarkButtons[0]);
                    Check("BVP bookmark add and previous", preview.Bookmarks.Length == 2 && preview.JudgeTimeExact == 1000, "");
                    BvpClick(preview, bookmarkButtons[2]); BvpClick(preview, bookmarkButtons[1]);
                    Check("BVP bookmark next and remove", preview.JudgeTimeExact == 2000 && preview.Bookmarks.Length == 1, "");
                    Rectangle red = (Rectangle)BvpGet(preview, "_redColumn");
                    Rectangle green = (Rectangle)BvpGet(preview, "_greenColumn");
                    Rectangle redTitle = (Rectangle)BvpCall(preview, "LeftTrackTitle", red);
                    Rectangle greenTitle = (Rectangle)BvpCall(preview, "LeftTrackTitle", green);
                    Point redMode = new Point(red.Left + red.Width / 2, (red.Top + redTitle.Top) / 2);
                    Point greenMode = new Point(green.Left + green.Width / 2, (green.Top + greenTitle.Top) / 2);
                    BvpCall(preview, "UpdatePreviewControlsHover", redMode);
                    int first = (int)BvpGet(preview, "_previewControlsHoverKey");
                    int firstSignature = (int)BvpCall(preview, "ComputeDynamicSignature");
                    BvpCall(preview, "UpdatePreviewControlsHover", greenMode);
                    Check("BVP same tooltip moving tracks changes hover cache key", first > 0
                        && first != (int)BvpGet(preview, "_previewControlsHoverKey")
                        && firstSignature != (int)BvpCall(preview, "ComputeDynamicSignature"), "");
                    string beforeHint = (string)BvpCall(preview, "LeftTrackTooltipAt", redMode);
                    preview.Down(redMode); preview.Up(redMode);
                    Check("BVP left mode glyph uses existing hit", beforeHint != (string)BvpCall(preview, "LeftTrackTooltipAt", redMode), "");
                    preview.SetAverageSpeedEffect(true, 1);
                    object menu = BvpCall(preview, "GetAverageSpeedMenu");
                    Rectangle scale = (Rectangle)BvpGet(menu, "Scale");
                    string beforeSettings = preview.SerializeAverageSpeedSettings();
                    BvpClick(preview, scale);
                    Check("BVP average mode glyph keeps existing toggle", beforeSettings != preview.SerializeAverageSpeedSettings(), "");
                }
                using (var empty = new BvpPreview())
                using (var atlas = new GpuTextAtlas())
                {
                    empty.Size = new Size(960, 720); empty.RecalcLayout();
                    GpuPreviewViewport viewport; GpuPreviewViewport.TryCreate(empty.ClientSize, out viewport);
                    uint clear; var mesh = new GpuMeshFrame();
                    Check("BVP empty remains explicit GDI fallback", !empty.TryBuildGpuFrame(viewport, mesh, atlas, out clear), "");
                    Check("BVP empty bookmark remains disabled", !empty.ToggleBookmark() && !empty.JumpBookmark(1), "");
                    using (var bitmap = new Bitmap(960, 720)) using (Graphics graphics = Graphics.FromImage(bitmap))
                        BvpCall(empty, "OnPaint", new PaintEventArgs(graphics, empty.ClientRectangle));
                }
                BvpTestHeaderCache();
                BvpTestGlyphs();
                BvpTestBookmarkIcons();
            }
            finally { Environment.SetEnvironmentVariable("SP_GPU_PREVIEW_PROBE", oldProbe); }
        }

        static void BvpTestHeaderCache()
        {
            string fixture = T304CreateFixture();
            T297Ctx context = fixture == null ? null : T298CreateContext(fixture);
            Check("BVP production header fixture", context != null, "");
            if (context == null) return;
            try
            {
                T303Refresh(context, 3000);
                PreviewGeometrySnapshot geometry = context.Pv.BuildPatternGeometrySnapshot();
                BvpCall(context.Prod, "PrepareGpuPatternHeaderStates", geometry);
                int revision = (int)BvpGet(context.Prod, "_gpuHeaderRevision");
                int index = 1;
                string id = geometry.Tracks[index].TrackId;
                Array buttons = (Array)BvpGet(context.Prod, "_gpuHeaderButtons");
                bool before = (bool)BvpGet(buttons.GetValue(index, (int)PatternHeaderButtonKind.Log), "Log");
                BvpCall(context.Prod, "AdjustTrackScale", id, 2);
                BvpCall(context.Prod, "PrepareGpuPatternHeaderStates", geometry);
                buttons = (Array)BvpGet(context.Prod, "_gpuHeaderButtons");
                bool after = (bool)BvpGet(buttons.GetValue(index, (int)PatternHeaderButtonKind.Log), "Log");
                Check("BVP same geometry GPU header refreshes after mode toggle", before != after
                    && revision != (int)BvpGet(context.Prod, "_gpuHeaderRevision"), "track=" + id);
                BvpCall(context.Prod, "PrepareGpuPatternHeaderStates", geometry);
                Check("BVP warm GPU header retains same mode", after == (bool)BvpGet(
                    ((Array)BvpGet(context.Prod, "_gpuHeaderButtons")).GetValue(index, (int)PatternHeaderButtonKind.Log), "Log"), "");
            }
            finally { context.Mf.Dispose(); }
        }

        static void BvpTestGlyphs()
        {
            foreach (int percent in new[] { 100, 125, 150, 175, 200 })
            {
                float unit = percent / 100f;
                var button = new Rectangle(0, 0, (int)(28 * unit), (int)(24 * unit));
                GpuPreviewViewport viewport; GpuPreviewViewport.TryCreate(new Size(960, 720), out viewport);
                foreach (PreviewControlGlyphKind kind in Enum.GetValues(typeof(PreviewControlGlyphKind)))
                {
                    RectangleF fit = PreviewControlGlyph.Fit(button, unit);
                    var mesh = new GpuMeshFrame(); mesh.Begin(960, 720);
                    PreviewControlGlyph.DrawGpu(viewport, mesh, button, kind, unit, Color.White);
                    using (var bitmap = new Bitmap(button.Width, button.Height))
                    using (Graphics graphics = Graphics.FromImage(bitmap))
                    {
                        graphics.Clear(Color.Black);
                        PreviewControlGlyph.Draw(graphics, button, kind, unit, Color.White);
                        Check("BVP shared glyph bounds and visible strokes " + kind + "/" + percent,
                            button.Contains(Rectangle.Ceiling(fit)) && mesh.VertexCount > 0
                            && FxInk(bitmap, button, Color.Black) > 0, "vertices=" + mesh.VertexCount);
                    }
                }
            }
        }

        static void BvpTestBookmarkIcons()
        {
            foreach (int size in new[] { 18, 24, 30, 36, 42 })
            using (var atlas = new GpuTextAtlas())
            {
                atlas.BeginFrame(720);
                var mesh = new GpuMeshFrame(); mesh.Begin(200, 80);
                for (int action = 0; action < 3; action++)
                {
                    using (var image = new Bitmap(size, size))
                    using (Graphics graphics = Graphics.FromImage(image))
                    {
                        BookmarkGlyph.Draw(graphics, new Rectangle(0, 0, size, size), action, false, Color.White);
                        int ink = 0, fractional = 0;
                        for (int y = 0; y < size; y++) for (int x = 0; x < size; x++)
                        {
                            int alpha = image.GetPixel(x, y).A;
                            if (alpha > 0) ink++;
                            if (alpha > 0 && alpha < 255) fractional++;
                        }
                        Check("BVP bookmark path has AA coverage " + action + "/" + size, ink > 0 && fractional > 0, "fractional=" + fractional);
                    }
                    int variant = action == 2 ? 3 : action;
                    atlas.AddVectorGlyph(mesh, variant, new Rectangle(10 + action * 50, 10, size, size), 0xffffffff, BookmarkGlyph.Coverage[variant]);
                }
                int rasterized = atlas.RasterizationCount;
                for (int action = 0; action < 3; action++)
                {
                    int variant = action == 2 ? 3 : action;
                    atlas.AddVectorGlyph(mesh, variant, new Rectangle(10 + action * 50, 10, size, size), 0xff40d0b0, BookmarkGlyph.Coverage[variant]);
                }
                byte[] pixels = (byte[])BvpGet(atlas, "_pixels");
                int partial = 0;
                for (int i = 3; i < pixels.Length; i += 4) if (pixels[i] > 0 && pixels[i] < 255) partial++;
                Check("BVP GPU bookmark AA and recolor reuse " + size, partial > 0 && rasterized == 3
                    && atlas.RasterizationCount == rasterized && mesh.VertexCount == 36, "raster=" + rasterized + " partial=" + partial);
                atlas.BeginFrame(720);
                atlas.AddVectorGlyph(mesh, 2, new Rectangle(60, 10, size, size), 0xffffffff, BookmarkGlyph.Coverage[2]);
                Check("BVP remove state is a distinct cached vector " + size, atlas.RasterizationCount == rasterized + 1, "");
            }
        }
    }
}
