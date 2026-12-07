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
        // T298/CR-060/065/066：在映射管理器为缺源条恢复图案。
        sealed class T298BarSnap
        {
            public string Id, LayerId, SourceSheetId;
            public double StartMs, EndMs;
            public SvRuleKind? RuleOverride;
            public bool Detached;
            public double SnapshotBase;
            public int SnapshotSegments = -1;

            public static T298BarSnap Capture(SvBarData b)
            {
                if (b == null) return null;
                T298BarSnap s = new T298BarSnap();
                s.Id = b.Id; s.LayerId = b.LayerId; s.SourceSheetId = b.SourceSheetId;
                s.StartMs = b.StartMs; s.EndMs = b.EndMs; s.RuleOverride = b.RuleOverride;
                s.Detached = b.Detached;
                if (b.Snapshot != null) { s.SnapshotBase = b.Snapshot.BaseSpeed; s.SnapshotSegments = b.Snapshot.SegmentCount; }
                return s;
            }

            public string Diff(SvBarData b)
            {
                if (b == null) return "bar=null";
                List<string> bad = new List<string>();
                if (b.Id != Id) bad.Add("id");
                if (b.LayerId != LayerId) bad.Add("layer");
                if (b.StartMs != StartMs) bad.Add("start");
                if (b.EndMs != EndMs) bad.Add("end");
                if (b.RuleOverride != RuleOverride) bad.Add("rule");
                if (b.Detached != Detached) bad.Add("detached");
                int seg = b.Snapshot == null ? -1 : b.Snapshot.SegmentCount;
                double bs = b.Snapshot == null ? 0 : b.Snapshot.BaseSpeed;
                if (seg != SnapshotSegments) bad.Add("snapshot.segments");
                if (bs != SnapshotBase) bad.Add("snapshot.base");
                return bad.Count == 0 ? "" : string.Join(",", bad.ToArray());
            }
        }

        static string T298FixtureDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "t298_visual");
            Directory.CreateDirectory(dir);
            return dir;
        }

        static Sheet T298OkSheet()
        {
            Sheet s = new Sheet("T298 Ok Source");
            PatternTable t = new PatternTable("数据表 1");
            t.Base = 1.0;
            t.KeepAvg = false;
            t.Rows.Add(new NormalRow("1", "2"));
            s.Tables.Add(t);
            return s;
        }

        static Sheet T298EmptySheet()
        {
            Sheet s = new Sheet("T298 Empty Source");
            s.Tables.Add(new PatternTable("数据表 1"));
            return s;
        }

        static Sheet T298InvalidSheet()
        {
            Sheet s = new Sheet("T298 Invalid Source");
            PatternTable t = new PatternTable("数据表 1");
            t.Base = 1.0;
            t.KeepAvg = false;
            t.Rows.Add(new NormalRow("abc", "2"));
            s.Tables.Add(t);
            return s;
        }

        static Sheet T298CycleSheet()
        {
            Sheet s = new Sheet("T298 Cycle Source");
            PatternTable main = new PatternTable("主");
            main.Kind = TableKind.Mapping;
            main.Base = 1.0;
            main.Rows.Add(new MappingRow("循环", "1", "keep", ""));
            PatternTable loop = new PatternTable("循环");
            loop.Kind = TableKind.Mapping;
            loop.Base = 1.0;
            loop.Rows.Add(new MappingRow("主", "1", "keep", ""));
            s.Tables.Add(main);
            s.Tables.Add(loop);
            return s;
        }

        // 一次性合法 fixture：从合法 short-only fixture 生成，替换为本次专用源集合；
        // 不沿用 host_bars 的 invalid detached snapshot。写入只用生产 ProjectFile.Save。
        static string T298CreateFixture()
        {
            string baseFixture = Path.Combine(FixtureRoot, "projects", "host_bars_short_only.svproj");
            if (!File.Exists(baseFixture)) { Check("T298 base fixture exists", false, baseFixture); return null; }
            Doc p = ProjectFile.Load(baseFixture);
            if (p == null || p.Beatmaps == null || p.Beatmaps.Count == 0)
            { Check("T298 base fixture load", false, ""); return null; }
            if (p.Sheets == null) p.Sheets = new List<Sheet>();
            p.Sheets.Clear();
            p.Sheets.Add(T298OkSheet());
            p.Sheets.Add(T298EmptySheet());
            p.Sheets.Add(T298InvalidSheet());
            p.Sheets.Add(T298CycleSheet());

            SvBarData bar = null;
            if (p.Beatmaps[0].SvLayers != null)
                foreach (SvLayerData l in p.Beatmaps[0].SvLayers)
                    if (l != null && l.Bars != null)
                        foreach (SvBarData b in l.Bars)
                        { if (b != null && b.Id == "bar-short-only") { bar = b; break; } if (bar != null) break; }
            if (bar == null) { Check("T298 fixture bar", false, ""); return null; }
            bar.SourceSheetId = "t298-missing-source-id";
            bar.Detached = false;
            bar.Snapshot = null;
            bar.RuleOverride = SvRuleKind.KeepBase; // 显式规则，便于验证换源不改 Rule
            p.Dirty = false;
            string path = Path.Combine(T298FixtureDir(), "missing_" + Guid.NewGuid().ToString("N") + ".svproj");
            ProjectFile.Save(p, path);
            if (!File.Exists(path)) { Check("T298 fixture save", false, path); return null; }
            return path;
        }

        static T297Ctx T298CreateContext(string fixturePath)
        {
            string sample = SampleChartPath;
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
                if (fx == null || project == null || doc == null || fx.Beatmaps.Count == 0)
                { Check("T298 context setup", false, ""); return null; }
                if (project.Sheets == null) project.Sheets = new List<Sheet>();
                project.Sheets.Clear();
                project.Sheets.AddRange(fx.Sheets);
                doc.SvLayers = fx.Beatmaps[0].SvLayers;
                mf.RefreshSvTrackHost();
                mf.ClientSize = new Size(Ui.S(2200), Ui.S(900));
                mf.PerformLayout();
                Application.DoEvents();
                project.Dirty = false;
                BeatmapPreview pv = (BeatmapPreview)Field(mf, "_beatmapPreview", priv);
                MainFormPatternPainter prod = mf.PatternPainterForHost;
                SvTrackHost host = (SvTrackHost)Field(mf, "_svTrackHost", priv);
                BeatmapEditUndo undo = (BeatmapEditUndo)Field(mf, "_beatmapEditUndo", priv);
                if (pv == null || prod == null || host == null || undo == null)
                { Check("T298 context host", false, ""); return null; }
                Paint(pv);
                return new T297Ctx { Mf = mf, Project = project, Doc = doc, Pv = pv, Prod = prod, Host = host, Undo = undo };
            }
            catch (Exception ex)
            {
                Check("T298 context exception", false, ex.GetType().Name + ": " + ex.Message);
                try { mf.Dispose(); } catch { }
                return null;
            }
        }

        static SvBarData T298BarInDoc(BeatmapDoc doc, string id)
        {
            if (doc == null || doc.SvLayers == null) return null;
            foreach (SvLayerData l in doc.SvLayers)
            {
                if (l == null || l.Bars == null) continue;
                foreach (SvBarData b in l.Bars)
                    if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) return b;
            }
            return null;
        }

        static SvBarData T298ActiveBar(T297Ctx c, string id)
        {
            return T298BarInDoc(c.Mf.CurrentBeatmapDoc(), id);
        }

        static ToolStripMenuItem T298FindItem(ToolStripItemCollection items, string text)
        {
            if (items == null) return null;
            foreach (ToolStripItem it in items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && string.Equals(mi.Text, text, StringComparison.Ordinal)) return mi;
            }
            return null;
        }

        static ContextMenuStrip T298OpenMenu(T297Ctx c, string barId, out bool selected)
        {
            selected = false;
            try { c.Host.SourceMenuForHost.Close(); } catch { }
            Paint(c.Pv);
            PreviewBarSnapshot b = FindBar(c.Prod.LastGeometry, barId);
            if (b == null) { Check("T298 bar visible (" + barId + ")", false, ""); return null; }
            int x = b.Rect.Left + b.Rect.Width / 2;
            int y = b.Rect.Top + Math.Max(2, b.Rect.Height / 2);
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            Application.DoEvents();
            selected = c.Prod.SelectedBarId == barId;
            return c.Host.SourceMenuForHost;
        }

        static ContextMenuStrip OpenEmptyTrackMenu(T297Ctx c, string layerId, double time)
        {
            c.Host.SourceMenuForHost.Close();
            Paint(c.Pv);
            PatternTrack layer = null;
            foreach (PatternTrack track in c.Prod.LastGeometry.Tracks)
                if (track.TrackId == layerId) { layer = track; break; }
            if (layer == null) return c.Host.SourceMenuForHost;
            int x = layer.Rect.Left + layer.Rect.Width / 2, y = (int)Math.Round(c.Pv.YOf(time));
            RaiseMouse(c.Pv, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            RaiseMouse(c.Pv, "OnMouseUp", new MouseEventArgs(MouseButtons.Right, 1, x, y, 0));
            Application.DoEvents();
            return c.Host.SourceMenuForHost;
        }

        static bool HasTopLevelPatternChoices(T297Ctx c, ContextMenuStrip menu)
        {
            var sourceIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SourcePatternOption option in SourcePatternCatalog.List(c.Project, c.Doc))
                if (option != null) sourceIds.Add(option.SheetId);
            foreach (ToolStripItem item in menu.Items)
                if (item.Tag is string && sourceIds.Contains((string)item.Tag)) return true;
            return false;
        }

        static void T298Refresh(T297Ctx c)
        {
            c.Mf.RefreshSvTrackHost();
            c.Mf.RefreshPatternBarsOnly();
            Application.DoEvents();
            Paint(c.Pv);
        }

        static void T298Cleanup(T297Ctx c, string fixture, params string[] extraFiles)
        {
            if (c != null && c.Mf != null) T297Cleanup(c);
            foreach (string f in extraFiles)
                if (!string.IsNullOrEmpty(f) && File.Exists(f)) { try { File.Delete(f); } catch { } }
            if (!string.IsNullOrEmpty(fixture) && File.Exists(fixture)) { try { File.Delete(fixture); } catch { } }
        }

        static void T298DropOnPattern(T297Ctx c, string barId, string sourceId)
        {
            typeof(MainForm).GetMethod("DropMappingRows", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(c.Mf, new object[] { new[] { "bar:" + barId }, "pattern:" + sourceId });
            T298Refresh(c);
        }

        static void T298RunManagerRecovery(T297Ctx c)
        {
            const string barId = "bar-short-only";
            SvBarData original = T298ActiveBar(c, barId);
            T298BarSnap snapshot = T298BarSnap.Capture(original);
            int undo = c.Undo.Count(c.Project, c.Doc.Id);
            c.Mf.ConfirmMappingChangeForTest = (title, message) =>
            {
                Check("T298 manager recovery does not prompt for confirmation", false, title);
                return false;
            };
            string activeSource = c.Host.SelectedSourceId;
            var emptyMenu = OpenEmptyTrackMenu(c, original.LayerId, 700);
            Check("T298 empty track menu omits pattern choices and keeps layer actions",
                emptyMenu.Visible && !HasTopLevelPatternChoices(c, emptyMenu)
                && T298FindItem(emptyMenu.Items, "图层左移一位") != null && c.Host.SelectedSourceId == activeSource, "");

            bool selected;
            var barMenu = T298OpenMenu(c, barId, out selected);
            Check("T298 missing track bar menu keeps time editing and omits relink",
                selected && barMenu.Visible && !HasTopLevelPatternChoices(c, barMenu)
                && T298FindItem(barMenu.Items, "更换源图案") == null
                && T298FindItem(barMenu.Items, "精确编辑开始/结束时间…") != null, "");
            barMenu.Close();
            Check("T298 opening and closing both track menus preserves bar and history",
                T298ActiveBar(c, barId).SourceSheetId == snapshot.SourceSheetId
                && snapshot.Diff(T298ActiveBar(c, barId)) == ""
                && c.Undo.Count(c.Project, c.Doc.Id) == undo && !c.Project.Dirty, "");

            var ok = c.Project.Sheets[0];
            var empty = c.Project.Sheets[1];
            var invalid = c.Project.Sheets[2];
            var cycle = c.Project.Sheets[3];
            foreach (var bad in new[] { invalid.Id, cycle.Id, "removed-pattern" })
            {
                T298DropOnPattern(c, barId, bad);
                var current = T298ActiveBar(c, barId);
                Check("T298 drop on invalid or absent source is atomic " + bad,
                    current.SourceSheetId == snapshot.SourceSheetId && snapshot.Diff(current) == ""
                    && c.Undo.Count(c.Project, c.Doc.Id) == undo && !c.Project.Dirty, "");
            }

            c.Doc.SvUnsupported = true;
            T298DropOnPattern(c, barId, ok.Id);
            Check("T298 unsupported SV data rejects manager recovery",
                T298ActiveBar(c, barId).SourceSheetId == snapshot.SourceSheetId
                && c.Undo.Count(c.Project, c.Doc.Id) == undo, "");
            c.Doc.SvUnsupported = false;
            T298Refresh(c);

            empty.Name = ok.Name;
            T298Refresh(c);
            foreach (var target in new[] { ok, empty })
            {
                T298DropOnPattern(c, barId, target.Id);
                var result = T298ActiveBar(c, barId);
                var preview = FindBar(c.Prod.LastGeometry, barId);
                Check("T298 manager drop selects exact ID among identically named patterns",
                    result.SourceSheetId == target.Id && result.MappingGroupId == "" && snapshot.Diff(result) == ""
                    && c.Project.Dirty && c.Undo.Count(c.Project, c.Doc.Id) == undo + 1, target.Id);
                Check("T298 manager recovery updates the preview state",
                    preview != null && preview.State == (target == ok ? PreviewBarSourceState.Linked : PreviewBarSourceState.Empty),
                    preview == null ? "" : preview.State.ToString());
                if (target == empty)
                {
                    target.Current.Base = 1;
                    target.Current.KeepAvg = false;
                    target.Current.Rows.Add(new NormalRow("1", "2"));
                    T298Refresh(c);
                    preview = FindBar(c.Prod.LastGeometry, barId);
                    Check("T298 filling the empty pattern restores Linked without a mapping transaction",
                        preview != null && preview.State == PreviewBarSourceState.Linked
                        && c.Undo.Count(c.Project, c.Doc.Id) == undo + 1, "");
                }
                Check("T298 Ctrl+Z undoes one manager transaction",
                    T295C3ProcessCmdKey(c.Mf, Keys.Control | Keys.Z) && c.Undo.Count(c.Project, c.Doc.Id) == undo
                    && T298ActiveBar(c, barId).SourceSheetId == snapshot.SourceSheetId, "");
            }

            typeof(MainForm).GetMethod("DuplicateBeatmapTab", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(c.Mf, new object[] { 0 });
            Application.DoEvents();
            BeatmapDoc duplicate = c.Mf.CurrentBeatmapDoc();
            Check("T298 duplicate beatmap has its own mapping state", duplicate != null && duplicate != c.Doc, "");
            if (duplicate == null || duplicate == c.Doc) return;
            T298DropOnPattern(c, barId, ok.Id);
            Check("T298 manager recovery applies to the active duplicate only",
                T298BarInDoc(duplicate, barId).SourceSheetId == ok.Id
                && T298BarInDoc(c.Doc, barId).SourceSheetId == snapshot.SourceSheetId
                && c.Undo.Count(c.Project, c.Doc.Id) == undo, "");

            string savedPath = Path.Combine(T298FixtureDir(), "saved_" + Guid.NewGuid().ToString("N") + ".svproj");
            try
            {
                ProjectFile.Save(c.Project, savedPath);
                Doc reopened = ProjectFile.Load(savedPath);
                Check("T298 save/reopen preserves active recovery and the original missing source",
                    reopened != null && reopened.Beatmaps.Count == 2
                    && T298BarInDoc(reopened.Beatmaps[0], barId).SourceSheetId == snapshot.SourceSheetId
                    && T298BarInDoc(reopened.Beatmaps[1], barId).SourceSheetId == ok.Id, "");
            }
            finally { if (File.Exists(savedPath)) File.Delete(savedPath); }
        }

        static void RunSection_75()
        {
            Console.WriteLine("---- 75. T298 missing source recovery from Mapping Manager ----");
            string fixture = T298CreateFixture();
            if (fixture == null) return;
            T297Ctx c = T298CreateContext(fixture);
            try { if (c != null) T298RunManagerRecovery(c); }
            finally { T298Cleanup(c, fixture); }
        }
    }
}
