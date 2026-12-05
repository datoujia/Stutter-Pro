using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        const BindingFlags GradientPrivate = BindingFlags.Instance | BindingFlags.NonPublic;

        static void RunSection_105()
        {
            Console.WriteLine("---- 105. 复合映射关键 SV 行内编辑与排序 ----");
            var options = new SvBatchSettings { UseMillisecondPeriod = true, HeadPeriodMs = 100 };
            string fixture = T310CreateFixture("ordinary");
            T297Ctx c = fixture == null ? null : T310Context(fixture, T310ChartRed());
            if (c == null) { Check("compound gradient host", false, ""); T298Cleanup(c, fixture); return; }
            try
            {
                SvGradientSettings draft = CheckGradientDraft(c, options);
                if (draft == null) return;
                CheckGradientTransaction(c, options, draft);
            }
            finally
            {
                var opened = DialogKeyField<BatchMappingSettingsForm>(c.Mf, "_generatedSettings");
                if (opened != null) opened.Close();
                T298Cleanup(c, fixture);
            }
        }

        static SvGradientSettings CheckGradientDraft(T297Ctx c, SvBatchSettings options)
        {
            using (var form = new BatchMappingSettingsForm(c.Pv.Chart, c.Project, true, "", "关键 SV",
                1600, 2000, options, false))
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                form.RefreshPreviewNow();
                Application.DoEvents();
                var table = DialogKeyField<DataGridView>(form, "_keyTable");
                var picker = DialogKeyField<ComboBox>(form, "_keyPattern");
                var index = DialogKeyField<TextBox>(form, "_keyIndex");
                var ok = DialogKeyField<Button>(form, "_ok");
                Check("new gradient has exactly one editable empty row", table.Rows.Count == 1 && GradientEmptyRow(table)
                    && !ok.Enabled, "");

                GradientCellClick(table, 0, 0);
                string right = c.Project.Sheets[1].Name;
                picker.Text = c.Project.Sheets[0].Name;
                Check("Tab accepts the pattern and moves to the member cell in the same row",
                    DispatchSettingsKey(form, Keys.Tab) && index.Focused && table.CurrentCell == table.Rows[0].Cells[1], "");
                Check("Shift+Tab returns to the pattern editor with the current value selected",
                    DispatchSettingsKey(form, Keys.Shift | Keys.Tab) && picker.Focused
                    && picker.SelectionLength == picker.Text.Length && table.CurrentCell == table.Rows[0].Cells[0], "");
                picker.Text = right.Substring(right.Length - 3);
                typeof(ComboBox).GetMethod("OnDropDown", GradientPrivate).Invoke(picker, new object[] { EventArgs.Empty });
                Rectangle patternRect = table.GetCellDisplayRectangle(0, 0, true);
                Check("pattern editor is in the cell and filters by a name substring", picker.Visible && picker.Focused
                    && picker.Left == table.Left + patternRect.Left && picker.Width == patternRect.Width
                    && ReferenceEquals(picker.Font, InputStyle.BoxFont) && picker.Items.Count == 1
                    && picker.Items[0].ToString() == right, picker.Text);
                if (picker.Items.Count == 1) picker.SelectedIndex = 0;
                typeof(ComboBox).GetMethod("OnSelectionChangeCommitted", GradientPrivate)
                    .Invoke(picker, new object[] { EventArgs.Empty });
                Check("choosing a pattern fills its own row and adds a fresh last row", table.Rows.Count == 2
                    && GradientEmptyRow(table) && Convert.ToString(table.Rows[0].Cells[0].Value) == right
                    && !picker.Visible && !ok.Enabled, "");

                GradientCellClick(table, 0, 1);
                Check("member number editor occupies its own cell with the shared input font", index.Visible && index.Focused
                    && index.Left == table.Left + table.GetCellDisplayRectangle(1, 0, true).Left
                    && ReferenceEquals(index.Font, InputStyle.BoxFont) && !index.AutoSize, "");
                index.Text = "4";
                DispatchSettingsKey(form, Keys.Enter);
                GradientEnterCell(form, table, 1, 1, "1");
                GradientEnterCell(form, table, 1, 0, c.Project.Sheets[0].Name);
                Check("direct row editing preserves entry order and enables a valid gradient", ok.Enabled && GradientEmptyRow(table)
                    && GradientOrder(form.CurrentGradient, 3, 0), "");
                Check("gradient output is chronological while the table is unsorted", form.GradientMembers != null
                    && form.GradientMembers.Select(member => member.Pattern.Segments[0].Sv)
                        .Zip(new[] { 2.0, 2.0 + 1.0 / 3.0, 2.0 + 2.0 / 3.0, 3.0 }, (actual, expected) => Math.Abs(actual - expected))
                        .All(error => error < 1e-10), "");

                GradientCellClick(table, 0, 1);
                Check("reopening the inline editor selects the current value", index.SelectionLength == index.TextLength, "");
                index.Text = "2";
                DispatchSettingsKey(form, Keys.Escape);
                Check("inline Escape discards that cell edit and leaves the window open", form.Visible
                    && !index.Visible && GradientOrder(form.CurrentGradient, 3, 0), "");
                int originalHeight = table.Height;
                table.Height = table.ColumnHeadersHeight + table.RowTemplate.Height * 2 + 1;
                GradientCellClick(table, 0, 1);
                index.Text = "2";
                table.FirstDisplayedScrollingRowIndex = 1;
                Check("scrolling past an active row clears the editor without losing table focus",
                    !index.Visible && table.Focused && GradientOrder(form.CurrentGradient, 3, 0), "");
                table.Height = originalHeight;
                table.FirstDisplayedScrollingRowIndex = 0;
                GradientEnterCell(form, table, 0, 1, "1");
                Check("duplicate member number blocks submit with a useful diagnostic", !ok.Enabled
                    && DialogKeyField<Label>(form, "_hint").Text.Contains("重复"), "");
                GradientEnterCell(form, table, 0, 1, "999");
                Check("out-of-range member is identified in the corresponding row", !ok.Enabled
                    && Convert.ToString(table.Rows[0].Cells[2].Value).Contains("超出"), "");
                GradientEnterCell(form, table, 0, 1, "1.5");
                Check("non-integer input cannot submit", !ok.Enabled && form.CurrentGradient == null, "");
                GradientEnterCell(form, table, 0, 1, "4");
                GradientEnterCell(form, table, 0, 0, "不存在的源图案");
                Check("unrecognized pattern input cannot submit", !ok.Enabled && form.CurrentGradient == null, "");
                GradientCellClick(table, 0, 0);
                picker.Text = right;
                table.Focus();
                Check("leaving an edited pattern cell commits valid text in place", ok.Enabled
                    && GradientOrder(form.CurrentGradient, 3, 0), "");

                double located = -1;
                form.LocateRequested += time => located = time;
                var timeCell = new DataGridViewCellMouseEventArgs(2, 0, 2, 4, new MouseEventArgs(MouseButtons.Left, 2, 2, 4, 0));
                typeof(DataGridView).GetMethod("OnCellMouseDoubleClick", GradientPrivate).Invoke(table, new object[] { timeCell });
                Check("double-clicking the first time of an unsorted key locates its actual member", located == 1900, "");
                var pick = DialogKeyField<Button>(form, "_pickKey");
                table.CurrentCell = table.Rows[0].Cells[1];
                pick.PerformClick();
                table.CurrentCell = table.Rows[1].Cells[1];
                form.PickGradientMember(2);
                Check("preview picking fills the row from which selection started", GradientOrder(form.CurrentGradient, 2, 0)
                    && form.PickedGradientMember == 2 && !form.PickingGradientMember, "");
                var slider = DialogKeyField<TrackBar>(form, "_keySlider");
                slider.Value = 4;
                form.RefreshPreviewNow();
                Check("the slider sets the selected row in place", GradientOrder(form.CurrentGradient, 3, 0), "");

                GradientEnterCell(form, table, 2, 1, "2");
                GradientEnterCell(form, table, 2, 0, right);
                Check("a third row can be entered beginning with its member number", GradientOrder(form.CurrentGradient, 3, 0, 1)
                    && GradientEmptyRow(table), "");
                var delete = new DataGridViewCellEventArgs(3, 2);
                typeof(DataGridView).GetMethod("OnCellContentClick", GradientPrivate).Invoke(table, new object[] { delete });
                Check("deleting an intermediate key leaves the other row order and blank tail intact",
                    GradientOrder(form.CurrentGradient, 3, 0) && table.Rows.Count == 3 && GradientEmptyRow(table), "");
                form.SetPreviewRange(1600, 1800);
                Check("shrinking the range retains the invalid row for correction", !ok.Enabled
                    && Convert.ToString(table.Rows[0].Cells[1].Value) == "4" && GradientEmptyRow(table), "");
                form.SetPreviewRange(1600, 2000);
                Check("expanding again restores validity without sorting", GradientOrder(form.CurrentGradient, 3, 0), "");
                return form.CurrentGradient;
            }
        }

        static void CheckGradientTransaction(T297Ctx c, SvBatchSettings options, SvGradientSettings draft)
        {
            const string layer = "t310-layer";
            const string name = "关键 SV 行序";
            SvBatchGenerationResult generated;
            string id = "", error;
            var session = NewMappingSession(c);
            bool saved = SvBatchGenerator.TryGenerate(c.Pv.Chart, 1600, 2000, options, out generated, out error)
                && session.SaveCompound("", layer, name, generated, draft, out id, out error) && session.TryCommit(out error);
            Check("production compound session commits the unsorted recipe", saved, error);
            if (!saved) return;
            var original = c.Doc.SvLayers[0].Batches.Single(batch => batch.Id == id);
            Check("committed parent keeps its chronological source and its entered key order", GradientOrder(original.Gradient, 3, 0)
                && original.SourceSheetId == c.Project.Sheets[0].Id && original.Members.All(member => member.SourceSheetId == original.SourceSheetId), "");

            string path = Path.Combine(Path.GetTempPath(), "gradient-order.svproj");
            ProjectFile.Save(c.Project, path);
            SvBatchMappingData reopened = ProjectFile.Load(path).FindBeatmapById(c.Doc.Id).SvLayers[0].Batches.Single(batch => batch.Id == id);
            var duplicate = c.Doc.CloneForTabCopy("关键 SV 副本");
            Check("project reopen and chart duplication preserve the unsorted key recipe", SvGradientSettings.Same(reopened.Gradient, draft)
                && SvGradientSettings.Same(duplicate.SvLayers[0].Batches.Single().Gradient, draft), "");

            var clipboard = new MappingMemoryClipboard();
            c.Mf.MappingClipboard = clipboard;
            c.Mf.SetSelectedMappings(new[] { id });
            c.Pv.SeekMappingTime(2100);
            bool pasted = c.Mf.TryCopySelectedMappings(out error) && c.Mf.TryPasteMappings(out error);
            Check("production copy and paste preserve the key recipe order", pasted
                && c.Doc.SvLayers[0].Batches.Any(batch => batch.Id != id && SvGradientSettings.Same(batch.Gradient, draft)), error);
            if (pasted) c.Mf.TryUndoBeatmapEdit();

            int before = c.Undo.Count(c.Project, c.Doc.Id);
            BatchMappingSettingsForm form = OpenGradientEdit(c, original);
            if (form == null) { Check("production compound edit opens", false, ""); return; }
            using (form)
            {
                Check("production edit initializes the same unsorted table with an empty last row", GradientOrder(form.CurrentGradient, 3, 0)
                    && GradientEmptyRow(DialogKeyField<DataGridView>(form, "_keyTable")), "");
                DialogKeyField<Button>(form, "_sortKeys").PerformClick();
                Check("clicking the sort button sorts ascending and leaves the placeholder last", GradientOrder(form.CurrentGradient, 0, 3)
                    && GradientEmptyRow(DialogKeyField<DataGridView>(form, "_keyTable")), "");
                DispatchSettingsKey(form, Keys.Escape);
                Check("canceling a sorted draft makes no model or undo write", !c.Mf.HasGeneratedSettings
                    && c.Undo.Count(c.Project, c.Doc.Id) == before
                    && GradientOrder(c.Doc.SvLayers[0].Batches.Single().Gradient, 3, 0), "");
            }

            using (form = OpenGradientEdit(c, c.Doc.SvLayers[0].Batches.Single()))
            {
                if (form == null) { Check("production compound edit reopens", false, ""); return; }
                DialogKeyField<Button>(form, "_sortKeys").PerformClick();
                DialogKeyField<Button>(form, "_ok").PerformClick();
                Check("confirming a sort is one actual compound edit", form.Result != null
                    && c.Undo.Count(c.Project, c.Doc.Id) == before + 1
                    && GradientOrder(c.Doc.SvLayers[0].Batches.Single().Gradient, 0, 3), "");
            }
            Check("one undo restores the previous edited key order", c.Mf.TryUndoBeatmapEdit()
                && GradientOrder(c.Doc.SvLayers[0].Batches.Single().Gradient, 3, 0), "");
        }

        static BatchMappingSettingsForm OpenGradientEdit(T297Ctx c, SvBatchMappingData batch)
        {
            var request = new BatchMappingEditRequest(c.Project, c.Doc, c.Pv.Chart,
                c.Pv.PatternChartGeneration, "t310-layer", batch);
            typeof(MainForm).GetMethod("ShowBatchMappingEdit", GradientPrivate).Invoke(c.Mf, new object[] { request });
            Application.DoEvents();
            return DialogKeyField<BatchMappingSettingsForm>(c.Mf, "_generatedSettings");
        }

        static bool GradientOrder(SvGradientSettings settings, params int[] indices)
        { return settings != null && settings.Keys.Select(key => key.Index).SequenceEqual(indices); }

        static bool GradientEmptyRow(DataGridView table)
        { return table.Rows[table.Rows.Count - 1].Cells.Cast<DataGridViewCell>().All(cell => cell.Value == null); }

        static void GradientEnterCell(BatchMappingSettingsForm form, DataGridView table, int row, int column, string value)
        {
            GradientCellClick(table, row, column);
            Control editor = column == 0 ? (Control)DialogKeyField<ComboBox>(form, "_keyPattern") : DialogKeyField<TextBox>(form, "_keyIndex");
            editor.Text = value;
            DispatchSettingsKey(form, Keys.Enter);
        }

        static void GradientCellClick(DataGridView table, int row, int column)
        {
            table.CurrentCell = table.Rows[row].Cells[column];
            var mouse = new MouseEventArgs(MouseButtons.Left, 1, 4, 4, 0);
            typeof(DataGridView).GetMethod("OnCellMouseClick", GradientPrivate)
                .Invoke(table, new object[] { new DataGridViewCellMouseEventArgs(column, row, 4, 4, mouse) });
        }
    }
}
