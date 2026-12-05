using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_108()
        {
            // Use the same ApplicationContext and click handlers as the shipping editor.
            var first = new MainForm(true);
            using (var app = new EditorApplicationContext(first))
            {
                first.Show();
                Application.DoEvents();
                var button = (Button)first.Controls.Find("navigationLanguage", true).Single();
                Check("language: Chinese default and discoverable bilingual navigator", !L.IsEnglish &&
                    first.Text.Contains("项目导航") && button.Visible && button.Text.Contains("Language"), first.Text);
                button.PerformClick();
                ((ToolStripMenuItem)button.ContextMenuStrip.Items["languageEnglish"]).PerformClick();
                Application.DoEvents();
                var editor = (MainForm)app.MainForm;
                Check("language: navigator switches immediately and writes the preference", first.IsDisposed &&
                    L.IsEnglish && editor.Text.Contains("Project Browser") &&
                    File.ReadAllText(GlobalSettings.SettingsPath()).Contains("language=en"), editor.Text);
                var header = (DataGridView)Field(editor, "_navigationProjects", OaPrivate);
                Check("language: English navigation columns", header.Columns[0].HeaderText == "Project" &&
                    header.Columns[1].HeaderText == "File path", "");
                Check("language: English is checked in the settings menu", LanguageItem(editor, true).Checked &&
                    !LanguageItem(editor, false).Checked, "");

                // User content intentionally collides with UI vocabulary in both languages.
                OaCall(editor, "NewDoc");
                Doc original = editor.SvTrackProject;
                original.Current.Name = "全局设置 · Red Lines";
                var grid = (PatternGrid)Field(editor, "_grid", OaPrivate);
                int oldRows = grid.Rows.Count;
                OaCall(editor, "InsertRowAt", 0);
                ((TextBox)Field(editor, "_notes", OaPrivate)).Text = "1000, 2000";
                OaCall(editor, "NewDoc");
                Doc second = editor.SvTrackProject;
                OaCall(editor, "SwitchDoc", 0);
                editor.SwitchView(MainForm.EditorView.Beatmap);
                string chart = OaChart("0,500,4,1,0,80,1,0", "64,192,531,1,0,0:0:0:0:");
                string path = Path.Combine(Path.GetTempPath(), "图案 · Beatmap.osu");
                File.WriteAllText(path, chart);
                Check("language: English editor opens a Unicode beatmap", editor.LoadBeatmapFile(path), path);
                string before = original.CurrentBeatmap.ChartText;
                string englishExport = LanguageTestExport(editor);
                OaCall(editor, "DetachEditor", MainForm.EditorView.Beatmap);
                LanguageItem(editor, false).PerformClick();
                Application.DoEvents();
                var chinese = (MainForm)app.MainForm;
                var documents = (List<Doc>)Field(chinese, "_docs", OaPrivate);
                var floating = (Form)Field(chinese, "_beatmapWindow", OaPrivate);
                Check("language: both open projects survive switching with the dirty document active",
                    editor.IsDisposed && documents.Count == 2 && ReferenceEquals(documents[1], second) &&
                    ReferenceEquals(chinese.SvTrackProject, original) && original.Dirty && !second.Dirty, "");
                Check("language: source data, user name and chart path are intact", original.Current.Name == "全局设置 · Red Lines" &&
                    original.Current.Notes == "1000, 2000" && original.CurrentBeatmap.ChartText == before &&
                    original.CurrentBeatmap.ChartPath == path && File.ReadAllText(path) == chart, "");
                Check("language: detached beatmap stays detached with translated title", floating != null && floating.Visible &&
                    floating.Text.Contains("谱面") && LanguageItem(chinese, false).Checked, "");
                Check("language: exported osu contents are byte-for-byte identical across languages",
                    englishExport == LanguageTestExport(chinese), "");
                floating.Close();
                chinese.SwitchView(MainForm.EditorView.Pattern);
                OaCall(chinese, "DoUndo");
                Check("language: table undo survives window replacement", ((PatternGrid)Field(chinese, "_grid", OaPrivate)).Rows.Count == oldRows, "");
                LanguageItem(chinese, true).PerformClick();
                Application.DoEvents();
                var again = (MainForm)app.MainForm;
                OaCall(again, "TransferPatternHistory", true);
                Check("language: redo survives a second switch", ((PatternGrid)Field(again, "_grid", OaPrivate)).Rows.Count == oldRows + 1, "");
                again.Dispose();
            }

            // A fresh instance must load the on-disk setting before building any windows.
            GlobalSettings.English = false;
            using (var cold = new MainForm(true))
            {
                Check("language: persisted English on cold start", L.IsEnglish && cold.Text.Contains("Project Browser") &&
                    LanguageItem(cold, true).Checked, cold.Text);
            }
            File.WriteAllText(GlobalSettings.SettingsPath(), "language=unknown\n");
            GlobalSettings.Load();
            Check("language: unknown setting falls back to Chinese", !L.IsEnglish, "");

            // A real message loop must only terminate when the replacement window is closed.
            var startup = new MainForm(true);
            using (var loop = new EditorApplicationContext(startup))
            {
                bool continued = false;
                startup.Shown += delegate
                {
                    startup.BeginInvoke(new Action(delegate
                    {
                        LanguageItem(startup, true).PerformClick();
                        var next = (MainForm)loop.MainForm;
                        next.BeginInvoke(new Action(delegate { continued = next != startup && next.Visible; next.Close(); }));
                    }));
                };
                Application.Run(loop);
                Check("language: the production message loop survives replacement and exits normally", continued, "");
            }
        }

        static string LanguageTestExport(MainForm form)
        {
            var preview = (BeatmapPreview)Field(form, "_beatmapPreview", OaPrivate);
            CompositeResult result;
            SvGreenLineExportResult green;
            string content, error;
            if (!SvCompositeAdapter.TryCompose(form.SvTrackProject, form.SvTrackCurrentBeatmap, preview.Chart, out result, out error)
                || !OsuBeatmapExport.TryBuild(preview.Chart, result, null, out content, out green, out error))
                throw new InvalidOperationException(error);
            return content;
        }
        static ToolStripMenuItem LanguageItem(MainForm form, bool english)
        {
            var menu = (MenuStrip)Field(form, "_menu", OaPrivate);
            var settings = (ToolStripMenuItem)menu.Items["globalSettingsMenu"];
            var languages = settings.DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "语言 / Language");
            return (ToolStripMenuItem)languages.DropDownItems[english ? "languageEnglish" : "languageChinese"];
        }
    }
}
