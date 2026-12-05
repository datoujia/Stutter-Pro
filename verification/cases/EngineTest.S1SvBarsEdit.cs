using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // T287：生产 UI 路径 新建层→选源→拖出→移动→取消→删除→Undo，真实 MainForm/BP 事件。
        static void RunT287EditFlow()
        {
            string sample = SampleChartPath;
            string fixturePath = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(fixturePath)) { Check("T287 edit fixture exists", false, fixturePath); return; }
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
                Doc project = mf.SvTrackProject;
                BeatmapDoc doc = mf.CurrentBeatmapDoc();
                if (fx == null || project == null || doc == null) { Check("T287 edit setup", false, ""); return; }
                project.Sheets.AddRange(fx.Sheets);
                doc.SvLayers = fx.Beatmaps[0].SvLayers;
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                project.Dirty = false;
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                if (pv == null || prod == null || undo == null || host == null) { Check("T287 edit host", false, ""); return; }
                Paint(pv);
                int undo0 = undo.Count(project, doc.Id);
                int layers0 = doc.SvLayers.Count;

                // 生产菜单：重建来源菜单并点击第一项选源（UI-only，不 Dirty/Undo）。
                MethodInfo rebuild = typeof(SvTrackHost).GetMethod("RebuildSourceMenu", priv);
                if (rebuild != null) rebuild.Invoke(host, null);
                Application.DoEvents();
                ToolStripMenuItem sourceItem = null;
                foreach (ToolStripItem it in host.SourceMenuForHost.Items)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Enabled && mi.Tag is string && mi.Text.IndexOf("新建 SV 图层") < 0)
                    { sourceItem = mi; break; }
                }
                if (sourceItem != null) sourceItem.PerformClick();
                Application.DoEvents();
                Check("T287 select source via production menu is UI-only",
                    !string.IsNullOrEmpty(host.SelectedSourceId) && mf.MappingTool == SvMappingTool.Ordinary
                    && doc.EditorTool == SvMappingTool.Ordinary && undo.Count(project, doc.Id) == undo0 && !project.Dirty,
                    "source=" + host.SelectedSourceId + " undo=" + undo.Count(project, doc.Id));

                // 生产菜单：点击“新建 SV 图层”。
                if (rebuild != null) rebuild.Invoke(host, null);
                ToolStripMenuItem newLayerItem = null;
                foreach (ToolStripItem it in host.SourceMenuForHost.Items)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Text == "新建 SV 图层") { newLayerItem = mi; break; }
                }
                if (newLayerItem != null) newLayerItem.PerformClick();
                else mf.CreateSvLayerFromPatternMenu();
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                Paint(pv);
                Check("T287 new layer via menu commits once/Undo once, empty layer",
                    doc.SvLayers.Count == layers0 + 1
                    && doc.SvLayers[doc.SvLayers.Count - 1].Bars.Count == 0
                    && undo.Count(project, doc.Id) == undo0 + 1,
                    "layers=" + doc.SvLayers.Count + "/" + layers0 + " undo=" + undo.Count(project, doc.Id)
                    + " status=" + ((Label)Field(mf, "_status", priv)).Text);

                SvLayerData newLayer = doc.SvLayers[doc.SvLayers.Count - 1];
                string newLayerId = newLayer.Id;
                PreviewGeometrySnapshot g = prod.LastGeometry;
                PatternTrack track = null;
                for (int i = 0; i < g.Tracks.Length; i++) if (g.Tracks[i].TrackId == newLayer.Id) { track = g.Tracks[i]; break; }
                if (track == null) { Check("T287 new layer track", false, ""); return; }
                int x = track.Rect.Left + track.Rect.Width / 2;
                int yStart = (int)Math.Round(pv.YOf(400));
                int yEnd = (int)Math.Round(pv.YOf(800));
                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, x, yStart, 0));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, yStart, 0));
                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, yEnd, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, yEnd, 0));
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                Paint(pv);
                newLayer = T287Layer(doc, newLayerId);
                Check("T287 drag create bar commits once/Undo once, KeepBase",
                    newLayer != null && newLayer.Bars.Count == 1 && newLayer.Bars[0].EndMs > newLayer.Bars[0].StartMs
                    && newLayer.Bars[0].RuleOverride == SvRuleKind.KeepBase
                    && undo.Count(project, doc.Id) == undo0 + 2 && project.Dirty,
                    newLayer == null ? "no layer" : "bars=" + newLayer.Bars.Count + " undo=" + undo.Count(project, doc.Id));
                if (newLayer == null || newLayer.Bars.Count != 1) return;
                SvBarData created = newLayer.Bars[0];
                string createdId = created.Id;
                double createStart = created.StartMs, createEnd = created.EndMs;

                // 选中后 body 拖动；有效 Up 一次提交。
                mf.SetMappingTool(SvMappingTool.SelectEdit);
                Paint(pv);
                g = prod.LastGeometry;
                int by = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, by, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, by, 0));
                Application.DoEvents();
                bool selected = prod.SelectedBarId == created.Id;
                int undoBeforeMove = undo.Count(project, doc.Id);
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, by, 0));
                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, by - Ui.S(30), 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, by - Ui.S(30), 0));
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                newLayer = T287Layer(doc, newLayerId);
                created = T287Bar(newLayer, createdId);
                Check("T287 body drag commits once/Undo once, length kept",
                    created != null && selected && undo.Count(project, doc.Id) == undoBeforeMove + 1
                    && Math.Abs((created.EndMs - created.StartMs) - (createEnd - createStart)) < 1e-6
                    && created.StartMs != createStart,
                    "sel=" + selected + " undo=" + undo.Count(project, doc.Id) + " created=" + (created == null ? "null" : created.StartMs.ToString()));
                if (created == null) return;
                int undoAfterMove = undo.Count(project, doc.Id);
                double movedStart = created.StartMs, movedEnd = created.EndMs;

                // Esc 取消 draft：不改 model/Undo。
                Paint(pv);
                int cancelY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, cancelY, 0));
                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, cancelY - Ui.S(40), 0));
                bool dirtyBeforeEsc = project.Dirty;
                PreviewPatternKeyEvent escKey = new PreviewPatternKeyEvent();
                bool dragBeforeEsc = (bool)Field(prod, "_draggingBar", priv);
                escKey.Key = Keys.Escape; escKey.PatternFocused = true;
                bool escHandled = prod.TryHandleKey(escKey);
                bool dragAfterEsc = (bool)Field(prod, "_draggingBar", priv);
                MethodInfo onKey = typeof(BeatmapPreview).GetMethod("OnKeyDown", priv);
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, cancelY - Ui.S(40), 0));
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                newLayer = T287Layer(doc, newLayerId);
                created = T287Bar(newLayer, createdId);
                Check("T287 Esc cancels draft without model/Undo",
                    created != null && created.StartMs == movedStart && created.EndMs == movedEnd
                    && undo.Count(project, doc.Id) == undoAfterMove && project.Dirty == dirtyBeforeEsc,
                    "undo=" + undo.Count(project, doc.Id) + " start=" + (created == null ? -1 : created.StartMs)
                    + " drag=" + dragBeforeEsc + "->" + dragAfterEsc + " handled=" + escHandled);

                // 头/尾拖动方向：下 Head=Start，上 Tail=End，各自一次提交。
                Paint(pv);
                PreviewBarSnapshot gb = FindBar(prod.LastGeometry, createdId);
                if (gb != null)
                {
                    double hStart = created.StartMs, hEnd = created.EndMs;
                    int hx = gb.HeadHandleRect.Left, hy = gb.HeadHandleRect.Top;
                    int undoBeforeHead = undo.Count(project, doc.Id);
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx, hy, 0));
                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx, hy - Ui.S(20), 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx, hy - Ui.S(20), 0));
                    Application.DoEvents(); mf.RefreshSvTrackHost();
                    newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                    Check("T287 bottom Head drag changes Start only",
                        created != null && created.StartMs > hStart && Math.Abs(created.EndMs - hEnd) < 1e-6
                        && undo.Count(project, doc.Id) == undoBeforeHead + 1,
                        created == null ? "null" : "start=" + created.StartMs + " end=" + created.EndMs);
                    Paint(pv);
                    gb = FindBar(prod.LastGeometry, createdId);
                    if (gb != null && created != null)
                    {
                        hStart = created.StartMs; hEnd = created.EndMs;
                        int selY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                        RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, selY, 0));
                        RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, selY, 0));
                        Application.DoEvents(); Paint(pv);
                        gb = FindBar(prod.LastGeometry, createdId);
                        if (gb != null && created != null)
                        {
                            int tx = gb.Rect.Left + 2, ty = gb.Rect.Top + Math.Max(2, Math.Min(gb.BandHeight, gb.Rect.Height / 2));
                            bool tailStarted = false; double tailDraftEnd = -1;
                            int undoBeforeTail = undo.Count(project, doc.Id);
                            RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, tx, ty, 0));
                            tailStarted = (bool)Field(prod, "_draggingBar", priv) || (bool)Field(prod, "_creatingBar", priv);
                            RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, tx, ty - Ui.S(60), 0));
                            tailDraftEnd = (double)Field(prod, "_draftEnd", priv);
                            RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, tx, ty - Ui.S(60), 0));
                            Application.DoEvents(); mf.RefreshSvTrackHost();
                            newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                            Check("T287 top Tail drag changes End only",
                                created != null && created.EndMs > hEnd && Math.Abs(created.StartMs - hStart) < 1e-6
                                && undo.Count(project, doc.Id) == undoBeforeTail + 1,
                                created == null ? "null" : "start=" + created.StartMs + " end=" + created.EndMs
                                + " expectedStart=" + hStart + " expectedEnd=" + hEnd + " undo=" + undo.Count(project, doc.Id) + " started=" + tailStarted + " draftEnd=" + tailDraftEnd + " sel=" + prod.SelectedBarId);
                        }
                    }
                }

                // 端到端吸附：真实 MouseDown-Move-Up 把 Head/Tail 提交到可见格线/note 线。
                if (created != null)
                {
                    bool sg0 = pv.BeatGridVisible; double sgo0 = pv.BeatGridOpacity;
                    bool sn0 = pv.NoteLinesVisible; double sno0 = pv.NoteLinesOpacity;
                    FieldInfo gF = typeof(MainFormPatternPainter).GetField("_lastGrid", priv);
                    FieldInfo lF = typeof(MainFormPatternPainter).GetField("_lastLines", priv);
                    try
                    {
                        pv.BeatGridVisible = true; pv.BeatGridOpacity = 1.0;
                        pv.NoteLinesVisible = false; pv.NoteTailLinesVisible = false;
                        Paint(pv);
                        object gs2 = gF.GetValue(prod);
                        System.Collections.IList gl2 = (System.Collections.IList)gs2.GetType().GetField("Lines").GetValue(gs2);
                        double gTarget = -1;
                        for (int i = 0; i < gl2.Count; i++)
                        {
                            double gt = (double)gl2[i].GetType().GetField("Time").GetValue(gl2[i]);
                            if (gt > 10 && gt < created.EndMs - 1)
                                if (gTarget < 0 || Math.Abs(gt - created.StartMs) < Math.Abs(gTarget - created.StartMs)) gTarget = gt;
                        }
                        if (gTarget >= 0)
                        {
                            gb = FindBar(prod.LastGeometry, createdId);
                            if (gb != null)
                            {
                                int sx = gb.Rect.Left + gb.Rect.Width / 2;
                                int selY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                Application.DoEvents(); Paint(pv);
                                gb = FindBar(prod.LastGeometry, createdId);
                                if (gb != null)
                                {
                                    double e0 = created.EndMs;
                                    int hx2 = gb.Rect.Left + 2, hy2 = gb.Rect.Bottom - 1;
                                    int ty2 = (int)Math.Round(pv.YOf(gTarget));
                                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx2, hy2, 0));
                                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx2, ty2, 0));
                                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx2, ty2, 0));
                                    Application.DoEvents(); mf.RefreshSvTrackHost();
                                    newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                                    Check("T287 snap actual: real head drag commits grid line",
                                        created != null && Math.Abs(created.StartMs - gTarget) < 1e-6
                                        && Math.Abs(created.EndMs - e0) < 1e-6,
                                        "target=" + gTarget + " start=" + (created == null ? -1 : created.StartMs));
                                }
                            }
                        }
                        pv.BeatGridVisible = false; pv.NoteLinesVisible = true; pv.NoteLinesOpacity = 1.0;
                        Paint(pv);
                        object ls2 = lF.GetValue(prod);
                        System.Collections.IList nl2 = (System.Collections.IList)ls2.GetType().GetField("NotePrimitives").GetValue(ls2);
                        double nTarget = -1;
                        for (int i = 0; i < nl2.Count; i++)
                        {
                            double nt = (double)nl2[i].GetType().GetField("TimeMs").GetValue(nl2[i]);
                            if (nt > created.StartMs + 1 && nt < 5000)
                                if (nTarget < 0 || Math.Abs(nt - created.EndMs) < Math.Abs(nTarget - created.EndMs)) nTarget = nt;
                        }
                        if (nTarget >= 0)
                        {
                            gb = FindBar(prod.LastGeometry, createdId);
                            if (gb != null)
                            {
                                int sx = gb.Rect.Left + gb.Rect.Width / 2;
                                int selY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                Application.DoEvents(); Paint(pv);
                                gb = FindBar(prod.LastGeometry, createdId);
                                if (gb != null)
                                {
                                    double st0 = created.StartMs;
                                    int tx2 = gb.Rect.Left + 2, tyTail = gb.Rect.Top + 1;
                                    int ty3 = (int)Math.Round(pv.YOf(nTarget));
                                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, tx2, tyTail, 0));
                                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, tx2, ty3, 0));
                                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, tx2, ty3, 0));
                                    Application.DoEvents(); mf.RefreshSvTrackHost();
                                    newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                                    Check("T287 snap actual: real tail drag commits note line",
                                        created != null && Math.Abs(created.EndMs - nTarget) < 1e-6
                                        && Math.Abs(created.StartMs - st0) < 1e-6,
                                        "target=" + nTarget + " end=" + (created == null ? -1 : created.EndMs));
                                }
                            }
                        }
                    }
                    finally
                    {
                        pv.BeatGridVisible = sg0; pv.BeatGridOpacity = sgo0;
                        pv.NoteLinesVisible = sn0; pv.NoteLinesOpacity = sno0;
                        Paint(pv);
                    }
                }

                // 端到端吸附边界：等距/阈值外/无候选。
                if (created != null)
                {
                    bool bg0 = pv.BeatGridVisible; double bgo0 = pv.BeatGridOpacity;
                    bool bn0 = pv.NoteLinesVisible; double bno0 = pv.NoteLinesOpacity;
                    double oldSpan = pv.PreviewSpanMs;
                    FieldInfo gF3 = typeof(MainFormPatternPainter).GetField("_lastGrid", priv);
                    try
                    {
                        pv.PreviewSpanMs = 8000;
                        pv.BeatGridVisible = true; pv.BeatGridOpacity = 1.0;
                        pv.NoteLinesVisible = false; pv.NoteTailLinesVisible = false;
                        Paint(pv);
                        object gs3 = gF3.GetValue(prod);
                        System.Collections.IList gl3 = (System.Collections.IList)gs3.GetType().GetField("Lines").GetValue(gs3);
                        List<double> gt3 = new List<double>();
                        for (int i = 0; i < gl3.Count; i++) gt3.Add((double)gl3[i].GetType().GetField("Time").GetValue(gl3[i]));
                        gt3.Sort();
                        // 等距：鼠标落在相邻两线像素中点，较早线优先。
                        double tieA = -1, tieB = -1;
                        for (int i = 0; i + 1 < gt3.Count && tieA < 0; i++)
                        {
                            double a = gt3[i], b = gt3[i + 1];
                            int ym = (int)Math.Round((pv.YOf(a) + pv.YOf(b)) / 2);
                            double raw = pv.TimeAtY(ym);
                            if (a > 10 && b < created.EndMs - 1 && Math.Abs(raw - a) <= Math.Abs(raw - b)) { tieA = a; tieB = b; }
                        }
                        if (tieA >= 0)
                        {
                            Paint(pv); gb = FindBar(prod.LastGeometry, createdId);
                            if (gb != null)
                            {
                                int sx = gb.Rect.Left + gb.Rect.Width / 2;
                                int selY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                Application.DoEvents(); Paint(pv); gb = FindBar(prod.LastGeometry, createdId);
                                if (gb != null)
                                {
                                    double eTie = created.EndMs;
                                    int yTie = (int)Math.Round((pv.YOf(tieA) + pv.YOf(tieB)) / 2);
                                    int hx3 = gb.Rect.Left + 2, hy3 = gb.Rect.Bottom - 1;
                                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx3, hy3, 0));
                                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx3, yTie, 0));
                                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx3, yTie, 0));
                                    Application.DoEvents(); mf.RefreshSvTrackHost();
                                    newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                                    Check("T287 snap actual: equal-distance picks earlier",
                                        created != null && Math.Abs(created.StartMs - tieA) < 1e-6
                                        && Math.Abs(created.EndMs - eTie) < 1e-6,
                                        "early=" + tieA + " late=" + tieB + " start=" + (created == null ? -1 : created.StartMs));
                                }
                            }
                        }
                        // body 头吸线、尾等量保长。
                        double bodyLine = -1;
                        double oldLen = created.EndMs - created.StartMs;
                        for (int i = 0; i < gt3.Count && bodyLine < 0; i++)
                        {
                            double t = gt3[i];
                            if (t > 10 && Math.Abs(t - created.StartMs) < 60 * pv.PxPerMs)
                                bodyLine = t;
                        }
                        if (bodyLine >= 0)
                        {
                            Paint(pv); gb = FindBar(prod.LastGeometry, createdId);
                            if (gb != null)
                            {
                                int sx = gb.Rect.Left + gb.Rect.Width / 2;
                                double midT = (created.StartMs + created.EndMs) / 2;
                                int midY = (int)Math.Round(pv.YOf(midT));
                                int bodyY = (int)Math.Round(pv.YOf(midT + (bodyLine - created.StartMs)));
                                double expEnd = bodyLine + oldLen;
                                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sx, midY, 0));
                                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, sx, bodyY, 0));
                                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sx, bodyY, 0));
                                Application.DoEvents(); mf.RefreshSvTrackHost();
                                newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                                Check("T287 snap actual: body head snaps tail keeps length",
                                    created != null && Math.Abs(created.StartMs - bodyLine) < 1e-6
                                    && Math.Abs((created.EndMs - created.StartMs) - oldLen) < 1e-6
                                    && Math.Abs(created.EndMs - expEnd) < 1e-6,
                                    "line=" + bodyLine + " start=" + (created == null ? -1 : created.StartMs)
                                    + " len=" + (created == null ? -1 : created.EndMs - created.StartMs) + "/" + oldLen);
                            }
                        }
                        // P1-A：去掉旧“>6px 自由”断言；真实头拖动即使远离最近候选 line 仍吸附。
                        pv.PreviewSpanMs = 4000; pv.NoteLinesVisible = false; pv.BeatGridVisible = true; Paint(pv);
                        gs3 = gF3.GetValue(prod);
                        gl3 = (System.Collections.IList)gs3.GetType().GetField("Lines").GetValue(gs3);
                        gt3.Clear();
                        for (int i = 0; i < gl3.Count; i++) gt3.Add((double)gl3[i].GetType().GetField("Time").GetValue(gl3[i]));
                        gt3.Sort();
                        gb = FindBar(prod.LastGeometry, createdId);
                        double headOffset = gb == null ? 0 : created.StartMs - pv.TimeAtY(gb.Rect.Bottom - 1);
                        double farTarget = -1;
                        double farNearest = -1;
                        int fy = 0;
                        for (int y = 0; y < pv.Height && farTarget < 0; y += 3)
                        {
                            double proposed = pv.TimeAtY(y) + headOffset;
                            if (proposed <= 20 || proposed >= created.EndMs - 1) continue;
                            double nearest = double.MaxValue;
                            double nearestLine = -1;
                            for (int i = 0; i < gt3.Count; i++)
                            {
                                double dist = Math.Abs(gt3[i] - proposed);
                                if (dist < nearest) { nearest = dist; nearestLine = gt3[i]; }
                            }
                            // A valid head-resize snap must also stay before the tail.
                            // The nearest grid can equal EndMs even when the raw pointer
                            // is inside the bar; that correctly rejects a zero-length bar.
                            if (nearest * pv.PxPerMs > 6.5 && nearestLine > 20 && nearestLine < created.EndMs - 1)
                            { farTarget = proposed; farNearest = nearestLine; fy = (int)Math.Round(pv.YOf(proposed - headOffset)); }
                        }
                        if (farTarget >= 0)
                        {
                            Paint(pv); gb = FindBar(prod.LastGeometry, createdId);
                            if (gb != null)
                            {
                                int sx = gb.Rect.Left + gb.Rect.Width / 2;
                                int selY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                                Application.DoEvents(); Paint(pv); gb = FindBar(prod.LastGeometry, createdId);
                                if (gb != null)
                                {
                                    int hx3 = gb.Rect.Left + 2, hy3 = gb.Rect.Bottom - 1;
                                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx3, hy3, 0));
                                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx3, fy, 0));
                                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx3, fy, 0));
                                    Application.DoEvents(); mf.RefreshSvTrackHost();
                                    newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                                    Check("T287 snap actual: far (>6px) still snaps to nearest grid",
                                        created != null && Math.Abs(created.StartMs - farNearest) < 1e-6,
                                        "target=" + farTarget + " nearest=" + farNearest + " start=" + (created == null ? -1 : created.StartMs));
                                }
                            }
                        }
                        // 无候选：grid/note 全关，端点自由。
                        pv.BeatGridVisible = false; pv.NoteLinesVisible = false; Paint(pv);
                        gb = FindBar(prod.LastGeometry, createdId);
                        if (gb != null)
                        {
                            int sx = gb.Rect.Left + gb.Rect.Width / 2;
                            int selY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                            RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                            RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sx, selY, 0));
                            Application.DoEvents(); Paint(pv); gb = FindBar(prod.LastGeometry, createdId);
                            if (gb != null)
                            {
                                int hx3 = gb.Rect.Left + 2, hy3 = gb.Rect.Bottom - 1;
                                int noY = (int)Math.Round(pv.YOf(created.StartMs + (created.EndMs - created.StartMs) * 0.3));
                                double rawNo = pv.TimeAtY(noY);
                                double offsetNo = created.StartMs - pv.TimeAtY(hy3);
                                double expectedNo = rawNo + offsetNo;
                                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx3, hy3, 0));
                                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx3, noY, 0));
                                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx3, noY, 0));
                                Application.DoEvents(); mf.RefreshSvTrackHost();
                                newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                                Check("T287 snap actual: no candidates free time",
                                    created != null && Math.Abs(created.StartMs - expectedNo) < 4.0,
                                    "expected=" + expectedNo + " start=" + (created == null ? -1 : created.StartMs));
                            }
                        }
                    }
                    finally
                    {
                        pv.BeatGridVisible = bg0; pv.BeatGridOpacity = bgo0;
                        pv.NoteLinesVisible = bn0; pv.NoteLinesOpacity = bno0;
                        pv.PreviewSpanMs = oldSpan;
                        Paint(pv);
                    }
                }

                // Head 拖过 Tail：预校验失败保留红态+原因，不写 model/Undo。
                if (created != null)
                {
                    Paint(pv);
                    gb = FindBar(prod.LastGeometry, createdId);
                    if (gb != null)
                    {
                        int hx0 = gb.Rect.Left + 2, hy0 = gb.Rect.Bottom - 1;
                        double invStart = created.StartMs, invEnd = created.EndMs;
                        int invUndo = undo.Count(project, doc.Id);
                        int targetY = gb.Rect.Top - Ui.S(40);
                        RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx0, hy0, 0));
                        RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx0, targetY, 0));
                        RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx0, targetY, 0));
                        Application.DoEvents();
                        Paint(pv);
                        newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                        bool inv = (bool)Field(prod, "_draftInvalid", priv);
                        Label invStatus = (Label)Field(mf, "_status", priv);
                        Check("T287 Head past Tail invalid: no commit/red/reason",
                            created != null && created.StartMs == invStart && created.EndMs == invEnd
                            && undo.Count(project, doc.Id) == invUndo && inv
                            && invStatus != null && invStatus.Text.IndexOf("时间无效") >= 0,
                            "start=" + (created == null ? -1 : created.StartMs) + " undo=" + undo.Count(project, doc.Id)
                            + " invalid=" + inv + " status=" + (invStatus == null ? "null" : invStatus.Text));
                        PreviewPatternKeyEvent cancelInv = new PreviewPatternKeyEvent();
                        cancelInv.Key = Keys.Escape; cancelInv.PatternFocused = true; prod.TryHandleKey(cancelInv);
                    }
                }

                // 真实 LostFocus：取消 draft，不改 model/Undo。
                if (created != null)
                {
                    Paint(pv);
                    gb = FindBar(prod.LastGeometry, createdId);
                    double lfStart = created.StartMs, lfEnd = created.EndMs;
                    int undoBeforeLf = undo.Count(project, doc.Id);
                    if (gb != null)
                    {
                        int lx = gb.Rect.Left + gb.Rect.Width / 2;
                        int ly = (int)Math.Round(pv.YOf((lfStart + lfEnd) / 2));
                        RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, lx, ly, 0));
                        RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, lx, ly - Ui.S(25), 0));
                    }
                    MethodInfo lost = typeof(BeatmapPreview).GetMethod("OnLostFocus", priv);
                    if (lost != null) lost.Invoke(pv, new object[] { EventArgs.Empty });
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, gb == null ? 0 : gb.Rect.Left + gb.Rect.Width / 2,
                        gb == null ? 0 : (int)Math.Round(pv.YOf((lfStart + lfEnd) / 2)) - Ui.S(25), 0));
                    Application.DoEvents(); mf.RefreshSvTrackHost();
                    newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                    Check("T287 LostFocus cancels draft without model/Undo",
                        created != null && created.StartMs == lfStart && created.EndMs == lfEnd
                        && undo.Count(project, doc.Id) == undoBeforeLf,
                        created == null ? "null" : "start=" + created.StartMs + " undo=" + undo.Count(project, doc.Id));
                    // 保存/重开：规则/时间/snapshot 走既有 ProjectFile API。
                    string savePath = Path.Combine(Path.GetTempPath(), "t287_edit_saved.svproj");
                    ProjectFile.Save(project, savePath);
                    Doc reopened = ProjectFile.Load(savePath);
                    SvLayerData rl = reopened == null ? null : T287Layer(reopened.Beatmaps[0], newLayerId);
                    SvBarData rb = T287Bar(rl, createdId);
                    Check("T287 save/reopen keeps bar times/Rule",
                        rb != null && Math.Abs(rb.StartMs - created.StartMs) < 1e-6
                        && Math.Abs(rb.EndMs - created.EndMs) < 1e-6 && rb.RuleOverride == SvRuleKind.KeepBase,
                        rb == null ? "null" : rb.StartMs + "-" + rb.EndMs);

                    // CaptureChanged / Delete during draft：取消 draft，不写入、不误删。
                    Paint(pv);
                    gb = FindBar(prod.LastGeometry, createdId);
                    int guardUndo = undo.Count(project, doc.Id);
                    if (gb != null)
                    {
                        int gx = gb.Rect.Left + gb.Rect.Width / 2;
                        int gy = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                        RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, gx, gy, 0));
                        RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, gx, gy - Ui.S(20), 0));
                        PreviewPatternPointerEvent cap = new PreviewPatternPointerEvent();
                        cap.Kind = PreviewPatternPointerKind.CaptureChanged;
                        cap.Location = new Point(gx, gy - Ui.S(20));
                        prod.TryHandlePointer(cap);
                        RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, gx, gy - Ui.S(20), 0));
                        Application.DoEvents(); mf.RefreshSvTrackHost();
                        newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                        Check("T287 CaptureChanged cancels draft, no model/Undo",
                            created != null && undo.Count(project, doc.Id) == guardUndo,
                            "undo=" + undo.Count(project, doc.Id));
                        Paint(pv);
                        gb = FindBar(prod.LastGeometry, createdId);
                        if (gb != null)
                        {
                            int dx = gb.Rect.Left + gb.Rect.Width / 2;
                            int dy = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                            RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, dx, dy, 0));
                            RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, dx, dy - Ui.S(20), 0));
                            PreviewPatternKeyEvent delKey = new PreviewPatternKeyEvent();
                            delKey.Key = Keys.Delete; delKey.PatternFocused = true;
                            prod.TryHandleKey(delKey);
                            RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, dx, dy - Ui.S(20), 0));
                            Application.DoEvents(); mf.RefreshSvTrackHost();
                            newLayer = T287Layer(doc, newLayerId); created = T287Bar(newLayer, createdId);
                            Check("T287 Delete during draft does not delete",
                                created != null && newLayer.Bars.Count == 1 && undo.Count(project, doc.Id) == guardUndo,
                                created == null ? "bar missing" : "bars=" + newLayer.Bars.Count + " undo=" + undo.Count(project, doc.Id));
                        }
                    }

                    // 吸附 actual：真实 BP grid/note 快照；尾线排除；阈值/等距取早。
                    bool oldGrid = pv.BeatGridVisible; double oldGridOp = pv.BeatGridOpacity;
                    bool oldNote = pv.NoteLinesVisible; double oldNoteOp = pv.NoteLinesOpacity;
                    bool oldTail = pv.NoteTailLinesVisible; double oldTailOp = pv.NoteTailLinesOpacity;
                    MethodInfo snapM = typeof(MainFormPatternPainter).GetMethod("SnapDraftTime", priv);
                    FieldInfo gridF = typeof(MainFormPatternPainter).GetField("_lastGrid", priv);
                    FieldInfo linesF = typeof(MainFormPatternPainter).GetField("_lastLines", priv);
                    try
                    {
                        pv.BeatGridVisible = true; pv.BeatGridOpacity = 1.0;
                        pv.NoteLinesVisible = false; pv.NoteLinesOpacity = 1.0;
                        pv.NoteTailLinesVisible = false; pv.NoteTailLinesOpacity = 1.0;
                        Paint(pv);
                        object gs = gridF.GetValue(prod);
                        System.Collections.IList glines = (System.Collections.IList)gs.GetType().GetField("Lines").GetValue(gs);
                        double line0 = (double)glines[0].GetType().GetField("Time").GetValue(glines[0]);
                        double snapped = (double)snapM.Invoke(prod, new object[] { line0 + 1e-6 });
                        Check("T287 snap actual: visible grid snaps grid line", Math.Abs(snapped - line0) < 1e-6,
                            "line=" + line0 + " snap=" + snapped);
                        // 关闭 grid+note 后，尾线时间不得吸附。
                        pv.BeatGridVisible = false; pv.NoteTailLinesVisible = true; pv.NoteTailLinesOpacity = 1.0;
                        Paint(pv);
                        object ls = linesF.GetValue(prod);
                        System.Collections.IList tails = (System.Collections.IList)ls.GetType().GetField("TailPrimitives").GetValue(ls);
                        double tailT = -1;
                        for (int i = 0; i < tails.Count; i++)
                        {
                            object p = tails[i];
                            double tt = (double)p.GetType().GetField("TimeMs").GetValue(p);
                            if (tt > 0) { tailT = tt; break; }
                        }
                        if (tailT >= 0)
                        {
                            double free = (double)snapM.Invoke(prod, new object[] { tailT + 1e-6 });
                            Check("T287 snap actual: tail lines excluded/invisible grid no snap",
                                Math.Abs(free - (tailT + 1e-6)) < 1e-6, "tail=" + tailT + " snap=" + free);
                        }
                        // note 线可见时吸附 note。
                        pv.BeatGridVisible = false; pv.NoteLinesVisible = true; pv.NoteLinesOpacity = 1.0;
                        Paint(pv);
                        ls = linesF.GetValue(prod);
                        System.Collections.IList notes = (System.Collections.IList)ls.GetType().GetField("NotePrimitives").GetValue(ls);
                        if (notes.Count > 0)
                        {
                            double nt = (double)notes[0].GetType().GetField("TimeMs").GetValue(notes[0]);
                            double ns = (double)snapM.Invoke(prod, new object[] { nt + 1e-6 });
                            Check("T287 snap actual: visible note line snaps", Math.Abs(ns - nt) < 1e-6,
                                "note=" + nt + " snap=" + ns);
                        }
                    }
                    finally
                    {
                        pv.BeatGridVisible = oldGrid; pv.BeatGridOpacity = oldGridOp;
                        pv.NoteLinesVisible = oldNote; pv.NoteLinesOpacity = oldNoteOp;
                        pv.NoteTailLinesVisible = oldTail; pv.NoteTailLinesOpacity = oldTailOp;
                        Paint(pv);
                    }
                }
                undoAfterMove = undo.Count(project, doc.Id);

                // Delete 删除一次提交；Ctrl+Z 恢复。
                Paint(pv);
                int delY = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, delY, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, delY, 0));
                KeyEventArgs del = new KeyEventArgs(Keys.Delete);
                if (onKey != null) onKey.Invoke(pv, new object[] { del });
                Application.DoEvents();
                mf.RefreshSvTrackHost();
                newLayer = T287Layer(doc, newLayerId);
                Check("T287 Delete commits once/Undo once",
                    newLayer != null && newLayer.Bars.Count == 0 && undo.Count(project, doc.Id) == undoAfterMove + 1,
                    newLayer == null ? "no layer" : "bars=" + newLayer.Bars.Count + " undo=" + undo.Count(project, doc.Id));
                bool undone = mf.TryUndoBeatmapEdit();
                Application.DoEvents(); mf.RefreshSvTrackHost();
                newLayer = T287Layer(doc, newLayerId);
                Check("T287 undo restores deleted bar",
                    undone && newLayer != null && newLayer.Bars.Count == 1 && undo.Count(project, doc.Id) == undoAfterMove,
                    "undone=" + undone + " bars=" + (newLayer == null ? -1 : newLayer.Bars.Count));

                // 重叠拒绝：拖出新条覆盖旧条区间；失败不写/不 Undo。
                if (newLayer != null && newLayer.Bars.Count == 1)
                {
                    created = newLayer.Bars[0];
                    Paint(pv);
                    g = prod.LastGeometry;
                    int oy1 = (int)Math.Round(pv.YOf(200));
                    int oy2 = (int)Math.Round(pv.YOf((created.StartMs + created.EndMs) / 2));
                    int undoBeforeBad = undo.Count(project, doc.Id);
                    mf.SetMappingTool(SvMappingTool.Ordinary);
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, oy1, 0));
                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, oy2, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, oy2, 0));
                    Application.DoEvents();
                    Paint(pv);
                    bool invalidDraft = (bool)Field(prod, "_draftInvalid", priv);
                    double ds = (double)Field(prod, "_draftStart", priv);
                    double de = (double)Field(prod, "_draftEnd", priv);
                    bool draftRed = false;
                    Label st = (Label)Field(mf, "_status", priv);
                    int cy = (int)Math.Round(pv.YOf((ds + de) / 2));
                    using (Bitmap rs = new Bitmap(Math.Max(1, pv.Width), Math.Max(1, pv.Height)))
                    {
                        pv.DrawToBitmap(rs, new Rectangle(0, 0, rs.Width, rs.Height));
                        Color red = BeatmapPreview.PatternBarMissingColor;
                        for (int yy = Math.Max(0, track.Rect.Top); yy < Math.Min(rs.Height, track.Rect.Bottom); yy += 2)
                            for (int xx = Math.Max(0, track.Rect.Left + 4); xx < Math.Min(rs.Width, track.Rect.Right - 4); xx += 3)
                            {
                                Color c = rs.GetPixel(xx, yy);
                                if (c.R > 130 && c.R > c.G + 30 && c.R > c.B + 20) draftRed = true;
                            }
                    }
                    Check("T287 overlap failure keeps red draft + reason",
                        invalidDraft && draftRed && st != null && st.Text.IndexOf("失败") >= 0,
                        "invalid=" + invalidDraft + " red=" + draftRed + " status=" + (st == null ? "null" : st.Text));
                    mf.RefreshSvTrackHost();
                    newLayer = T287Layer(doc, newLayerId);
                    Check("T287 overlap rejected without model/Undo",
                        newLayer != null && newLayer.Bars.Count == 1 && undo.Count(project, doc.Id) == undoBeforeBad,
                        "bars=" + (newLayer == null ? -1 : newLayer.Bars.Count) + " undo=" + undo.Count(project, doc.Id));
                    PreviewPatternKeyEvent cancelRed = new PreviewPatternKeyEvent();
                    cancelRed.Key = Keys.Escape; cancelRed.PatternFocused = true; prod.TryHandleKey(cancelRed);
                    Paint(pv);
                    bool invAfterEsc = (bool)Field(prod, "_draftInvalid", priv);
                    Label statusAfterEsc = (Label)Field(mf, "_status", priv);
                    newLayer = T287Layer(doc, newLayerId);
                    Check("T287 Esc clears red invalid draft/status, keeps model/Undo",
                        !invAfterEsc && statusAfterEsc != null && statusAfterEsc.Text.IndexOf("失败") < 0
                        && statusAfterEsc.Text.IndexOf("已取消") >= 0
                        && newLayer != null && newLayer.Bars.Count == 1
                        && undo.Count(project, doc.Id) == undoBeforeBad,
                        "invalid=" + invAfterEsc + " status=" + (statusAfterEsc == null ? "null" : statusAfterEsc.Text)
                        + " undo=" + undo.Count(project, doc.Id));
                    mf.SetMappingTool(SvMappingTool.SelectEdit);
                }

                // scrollbar 优先：窄窗点击横向滚条不写 model/Undo、不进入 bar 拖动。
                mf.ClientSize = new Size(Ui.S(1100), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                Paint(pv);
                PreviewGeometrySnapshot scrollGeo = prod.LastGeometry;
                if (scrollGeo != null && !scrollGeo.HScrollBarRect.IsEmpty)
                {
                    int sbUndo = undo.Count(project, doc.Id);
                    bool sbDirty = project.Dirty;
                    Point sp = new Point(scrollGeo.HScrollBarRect.Left + scrollGeo.HScrollBarRect.Width / 2,
                        scrollGeo.HScrollBarRect.Top + scrollGeo.HScrollBarRect.Height / 2);
                    RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sp.X, sp.Y, 0));
                    RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sp.X, sp.Y, 0));
                    Application.DoEvents();
                    Check("T287 scrollbar priority: no model/Undo/draft",
                        undo.Count(project, doc.Id) == sbUndo && project.Dirty == sbDirty
                        && !(bool)Field(prod, "_draggingBar", priv),
                        "undo=" + undo.Count(project, doc.Id) + " dirty=" + project.Dirty);
                    RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, sp.X, sp.Y, 0));
                    Application.DoEvents();
                    Check("T287 scrollbar Move no bar hover/tip",
                        prod.HoverBarId == "" && prod.TipTextForTest == "",
                        "hover=" + prod.HoverBarId + " tip=" + prod.TipTextForTest);
                    PreviewBarSnapshot sbBar = scrollGeo.Bars.Length > 0 ? scrollGeo.Bars[0] : null;
                    if (sbBar != null && sbBar.Rect.Left < scrollGeo.PatternRect.Right && sbBar.Rect.Right > scrollGeo.PatternRect.Left)
                    {
                        int vx = Math.Max(scrollGeo.PatternRect.Left, sbBar.Rect.Left) + 4;
                        int vy = (int)Math.Round(pv.YOf((sbBar.StartMs + sbBar.EndMs) / 2));
                        RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, vx, vy, 0));
                        RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, vx, vy - Ui.S(20), 0));
                        bool visibleEditable = (bool)Field(prod, "_draggingBar", priv);
                        PreviewPatternKeyEvent cancelVis = new PreviewPatternKeyEvent();
                        cancelVis.Key = Keys.Escape; cancelVis.PatternFocused = true; prod.TryHandleKey(cancelVis);
                        RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, vx, vy - Ui.S(20), 0));
                        Check("T287 visible bar body still editable beside scrollbar", visibleEditable,
                            "dragging=" + visibleEditable);
                        RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.None, 0, sp.X, sp.Y, 0));
                        RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sp.X, sp.Y, 0));
                        RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sp.X, sp.Y, 0));
                        Check("T287 scrollbar Down not bar drag/hover",
                            !(bool)Field(prod, "_draggingBar", priv) && !(bool)Field(prod, "_creatingBar", priv)
                            && prod.HoverBarId == "" && prod.TipTextForTest == "",
                            "hover=" + prod.HoverBarId + " tip=" + prod.TipTextForTest);
                    }
                }
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                Paint(pv);
            }
            catch (Exception ex)
            {
                Check("T287 edit flow exception", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                // T295: ordinary tests must end edit/capture UI, clear every confirmed
                // fixture doc (not just SvTrackProject), assert DirtyDocs==0, then use
                // test-only Dispose. Save/discard/cancel product tests keep ConfirmExit.
                try { T295SafeCleanupMainForm(mf, "T287"); }
                catch (Exception ex) { Check("T295 T287 cleanup exception", false, ex.GetType().Name + ": " + ex.Message); try { mf.Dispose(); } catch { } }
            }
        }

        static MethodInfo FindZeroArgMethod(Type type, string name)
        {
            if (type == null || string.IsNullOrEmpty(name)) return null;
            MethodInfo[] methods = type.GetMethods(BindingFlags.Instance | BindingFlags.Public);
            for (int i = 0; i < methods.Length; i++)
            {
                if (methods[i].Name == name && methods[i].GetParameters().Length == 0) return methods[i];
            }
            return null;
        }

        /// <summary>
        /// T295 test-only safe close for ordinary UI tests. It never invokes product
        /// ConfirmExit; it ends edits, captures UI, clears all docs' Dirty, verifies
        /// DirtyDocs()==0, then disposes. Save/discard/cancel tests must not call this.
        /// </summary>
        static void T295SafeCleanupMainForm(MainForm mf, string label)
        {
            BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
            bool endEditOk = true;
            bool captureOk = false;
            string detail = "";
            try
            {
                object grid = Field(mf, "_grid", priv);
                if (grid != null)
                {
                    MethodInfo end = FindZeroArgMethod(grid.GetType(), "EndEdit");
                    if (end != null) end.Invoke(grid, null);
                }
                object map = Field(mf, "_mapGrid", priv);
                if (map != null)
                {
                    MethodInfo endMap = FindZeroArgMethod(map.GetType(), "EndEdit");
                    if (endMap != null) endMap.Invoke(map, null);
                }
            }
            catch (Exception ex) { endEditOk = false; detail += " endEdit=" + ex.GetType().Name; }
            try
            {
                MethodInfo cap = typeof(MainForm).GetMethod("CaptureUi", priv);
                if (cap == null) throw new MissingMethodException("MainForm.CaptureUi");
                cap.Invoke(mf, null);
                captureOk = true;
            }
            catch (Exception ex) { captureOk = false; detail += " capture=" + ex.GetType().Name; }
            Check(label + " cleanup: EndEdit/CaptureUi", endEditOk && captureOk, detail.Trim());

            int docsCount = 0;
            int dirtyCount = -1;
            try
            {
                List<Doc> docs = (List<Doc>)Field(mf, "_docs", priv);
                if (docs == null) throw new InvalidOperationException("_docs null");
                docsCount = docs.Count;
                foreach (Doc d in docs) if (d != null) d.Dirty = false;
                MethodInfo dirty = typeof(MainForm).GetMethod("DirtyDocs", priv);
                if (dirty == null) throw new MissingMethodException("MainForm.DirtyDocs");
                System.Collections.IList left = (System.Collections.IList)dirty.Invoke(mf, null);
                dirtyCount = left == null ? 0 : left.Count;
            }
            catch (Exception ex)
            {
                Check(label + " cleanup: DirtyDocs assertion unavailable", false, ex.GetType().Name + ": " + ex.Message);
            }
            Check(label + " cleanup: all docs dirty cleared", docsCount > 0 && dirtyCount == 0,
                "docs=" + docsCount + " dirty=" + dirtyCount);

            bool disposed = false;
            try { mf.Hide(); } catch { }
            try { mf.Dispose(); disposed = true; } catch (Exception ex) { detail += " dispose=" + ex.GetType().Name; }
            Check(label + " cleanup: test-only Dispose", disposed, detail.Trim());
        }

        /// <summary>T295: multi-project Dirty release under the ordinary-test cleanup.</summary>
        static void RunSection_71()
        {
            Console.WriteLine("---- 71. T295 test cleanup safety ----");
            MainForm mf = null;
            try
            {
                mf = new MainForm();
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);
                mf.Show();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                MethodInfo newDoc = typeof(MainForm).GetMethod("NewDoc", priv);
                if (newDoc == null) { Check("T295 multi-project NewDoc available", false, ""); return; }
                newDoc.Invoke(mf, null);
                newDoc.Invoke(mf, null);
                Application.DoEvents();
                List<Doc> docs = (List<Doc>)Field(mf, "_docs", priv);
                if (docs == null) { Check("T295 multi-project docs available", false, ""); return; }
                foreach (Doc d in docs) if (d != null) d.Dirty = true;
                Check("T295 multi-project dirty setup", docs.Count >= 2, "docs=" + docs.Count);
                T295SafeCleanupMainForm(mf, "T295 multi-project");
                mf = null;
            }
            catch (Exception ex)
            {
                Check("T295 multi-project cleanup exception", false, ex.GetType().Name + ": " + ex.Message);
            }
            finally
            {
                if (mf != null)
                {
                    try { T295SafeCleanupMainForm(mf, "T295 multi-project fallback"); }
                    catch { try { mf.Dispose(); } catch { } }
                }
            }
        }

        // ---- T295 C2: real product ConfirmExit MessageBox, own-PID only clicker ----
        delegate bool T295EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(T295EnumWindowsProc cb, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder text, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hWnd, StringBuilder text, int max);
        [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr hDlg, int id);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam);

        const uint T295BM_CLICK = 0x00F5;
        const uint T295WM_COMMAND = 0x0111;
        const int T295IDCANCEL = 2;
        const int T295IDYES = 6;
        const int T295IDNO = 7;

        static string T295WindowClass(IntPtr h)
        {
            try
            {
                StringBuilder sb = new StringBuilder(128);
                GetClassName(h, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        static string T295WindowTitle(IntPtr h)
        {
            try
            {
                StringBuilder sb = new StringBuilder(256);
                GetWindowText(h, sb, sb.Capacity);
                return sb.ToString();
            }
            catch { return ""; }
        }

        static string T295DialogBody(IntPtr dlg)
        {
            try
            {
                IntPtr text = GetDlgItem(dlg, 0xFFFF);   // MessageBox static text
                return text == IntPtr.Zero ? "" : T295WindowTitle(text);
            }
            catch { return ""; }
        }

        static IntPtr T295FindOwnDialog(int targetPid)
        {
            IntPtr found = IntPtr.Zero;
            try
            {
                EnumWindows(delegate(IntPtr h, IntPtr l)
                {
                    uint pid;
                    GetWindowThreadProcessId(h, out pid);
                    if (pid == (uint)targetPid && T295WindowClass(h) == "#32770")
                    {
                        found = h;
                        return false;
                    }
                    return true;
                }, IntPtr.Zero);
            }
            catch { }
            return found;
        }

        /// <summary>
        /// Bounded own-PID MessageBox clicker. Only an own-process #32770 dialog and
        /// the requested standard button id are touched; no title/name guessing.
        /// </summary>
        static bool T295WaitAndClickOwnDialog(int targetPid, int buttonId, int timeoutMs, out string detail)
        {
            detail = "";
            Stopwatch sw = Stopwatch.StartNew();
            IntPtr last = IntPtr.Zero;
            while (sw.ElapsedMilliseconds < timeoutMs)
            {
                IntPtr dlg = T295FindOwnDialog(targetPid);
                if (dlg != IntPtr.Zero)
                {
                    last = dlg;
                    string title = T295WindowTitle(dlg);
                    string body = T295DialogBody(dlg);
                    bool productText = title.IndexOf("退出 Stutter Pro", StringComparison.Ordinal) >= 0
                        || body.IndexOf("未保存", StringComparison.Ordinal) >= 0;
                    if (!productText)
                    {
                        detail = "pid=" + targetPid + " #32770 text_not_product title=" + title
                            + " body=" + (body.Length > 80 ? body.Substring(0, 80) : body);
                        Thread.Sleep(40);
                        continue;
                    }
                    IntPtr btn = GetDlgItem(dlg, buttonId);
                    if (btn != IntPtr.Zero)
                    {
                        PostMessage(btn, T295BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                        bool dialogGone = false;
                        Stopwatch post = Stopwatch.StartNew();
                        while (post.ElapsedMilliseconds < 500)
                        {
                            if (T295FindOwnDialog(targetPid) == IntPtr.Zero) { dialogGone = true; break; }
                            Thread.Sleep(20);
                        }
                        detail = "pid=" + targetPid + " dlg=#32770 title=" + title
                            + " body=" + (body.Length > 80 ? body.Substring(0, 80) : body)
                            + " button=" + buttonId + " elapsed=" + sw.ElapsedMilliseconds + "ms"
                            + " post_dialog_gone=" + dialogGone;
                        return true;
                    }
                    detail = "pid=" + targetPid + " dlg=#32770 button_missing=" + buttonId
                        + " title=" + title;
                }
                Thread.Sleep(40);
            }
            // Bounded fallback: only the same own-PID dialog, Cancel keeps the test alive.
            IntPtr fallback = last != IntPtr.Zero ? last : T295FindOwnDialog(targetPid);
            if (fallback != IntPtr.Zero)
            {
                try { PostMessage(fallback, T295WM_COMMAND, (IntPtr)T295IDCANCEL, IntPtr.Zero); } catch { }
                detail += " fallback_cancel=pid:" + targetPid;
            }
            else
            {
                detail += " fallback_no_own_dialog";
            }
            return false;
        }

        static bool T295CloseWithOwnMessageBox(MainForm mf, int buttonId, int timeoutMs, out string detail)
        {
            int pid = Process.GetCurrentProcess().Id;
            bool clicked = false;
            string clickedDetail = "";
            Thread t = new Thread(delegate()
            {
                clicked = T295WaitAndClickOwnDialog(pid, buttonId, timeoutMs, out clickedDetail);
            });
            t.IsBackground = true;
            t.Start();
            string closeError = "";
            try { mf.Close(); }
            catch (Exception ex) { closeError = ex.GetType().Name + ": " + ex.Message; }
            try { t.Join(3000); } catch { }
            detail = "pid=" + pid + " clicked=" + clicked + " " + clickedDetail +
                (string.IsNullOrEmpty(closeError) ? "" : " close=" + closeError);
            return clicked;
        }

        static MainForm T295CreateDirtyConfirmForm(string path, out Doc doc)
        {
            MainForm mf = new MainForm();
            mf.StartPosition = FormStartPosition.Manual;
            mf.Location = new Point(-20000, -20000);
            mf.Show();
            mf.SwitchView(MainForm.EditorView.Beatmap);
            Application.DoEvents();
            doc = mf.SvTrackProject;
            if (doc != null)
            {
                doc.Path = path;
                doc.Dirty = true;
            }
            return mf;
        }

        /// <summary>T295: dedicated real ConfirmExit Yes/No/Cancel tests.</summary>
        static void RunSection_72()
        {
            Console.WriteLine("---- 72. T295 real ConfirmExit Yes/No/Cancel ----");
            string dir = Path.Combine(Path.GetTempPath(), "sp_t295_confirm_" + Guid.NewGuid().ToString("N"));
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { Check("T295 ConfirmExit fixture directory", false, ex.Message); return; }
            Console.WriteLine("T295 ConfirmExit fixture dir=" + dir);

            // Yes: real MessageBox -> save file, Dirty cleared, exit.
            {
                string path = Path.Combine(dir, "yes.svproj");
                MainForm mf = null;
                Doc doc = null;
                try
                {
                    mf = T295CreateDirtyConfirmForm(path, out doc);
                    string detail;
                    bool clicked = T295CloseWithOwnMessageBox(mf, T295IDYES, 12000, out detail);
                    Check("T295 ConfirmExit Yes: own-PID dialog clicked", clicked, detail);
                    Check("T295 ConfirmExit Yes: file saved", File.Exists(path), path);
                    Check("T295 ConfirmExit Yes: Dirty cleared", doc != null && !doc.Dirty,
                        doc == null ? "no doc" : "dirty=" + doc.Dirty);
                    Check("T295 ConfirmExit Yes: form exited", mf.IsDisposed, "disposed=" + mf.IsDisposed);
                    mf = null;
                }
                catch (Exception ex) { Check("T295 ConfirmExit Yes exception", false, ex.GetType().Name + ": " + ex.Message); }
                finally { if (mf != null && !mf.IsDisposed) { try { T295SafeCleanupMainForm(mf, "T295 ConfirmExit Yes cleanup"); } catch { try { mf.Dispose(); } catch { } } } }
            }

            // No: real MessageBox -> discard/exit without saving; closed Doc.Dirty is
            // recorded as existing semantics, never described or asserted as cleared.
            {
                string path = Path.Combine(dir, "no.svproj");
                MainForm mf = null;
                Doc doc = null;
                try
                {
                    mf = T295CreateDirtyConfirmForm(path, out doc);
                    const string discardedText = "discarded draft";
                    BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                    ((TextBox)Field(mf, "_notes", priv)).Text = discardedText;
                    string detail;
                    bool clicked = T295CloseWithOwnMessageBox(mf, T295IDNO, 12000, out detail);
                    Check("T295 ConfirmExit No: own-PID dialog clicked", clicked, detail);
                    Check("T295 ConfirmExit No: file not written", !File.Exists(path), path);
                    string state = File.ReadAllText(Store.StatePath(), Encoding.UTF8);
                    using (MainForm reopened = new MainForm())
                    {
                        Check("T295 ConfirmExit No: discarded text does not reappear on restart",
                              !state.Contains("draft=") && !state.Contains("notes=") &&
                              ((TextBox)Field(reopened, "_notes", priv)).Text != discardedText, "");
                    }
                    // Existing product semantics: a closed/discarded Doc object keeps
                    // Dirty=true (Close disposes the form; it is no longer writable).
                    // Do not turn this observation into a failing assertion.
                    Console.WriteLine("T295 ConfirmExit No: observed closed Doc.Dirty=" +
                        (doc == null ? "null" : doc.Dirty.ToString()) +
                        " (existing close/discard semantics; not a test failure)");
                    Check("T295 ConfirmExit No: form exited", mf.IsDisposed, "disposed=" + mf.IsDisposed);
                    mf = null;
                }
                catch (Exception ex) { Check("T295 ConfirmExit No exception", false, ex.GetType().Name + ": " + ex.Message); }
                finally { if (mf != null && !mf.IsDisposed) { try { T295SafeCleanupMainForm(mf, "T295 ConfirmExit No cleanup"); } catch { try { mf.Dispose(); } catch { } } } }
            }

            // Cancel: real MessageBox -> no exit, no write, Dirty preserved; then test-only cleanup.
            {
                string path = Path.Combine(dir, "cancel.svproj");
                MainForm mf = null;
                Doc doc = null;
                try
                {
                    mf = T295CreateDirtyConfirmForm(path, out doc);
                    string detail;
                    bool clicked = T295CloseWithOwnMessageBox(mf, T295IDCANCEL, 12000, out detail);
                    Check("T295 ConfirmExit Cancel: own-PID dialog clicked", clicked, detail);
                    Check("T295 ConfirmExit Cancel: file not written", !File.Exists(path), path);
                    Check("T295 ConfirmExit Cancel: form not exited", mf != null && !mf.IsDisposed, "disposed=" + (mf == null || mf.IsDisposed));
                    Check("T295 ConfirmExit Cancel: Dirty preserved", doc != null && doc.Dirty,
                        doc == null ? "no doc" : "dirty=" + doc.Dirty);
                }
                catch (Exception ex) { Check("T295 ConfirmExit Cancel exception", false, ex.GetType().Name + ": " + ex.Message); }
                finally
                {
                    if (mf != null && !mf.IsDisposed)
                    {
                        try { T295SafeCleanupMainForm(mf, "T295 ConfirmExit Cancel cleanup"); }
                        catch { try { mf.Dispose(); } catch { } }
                    }
                }
            }
        }

        // ---- T295 C3: 04B-B P1 A/B actual tests ----
        sealed class T295C3Ctx
        {
            public MainForm Mf;
            public Doc Project;
            public BeatmapDoc Doc;
            public BeatmapPreview Pv;
            public MainFormPatternPainter Prod;
            public BeatmapEditUndo Undo;
            public SvTrackHost Host;
            public string LayerId;
            public string BarId;
            public string SourceId;
        }

        static void T295C3Paint(T295C3Ctx c) { if (c != null && c.Pv != null) { Paint(c.Pv); Application.DoEvents(); } }

        static SvBarData T295C3Bar(T295C3Ctx c)
        {
            if (c == null) return null;
            return T287Bar(T287Layer(c.Doc, c.LayerId), c.BarId);
        }

        static int T295C3UndoCount(T295C3Ctx c)
        {
            return c == null || c.Undo == null ? -1 : c.Undo.Count(c.Project, c.Doc.Id);
        }

        static T295C3Ctx T295C3CreateContext()
        {
            string sample = SampleChartPath;
            string fixturePath = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(fixturePath)) { Check("T295C3 fixture exists", false, fixturePath); return null; }
            MainForm mf = new MainForm();
            try
            {
                mf.StartPosition = FormStartPosition.Manual;
                mf.Location = new Point(-20000, -20000);
                mf.MinimumSize = Size.Empty;
                mf.Show();
                mf.SwitchView(MainForm.EditorView.Beatmap);
                Application.DoEvents();
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                mf.LoadBeatmapFile(sample);
                Application.DoEvents();
                Doc fx = ProjectFile.Load(fixturePath);
                Doc project = mf.SvTrackProject;
                BeatmapDoc doc = mf.CurrentBeatmapDoc();
                if (fx == null || project == null || doc == null) { Check("T295C3 setup", false, ""); return null; }
                project.Sheets.AddRange(fx.Sheets);
                doc.SvLayers = fx.Beatmaps[0].SvLayers;
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout(); Application.DoEvents();
                project.Dirty = false;
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                if (pv == null || prod == null || undo == null || host == null)
                { Check("T295C3 host", false, ""); return null; }

                MethodInfo rebuild = typeof(SvTrackHost).GetMethod("RebuildSourceMenu", priv);
                if (rebuild != null) rebuild.Invoke(host, null);
                Application.DoEvents();
                ToolStripMenuItem sourceItem = null;
                foreach (ToolStripItem it in host.SourceMenuForHost.Items)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Enabled && mi.Tag is string && mi.Text.IndexOf("新建 SV 图层") < 0)
                    { sourceItem = mi; break; }
                }
                if (sourceItem != null) sourceItem.PerformClick();
                Application.DoEvents();
                if (string.IsNullOrEmpty(host.SelectedSourceId))
                { Check("T295C3 source selection", false, ""); return null; }
                string sourceId = host.SelectedSourceId;

                if (rebuild != null) rebuild.Invoke(host, null);
                ToolStripMenuItem newLayerItem = null;
                foreach (ToolStripItem it in host.SourceMenuForHost.Items)
                {
                    ToolStripMenuItem mi = it as ToolStripMenuItem;
                    if (mi != null && mi.Text == "新建 SV 图层") { newLayerItem = mi; break; }
                }
                if (newLayerItem != null) newLayerItem.PerformClick(); else mf.CreateSvLayerFromPatternMenu();
                Application.DoEvents(); mf.RefreshSvTrackHost(); Paint(pv);
                if (doc.SvLayers == null || doc.SvLayers.Count == 0) { Check("T295C3 layer", false, ""); return null; }
                SvLayerData layer = doc.SvLayers[doc.SvLayers.Count - 1];
                string layerId = layer.Id;
                PreviewGeometrySnapshot g = prod.LastGeometry;
                PatternTrack track = null;
                for (int i = 0; i < g.Tracks.Length; i++) if (g.Tracks[i].TrackId == layer.Id) { track = g.Tracks[i]; break; }
                if (track == null) { Check("T295C3 track", false, ""); return null; }
                int x = track.Rect.Left + track.Rect.Width / 2;
                int yStart = (int)Math.Round(pv.YOf(100));
                int yEnd = (int)Math.Round(pv.YOf(3000));
                RaiseMouse(pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, yStart, 0));
                RaiseMouse(pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, yEnd, 0));
                RaiseMouse(pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, yEnd, 0));
                Application.DoEvents(); mf.RefreshSvTrackHost(); Paint(pv);
                layer = T287Layer(doc, layerId);
                if (layer == null || layer.Bars.Count != 1) { Check("T295C3 bar create", false, ""); return null; }
                SvBarData bar = layer.Bars[0];
                return new T295C3Ctx
                {
                    Mf = mf, Project = project, Doc = doc, Pv = pv, Prod = prod,
                    Undo = undo, Host = host, LayerId = layerId, BarId = bar.Id, SourceId = sourceId
                };
            }
            catch (Exception ex)
            {
                Check("T295C3 setup exception", false, ex.GetType().Name + ": " + ex.Message);
                try { mf.Dispose(); } catch { }
                return null;
            }
        }

        static void T295C3Cleanup(T295C3Ctx c)
        {
            if (c == null || c.Mf == null) return;
            if (!c.Mf.IsDisposed)
            {
                try { T295SafeCleanupMainForm(c.Mf, "T295C3"); }
                catch { try { c.Mf.Dispose(); } catch { } }
            }
            c.Mf = null;
        }

        static bool T295C3StartBodyDrag(T295C3Ctx c, int deltaY, out int x, out int y)
        {
            x = 0; y = 0;
            if (c == null) return false;
            c.Mf.SetMappingTool(SvMappingTool.SelectEdit);
            T295C3Paint(c);
            PreviewBarSnapshot gb = FindBar(c.Prod.LastGeometry, c.BarId);
            SvBarData bar = T295C3Bar(c);
            if (gb == null || bar == null) return false;
            x = gb.Rect.Left + gb.Rect.Width / 2;
            y = (int)Math.Round(c.Pv.YOf((bar.StartMs + bar.EndMs) / 2));
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y + deltaY, 0));
            Application.DoEvents();
            return true;
        }

        static void T295C3Up(T295C3Ctx c, int x, int y)
        {
            if (c == null) return;
            try { RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0)); } catch { }
            Application.DoEvents();
            try { c.Mf.RefreshSvTrackHost(); } catch { }
        }

        static bool T295C3ProcessCmdKey(MainForm mf, Keys keyData)
        {
            MethodInfo m = typeof(MainForm).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
            if (m == null) return false;
            Message msg = new Message();
            object[] args = new object[] { msg, keyData };
            return (bool)m.Invoke(mf, args);
        }

        static bool T295C3DragHead(T295C3Ctx c, int targetY, out double beforeStart, out double beforeEnd)
        {
            beforeStart = 0; beforeEnd = 0;
            c.Mf.SetMappingTool(SvMappingTool.SelectEdit);
            T295C3Paint(c);
            PreviewBarSnapshot gb = FindBar(c.Prod.LastGeometry, c.BarId);
            SvBarData bar = T295C3Bar(c);
            if (gb == null || bar == null) return false;
            beforeStart = bar.StartMs; beforeEnd = bar.EndMs;
            int hx = gb.Rect.Left + 2;
            int hy = gb.Rect.Bottom - 1;
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, hx, hy, 0));
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, hx, targetY, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, hx, targetY, 0));
            Application.DoEvents();
            c.Mf.RefreshSvTrackHost();
            return true;
        }

        static List<double> T295C3SnapshotTimes(MainFormPatternPainter prod, string field, string listField)
        {
            List<double> values = new List<double>();
            try
            {
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                object snap = typeof(MainFormPatternPainter).GetField(field, priv).GetValue(prod);
                System.Collections.IList rows = (System.Collections.IList)snap.GetType().GetField(listField).GetValue(snap);
                for (int i = 0; i < rows.Count; i++)
                {
                    object row = rows[i];
                    values.Add((double)row.GetType().GetField("Time").GetValue(row));
                }
            }
            catch { }
            return values;
        }

        static List<double> T295C3NoteTimes(MainFormPatternPainter prod)
        {
            List<double> values = new List<double>();
            try
            {
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                object lines = typeof(MainFormPatternPainter).GetField("_lastLines", priv).GetValue(prod);
                System.Collections.IList rows = (System.Collections.IList)lines.GetType().GetField("NotePrimitives").GetValue(lines);
                for (int i = 0; i < rows.Count; i++)
                {
                    object row = rows[i];
                    values.Add((double)row.GetType().GetField("TimeMs").GetValue(row));
                }
            }
            catch { }
            return values;
        }

        static List<double> T295C3TailTimes(MainFormPatternPainter prod)
        {
            List<double> values = new List<double>();
            try
            {
                BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                object lines = typeof(MainFormPatternPainter).GetField("_lastLines", priv).GetValue(prod);
                System.Collections.IList rows = (System.Collections.IList)lines.GetType().GetField("TailPrimitives").GetValue(lines);
                for (int i = 0; i < rows.Count; i++)
                {
                    object row = rows[i];
                    values.Add((double)row.GetType().GetField("TimeMs").GetValue(row));
                }
            }
            catch { }
            return values;
        }

        static double T295C3Nearest(List<double> times, double target)
        {
            double bestDist = double.MaxValue;
            double best = -1;
            for (int i = 0; i < times.Count; i++)
            {
                double d = Math.Abs(times[i] - target);
                if (d < bestDist) { bestDist = d; best = times[i]; }
            }
            return best;
        }

        static void T295C3RunSnapCases(T295C3Ctx c)
        {
            if (c == null) return;
            bool g0 = c.Pv.BeatGridVisible; double go0 = c.Pv.BeatGridOpacity;
            bool n0 = c.Pv.NoteLinesVisible; double no0 = c.Pv.NoteLinesOpacity;
            bool t0 = c.Pv.NoteTailLinesVisible; double to0 = c.Pv.NoteTailLinesOpacity;
            double span0 = c.Pv.PreviewSpanMs;
            try
            {
                c.Pv.PreviewSpanMs = 6000;
                c.Pv.BeatGridVisible = true; c.Pv.BeatGridOpacity = 1;
                c.Pv.NoteLinesVisible = true; c.Pv.NoteLinesOpacity = 1;
                c.Pv.NoteTailLinesVisible = true; c.Pv.NoteTailLinesOpacity = 1;
                T295C3Paint(c);
                List<double> notes = T295C3NoteTimes(c.Prod);
                double note = -1;
                SvBarData bar = T295C3Bar(c);
                for (int i = 0; i < notes.Count; i++) if (bar != null && notes[i] > bar.StartMs + 1 && notes[i] < bar.EndMs - 1) { note = notes[i]; break; }
                if (note >= 0)
                {
                    c.Pv.NoteLinesVisible = false; c.Pv.NoteLinesOpacity = 1;
                    T295C3Paint(c);
                    List<double> grid = T295C3SnapshotTimes(c.Prod, "_lastGrid", "Lines");
                    double expected = T295C3Nearest(grid, note);
                    int y = (int)Math.Round(c.Pv.YOf(note));
                    double s0, e0;
                    bool started = T295C3DragHead(c, y, out s0, out e0);
                    SvBarData after = T295C3Bar(c);
                    Check("T295C3 snap actual: note off does not participate",
                        started && after != null && expected >= 0 && Math.Abs(after.StartMs - expected) < 1e-6,
                        "note=" + note + " grid=" + expected + " start=" + (after == null ? -1 : after.StartMs));

                    c.Pv.NoteLinesVisible = true; c.Pv.NoteLinesOpacity = 0;
                    T295C3Paint(c);
                    grid = T295C3SnapshotTimes(c.Prod, "_lastGrid", "Lines");
                    expected = T295C3Nearest(grid, note);
                    y = (int)Math.Round(c.Pv.YOf(note));
                    started = T295C3DragHead(c, y, out s0, out e0);
                    after = T295C3Bar(c);
                    Check("T295C3 snap actual: note opacity0 does not participate",
                        started && after != null && expected >= 0 && Math.Abs(after.StartMs - expected) < 1e-6,
                        "note=" + note + " grid=" + expected + " start=" + (after == null ? -1 : after.StartMs));
                }
            }
            finally
            {
                c.Pv.BeatGridVisible = g0; c.Pv.BeatGridOpacity = go0;
                c.Pv.NoteLinesVisible = n0; c.Pv.NoteLinesOpacity = no0;
                c.Pv.NoteTailLinesVisible = t0; c.Pv.NoteTailLinesOpacity = to0;
                c.Pv.PreviewSpanMs = span0;
                T295C3Paint(c);
            }
        }

        static void T295C3RunTailCase(T295C3Ctx c)
        {
            if (c == null) return;
            bool g0 = c.Pv.BeatGridVisible; double go0 = c.Pv.BeatGridOpacity;
            bool n0 = c.Pv.NoteLinesVisible; double no0 = c.Pv.NoteLinesOpacity;
            bool t0 = c.Pv.NoteTailLinesVisible; double to0 = c.Pv.NoteTailLinesOpacity;
            double span0 = c.Pv.PreviewSpanMs;
            try
            {
                c.Pv.PreviewSpanMs = 6000;
                c.Pv.BeatGridVisible = false;
                c.Pv.NoteLinesVisible = true; c.Pv.NoteLinesOpacity = 1;
                c.Pv.NoteTailLinesVisible = true; c.Pv.NoteTailLinesOpacity = 1;
                // Test fixture setup only: put the bar head near the LN tail so the real
                // head-handle drag stays inside the visible pattern body.
                SvBarData tailBar = T295C3Bar(c);
                if (tailBar != null) { tailBar.StartMs = 2000; tailBar.EndMs = 3000; }
                c.Mf.RefreshSvTrackHost();
                T295C3Paint(c);
                List<double> tails = T295C3TailTimes(c.Prod);
                double tail = tails.Count > 0 ? tails[0] : -1;
                if (tail < 0)
                {
                    Check("T295C3 snap actual: tail fixture available", false, "no TailPrimitives in chart");
                    return;
                }
                List<double> notes = T295C3NoteTimes(c.Prod);
                double expectedNote = T295C3Nearest(notes, tail);
                double s0, e0;
                int y = (int)Math.Round(c.Pv.YOf(tail));
                bool started = T295C3DragHead(c, y, out s0, out e0);
                SvBarData after = T295C3Bar(c);
                Check("T295C3 snap actual: tail does not participate",
                    started && after != null && Math.Abs(after.StartMs - tail) > 1e-6
                    && (expectedNote < 0 || Math.Abs(after.StartMs - expectedNote) < 1e-6),
                    "tail=" + tail + " note=" + expectedNote + " start=" + (after == null ? -1 : after.StartMs));
            }
            finally
            {
                c.Pv.BeatGridVisible = g0; c.Pv.BeatGridOpacity = go0;
                c.Pv.NoteLinesVisible = n0; c.Pv.NoteLinesOpacity = no0;
                c.Pv.NoteTailLinesVisible = t0; c.Pv.NoteTailLinesOpacity = to0;
                c.Pv.PreviewSpanMs = span0;
                T295C3Paint(c);
            }
        }

        static void T295C3RunDragSafetyCases()
        {
            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                    {
                        int before = T295C3UndoCount(c);
                        bool handled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z);
                        int afterCtrl = T295C3UndoCount(c);
                        bool redoHandled = T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Y);
                        int afterRedo = T295C3UndoCount(c);
                        T295C3Up(c, x, y - Ui.S(40));
                        int afterUp = T295C3UndoCount(c);
                        bool released = !c.Prod.HasPendingMappingGesture;
                        Check("T295C3 Ctrl+Z/Redo during drag: Up zero commit",
                            handled && redoHandled && afterCtrl < before && afterRedo == before && afterUp == afterRedo && released,
                            "handled=" + handled + " redo=" + redoHandled + " undo=" + before + "->" + afterCtrl + "->" + afterRedo + "->" + afterUp + " released=" + released);
                    }
                    else Check("T295C3 Ctrl+Z drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }

            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                    {
                        int before = T295C3UndoCount(c);
                        double oldStart = T295C3Bar(c).StartMs;
                        MethodInfo newTab = typeof(MainForm).GetMethod("NewBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (newTab != null) newTab.Invoke(c.Mf, null);
                        Application.DoEvents();
                        T295C3Up(c, x, y - Ui.S(40));
                        SvBarData after = T295C3Bar(c);
                        Check("T295C3 switch tab during drag: old target zero write",
                            after != null && after.StartMs == oldStart && T295C3UndoCount(c) == before,
                            "start=" + (after == null ? -1 : after.StartMs) + " old=" + oldStart + " undo=" + T295C3UndoCount(c) + "/" + before);
                    }
                    else Check("T295C3 switch tab drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }

            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                    {
                        int before = T295C3UndoCount(c);
                        double oldStart = T295C3Bar(c).StartMs;
                        MethodInfo newDoc = typeof(MainForm).GetMethod("NewDoc", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (newDoc != null) newDoc.Invoke(c.Mf, null);
                        Application.DoEvents();
                        T295C3Up(c, x, y - Ui.S(40));
                        SvBarData after = T295C3Bar(c);
                        Check("T295C3 switch project during drag: old target zero write",
                            after != null && after.StartMs == oldStart && T295C3UndoCount(c) == before,
                            "start=" + (after == null ? -1 : after.StartMs) + " old=" + oldStart + " undo=" + T295C3UndoCount(c) + "/" + before);
                    }
                    else Check("T295C3 switch project drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }

            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                    {
                        int before = T295C3UndoCount(c);
                        double oldStart = T295C3Bar(c).StartMs;
                        MethodInfo dup = typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic);
                        if (dup != null) dup.Invoke(c.Mf, new object[] { 0 });
                        Application.DoEvents();
                        T295C3Up(c, x, y - Ui.S(40));
                        SvBarData after = T295C3Bar(c);
                        Check("T295C3 same.osu copy tab during drag: old target zero write",
                            after != null && after.StartMs == oldStart && T295C3UndoCount(c) == before,
                            "start=" + (after == null ? -1 : after.StartMs) + " old=" + oldStart + " undo=" + T295C3UndoCount(c) + "/" + before);
                    }
                    else Check("T295C3 copy tab drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }

            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                    {
                        int before = T295C3UndoCount(c);
                        SvBarData oldBar = T295C3Bar(c);
                        double oldStart = oldBar.StartMs;
                        c.Doc.SvLayers.Add(new SvLayerData(Guid.NewGuid().ToString("N"), "C3 revision", c.Doc.SvLayers.Count, true, SvRuleKind.KeepBase));
                        T295C3Up(c, x, y - Ui.S(40));
                        SvBarData after = T295C3Bar(c);
                        bool invalid = (bool)Field(c.Prod, "_draftInvalid", BindingFlags.Instance | BindingFlags.NonPublic);
                        Check("T295C3 revision change during drag: stale red, zero write",
                            after != null && after.StartMs == oldStart && T295C3UndoCount(c) == before && invalid,
                            "start=" + (after == null ? -1 : after.StartMs) + " old=" + oldStart + " invalid=" + invalid);
                    }
                    else Check("T295C3 revision drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }

            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartCreateDrag(c, out x, out y))
                    {
                        int before = T295C3UndoCount(c);
                        int barsBefore = T295C3Layer(c) == null ? -1 : T295C3Layer(c).Bars.Count;
                        for (int i = c.Project.Sheets.Count - 1; i >= 0; i--)
                            if (c.Project.Sheets[i] != null && string.Equals(c.Project.Sheets[i].Id, c.SourceId, StringComparison.Ordinal))
                                c.Project.Sheets.RemoveAt(i);
                        T295C3Up(c, x, y);
                        int barsAfter = T295C3Layer(c) == null ? -1 : T295C3Layer(c).Bars.Count;
                        bool invalid = (bool)Field(c.Prod, "_draftInvalid", BindingFlags.Instance | BindingFlags.NonPublic);
                        Check("T295C3 source change during drag: stale red, zero write",
                            barsAfter == barsBefore && T295C3UndoCount(c) == before && invalid,
                            "bars=" + barsBefore + "->" + barsAfter + " undo=" + T295C3UndoCount(c) + "/" + before + " invalid=" + invalid);
                    }
                    else Check("T295C3 source drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }

            T295C3ClearCase("ClearAll", delegate(T295C3Ctx c) { c.Prod.ClearAll(); });
            T295C3ClearCase("Reset", delegate(T295C3Ctx c) { c.Mf.ResetSvTrackTransientState(); });
            T295C3ClearCase("Detach", delegate(T295C3Ctx c) { c.Pv.DetachPatternPainter(); });
            T295C3ClearCase("Dispose", delegate(T295C3Ctx c) { c.Mf.Dispose(); });

            {
                T295C3Ctx c = T295C3CreateContext();
                if (c == null) return;
                try
                {
                    int x, y;
                    if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                    {
                        T295C3Up(c, x, y - Ui.S(40));
                        int afterFirst = T295C3UndoCount(c);
                        SvBarData firstBar = T295C3Bar(c);
                        double firstStart = firstBar == null ? -1 : firstBar.StartMs;
                        T295C3Up(c, x, y - Ui.S(40));
                        SvBarData afterSecond = T295C3Bar(c);
                        Check("T295C3 repeated Up does not second commit",
                            afterSecond != null && T295C3UndoCount(c) == afterFirst && Math.Abs(afterSecond.StartMs - firstStart) < 1e-9,
                            "undo=" + afterFirst + "->" + T295C3UndoCount(c) + " start=" + (afterSecond == null ? -1 : afterSecond.StartMs));
                    }
                    else Check("T295C3 repeated Up drag start", false, "");
                }
                finally { T295C3Cleanup(c); }
            }
        }

        static SvLayerData T295C3Layer(T295C3Ctx c)
        {
            return c == null ? null : T287Layer(c.Doc, c.LayerId);
        }

        static bool T295C3StartCreateDrag(T295C3Ctx c, out int x, out int y)
        {
            x = 0; y = 0;
            if (c == null) return false;
            c.Mf.SetMappingTool(SvMappingTool.Ordinary);
            T295C3Paint(c);
            PreviewGeometrySnapshot g = c.Prod.LastGeometry;
            PatternTrack track = null;
            for (int i = 0; i < g.Tracks.Length; i++) if (g.Tracks[i].TrackId == c.LayerId) { track = g.Tracks[i]; break; }
            if (track == null) return false;
            x = track.Rect.Left + track.Rect.Width / 2;
            SvBarData bar = T295C3Bar(c);
            double emptyTime = bar == null ? c.Pv.TimeAtY(track.Rect.Bottom - 10) : bar.EndMs + 300;
            y = (int)Math.Round(c.Pv.YOf(emptyTime));
            if (y <= track.Rect.Top + track.HeaderHeight + 2 || y >= track.Rect.Bottom - 3)
                y = Math.Max(track.Rect.Top + track.HeaderHeight + 3, track.Rect.Bottom - Ui.S(20));
            int y2 = Math.Min(track.Rect.Bottom - 3, y + Ui.S(40));
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseMove", new MouseEventArgs(MouseButtons.Left, 1, x, y2, 0));
            Application.DoEvents();
            return true;
        }

        static void T295C3ClearCase(string label, Action<T295C3Ctx> clear)
        {
            T295C3Ctx c = T295C3CreateContext();
            if (c == null) return;
            try
            {
                int x, y;
                if (T295C3StartBodyDrag(c, -Ui.S(40), out x, out y))
                {
                    int before = T295C3UndoCount(c);
                    double oldStart = T295C3Bar(c).StartMs;
                    clear(c);
                    if (label == "Dispose")
                    {
                        SvBarData disposedBar = T295C3Bar(c);
                        Check("T295C3 Dispose during drag: no write/no throw",
                            disposedBar != null && disposedBar.StartMs == oldStart && T295C3UndoCount(c) == before,
                            "start=" + (disposedBar == null ? -1 : disposedBar.StartMs) + " undo=" + T295C3UndoCount(c) + "/" + before);
                        c.Mf = null;
                        return;
                    }
                    bool capture = c.Pv.PatternCaptureForTest;
                    T295C3Up(c, x, y - Ui.S(40));
                    SvBarData after = T295C3Bar(c);
                    Check("T295C3 " + label + " clears draft/capture, Up zero write",
                        after != null && after.StartMs == oldStart && T295C3UndoCount(c) == before && !capture,
                        "start=" + (after == null ? -1 : after.StartMs) + " undo=" + T295C3UndoCount(c) + "/" + before + " capture=" + capture);
                }
                else Check("T295C3 " + label + " drag start", false, "");
            }
            catch (Exception ex) { Check("T295C3 " + label + " exception", false, ex.GetType().Name + ": " + ex.Message); }
            finally { if (c.Mf != null) T295C3Cleanup(c); }
        }

        static void RunSection_73()
        {
            Console.WriteLine("---- 73. T295 C3 04B-B P1 actual ----");
            T295C3Ctx c = T295C3CreateContext();
            if (c != null)
            {
                try { T295C3RunSnapCases(c); }
                catch (Exception ex) { Check("T295C3 snap actual exception", false, ex.GetType().Name + ": " + ex.Message); }
                finally { T295C3Cleanup(c); }
            }
            T295C3Ctx tailCtx = T295C3CreateContext();
            if (tailCtx != null)
            {
                try { T295C3RunTailCase(tailCtx); }
                catch (Exception ex) { Check("T295C3 tail actual exception", false, ex.GetType().Name + ": " + ex.Message); }
                finally { T295C3Cleanup(tailCtx); }
            }
            try { T295C3RunDragSafetyCases(); }
            catch (Exception ex) { Check("T295C3 P1-B actual exception", false, ex.GetType().Name + ": " + ex.Message); }
        }

        static SvLayerData T287Layer(BeatmapDoc target, string id)
        {
            if (target == null || target.SvLayers == null) return null;
            foreach (SvLayerData l in target.SvLayers)
                if (l != null && string.Equals(l.Id, id, StringComparison.Ordinal)) return l;
            return null;
        }

        static SvBarData T287Bar(SvLayerData layer, string id)
        {
            if (layer == null || layer.Bars == null) return null;
            foreach (SvBarData b in layer.Bars)
                if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) return b;
            return null;
        }
    }
}
