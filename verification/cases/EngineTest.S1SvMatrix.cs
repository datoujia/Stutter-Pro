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
        // T276 最小矩阵：K4/5/7 × 0/1/3/7 layer；actual MainForm。
        // Geometry cases vary key/layer counts. Native-DPI checks configure the process at startup.
        static void RunT276Matrix()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t276matrix_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            MainForm mf = null;
            try
            {
                mf = new MainForm();
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(0, 0);
                mf.MinimumSize = Size.Empty;
                mf.Show();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                int[] keysList = new int[] { 4, 5, 7 };
                int[] layerList = new int[] { 0, 1, 3, 7 };
                for (int ki = 0; ki < keysList.Length; ki++)
                {
                    int kk = keysList[ki];
                    string chart = Path.Combine(dir, "matrix_k" + kk + ".osu");
                    System.Text.StringBuilder osu = new System.Text.StringBuilder();
                    osu.AppendLine("osu file format v14");
                    osu.AppendLine("[General]");
                    osu.AppendLine("AudioFilename: none.mp3");
                    osu.AppendLine("Mode: 3");
                    osu.AppendLine("[Metadata]");
                    osu.AppendLine("Title: T276 Matrix");
                    osu.AppendLine("Version: " + kk + "K");
                    osu.AppendLine("[Difficulty]");
                    osu.AppendLine("CircleSize:" + kk);
                    osu.AppendLine("[TimingPoints]");
                    osu.AppendLine("0,500,4,0,0,100,1,0");
                    osu.AppendLine("[HitObjects]");
                    for (int hi = 0; hi < 8; hi++)
                        osu.AppendLine((64 + hi * 32) + ",192," + (1000 + hi * 100) + ",1,0,0:0:0:0:");
                    File.WriteAllText(chart, osu.ToString(), new System.Text.UTF8Encoding(false));
                    mf.LoadBeatmapFile(chart);
                    Application.DoEvents();
                    BeatmapDoc doc = mf.CurrentBeatmapDoc();
                    BeatmapPreview preview = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                    Console.WriteLine("MATRIX k=" + kk + " keys=" + (preview == null ? -1 : preview.Keys) + " tracks=" + (mf.PatternPainterForHost == null ? -1 : mf.PatternPainterForHost.TrackCount) + " doc=" + (doc == null ? "null" : doc.Name));
                    Check("T276 matrix K" + kk + ": chart loaded", doc != null && preview != null && mf.PatternPainterForHost != null, "");
                    if (doc == null || preview == null) continue;
                    int fixedW = 0, fixedJudge = 0;
                    Rectangle fixedFinal = Rectangle.Empty, fixedNote = Rectangle.Empty;
                    for (int li = 0; li < layerList.Length; li++)
                    {
                        int n = layerList[li];
                        doc.SvLayers = new List<SvLayerData>();
                        for (int i = 0; i < n; i++)
                        {
                            string id = "m-" + kk + "-" + n + "-" + i;
                            string title = i == n - 1 ? "这是一个非常非常长的第" + n + "轨标题" : ("矩阵层 " + i);
                            doc.SvLayers.Add(new SvLayerData(id, title, i, i != n - 1, SvRuleKind.Restore));
                        }
                        mf.RefreshPatternHostData();
                        mf.UpdateSvTrackWidth();
                        preview.RefreshHostPatternLayout();
                        mf.ClientSize = new Size(Ui.S(3000), Ui.S(900));
                        mf.PerformLayout(); Application.DoEvents();
                        PaintNow(preview);
                        PreviewGeometrySnapshot g = mf.PatternPainterForHost.LastGeometry;
                        Console.WriteLine("MATRIX L" + n + " client=" + preview.ClientSize + " stage=" + preview.StageRect + " hostTracks=" + preview.HostTrackCountForTest + " painter=" + (preview.PatternPainter == null ? "null" : "ok") + " rect=" + preview.PatternBoundsForHost + " reason=" + preview.PatternBoundaryReasonForHost + " min=" + ((mf.PatternPainterForHost.LastGeometry == null) ? -1 : mf.PatternPainterForHost.LastGeometry.PatternViewportMinOperableWidth));
                        int tracks = n + 1;
                        int w = preview.DefaultLaneWidth;
                        if (fixedW == 0) { fixedW = w; fixedJudge = g.JudgeY; fixedFinal = g.FinalRect; fixedNote = g.NoteRect; }
                        Check("T276 matrix K" + kk + " L" + n + ": wide all-fit n+1 tracks",
                            g != null && g.Tracks.Length == tracks && !g.PatternViewportOperable
                            && g.PatternViewportWidth == g.PatternContentWidth
                            && g.PatternContentWidth == tracks * w
                            && mf.PatternPainterForHost.ScrollOffset == 0
                            && w == fixedW && g.JudgeY == fixedJudge
                            && g.FinalRect.Size == fixedFinal.Size && g.NoteRect.Size == fixedNote.Size
                            && g.Tracks[0].Status == "只读",
                            g == null ? "null" : "tracks=" + g.Tracks.Length + " viewport=" + g.PatternViewportWidth
                            + " content=" + g.PatternContentWidth + " W=" + w);
                        PreviewGeometrySnapshot ng = null;
                        bool overflow = false;
                        for (int narrowW = 2000; narrowW >= 260 && !overflow; narrowW -= 40)
                        {
                            mf.ClientSize = new Size(Ui.S(narrowW), Ui.S(900));
                            mf.PerformLayout(); Application.DoEvents();
                            mf.UpdateSvTrackWidth();
                            preview.RefreshHostPatternLayout();
                            PaintNow(preview);
                            ng = mf.PatternPainterForHost.LastGeometry;
                            overflow = ng != null && ng.PatternBoundaryReason == PatternBoundaryReason.None
                                && ng.PatternContentWidth > ng.PatternViewportWidth && ng.PatternViewportOperable;
                        }
                        Check("T276 matrix K" + kk + " L" + n + ": narrow overflow actually entered",
                            overflow, ng == null ? "null" : "viewport=" + ng.PatternViewportWidth
                            + " content=" + ng.PatternContentWidth + " reason=" + ng.PatternBoundaryReason);
                        if (overflow)
                        {
                            int maxOff = ng.PatternContentWidth - ng.PatternViewportWidth;
                            for (int wi = 0; wi < 64; wi++)
                            {
                                byte[] shift = new byte[256]; shift[0x10] = 0x80; SetKeyboardState(shift);
                                try { RaiseMouse(preview, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0,
                                    ng.PatternRect.Left + 5, ng.PatternRect.Top + 30, -120)); }
                                finally { SetKeyboardState(new byte[256]); }
                            }
                            Application.DoEvents();
                            int endOff = mf.PatternPainterForHost.ScrollOffset;
                            PatternTrack lastHit = ng.TrackAtContent(new Point(
                                ng.PatternRect.Left + ng.PatternViewportWidth - 2 + endOff,
                                ng.PatternRect.Top + ng.Tracks[0].HeaderHeight + 40));
                            bool lastLayerHit = lastHit != null && lastHit.Index == ng.Tracks.Length - 1
                                && (n == 0 ? lastHit.Visible : !lastHit.Visible);
                            Check("T276 matrix K" + kk + " L" + n + ": overflow ShiftWheel reaches last hidden layer",
                                endOff == maxOff && ng.PatternRect.Width == ng.PatternViewportWidth
                                && !preview.PatternCaptureForTest && lastLayerHit,
                                "viewport=" + ng.PatternViewportWidth + " content=" + ng.PatternContentWidth
                                + " off=" + endOff + " hit=" + (lastHit == null ? "null" : lastHit.Index.ToString()));
                        }
                        mf.ClientSize = new Size(Ui.S(3000), Ui.S(900));
                        mf.PerformLayout(); Application.DoEvents();
                        PaintNow(preview);
                        PreviewGeometrySnapshot rg = mf.PatternPainterForHost.LastGeometry;
                        Check("T276 matrix K" + kk + " L" + n + ": resize restores offset0",
                            rg != null && rg.PatternViewportWidth == rg.PatternContentWidth
                            && !rg.PatternViewportOperable && mf.PatternPainterForHost.ScrollOffset == 0,
                            rg == null ? "null" : "viewport=" + rg.PatternViewportWidth + " content=" + rg.PatternContentWidth);
                    }
                }
                Console.WriteLine("T276 matrix DPI=" + (mf == null ? 0 : mf.DeviceDpi) + " (100% needs separate environment)");
            }
            finally
            {
                try { if (mf != null) mf.Dispose(); } catch { }
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        static void PaintNow(BeatmapPreview p)
        {
            p.Invalidate();
            p.Update();
            Application.DoEvents();
            using (Bitmap b = new Bitmap(Math.Max(1, p.Width), Math.Max(1, p.Height)))
                p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
        }
    }
}
