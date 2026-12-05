using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static bool RedLineRowColor(Bitmap image, Rectangle row, Color color)
        {
            row.Intersect(new Rectangle(0, 0, image.Width, image.Height));
            for (int y = row.Top; y < row.Bottom; y++)
                for (int x = row.Left; x < Math.Min(row.Right, row.Left + Ui.S(35)); x++)
                    if (image.GetPixel(x, y).ToArgb() == color.ToArgb()) return true;
            return false;
        }

        static void RunSection_104()
        {
            Console.WriteLine("REDLINE_LAYOUT_DPI=" + Math.Round(Ui.Scale * 96));
            const string red = "-2.125,457.12345678901,7,2,13,87,1,18,extra";
            const string green = "123.75,-200,4,3,9,62,0,16";
            const string note = "64,192,1500,1,0,0:0:0:0:";
            string original = "osu file format v14\r\n[General]\r\nMode:3\r\n[Difficulty]\r\nCircleSize:4\r\n"
                + "[Metadata]\r\nTitle:Redline\r\nBeatmapID:87\r\n[TimingPoints]\r\n" + red
                + "\r\n// timing comment\r\n" + green + "\r\n[HitObjects]\r\n" + note + "\r\n";
            var empty = OsuChart.Parse("osu file format v14\n[General]\nMode:3\n[HitObjects]\n" + note);
            string interleaved = "[TimingPoints]\r\n" + green.Replace("123.75,", "-2.125,")
                + "\n// original order at one timestamp\r\n" + red + "\n[HitObjects]\r\n" + note;
            var mixed = OsuChart.Parse(interleaved);
            var sampleOnly = new RedLineEdit(mixed.UninheritedPoints[0], 0) { SampleIndex = 2 };
            Check("redlines: editing a sample in place preserves same-time green order, comments and line endings",
                OsuBeatmapExport.EditRedLines(mixed, new[] { sampleOnly }) == interleaved.Replace(",13,87,", ",2,87,"), "");
            var first = new RedLineEdit(null, -3.5);
            string newTiming = OsuBeatmapExport.EditRedLines(empty, new[] { first });
            var firstChart = OsuChart.Parse(newTiming);
            Check("redlines: add first point when the timing section is absent", firstChart.UninheritedPoints.Count == 1
                && firstChart.UninheritedPoints[0].TimeExact == -3.5 && newTiming.Contains(note), "");
            string noTiming = OsuBeatmapExport.EditRedLines(firstChart, new RedLineEdit[0]);
            Check("redlines: remove final point and preserve notes", OsuChart.Parse(noTiming).UninheritedPoints.Count == 0
                && noTiming.Contains(note), "");
            var roundoff = new RedLineEdit(OsuChart.Parse("[TimingPoints]\n0,333.3333333333333,4,0,0,100,1,0")
                .UninheritedPoints[0], 0);
            double beforeBeat = roundoff.BeatLength;
            string inputError;
            Check("redlines: readable 180 BPM and editing another field keeps exact duration", roundoff.DisplayBpm == "180"
                && roundoff.TrySet(roundoff.DisplayBpm, "0", "3", 0, "100", false, true, out inputError)
                && roundoff.BeatLength == beforeBeat, roundoff.DisplayBpm);
            Check("redlines: explicitly typed BPM retains more digits than the display", roundoff.TrySet("180.12345678901234",
                "0", "3", 0, "100", false, true, out inputError) && roundoff.BeatLength == 60000 / 180.12345678901234, "");
            using (var emptyPreview = new BeatmapPreview())
            {
                var blank = OsuChart.Parse("osu file format v14\n[General]\nMode:3\n[TimingPoints]\n0,500,4,0,0,100,1,0\n[HitObjects]\n");
                var late = OsuChart.Parse(blank.SourceText.Replace("0,500,", "90000,250,"));
                Check("redlines: refreshed reference beat and timeline include distant timing on an empty chart",
                    emptyPreview.SetChart(blank, true) && emptyPreview.ApplyRefreshedTimingChart(late, 240)
                    && emptyPreview.TimelineEndMs >= 90000 && (double)Field(emptyPreview, "_refBeat", BindingFlags.Instance | BindingFlags.NonPublic) == 250, "");
            }
            var unusual = new RedLineEdit(OsuChart.Parse("[TimingPoints]\n3600000,500,4,8,325,100,1,0")
                .UninheritedPoints[0], 0);
            Check("redlines: extended samples and long offsets are represented without clamping",
                unusual.TimingCells()[0] == "60:00:000" && unusual.TimingCells()[3] == "8:C325"
                && unusual.ToRow("3600000,500,4,8,325,100,1,0") == "3600000,500,4,8,325,100,1,0", "");
            string osu = Path.Combine(Path.GetTempPath(), "redlines.osu");
            File.WriteAllText(osu, original);
            const BindingFlags priv = BindingFlags.NonPublic | BindingFlags.Instance;
            using (var form = new MainForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                form.SwitchView(MainForm.EditorView.Beatmap);
                Check("redlines: import chart", form.LoadBeatmapFile(osu), osu);
                var preview = (BeatmapPreview)Field(form, "_beatmapPreview", priv);
                var doc = form.CurrentBeatmapDoc();
                string id = doc.Id;
                var source = preview.Chart;
                Func<int> clock = delegate { return preview.TimeAtJudgeLine; };
                var joined = OsuChart.Parse(original.Replace(red, red + "\r\n-2.125,250,4,8,325,100,1,0"));
                using (var sameTime = new RedLineEditorForm(joined, clock))
                {
                    sameTime.Show(form);
                    var entries = (ListView)Field(sameTime, "_list", priv);
                    var groups = (ListBox)Field(sameTime, "_samples", priv);
                    var volume = (TextBox)Field(sameTime, "_volume", priv);
                    Check("redlines: same-offset points remain separately selectable in file order", entries.Items.Count == 2
                        && entries.Items[0].SubItems[3].Text == "S:C13" && entries.Items[1].SubItems[3].Text == "8:C325"
                        && entries.Items[0].Text == entries.Items[1].Text, "");
                    Check("redlines: native initial row highlighted and header fills the client width",
                        entries.SelectedItems.Count == 1 && entries.SelectedItems[0] == entries.Items[1]
                        && entries.FocusedItem == entries.Items[1]
                        && Math.Abs(entries.Columns.Cast<ColumnHeader>().Sum(c => c.Width) - entries.ClientSize.Width) <= 2,
                        "selected=" + entries.SelectedItems.Count + " columns=" + entries.Columns.Cast<ColumnHeader>().Sum(c => c.Width)
                        + " client=" + entries.ClientSize.Width);
                    Check("redlines: five visible sample rows when a legacy value is present",
                        groups.Items.Count == 5 && groups.ClientSize.Height == 5 * groups.ItemHeight && groups.Bottom < volume.Top,
                        groups.ClientSize + " row=" + groups.ItemHeight);
                    entries.Items[0].Selected = true;
                    entries.Update();
                    using (var pixels = new Bitmap(entries.Width, entries.Height))
                    {
                        entries.DrawToBitmap(pixels, new Rectangle(Point.Empty, pixels.Size));
                        Rectangle firstRow = entries.GetItemRect(0), secondRow = entries.GetItemRect(1);
                        Check("redlines: native row painters retain dots, selected row and alternating field",
                            RedLineRowColor(pixels, firstRow, Color.FromArgb(237, 83, 87))
                            && RedLineRowColor(pixels, firstRow, Ui.SelectedBg)
                            && RedLineRowColor(pixels, secondRow, Ui.CardBg), firstRow + " " + secondRow);
                    }
                    entries.Items[1].Selected = true;
                    groups.SelectedIndex = 1;
                    groups.SelectedIndex = 4;
                    ((Button)sameTime.AcceptButton).PerformClick();
                    Check("redlines: preserved imported sample option restores original group and exact source",
                        sameTime.EditedText == joined.SourceText, "");
                }
                var imported = OsuChart.Parse(original.Replace(red,
                    red + "\r\n0,500,4,-2147483648,-2147483648,80,1,0"));
                using (var legacyEditor = new RedLineEditorForm(imported, delegate { return 1; }))
                {
                    legacyEditor.Show(form);
                    var groups = (ListBox)Field(legacyEditor, "_samples", priv);
                    var legacy = (RadioButton)Field(legacyEditor, "_legacy", priv);
                    var indices = (Panel)Field(legacyEditor, "_indices", priv);
                    var volume = (TextBox)Field(legacyEditor, "_volume", priv);
                    var list = (ListView)Field(legacyEditor, "_list", priv);
                    const string label = "原值 (-2147483648)";
                    int labelWidth = TextRenderer.MeasureText(label, Ui.UiFont, Size.Empty,
                        TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                    Check("redlines: widest legacy sample group and index stay visible without colliding",
                        groups.SelectedIndex == 4 && groups.Items[4].Equals(label) && groups.ClientSize.Width >= labelWidth
                        && legacy.Visible && legacy.Checked && legacy.Text == label && legacy.Width >= labelWidth + Ui.S(19)
                        && groups.Right < indices.Left && indices.Right < list.Left
                        && Math.Max(groups.Bottom, indices.Top + legacy.Bottom) < volume.Top,
                        "sample=" + groups.Bounds + " index=" + indices.Bounds + " text=" + labelWidth);
                    Size size = legacyEditor.ClientSize;
                    list.Items[0].Selected = true;
                    Check("redlines: returning to a normal sample removes the extra row without moving the fields",
                        legacyEditor.ClientSize == size && groups.Items.Count == 4 && !legacy.Visible, "");
                    ((Button)legacyEditor.AcceptButton).PerformClick();
                    Check("redlines: selecting between normal and legacy rows preserves source fields", legacyEditor.EditedText == imported.SourceText, "");
                }
                var manyText = original.Replace(red, string.Join("\r\n", Enumerable.Range(0, 80)
                    .Select(i => (i * 100) + ",500,4,2,1,80,1,0").ToArray()));
                using (var many = new RedLineEditorForm(OsuChart.Parse(manyText), delegate { return 7200; }))
                {
                    many.Show(form);
                    var entries = (ListView)Field(many, "_list", priv);
                    var visible = entries.GetItemRect(72);
                    int total = entries.Columns.Cast<ColumnHeader>().Sum(column => column.Width);
                    Check("redlines: long timing list opens at active point and header fits beside scrollbar",
                        entries.SelectedIndices.Count == 1 && entries.SelectedIndices[0] == 72
                        && visible.Top > 0 && visible.Bottom <= entries.ClientSize.Height
                        && Math.Abs(total - entries.ClientSize.Width) <= 2,
                        "columns=" + total + " client=" + entries.ClientSize + " row=" + visible);
                }
                string edited;
                using (var editor = new RedLineEditorForm(source, clock))
                {
                    editor.Show(form);
                    var bpm = (TextBox)Field(editor, "_bpm", priv);
                    var offset = (TextBox)Field(editor, "_offset", priv);
                    var list = (ListView)Field(editor, "_list", priv);
                    var volume = (TextBox)Field(editor, "_volume", priv);
                    var kiai = (CheckBox)Field(editor, "_kiai", priv);
                    var barline = (CheckBox)Field(editor, "_barline", priv);
                    var meter = (TextBox)Field(editor, "_meter", priv);
                    var sample = (ListBox)Field(editor, "_samples", priv);
                    var time = (Button)Field(editor, "_time", priv);
                    Check("redlines: field order and timing list geometry",
                        bpm.Top < offset.Top && offset.Top < meter.Top && meter.Top < sample.Top
                        && sample.Top < volume.Top && volume.Top < kiai.Top && kiai.Top < barline.Top
                        && time.Left >= offset.Right && time.Right < list.Left, "");
                    Check("redlines: input style and source field values", bpm.Font == Ui.UiFont
                        && bpm.Height == InputStyle.BoxHeight && !bpm.AutoSize && bpm.BorderStyle == BorderStyle.FixedSingle
                        && offset.Text == "-2.125" && meter.Text == "7" && volume.Text == "87"
                        && sample.SelectedIndex == 2 && !kiai.Checked && barline.Checked, "");
                    var numbered = (RadioButton)Field(editor, "_numbered", priv);
                    var number = (NumericUpDown)Field(editor, "_number", priv);
                    var numberFrame = (Panel)Field(editor, "_numberFrame", priv);
                    var indices = (Panel)Field(editor, "_indices", priv);
                    var custom1 = (RadioButton)Field(editor, "_custom1", priv);
                    var defaultIndex = (RadioButton)Field(editor, "_default", priv);
                    Check("redlines: six timing columns, formatted first point and visible samples",
                        list.Columns.Cast<ColumnHeader>().Select(h => h.Text).SequenceEqual(new[] { "Offset", "BPM", "Meter", "Sample", "Vol.", "Ki" })
                        && list.Items[0].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(cell => cell.Text).SequenceEqual(
                            new[] { "-00:00:003", "131.256", "7/4", "S:C13", "87%", "" })
                        && sample.Items.Cast<string>().SequenceEqual(new[] { "Default", "Normal", "Soft", "Drum" })
                        && numbered.Checked && number.Value == 13 && number.Minimum == 2, list.Items[0].SubItems[1].Text);
                    Check("redlines: four visible sample rows and a compact unlabeled numeric radio",
                        sample.ClientSize.Height == 4 * sample.ItemHeight && numbered.Text.Length == 0
                        && numberFrame.Left - numbered.Right == Ui.S(20) - Ui.S(14)
                        && numberFrame.Height == InputStyle.BoxHeight && number.Font == Ui.UiFont,
                        sample.ClientSize + " row=" + sample.ItemHeight + " spinner=" + numberFrame.Bounds);
                    int sampleBottom = Math.Max(sample.Bottom, indices.Top + numberFrame.Bottom);
                    Check("redlines: compact window keeps timing columns wide and fields close to sample rows",
                        editor.ClientSize.Width >= Ui.S(730) && editor.ClientSize.Width <= Ui.S(750) && editor.ClientSize.Height <= Ui.S(360)
                        && list.Width >= Ui.S(410) && list.Left - indices.Right <= Ui.S(9) && indices.Left - sample.Right <= Ui.S(9)
                        && volume.Top - sampleBottom >= Ui.S(7) && volume.Top - sampleBottom <= Ui.S(12)
                        && list.Columns[5].Width >= Ui.S(20),
                        editor.ClientSize + " timing=" + list.Bounds + " sample=" + sample.Bounds + " index=" + indices.Bounds
                        + " sample-to-volume=" + (volume.Top - sampleBottom));
                    bpm.Text = "Infinity";
                    ((Button)editor.AcceptButton).PerformClick();
                    Check("redlines: invalid BPM keeps editor open", editor.EditedText == null
                        && editor.DialogResult == DialogResult.None && editor.Visible, "");
                    bpm.Text = new RedLineEdit(source.UninheritedPoints[0], 0).DisplayBpm;
                    volume.Text = "101";
                    ((Button)editor.AcceptButton).PerformClick();
                    Check("redlines: invalid volume rejected", editor.EditedText == null, "");
                    volume.Text = "74";
                    kiai.Checked = true;
                    barline.Checked = false;
                    preview.SeekMappingTime(817);
                    custom1.Checked = true;
                    Check("redlines: Custom 1 sample display and Kiai star update immediately",
                        list.Items[0].SubItems[3].Text == "S:C1" && list.Items[0].SubItems[5].Text == "☆" && !number.Enabled, "");
                    time.PerformClick();
                    Check("redlines: current time reads chart clock", offset.Text == "817" && clock() == 817, offset.Text);
                    offset.Text = "123.75";
                    editor.Controls.OfType<Button>().Single(b => b.Text == "新增").PerformClick();
                    bpm.Text = "240";
                    offset.Text = "3200.5";
                    meter.Text = "3";
                    sample.SelectedIndex = 3;
                    defaultIndex.Checked = true;
                    Check("redlines: default sample index maps to zero", list.SelectedItems.Count == 1
                        && list.SelectedItems[0].SubItems[3].Text == "D:D", "");
                    numbered.Checked = true;
                    number.Value = 402;
                    editor.Controls.OfType<Button>().Single(b => b.Text == "新增").PerformClick();
                    editor.Controls.OfType<Button>().Single(b => b.Text == "删除").PerformClick();
                    Application.DoEvents();
                    Check("redlines: sorted offsets across measures keep the assigned sample indices", list.Items.Count == 2
                        && list.Items[0].SubItems[0].Text == "00:00:123" && list.Items[0].SubItems[3].Text == "S:C1"
                        && list.Items[1].SubItems[0].Text == "00:03:200" && list.Items[1].SubItems[3].Text == "D:C402", "");
                    list.Items[1].Selected = true;
                    Check("redlines: selecting a row restores its group and indexed radio", sample.SelectedIndex == 3
                        && numbered.Checked && number.Value == 402, "");
                    ((Button)editor.AcceptButton).PerformClick();
                    edited = editor.EditedText;
                    Check("redlines: add, select, delete and accept", editor.DialogResult == DialogResult.OK
                        && edited != null && OsuChart.Parse(edited).UninheritedPoints.Count == 2, "");
                }
                const string changed = "123.75,457.12345678901,7,2,1,74,1,27,extra";
                Check("redlines: beat precision, sample index, unknown flags and extra columns survive",
                    edited.Contains(changed) && edited.Contains("3200.5,250,3,3,402,100,1,0"), edited);
                Check("redlines: red precedes exact-time green and other sections survive",
                    edited.IndexOf(changed, StringComparison.Ordinal) < edited.IndexOf(green, StringComparison.Ordinal)
                    && edited.Contains(green) && edited.Contains(note) && edited.Contains("// timing comment")
                    && edited.Contains("BeatmapID:87"), "");
                string error;
                Check("redlines: commit to embedded active chart", form.TryCommitChartEdit(source, edited, true, out error)
                    && doc.ChartText == edited && preview.Chart.SourceText == edited && doc.Id == id, error);
                using (var cancel = new RedLineEditorForm(preview.Chart, clock))
                {
                    cancel.Show(form);
                    ((TextBox)Field(cancel, "_bpm", priv)).Text = "125";
                    ((RadioButton)Field(cancel, "_default", priv)).Checked = true;
                    ((Button)cancel.CancelButton).PerformClick();
                    Check("redlines: cancel preserves project and stored chart", cancel.EditedText == null
                        && cancel.DialogResult == DialogResult.Cancel && doc.ChartText == edited, "");
                }
                string projectPath = Path.Combine(Path.GetTempPath(), "redlines.svproj");
                ProjectFile.Save(form.SvTrackProject, projectPath);
                var reopened = ProjectFile.Load(projectPath).FindBeatmapById(id);
                Check("redlines: project reopens with unchanged page id and full chart",
                    reopened != null && reopened.ChartText == edited, projectPath);
                string path, backup;
                int skipped;
                bool exported = form.TryExportCurrentBeatmap(false, delegate { return "Edited"; },
                    null, null, out path, out backup, out skipped, out error);
                Check("redlines: new difficulty exports both redlines with exact metadata",
                    exported && File.ReadAllText(path).Contains(changed)
                    && OsuChart.Load(path).UninheritedPoints[1].SampleIndex == 402, error);
                CheckFinalTimingPreview(form, doc);
                Check("redlines: undo restores exact chart and persistent identity",
                    form.TryUndoBeatmapEdit() && preview.Chart.SourceText == original && doc.Id == id, "");
                bool stale = form.TryCommitChartEdit(source, edited, true, out error);
                Check("redlines: stale editor cannot update a replaced preview", !stale, error);

                bool reapplied = form.TryCommitChartEdit(preview.Chart, edited, true, out error);
                string newNote = note.Replace("1500", "2100");
                File.WriteAllText(osu, original.Replace(note, newNote));
                bool refreshed = form.TryRefreshBeatmapSection(true, out error);
                Check("redlines: undo after note refresh preserves new notes and original timing",
                    reapplied && refreshed && form.TryUndoBeatmapEdit() && preview.Chart.SourceText.Contains(newNote)
                    && preview.Chart.SourceText.Contains(red), error);
                string current = preview.Chart.SourceText;
                bool noteEdit = form.TryCommitBeatmapNotes(preview.Chart, current.Replace(newNote, note), out error);
                var currentChart = preview.Chart;
                var draft = new RedLineEdit(currentChart.UninheritedPoints[0], 0) { Offset = 290 };
                bool timingEdit = form.TryCommitChartEdit(currentChart,
                    OsuBeatmapExport.EditRedLines(currentChart, new[] { draft }), true, out error);
                File.WriteAllText(osu, original.Replace(red, "650,400,4,0,0,100,1,0"));
                refreshed = form.TryRefreshBeatmapSection(false, out error);
                Check("redlines: timing refresh drops stale timing undo and rebases Note undo",
                    noteEdit && timingEdit && refreshed && form.TryUndoBeatmapEdit()
                    && preview.Chart.UninheritedPoints[0].Time == 650 && preview.Chart.SourceText.Contains(newNote)
                    && !form.TryUndoBeatmapEdit(), error);
                form.SvTrackProject.Dirty = false;
            }
        }

        static void CheckFinalTimingPreview(MainForm form, BeatmapDoc doc)
        {
            var oldLayers = doc.SvLayers;
            var oldFilters = doc.SvFilters;
            var disabled = new SvLayerData("disabled", "disabled", 0, true, SvRuleKind.Restore);
            disabled.Bars.Add(new SvBarData("disabled-bar", disabled.Id, "missing", 600, 800) { Participates = false });
            doc.SvLayers = new List<SvLayerData> { disabled };
            doc.SvFilters = new List<SvFilterData>
            {
                new SvFilterData("preview-filter", 123.75, 500.1234, new SvFilterSettings(2, 1, 9, 37, true, true))
            };
            try
            {
                string destination, backup, error;
                int skipped;
                bool exported = form.TryExportCurrentBeatmap(false, delegate { return "Timing preview check"; },
                    null, null, out destination, out backup, out skipped, out error);
                Check("timing preview: production export with same-time red and filtered green succeeds", exported, error);
                if (!exported) return;
                var expected = OsuChart.Load(destination).TimingPoints;
                var layers = doc.SvLayers;
                var filters = doc.SvFilters;
                string chartText = doc.ChartText;
                bool dirty = form.SvTrackProject.Dirty;
                var files = Directory.GetFiles(Path.GetDirectoryName(destination)).OrderBy(path => path).ToArray();
                bool shown = false;
                Exception failed = null;
                using (var timer = new Timer { Interval = 20 })
                {
                    timer.Tick += delegate
                    {
                        var preview = Application.OpenForms.OfType<TimingPreviewForm>().FirstOrDefault();
                        if (preview == null || !preview.Visible) return;
                        timer.Stop();
                        shown = true;
                        try
                        {
                            var list = preview.Controls.OfType<RedLineTimingList>().Single();
                            Check("timing preview: virtual read-only list shares the six columns",
                                preview.Owner == form && list.VirtualMode && !list.LabelEdit
                                && list.Columns.Cast<ColumnHeader>().Select(h => h.Text).SequenceEqual(
                                    new[] { "Offset", "BPM / SV", "Meter", "Sample", "Vol.", "Ki" }),
                                preview.Text);
                            var actual = Enumerable.Range(0, list.VirtualListSize).Select(i => (OsuTimingPoint)list.Items[i].Tag).ToArray();
                            Check("timing preview: exact row order and all fields match reloaded final export",
                                actual.Select(TimingPreviewFields).SequenceEqual(expected.Select(TimingPreviewFields)),
                                "preview=" + actual.Length + " export=" + expected.Count);
                            Check("timing preview: fractional same-time red precedes styled filtered multiplier and disabled bar adds no timing",
                                actual.Length >= 3 && actual[0].Uninherited && !actual[1].Uninherited
                                && actual[0].TimeExact == 123.75 && actual[1].TimeExact == 123.75
                                && actual[2].TimeExact == 500.1234 && actual.All(point => point.TimeExact != 600 && point.TimeExact != 800)
                                && list.Items[1].ToolTipText == "123.75 ms"
                                && list.Items[1].SubItems.Cast<ListViewItem.ListViewSubItem>().Select(cell => cell.Text).SequenceEqual(
                                    new[] { "00:00:123", "1.000×", "4/4", "N:C9", "37%", "☆" }),
                                string.Join(" ", actual.Select(TimingPreviewFields)));
                            using (var pixels = new Bitmap(list.Width, list.Height))
                            {
                                list.DrawToBitmap(pixels, new Rectangle(Point.Empty, pixels.Size));
                                Check("timing preview: red and green rows use their corresponding marker colors",
                                    RedLineRowColor(pixels, list.GetItemRect(0), Color.FromArgb(237, 83, 87))
                                    && RedLineRowColor(pixels, list.GetItemRect(1), Ui.Good), list.ClientSize.ToString());
                            }
                            ((Button)preview.AcceptButton).PerformClick();
                        }
                        catch (Exception ex) { failed = ex; }
                        finally { if (preview.Visible) preview.Close(); }
                    };
                    timer.Start();
                    var button = (Button)Field(form, "_previewTimingButton", BindingFlags.Instance | BindingFlags.NonPublic);
                    button.PerformClick();
                }
                if (failed != null) throw failed;
                Check("timing preview: opened and closed without changing the project or writing files",
                    shown && form.SvTrackProject.Dirty == dirty && chartText == doc.ChartText
                    && ReferenceEquals(layers, doc.SvLayers) && ReferenceEquals(filters, doc.SvFilters)
                    && Directory.GetFiles(Path.GetDirectoryName(destination)).OrderBy(path => path).SequenceEqual(files), "");
            }
            finally
            {
                doc.SvLayers = oldLayers;
                doc.SvFilters = oldFilters;
            }
        }

        static string TimingPreviewFields(OsuTimingPoint point)
        {
            return string.Join(",", RedLineEdit.Number(point.TimeExact), RedLineEdit.Number(point.BeatLength),
                point.Meter.ToString(), point.SampleSet.ToString(), point.SampleIndex.ToString(), point.Volume.ToString(),
                point.Uninherited.ToString(), point.Effects.ToString());
        }
    }
}
