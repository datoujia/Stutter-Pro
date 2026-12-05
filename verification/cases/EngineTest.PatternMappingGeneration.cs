using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        // Use the tab command and its actual modal rule controls. Checking only
        // the calculated row count misses mismatches between the grid and model.
        static bool ChooseTabMappingRule(MainForm form, int sourceIndex, string rule, bool cancelParameters)
        {
            typeof(MainForm).GetField("_ctxTable", OaPrivate).SetValue(form, sourceIndex);
            var menu = (ContextMenuStrip)OaCall(form, "TableMenu");
            var command = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "生成映射表…");
            bool picked = false, parameters = false;
            using (var timer = new Timer { Interval = 15 })
            {
                timer.Tick += delegate
                {
                    var picker = Application.OpenForms.OfType<RulePickForm>().FirstOrDefault(f => f.Owner == form);
                    if (picker != null && picker.Visible && !picked)
                    {
                        picked = true;
                        picker.Controls.OfType<RadioButton>().Single(b => b.Text == MapRules.NameOf(rule)).Checked = true;
                        picker.AcceptButton.PerformClick();
                        return;
                    }
                    var options = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Owner == form && f.Visible &&
                        (f is LinearForm || f is DropFrameForm || f is ExpForm));
                    if (options == null || parameters) return;
                    parameters = true;
                    if (!cancelParameters)
                    {
                        if (options is LinearForm)
                            options.Controls.OfType<CheckBox>().Single(b => b.Text == "SV值").Checked = true;
                        if (options is DropFrameForm)
                        {
                            ((RadioButton)Field(options, "_rSv", OaPrivate)).Checked = true;
                            ((TextBox)Field(options, "_hiBox", OaPrivate)).Text = "4";
                            ((TextBox)Field(options, "_loBox", OaPrivate)).Text = "0.25";
                        }
                        options.AcceptButton.PerformClick();
                    }
                    if (options.DialogResult == DialogResult.None) options.CancelButton.PerformClick();
                };
                timer.Start();
                command.PerformClick();
            }
            return picked && (rule == "keep" || parameters);
        }

        static void TestGenerateMappingFromTab()
        {
            using (var form = new MainForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.ShowInTaskbar = false;
                form.Show();
                form.SwitchView(MainForm.EditorView.Pattern);
                var doc = (Doc)typeof(MainForm).GetProperty("Current", OaPrivate).GetValue(form, null);
                Sheet sheet = doc.Current;
                var source = new PatternTable("源表（普通）") { AutoPos = 1 };
                source.Rows.Add(new NormalRow("0.25", "2"));
                source.Rows.Add(new NormalRow("0", "1"));
                source.Rows.Add(new NormalRow("0.25", "1"));
                sheet.Tables.Clear();
                sheet.Tables.Add(source);
                sheet.ActiveTable = 0;
                OaCall(form, "ApplyTable", source);
                OaCall(form, "RefreshTableTabs");
                OaCall(form, "Recompute");
                var grid = (MappingGrid)Field(form, "_mapGrid", OaPrivate);
                bool shown = ChooseTabMappingRule(form, 0, "keep", false);
                PatternTable generated = sheet.Current;
                bool correct = shown && generated.Kind == TableKind.Mapping && generated.Rows.Count == 4
                    && grid.Model.Count(row => !string.IsNullOrEmpty(row.SourceTable)) == 4;
                for (int i = 0; correct && i < generated.Rows.Count; i++)
                {
                    var row = generated.Rows[i] as MappingRow;
                    correct = row != null && row.SourceTable == source.Name && row.SourceRow == (i + 1).ToString(CultureInfo.InvariantCulture)
                        && row.RuleId == "keep" && grid.Model[i].SourceTable == source.Name;
                }
                Check("tab command: generates and displays one typed mapping per source row including automatic and zero rows",
                    correct && grid.Model[0].Outs.Count == 1 && grid.Model[0].Outs[0][1] == 2 && grid.Model[2].Blank,
                    "tableRows=" + generated.Rows.Count + " grid=" + string.Join(",", grid.Model.Select(r =>
                        r.SourceRow + "/" + r.Blank + "/" + (r.Outs.Count == 0 ? "empty" : NumUtil.Text(r.Outs[0][1])))));
                if (!correct) return;

                OaCall(form, "SwitchTable", 0);
                int before = sheet.Tables.Count;
                bool cancelled = ChooseTabMappingRule(form, 1, LinearRule.Rid, true);
                Check("tab command: cancelling rule parameters keeps the tables and selection",
                    cancelled && sheet.Tables.Count == before && sheet.Current == source, "");
                var outputs = (List<string[]>)OaCall(form, "GenerationSourceRows", generated, Cfg());
                bool accepted = ChooseTabMappingRule(form, 1, LinearRule.Rid, false);
                var nested = sheet.Current;
                var links = nested.Rows.OfType<MappingRow>().ToArray();
                Check("tab command: an inactive mapping source uses each output ordinal and retains rule parameters",
                    accepted && sheet.Tables.Count == before + 1 && outputs.Count > 0 && links.Length == outputs.Count
                    && links.Select((r, i) => r.SourceTable == generated.Name && r.SourceRow == (i + 1).ToString(CultureInfo.InvariantCulture)
                        && r.RuleId == LinearRule.Rid && !string.IsNullOrEmpty(r.Params)).All(ok => ok)
                    && grid.Model.Any(r => r.Outs.Count > 0), "rows=" + links.Length);
                OaCall(form, "CaptureUi");
                string path = Path.Combine(Path.GetTempPath(), "generated-tab-mapping.svproj");
                ProjectFile.Save(doc, path);
                var loaded = ProjectFile.Load(path).Current;
                var stored = loaded.Current.Rows.OfType<MappingRow>().ToArray();
                Check("tab command: generated mapping sources, ordinals and parameters survive project save/load",
                    stored.Length > 0 && stored.Length == links.Length && loaded.Tables[1].Rows.Count == 4 &&
                    stored.Select((r, i) => r.SourceTable == links[i].SourceTable && r.SourceRow == links[i].SourceRow
                        && r.RuleId == links[i].RuleId && r.Params == links[i].Params).All(ok => ok), "");

                foreach (string rule in new[] { DropFrameRule.Rid, ExpRule.Rid })
                {
                    int tables = sheet.Tables.Count;
                    bool confirmed = ChooseTabMappingRule(form, 0, rule, false);
                    var rows = sheet.Current.Rows.OfType<MappingRow>().ToArray();
                    Check("tab command: generates transformed outputs from rule dialog " + rule,
                        confirmed && sheet.Tables.Count == tables + 1 && rows.Length == 4
                        && rows.All(r => r.SourceTable == source.Name && r.RuleId == rule && r.Params.Length > 0)
                        && grid.Model.Any(r => r.Outs.Count > 1), "rows=" + rows.Length);
                }
            }
        }
    }
}
