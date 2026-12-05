using System;
using System.Drawing;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags SvRangePrivate = BindingFlags.Instance | BindingFlags.NonPublic;

        static void TestSvRangeTools()
        {
            string fixture = T310CreateFixture("ordinary");
            T297Ctx context = T310Context(fixture, T310ChartRed());
            if (context == null) { Check("S3 range gesture fixture", false, ""); return; }
            try
            {
                T303Refresh(context, 700);
                TestReverseRangeGestures(context);
                TestFilterRangeGestures(context);
                TestFilterSampleSelections(context.Mf);
            }
            finally { T298Cleanup(context, fixture); }
        }

        static object RangeInvoke(object target, string member, params object[] args)
        {
            return target.GetType().GetMethod(member, SvRangePrivate).Invoke(target, args);
        }

        static string RangeSelection(BeatmapPreview preview, bool filter)
        {
            return filter ? (string)typeof(BeatmapPreview).GetField("_selectedFilterRange", SvRangePrivate).GetValue(preview)
                : (string)typeof(BeatmapPreview).GetProperty("_selectedReverseRange", SvRangePrivate).GetValue(preview, null);
        }

        static Rectangle OutputRangeTestBody(BeatmapPreview preview)
        {
            return (Rectangle)RangeInvoke(preview, "OutputRangeBody");
        }

        static Point RangePoint(BeatmapPreview preview, Rectangle track, double time)
        {
            return new Point(track.Left + track.Width / 2, (int)Math.Round(preview.YOf(time)));
        }

        static bool RangeDrag(BeatmapPreview preview, Point down, Point up, bool exact)
        {
            bool handled = (bool)RangeInvoke(preview, "TrySvRangeDown", new MouseEventArgs(MouseButtons.Left, 1, down.X, down.Y, 0), exact);
            RangeInvoke(preview, "UpdateSvRangeDrag", up, exact, false);
            return handled && (bool)RangeInvoke(preview, "FinishSvRangeDrag", new MouseEventArgs(MouseButtons.Left, 1, up.X, up.Y, 0), exact);
        }

        static void TestReverseRangeGestures(T297Ctx context)
        {
            BeatmapPreview preview = context.Pv;
            context.Mf.SetMappingTool(SvMappingTool.Reverse);
            Rectangle output = OutputRangeTestBody(preview), osu = context.Prod.OsuReverseBody();
            Point down = RangePoint(preview, output, 1120), up = RangePoint(preview, output, 2000);
            Check("reverse gesture uses output and osu track bodies", output.Contains(down) && output.Contains(up) && !osu.IsEmpty, output + " / " + osu);
            if (!output.Contains(down) || !output.Contains(up) || osu.IsEmpty) return;
            bool created = RangeDrag(preview, down, up, true);
            string outputId = RangeSelection(preview, false);
            double start, end;
            Check("Shift reverse drag captures exact shared time", created && preview.TryGetReverseRange(outputId, out start, out end) &&
                start == preview.TimeAtY(down.Y) && end == preview.TimeAtY(up.Y), outputId);
            Point osuDown = new Point(osu.Left + osu.Width / 2, down.Y), osuUp = new Point(osu.Left + osu.Width / 2, up.Y);
            bool osuCreated = RangeDrag(preview, osuDown, osuUp, true);
            string osuId = RangeSelection(preview, false);
            Check("same interval permitted on distinct reverse source tracks", osuCreated && osuId.Length > 0 && osuId != outputId, osuId);

            Point overlap = RangePoint(preview, output, 2200);
            RangeDrag(preview, overlap, RangePoint(preview, output, 1700), true);
            Check("same-track reverse overlap leaves original intact", RangeSelection(preview, false).Length == 0 &&
                preview.TryGetReverseRange(outputId, out start, out end) && start == preview.TimeAtY(down.Y), "");

            context.Mf.SetMappingTool(SvMappingTool.SelectEdit);
            context.Mf.SetMappingTool(SvMappingTool.Reverse);
            var otherBeatmap = new BeatmapDoc("temporary other tab");
            preview.SetSvRangesForHost(otherBeatmap);
            bool otherHasRange = preview.TryGetReverseRange(outputId, out start, out end);
            preview.SetSvRangesForHost(context.Doc);
            Check("temporary reverse ranges survive tool switch and stay scoped to open beatmap", !otherHasRange &&
                preview.TryGetReverseRange(outputId, out start, out end), "");

            Point middle = RangePoint(preview, output, 1500);
            Point moved = new Point(osu.Left + osu.Width / 2, middle.Y - 20);
            bool movedOk = RangeDrag(preview, middle, moved, true);
            bool foundMoved = preview.TryGetReverseRange(outputId, out start, out end);
            double expectedStart = preview.TimeAtY(down.Y) + (preview.TimeAtY(moved.Y) - preview.TimeAtY(middle.Y));
            double expectedLength = preview.TimeAtY(up.Y) - preview.TimeAtY(down.Y);
            Check("reverse drag retains source track and length even with horizontal travel", movedOk && RangeSelection(preview, false) == outputId &&
                foundMoved && Math.Abs(start - expectedStart) < 1e-9 && Math.Abs(end - start - expectedLength) < 1e-9,
                "start=" + start + "/" + expectedStart + " length=" + (end - start) + "/" + expectedLength);

            RangeInvoke(context.Mf, "RunSvRangeHostAction", outputId, SvRangeAction.Time);
            var editor = context.Mf.ActiveMappingEditor as SvBarTimeDialog;
            Check("reverse precise-time editor stays modeless and topmost", editor != null && editor.Visible && !editor.Modal && editor.TopMost, "");
            if (editor != null)
            {
                editor.SetPreviewRange(1200.125, 2100.375);
                RangeInvoke(editor, "TryCommit", false);
                editor.SetPreviewRange(1250.25, 2200.5);
                editor.Close();
                Check("reverse precise-time Apply preserves fractions and Cancel discards the next draft",
                    preview.TryGetReverseRange(outputId, out start, out end) && start == 1200.125 && end == 2100.375, "");
            }

            var generate = preview.GenerateReverseRange;
            bool fromOutput = false;
            preview.GenerateReverseRange = delegate(bool outputTrack, double startMs, double endMs)
            { fromOutput = outputTrack; return false; };
            bool enter = (bool)RangeInvoke(preview, "HandleSvRangeKey", Keys.Enter);
            Check("Enter samples only the current reverse range and retains it after generation fails",
                enter && fromOutput && preview.TryGetReverseRange(outputId, out start, out end), "");
            preview.GenerateReverseRange = generate;
            int sheets = context.Project.Sheets.Count;
            enter = (bool)RangeInvoke(preview, "HandleSvRangeKey", Keys.Enter);
            Check("Enter generates one pattern and removes only the selected reverse range", enter &&
                context.Project.Sheets.Count == sheets + 1 && !preview.TryGetReverseRange(outputId, out start, out end) &&
                preview.TryGetReverseRange(osuId, out start, out end), "");
            preview.ForgetSvRangesForHost(context.Doc);
            preview.SetSvRangesForHost(context.Doc);
            Check("closing a beatmap discards its temporary reverse ranges", !preview.TryGetReverseRange(osuId, out start, out end), "");
        }

        static void TestFilterRangeGestures(T297Ctx context)
        {
            BeatmapPreview preview = context.Pv;
            context.Mf.SetMappingTool(SvMappingTool.Filter);
            T303Refresh(context, 400);
            Rectangle output = OutputRangeTestBody(preview);
            Point start = RangePoint(preview, output, 110), end = RangePoint(preview, output, 960);
            Check("filter hit area contains red and green timing positions", output.Contains(start) && output.Contains(end), output.ToString());
            if (!output.Contains(start) || !output.Contains(end)) return;
            var commit = preview.CommitFilterRange;
            double begin = 0, finish = 0;
            preview.CommitFilterRange = delegate(string id, double a, double b) { begin = a; finish = b; };
            RangeDrag(preview, start, end, false);
            Check("filter drag snaps to exact timing events instead of beat subdivisions", begin == 100.0004 && finish == 1000, begin + "/" + finish);
            RangeDrag(preview, start, end, true);
            Check("Shift bypasses filter timing markers", begin == preview.TimeAtY(start.Y) && finish == preview.TimeAtY(end.Y), begin + "/" + finish);
            preview.CommitFilterRange = commit;

            int undo = context.Undo.Count(context.Project, context.Doc.Id);
            bool dialogSeen = WithFilterDialog(delegate { RangeDrag(preview, start, end, false); }, dialog =>
            {
                SelectFilterSampleSet(dialog, "Drum");
                FilterSampleChoice(dialog, "样本索引", "Custom 1").Checked = true;
                ((Button)dialog.CancelButton).PerformClick();
            });
            Check("new filter settings cancellation is zero-write", dialogSeen && context.Doc.SvFilters.Count == 0 &&
                context.Undo.Count(context.Project, context.Doc.Id) == undo, "");

            bool inputStyle = false, invalidStayedOpen = false, defaultsInherit = false;
            string layout = "";
            dialogSeen = WithFilterDialog(delegate { RangeDrag(preview, start, end, false); }, dialog =>
            {
                TextBox[] boxes = dialog.Controls.OfType<TextBox>().OrderBy(box => box.TabIndex).ToArray();
                NumericUpDown number = FilterSampleIndexNumber(dialog);
                Panel frame = (Panel)number.Parent;
                inputStyle = boxes.Length == 2 && boxes.All(box => ReferenceEquals(box.Font, Ui.UiFont) &&
                    !box.AutoSize && box.BorderStyle == BorderStyle.FixedSingle && box.Height == InputStyle.BoxHeight) &&
                    ReferenceEquals(number.Font, Ui.UiFont) && !number.AutoSize && frame.BorderStyle == BorderStyle.FixedSingle &&
                    frame.Height == InputStyle.BoxHeight && frame.ClientRectangle.Contains(number.Bounds);
                defaultsInherit = FilterSampleSetList(dialog).SelectedItem.ToString() == "沿用原值" &&
                    FilterSampleChoice(dialog, "样本索引", "沿用原值").Checked && !number.Enabled;
                layout = "scale=" + Ui.Scale + " client=" + dialog.ClientSize + " frame=" + frame.Bounds +
                    " number=" + number.Bounds + " height=" + InputStyle.BoxHeight;
                boxes[0].Text = "0";
                ((Button)dialog.AcceptButton).PerformClick();
                invalidStayedOpen = dialog.Visible && dialog.DialogResult == DialogResult.None;
                boxes[0].Text = "2.5"; boxes[1].Text = "68";
                SelectFilterSampleSet(dialog, "Soft");
                FilterSampleChoice(dialog, "样本索引", "编号").Checked = true;
                number.Value = 7;
                dialog.Controls.OfType<Panel>().Single().Controls.OfType<RadioButton>().First(radio => radio.Text == "开启").Checked = true;
                ((Button)dialog.AcceptButton).PerformClick();
            });
            Check("filter settings use standard input dimensions and reject an invalid multiplier", dialogSeen && inputStyle && invalidStayedOpen, layout);
            Check("new filters default to independent sample inheritance with number disabled", dialogSeen && defaultsInherit, "");
            SvFilterData filter = context.Doc.SvFilters.FirstOrDefault();
            Check("filter confirm commits settings and snapped interval in one undo", filter != null && filter.StartMs == 100.0004 &&
                filter.EndMs == 1000 && filter.Settings.Multiplier == 2.5 && filter.Settings.SampleSet == 2 && filter.Settings.SampleIndex == 7 &&
                filter.Settings.Volume == 68 && filter.Settings.Kiai == true && filter.Settings.IncludeLnTail &&
                context.Undo.Count(context.Project, context.Doc.Id) == undo + 1, "");
            if (filter == null) return;

            var clipboard = new MappingMemoryClipboard();
            context.Mf.FilterClipboard = clipboard;
            bool copy = (bool)RangeInvoke(preview, "HandleSvRangeKey", Keys.Control | Keys.C);
            preview.SeekMappingTime(1450.125);
            bool paste = (bool)RangeInvoke(preview, "HandleSvRangeKey", Keys.Control | Keys.V);
            SvFilterData pasted = context.Doc.SvFilters.LastOrDefault();
            Check("filter clipboard pastes to the exact judge time with new ID and all settings", copy && paste && clipboard.Writes == 1 &&
                clipboard.Reads == 1 && pasted != null && pasted.Id != filter.Id && pasted.StartMs == 1450.125 &&
                pasted.EndMs == 1450.125 + (filter.EndMs - filter.StartMs) && pasted.Settings.Multiplier == 2.5 &&
                pasted.Settings.SampleSet == 2 && pasted.Settings.SampleIndex == 7 && pasted.Settings.Volume == 68 && pasted.Settings.Kiai == true, "");
            Check("filter paste undo removes only the pasted range", context.Mf.TryUndoBeatmapEdit() && context.Doc.SvFilters.Count == 1, "");
        }

        static GroupBox FilterSampleGroup(SvFilterSettingsDialog dialog, string group)
        {
            return dialog.Controls.OfType<GroupBox>().Single(box => box.Text == group);
        }

        static RadioButton FilterSampleChoice(SvFilterSettingsDialog dialog, string group, string text)
        {
            return FilterSampleGroup(dialog, group).Controls.OfType<RadioButton>().Single(option => option.Text == text);
        }

        static NumericUpDown FilterSampleIndexNumber(SvFilterSettingsDialog dialog)
        {
            return FilterSampleGroup(dialog, "样本索引").Controls.OfType<Panel>().Single().Controls.OfType<NumericUpDown>().Single();
        }

        static ListBox FilterSampleSetList(SvFilterSettingsDialog dialog)
        {
            return FilterSampleGroup(dialog, "样本组").Controls.OfType<ListBox>().Single();
        }

        static void SelectFilterSampleSet(SvFilterSettingsDialog dialog, string name)
        {
            ListBox list = FilterSampleSetList(dialog);
            list.SelectedItem = list.Items.Cast<object>().Single(item => item.ToString() == name);
        }

        static void TestFilterSampleSelections(Form owner)
        {
            int?[] groups = { null, 0, 1, 2, 3, null, 0 };
            string[] groupNames = { "沿用原值", "谱面默认", "Normal", "Soft", "Drum", "沿用原值", "谱面默认" };
            int?[] indices = { null, 0, 1, 2, 100, 327, int.MaxValue };
            string[] indexNames = { "沿用原值", "Default", "Custom 1", "编号", "编号", "编号", "编号" };
            for (int i = 0; i < indices.Length; i++)
            {
                int? group = groups[i], index = indices[i];
                var settings = new SvFilterSettings(1, group, index, null, null, true);
                using (var dialog = new SvFilterSettingsDialog(settings))
                {
                    DialogResult result = DialogResult.None;
                    bool initialState = false, restoresValue = false, editorFits = false;
                    string layout = "";
                    bool seen = WithFilterDialog(delegate { result = dialog.ShowDialog(owner); }, visible =>
                    {
                        NumericUpDown number = FilterSampleIndexNumber(visible);
                        ListBox sets = FilterSampleSetList(visible);
                        RadioButton original = FilterSampleChoice(visible, "样本索引", indexNames[i]);
                        bool numbered = index.GetValueOrDefault() >= 2;
                        initialState = sets.SelectedItem.ToString() == groupNames[i] && original.Checked &&
                            number.Enabled == numbered && number.Minimum == 2 && number.Maximum == Math.Max(100, index.GetValueOrDefault()) &&
                            number.Value == (numbered ? index.Value : 2);
                        FilterSampleChoice(visible, "样本索引", "编号").Checked = true;
                        decimal selected = number.Value;
                        number.UpButton();
                        decimal incremented = Math.Min(selected + 1, number.Maximum);
                        bool stepped = number.Value == incremented;
                        number.Value = selected;
                        FilterSampleChoice(visible, "样本索引", "Default").Checked = true;
                        bool disabled = !number.Enabled;
                        FilterSampleChoice(visible, "样本索引", "编号").Checked = true;
                        restoresValue = stepped && disabled && number.Enabled && number.Value == selected;
                        original.Checked = true;
                        TextBox edit = number.Controls.OfType<TextBox>().Single();
                        using (Graphics graphics = edit.CreateGraphics())
                        {
                            int ink = TextRenderer.MeasureText(graphics, edit.Text, edit.Font, Size.Empty, TextFormatFlags.NoPadding).Width;
                            editorFits = ink + Ui.S(4) <= edit.ClientSize.Width && number.Parent.ClientRectangle.Contains(number.Bounds) &&
                                sets.SelectionMode == SelectionMode.One && ReferenceEquals(sets.Font, Ui.UiFont) &&
                                sets.GetItemRectangle(sets.Items.Count - 1).Bottom <= sets.ClientSize.Height;
                            layout = "dpi=" + graphics.DpiX + " scale=" + Ui.Scale + " client=" + visible.ClientSize +
                                " list=" + sets.Size + " row=" + sets.ItemHeight + " number=" + number.Size +
                                " editor=" + edit.ClientSize + " text=" + ink;
                        }
                        ((Button)visible.AcceptButton).PerformClick();
                    });
                    Check("filter sample selections round-trip index " + (index.HasValue ? index.Value.ToString() : "inherit"),
                        seen && initialState && restoresValue && editorFits && result == DialogResult.OK && dialog.Settings != null &&
                        dialog.Settings.SampleSet == group && dialog.Settings.SampleIndex == index, layout);
                }
            }
        }

        static bool WithFilterDialog(Action show, Action<SvFilterSettingsDialog> interact)
        {
            bool seen = false;
            Exception error = null;
            using (var timer = new Timer { Interval = 20 })
            {
                timer.Tick += delegate
                {
                    var dialog = Application.OpenForms.OfType<SvFilterSettingsDialog>().FirstOrDefault();
                    if (dialog == null || !dialog.Visible) return;
                    timer.Stop();
                    seen = true;
                    try { interact(dialog); }
                    catch (Exception ex) { error = ex; }
                    finally { if (dialog.Visible) dialog.Close(); }
                };
                timer.Start();
                show();
            }
            if (error != null) throw error;
            return seen;
        }
    }
}
