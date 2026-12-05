using System;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Windows.Forms;
namespace StutterPro
{
    static partial class EngineTest
    {
        static bool FxPixelsEqual(Bitmap a, Bitmap b, Rectangle r)
        {
            r = Rectangle.Intersect(r, new Rectangle(Point.Empty, a.Size));
            for (int y = r.Top; y < r.Bottom; y++) for (int x = r.Left; x < r.Right; x++)
                if (a.GetPixel(x,y) != b.GetPixel(x,y)) return false;
            return true;
        }
        static int FxInk(Bitmap image, Rectangle r, Color background)
        {
            int count = 0;
            r = Rectangle.Intersect(r, new Rectangle(Point.Empty, image.Size));
            for (int y = r.Top; y < r.Bottom; y += 2) for (int x = r.Left; x < r.Right; x += 2)
                if (image.GetPixel(x,y).ToArgb() != background.ToArgb()) count++;
            return count;
        }
        static void RunSection_87()
        {
            TestPatternSliders();
            BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            string fixture = T304CreateFixture();
            T297Ctx c = fixture == null ? null : T298CreateContext(fixture);
            if (c == null) { Check("SV effects fixture", false, ""); return; }
            try
            {
                T303Refresh(c, 3000);
                CheckBox[] checks = (CheckBox[])Field(c.Mf, "_svEffectChecks", priv);
                TrackBar[] sliders = (TrackBar[])Field(c.Mf, "_svEffectSliders", priv);
                Check("SV effects default rows", checks.Length == 9 && checks[0].Checked && checks[1].Checked
                    && !checks[2].Checked && checks[0].Enabled && checks[1].Enabled && checks[2].Enabled
                    && checks[3].Checked && checks[3].Enabled && sliders[3].Value == 100
                    && !checks[4].Checked && checks[4].Enabled && sliders[4].Value == 100
                    && checks[5].Checked && checks[5].Enabled && sliders[5].Value == 100
                    && !checks[6].Checked && checks[6].Enabled && sliders[6].Value == 100
                    && !checks[7].Checked && checks[7].Enabled && sliders[7].Value == 100
                    && !checks[8].Checked && checks[8].Enabled && sliders[8].Value == 0
                    && sliders[0].Value == 100 && sliders[1].Value == 100 && sliders[2].Value == 100, "");
                TestAverageSpeedStylePersistence(c);
                string output = T307Sig(T307RuntimeBuild(c, "before effects"));
                bool baseVisible = c.Doc.SvBaseVisible;
                PreviewGeometrySnapshot geom = c.Prod.LastGeometry;
                Rectangle left = geom.FinalRect, right = geom.PatternRect, note = geom.NoteRect, overview = geom.OverviewRect;
                int coverY = (int)Math.Ceiling(c.Pv.JudgeLineTop + c.Pv.JudgeLineThickness);
                Rectangle lower = Rectangle.FromLTRB(note.Left + 2, coverY, note.Right - 2, note.Bottom - 2);
                Rectangle upper = Rectangle.FromLTRB(note.Left, note.Top, note.Right, coverY);
                using (Bitmap uncovered = T303Bitmap(c))
                {
                    checks[4].Checked = true;
                    using (Bitmap covered = T303Bitmap(c))
                        Check("bottom cover masks only the lower note track", lower.Height > 0
                            && !FxPixelsEqual(uncovered, covered, lower) && FxPixelsEqual(uncovered, covered, upper)
                            && FxPixelsEqual(uncovered, covered, left) && FxPixelsEqual(uncovered, covered, right), "");
                    sliders[4].Value = 50;
                    using (Bitmap half = T303Bitmap(c))
                        Check("bottom cover blends at intermediate opacity", !FxPixelsEqual(uncovered, half, lower), "");
                    sliders[4].Value = 0;
                    using (Bitmap zero = T303Bitmap(c))
                        Check("bottom cover zero opacity matches the disabled effect", FxPixelsEqual(uncovered, zero, lower), "");
                    checks[4].Checked = false;
                    sliders[4].Value = 100;
                }
                using (Bitmap on = T303Bitmap(c))
                {
                    checks[0].Checked = false; checks[1].Checked = false;
                    int paintCount = c.Prod.PaintCount;
                    using (Bitmap off = T303Bitmap(c))
                    {
                        PreviewGeometrySnapshot compact = c.Pv.BuildPatternGeometrySnapshot();
                        Check("SV effects unchecked left track releases its width", compact.FinalRect.Width == 0
                            && compact.NoteRect.Left == left.Left && compact.NoteRect.Width == note.Width && compact.PatternRect.Left < right.Left, "");
                        Check("SV effects visible baseline contains ink", FxInk(on,left,c.Pv.BackColor)>0 && FxInk(on,right,c.Pv.BackColor)>0, "");
                        Check("SV effects preserve overview pixels and timing", FxPixelsEqual(on,off,overview)
                            && compact.JudgeY == geom.JudgeY, "");
                        Check("SV effects hidden painter skipped", c.Prod.PaintCount == paintCount, "");
                        Point hit = new Point(right.Left+right.Width/2,right.Top+20);
                        bool hiddenHit = (bool)typeof(BeatmapPreview).GetMethod("IsPatternPoint",priv).Invoke(c.Pv,new object[]{hit});
                        Check("SV effects hidden hit disabled and focus cleared", !hiddenHit && !c.Pv.PatternFocusForTest && !c.Pv.PatternCaptureForTest, "");
                        Check("SV effects hidden sliders retain values", !sliders[0].Visible && !sliders[1].Visible && sliders[0].Value==100 && sliders[1].Value==100, "");
                        checks[0].Checked = true; checks[1].Checked = true; sliders[0].Value=0; sliders[1].Value=0;
                        using(Bitmap zero=T303Bitmap(c))
                        {
                            Check("SV effects zero keeps region size but leaves canvas pixels", FxInk(zero,left,c.Pv.BackColor) == 0
                                && FxInk(zero,right,c.Pv.BackColor) == 0 && c.Pv.StageRect == note, "");
                            Check("SV effects zero keeps checked and slider", checks[0].Checked && checks[1].Checked && sliders[0].Visible && sliders[1].Visible && !c.Pv.RightSvDrawing, "");
                            sliders[0].Value=50; sliders[1].Value=50;
                            using(Bitmap half=T303Bitmap(c))
                            {
                                long errors=0, tested=0;
                                foreach(Rectangle r in new Rectangle[]{left,right})
                                    for(int y=r.Top+2;y<r.Bottom-2;y+=7) for(int x=r.Left+2;x<r.Right-2;x+=7)
                                    {
                                        Color a=on.GetPixel(x,y),b=zero.GetPixel(x,y),h=half.GetPixel(x,y);
                                        tested++; if(Math.Abs(h.R-(a.R+b.R)/2)>3 || Math.Abs(h.G-(a.G+b.G)/2)>3 || Math.Abs(h.B-(a.B+b.B)/2)>3) errors++;
                                    }
                                Check("SV effects half opacity blended pixels", errors < Math.Max(2,tested/100), "errors="+errors+" samples="+tested);
                            }
                        }
                        sliders[0].Value=100;sliders[1].Value=100;
                        using(Bitmap restored=T303Bitmap(c)) Check("SV effects restored 100 exact pixels",FxPixelsEqual(on,restored,left)&&FxPixelsEqual(on,restored,right),"");
                    }
                    sliders[0].Value=99;
                    using(Bitmap edge=T303Bitmap(c)) { }
                    int cache=c.Pv.StaticCacheBuildCount;
                    foreach(int opacity in new int[]{75,50,1,0,1,50,99})
                    {
                        sliders[0].Value=opacity;
                        using(Bitmap intermediate=T303Bitmap(c)) { }
                    }
                    Check("SV effects intermediate opacity avoids static cache rebuild",c.Pv.StaticCacheBuildCount==cache,"");
                    checks[0].Checked=false;
                    using (Bitmap compact = T303Bitmap(c)) { }
                    cache = c.Pv.StaticCacheBuildCount;
                    foreach(int opacity in new int[]{100,50,0,100})
                    {
                        sliders[0].Value=opacity;
                        using(Bitmap hidden=T303Bitmap(c)) { }
                    }
                    Check("SV effects hidden opacity avoids static cache rebuild",c.Pv.StaticCacheBuildCount==cache,"");
                    checks[0].Checked=true;
                    using(Bitmap full=T303Bitmap(c)) Check("SV effects cached full opacity preserves original pixels",FxPixelsEqual(on,full,left),"");
                    Check("SV effects full opacity entry rebuilds once",c.Pv.StaticCacheBuildCount==cache+1,"");
                }
                Check("SV effects preserve geometry", c.Prod.LastGeometry.NoteRect==note && c.Prod.LastGeometry.FinalRect==left && c.Prod.LastGeometry.PatternRect==right && c.Prod.LastGeometry.JudgeY==geom.JudgeY, "");
                sliders[3].Value=0;
                using (Bitmap zero = T303Bitmap(c))
                    Check("overview zero opacity keeps its space and clears its pixels", c.Pv.StageRect == note
                        && FxInk(zero, overview, c.Pv.BackColor) == 0, "");
                sliders[3].Value=100;
                checks[3].Checked = false;
                checks[0].Checked = false;
                var compactNote = c.Pv.BuildPatternGeometrySnapshot();
                Check("overview and left SV off bring note region to the normal left padding", compactNote.NoteRect.Left == overview.Left
                    && compactNote.OverviewRect.Width == 0 && compactNote.FinalRect.Width == 0 && compactNote.JudgeY == geom.JudgeY, "");
                CheckBox[] baseChecks = (CheckBox[])Field(c.Mf,"_previewChecks",priv);
                baseChecks[0].Checked = false;
                var compactSv = c.Pv.BuildPatternGeometrySnapshot();
                Check("note and deviation off bring the right tracks to the left padding", compactSv.NoteRect.Width == 0
                    && compactSv.PatternRect.Left == overview.Left && compactSv.JudgeY == geom.JudgeY, "");
                checks[2].Checked = true;
                Check("deviation alone restores the note region", c.Pv.StageRect.Width == note.Width, "");
                CheckBox tails = (CheckBox)Field(c.Mf, "_averageSpeedTailsCheck", priv);
                var pointMethod = typeof(BeatmapPreview).GetMethod("AverageSpeedNotePoints", priv);
                var distinct = new System.Collections.Generic.HashSet<int>();
                foreach (OsuHitObject noteObject in c.Pv.Chart.HitObjects) distinct.Add(noteObject.Time);
                int heads = distinct.Count;
                foreach (OsuHitObject noteObject in c.Pv.Chart.HitObjects)
                    if (noteObject.IsLong && noteObject.EndTime > noteObject.Time) distinct.Add(noteObject.EndTime);
                Check("deviation defaults to the distinct union of heads and LN tails", tails.Checked
                    && ((System.Collections.ICollection)pointMethod.Invoke(c.Pv, null)).Count == distinct.Count, "");
                tails.Checked = false;
                string noTails = c.Mf.SerializeChartSidebarForDoc();
                Check("deviation tail switch removes the tail points and serializes independently", noTails.EndsWith(";speeddevtails=0")
                    && ((System.Collections.ICollection)pointMethod.Invoke(c.Pv, null)).Count == heads, "");
                c.Mf.ApplyChartSidebarLayout(noTails);
                Check("deviation disabled tails reload on the same chart", !tails.Checked && !c.Pv.AverageSpeedTails, "");
                c.Mf.ApplyChartSidebarLayout("");
                Check("SV effects default to visible for both SV tracks and overview",
                    checks[0].Checked && checks[1].Checked && checks[3].Checked &&
                    sliders[0].Value == 100 && sliders[1].Value == 100, "");
                checks[0].Checked=false;sliders[0].Value=37;sliders[1].Value=0;checks[3].Checked=false;sliders[3].Value=73;
                string layout=c.Mf.SerializeChartSidebarForDoc();
                Check("SV effects writes fifteen pairs", layout.EndsWith(",0:37,1:0,0:100,0:73,0:100,1:100,0:100,0:100,0:0")
                    && layout.Substring(layout.IndexOf("layers=")+7).Split(',').Length==GlobalSettings.PreviewEffectCount,layout);
                c.Mf.ApplyChartSidebarLayout("");
                c.Mf.ApplyChartSidebarLayout(layout);
                Check("SV effects roundtrip",!checks[0].Checked&&checks[1].Checked&&sliders[0].Value==37&&sliders[1].Value==0
                    && !checks[3].Checked && sliders[3].Value==73,"");
                c.Doc.ControlLayout=layout;
                string saved=Path.Combine(Path.GetTempPath(),"svfx_roundtrip.svproj");ProjectFile.Save(c.Project,saved);
                Doc loaded=ProjectFile.Load(saved);
                Check("SV effects project persistence",loaded.Beatmaps[0].ControlLayout==layout,"");
                Check("SV effects never alter base participation or composite",c.Doc.SvBaseVisible==baseVisible&&T307Sig(T307RuntimeBuild(c,"after effects"))==output,"");
                CheckBox[] old=(CheckBox[])Field(c.Mf,"_previewChecks",priv);
                checks[4].Checked = true;
                sliders[4].Value = 42;
                checks[6].Checked = true;
                sliders[6].Value = 51;
                string coverLayout = c.Mf.SerializeChartSidebarForDoc();
                c.Mf.ApplyChartSidebarLayout(layout);
                Check("chart layout restores the cover to off", !checks[4].Checked && sliders[4].Value == 100, "");
                c.Mf.ApplyChartSidebarLayout(coverLayout);
                old[0].Checked=false;
                Check("SV effects independent of note parent",checks[0].Enabled&&checks[1].Enabled,"");
                Check("bottom cover keeps its chart value while the parent is disabled", !checks[4].Enabled
                    && !sliders[4].Enabled && checks[4].Checked && sliders[4].Value == 42, "");
                Check("alignment hint keeps its chart value while the parent is disabled", !checks[6].Enabled
                    && !sliders[6].Enabled && checks[6].Checked && sliders[6].Value == 51, "");
                old[0].Checked = true;
                Check("bottom cover re-enables with the parent", checks[4].Enabled && sliders[4].Enabled, "");
                Check("alignment hint re-enables with the parent", checks[6].Enabled && sliders[6].Enabled
                    && c.Pv.NoteAlignmentVisible && Near(c.Pv.NoteAlignmentOpacity, .51, 1e-9), "");
                TestBookmarkEffects(c, checks[5]);
                TestLeftTrackControls(c, checks[0], checks[1]);
            }
            finally { T298Cleanup(c,fixture); }
            using(MainForm empty=new MainForm())
            {
                CheckBox[] checks=(CheckBox[])Field(empty,"_svEffectChecks",priv);
                Check("SV effects empty disabled",!checks[0].Enabled&&!checks[1].Enabled,"");
            }
        }

