using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainForm
    {
        void AddBeatmapExportItems(ToolStripMenuItem file)
        {
            EnablePackageDrop(this);
            var importPackage = Item(L.T("导入谱包 (.osz)…", "Import Beatmap Set (.osz)…"), Keys.None, delegate { ChoosePackage(); });
            var exportPackage = Item(L.T("导出谱包 (.osz)…", "Export Beatmap Set (.osz)…"), Keys.None, delegate { ExportPackage(); });
            var summary = Item(L.T("预览导出摘要", "Preview Export Summary"), Keys.None, delegate { PreviewExportSummary(); });
            file.DropDownItems.Add(importPackage);
            ToolStripMenuItem create = Item(L.T("导出为新难度", "Export as New Difficulty"), Keys.None, delegate { ExportCurrentBeatmap(false); });
            ToolStripMenuItem overwrite = Item(L.T("导出并覆盖原谱", "Overwrite Original Beatmap"), Keys.None, delegate { ExportCurrentBeatmap(true); });
            file.DropDownItems.Add(create);
            file.DropDownItems.Add(overwrite);
            file.DropDownItems.Add(exportPackage);
            file.DropDownItems.Add(summary);
            file.DropDownOpening += delegate
            {
                bool available = _beatmapPreview != null && _beatmapPreview.HasBeatmap
                    && CurrentBeatmapDoc() != null && !HasMappingEditor;
                create.Enabled = available;
                overwrite.Enabled = available;
                importPackage.Enabled = !HasMappingEditor;
                exportPackage.Enabled = available;
                summary.Enabled = available;
            };
        }

        void ExportCurrentBeatmap(bool overwrite)
        {
            string path, backup, error;
            int skipped;
            if (TryExportCurrentBeatmap(overwrite, PromptNewDifficulty, ConfirmBeatmapOverwrite, SelectBeatmapExportFolder,
                out path, out backup, out skipped, out error, ChooseShortExportPath))
            {
                _status.ForeColor = Ui.Subtle;
                _status.Text = (skipped > 0 ? L.T("已跳过 ", "Skipped ") + skipped + L.T(" 项 · ", " item(s) · ") : "") + L.T("已导出谱面：", "Beatmap exported: ") + path
                    + (backup == null ? "" : L.T(" · 已保存原谱备份", " · Original backed up"));
            }
            else
            {
                _status.ForeColor = error.Length == 0 ? Ui.Subtle : Ui.Warn;
                _status.Text = error.Length == 0 ? L.T("已取消导出谱面", "Beatmap export canceled") : L.T("导出谱面失败：", "Beatmap export failed: ") + error;
            }
        }

        internal bool TryExportCurrentBeatmap(bool overwrite, Func<string, string> chooseDifficulty,
            Func<string, bool> confirmOverwrite, Func<string> chooseFolder, out string written, out string backup,
            out int skipped, out string error, Func<string, string> chooseShortPath = null)
        {
            written = null;
            backup = null;
            skipped = 0;
            error = "";
            BeatmapDoc target = CurrentBeatmapDoc();
            if (_beatmapPreview == null || !_beatmapPreview.HasBeatmap || target == null || HasMappingEditor)
            { error = L.T("当前没有可导出的谱面", "No beatmap is available to export"); return false; }
            Doc project = Current;
            OsuChart chart = _beatmapPreview.Chart;
            string chartText = target.ChartText;
            string sourcePath = target.ChartPath;
            var layers = target.SvLayers;
            var filters = target.SvFilters;
            if (chart == null || string.IsNullOrEmpty(chart.SourceText)
                || (!string.IsNullOrEmpty(chartText) && chartText != chart.SourceText))
            { error = L.T("当前谱面快照尚未同步", "The current beatmap and preview are out of sync"); return false; }

            try
            {
                string destination;
                string difficulty = null;
                if (overwrite)
                {
                    if (string.IsNullOrEmpty(sourcePath) || !File.Exists(sourcePath))
                    { error = L.T("原谱文件不存在，可导出为新难度", "The source beatmap is missing. Use Export as New Difficulty."); return false; }
                    destination = Path.GetFullPath(sourcePath);
                }
                else
                {
                    string proposed = string.IsNullOrWhiteSpace(chart.Version) ? "SV" : chart.Version + " SV";
                    difficulty = chooseDifficulty(proposed);
                    if (difficulty == null) return false;
                    difficulty = difficulty.Trim();
                    if (!OsuBeatmapExport.IsValidDifficulty(difficulty))
                    { error = L.T("新难度名称不能为空或包含控制字符", "Enter a difficulty name without control characters."); return false; }
                    string folder = string.IsNullOrEmpty(sourcePath) ? "" : Path.GetDirectoryName(Path.GetFullPath(sourcePath));
                    if (!Directory.Exists(folder)) folder = chooseFolder();
                    if (string.IsNullOrEmpty(folder)) return false;
                    string name = OsuBeatmapExport.DifficultyFileName(chart, difficulty);
                    if (OsuBeatmapExport.FitsExportPath(folder, name)) destination = Path.Combine(folder, name);
                    else
                    {
                        if (chooseShortPath == null)
                        { error = L.T("文件路径过长，请选择较短的文件名或目录。", "The path is too long. Choose a shorter filename or folder."); return false; }
                        destination = chooseShortPath(folder);
                        if (destination == null) return false;
                        string selectedFolder = Path.GetDirectoryName(destination);
                        if (!Path.GetExtension(destination).Equals(".osu", StringComparison.OrdinalIgnoreCase) ||
                            !OsuBeatmapExport.FitsExportPath(selectedFolder, Path.GetFileName(destination)))
                        { error = L.T("请选择可写入的较短 .osu 路径。", "Choose a shorter, writable .osu path."); return false; }
                    }
                    if ((!string.IsNullOrEmpty(sourcePath) && string.Equals(Path.GetFullPath(destination),
                        Path.GetFullPath(sourcePath), StringComparison.OrdinalIgnoreCase)) || File.Exists(destination))
                    { error = L.T("已有同名谱面，请选择其他文件名或难度名称", "A beatmap with this name already exists. Choose another filename or difficulty name."); return false; }
                }

                if (!MatchesBeatmapExport(project, target, chart, chartText, sourcePath, layers, filters))
                { error = L.T("当前谱面已切换或修改", "The active beatmap has changed"); return false; }
                CompositeResult result;
                if (!SvCompositeAdapter.TryCompose(project, target, chart, out result, out error)) return false;
                string content;
                SvGreenLineExportResult green;
                if (!OsuBeatmapExport.TryBuild(chart, result, difficulty, out content, out green, out error))
                    return false;
                if (overwrite)
                {
                    string prompt = L.T("将覆盖原谱面文件：\n", "Overwrite the original beatmap?\n") + destination
                        + L.T("\n\n原内容会保存在同一目录的备份中。当前页签不会自动刷新。", "\n\nA backup will be kept in the same folder. The current tab will keep its edits.");
                    prompt += "\n\n" + ExportCounts(chart, green);
                    if (!confirmOverwrite(prompt)) return false;
                }
                if (!MatchesBeatmapExport(project, target, chart, chartText, sourcePath, layers, filters))
                { error = L.T("当前谱面已切换或修改", "The active beatmap has changed"); return false; }
                OsuBeatmapExport.WriteAtomic(destination, content, overwrite, out backup);
                written = destination;
                skipped = green.SkippedCount;
                return true;
            }
            catch (Exception ex)
            {
                if (overwrite && (ex is FileNotFoundException || ex is DirectoryNotFoundException))
                    error = L.T("原谱或其目录已被移走，请选择「导出为新难度」。", "The source beatmap or its folder has moved. Use Export as New Difficulty.");
                else if (ex is PathTooLongException)
                    error = L.T("导出路径过长，请使用较短的文件名或目录。", "The export path is too long. Choose a shorter filename or folder.");
                else error = ex.Message;
                return false;
            }
        }

        string ChooseShortExportPath(string folder)
        {
            using (var dialog = new SaveFileDialog { Title = L.T("原文件名或路径过长 · 请选择较短的 .osu 路径", "Path too long · Choose a shorter .osu path"),
                InitialDirectory = Directory.Exists(folder) ? folder : "", FileName = "SV.osu",
                DefaultExt = "osu", Filter = L.T("osu! 谱面 (*.osu)|*.osu", "osu! beatmaps (*.osu)|*.osu"), OverwritePrompt = false, RestoreDirectory = true })
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.FileName : null;
        }

        static string ExportCounts(OsuChart chart, SvGreenLineExportResult lines)
        {
            return L.T("最终输出　红线 ", "Final output   Red lines: ") + chart.UninheritedPoints.Count + L.T("　绿线 ", "   Green lines: ") + lines.GreenLineCount +
                L.T("\n量化同刻丢弃 ", "\nRows lost to quantization collisions: ") + lines.DroppedByLastWins + L.T(" 行　精确锚点 ", "   Exact anchors: ") + lines.AnchorReasons.Count + L.T(" 行\n", "\n") +
                (lines.SkippedCount == 0 ? L.T("跳过映射 0 条", "Skipped mappings: 0") : lines.SkipSummary);
        }

        void PreviewExportSummary()
        {
            string summary, error;
            if (TryGetExportSummary(out summary, out error))
                MessageBox.Show(this, summary, L.T("导出摘要", "Export Summary"), MessageBoxButtons.OK, MessageBoxIcon.Information);
            else
                MessageBox.Show(this, error, L.T("无法生成导出摘要", "Could Not Generate Export Summary"), MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        internal bool TryGetExportSummary(out string summary, out string error)
        {
            summary = null;
            var page = CurrentBeatmapDoc();
            var chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            if (chart == null || page == null || HasMappingEditor)
            { error = L.T("当前没有可导出的谱面，或映射设置仍在编辑", "No beatmap is available to export, or a mapping is still being edited"); return false; }
            CompositeResult result;
            SvGreenLineExportResult lines;
            if (!SvCompositeAdapter.TryCompose(Current, page, chart, out result, out error) ||
                !OsuBeatmapExport.TryBuildGreenLines(chart, result, out lines, out error))
                return false;
            var times = new SortedSet<int>();
            foreach (var note in chart.HitObjects)
            {
                times.Add(note.Time);
                if (_beatmapPreview.AverageSpeedTails && note.IsHold) times.Add(note.EndTime);
            }
            string peak = L.T("平均速度偏差　采样点不足", "Average speed deviation: too few sample points");
            if (times.Count > 1)
            {
                var map = PreviewDistanceMap.Build(chart, result, EffectiveBaseBpm(page, chart));
                int first = 0, last = 0;
                int? previous = null;
                double max = 0;
                foreach (int time in times)
                {
                    if (previous.HasValue)
                    {
                        double deviation = BeatmapPreview.AverageSpeedDeviation(map, previous.Value, time);
                        if (first == last || Math.Abs(deviation) > Math.Abs(max))
                        { max = deviation; first = previous.Value; last = time; }
                    }
                    previous = time;
                }
                peak = L.T("合成预览最大平均速度偏差　", "Largest average speed deviation in preview: ") + max.ToString("+0.####%;-0.####%;0%") + L.T("（", " (") + first + "–" + last + L.T(" ms）", " ms)");
            }
            summary = ExportCounts(chart, lines) + "\n\n" + peak;
            return true;
        }

        bool MatchesBeatmapExport(Doc project, BeatmapDoc target, OsuChart chart, string chartText,
            string sourcePath, List<SvLayerData> layers, List<SvFilterData> filters)
        {
            return ReferenceEquals(Current, project) && ReferenceEquals(CurrentBeatmapDoc(), target)
                && ReferenceEquals(_beatmapPreview.Chart, chart) && ReferenceEquals(target.SvLayers, layers)
                && ReferenceEquals(target.SvFilters, filters)
                && target.ChartText == chartText && target.ChartPath == sourcePath;
        }

        string PromptNewDifficulty(string initial)
        {
            using (var prompt = new PromptForm(L.T("导出为新难度", "Export as New Difficulty"), L.T("新难度名称", "New difficulty name"), initial))
            {
                prompt.Shown += delegate
                {
                    foreach (Control control in prompt.Controls)
                    {
                        var input = control as TextBox;
                        if (input == null) continue;
                        input.Focus();
                        input.SelectAll();
                        break;
                    }
                };
                return prompt.ShowDialog(this) == DialogResult.OK ? prompt.Value : null;
            }
        }

        bool ConfirmBeatmapOverwrite(string prompt)
        {
            return MessageBox.Show(this, prompt, L.T("导出并覆盖原谱", "Overwrite Original Beatmap"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        string SelectBeatmapExportFolder()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = L.T("选择新难度的保存目录", "Choose a folder for the new difficulty");
                if (!string.IsNullOrEmpty(Current.Path)) dialog.SelectedPath = Path.GetDirectoryName(Current.Path);
                return dialog.ShowDialog(this) == DialogResult.OK ? dialog.SelectedPath : null;
            }
        }
    }
}
