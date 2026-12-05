using System;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_107()
        {
            const string red = "-2.125,500,4,2,1,87,1,8";
            const string green = "150.75,-50,4,2,4,60,0,1";
            const string tap = "64,192,1000,5,4,2:3:4:55:custom.wav";
            const string hold = "192,192,1200,128,8,1600:2:3:4:55:custom.wav";
            string original = "osu file format v14\r\n[General]\r\nMode:3\r\n[Difficulty]\r\nCircleSize:4\r\n"
                + "[TimingPoints]\r\n" + red + "\n// original comment\n" + green + "\r\n[HitObjects]\n" + tap + "\n" + hold;
            string path = Path.Combine(Path.GetTempPath(), "shift.osu");
            File.WriteAllText(path, original);
            using (var form = new MainForm())
            {
                form.Show();
                form.SwitchView(MainForm.EditorView.Beatmap);
                var button = (Button)Field(form, "_shiftBeatmapButton", OaPrivate);
                Check("shift: disabled on an empty page", !button.Enabled, "");
                Check("shift: valid file enables action", form.LoadBeatmapFile(path) && button.Enabled, "");
                var preview = (BeatmapPreview)Field(form, "_beatmapPreview", OaPrivate);
                var project = form.SvTrackProject;
                var page = form.CurrentBeatmapDoc();
                var layer = page.SvLayers[0];
                string source = project.Current.Id;
                project.Current.Rows.Add(new NormalRow("0.25", "1.5"));
                var bar = new SvBarData("shift-bar", layer.Id, source, 201.125, 301.125) { RuleOverride = SvRuleKind.KeepBase, Participates = false };
                layer.Bars.Add(bar);
                var member = new SvBarData("shift-child", layer.Id, source, 410, 460) { RuleOverride = SvRuleKind.KeepBase };
                layer.Batches.Add(new SvBatchMappingData("shift-parent", "批量", source, "", 400, 500, true,
                    new[] { member }, new SvBatchSettings()));
                var c1 = new SvBarData("compound-1", layer.Id, source, 760, 780) { RuleOverride = SvRuleKind.KeepBase };
                var c2 = new SvBarData("compound-2", layer.Id, source, 790, 820) { RuleOverride = SvRuleKind.KeepBase };
                var gradient = new SvGradientSettings(1, SvGradientEdgeMode.Hold, SvGradientEdgeMode.Hold,
                    new[] { new SvGradientKey(0, source), new SvGradientKey(1, source) });
                layer.Batches.Add(new SvBatchMappingData("shift-compound", "复合", source, "", 750, 830, true,
                    new[] { c1, c2 }, new SvBatchSettings(), gradient));
                page.SvFilters.Add(new SvFilterData("shift-filter", 600.5, 720.75, new SvFilterSettings(1.25, 3, 4, 80, null, true)));
                page.Bookmarks = new[] { 777.0 };
                project.Dirty = false;
                string error;
                var before = preview.Chart;
                var originalOutput = ShiftTestExport(project, page, before);
                Check("shift: zero and empty selection leave the clean project untouched",
                    form.TryShiftBeatmap(before, 0m, true, true, out error)
                    && !form.TryShiftBeatmap(before, 10m, false, false, out error) && !project.Dirty, error);
                Check("shift: fractional notes and out-of-range mapping reject the entire change",
                    !form.TryShiftBeatmap(before, 0.25m, true, true, out error)
                    && !form.TryShiftBeatmap(before, -205m, true, true, out error)
                    && !form.TryShiftBeatmap(before, int.MaxValue, true, true, out error)
                    && !project.Dirty && preview.Chart == before && page.SvLayers[0] == layer && page.ChartText == original, error);
                Check("shift: timing only accepts fractional milliseconds", form.TryShiftBeatmap(before, -0.125m, true, false, out error), error);
                string shiftedTiming = original.Replace("-2.125,", "-2.25,").Replace("150.75,", "150.625,");
                Check("shift: source timing and mixed line endings, note samples and ordering preserved", page.ChartText == shiftedTiming, "");
                var moved = page.SvLayers[0];
                Check("shift: muted bars, parent, members and filter bounds follow timing; bookmarks stay fixed",
                    moved.Bars[0].StartMs == 201 && moved.Bars[0].EndMs == 301 && !moved.Bars[0].Participates
                    && moved.Batches[0].StartMs == 399.875 && moved.Batches[0].EndMs == 499.875
                    && moved.Batches[0].Members[0].StartMs == 409.875 && moved.Batches[0].Members[0].EndMs == 459.875
                    && page.SvFilters[0].StartMs == 600.375 && page.SvFilters[0].EndMs == 720.625 && page.Bookmarks[0] == 777, "");
                Check("shift: one undo restores timing, bars and filters together", form.TryUndoBeatmapEdit()
                    && page.ChartText == original && page.SvLayers[0].Bars[0].StartMs == 201.125 && page.SvFilters[0].StartMs == 600.5, "");
                string movedNotes = original.Replace(",1000,5", ",1075,5").Replace(",1200,128", ",1275,128").Replace("1600:2", "1675:2");
                Check("shift: note only moves tap, LN head and tail preserving lane and raw samples",
                    form.TryShiftBeatmap(preview.Chart, 75m, false, true, out error) && page.ChartText == movedNotes
                    && page.SvLayers[0].Batches[0].StartMs == 400 && page.SvFilters[0].StartMs == 600.5, error);
                Check("shift: negative note shift restores all source fields", form.TryShiftBeatmap(preview.Chart, -75m, false, true, out error)
                    && page.ChartText == original, error);

                // Drive the production button and the modal loop on this isolated test desktop.
                bool dialogSeen = false, invalidStayed = false;
                using (var timer = new Timer { Interval = 30 })
                {
                    timer.Tick += delegate
                    {
                        var dialog = Application.OpenForms.OfType<BeatmapShiftDialog>().FirstOrDefault();
                        if (dialog == null) return;
                        timer.Stop();
                        var field = dialog.Controls.OfType<TextBox>().Single();
                        dialogSeen = dialog.Owner == form && field.Font == Ui.UiFont && field.Height == InputStyle.BoxHeight
                            && dialog.Controls.OfType<CheckBox>().All(c => c.Checked);
                        field.Text = "invalid";
                        ((Button)dialog.AcceptButton).PerformClick();
                        invalidStayed = dialog.Visible && page.ChartText == original;
                        field.Text = "75";
                        ((Button)dialog.AcceptButton).PerformClick();
                        if (dialog.Visible) ((Button)dialog.CancelButton).PerformClick();
                    };
                    timer.Start();
                    button.PerformClick();
                }
                string both = movedNotes.Replace("-2.125,", "72.875,").Replace("150.75,", "225.75,");
                Check("shift: dialog validates input then commits both sections and mappings", dialogSeen && invalidStayed
                    && page.ChartText == both && preview.Chart.FirstTime == 1075 && preview.Chart.LastTime == 1675
                    && page.SvLayers[0].Bars[0].StartMs == 276.125 && page.SvFilters[0].StartMs == 675.5, page.ChartText);
                var finalOutput = ShiftTestExport(project, page, preview.Chart);
                Check("shift: final red, filtered green and generated mapping events translate together",
                    originalOutput.TimingPoints.Count > 5 && originalOutput.TimingPoints.Count == finalOutput.TimingPoints.Count
                    && originalOutput.TimingPoints.Zip(finalOutput.TimingPoints, (a, b) =>
                        Math.Abs(a.TimeExact + 75 - b.TimeExact) < 1e-7 && a.BeatLength == b.BeatLength
                        && a.Uninherited == b.Uninherited && a.SampleIndex == b.SampleIndex && a.Volume == b.Volume).All(same => same)
                    && page.SvLayers[0].Batches[1].Members[1].StartMs == 865, "");
                string saved = Path.Combine(Path.GetTempPath(), "shifted.svproj");
                ProjectFile.Save(project, saved);
                var reopened = ProjectFile.Load(saved).FindBeatmapById(page.Id);
                Check("shift: saved project preserves shifted chart, batch members and filter", reopened.ChartText == both
                    && reopened.SvLayers[0].Batches[0].Members[0].EndMs == 535 && reopened.SvFilters[0].EndMs == 795.75
                    && File.ReadAllText(path) == original, "");
                Check("shift: compound undo restores exact source and geometry", form.TryUndoBeatmapEdit()
                    && page.ChartText == original && preview.Chart.LastTime == 1600 && page.SvLayers[0].Batches[0].EndMs == 500, "");
                Check("shift: stale chart cannot overwrite changed target", !form.TryShiftBeatmap(before, 20, true, true, out error), error);
                // A later explicit refresh owns its section. Undo still restores the other section and mappings.
                foreach (bool refreshNotes in new[] { false, true })
                {
                    File.WriteAllText(path, original);
                    string donor = original.Replace("-2.125,", refreshNotes ? "28.5," : "18.5,").Replace("1000,5", "999,5");
                    bool ok = form.TryShiftBeatmap(preview.Chart, 75, true, true, out error);
                    File.WriteAllText(path, donor);
                    ok = ok && form.TryRefreshBeatmapSection(refreshNotes, out error) && form.TryUndoBeatmapEdit();
                    Check("shift: partial refresh survives combined undo, notes=" + refreshNotes, ok
                        && preview.Chart.HitObjects[0].Time == (refreshNotes ? 999 : 1000)
                        && preview.Chart.UninheritedPoints[0].TimeExact == 18.5
                        && page.SvLayers[0].Bars[0].StartMs == 201.125 && page.SvFilters[0].StartMs == 600.5, error);
                    File.WriteAllText(path, donor.Replace("999,5", "998,5").Replace("18.5,", "17.5,"));
                    Check("shift: refresh rebases pending redo, notes=" + refreshNotes,
                        form.TryRefreshBeatmapSection(refreshNotes, out error)
                        && T295C3ProcessCmdKey(form, Keys.Control | Keys.Shift | Keys.Z)
                        && preview.Chart.HitObjects[0].Time == (refreshNotes ? 998 : 1075)
                        && preview.Chart.UninheritedPoints[0].TimeExact == (refreshNotes ? 93.5 : 17.5)
                        && page.SvLayers[0].Bars[0].StartMs == 276.125, error);
                    Check("shift: redo keeps surviving parts undoable", form.TryUndoBeatmapEdit(), error);
                    File.WriteAllText(path, donor);
                    Check("shift: fixture restores donor section", form.TryRefreshBeatmapSection(refreshNotes, out error), error);
                }
            }
        }

        static OsuChart ShiftTestExport(Doc project, BeatmapDoc page, OsuChart chart)
        {
            CompositeResult events;
            SvGreenLineExportResult greens;
            string text, error;
            if (!SvCompositeAdapter.TryCompose(project, page, chart, out events, out error)
                || !OsuBeatmapExport.TryBuild(chart, events, null, out text, out greens, out error))
                throw new InvalidDataException(error);
            return OsuChart.Parse(text);
        }
    }
}