        static void TestAverageSpeedStylePersistence(T297Ctx c)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            Button line = (Button)Field(c.Mf, "_averageSpeedLineButton", priv);
            Button columns = (Button)Field(c.Mf, "_averageSpeedColumnsButton", priv);
            string defaultLayout = c.Mf.SerializeChartSidebarForDoc();
            Check("deviation defaults to columns without writing a style", c.Pv.AverageSpeedColumns
                && columns.AccessibleDescription == "当前样式" && !defaultLayout.Contains(";speeddev="), defaultLayout);

            line.PerformClick();
            string lineLayout = defaultLayout + ";speeddev=0:0:1:0:0:1";
            Check("deviation line selection captures an explicit style with default options", !c.Pv.AverageSpeedColumns
                && line.AccessibleDescription == "当前样式" && c.Doc.ControlLayout == lineLayout && c.Project.Dirty,
                c.Doc.ControlLayout);
            string saved = Path.Combine(Path.GetTempPath(), "deviation_style.svproj");
            ProjectFile.Save(c.Project, saved);
            c.Mf.ApplyChartSidebarLayout(defaultLayout);
            bool missingStyleDefaultsToColumns = c.Pv.AverageSpeedColumns;
            c.Mf.ApplyChartSidebarLayout(ProjectFile.Load(saved).Beatmaps[0].ControlLayout);
            Check("deviation saved line survives reopening after a layout without a style", missingStyleDefaultsToColumns
                && !c.Pv.AverageSpeedColumns && c.Mf.SerializeChartSidebarForDoc() == lineLayout, "");

