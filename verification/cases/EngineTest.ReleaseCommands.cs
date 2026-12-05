using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void RunSection_101()
        {
            Console.WriteLine("---- 101. 正式版复制与谱面导出入口 ----");
            string directory = Path.Combine(Path.GetTempPath(), "release-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(directory);

            string previousData = Environment.GetEnvironmentVariable("SP_DATA");
            try
            {
                Environment.SetEnvironmentVariable("SP_DATA", Path.Combine(directory, "data"));
                CheckReleaseCommands(directory);
            }
            finally
            {
                Environment.SetEnvironmentVariable("SP_DATA", previousData);
                GlobalSettings.Load();
            }
        }

        static void CheckReleaseCommands(string directory)
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            using (var form = new MainForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.Show();
                Application.DoEvents();

                var menu = (MenuStrip)Field(form, "_menu", members);
                var file = menu.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "文件");
                var commands = file.DropDownItems.OfType<ToolStripMenuItem>().ToArray();
                var create = commands.Single(item => item.Text == "导出为新难度");
                var overwrite = commands.Single(item => item.Text == "导出并覆盖原谱");
                var summary = commands.Single(item => item.Text == "预览导出摘要");
                Check("release commands: file menu omits final green copy",
                    commands.All(item => item.Text != "复制最终绿线"), "");

                var openFileMenu = typeof(ToolStripDropDownItem).GetMethod("OnDropDownShow", members);
                openFileMenu.Invoke(file, new object[] { EventArgs.Empty });
                Check("release commands: export entries disabled before loading a chart",
                    !create.Enabled && !overwrite.Enabled && !summary.Enabled, "");

                CheckReleasePatternCopy(form);
                form.SwitchView(MainForm.EditorView.Beatmap);

                const string red = "2000,400,3,1,2,80,1,1";
                const string sourceText =
                    "osu file format v14\n\n[General]\nMode:3\n\n[Metadata]\nTitle:Release\nArtist:Test\n" +
                    "Creator:Verification\nVersion:Source\nBeatmapID:42\n\n[Difficulty]\nCircleSize:4\n\n" +
                    "[TimingPoints]\n0,500,4,2,0,70,1,0\n500,-200,4,2,0,70,0,0\n" + red + "\n\n" +
                    "[HitObjects]\n64,192,1500,1,0,0:0:0:0:\n192,192,2500,128,0,3000:0:0:0:0:\n";
                string sourcePath = Path.Combine(directory, "source.osu");
                File.WriteAllText(sourcePath, sourceText, new UTF8Encoding(false));
                byte[] sourceBytes = File.ReadAllBytes(sourcePath);
                bool loaded = form.LoadBeatmapFile(sourcePath);
                Check("release commands: load isolated source chart", loaded, sourcePath);
                if (!loaded) return;

                openFileMenu.Invoke(file, new object[] { EventArgs.Empty });
                Check("release commands: both export entries enabled for loaded chart",
                    create.Enabled && overwrite.Enabled && summary.Enabled, "");

                var preview = (BeatmapPreview)Field(form, "_beatmapPreview", members);
                Doc project = form.SvTrackProject;
                BeatmapDoc chartDoc = form.SvTrackCurrentBeatmap;
                Sheet sourcePattern = T310Source("Release export SV", "2");
                project.Sheets.Add(sourcePattern);
                var layer = new SvLayerData("release-export-layer", "Release export", chartDoc.SvLayers.Count,
                    true, SvRuleKind.Restore);
                layer.Bars.Add(new SvBarData("release-export-bar", layer.Id, sourcePattern.Id, 1000, 1900)
                    { RuleOverride = SvRuleKind.Restore });
                chartDoc.SvLayers.Add(layer);

                string editedText = sourceText.Replace("64,192,1500,", "64,192,1600,");
                string error;
                bool edited = form.TryCommitBeatmapNotes(preview.Chart, editedText, out error);
                Check("release commands: commit a Note edit through the chart host", edited, error);
                if (!edited) return;
                OsuChart editedChart = preview.Chart;
                bool dirtyBefore = project.Dirty;

                const string difficulty = "Edited SV";
                string newPath = Path.Combine(directory, "Test - Release (Verification) [Edited SV].osu");
                string written, backup;
                int skipped;
                Func<string> unexpectedFolder = delegate { throw new InvalidOperationException("Unexpected folder selection"); };
                Func<string, bool> unexpectedConfirm = delegate { throw new InvalidOperationException("Unexpected overwrite confirmation"); };
                bool exported = form.TryExportCurrentBeatmap(false, delegate { return difficulty; },
                    unexpectedConfirm, unexpectedFolder, out written, out backup, out skipped, out error);
                Check("release commands: export new difficulty next to the original",
                    exported && written == newPath && backup == null && skipped == 0, error);
                if (File.Exists(newPath))
                {
                    string newText = File.ReadAllText(newPath);
                    CheckReleaseExportedChart("new difficulty", newText, difficulty, "BeatmapID:0", red);
                    // Cross-check the user-facing summary against the actual exported file.
                    var exportedChart = OsuChart.Parse(newText, newPath);
                    string stats;
                    Check("export summary: displayed counts match the written chart and include the peak interval",
                        form.TryGetExportSummary(out stats, out error) &&
                        stats.Contains("红线 2　绿线 " + (exportedChart.TimingPoints.Count - 2) + "\n") &&
                        stats.Contains("最大平均速度偏差") && stats.Contains(" ms）"), error);
                    byte[] newBytes = File.ReadAllBytes(newPath);
                    bool duplicate = form.TryExportCurrentBeatmap(false, delegate { return difficulty; },
                        unexpectedConfirm, unexpectedFolder, out written, out backup, out skipped, out error);
                    Check("release commands: same difficulty refuses overwrite and preserves data",
                        !duplicate && written == null && backup == null && error.Contains("同名")
                        && SameBytesForTest(newBytes, File.ReadAllBytes(newPath)), error);
                }
                Check("release commands: new difficulty leaves source bytes intact",
                    SameBytesForTest(sourceBytes, File.ReadAllBytes(sourcePath)), "");

                bool cancelPrompted = false;
                bool cancelled = !form.TryExportCurrentBeatmap(true, null, delegate(string prompt)
                    {
                        cancelPrompted = prompt.Contains(sourcePath);
                        return false;
                    }, unexpectedFolder, out written, out backup, out skipped, out error);
                Check("release commands: cancel overwrite creates no backup and keeps source",
                    cancelled && cancelPrompted && written == null && backup == null && error.Length == 0
                    && Directory.GetFiles(directory, "*.bak").Length == 0
                    && SameBytesForTest(sourceBytes, File.ReadAllBytes(sourcePath)), error);

                bool confirmPrompted = false;
                bool overwritten = form.TryExportCurrentBeatmap(true, null, delegate(string prompt)
                    {
                        confirmPrompted = prompt.Contains(sourcePath);
                        return true;
                    }, unexpectedFolder, out written, out backup, out skipped, out error);
                Check("release commands: confirmed overwrite keeps an exact sibling backup",
                    overwritten && confirmPrompted && written == sourcePath && backup != null
                    && Path.GetDirectoryName(backup) == directory && File.Exists(backup)
                    && SameBytesForTest(sourceBytes, File.ReadAllBytes(backup)) && skipped == 0, error);
                if (overwritten)
                    CheckReleaseExportedChart("overwrite", File.ReadAllText(sourcePath), "Source", "BeatmapID:42", red);
                Check("release commands: export preserves the current chart snapshot and dirty state",
                    ReferenceEquals(preview.Chart, editedChart) && chartDoc.ChartText == editedText
                    && project.Dirty == dirtyBefore && Directory.GetFiles(directory, "*.tmp").Length == 0, "");

                // A shorter physical filename must not silently change the in-game difficulty.
                string longName = new string('名', 270);
                string shortPath = Path.Combine(directory, "short.osu");
                exported = form.TryExportCurrentBeatmap(false, delegate { return longName; },
                    unexpectedConfirm, unexpectedFolder, out written, out backup, out skipped, out error, delegate { return shortPath; });
                Check("export paths: alternate short path preserves full difficulty metadata",
                    exported && written == shortPath && File.ReadAllText(written).Contains("Version:" + longName), error);
                bool explained = false;
                bool missing = !form.TryExportCurrentBeatmap(true, null, delegate(string message)
                {
                    explained = message.Contains("红线 2") && message.Contains("精确锚点") && message.Contains("跳过映射");
                    File.Move(sourcePath, sourcePath + ".moved");
                    return true;
                }, unexpectedFolder, out written, out backup, out skipped, out error);
                Check("export paths: original moved during summary never recreated, offers new difficulty",
                    missing && explained && !File.Exists(sourcePath) && error.Contains("导出为新难度"), error);
            }
        }

        static void CheckReleasePatternCopy(MainForm form)
        {
            const BindingFlags members = BindingFlags.Instance | BindingFlags.NonPublic;
            LoadPatternSample(form);
            var copy = (Button)Field(form, "_copy", members);
            var output = (TextBox)Field(form, "_output", members);
            var status = (Label)Field(form, "_status", members);
            string expected = output.Text;
            bool available = copy.Text == "全选复制" && copy.Visible && copy.Enabled && expected.Length > 1;
            Check("release commands: pattern select-all copy is available with generated output", available, "");
            if (!available) return;

            // This is the real system clipboard path. Run under the verification suite's clipboard conditions.
            output.Select(0, 1);
            copy.PerformClick();
            try
            {
                bool equal = Clipboard.GetText() == expected;
                Check("release commands: copy button selects and copies the entire output",
                    equal && output.SelectionLength == expected.Length && status.Text.Contains("已复制"), status.Text);
            }
            catch (System.Runtime.InteropServices.ExternalException ex)
            {
                Check("release commands: read back clipboard output", false, ex.GetType().Name);
            }
        }

        static void CheckReleaseExportedChart(string label, string text, string version, string beatmapId, string red)
        {
            OsuChart chart = OsuChart.Parse(text);
            Check("release commands: " + label + " preserves metadata and raw red timing",
                chart.Version == version && text.Contains(beatmapId + "\n") && text.Contains(red + "\n")
                && chart.UninheritedPoints.Count == 2, "");
            Check("release commands: " + label + " contains edited Note and original LN",
                chart.HitObjects.Count == 2 && chart.HitObjects[0].Time == 1600 && chart.HitObjects[0].Column == 0
                && chart.HitObjects[1].IsLong && chart.HitObjects[1].EndTime == 3000, "");
            Check("release commands: " + label + " contains composed green and restored lower state",
                chart.TimingPoints.Exists(point => !point.Uninherited && point.TimeExact == 1000 && point.BeatLength == -50)
                && chart.TimingPoints.Exists(point => !point.Uninherited && point.TimeExact == 1900 && point.BeatLength == -200), "");
        }
    }
}
