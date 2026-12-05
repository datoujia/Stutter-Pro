using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        [DllImport("user32.dll")] static extern bool SetKeyboardState(byte[] state);
        sealed class G1PaintProbe : BeatmapPreview
        {
            public Graphics LastPaintGraphics;
            public Rectangle LastPaintClip;
            public Bitmap Canvas;
            public G1PaintProbe() { Size = new Size(900, 620); }
            protected override void OnPaint(PaintEventArgs e)
            {
                LastPaintGraphics = e.Graphics;
                LastPaintClip = e.ClipRectangle;
                base.OnPaint(e);
            }
            new public Bitmap Paint(Rectangle clip)
            {
                if (Canvas == null || Canvas.Width != Math.Max(1, Width) || Canvas.Height != Math.Max(1, Height))
                {
                    if (Canvas != null) Canvas.Dispose();
                    Canvas = new Bitmap(Math.Max(1, Width), Math.Max(1, Height));
                }
                using (Graphics g = Graphics.FromImage(Canvas))
                {
                    g.SetClip(clip);
                    PaintEventArgs e = new PaintEventArgs(g, clip);
                    LastPaintGraphics = g;
                    LastPaintClip = clip;
                    base.OnPaint(e);
                }
                return new Bitmap(Canvas);
            }
            new public void MouseDown(MouseEventArgs e) { base.OnMouseDown(e); }
            new public void MouseMove(MouseEventArgs e) { base.OnMouseMove(e); }
            new public void MouseUp(MouseEventArgs e) { base.OnMouseUp(e); }
            new public void MouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); }
            public void CaptureChanged() { base.OnMouseCaptureChanged(EventArgs.Empty); }
            public void LostFocusProbe() { base.OnLostFocus(EventArgs.Empty); }
            public void MouseLeaveProbe() { base.OnMouseLeave(EventArgs.Empty); }
            public void KeyDownProbe(Keys key) { base.OnKeyDown(new KeyEventArgs(key)); }
            public bool IsInputKeyProbe(Keys key) { return base.IsInputKey(key); }
            public bool ProcessDialogKeyProbe(Keys key) { return base.ProcessDialogKey(key); }
        }

        sealed class G1TestPainter : ISvPatternPainter
        {
            public int PaintCount, DownCount, MoveCount, UpCount, WheelCount, KeyCount, CaptureCount, DetachCount, FocusSetCount, HoverClearCount, TransientLostCount;
            public bool DragActive, PatternCaptureActive, HoverActive, TooltipActive;
            public PreviewPaintFrame LastFrame;
            public PreviewGeometrySnapshot LastGeometry;
            public PreviewGridSnapshot LastGrid;
            public PreviewLineSnapshot LastLines;
            public Graphics LastGraphics;
            public bool LastPatternHit;
            public Color FillColor = Color.Red;
            public bool HandlePointer = true;
            public bool LastWheelShift;
            public bool HandleKey = true;
            public void PaintDynamic(Graphics g, PreviewPaintFrame frame, PreviewGeometrySnapshot geometry,
                PreviewGridSnapshot grid, PreviewLineSnapshot lines)
            {
                PaintCount++;
                LastFrame = frame; LastGeometry = geometry; LastGrid = grid; LastLines = lines; LastGraphics = g;
                if (!geometry.PatternRect.IsEmpty)
                {
                    Color c = frame.EmptyReason == PreviewEmptyReason.None ? FillColor : Color.Lime;
                    using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, geometry.PatternRect);
                }
            }
            public bool TryHandlePointer(PreviewPatternPointerEvent e)
            {
                if (e.Kind == PreviewPatternPointerKind.Wheel) { WheelCount++; LastWheelShift = e.Shift; }
                else if (e.Kind == PreviewPatternPointerKind.Down) DownCount++;
                else if (e.Kind == PreviewPatternPointerKind.Move) MoveCount++;
                else if (e.Kind == PreviewPatternPointerKind.Up) UpCount++;
                else if (e.Kind == PreviewPatternPointerKind.CaptureChanged) CaptureCount++;
                LastPatternHit = e.PatternHit;
                return HandlePointer;
            }
            public bool TryHandleKey(PreviewPatternKeyEvent e)
            {
                KeyCount++;
                return HandleKey;
            }
            public void SetPatternFocus(bool focused) { FocusSetCount++; }
            public void ClearPatternHover() { HoverClearCount++; HoverActive = false; TooltipActive = false; }
            public void OnPatternTransientLost()
            {
                TransientLostCount++;
                DragActive = false; PatternCaptureActive = false; HoverActive = false; TooltipActive = false;
            }
            public void OnPatternDetached() { DetachCount++; }
        }

        const string G1_PATTERN_CHART =
            "osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n" +
            "[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n500,-50,4,0,0,100,0,0\r\n" +
            "[HitObjects]\r\n64,192,600,1,0,0:0:0:0:\r\n192,192,1200,1,0,0:0:0:0:\r\n" +
            "256,192,1800,128,0,2600:0:0:0:0:\r\n320,192,2400,1,0,0:0:0:0:\r\n";

        static string MakeLargePatternChart(int notes)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("osu file format v14\r\n[General]\r\nMode: 3\r\n[Difficulty]\r\nCircleSize:4\r\n");
            sb.Append("[TimingPoints]\r\n0,500,4,0,0,100,1,0\r\n500,-50,4,0,0,100,0,0\r\n[HitObjects]\r\n");
            for (int i = 0; i < notes; i++)
            {
                long t = 100 + (long)i * 50;
                sb.Append((64 + (i % 4) * 64).ToString() + ",192," + t.ToString()
                    + ",1,0,0:0:0:0:\r\n");
            }
            return sb.ToString();
        }

        static void RunSection_70()
        {
            Console.WriteLine("---- 70. G1sync 同画布接口/actual paint ----");
            G1PaintProbe pv = null;
            G1TestPainter painter = null;
            try
            {
                pv = new G1PaintProbe();
                pv.NoteLinesVisible = true;
                pv.NoteTailLinesVisible = true;
                pv.SetPatternBoundsForTest(new Rectangle(pv.Width - 180, 80, 140, 320));
                Check("g1sync: no painter Tab/arrow keep base input-key behavior",
                    !pv.IsInputKeyProbe(Keys.Tab) && !pv.IsInputKeyProbe(Keys.Left), "");
                Check("g1sync: test chart loads", pv.LoadBeatmapText(G1_PATTERN_CHART),
                    pv.LastError);
                painter = new G1TestPainter();
                pv.AttachPatternPainter(painter);
                Check("g1sync: painter unfocused Tab/arrow keep base input-key behavior",
                    !pv.IsInputKeyProbe(Keys.Tab) && !pv.IsInputKeyProbe(Keys.Left), "");
                long before = pv.ActualPaintId;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest))
                {
                }
                Check("g1sync: actualPaintId and same Graphics/geometry",
                    pv.ActualPaintId == before + 1 && painter.PaintCount == 1
                    && painter.LastFrame != null && painter.LastFrame.ActualPaintId == pv.ActualPaintId
                    && object.ReferenceEquals(painter.LastGraphics, pv.LastPaintGraphics),
                    "id=" + pv.ActualPaintId + " before=" + before + " paint=" + painter.PaintCount + " sameG=" + (painter.LastGraphics == null ? "null" : object.ReferenceEquals(painter.LastGraphics, pv.LastPaintGraphics).ToString()) + " frame=" + (painter.LastFrame == null ? "null" : painter.LastFrame.ActualPaintId.ToString()));
                Check("g1sync: valid grid snapshot current id/one BuildGridLines",
                    painter.LastGrid != null && painter.LastGrid.HasValidLines
                    && painter.LastGrid.ActualPaintId == pv.ActualPaintId
                    && painter.LastGrid.GridSnapshotId == pv.ActualPaintId,
                    painter.LastGrid == null ? "null" : painter.LastGrid.EmptyReason.ToString());
                Check("g1sync: line snapshot from existing note/tail data",
                    painter.LastLines != null && painter.LastLines.RenderNotes
                    && painter.LastLines.NotePrimitives != null
                    && painter.LastLines.NotePrimitives.Count > 0,
                    painter.LastLines == null ? "null" : painter.LastLines.NotePrimitives.Count.ToString());
                Check("g1sync: geometry frame grid count is per-paint (1)",
                    painter.LastFrame.BuildGridLinesCalls == 1, "calls=" + painter.LastFrame.BuildGridLinesCalls);
                PatternTrack base0 = painter.LastGeometry.Tracks[0];
                bool baseHeaderOk = base0.HeaderRow1Rect.Top == base0.Rect.Top
                    && base0.HeaderRow1Rect.Bottom == base0.HeaderRow2Rect.Top
                    && base0.HeaderRow2Rect.Bottom == base0.HeaderTitleRect.Top
                    && base0.HeaderTitleRect.Bottom <= base0.Rect.Bottom
                    && base0.HeaderButtonRect.Equals(base0.HeaderVisibleRect)
                    && base0.HeaderRow1Rect.Width == base0.Rect.Width
                    && base0.HeaderRow2Rect.Width == base0.Rect.Width
                    && base0.HeaderTitleRect.Width == base0.Rect.Width;
                bool baseRangeOk = base0.RangeAnchorRect.IsEmpty
                    || (base0.RangeAnchorRect.Left == base0.Rect.Left
                        && base0.RangeAnchorRect.Width == base0.Rect.Width
                        && base0.RangeAnchorRect.Top >= base0.Rect.Top + base0.HeaderHeight
                        && base0.RangeAnchorRect.Bottom <= painter.LastGeometry.JudgeY
                        && base0.RangeAnchorRect.Bottom <= base0.Rect.Bottom);
                Check("g1sync: default patternRect has one base track",
                    painter.LastGeometry.Tracks.Length == 1
                    && base0.Kind == PatternTrackKind.OsuBase
                    && base0.TrackId == "base"
                    && base0.Rect.Left == pv.PatternBoundsForTest.Left
                    && base0.Rect.Top == pv.PatternBoundsForTest.Top
                    && base0.Rect.Height == pv.PatternBoundsForTest.Height
                    && base0.Rect.Width > 0
                    && painter.LastGeometry.PatternViewportWidth == pv.PatternBoundsForTest.Width
                    && painter.LastGeometry.PatternContentWidth == base0.Rect.Width
                    && baseHeaderOk && baseRangeOk
                    && painter.LastGeometry.TrackAtContent(new Point(pv.PatternBoundsForTest.Left + 10, pv.PatternBoundsForTest.Top + 100)) == base0
                    && painter.LastGeometry.TrackAtHeaderContent(new Point(pv.PatternBoundsForTest.Left + 10, pv.PatternBoundsForTest.Top + 5)) == base0
                    && painter.LastGeometry.TrackAtContent(new Point(-9999, -9999)) == null,
                    "tracks=" + painter.LastGeometry.Tracks.Length + " header=" + baseHeaderOk + " range=" + baseRangeOk);

                int staticPaint = painter.PaintCount;
                using (Bitmap b = pv.Paint(new Rectangle(0, 0, 1, 1)))
                {
                }
                Check("g1sync: pure static OnPaint does not call pattern",
                    painter.PaintCount == staticPaint, "paint=" + painter.PaintCount);

                // pattern clip always forces dynamic
                long revBeforePattern = painter.LastGeometry.GeometryRevision;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest))
                {
                }
                Check("g1sync: pattern clip forces one dynamic paint",
                    painter.PaintCount == staticPaint + 1, "paint=" + painter.PaintCount);
                Check("g1sync: geometry revision stable without geometry change",
                    painter.LastGeometry.GeometryRevision == revBeforePattern,
                    "rev=" + painter.LastGeometry.GeometryRevision);

                // per-track geometry seam: 3 horizontal tracks (base + 2 layers), W wide/no gap/base at left
                pv.PatternTrackCountForTest = 3;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                PreviewGeometrySnapshot multi = painter.LastGeometry;
                PatternTrack baseTrack = multi.Tracks[0];
                PatternTrack layer1 = multi.Tracks[1];
                PatternTrack layer2 = multi.Tracks[2];
                int tw = baseTrack.Rect.Width;
                bool multiHeaderOk = true;
                bool multiRangeOk = true;
                for (int i = 0; i < multi.Tracks.Length; i++)
                {
                    PatternTrack t = multi.Tracks[i];
                    if (t.HeaderRow1Rect.Top != t.Rect.Top
                        || t.HeaderRow1Rect.Bottom != t.HeaderRow2Rect.Top
                        || t.HeaderRow2Rect.Bottom != t.HeaderTitleRect.Top
                        || !t.HeaderButtonRect.Equals(t.HeaderVisibleRect)
                        || t.HeaderRow1Rect.Width != t.Rect.Width
                        || t.HeaderRow2Rect.Width != t.Rect.Width
                        || t.HeaderTitleRect.Width != t.Rect.Width
                        || t.HeaderTitleRect.Bottom > t.Rect.Bottom
                        || t.HeaderRow1Rect.Left != t.Rect.Left)
                        multiHeaderOk = false;
                    if (!t.RangeAnchorRect.IsEmpty)
                    {
                        if (t.RangeAnchorRect.Left != t.Rect.Left
                            || t.RangeAnchorRect.Width != t.Rect.Width
                            || t.RangeAnchorRect.Top < t.Rect.Top + t.HeaderHeight
                            || t.RangeAnchorRect.Bottom > multi.JudgeY
                            || t.RangeAnchorRect.Bottom > t.Rect.Bottom)
                            multiRangeOk = false;
                    }
                }
                Point layer1Point = new Point(layer1.Rect.Left + 5, layer1.Rect.Top + layer1.Rect.Height / 2);
                Point layer2Header = new Point(layer2.HeaderButtonRect.Left + 5, layer2.HeaderButtonRect.Top + 2);
                Check("g1sync: 3 horizontal W tracks base left/content=nW/hit/offscreen",
                    multi.Tracks.Length == 3 && baseTrack.Kind == PatternTrackKind.OsuBase
                    && baseTrack.Rect.Left == pv.PatternBoundsForTest.Left
                    && layer1.Rect.Left == baseTrack.Rect.Right
                    && layer2.Rect.Left == layer1.Rect.Right
                    && baseTrack.Rect.Width == tw && layer1.Rect.Width == tw && layer2.Rect.Width == tw
                    && baseTrack.Rect.Top == pv.PatternBoundsForTest.Top
                    && layer1.Rect.Top == pv.PatternBoundsForTest.Top
                    && layer2.Rect.Height == pv.PatternBoundsForTest.Height
                    && painter.LastGeometry.PatternViewportWidth == pv.PatternBoundsForTest.Width
                    && painter.LastGeometry.PatternContentWidth == 3 * tw
                    && multiHeaderOk && multiRangeOk
                    && layer1.HeaderButtonRect.Left >= layer1.Rect.Left && layer1.HeaderButtonRect.Right <= layer1.Rect.Right
                    && layer1.RangeAnchorRect.Left >= layer1.Rect.Left && layer1.RangeAnchorRect.Right <= layer1.Rect.Right
                    && object.ReferenceEquals(multi.TrackAtContent(layer1Point), layer1)
                    && object.ReferenceEquals(multi.TrackAtHeaderContent(layer2Header), layer2)
                    && multi.TrackAtContent(new Point(layer2.Rect.Right + 5, layer2Header.Y)) == null
                    && multi.TrackAtHeaderContent(new Point(9999, 9999)) == null,
                    "tracks=" + multi.Tracks.Length + " w=" + tw + " content=" + multi.PatternContentWidth
                    + " base=" + baseTrack.Rect + " t1=" + layer1.Rect);
                pv.PatternTrackCountForTest = 0;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: 0 track count yields empty Tracks/content",
                    painter.LastGeometry.Tracks.Length == 0 && painter.LastGeometry.PatternContentWidth == 0, "");
                Rectangle savedPattern = pv.PatternBoundsForTest;
                pv.PatternTrackCountForTest = 2;
                pv.PatternBoundsForTest = new Rectangle(savedPattern.Left, multi.JudgeY + 10,
                    savedPattern.Width, 30);
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                bool noSpaceRangeEmpty = true;
                for (int i = 0; i < painter.LastGeometry.Tracks.Length; i++)
                    if (!painter.LastGeometry.Tracks[i].RangeAnchorRect.IsEmpty) noSpaceRangeEmpty = false;
                Check("g1sync: track without judge-above space has empty range",
                    painter.LastGeometry.Tracks.Length == 2 && noSpaceRangeEmpty, "");
                pv.PatternBoundsForTest = savedPattern;
                pv.PatternTrackCountForTest = -1;

                // static cache rebuild forces dynamic
                pv.Size = new Size(901, 621);
                int beforeRebuild = painter.PaintCount;
                using (Bitmap b = pv.Paint(new Rectangle(0, 0, 1, 1)))
                {
                }
                Check("g1sync: static rebuild forces dynamic", painter.PaintCount == beforeRebuild + 1,
                    "paint=" + painter.PaintCount);

                // BuildGridLines off/opacity0/stage-small
                long calls = pv.BuildGridLinesCallsForTest;
                pv.Size = new Size(900, 620);
                pv.BeatGridVisible = false;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: grid off zero BuildGridLines/GridDisabled",
                    pv.BuildGridLinesCallsForTest == calls
                    && painter.LastGrid.EmptyReason == PreviewEmptyReason.GridDisabled,
                    painter.LastGrid == null ? "null" : painter.LastGrid.EmptyReason.ToString());
                calls = pv.BuildGridLinesCallsForTest;
                pv.BeatGridVisible = true;
                pv.BeatGridOpacity = 0;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: opacity0 zero BuildGridLines/GridOpacityZero",
                    pv.BuildGridLinesCallsForTest == calls
                    && painter.LastGrid.EmptyReason == PreviewEmptyReason.GridOpacityZero,
                    painter.LastGrid == null ? "null" : painter.LastGrid.EmptyReason.ToString());
                calls = pv.BuildGridLinesCallsForTest;
                pv.BeatGridOpacity = 1;
                pv.Size = new Size(40, 40);
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: small stage zero BuildGridLines/StageTooSmall current from/to",
                    pv.BuildGridLinesCallsForTest == calls
                    && painter.LastGrid.EmptyReason == PreviewEmptyReason.StageTooSmall
                    && Math.Abs(painter.LastGrid.FromMs - painter.LastGrid.ToMs) < 0.001,
                    painter.LastGrid == null ? "null" : painter.LastGrid.EmptyReason.ToString());

                // no chart / chart invalid current empty snapshot
                pv.Size = new Size(900, 620);
                pv.LoadBeatmapText("");
                calls = pv.BuildGridLinesCallsForTest;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: no chart empty NoChart, zero BuildGridLines",
                    pv.BuildGridLinesCallsForTest == calls
                    && (painter.LastGrid.EmptyReason == PreviewEmptyReason.NoChart || painter.LastGrid.EmptyReason == PreviewEmptyReason.ChartInvalid)
                    && painter.LastGrid.ActualPaintId == pv.ActualPaintId,
                    painter.LastGrid == null ? "null" : painter.LastGrid.EmptyReason.ToString());
                pv.LoadBeatmapText("garbage");
                calls = pv.BuildGridLinesCallsForTest;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: invalid chart ChartInvalid, zero BuildGridLines",
                    pv.BuildGridLinesCallsForTest == calls
                    && painter.LastGrid.EmptyReason == PreviewEmptyReason.ChartInvalid,
                    painter.LastGrid == null ? "null" : painter.LastGrid.EmptyReason.ToString());

                // chart A -> no chart -> pure static: old pattern pixels must clear after requested pattern repaint
                pv.LoadBeatmapText(G1_PATTERN_CHART);
                pv.BeatGridOpacity = 1;
                using (Bitmap a = pv.Paint(pv.PatternBoundsForTest))
                {
                    Color got = a.GetPixel(pv.PatternBoundsForTest.Left + 5, pv.PatternBoundsForTest.Top + 5);
                    Check("g1sync: chart A pattern painted", got.R > got.G,
                        "rgb=" + got.R + "," + got.G + "," + got.B);
                }
                pv.LoadBeatmapText("");
                using (Bitmap n = pv.Paint(pv.PatternBoundsForTest))
                {
                    Color got = n.GetPixel(pv.PatternBoundsForTest.Left + 5, pv.PatternBoundsForTest.Top + 5);
                    Check("g1sync: chart A -> no chart clears old pattern pixels on pattern repaint",
                        painter.LastFrame.ChartChanged && painter.LastFrame.ForceDynamic
                        && !(got.R > got.G), "frame=" + painter.LastFrame.ChartChanged + "/"
                        + painter.LastFrame.ForceDynamic + " rgb=" + got.R + "," + got.G + "," + got.B);
                }
                int afterNoChart = painter.PaintCount;
                using (Bitmap s = pv.Paint(new Rectangle(0, 0, 1, 1))) { }
                Check("g1sync: no chart pure static keeps cleared pattern/no pattern call",
                    painter.PaintCount == afterNoChart, "paint=" + painter.PaintCount);

                // note lines independent from grid and NotesAndHeads
                pv.Size = new Size(900, 620);
                pv.LoadBeatmapText(G1_PATTERN_CHART);
                pv.PatternBoundsForTest = new Rectangle(pv.Width - 180, 80, 140, 320);
                pv.BeatGridVisible = false;
                pv.NotesAndHeadsVisible = false;
                pv.NoteLinesVisible = true;
                pv.NoteTailLinesVisible = true;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: note lines independent; tail child gate",
                    painter.LastLines.RenderNotes && painter.LastLines.RenderTails
                    && painter.LastLines.NotePrimitives.Count > 0,
                    "notes=" + painter.LastLines.RenderNotes + " tails=" + painter.LastLines.RenderTails);
                pv.NoteTailLinesVisible = false;
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: tail child off while notes on",
                    painter.LastLines.RenderNotes && !painter.LastLines.RenderTails, "");

                // pointer/key/capture/lifecycle
                pv.BeatGridVisible = true;
                pv.NotesAndHeadsVisible = true;
                pv.LoadBeatmapText(G1_PATTERN_CHART);
                pv.PatternBoundsForTest = new Rectangle(pv.Width - 180, 80, 140, 320);
                int x = pv.PatternBoundsForTest.Left + 20, y = pv.PatternBoundsForTest.Top + 20;
                pv.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                Check("g1sync: pointer Down hits pattern/focus/capture",
                    painter.DownCount == 1 && pv.PatternFocusForTest && pv.PatternCaptureForTest,
                    "down=" + painter.DownCount + " focus=" + pv.PatternFocusForTest);
                Check("g1sync: focused arrows are input keys; Tab not input key",
                    !pv.IsInputKeyProbe(Keys.Tab) && pv.IsInputKeyProbe(Keys.Left)
                    && pv.IsInputKeyProbe(Keys.PageUp) && !pv.IsInputKeyProbe(Keys.A), "");
                pv.MouseMove(new MouseEventArgs(MouseButtons.Left, 0, x + 1, y + 1, 0));
                pv.MouseUp(new MouseEventArgs(MouseButtons.Left, 1, x + 1, y + 1, 0));
                Check("g1sync: Move/Up released capture but kept pattern focus",
                    painter.MoveCount == 1 && painter.UpCount == 1
                    && !pv.PatternCaptureForTest && pv.PatternFocusForTest,
                    "move=" + painter.MoveCount + " up=" + painter.UpCount
                    + " focus=" + pv.PatternFocusForTest);
                int keyAfterUp = painter.KeyCount;
                pv.KeyDownProbe(Keys.Left);
                Check("g1sync: after Up keyboard still reaches pattern",
                    painter.KeyCount == keyAfterUp + 1, "key=" + painter.KeyCount);
                int hoverBefore = painter.HoverClearCount;
                pv.MouseLeaveProbe();
                Check("g1sync: MouseLeave clears hover/tooltip only, no detach/focus loss",
                    painter.HoverClearCount == hoverBefore + 1 && painter.DetachCount == 0
                    && pv.PatternFocusForTest, "hover=" + painter.HoverClearCount);
                int span = (int)Math.Round(pv.PreviewSpanMs);
                int wheelBefore = painter.WheelCount;
                pv.MouseWheel(new MouseEventArgs(MouseButtons.None, 0, x, y, 120));
                Check("g1sync: plain wheel in pattern consumed no-op/no BP zoom",
                    painter.WheelCount == wheelBefore + 1 && (int)Math.Round(pv.PreviewSpanMs) == span
                    && !painter.LastWheelShift,
                    "span=" + span + "->" + (int)Math.Round(pv.PreviewSpanMs));
                byte[] shiftState = new byte[256];
                shiftState[0x10] = 0x80;
                SetKeyboardState(shiftState);
                try
                {
                    pv.MouseWheel(new MouseEventArgs(MouseButtons.None, 0, x, y, 120));
                }
                finally { SetKeyboardState(new byte[256]); }
                Check("g1sync: Shift+wheel passes Shift to pattern, no BP zoom",
                    painter.WheelCount == wheelBefore + 2 && painter.LastWheelShift
                    && (int)Math.Round(pv.PreviewSpanMs) == span,
                    "shift=" + painter.LastWheelShift + " span=" + (int)Math.Round(pv.PreviewSpanMs));
                pv.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                PreviewPatternViewState vs = pv.PatternViewStateForTest;
                vs.PatternScrollOffset = 94;
                vs.SelectedTrackId = "layer1";
                vs.RangeAnchorTrackId = "layer1";
                vs.HoverTrackId = "layer1";
                int tabStateKeyBefore = painter.KeyCount;
                pv.ProcessDialogKeyProbe(Keys.Tab);
                Check("g1sync: focused Tab clears transient only, no pattern key consumption",
                    !pv.PatternFocusForTest && !pv.PatternCaptureForTest
                    && painter.KeyCount == tabStateKeyBefore && painter.DetachCount == 0
                    && !pv.IsInputKeyProbe(Keys.Tab)
                    && vs.PatternScrollOffset == 94 && vs.SelectedTrackId == "layer1"
                    && vs.RangeAnchorTrackId == "layer1" && vs.HoverTrackId == "",
                    "focus=" + pv.PatternFocusForTest + " offset=" + vs.PatternScrollOffset);
                pv.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                pv.Capture = false;
                pv.CaptureChanged();
                Check("g1sync: CaptureChanged clears pattern capture/focus",
                    painter.CaptureCount == 1 && !pv.PatternCaptureForTest && !pv.PatternFocusForTest,
                    "capture=" + painter.CaptureCount);
                pv.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                vs.PatternScrollOffset = 94;
                vs.SelectedTrackId = "layer1";
                vs.RangeAnchorTrackId = "layer1";
                vs.HoverTrackId = "layer1";
                pv.LostFocusProbe();
                Check("g1sync: lost focus transient only, scroll/selection preserved",
                    !pv.PatternFocusForTest && !pv.PatternCaptureForTest && painter.DetachCount == 0
                    && vs.PatternScrollOffset == 94 && vs.SelectedTrackId == "layer1"
                    && vs.RangeAnchorTrackId == "layer1" && vs.HoverTrackId == "",
                    "detach=" + painter.DetachCount + " offset=" + vs.PatternScrollOffset);
                int detachBefore = painter.DetachCount;
                pv.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
                int wheelBeforeRefocus = painter.WheelCount;
                pv.MouseWheel(new MouseEventArgs(MouseButtons.None, 0, x, y, 120));
                Check("g1sync: refocus retains scroll offset and accepts wheel",
                    pv.PatternFocusForTest && vs.PatternScrollOffset == 94
                    && painter.WheelCount == wheelBeforeRefocus + 1,
                    "offset=" + vs.PatternScrollOffset + " wheel=" + painter.WheelCount);
                pv.KeyDownProbe(Keys.Left);
                Check("g1sync: key consumed only when pattern focused",
                    painter.KeyCount == keyAfterUp + 2, "key=" + painter.KeyCount);
                pv.LostFocusProbe();
                pv.KeyDownProbe(Keys.Left);
                Check("g1sync: unfocused key not consumed by pattern",
                    painter.KeyCount == keyAfterUp + 2, "key=" + painter.KeyCount);
                pv.DetachPatternPainter();
                Check("g1sync: permanent detach clears scroll/selection/all transient",
                    painter.DetachCount == detachBefore + 1
                    && vs.PatternScrollOffset == 0 && vs.SelectedTrackId == ""
                    && vs.RangeAnchorTrackId == "" && vs.HoverTrackId == "",
                    "detach=" + painter.DetachCount + " offset=" + vs.PatternScrollOffset);

                // re-attach after detach: only new painter receives callbacks
                int oldPaint = painter.PaintCount;
                G1TestPainter painter2 = new G1TestPainter();
                pv.AttachPatternPainter(painter2);
                using (Bitmap b = pv.Paint(pv.PatternBoundsForTest)) { }
                Check("g1sync: reattach has no old painter callback",
                    painter2.PaintCount == 1 && painter.PaintCount == oldPaint,
                    "new=" + painter2.PaintCount + " old=" + painter.PaintCount);
                pv.DetachPatternPainter();
                Check("g1sync: reattached permanent detach called once", painter2.DetachCount == 1,
                    "detach=" + painter2.DetachCount);

                // Dispose releases a permanently attached painter
                G1PaintProbe disposeProbe = new G1PaintProbe();
                disposeProbe.PatternBoundsForTest = new Rectangle(disposeProbe.Width - 180, 80, 140, 320);
                G1TestPainter painter3 = new G1TestPainter();
                disposeProbe.AttachPatternPainter(painter3);
                disposeProbe.Dispose();
                Check("g1sync: Dispose calls OnPatternDetached", painter3.DetachCount == 1,
                    "detach=" + painter3.DetachCount);

                // T262: Attach/Detach invalidate pattern; actual clip + simulated canvas pixels.
                using (Form af = new Form())
                {
                    af.Size = new Size(700, 520);
                    G1PaintProbe ap = new G1PaintProbe();
                    ap.Dock = DockStyle.Fill;
                    af.Controls.Add(ap);
                    ap.PatternBoundsForTest = new Rectangle(3, 3, 40, 40);
                    ap.LoadBeatmapText(G1_PATTERN_CHART);
                    af.Show();
                    Application.DoEvents();
                    G1TestPainter ap1 = new G1TestPainter();
                    ap1.FillColor = Color.Red;
                    ap.AttachPatternPainter(ap1);
                    using (Bitmap first = ap.Paint(ap.PatternBoundsForTest))
                    {
                        Color p1 = first.GetPixel(8, 8);
                        ap.Invalidate(ap.PatternBoundsForTest);
                        ap.Update();
                        Application.DoEvents();
                        Rectangle attachRect = ap.LastPaintClip;
                        bool attachClip = attachRect.IntersectsWith(ap.PatternBoundsForTest);
                        ap.DetachPatternPainter();
                        ap.Update();
                        Application.DoEvents();
                        Rectangle detachRect = ap.LastPaintClip;
                        bool detachClip = detachRect.IntersectsWith(ap.PatternBoundsForTest);
                        using (Bitmap back = ap.Paint(ap.PatternBoundsForTest))
                        {
                            Color p2 = back.GetPixel(8, 8);
                            G1TestPainter ap2 = new G1TestPainter();
                            ap2.FillColor = Color.Green;
                            ap.AttachPatternPainter(ap2);
                            ap.Update();
                            Application.DoEvents();
                            Rectangle reattachRect = ap.LastPaintClip;
                            bool reattachClip = reattachRect.IntersectsWith(ap.PatternBoundsForTest);
                            using (Bitmap again = ap.Paint(ap.PatternBoundsForTest))
                            {
                                Color p3 = again.GetPixel(8, 8);
                                Check("g1sync: Attach/Detach invalidate clears/repaints pattern pixels + real clip",
                                    p1.R > p1.G && !(p2.R > p2.G) && p3.G > p3.R
                                    && attachClip && detachClip && reattachClip,
                                    "p1=" + p1.ToArgb() + " p2=" + p2.ToArgb() + " p3=" + p3.ToArgb()
                                    + " clips=" + attachClip + "/" + detachClip + "/" + reattachClip);
                            }
                        }
                    }
                    af.Close();
                }

                // P1-1: real RequestFrame normal/Busy must invalidate a pattern outside old dynamic regions.
                // Actual WM_PAINT is observed through Invalidate/Update and the probe's OnPaint clip.
                using (Form rf = new Form())
                {
                    rf.Size = new Size(700, 520);
                    G1PaintProbe rp = new G1PaintProbe();
                    rp.Dock = DockStyle.Fill;
                    rf.Controls.Add(rp);
                    rf.Show();
                    Application.DoEvents();
                    rp.PatternBoundsForTest = new Rectangle(rp.Width - 60, 3, 40, 40);
                    G1TestPainter rpnt = new G1TestPainter();
                    rp.AttachPatternPainter(rpnt);
                    using (Bitmap b = rp.Paint(rp.PatternBoundsForTest)) { }
                    PreviewGeometrySnapshot rgeo = rpnt.LastGeometry;
                    bool outsideDynamic = !rp.PatternBoundsForTest.IntersectsWith(rgeo.NoteRect)
                        && !rp.PatternBoundsForTest.IntersectsWith(rgeo.FinalRect)
                        && !rp.PatternBoundsForTest.IntersectsWith(rgeo.OverviewRect);
                    rpnt.FillColor = Color.Blue;
                    BeatmapPreview.SetUiActivityBusyProviderForTest(delegate { return false; });
                    rp.RequestFrameForTest(Stopwatch.GetTimestamp());
                    rp.Update();
                    Application.DoEvents();
                    Rectangle clipN = rp.LastPaintClip; bool normalClip = clipN.IntersectsWith(rp.PatternBoundsForTest);
                    int normalPaint = rpnt.PaintCount;
                    Color normalPixel;
                    using (Bitmap snap = new Bitmap(Math.Max(1, rp.Width), Math.Max(1, rp.Height)))
                    {
                        rp.DrawToBitmap(snap, new Rectangle(0, 0, snap.Width, snap.Height));
                        normalPixel = snap.GetPixel(rp.PatternBoundsForTest.Left + 5, rp.PatternBoundsForTest.Top + 5);
                    }
                    rpnt.FillColor = Color.Green;
                    BeatmapPreview.SetUiActivityBusyProviderForTest(delegate { return true; });
                    rp.RequestFrameForTest(Stopwatch.GetTimestamp());
                    rp.Update();
                    Application.DoEvents();
                    Rectangle clipB = rp.LastPaintClip; bool busyClip = clipB.IntersectsWith(rp.PatternBoundsForTest);
                    bool busyRepaint = rpnt.PaintCount > normalPaint;
                    Check("g1sync: RequestFrame normal/Busy actual WM_PAINT includes pattern",
                        outsideDynamic && normalClip && busyClip && busyRepaint
                        && normalPaint >= 1,
                        "outside=" + outsideDynamic + " normalClip=" + normalClip + " busyClip=" + busyClip
                        + " paints=" + normalPaint + "->" + rpnt.PaintCount + " pixel=" + normalPixel.ToArgb());

                    // no painter / empty rect must not add a pattern-only invalidation
                    rp.PatternBoundsForTest = new Rectangle(rp.Width + 20, 3, 40, 40);
                    rp.DetachPatternPainter();
                    rp.Refresh();
                    Application.DoEvents();
                    rp.RequestFrameForTest(Stopwatch.GetTimestamp());
                    rp.Update();
                    Application.DoEvents();
                    Rectangle clipNo = rp.LastPaintClip; bool noPainterPatternClip = clipNo.IntersectsWith(rp.PatternBoundsForTest);
                    rp.PatternBoundsForTest = Rectangle.Empty;
                    rp.Refresh();
                    Application.DoEvents();
                    rp.RequestFrameForTest(Stopwatch.GetTimestamp());
                    rp.Update();
                    Application.DoEvents();
                    Rectangle clipEmpty = rp.LastPaintClip; bool emptyPatternClip = clipEmpty.IntersectsWith(new Rectangle(rp.Width + 20, 3, 40, 40));
                    Check("g1sync: no painter/empty rect adds no pattern invalidation",
                        !noPainterPatternClip && !emptyPatternClip,
                        "noPainter=" + noPainterPatternClip + " empty=" + emptyPatternClip);

                    // P1-2: real Control.Capture release only for pattern-owned capture
                    rp.PatternBoundsForTest = new Rectangle(rp.Width - 60, 3, 40, 40);
                    G1TestPainter rp2 = new G1TestPainter();
                    rp.AttachPatternPainter(rp2);
                    int px = rp.PatternBoundsForTest.Left + 5, py = rp.PatternBoundsForTest.Top + 5;
                    rp.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, px, py, 0));
                    bool patternCapture = rp.Capture;
                    rp2.DragActive = true; rp2.PatternCaptureActive = true;
                    rp2.HoverActive = true; rp2.TooltipActive = true;
                    rp.LostFocusProbe();
                    Check("g1sync: transient clear releases real pattern capture + painter transient",
                        patternCapture && !rp.Capture && !rp.PatternFocusForTest
                        && rp2.TransientLostCount > 0 && !rp2.DragActive && !rp2.PatternCaptureActive
                        && !rp2.HoverActive && !rp2.TooltipActive && rp2.DetachCount == 0,
                        "capture=" + patternCapture + "->" + rp.Capture + " transient=" + rp2.TransientLostCount);
                    rp.Capture = true;
                    rp.LostFocusProbe();
                    bool keptForeignCapture = rp.Capture;
                    rp.Capture = false;
                    Check("g1sync: transient clear does not release BP non-pattern capture",
                        keptForeignCapture, "capture=" + keptForeignCapture);
                    rp.DetachPatternPainter();
                    rf.Close();
                }
                BeatmapPreview.SetUiActivityBusyProviderForTest(null);

                // P1-3: real Form + focus traversal for Tab/ShiftTab; no second keyboard route.
                using (Form tf = new Form())
                {
                    tf.Size = new Size(700, 520);
                    TextBox tabBefore = new TextBox();
                    G1PaintProbe tp = new G1PaintProbe();
                    TextBox after = new TextBox();
                    tp.Size = new Size(300, 240);
                    tf.Controls.Add(tabBefore);
                    tf.Controls.Add(tp);
                    tf.Controls.Add(after);
                    tabBefore.Location = new Point(10, 10); tp.Location = new Point(10, 50); after.Location = new Point(10, 300);
                    tp.PatternBoundsForTest = new Rectangle(3, 3, 40, 40);
                    G1TestPainter tpnt = new G1TestPainter();
                    tp.AttachPatternPainter(tpnt);
                    tf.Show();
                    Application.DoEvents();
                    tp.Focus();
                    Application.DoEvents();
                    tp.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, 8, 8, 0));
                    bool tabInputKey = tp.IsInputKeyProbe(Keys.Tab);
                    tpnt.DragActive = true; tpnt.PatternCaptureActive = true;
                    tpnt.HoverActive = true; tpnt.TooltipActive = true;
                    tp.ProcessDialogKeyProbe(Keys.Tab);
                    Application.DoEvents();
                    bool tabMoved = !tp.Focused && (after.Focused || tabBefore.Focused);
                    bool tabCleared = !tp.PatternFocusForTest && !tp.PatternCaptureForTest
                        && tpnt.TransientLostCount > 0 && !tpnt.DragActive && !tpnt.TooltipActive;
                    tp.Focus(); Application.DoEvents();
                    tp.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, 8, 8, 0));
                    tpnt.DragActive = true; tpnt.HoverActive = true;
                    tp.ProcessDialogKeyProbe(Keys.Tab | Keys.Shift);
                    Application.DoEvents();
                    bool shiftMoved = !tp.Focused && (tabBefore.Focused || after.Focused);
                    Check("g1sync: Tab/ShiftTab traverse real Form and clear pattern transient (no swallow)",
                        !tabInputKey && tabMoved && tabCleared
                        && shiftMoved, "tabKey=" + tabInputKey + " moved=" + tabMoved
                        + " cleared=" + tabCleared + " shiftMoved=" + shiftMoved);
                    tp.Focus(); Application.DoEvents();
                    tp.MouseDown(new MouseEventArgs(MouseButtons.Left, 1, 8, 8, 0));
                    PreviewPatternViewState tfVs = tp.PatternViewStateForTest;
                    tfVs.PatternScrollOffset = 94;
                    tfVs.SelectedTrackId = "layer1";
                    tfVs.RangeAnchorTrackId = "layer1";
                    tfVs.HoverTrackId = "layer1";
                    using (Form other = new Form())
                    {
                        other.Show();
                        other.Activate();
                        Application.DoEvents();
                    }
                    Check("g1sync: window deactivate preserves scroll/selection, clears hover only",
                        !tp.PatternFocusForTest && tfVs.PatternScrollOffset == 94
                        && tfVs.SelectedTrackId == "layer1" && tfVs.RangeAnchorTrackId == "layer1"
                        && tfVs.HoverTrackId == "",
                        "focus=" + tp.PatternFocusForTest + " offset=" + tfVs.PatternScrollOffset);
                    tf.Close();
                }

                // P2: no-painter path builds no snapshots/full-list; with painter filters to viewport.
                G1PaintProbe noPaint = new G1PaintProbe();
                noPaint.PatternBoundsForTest = new Rectangle(3, 3, 40, 40);
                noPaint.LoadBeatmapText(MakeLargePatternChart(800));
                using (Bitmap b = noPaint.Paint(noPaint.PatternBoundsForTest)) { }
                Check("g1sync: no painter builds no pattern/line/grid snapshot",
                    noPaint.LineSnapshotBuildCallsForTest == 0
                    && noPaint.LastLineSnapshotForTest == null
                    && noPaint.LastGridSnapshotForTest == null
                    && noPaint.LastPaintFrameForTest == null,
                    "lineBuild=" + noPaint.LineSnapshotBuildCallsForTest);
                noPaint.Dispose();

                G1PaintProbe many = new G1PaintProbe();
                many.NoteLinesVisible = true;
                many.NoteTailLinesVisible = true;
                many.PatternBoundsForTest = new Rectangle(3, 3, 40, 40);
                many.LoadBeatmapText(MakeLargePatternChart(800));
                G1TestPainter manyPainter = new G1TestPainter();
                many.AttachPatternPainter(manyPainter);
                long lineBuildsBefore = many.LineSnapshotBuildCallsForTest;
                using (Bitmap b = many.Paint(many.PatternBoundsForTest)) { }
                int visibleLines = manyPainter.LastLines.NotePrimitives.Count;
                Check("g1sync: attached painter line snapshot filtered to viewport, not full chart",
                    many.LineSnapshotBuildCallsForTest == lineBuildsBefore + 1
                    && visibleLines > 0 && visibleLines < 100,
                    "visible=" + visibleLines + " total=800");
                many.Dispose();

                // scrollbar helper: unique derivation/no production connection
                Rectangle bar = new Rectangle(775, 800, 111, 12);
                Rectangle t0 = PatternScrollGeometry.ComputeHScrollThumb(bar, 111, 376, 0);
                Rectangle te = PatternScrollGeometry.ComputeHScrollThumb(bar, 111, 376, 265);
                Check("g1sync: scrollbar thumb unique formula offset0/end",
                    t0.Width > 0 && t0.X == bar.Left && te.X == bar.Right - te.Width,
                    "t0=" + t0 + " te=" + te);

                // small performance sample (not benchmark framework)
                G1PaintProbe perf = new G1PaintProbe();
                perf.LoadBeatmapText(G1_PATTERN_CHART);
                perf.PatternBoundsForTest = new Rectangle(perf.Width - 180, 80, 140, 320);
                G1TestPainter pp = new G1TestPainter();
                perf.AttachPatternPainter(pp);
                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < 20; i++) using (Bitmap b = perf.Paint(perf.PatternBoundsForTest)) { }
                sw.Stop();
                long withPainter = sw.ElapsedMilliseconds;
                perf.DetachPatternPainter();
                sw.Reset(); sw.Start();
                for (int i = 0; i < 20; i++) using (Bitmap b = perf.Paint(perf.PatternBoundsForTest)) { }
                sw.Stop();
                Console.WriteLine("G1sync perf sample: 20 paints with=" + withPainter +
                    "ms without=" + sw.ElapsedMilliseconds + "ms");
                perf.Dispose();
            }
            finally
            {
                if (pv != null) pv.Dispose();
            }
        }
    }
}