            columns.PerformClick();
            ProjectFile.Save(c.Project, saved);
            c.Mf.ApplyChartSidebarLayout(lineLayout);
            c.Mf.ApplyChartSidebarLayout(ProjectFile.Load(saved).Beatmaps[0].ControlLayout);
            Check("deviation saved columns survive reopening after switching back", c.Pv.AverageSpeedColumns
                && c.Doc.ControlLayout == defaultLayout && c.Mf.SerializeChartSidebarForDoc() == defaultLayout, "");

            foreach (string style in new[] { "0", "1" })
            {
                string sixFields = ";speeddev=" + style + ":1:2:0.5:1:3;speeddevtails=0";
                c.Mf.ApplyChartSidebarLayout(defaultLayout + sixFields);
                Check("deviation restores explicit six-field style " + style, c.Pv.AverageSpeedColumns == (style == "1")
                    && c.Pv.SerializeAverageSpeedSettings() == sixFields, c.Pv.SerializeAverageSpeedSettings());
            }
            c.Mf.ApplyChartSidebarLayout(defaultLayout + ";speeddev=0:1:250:300;speeddevtails=0");
            Check("deviation defaults unsupported range fields and restores the independent tail setting",
                c.Pv.AverageSpeedColumns && c.Pv.SerializeAverageSpeedSettings() == ";speeddevtails=0",
                c.Pv.SerializeAverageSpeedSettings());
            c.Mf.ApplyChartSidebarLayout(defaultLayout + ";speeddev=:1:2:0.5:1:3;speeddevtails=0");
            Check("deviation missing style defaults to columns and keeps other settings", c.Pv.AverageSpeedColumns
                && c.Pv.SerializeAverageSpeedSettings() == ";speeddev=1:1:2:0.5:1:3;speeddevtails=0", "");
            c.Mf.ApplyChartSidebarLayout(defaultLayout);
        }

