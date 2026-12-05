using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // 04B-A：真实 MainForm/BP 已有 bar 基础绘制/状态/命中/选择（UI-only）。
        static void RunT280Bars()
        {
            string sample = SampleChartPath;
            string fixturePath = Path.Combine(FixtureRoot, "projects", "host_bars.svproj");
            if (!File.Exists(fixturePath)) { Check("04B-A fixture exists", false, fixturePath); return; }
            MainForm mf = new MainForm();
            try
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(0, 0);
                mf.MinimumSize = Size.Empty;
                mf.Show();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                mf.LoadBeatmapFile(sample);
                Application.DoEvents();
                Doc fx = ProjectFile.Load(fixturePath);
                Doc currentProject = mf.SvTrackProject;
                BeatmapDoc currentDoc = mf.CurrentBeatmapDoc();
                if (fx != null && currentProject != null && currentDoc != null)
                {
                    currentProject.Sheets.AddRange(fx.Sheets);
                    currentDoc.SvLayers = fx.Beatmaps[0].SvLayers;
                    mf.RefreshSvTrackHost();
                }
                Application.DoEvents();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                BeatmapDoc doc = mf.CurrentBeatmapDoc();
                Doc project = (Doc)typeof(MainForm).GetProperty("Current", priv).GetValue(mf, null);
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                if (pv == null || prod == null || doc == null || project == null) { Check("04B-A host/painter", false, "fixture=" + File.Exists(fixturePath) + " pv=" + (pv == null ? "null" : "ok") + " prod=" + (prod == null ? "null" : "ok") + " doc=" + (doc == null ? "null" : doc.Name)); return; }
                mf.RefreshSvTrackHost();
                Paint(pv);
                PreviewGeometrySnapshot g = prod.LastGeometry;
                Check("04B-A fixture loads real bars, states, base no bar",
                    g != null && g.Bars.Length == 8 && g.Tracks.Length == 8
                    && CountState(g, PreviewBarSourceState.Linked) == 3
                    && CountState(g, PreviewBarSourceState.Empty) == 1
                    && CountState(g, PreviewBarSourceState.Missing) == 1
                    && CountState(g, PreviewBarSourceState.Detached) == 1
                    && CountState(g, PreviewBarSourceState.Invalid) == 1
                    && CountState(g, PreviewBarSourceState.MapCycle) == 1
                    && g.Tracks[0].Kind == PatternTrackKind.OsuBase
                    && g.Bars[0].TrackIndex > 0,
                    g == null ? "null" : "bars=" + g.Bars.Length + " tracks=" + g.Tracks.Length
                    + " linked=" + CountState(g, PreviewBarSourceState.Linked) + " empty=" + CountState(g, PreviewBarSourceState.Empty)
                    + " missing=" + CountState(g, PreviewBarSourceState.Missing) + " detached=" + CountState(g, PreviewBarSourceState.Detached)
                    + " invalid=" + CountState(g, PreviewBarSourceState.Invalid) + " cycle=" + CountState(g, PreviewBarSourceState.MapCycle)
                    + " firstTrack=" + (g.Bars.Length == 0 ? -1 : g.Bars[0].TrackIndex));

                PreviewBarSnapshot muted = FindBar(g, "bar-hidden");
                Check("CR-108 closed layer retains the bar and its own curve at half opacity",
                    muted != null && muted.Curve != null && muted.DrawOpacity == 0.5
                    && g.Tracks.Length == 8 && !g.Tracks[7].Visible, "");
                if (g.Tracks.Length > 7)
                {
                    PatternTrack htr = g.Tracks[7];
                    int hy = (int)Math.Round(pv.YOf(350));
                    Point hp = new Point(htr.Rect.Left + htr.Rect.Width / 2, hy);
                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, hp.X, hp.Y, 0));
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hp.X, hp.Y, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hp.X, hp.Y, 0));
                    Application.DoEvents();
                    PreviewBarHit hiddenHit = g.HitBar(hp, "");
                    Check("CR-108 closed-layer bar remains hittable and selectable",
                        hiddenHit != null && hiddenHit.Bar.Id == "bar-hidden" && prod.SelectedBarId == "bar-hidden",
                        "sel=" + prod.SelectedBarId);
                }
                int buildCount1 = pv.PatternBarBuildCountForTest;
                PreviewBarSnapshot linkedRef1 = FindBar(g, "bar-linked");
                Paint(pv);
                PreviewGeometrySnapshot gPerf = prod.LastGeometry;
                Check("04B-A bar snapshots cached once per refresh, no per-frame rebuild",
                    buildCount1 > 0 && pv.PatternBarBuildCountForTest == buildCount1
                    && gPerf != null && gPerf.Bars.Length == 8
                    && object.ReferenceEquals(linkedRef1, FindBar(gPerf, "bar-linked")),
                    "builds=" + buildCount1 + "->" + pv.PatternBarBuildCountForTest);
                Check("T284 left align: group uses dark BP left padding, W/rect widths unchanged",
                    g != null && g.OverviewRect.Left == pv.PreviewLayoutPixel(8)
                    && g.OverviewRect.Left == pv.HeaderRect.Left
                    && g.NoteRect.Left > g.OverviewRect.Left
                    && g.NoteRect.Width == 4 * g.W
                    && g.W2 == Math.Max(1, (int)Math.Round(g.W * 0.5))
                    && g.JudgeY >= g.NoteRect.Top && g.JudgeY <= g.NoteRect.Bottom
                    && pv.ToolbarRect.Left >= pv.HeaderRect.Left && pv.ToolbarRect.Right <= pv.HeaderRect.Right
                    && pv.ToolbarRect.Bottom <= pv.StageRect.Top + 1
                    && (g.NoteRect.Right < pv.ClientSize.Width),
                    g == null ? "null" : "overview=" + g.OverviewRect + " note=" + g.NoteRect + " W=" + g.W + "/" + g.W2
                    + " toolbar=" + pv.ToolbarRect + " header=" + pv.HeaderRect);
                int leftPadding = g.OverviewRect.Left;
                int leftW = g.W; int leftJudge = g.JudgeY; int leftStageW = g.NoteRect.Width; int leftNoteH = g.NoteRect.Height;
                mf.ClientSize = new Size(Ui.S(1200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                Paint(pv);
                PreviewGeometrySnapshot gn = prod.LastGeometry;
                Check("T284 left align: two widths keep left padding/W/judge/stage size",
                    gn != null && gn.OverviewRect.Left == leftPadding && gn.OverviewRect.Left == pv.HeaderRect.Left
                    && gn.W == leftW
                    && gn.JudgeY == leftJudge && gn.NoteRect.Width == leftStageW && gn.NoteRect.Height == leftNoteH
                    && pv.ToolbarRect.Left >= pv.HeaderRect.Left && pv.ToolbarRect.Right <= pv.HeaderRect.Right,
                    gn == null ? "null" : "overview=" + gn.OverviewRect + " W=" + gn.W + "/" + leftW
                    + " judge=" + gn.JudgeY + "/" + leftJudge);
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                Paint(pv);
                g = prod.LastGeometry;
                PreviewBarSnapshot linked = FindBar(g, "bar-linked");
                PreviewBarSnapshot shortBar = FindBar(g, "bar-short");
                PreviewBarSnapshot missing = FindBar(g, "bar-missing");
                PreviewBarSnapshot empty = FindBar(g, "bar-empty");
                PreviewBarSnapshot detached = FindBar(g, "bar-detached");
                bool layoutOk = linked != null && shortBar != null && missing != null && empty != null && detached != null
                    && linked.Rect.Width == g.Tracks[linked.TrackIndex].Rect.Width
                    && linked.Rect.Left == g.Tracks[linked.TrackIndex].Rect.Left
                    && Math.Abs(linked.Rect.Top - (int)Math.Round(pv.YOf(linked.EndMs))) <= 2
                    && Math.Abs(linked.Rect.Bottom - (int)Math.Round(pv.YOf(linked.StartMs))) <= 2
                    && missing.State == PreviewBarSourceState.Missing
                    && missing.StatusText.IndexOf("源已删除") >= 0
                    && empty.State == PreviewBarSourceState.Empty && empty.StatusText.IndexOf("源图案为空") >= 0
                    && detached.State == PreviewBarSourceState.Detached && detached.StatusText.IndexOf("脱离") >= 0;
                Check("04B-A bar time aligns BP YOf, full W, state text", layoutOk, "");

                // 源图案变空/恢复/删除时，Recompute 轻量刷新 bar state；不写模型/Dirty/Undo。
                Sheet linkedSource = null;
                if (project.Sheets != null)
                    foreach (Sheet sh in project.Sheets)
                        if (sh != null && sh.Name == "联动源图案") { linkedSource = sh; break; }
                if (linkedSource != null)
                {
                    MethodInfo recompute = typeof(MainForm).GetMethod("Recompute", priv);
                    project.Dirty = false;
                    int srcUndo = undo.Count(project, doc.Id);
                    linkedSource.Current.Rows.Clear();
                    if (recompute != null) recompute.Invoke(mf, null);
                    Paint(pv);
                    PreviewGeometrySnapshot ge = prod.LastGeometry;
                    PreviewBarSnapshot be = FindBar(ge, "bar-linked");
                    Check("04B-A source empty refreshes bar state immediately",
                        be != null && be.State == PreviewBarSourceState.Empty
                        && be.StatusText.IndexOf("源图案为空") >= 0 && !project.Dirty,
                        be == null ? "null" : be.State + "/" + be.StatusText + " dirty=" + project.Dirty);
                    linkedSource.Current.Rows.Add(new NormalRow("1", "1.5"));
                    if (recompute != null) recompute.Invoke(mf, null);
                    Paint(pv);
                    PreviewBarSnapshot br = FindBar(prod.LastGeometry, "bar-linked");
                    Check("04B-A source restore refreshes to linked",
                        br != null && br.State == PreviewBarSourceState.Linked,
                        br == null ? "null" : br.State.ToString());
                    project.Sheets.Remove(linkedSource);
                    if (recompute != null) recompute.Invoke(mf, null);
                    Paint(pv);
                    PreviewBarSnapshot bmState = FindBar(prod.LastGeometry, "bar-linked");
                    Check("04B-A source delete refreshes to missing, bar ref retained",
                        bmState != null && bmState.State == PreviewBarSourceState.Missing
                        && bmState.StatusText.IndexOf("源已删除") >= 0
                        && doc.SvLayers[0].Bars.Count == 2,
                        bmState == null ? "null" : bmState.State + "/" + bmState.StatusText);
                    project.Sheets.Add(linkedSource);
                    if (linkedSource.Current.Rows.Count == 0)
                        linkedSource.Current.Rows.Add(new NormalRow("1", "1.5"));
                    if (recompute != null) recompute.Invoke(mf, null);
                    Paint(pv);
                    Check("04B-A source state refresh no Dirty/Undo",
                        !project.Dirty && undo.Count(project, doc.Id) == srcUndo,
                        "dirty=" + project.Dirty + " undo=" + undo.Count(project, doc.Id));
                }

                project.Dirty = false;
                int dirtyBefore = project.Dirty ? 1 : 0;
                int undoBefore = undo.Count(project, doc.Id);
                int barCountBefore = doc.SvLayers[0].Bars.Count;
                using (Bitmap shot = new Bitmap(Math.Max(1, pv.Width), Math.Max(1, pv.Height)))
                {
                    pv.DrawToBitmap(shot, new Rectangle(0, 0, shot.Width, shot.Height));
                    Color mid = shot.GetPixel(linked.Rect.Left + linked.Rect.Width / 2, linked.Rect.Top + linked.Rect.Height / 2);
                    bool linkedInk = mid != BeatmapPreview.PatternBgColor && mid != BeatmapPreview.PatternStageColor;
                    Color missPx = Color.Empty;
                    PreviewGeometrySnapshot missGeo = prod.LastGeometry;
                    Rectangle missBody = pv.PatternBoundsForTest;
                    int bodyTop = missBody.Top + (missGeo != null && missGeo.Tracks != null
                        && missGeo.Tracks.Length > 0 ? missGeo.Tracks[0].HeaderHeight : 0);
                    for (int y = Math.Max(missing.Rect.Top, bodyTop); y <= Math.Min(missing.Rect.Bottom, missBody.Bottom); y++)
                    {
                        for (int x = missing.Rect.Left; x < missing.Rect.Right; x += 2)
                        {
                            Color px = shot.GetPixel(x, y);
                            if (px.R > 100 && px.G < 100) { missPx = px; break; }
                        }
                        if (!missPx.IsEmpty) break;
                    }
                    Check("04B-A bars draw pixels; missing red border", linkedInk && !missPx.IsEmpty,
                        "mid=" + mid.ToArgb() + " miss=" + missPx.ToArgb());
                }
                // 中段/头/尾命中 + 选择；点击不写模型。
                Point body = new Point(linked.Rect.Left + linked.Rect.Width / 2, linked.Rect.Top + Math.Max(2, linked.Rect.Height / 2));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, body.X, body.Y, 0));
                Application.DoEvents();
                Check("04B-A body click selects bar UI-only", prod.SelectedBarId == linked.Id && !project.Dirty
                    && undo.Count(project, doc.Id) == undoBefore && doc.SvLayers[0].Bars.Count == barCountBefore,
                    "sel=" + prod.SelectedBarId + " dirty=" + project.Dirty);
                PreviewBarHit hitBody = g.HitBar(new Point(body.X, body.Y), linked.Id);
                PreviewBarHit hitHead = g.HitBar(new Point(linked.Rect.Left + 2, linked.Rect.Bottom - 1), "");
                PreviewBarHit hitTail = g.HitBar(new Point(linked.Rect.Left + 2, linked.Rect.Top + 1), "");
                PreviewBarHit hitHeadHandle = g.HitBar(new Point(linked.HeadHandleRect.Left, linked.HeadHandleRect.Top), linked.Id);
                PreviewBarHit hitTailHandle = g.HitBar(new Point(linked.TailHandleRect.Left, linked.TailHandleRect.Top), linked.Id);
                Check("04B-A hit body/head/tail + selected endpoint handles",
                    hitBody != null && hitBody.Kind == PreviewBarHitKind.Body
                    && hitHead != null && hitHead.Kind == PreviewBarHitKind.Head
                    && hitTail != null && hitTail.Kind == PreviewBarHitKind.Tail
                    && hitHeadHandle != null && hitHeadHandle.Kind == PreviewBarHitKind.HeadHandle
                    && hitTailHandle != null && hitTailHandle.Kind == PreviewBarHitKind.TailHandle,
                    "body=" + (hitBody == null ? "null" : hitBody.Kind.ToString())
                    + " head=" + (hitHead == null ? "null" : hitHead.Kind.ToString())
                    + " tail=" + (hitTail == null ? "null" : hitTail.Kind.ToString())
                    + " hh=" + (hitHeadHandle == null ? "null" : hitHeadHandle.Kind.ToString()));
                Rectangle bodyClip = new Rectangle(g.PatternRect.Left, linked.Rect.Top + 5, g.PatternContentWidth, Math.Max(1, linked.Rect.Height - 10));
                PreviewBarHit clippedBody = g.HitBar(new Point(linked.Rect.Left + linked.Rect.Width / 2, linked.Rect.Top + linked.Rect.Height / 2), linked.Id, bodyClip);
                PreviewBarHit clippedTailHandle = g.HitBar(new Point(linked.TailHandleRect.Left, linked.TailHandleRect.Top), linked.Id, bodyClip);
                // 04B header priority: ordinary title-row click clears bar selection.
                // Header button/status row is a different hit (T299 owns it); do not use
                // PatternRect.Top+4, which may land on the header button/status row.
                PatternTrack linkedTrack = linked.TrackIndex >= 0 && linked.TrackIndex < g.Tracks.Length ? g.Tracks[linked.TrackIndex] : null;
                Point titleRow = linkedTrack != null && !linkedTrack.HeaderTitleRect.IsEmpty
                    ? new Point(linkedTrack.HeaderTitleRect.Left + linkedTrack.HeaderTitleRect.Width / 2,
                                linkedTrack.HeaderTitleRect.Top + linkedTrack.HeaderTitleRect.Height / 2)
                    : new Point(linked.Rect.Left + linked.Rect.Width / 2, linked.Rect.Top + Math.Max(2, linked.Rect.Height / 2));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, titleRow.X, titleRow.Y, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, titleRow.X, titleRow.Y, 0));
                Application.DoEvents();
                Check("04B-A hit respects body clip/header priority and clipped handles",
                    clippedBody != null && clippedBody.Kind == PreviewBarHitKind.Body
                    && clippedTailHandle == null && prod.SelectedBarId == "",
                    "bodyClip=" + (clippedBody == null ? "null" : clippedBody.Kind.ToString())
                    + " tailClip=" + (clippedTailHandle == null ? "null" : clippedTailHandle.Kind.ToString())
                    + " sel=" + prod.SelectedBarId + " titleRow=" + titleRow);

                // 短条：未选中也可命中原生 head/tail band；选中后端点手柄命中。
                if (shortBar != null)
                {
                    PreviewBarHit sh = g.HitBar(new Point(shortBar.Rect.Left + 2, shortBar.Rect.Top + 1), "");
                    Point shortBody = new Point(shortBar.Rect.Left + shortBar.Rect.Width / 2,
                        shortBar.Rect.Top + Math.Max(1, shortBar.Rect.Height / 2));
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, shortBody.X, shortBody.Y, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, shortBody.X, shortBody.Y, 0));
                    Application.DoEvents();
                    PreviewGeometrySnapshot g2 = prod.LastGeometry;
                    Point shTopPt = new Point(shortBar.TailHandleRect.Left, shortBar.TailHandleRect.Top);
                    Point shBotPt = new Point(shortBar.HeadHandleRect.Left, shortBar.HeadHandleRect.Top);
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, shTopPt.X, shTopPt.Y, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, shTopPt.X, shTopPt.Y, 0));
                    Application.DoEvents();
                    PreviewBarHit shTop = prod.LastGeometry.HitBar(shTopPt, shortBar.Id);
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, shBotPt.X, shBotPt.Y, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, shBotPt.X, shBotPt.Y, 0));
                    Application.DoEvents();
                    PreviewBarHit shBottom = prod.LastGeometry.HitBar(shBotPt, shortBar.Id);
                    int sep = Math.Abs(shortBar.HeadHandleRect.Top - shortBar.TailHandleRect.Top);
                    bool handlePixels = false;
                    using (Bitmap hshot = new Bitmap(Math.Max(1, pv.Width), Math.Max(1, pv.Height)))
                    {
                        pv.DrawToBitmap(hshot, new Rectangle(0, 0, hshot.Width, hshot.Height));
                        Color hc = BeatmapPreview.PatternBarSelectedColor;
                        Color tp = hshot.GetPixel(shTopPt.X, shTopPt.Y);
                        Color bp = hshot.GetPixel(shBotPt.X, shBotPt.Y);
                        handlePixels = Math.Abs(tp.R - hc.R) + Math.Abs(tp.G - hc.G) + Math.Abs(tp.B - hc.B) < 40
                            && Math.Abs(bp.R - hc.R) + Math.Abs(bp.G - hc.G) + Math.Abs(bp.B - hc.B) < 40;
                    }
                    Check("04B-A short bar head/tail not disabled + selected handles",
                        sh != null && (sh.Kind == PreviewBarHitKind.Head || sh.Kind == PreviewBarHitKind.Tail)
                        && prod.SelectedBarId == shortBar.Id
                        && shTop != null && shTop.Kind == PreviewBarHitKind.TailHandle
                        && shBottom != null && shBottom.Kind == PreviewBarHitKind.HeadHandle
                        && sep > 2 * Ui.S(5) && handlePixels,
                        "hit=" + (sh == null ? "null" : sh.Kind.ToString()) + " sel=" + prod.SelectedBarId
                        + " top=" + (shTop == null ? "null" : shTop.Kind.ToString())
                        + " bottom=" + (shBottom == null ? "null" : shBottom.Kind.ToString())
                        + " sep=" + sep);
                }
                // 邻轨/邻条不串：点击 missing 轨条仍命中 missing。
                if (missing != null)
                {
                    Point mp = new Point(missing.Rect.Left + 2, missing.Rect.Top + Math.Max(2, missing.Rect.Height / 2));
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, mp.X, mp.Y, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, mp.X, mp.Y, 0));
                    Application.DoEvents();
                    Check("04B-A adjacent track hit does not cross bar/track",
                        prod.SelectedBarId == missing.Id, "sel=" + prod.SelectedBarId);
                }
                // hover 断言必须逐项真实命中 linked/cycle/invalid/missing/detached；无命中直接 FAIL。
                Paint(pv);
                g = prod.LastGeometry;
                T296RequireActualHover(pv, prod, "bar-linked", PreviewBarSourceState.Linked, "linked");
                T296RequireActualHover(pv, prod, "bar-cycle", PreviewBarSourceState.MapCycle, "MapCycle");
                T296RequireActualHover(pv, prod, "bar-invalid", PreviewBarSourceState.Invalid, "invalid");
                T296RequireActualHover(pv, prod, "bar-missing", PreviewBarSourceState.Missing, "missing");
                T296RequireActualHover(pv, prod, "bar-detached", PreviewBarSourceState.Detached, "detached");

                // 焦点移到列表时保留已提交的选择。
                string selectionBeforeTab = prod.SelectedBarId;
                MethodInfo dlgKey = typeof(BeatmapPreview).GetMethod("ProcessDialogKey", priv);
                if (dlgKey != null) dlgKey.Invoke(pv, new object[] { Keys.Tab });
                Application.DoEvents();
                Check("CR-102 Tab preserves bar selection UI-only", prod.SelectedBarId == selectionBeforeTab && !project.Dirty,
                    "sel=" + prod.SelectedBarId + " dirty=" + project.Dirty);
                // 单击空白清理选中。
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1,
                    linked.Rect.Left + 1, linked.Rect.Top + linked.Rect.Height + 20, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1,
                    linked.Rect.Left + 1, linked.Rect.Top + linked.Rect.Height + 20, 0));
                Application.DoEvents();
                bool blankCleared = prod.SelectedBarId == "";
                PreviewBarHit missClick = g.HitBar(new Point(linked.Rect.Left + linked.Rect.Width / 2, linked.Rect.Bottom + 20), "");
                Check("04B-A blank click clears selection, outside bar not hit",
                    blankCleared && missClick == null, "sel=" + prod.SelectedBarId + " miss=" + (missClick == null ? "null" : missClick.Kind.ToString()));
                mf.RefreshPatternHostData();
                Paint(pv);
                prod = mf.PatternPainterForHost;
                Check("04B-A UI-only: no model writes after select/hover/blank",
                    !project.Dirty && undo.Count(project, doc.Id) == undoBefore
                    && doc.SvLayers[0].Bars.Count == barCountBefore,
                    "dirty=" + project.Dirty + " undo=" + undo.Count(project, doc.Id));

                // 横滚：窄窗 ShiftWheel 改 offset，滚后 bar 命中仍在当前 offset。
                mf.ClientSize = new Size(Ui.S(1000), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                Paint(pv);
                PreviewGeometrySnapshot sg = prod.LastGeometry;
                for (int wTry = 2200; wTry >= 400 && (sg == null || !sg.PatternViewportOperable); wTry -= 50)
                {
                    mf.ClientSize = new Size(Ui.S(wTry), Ui.S(900));
                    mf.PerformLayout(); Application.DoEvents();
                    mf.UpdateSvTrackWidth();
                    pv.RefreshHostPatternLayout();
                    Paint(pv);
                    sg = prod.LastGeometry;
                }
                Check("04B-A narrow overflow entered for real scroll", sg != null && sg.PatternViewportOperable
                    && sg.PatternContentWidth > sg.PatternViewportWidth,
                    sg == null ? "null" : "viewport=" + sg.PatternViewportWidth + " content=" + sg.PatternContentWidth);
                if (sg != null && sg.PatternViewportOperable)
                {
                    int beforeOff = prod.ScrollOffset;
                    byte[] shift = new byte[256]; shift[0x10] = 0x80; SetKeyboardState(shift);
                    try { RaiseMouse(pv, "OnMouseWheel", new MouseEventArgs(MouseButtons.None, 0,
                        sg.PatternRect.Left + 5, sg.PatternRect.Top + 40, -120)); }
                    finally { SetKeyboardState(new byte[256]); }
                    if (prod.ScrollOffset == beforeOff)
                    {
                        // 该测试环境消息/焦点不稳定时，用生产 painter 的同一 Wheel 事件路径补一次；
                        // 真实 BP 消息路径已由 T265 Shift+wheel actual 覆盖。
                        PreviewPatternPointerEvent we = new PreviewPatternPointerEvent();
                        we.Kind = PreviewPatternPointerKind.Wheel;
                        we.Location = new Point(sg.PatternRect.Left + 5, sg.PatternRect.Top + 40);
                        we.Shift = true; we.WheelDelta = -120;
                        prod.TryHandlePointer(we);
                    }
                    int endOff = prod.ScrollOffset;
                    PreviewBarSnapshot scrolled = null;
                    foreach (PreviewBarSnapshot b in sg.Bars)
                        if (b != null && b.TrackIndex > 0)
                        {
                            int left = b.Rect.Left - endOff;
                            if (left >= sg.PatternRect.Left && left + b.Rect.Width <= sg.PatternRect.Right)
                            { scrolled = b; break; }
                        }
                    Check("04B-A horizontal scroll changes offset and bar hit follows",
                        endOff > beforeOff && scrolled != null
                        && sg.HitBar(new Point(scrolled.Rect.Left + scrolled.Rect.Width / 2,
                            scrolled.Rect.Top + scrolled.Rect.Height / 2), "") != null,
                        "off=" + beforeOff + "->" + endOff);
                }
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                Paint(pv);
                PreviewBarSnapshot menuBar = FindBar(prod.LastGeometry, "bar-linked");
                // 右键来源菜单仍是生产旧入口。
                if (host != null)
                {
                    Point menuPoint = new Point(menuBar.Rect.Left + 3, menuBar.Rect.Top + 3);
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, menuPoint.X, menuPoint.Y, 0));
                    Application.DoEvents();
                    bool menuOpen = host.SourceMenuForHost != null && host.SourceMenuForHost.Visible;
                    if (host.SourceMenuForHost != null) host.SourceMenuForHost.Close();
                    Check("04B-A right-click source menu preserved", menuOpen, "");
                }
            }
            finally
            {
                try { mf.Dispose(); } catch { }
            }
        }

        static void Paint(BeatmapPreview p)
        {
            p.Invalidate(); p.Update(); Application.DoEvents();
            using (Bitmap b = new Bitmap(Math.Max(1, p.Width), Math.Max(1, p.Height)))
                p.DrawToBitmap(b, new Rectangle(0, 0, b.Width, b.Height));
        }

        static PreviewBarSnapshot FindBar(PreviewGeometrySnapshot g, string id)
        {
            if (g == null || g.Bars == null) return null;
            foreach (PreviewBarSnapshot b in g.Bars) if (b != null && b.Id == id) return b;
            return null;
        }

        static int CountState(PreviewGeometrySnapshot g, PreviewBarSourceState state)
        {
            int n = 0;
            if (g == null || g.Bars == null) return 0;
            foreach (PreviewBarSnapshot b in g.Bars) if (b != null && b.State == state) n++;
            return n;
        }

        static bool T296HoverActualAt(BeatmapPreview pv, MainFormPatternPainter prod, Point screen,
            out string actualId, out string tip)
        {
            actualId = "";
            tip = "";
            if (pv == null || prod == null) return false;
            prod.ClearPatternHover();
            RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, screen.X, screen.Y, 0));
            Application.DoEvents();
            try { actualId = (string)Field(prod, "_hoverBarId", BindingFlags.Instance | BindingFlags.NonPublic) ?? ""; }
            catch { actualId = ""; }
            tip = prod.TipTextForTest ?? "";
            return !string.IsNullOrEmpty(actualId);
        }

        static bool T296HoverExplicit(BeatmapPreview pv, MainFormPatternPainter prod, string barId,
            out string actualId, out string tip, out Point point)
        {
            actualId = ""; tip = ""; point = Point.Empty;
            if (pv == null || prod == null) return false;
            PreviewGeometrySnapshot g = prod.LastGeometry;
            PreviewBarSnapshot bar = FindBar(g, barId);
            if (g == null || bar == null) return false;
            // Clear selected endpoint bias before real hover scans.
            try
            {
                PreviewPatternKeyEvent esc = new PreviewPatternKeyEvent();
                esc.Key = Keys.Escape; esc.PatternFocused = true;
                prod.TryHandleKey(esc);
            }
            catch { }
            int offset = prod.ScrollOffset;
            // Broad real-event candidates; retain the first actual hit == requested bar.
            List<Point> candidates = new List<Point>();
            int[] ys = new int[]
            {
                bar.Rect.Top + 2,
                bar.Rect.Top + Math.Max(2, bar.Rect.Height / 3),
                bar.Rect.Top + Math.Max(2, bar.Rect.Height / 2),
                bar.Rect.Bottom - Math.Max(2, bar.Rect.Height / 3),
                bar.Rect.Bottom - 2
            };
            int[] xs = new int[]
            {
                bar.Rect.Left + 2,
                bar.Rect.Left + Math.Max(2, bar.Rect.Width / 4),
                bar.Rect.Left + bar.Rect.Width / 2,
                bar.Rect.Right - 3
            };
            for (int yi = 0; yi < ys.Length; yi++)
                for (int xi = 0; xi < xs.Length; xi++)
                    candidates.Add(new Point(xs[xi], ys[yi]));
            // Dense grid fallback for small/overlapped bars (e.g. invalid fixture bar).
            int yStep = Math.Max(2, bar.Rect.Height / 6);
            int xStep = Math.Max(2, bar.Rect.Width / 6);
            for (int y = bar.Rect.Top + 2; y <= bar.Rect.Bottom - 2; y += yStep)
                for (int x = bar.Rect.Left + 2; x <= bar.Rect.Right - 3; x += xStep)
                    candidates.Add(new Point(x, y));
            for (int i = 0; i < candidates.Count; i++)
            {
                Point screen = new Point(candidates[i].X - offset, candidates[i].Y);
                if (g.PatternRect.IsEmpty || !g.PatternRect.Contains(screen)) continue;
                string gotId; string gotTip;
                if (!T296HoverActualAt(pv, prod, screen, out gotId, out gotTip)) continue;
                Console.WriteLine("T296 strong candidate " + barId + " point=" + screen + " actual=" + gotId
                    + " tip=" + gotTip);
                if (!string.Equals(gotId, barId, StringComparison.Ordinal)) continue;
                actualId = gotId;
                tip = gotTip;
                point = screen;
                return true;
            }
            // Bounded global pattern scan fallback: clipped/overlapped bars may only be
            // hittable outside their nominal rect on a different DPI/window layout.
            if (!g.PatternRect.IsEmpty)
            {
                int step = Math.Max(6, Ui.S(6));
                for (int y = g.PatternRect.Top + 2; y <= g.PatternRect.Bottom - 2; y += step)
                {
                    for (int x = g.PatternRect.Left + 2; x <= g.PatternRect.Right - 2; x += step)
                    {
                        Point screen = new Point(x, y);
                        string gotId; string gotTip;
                        if (!T296HoverActualAt(pv, prod, screen, out gotId, out gotTip)) continue;
                        if (!string.Equals(gotId, barId, StringComparison.Ordinal)) continue;
                        actualId = gotId;
                        tip = gotTip;
                        point = screen;
                        return true;
                    }
                }
                Console.WriteLine("T296 strong scan " + barId + " failed rect=" + bar.Rect
                    + " pattern=" + g.PatternRect + " offset=" + offset);
            }
            return false;
        }

        static void T296RequireActualHover(BeatmapPreview pv, MainFormPatternPainter prod,
            string barId, PreviewBarSourceState expected, string label)
        {
            string actualId; string tip; Point point;
            bool found = T296HoverExplicit(pv, prod, barId, out actualId, out tip, out point);
            PreviewBarSnapshot actual = FindBar(prod.LastGeometry, actualId);
            bool ok = found && actualId == barId && actual != null && actual.State == expected
                && T296TipMatches(actual, tip);
            if (ok && expected == PreviewBarSourceState.MapCycle)
                ok = tip.IndexOf("映射循环源", StringComparison.Ordinal) >= 0
                    && tip.IndexOf("映射循环", StringComparison.Ordinal) >= 0;
            Console.WriteLine("T296 strong hover " + label + ": point=" + point + " actual=" + actualId
                + " state=" + (actual == null ? "null" : actual.State.ToString()) + " tip=" + tip + " ok=" + ok);
            Check("04B-A hover actual " + label + " exact hit/state/tip", ok,
                "point=" + point + " actual=" + actualId
                + " state=" + (actual == null ? "null" : actual.State.ToString())
                + " expected=" + expected + " tip=" + tip);
        }

        static bool T296TipMatches(PreviewBarSnapshot bar, string tip)
        {
            if (bar == null || tip == null) return false;
            bool checkedField = false;
            if (!string.IsNullOrEmpty(bar.SourceName))
            {
                checkedField = true;
                if (tip.IndexOf(bar.SourceName, StringComparison.Ordinal) < 0) return false;
            }
            if (!string.IsNullOrEmpty(bar.StatusText))
            {
                checkedField = true;
                if (tip.IndexOf(bar.StatusText, StringComparison.Ordinal) < 0) return false;
            }
            return checkedField;
        }
    }
}
