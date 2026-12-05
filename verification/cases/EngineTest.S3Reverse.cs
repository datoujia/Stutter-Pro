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
        const string ReverseSampleChart = "osu file format v14\n\n[General]\nMode: 3\n\n" +
            "[Metadata]\nTitle: Reverse\nVersion: Test\n\n[Difficulty]\nCircleSize: 4\n\n" +
            "[TimingPoints]\n0,500,4,2,0,100,1,0\n100,-50,4,2,0,100,0,0\n" +
            "200.25,-25,4,2,0,100,0,0\n200.25,250,4,2,0,100,1,0\n" +
            "300.123456,-25,4,2,0,100,0,0\n300.123457,-50,4,2,0,100,0,0\n400,-10,4,2,0,100,0,0\n\n" +
            "[HitObjects]\n64,192,80,1,0,0:0:0:0:\n192,192,500,1,0,0:0:0:0:\n";

        static PatternFragmentSnapshot ReverseFragment(PatternTable table)
        {
            var sheet = new Sheet("Reverse test");
            sheet.Tables.Add(table);
            return PatternSnapshot.Capture(sheet);
        }

        static void RunSection_93()
        {
            OsuChart chart = OsuChart.Parse(ReverseSampleChart);
            PatternTable table;
            string error;
            bool ok = SvReversePattern.TryFromOsu(chart, 150, 400, 997, out table, out error);
            Check("reverse osu accepts fractional timing", ok, error);
            if (ok)
            {
                PatternFragmentSnapshot sample = ReverseFragment(table);
                double expected = (50.25 * 2 + 99.873456 + 0.000001 * 4 + 99.876543 * 2) / 250;
                Check("reverse osu base weights SV and time across BPM changes", Math.Abs(table.Base - expected) < 1e-12, "");
                Check("reverse osu uses prior start, same-time red reset, tiny segment and half-open tail",
                    sample.Status == PatternFragmentStatus.Ok && sample.Segments.Count == 4
                    && sample.Segments[0].Sv == 2 && sample.Segments[1].Sv == 1
                    && sample.Segments[2].Sv == 4 && sample.Segments[3].Sv == 2
                    && Math.Abs(sample.Segments[2].Ratio * 250 - 0.000001) < 1e-12, "");
                Check("reverse pattern uses default settings with keep average disabled",
                    table.Kind == TableKind.Normal && !table.KeepAvg && table.Offset == 0 && table.Effects == 0
                    && table.Meter == 4 && table.Hide == 0 && table.AutoPos == -1, "");
            }
            Check("reverse constant sample", SvReversePattern.TryFromOsu(chart, 200.25, 250, 997, out table, out error)
                && table.Rows.Count == 1 && table.Base == 1, error);
            Check("reverse empty interval rejected", !SvReversePattern.TryFromOsu(chart, 250, 250, 997, out table, out error)
                && table == null, error);
            Check("reverse over-limit interval rejected without truncating", !SvReversePattern.TryFromOsu(chart, 150, 400, 3,
                out table, out error) && table == null && error.Contains("上限"), error);
            CheckReverseProduction();
        }

        static void CheckReverseProduction()
        {
            string path = Path.Combine(Path.GetTempPath(), "reverse.osu");
            File.WriteAllText(path, ReverseSampleChart);
            var form = new MainForm();
            var c = new T297Ctx { Mf = form };
            try
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                form.SwitchView(MainForm.EditorView.Beatmap);
                bool loaded = form.LoadBeatmapFile(path);
                Check("reverse isolated production fixture opens", loaded, "");
                if (!loaded) return;
                const BindingFlags priv = BindingFlags.Instance | BindingFlags.NonPublic;
                c.Project = form.SvTrackProject;
                c.Doc = form.CurrentBeatmapDoc();
                c.Pv = (BeatmapPreview)Field(form, "_beatmapPreview", priv);
                c.Prod = form.PatternPainterForHost;
                c.Host = (SvTrackHost)Field(form, "_svTrackHost", priv);
                c.Undo = (BeatmapEditUndo)Field(form, "_beatmapEditUndo", priv);
                form.ClientSize = new Size(Ui.S(1600), Ui.S(850));
                c.Project.Current.Name = "逆向图案";
                c.Project.Current.Base = 9;
                c.Project.Current.Meter = 7;
                c.Project.Current.Effects = 1;

                const string barId = "reverse-detached", layerId = "reverse-layer";
                const double baseSpeed = 0.9123456789012;
                var layer = new SvLayerData(layerId, "Reverse layer", 0, true, SvRuleKind.Restore);
                var group = new SvMappingGroupData("reverse-group", "", "Detached group");
                var original = new SvBarData(barId, layerId, "unavailable-old-source", 120, 280)
                {
                    Detached = true, RuleOverride = SvRuleKind.KeepBase, MappingGroupId = group.Id, RemarkName = "alias",
                    Snapshot = new SvDetachedSnapshot(baseSpeed, new[] {
                        new SvSegmentData(0.12500012345, 2), new SvSegmentData(0.0000002, 6),
                        new SvSegmentData(0.87499967655, 4)
                    })
                };
                layer.Bars.Add(original);
                c.Doc.SvLayers = new List<SvLayerData> { layer };
                c.Doc.SvMappingGroups = new List<SvMappingGroupData> { group };
                form.RefreshSvTrackHost();
                Application.DoEvents();
                c.Project.Dirty = false;
                int initialUndo = c.Undo.Count(c.Project, c.Doc.Id);
                int initialSheets = c.Project.Sheets.Count;
                CompositeResult before = c.Pv.LastSvFinalResult;

                var duplicate = new SvLayerData(layerId, "Duplicate", 1, false, SvRuleKind.KeepBase);
                c.Doc.SvLayers.Add(duplicate);
                bool rejected = !form.TryReverseDetachedBar(c.Project, c.Doc, original);
                c.Doc.SvLayers.Remove(duplicate);
                Check("reverse rejected commit rolls back staged sheet and history", rejected
                    && c.Project.Sheets.Count == initialSheets && c.Undo.Count(c.Project, c.Doc.Id) == initialUndo
                    && !c.Project.Dirty && ReferenceEquals(T298BarInDoc(c.Doc, barId), original), "");

                bool selected;
                ContextMenuStrip menu = T301OpenMenu(c, barId, out selected);
                ToolStripMenuItem item = T299FindMenu(menu, "逆向并关联新图案");
                Check("reverse detached layer right-click routes to production", selected && item != null
                    && item.Enabled && T301ClickMenu(menu, item), "");
                SvBarData linked = T298BarInDoc(c.Doc, barId);
                Sheet linkedSheet = c.Project.FindSheetById(linked.SourceSheetId);
                Check("reverse relinks original bar with precise base, name and unchanged attributes", !linked.Detached
                    && linked.Snapshot == null && linked.LayerId == layerId && linked.StartMs == original.StartMs
                    && linked.EndMs == original.EndMs && linked.RuleOverride == original.RuleOverride
                    && linked.RemarkName == original.RemarkName && linked.Participates == original.Participates
                    && linked.MappingGroupId == "" && linkedSheet != null && linkedSheet.Name == "逆向图案 (2)"
                    && linkedSheet.Base == baseSpeed && !linkedSheet.KeepAvg, "");
                Check("reverse curve and keep-base tail match original", ReverseCurvesMatch(c.Project, c.Doc, original, linked)
                    && ReverseTailIs(before, 280, baseSpeed) && ReverseTailIs(c.Pv.LastSvFinalResult, 280, baseSpeed), "");
                Check("reverse relink is one beatmap edit", c.Project.Dirty && c.Project.Sheets.Count == initialSheets + 1
                    && c.Undo.Count(c.Project, c.Doc.Id) == initialUndo + 1, "");

                var switchSheet = typeof(MainForm).GetMethod("SwitchSheet", priv);
                form.SwitchView(MainForm.EditorView.Pattern);
                switchSheet.Invoke(form, new object[] { initialSheets });
                switchSheet.Invoke(form, new object[] { 0 });
                form.SwitchView(MainForm.EditorView.Beatmap);
                Check("reverse pattern survives opening and recapturing the editable table", linkedSheet != null
                    && ReverseCurvesMatch(c.Project, c.Doc, original, linked), "");

                string saved = Path.Combine(Path.GetTempPath(), "reverse.svproj");
                ProjectFile.Save(c.Project, saved);
                Doc reopened = ProjectFile.Load(saved);
                BeatmapDoc reopenedTarget = reopened.FindBeatmapById(c.Doc.Id);
                SvBarData reopenedBar = T298BarInDoc(reopenedTarget, barId);
                Check("reverse reload keeps exact base, short segments and linked identity", reopenedBar != null
                    && reopenedBar.SourceSheetId == linked.SourceSheetId
                    && reopened.FindSheetById(reopenedBar.SourceSheetId).Base == baseSpeed
                    && ReverseCurvesMatch(reopened, reopenedTarget, original, reopenedBar), "");

                bool undo = form.TryUndoBeatmapEdit();
                SvBarData detachedAgain = T298BarInDoc(c.Doc, barId);
                Check("reverse beatmap undo restores detached snapshot and group, retains reusable sheet",
                    undo && detachedAgain.Detached && detachedAgain.SourceSheetId == original.SourceSheetId
                    && detachedAgain.MappingGroupId == original.MappingGroupId && detachedAgain.Snapshot.BaseSpeed == baseSpeed
                    && ReverseCurvesMatch(c.Project, c.Doc, original, detachedAgain)
                    && c.Project.FindSheetById(linked.SourceSheetId) != null && c.Undo.Count(c.Project, c.Doc.Id) == initialUndo, "");

                var rows = (Dictionary<string, MappingManagerRow>)Field(form, "_mappingRows", priv);
                const string rowKey = "bar:" + barId;
                var rowActions = typeof(MappingManagerPanel).GetMethod("ActionsFor", BindingFlags.Static | BindingFlags.NonPublic);
                var detachedActions = (MappingRowAction[])rowActions.Invoke(null, new object[] { rows[rowKey] });
                Check("reverse mapping manager detached row offers a tail button",
                    detachedActions[detachedActions.Length - 1] == MappingRowAction.Reverse, "");
                typeof(MainForm).GetMethod("ExecuteMappingRowAction", priv).Invoke(form, new object[] { rowKey, MappingRowAction.Reverse });
                linked = T298BarInDoc(c.Doc, barId);
                var linkedActions = (MappingRowAction[])rowActions.Invoke(null, new object[] { rows[rowKey] });
                Check("reverse mapping manager action relinks once and removes button", !linked.Detached
                    && c.Project.FindSheetById(linked.SourceSheetId).Name == "逆向图案 (3)"
                    && Array.IndexOf(linkedActions, MappingRowAction.Reverse) < 0, "");

                int beforeSamples = c.Project.Sheets.Count;
                int beforeSampleUndo = c.Undo.Count(c.Project, c.Doc.Id);
                MethodInfo generate = typeof(MainForm).GetMethod("TryGenerateReversePattern", priv);
                bool osu = (bool)generate.Invoke(form, new object[] { false, 150.0, 250.0 });
                bool output = (bool)generate.Invoke(form, new object[] { true, 150.0, 250.0 });
                bool invalid = (bool)generate.Invoke(form, new object[] { true, 250.0, 250.0 });
                Check("reverse sample commands create only patterns, leave beatmap undo untouched", osu && output && !invalid
                    && c.Project.Sheets.Count == beforeSamples + 2 && c.Undo.Count(c.Project, c.Doc.Id) == beforeSampleUndo, "");
                if (osu && output)
                {
                    PatternFragmentSnapshot fromOsu = PatternSnapshot.Capture(c.Project.Sheets[beforeSamples]);
                    PatternFragmentSnapshot fromOutput = PatternSnapshot.Capture(c.Project.Sheets[beforeSamples + 1]);
                    Check("reverse output uses final layer result plus BPM-triggered 1x reset",
                        fromOsu.Segments[0].Sv == 2 && fromOutput.Segments[0].Sv == 4 && fromOutput.Segments[1].Sv == 1
                        && Math.Abs(fromOutput.BaseSpeed - (50.25 * 4 + 49.75) / 100) < 1e-12, "");
                }
            }
            finally { T297Cleanup(c); }
        }

        static bool ReverseTailIs(CompositeResult result, double time, double speed)
        {
            return result != null && System.Linq.Enumerable.Any(result.EffectiveEvents,
                item => item.TimeMs == time && item.Sv == speed && item.Kind == CompositeEventKind.KeepBaseSpeed);
        }

        static bool ReverseCurvesMatch(Doc project, BeatmapDoc target, SvBarData oldBar, SvBarData newBar)
        {
            SvBarCurveProjection before, after;
            string error;
            if (!SvBarCurveProjection.TryBuild(project, target, oldBar, out before, out error)
                || !SvBarCurveProjection.TryBuild(project, target, newBar, out after, out error)
                || before.BaseSpeed != after.BaseSpeed || before.Segments.Count != after.Segments.Count) return false;
            for (int i = 0; i < before.Segments.Count; i++)
            {
                SvBarCurveSegment a = before.Segments[i], b = after.Segments[i];
                if (a.Sv != b.Sv || Math.Abs(a.StartMs - b.StartMs) > 1e-12 || Math.Abs(a.EndMs - b.EndMs) > 1e-12)
                    return false;
            }
            return true;
        }
    }
}
