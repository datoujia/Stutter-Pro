using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // T313/S1.5：base 隐藏模型、持久化、Undo 与复制页签；不依赖绘制/UI。
        static string T313NewDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t313_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        static string T313UniquePath(string dir, string name)
        {
            return Path.Combine(dir, name + "_" + Guid.NewGuid().ToString("N") + ".svproj");
        }

        static void T313RunModel()
        {
            // 1) default/clone/tab-copy identity.
            BeatmapDoc d = new BeatmapDoc("T313");
            Check("T313 model default SvBaseVisible", d.SvBaseVisible, "");
            d.SvBaseVisible = false;
            BeatmapDoc clone = d.Clone("T313 clone");
            BeatmapDoc tab = d.CloneForTabCopy("T313 tab");
            Check("T313 clone keeps SvBaseVisible", clone.Id == d.Id && !clone.SvBaseVisible, "");
            Check("T313 tab copy keeps flag/new id", tab.Id != d.Id && !tab.SvBaseVisible, "");
            d.SvBaseVisible = true;
            Check("T313 flag independent after clone", !clone.SvBaseVisible && !tab.SvBaseVisible && d.SvBaseVisible, "");

            // 2) snapshot Capture/RestoreTo carries flag.
            d.SvBaseVisible = false;
            BeatmapEditSnapshot snap = BeatmapEditSnapshot.Capture(d);
            d.SvBaseVisible = true;
            snap.RestoreTo(d);
            Check("T313 snapshot restore SvBaseVisible", !d.SvBaseVisible && snap.BeatmapId == d.Id, "");

            // 3) Undo snapshot carries flag.
            Doc p = new Doc();
            BeatmapDoc target = new BeatmapDoc("T313 undo");
            target.SvBaseVisible = false;
            p.Beatmaps.Add(target);
            BeatmapEditUndo undo = new BeatmapEditUndo();
            undo.Push(p, target);
            target.SvBaseVisible = true;
            BeatmapEditSnapshot pending;
            Check("T313 undo peek", undo.TryPeek(p, target.Id, out pending) && !pending.SvBaseVisible, "");
            pending.RestoreTo(target);
            Check("T313 undo restores flag", !target.SvBaseVisible, "");

            // 4) applied clone in commit carries flag.
            Doc project = new Doc();
            BeatmapDoc candidate = new BeatmapDoc("T313 candidate");
            candidate.SvBaseVisible = false;
            BeatmapDoc applied;
            string error;
            Check("T313 commit candidate", BeatmapEditCommit.TryCommit(project, candidate, out applied, out error)
                && applied != null && !applied.SvBaseVisible, error);
        }

        static void T313RunPersistence()
        {
            string dir = T313NewDir();
            try
            {
                // Hidden with no layers must still save the compatibility key.
                Doc hidden = new Doc();
                BeatmapDoc hb = new BeatmapDoc("T313 hidden");
                hb.SvBaseVisible = false;
                hidden.Beatmaps.Add(hb);
                string hiddenPath = T313UniquePath(dir, "hidden");
                ProjectFile.Save(hidden, hiddenPath);
                string hiddenText = File.ReadAllText(hiddenPath);
                Check("T313 hidden save key", hiddenText.IndexOf("bmpsvbase=0", StringComparison.Ordinal) >= 0, "");
                Doc reHidden = ProjectFile.Load(hiddenPath);
                BeatmapDoc reHb = reHidden == null ? null : reHidden.Beatmaps.Count > 0 ? reHidden.Beatmaps[0] : null;
                Check("T313 hidden reopen flag", reHb != null && !reHb.SvBaseVisible, "");

                // Visible save omits key and old/missing key loads true.
                Doc visible = new Doc();
                BeatmapDoc vb = new BeatmapDoc("T313 visible");
                visible.Beatmaps.Add(vb);
                string visiblePath = T313UniquePath(dir, "visible");
                ProjectFile.Save(visible, visiblePath);
                string visibleText = File.ReadAllText(visiblePath);
                Check("T313 visible save omits key", visibleText.IndexOf("bmpsvbase", StringComparison.Ordinal) < 0, "");
                Doc reVisible = ProjectFile.Load(visiblePath);
                BeatmapDoc reVb = reVisible == null ? null : reVisible.Beatmaps.Count > 0 ? reVisible.Beatmaps[0] : null;
                Check("T313 old/missing key default visible", reVb != null && reVb.SvBaseVisible, "");

                // Unknown bmpsv* extension line must survive load/save untouched.
                string extendPath = T313UniquePath(dir, "extend");
                File.Copy(visiblePath, extendPath);
                string ext = File.ReadAllText(extendPath);
                ext = ext.Replace("beatmap=T313 visible",
                    "beatmap=T313 visible\r\nbmpsvfuture=keep-me");
                File.WriteAllText(extendPath, ext);
                Doc reExt = ProjectFile.Load(extendPath);
                BeatmapDoc reExtBm = reExt == null ? null : reExt.Beatmaps.Count > 0 ? reExt.Beatmaps[0] : null;
                Check("T313 unknown bmpsv loaded", reExtBm != null
                    && (reExtBm.UnknownSvLines.Exists(delegate(string s) { return s.Contains("bmpsvfuture=keep-me"); })
                        || reExtBm.SvRawLines.Exists(delegate(string s) { return s.Contains("bmpsvfuture=keep-me"); })), "");
                string extOut = T313UniquePath(dir, "extend_out");
                ProjectFile.Save(reExt, extOut);
                string extOutText = File.ReadAllText(extOut);
                Check("T313 unknown bmpsv preserved on save",
                    extOutText.IndexOf("bmpsvfuture=keep-me", StringComparison.Ordinal) >= 0, "");

                // An unsupported version owns its entire SV block, even before the marker.
                foreach (string[] rawLines in new string[][]
                {
                    new string[] { "bmpsv=99", "bmpsvbase=0", "bmpsvfuture=keep-me" },
                    new string[] { "bmpsvbase=0", "bmpsv=99", "bmpsvfuture=keep-me" }
                })
                {
                    string raw = string.Join(Environment.NewLine, rawLines);
                    string unknownPath = T313UniquePath(dir, "unknown");
                    File.WriteAllText(unknownPath, visibleText.Replace("beatmap=T313 visible",
                        "beatmap=T313 visible" + Environment.NewLine + raw));
                    Doc unknown = ProjectFile.Load(unknownPath);
                    BeatmapDoc unknownBeatmap = unknown != null && unknown.Beatmaps.Count == 1
                        ? unknown.Beatmaps[0] : null;
                    Check("T313 unknown version keeps default base visibility", unknownBeatmap != null
                        && unknownBeatmap.SvUnsupported && unknownBeatmap.SvBaseVisible, rawLines[0]);
                    Check("T313 unknown version retains entire raw SV block", unknownBeatmap != null
                        && string.Join(Environment.NewLine, unknownBeatmap.SvRawLines.ToArray()) == raw, rawLines[0]);
                    string output = T313UniquePath(dir, "unknown_out");
                    ProjectFile.Save(unknown, output);
                    Check("T313 unknown version saves original SV block", File.ReadAllText(output).Contains(raw), rawLines[0]);
                }

                // Round-trip a hidden document with an SV layer.
                Doc layered = new Doc();
                BeatmapDoc lb = new BeatmapDoc("T313 layered");
                lb.SvBaseVisible = false;
                SvLayerData layer = new SvLayerData("t313-layer", "T313 Layer", 0, true, SvRuleKind.Restore);
                layer.Bars.Add(new SvBarData("t313-bar", layer.Id, "t313-source", 100, 200));
                lb.SvLayers.Add(layer);
                layered.Beatmaps.Add(lb);
                string layeredPath = T313UniquePath(dir, "layered");
                ProjectFile.Save(layered, layeredPath);
                Doc reLayered = ProjectFile.Load(layeredPath);
                BeatmapDoc reLb = reLayered == null ? null : reLayered.Beatmaps.Count > 0 ? reLayered.Beatmaps[0] : null;
                Check("T313 layered hidden reopen", reLb != null && !reLb.SvBaseVisible
                    && reLb.SvLayers.Count == 1 && reLb.SvLayers[0].Bars.Count == 1
                    && reLb.SvLayers[0].Bars[0].Id == "t313-bar", "");

                // Copy-tab independence and hidden state does not leak to source.
                BeatmapDoc copy = lb.CloneForTabCopy("T313 copy");
                copy.SvBaseVisible = true;
                Check("T313 tab copy hidden independent", !lb.SvBaseVisible && copy.SvBaseVisible && copy.Id != lb.Id, "");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch { }
            }
        }

        static SvLayerData FindLayerById(List<SvLayerData> layers, string id)
        {
            if (layers == null) return null;
            foreach (SvLayerData layer in layers)
                if (layer != null && layer.Id == id) return layer;
            return null;
        }

        static void T313RunSession()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                ISvBarEditProvider provider = c.Mf.CreateSvTrackEditProvider();
                c.Doc.SvBaseVisible = true;
                SvBarEditSession s = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                bool changed;
                string error;
                Check("T313 session SetBaseVisible changed", s.SetBaseVisible(false, out changed, out error)
                    && changed && !s.BaseVisible, error);
                Check("T313 session does not write target before commit", c.Doc.SvBaseVisible, "");
                Check("T313 session candidate commit", s.TryCommit(out error) && !c.Doc.SvBaseVisible, error);
                Check("T313 UI/session undo restores base visible", c.Mf.TryUndoBeatmapEdit()
                    && c.Doc.SvBaseVisible, "");

                // Rename user layer; preserve identity/order/bars/source.
                SvLayerData oldLayer = null;
                foreach (SvLayerData l in c.Doc.SvLayers) if (l != null && l.Id == "t303-layer-a") oldLayer = l;
                Check("T313 rename target layer exists", oldLayer != null, "");
                if (oldLayer != null)
                {
                    string oldBarId = oldLayer.Bars.Count > 0 && oldLayer.Bars[0] != null ? oldLayer.Bars[0].Id : "";
                    int oldOrder = oldLayer.Order;
                    string oldSource = oldLayer.Bars.Count > 0 && oldLayer.Bars[0] != null
                        ? oldLayer.Bars[0].SourceSheetId : "";
                    SvBarEditSession rs = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    Check("T313 rename changed", rs.RenameLayer("t303-layer-a", "  T313 重命名  ", out changed, out error)
                        && changed, error);
                    Check("T313 rename does not write before commit", oldLayer.Name != "T313 重命名", oldLayer.Name);
                    Check("T313 rename commit", rs.TryCommit(out error), error);
                    SvLayerData renamed = null;
                    foreach (SvLayerData l in c.Doc.SvLayers) if (l != null && l.Id == "t303-layer-a") renamed = l;
                    Check("T313 rename keeps id/order/bars/source", renamed != null
                        && renamed.Name == "T313 重命名" && renamed.Order == oldOrder
                        && renamed.Bars.Count > 0 && renamed.Bars[0].Id == oldBarId
                        && renamed.Bars[0].SourceSheetId == oldSource, "");
                    string rdir = T313NewDir();
                    try
                    {
                        string rpath = T313UniquePath(rdir, "rename");
                        ProjectFile.Save(c.Project, rpath);
                        Doc rr = ProjectFile.Load(rpath);
                        BeatmapDoc rdoc = rr == null ? null : rr.FindBeatmapById(c.Doc.Id);
                        SvLayerData rlayer = rdoc == null ? null : FindLayerById(rdoc.SvLayers, "t303-layer-a");
                        Check("T313 rename save/reopen", rlayer != null && rlayer.Name == "T313 重命名"
                            && rlayer.Bars.Count > 0 && rlayer.Bars[0].Id == oldBarId, "");
                    }
                    finally { try { Directory.Delete(rdir, true); } catch { } }
                    Check("T313 rename undo restores name", c.Mf.TryUndoBeatmapEdit()
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a") != null
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a").Name == "T303 A", "");

                    // Rename no-op/empty/reject base.
                    SvBarEditSession noop = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    Check("T313 rename no-op", noop.RenameLayer("t303-layer-a", " T303 A ", out changed, out error)
                        && !changed, error);
                    Check("T313 rename empty rejected", !noop.RenameLayer("t303-layer-a", "   ", out changed, out error), error);
                    Check("T313 rename base rejected", !noop.RenameLayer("base", "T313", out changed, out error), error);

                    // Move layer to final index; preserve bars/source and reindex orders.
                    SvBarEditSession ms = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    string oldFirst = c.Doc.SvLayers[0] == null ? "" : c.Doc.SvLayers[0].Id;
                    Check("T313 move changed", ms.MoveLayerTo("t303-layer-a", 2, out changed, out error)
                        && changed, error);
                    Check("T313 move no write before commit", c.Doc.SvLayers[0] != null
                        && c.Doc.SvLayers[0].Id == oldFirst, "");
                    Check("T313 move commit", ms.TryCommit(out error), error);
                    int pos = -1;
                    for (int i = 0; i < c.Doc.SvLayers.Count; i++)
                        if (c.Doc.SvLayers[i] != null && c.Doc.SvLayers[i].Id == "t303-layer-a") pos = i;
                    Check("T313 move final index/order/bars", pos == 2
                        && c.Doc.SvLayers[pos].Order == 2 && c.Doc.SvLayers[pos].Bars.Count > 0
                        && c.Doc.SvLayers[pos].Bars[0].SourceSheetId == oldSource, "pos=" + pos);
                    string mdir = T313NewDir();
                    try
                    {
                        string mpath = T313UniquePath(mdir, "move");
                        ProjectFile.Save(c.Project, mpath);
                        Doc mr = ProjectFile.Load(mpath);
                        BeatmapDoc mdoc = mr == null ? null : mr.FindBeatmapById(c.Doc.Id);
                        int mpos = -1;
                        if (mdoc != null)
                            for (int i = 0; i < mdoc.SvLayers.Count; i++)
                                if (mdoc.SvLayers[i] != null && mdoc.SvLayers[i].Id == "t303-layer-a") mpos = i;
                        Check("T313 move save/reopen", mpos == 2
                            && mdoc.SvLayers[mpos].Order == 2 && mdoc.SvLayers[mpos].Bars.Count > 0, "pos=" + mpos);
                    }
                    finally { try { Directory.Delete(mdir, true); } catch { } }
                    Check("T313 move undo restores order", c.Mf.TryUndoBeatmapEdit()
                        && c.Doc.SvLayers[0] != null && c.Doc.SvLayers[0].Id == "t303-layer-a", "");
                    SvBarEditSession ms2 = new SvBarEditSession(c.Project, c.Doc.Id, provider);
                    Check("T313 move base rejected", !ms2.MoveLayerTo("base", 0, out changed, out error), error);
                    Check("T313 move same no-op", ms2.MoveLayerTo("t303-layer-a", 0, out changed, out error)
                        && !changed, error);
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T313RunCommitAtomic()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                c.Doc.SvBaseVisible = true;
                int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                BeatmapDoc cand = c.Doc.Clone("T313 atomic hide");
                cand.SvBaseVisible = false;
                string error;
                Check("T313 UI initial visible/undo", c.Doc.SvBaseVisible
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo0, "");
                Check("T313 UI applied base visible", c.Mf.TryCommitBeatmapEdit(cand, out error)
                    && !c.Doc.SvBaseVisible && c.Project.Dirty, error);
                Check("T313 UI undo base visible", c.Mf.TryUndoBeatmapEdit() && c.Doc.SvBaseVisible, "");

                // Injected exception after Undo push: target flag and stack restored.
                BeatmapDoc fail = c.Doc.Clone("T313 atomic fail");
                fail.SvBaseVisible = false;
                int undoBeforeFail = c.Undo.Count(c.Project, c.Doc.Id);
                bool dirtyBeforeFail = c.Project.Dirty;
                bool failed = c.Mf.TryCommitBeatmapEdit(fail, delegate { throw new InvalidOperationException("T313 inject"); }, out error);
                Check("T313 UI exception restores base visible", !failed && c.Doc.SvBaseVisible
                    && c.Project.Dirty == dirtyBeforeFail && c.Undo.Count(c.Project, c.Doc.Id) == undoBeforeFail, error);

                // Hidden commit save/reopen.
                BeatmapDoc saveCand = c.Doc.Clone("T313 save hide");
                saveCand.SvBaseVisible = false;
                Check("T313 UI hidden commit before save", c.Mf.TryCommitBeatmapEdit(saveCand, out error), error);
                string dir = T313NewDir();
                try
                {
                    string path = T313UniquePath(dir, "ui_hidden");
                    ProjectFile.Save(c.Project, path);
                    Doc re = ProjectFile.Load(path);
                    BeatmapDoc reDoc = re == null ? null : re.FindBeatmapById(c.Doc.Id);
                    Check("T313 UI hidden save/reopen", reDoc != null && !reDoc.SvBaseVisible, "");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static PatternTrack T313Track(T297Ctx c, string id)
        {
            PreviewGeometrySnapshot geo = c.Prod.LastGeometry;
            if (geo == null || geo.Tracks == null) return null;
            foreach (PatternTrack t in geo.Tracks)
                if (t != null && t.TrackId == id) return t;
            return null;
        }

        static PatternHeaderHitTargetForTest T313Target(T297Ctx c, PatternTrack track,
            PatternHeaderButtonKind kind)
        {
            foreach (PatternHeaderHitTargetForTest t in c.Prod.HeaderHitTargetsForTest)
            {
                if (t == null || t.Kind != kind) continue;
                if (track == null || track.Rect.Contains(t.Rect.Left + t.Rect.Width / 2,
                    t.Rect.Top + t.Rect.Height / 2)) return t;
            }
            return null;
        }

        static Control T313FindControl(Control root, Type type, string text)
        {
            if (root == null) return null;
            if (type.IsInstanceOfType(root) && (text == null || root.Text == text)) return root;
            foreach (Control child in root.Controls)
            {
                Control hit = T313FindControl(child, type, text);
                if (hit != null) return hit;
            }
            return null;
        }

        static bool T313RenameInline(T297Ctx c, PatternTrack track, string text, bool save, out string detail)
        {
            Rectangle r = track.HeaderTitleRect;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 2,
                r.Left + r.Width / 2, r.Top + r.Height / 2, 0));
            Application.DoEvents();
            InlineNameEditor box = InlineNameEditor.Active;
            bool seen = box != null && box.Parent == c.Pv;
            if (seen)
            {
                box.Text = text;
                if (save) box.Accept(); else box.Cancel();
            }
            detail = "inline=" + seen + " request=" + (c.Prod.LastHeaderRenameRequestForTest ?? "");
            return seen;
        }

        static bool T313ClickHeader(T297Ctx c, string trackId, PatternHeaderButtonKind kind)
        {
            PatternTrack track = T313Track(c, trackId);
            PatternHeaderHitTargetForTest target = T313Target(c, track, kind);
            if (track == null || target == null) return false;
            Rectangle r = target.Rect;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                r.Left + r.Width / 2, r.Top + r.Height / 2, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1,
                r.Left + r.Width / 2, r.Top + r.Height / 2, 0));
            Application.DoEvents();
            return true;
        }

        static Point T313HeaderCenter(Rectangle r)
        {
            return new Point(r.Left + r.Width / 2, r.Top + r.Height / 2);
        }

        static bool T313HeaderRow(Rectangle row, Rectangle left, Rectangle middle, Rectangle right,
            int firstBoundary, int secondBoundary)
        {
            return left.Left == row.Left && left.Right == middle.Left && middle.Right == right.Left
                && right.Right == row.Right && left.Top == row.Top && middle.Top == row.Top && right.Top == row.Top
                && left.Height == row.Height && middle.Height == row.Height && right.Height == row.Height
                && middle.Left == row.Left + firstBoundary && right.Left == row.Left + secondBoundary
                && left.Width >= 0 && middle.Width >= 0 && right.Width >= 0
                && (row.Width < 3 || (left.Width > 0 && middle.Width > 0 && right.Width > 0));
        }

        static bool T313HeaderRows(BeatmapPreview preview, PatternTrack track, bool gpuLayout)
        {
            // GPU and GDI now use the same normalized header geometry.
            bool scaleDesign = track.Rect.Width >= preview.PreviewLayoutPixel(24);
            int width = scaleDesign
                ? (int)Math.Round(track.Rect.Width / (double)preview.PreviewLayoutPixel(1f)) : track.Rect.Width;
            // Divide the design row in thirds, assigning the spare pixels to the outer cells.
            int cell = width / 3;
            int firstBoundary = cell + (width % 3 == 0 ? 0 : 1);
            int secondBoundary = firstBoundary + cell;
            if (scaleDesign)
            {
                firstBoundary = preview.PreviewLayoutPixel(firstBoundary);
                secondBoundary = preview.PreviewLayoutPixel(secondBoundary);
            }
            return track.HeaderRow1Rect.Left == track.Rect.Left && track.HeaderRow1Rect.Width == track.Rect.Width
                && track.HeaderRow2Rect.Left == track.Rect.Left && track.HeaderRow2Rect.Width == track.Rect.Width
                && T313HeaderRow(track.HeaderRow1Rect, track.HeaderDecreaseRect,
                    track.HeaderDragHandleRect, track.HeaderIncreaseRect, firstBoundary, secondBoundary)
                && T313HeaderRow(track.HeaderRow2Rect, track.HeaderVisibleRect,
                    track.HeaderLogRect, track.HeaderNewLayerRect, firstBoundary, secondBoundary);
        }

        static void T313CheckHeaderGeometry(T297Ctx c, PatternTrack track)
        {
            bool gpuLayout = UsesGpuPreviewLayout(c.Pv);
            Check("T313 header uses contiguous thirds in both button rows", T313HeaderRows(c.Pv, track, gpuLayout),
                "track=" + track.Rect.Width + " cells=" + track.HeaderDecreaseRect.Width + "/"
                + track.HeaderDragHandleRect.Width + "/" + track.HeaderIncreaseRect.Width + " scale=" + c.Pv.PreviewLayoutPixel(1f));
            Rectangle[] cells = { track.HeaderDecreaseRect, track.HeaderDragHandleRect, track.HeaderIncreaseRect,
                track.HeaderVisibleRect, track.HeaderLogRect, track.HeaderNewLayerRect };
            for (int i = 0; i < cells.Length; i++)
            {
                PatternHeaderButtonKind kind = (PatternHeaderButtonKind)i;
                Check("T313 header hit center " + kind,
                    MainFormPatternPainter.HeaderButtonAt(track, T313HeaderCenter(cells[i])) == kind, "");
                if (i % 3 == 2)
                    Check("T313 header hit right cell left edge " + kind,
                        MainFormPatternPainter.HeaderButtonAt(track, new Point(cells[i].Left, cells[i].Top)) == kind, "");
            }
            Check("T313 header title outside buttons",
                MainFormPatternPainter.HeaderButtonAt(track, T313HeaderCenter(track.HeaderTitleRect)) == null, "");

            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            FieldInfo width = typeof(BeatmapPreview).GetField("_defaultLaneWidth", flags);
            FieldInfo cachedTracks = typeof(BeatmapPreview).GetField("_gpuPatternTracks", flags);
            MethodInfo build = typeof(BeatmapPreview).GetMethod("BuildPatternGeometrySnapshot", flags);
            object original = width.GetValue(c.Pv);
            try
            {
                for (int w = 1; w <= 8; w++)
                {
                    width.SetValue(c.Pv, w);
                    cachedTracks.SetValue(c.Pv, null);
                    PreviewGeometrySnapshot geometry = (PreviewGeometrySnapshot)build.Invoke(c.Pv, null);
                    Check("T313 header width " + w + " stays inside track",
                        geometry.Tracks[track.Index].Rect.Width == w && T313HeaderRows(c.Pv, geometry.Tracks[track.Index], gpuLayout), "");
                }
            }
            finally { width.SetValue(c.Pv, original); cachedTracks.SetValue(c.Pv, null); }
        }

        static void T313CheckHeaderTip(T297Ctx c, PatternTrack baseTrack, PatternTrack userTrack)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Point first = T313HeaderCenter(baseTrack.HeaderVisibleRect);
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, first.X, first.Y, 0));
            System.Windows.Forms.Timer timer = Field(c.Prod, "_headerTipTimer", flags) as System.Windows.Forms.Timer;
            Check("T313 header tooltip queues a delay", timer != null && timer.Enabled && timer.Interval == 500
                && ((string)Field(c.Prod, "_headerTipText", flags)).Contains("隐藏原谱只读轨"), "");
            if (timer == null) return;

            Rectangle cell = userTrack.HeaderNewLayerRect;
            Point last = new Point(cell.Left + 1, cell.Top + 1);
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, last.X, last.Y, 0));
            Point anchor = (Point)Field(c.Prod, "_headerTipPoint", flags);
            Check("T313 header tooltip replaces previous target near local cursor", timer.Enabled
                && (string)Field(c.Prod, "_headerTipText", flags) == "新建图层"
                && anchor == new Point(last.X + Ui.S(10), last.Y + Ui.S(14)), anchor.ToString());
            for (int i = 0; i < 40 && timer.Enabled; i++) { Thread.Sleep(20); Application.DoEvents(); }
            Check("T313 header tooltip delay dispatches once", !timer.Enabled
                && (string)Field(c.Prod, "_headerTipText", flags) == "新建图层", "");

            Rectangle view = c.Prod.LastGeometry.PatternRect;
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, view.Left - 1, last.Y, 0));
            Check("T313 header tooltip clears outside pattern in same control",
                !timer.Enabled && (string)Field(c.Prod, "_headerTipText", flags) == "", "");

            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, first.X, first.Y, 0));
            bool armed = timer.Enabled;
            c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = PreviewPatternPointerKind.Wheel,
                Location = first, Shift = true, WheelDelta = -120 });
            Check("T313 header tooltip cancels on scroll", armed && !timer.Enabled
                && (string)Field(c.Prod, "_headerTipText", flags) == "", "");
            c.Mf.ResetSvTrackTransientState();
            T303Refresh(c, 3000);
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, first.X, first.Y, 0));
            armed = timer.Enabled;
            c.Mf.ResetSvTrackTransientState();
            Check("T313 header tooltip cancels on host reset", armed && !timer.Enabled
                && (string)Field(c.Prod, "_headerTipText", flags) == "", "");
            T303Refresh(c, 3000);
        }

        static void T313RunHeaderActual()
        {
            string fixture = T303CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                T303Refresh(c, 3000);
                PatternTrack bt = T313Track(c, "base");
                PatternTrack ut = T313Track(c, "t303-layer-a");
                Check("T313 header tracks", bt != null && ut != null, "");
                if (bt == null || ut == null) return;
                Check("T313 header three equal rows", bt.HeaderRow1Rect.Height > 0
                    && bt.HeaderRow1Rect.Height == bt.HeaderRow2Rect.Height
                    && bt.HeaderRow2Rect.Height == bt.HeaderTitleRect.Height
                    && bt.HeaderRow1Rect.Bottom == bt.HeaderRow2Rect.Top
                    && bt.HeaderRow2Rect.Bottom == bt.HeaderTitleRect.Top
                    && bt.HeaderTitleRect.Bottom <= bt.Rect.Bottom, "");
                Check("T313 header visible compat rect", bt.HeaderButtonRect.Equals(bt.HeaderVisibleRect), "");
                Check("T313 header base fixed, both tracks offer new layer", bt.HeaderDragHandleRect.IsEmpty
                    && bt.HeaderNewLayerRect.Width > 0 && !ut.HeaderDragHandleRect.IsEmpty
                    && !ut.HeaderNewLayerRect.IsEmpty, "");
                Check("T313 header base targets", T313Target(c, bt, PatternHeaderButtonKind.Decrease) != null
                    && T313Target(c, bt, PatternHeaderButtonKind.Increase) != null
                    && T313Target(c, bt, PatternHeaderButtonKind.Visible) != null
                    && T313Target(c, bt, PatternHeaderButtonKind.Log) != null
                    && T313Target(c, bt, PatternHeaderButtonKind.Drag) == null
                    && T313Target(c, bt, PatternHeaderButtonKind.NewLayer) != null, "");
                Check("T313 header user targets", T313Target(c, ut, PatternHeaderButtonKind.Drag) != null
                    && T313Target(c, ut, PatternHeaderButtonKind.NewLayer) != null
                    && T313Target(c, ut, PatternHeaderButtonKind.Decrease) != null
                    && T313Target(c, ut, PatternHeaderButtonKind.Increase) != null
                    && T313Target(c, ut, PatternHeaderButtonKind.Visible) != null
                    && T313Target(c, ut, PatternHeaderButtonKind.Log) != null, "");
                PatternHeaderHitTargetForTest hb = T313Target(c, bt, PatternHeaderButtonKind.Visible);
                Check("T313 header tooltip semantics", hb != null && hb.Tooltip.Contains("原谱只读轨")
                    && T313Target(c, bt, PatternHeaderButtonKind.Drag) == null, hb == null ? "missing" : hb.Tooltip);

                T313CheckHeaderGeometry(c, ut);
                T313CheckHeaderTip(c, bt, ut);

                PatternHeaderHitTargetForTest log = T313Target(c, ut, PatternHeaderButtonKind.Log);
                Check("T313 header linear state tooltip", log != null && log.Tooltip == "当前：线性显示｜点击切换为对数", "");
                bool logClicked = T313ClickHeader(c, ut.TrackId, PatternHeaderButtonKind.Log);
                T303Refresh(c, 3000);
                log = T313Target(c, ut, PatternHeaderButtonKind.Log);
                PatternHeaderHitTargetForTest baseLog = T313Target(c, bt, PatternHeaderButtonKind.Log);
                Check("T313 header log state tooltip is per track", logClicked && log != null
                    && log.Tooltip == "当前：对数显示｜点击切换为线性"
                    && baseLog != null && baseLog.Tooltip == "当前：线性显示｜点击切换为对数", "");

                // Base visible button: real click commits A session, Undo restores.
                Rectangle bv = bt.HeaderVisibleRect;
                RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                    bv.Left + bv.Width / 2, bv.Top + bv.Height / 2, 0));
                RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1,
                    bv.Left + bv.Width / 2, bv.Top + bv.Height / 2, 0));
                Application.DoEvents();
                Check("T313 header base visible click commits", !c.Doc.SvBaseVisible
                    && !c.Prod.SvBaseVisibleForTest, "");
                Check("T313 header base visible undo", c.Mf.TryUndoBeatmapEdit() && c.Doc.SvBaseVisible
                    && c.Prod.SvBaseVisibleForTest, "");

                // Drag user layer: insert line, Up once commit, Undo.
                T303Refresh(c, 3000);
                PatternTrack dragTrack = T313Track(c, "t303-layer-a");
                PatternTrack destTrack = c.Prod.LastGeometry.Tracks.Length > 2
                    ? c.Prod.LastGeometry.Tracks[2] : null;
                if (dragTrack != null && destTrack != null)
                {
                    int undo0 = c.Undo.Count(c.Project, c.Doc.Id);
                    Rectangle dh = dragTrack.HeaderDragHandleRect;
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                        dh.Left + dh.Width / 2, dh.Top + dh.Height / 2, 0));
                    Application.DoEvents();
                    bool active = c.Prod.HeaderDragActiveForTest;
                    int dx = destTrack.Rect.Left + destTrack.Rect.Width / 2;
                    int dy = dh.Top + dh.Height / 2;
                    RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, dx, dy, 0));
                    Application.DoEvents();
                    int ins = c.Prod.HeaderDragInsertIndexForTest;
                    bool line = !c.Prod.HeaderDragInsertLineForTest.IsEmpty;
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, dx, dy, 0));
                    Application.DoEvents();
                    Check("T313 header drag feedback/commit", active && ins >= 0 && line
                        && c.Doc.SvLayers.Count > 1 && c.Doc.SvLayers[0].Id != "t303-layer-a"
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo0 + 1, "active=" + active + " ins=" + ins + " line=" + line);
                    Check("T313 header drag undo", c.Mf.TryUndoBeatmapEdit()
                        && c.Doc.SvLayers[0].Id == "t303-layer-a", "");
                }

                // Cancel drag: no commit/undo.
                if (dragTrack != null)
                {
                    T303Refresh(c, 3000);
                    int undo1 = c.Undo.Count(c.Project, c.Doc.Id);
                    Rectangle dh = dragTrack.HeaderDragHandleRect;
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                        dh.Left + dh.Width / 2, dh.Top + dh.Height / 2, 0));
                    Application.DoEvents();
                    c.Prod.OnPatternTransientLost();
                    Check("T313 header drag cancel zero write", !c.Prod.HeaderDragActiveForTest
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo1, "");
                }

                // Rename at the production track header: cancel/empty/same/legal.
                T303Refresh(c, 3000);
                PatternTrack rt = T313Track(c, "t303-layer-a");
                if (rt != null)
                {
                    int undo1 = c.Undo.Count(c.Project, c.Doc.Id);
                    string detail;
                    Check("T313 rename inline cancel", T313RenameInline(c, rt, "T313 Changed", false, out detail)
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a").Name == "T303 A"
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo1, detail);
                    Check("T313 rename inline empty", T313RenameInline(c, rt, "   ", true, out detail)
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a").Name == "T303 A"
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo1, detail);
                    Check("T313 rename inline same", T313RenameInline(c, rt, "T303 A", true, out detail)
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a").Name == "T303 A"
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo1, detail);
                    Check("T313 rename inline legal", T313RenameInline(c, rt, "T313 Rename Actual", true, out detail)
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a").Name == "T313 Rename Actual"
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo1 + 1, detail);
                    Check("T313 rename inline undo", c.Mf.TryUndoBeatmapEdit()
                        && FindLayerById(c.Doc.SvLayers, "t303-layer-a").Name == "T303 A", "");
                }

                // The fixed base track is the only header entry before the first user layer.
                c.Doc.SvLayers.Clear();
                T303Refresh(c, 3000);
                PatternTrack only = T313Track(c, "base");
                PatternHeaderHitTargetForTest create = T313Target(c, only, PatternHeaderButtonKind.NewLayer);
                Check("T313 base-only new layer enabled", c.Prod.LastGeometry.Tracks.Length == 1
                    && only != null && create != null && create.Enabled, "");
                if (only != null && create != null)
                {
                    int undoBefore = c.Undo.Count(c.Project, c.Doc.Id);
                    Point edge = new Point(create.Rect.Left, T313HeaderCenter(create.Rect).Y);
                    RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, edge.X, edge.Y, 0));
                    RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, edge.X, edge.Y, 0));
                    Check("T313 base-only left edge creates first empty user layer",
                        c.Doc.SvLayers.Count == 1 && c.Doc.SvLayers[0].Bars.Count == 0
                        && c.Undo.Count(c.Project, c.Doc.Id) == undoBefore + 1, "");
                    Check("T313 base-only first user layer undo",
                        c.Mf.TryUndoBeatmapEdit() && c.Doc.SvLayers.Count == 0, "");
                }
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void T313RunBaseHidden()
        {
            string fixture = T310CreateFixture("red");
            if (fixture == null) return;
            T297Ctx c = T310Context(fixture, T310ChartRed());
            if (c == null) { T298Cleanup(null, fixture); return; }
            try
            {
                string pathBefore = c.Doc.ChartPath;
                int redCount = 0, noteCount = c.Pv.Chart.HitObjects.Count;
                foreach (OsuTimingPoint tp in c.Pv.Chart.TimingPoints) if (tp != null && tp.Uninherited) redCount++;
                c.Doc.SvBaseVisible = false;
                c.Mf.RefreshSvTrackHost();
                c.Pv.SetSvFinalCompositeForHost(c.Project, c.Doc);
                T303Refresh(c, 3000);
                Check("T313 base hidden no curve/1x/label", c.Prod.BaseCurveSegmentsForTest.Count == 0
                    && !c.Prod.BaseOneXVisibleForTest("base") && T304Label(c, "base") == null, "");
                Check("T313 base hidden keeps chart/red/notes", c.Doc.ChartPath == pathBefore
                    && c.Pv.Chart.HitObjects.Count == noteCount
                    && CountRed(c.Pv.Chart) == redCount, "");

                CompositeInput input;
                string error;
                Check("T313 base hidden adapter build", SvCompositeAdapter.TryBuildInput(c.Project, c.Doc,
                    c.Pv.Chart, out input, out error) && input != null, error);
                int baseGreens = 0;
                foreach (CompositeBaseEvent be in input.BaseEvents)
                {
                    if (be == null) continue;
                    if (be.Kind == CompositeEventKind.BaseGreen || be.Kind == CompositeEventKind.BaseRed
                        || be.Kind == CompositeEventKind.Initial) { if (be.Kind == CompositeEventKind.BaseGreen) baseGreens++; }
                }
                Check("T313 base hidden adapter neutral only", input.BaseEvents.Count == 1
                    && input.BaseEvents[0].Kind == CompositeEventKind.Initial && input.BaseEvents[0].Sv == 1.0
                    && baseGreens == 0, "count=" + input.BaseEvents.Count);

                CompositeResult hiddenResult;
                Check("T313 base hidden compose", SvCompositeAdapter.TryCompose(c.Project, c.Doc, c.Pv.Chart,
                    out hiddenResult, out error) && hiddenResult != null, error);
                Check("T313 hidden final same Last result", c.Pv.LastSvFinalResult != null
                    && c.Pv.LastSvFinalResult.Events != null, "");
                string copied = null; string prompt; int prompts;
                int writes = 0;
                Check("T313 hidden copy click", T310Click(c, null,
                    delegate(string text) { writes++; copied = text; }, out prompt, out prompts)
                    && writes == 1 && prompts == 0,
                    "writes=" + writes + " prompts=" + prompts + " status=" + c.Mf.LastSvFinalGreenCopyStatus
                    + " wrote=" + c.Mf.LastSvFinalGreenCopyWrote);
                Check("T313 hidden copy same Last result", copied != null
                    && copied == T310DefaultPlan(c), "");

                // Display zoom/log must not recompose/copy output.
                int builds = c.Pv.SvFinalCompositionBuildCount;
                CompositeResult beforeResult = c.Pv.LastSvFinalResult;
                c.Pv.PreviewSpanMs = Math.Max(800, c.Pv.PreviewSpanMs / 2.0);
                Application.DoEvents();
                Check("T313 hidden display no compose", c.Pv.LastSvFinalResult == beforeResult
                    && c.Pv.SvFinalCompositionBuildCount == builds, "");

                // Save/reopen hidden + Undo.
                string dir = T313NewDir();
                try
                {
                    string save = Path.Combine(dir, "hidden.svproj");
                    ProjectFile.Save(c.Project, save);
                    Doc re = ProjectFile.Load(save);
                    BeatmapDoc reDoc = re == null ? null : re.FindBeatmapById(c.Doc.Id);
                    Check("T313 hidden UI save/reopen", reDoc != null && !reDoc.SvBaseVisible, "");
                }
                finally { try { Directory.Delete(dir, true); } catch { } }
                c.Mf.TryUndoBeatmapEdit();
                c.Doc.SvBaseVisible = true;
                c.Mf.RefreshSvTrackHost();
                Check("T313 hidden restore visible", c.Doc.SvBaseVisible, "");
            }
            finally { T298Cleanup(c, fixture); }
        }

        static int CountRed(OsuChart chart)
        {
            int n = 0;
            if (chart == null || chart.TimingPoints == null) return n;
            foreach (OsuTimingPoint tp in chart.TimingPoints) if (tp != null && tp.Uninherited) n++;
            return n;
        }

        static void RunSection_86()
        {
            Console.WriteLine("---- 86. T313 SV base visibility/header model ----");
            TestBeatInlineNames();
            T313RunModel();
            T313RunPersistence();
            T313RunSession();
            T313RunCommitAtomic();
            T313RunHeaderActual();
            T313RunBaseHidden();
        }
    }
}