        static void TestBookmarkEffects(T297Ctx c, CheckBox effect)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            T303Refresh(c, 1500);
            Rectangle[] buttons = (Rectangle[])Field(c.Pv, "_bookmarkButtons", priv);
            Rectangle track = (Rectangle)Field(c.Pv, "_timeline", priv);
            Check("bookmark buttons fit between time and timeline", buttons[0].Width > 0 && buttons[2].Right < track.Left, "");
            c.Pv.SeekMappingTime(1234.125);
            ClickBookmarkButton(c.Pv, buttons[1]);
            c.Pv.SeekMappingTime(2345.875);
            ClickBookmarkButton(c.Pv, buttons[1]);
            ClickBookmarkButton(c.Pv, buttons[0]);
            bool prev = c.Pv.JudgeTimeExact == 1234.125;
            ClickBookmarkButton(c.Pv, buttons[2]);
            Check("bookmark navigation uses adjacent marks in chronological order",
                prev && c.Pv.JudgeTimeExact == 2345.875 && c.Doc.Bookmarks.Length == 2
                && c.Doc.Bookmarks[0] == 1234.125 && c.Doc.Bookmarks[1] == 2345.875, "");

            c.Pv.SeekMappingTime(1000);
            using (Bitmap visible = T303Bitmap(c))
            {
                effect.Checked = false;
                using (Bitmap hidden = T303Bitmap(c))
                {
                    var marks = new Rectangle(track.Left, track.Top + 1, track.Width, c.Pv.AxisRect.Bottom-track.Top-2);
                    var position = typeof(BeatmapPreview).GetMethod("TimelineXOf", priv);
                    int x = (int)position.Invoke(c.Pv, new object[] { 1234.125 });
                    int y = marks.Top + marks.Height / 2;
                    int cyan = Color.FromArgb(57, 106, 162).ToArgb();
                    bool stageChanged = !FxPixelsEqual(visible, hidden, c.Pv.StageRect);
                    bool marksPreserved = FxPixelsEqual(visible, hidden, marks);
                    Check("bookmark effect switches canvas lines and preserves timeline markers",
                        stageChanged && marksPreserved && visible.GetPixel(x, y).ToArgb() == cyan
                        && visible.GetPixel(x + 1, y).ToArgb() != cyan,
                        "stageChanged=" + stageChanged + " marksPreserved=" + marksPreserved + " marker=" + visible.GetPixel(x, y));
                }
            }
            string saved = Path.Combine(Path.GetTempPath(), "preview-bookmarks.svproj");
            ProjectFile.Save(c.Project, saved);
            BeatmapDoc reloaded = ProjectFile.Load(saved).Beatmaps[0];
            Check("bookmarks and line effect persist separately in the chart document", reloaded.Bookmarks.Length == 2
                && reloaded.Bookmarks[0] == 1234.125 && reloaded.Bookmarks[1] == 2345.875
                && reloaded.ControlLayout.Split(new[] { "layers=" }, StringSplitOptions.None)[1].Split(';')[0].Split(',')[11] == "0:100", "");
            ClickBookmarkButton(c.Pv, buttons[2]);
            ClickBookmarkButton(c.Pv, buttons[1]);
            Check("toggle at the current bookmark deletes just that mark", c.Doc.Bookmarks.Length == 1
                && c.Doc.Bookmarks[0] == 2345.875 && reloaded.Bookmarks.Length == 2, "");
            effect.Checked = true;
        }

        static void ClickBookmarkButton(BeatmapPreview preview, Rectangle rect)
        {
            RaiseMouse(preview, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, rect.Left + rect.Width / 2, rect.Top + rect.Height / 2, 0));
        }

        static void TestLeftTrackControls(T297Ctx c, CheckBox left, CheckBox right)
        {
            const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            left.Checked = right.Checked = true;
            c.Doc.SvLayers.Clear();
            c.Doc.SvBaseVisible = true;
            c.Pv.SetChart(OsuChart.Parse("osu file format v14\n[General]\nMode:3\n[Difficulty]\nCircleSize:4\n"
                + "[TimingPoints]\n0,500,4,0,0,100,1,0\n0,-80,4,0,0,100,0,0\n1500,-100,4,0,0,100,0,0\n"
                + "[HitObjects]\n64,192,5000,1,0,0:0:0:0:\n"));
            T303Refresh(c, 1000);
            Rectangle green = c.Pv.GreenColumnRect;
            int neutral = c.Pv.OutputSvXForDisplay(1);
            var baseScale = (SvTrackScale)Field(c.Prod, "_lastBaseScale", priv);
            Check("low-SV auto range reaches 2 on output and the right read-only track",
                c.Pv.OutputSvXForDisplay(0) == green.Left && c.Pv.OutputSvXForDisplay(2) == green.Right - 1
                && Math.Abs(neutral - green.Left - (green.Width - 1) / 2.0) <= 1
                && baseScale != null && baseScale.MinSv == 0 && baseScale.MaxSv == 2, "");
            int redReference = c.Pv.TempoXForBpm(120);
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, green.Right - 4, green.Top + 3, 0));
            object[] railArgs = { 1, Rectangle.Empty, Rectangle.Empty, Rectangle.Empty };
            var railMethod = typeof(BeatmapPreview).GetMethod("TryLeftTrackScrollbar", priv);
            bool shown = (bool)railMethod.Invoke(c.Pv, railArgs);
            Rectangle row = (Rectangle)railArgs[1];
            int zoomed = c.Pv.OutputSvXForDisplay(1);
            RaiseMouse(c.Pv, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0, row.Left + row.Width / 2, row.Top + 1, -120));
            Check("left output zoom and pan use their own proportional scrollbar",
                shown && zoomed > neutral && c.Pv.OutputSvXForDisplay(1) < zoomed && c.Pv.TempoXForBpm(120) == redReference
                && c.Pv.TimeAtJudgeLine == 1000, "");
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, green.Left + 4, green.Top + 3, 0));
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, green.Left + green.Width / 2, green.Top + 3, 0));
            Check("left output log uses the minimum positive value and upper bound 2",
                !(bool)railMethod.Invoke(c.Pv, railArgs) && c.Pv.OutputSvXForDisplay(1) == green.Left
                && c.Pv.OutputSvXForDisplay(2) == green.Right - 1, "");
        }
    }
}
