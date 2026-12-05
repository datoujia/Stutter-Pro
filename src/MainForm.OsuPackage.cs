using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainForm
    {
        void EnablePackageDrop(Control control)
        {
            control.AllowDrop = true;
            control.DragEnter += delegate(object sender, DragEventArgs e)
            {
                if (DroppedPackage(e) != null && !HasMappingEditor) e.Effect = DragDropEffects.Copy;
            };
            control.DragDrop += delegate(object sender, DragEventArgs e)
            {
                string path = DroppedPackage(e);
                if (path != null) OpenPackage(path);
            };
        }

        static string DroppedPackage(DragEventArgs e)
        {
            var files = e.Data.GetData(DataFormats.FileDrop) as string[];
            return files != null && files.Length == 1 && string.Equals(Path.GetExtension(files[0]), ".osz",
                StringComparison.OrdinalIgnoreCase) ? files[0] : null;
        }

        void ChoosePackage()
        {
            using (var dialog = new OpenFileDialog { Title = L.T("导入谱包", "Import Beatmap Set"), Filter = L.T("osu! 谱包 (*.osz)|*.osz", "osu! beatmap sets (*.osz)|*.osz"), RestoreDirectory = true })
                if (dialog.ShowDialog(this) == DialogResult.OK) OpenPackage(dialog.FileName);
        }

        internal void OpenPackage(string path)
        {
            if (HasMappingEditor) return;
            try
            {
                OsuPackage.Import(path, ChoosePackageDifficulty, OpenPackageDifficulty);
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, L.T("导入谱包失败", "Beatmap Set Import Failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }

        bool OpenPackageDifficulty(string path)
        {
            OsuChart chart = OsuChart.Load(path);
            if (chart.Mode != 3 || chart.FormatVersion <= 0 ||
                (chart.HitObjects.Count == 0 && !BeatmapPreview.CanDisplayEmptyManiaChart(chart))) return false;
            if (chart.HasAudio) PackageAudioPath(Path.GetDirectoryName(path), chart.AudioFilename);
            if (InProjectNavigation) NewDoc();
            SwitchView(EditorView.Beatmap);
            var page = CurrentBeatmapDoc();
            if (page != null && string.IsNullOrEmpty(page.ChartText) && string.IsNullOrEmpty(page.ChartPath))
                return LoadBeatmapFileIntoCurrentTab(path);
            var added = CreateBlankBeatmapPage(UniqueBeatmapTabName(Path.GetFileNameWithoutExtension(path)));
            added.ChartPath = path;
            CaptureImportedChart(added, chart);
            AppendBeatmapPage(added);
            return true;
        }

        string ChoosePackageDifficulty(List<string> choices)
        {
            using (var form = PackageListDialog(L.T("选择要编辑的 osu!mania 难度", "Choose an osu!mania difficulty to edit")))
            {
                var list = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, HorizontalScrollbar = true };
                foreach (string path in choices) list.Items.Add(Path.GetFileNameWithoutExtension(path));
                list.SelectedIndex = 0;
                list.DoubleClick += delegate { form.DialogResult = DialogResult.OK; };
                form.Controls.Add(list);
                list.BringToFront();
                Ui.Apply(form);
                return form.ShowDialog(this) == DialogResult.OK && list.SelectedIndex >= 0 ? choices[list.SelectedIndex] : null;
            }
        }

        static Form PackageListDialog(string title)
        {
            var form = new Form { Text = title, Font = Ui.UiFont, AutoScaleMode = AutoScaleMode.None,
                StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false, MinimizeBox = false,
                ClientSize = new Size(Ui.S(470),Ui.S(320)), MinimumSize = new Size(Ui.S(330),Ui.S(200)) };
            var buttons = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, FlowDirection = FlowDirection.RightToLeft };
            var ok = new Button { Text = L.T("确定", "OK"), DialogResult = DialogResult.OK };
            var cancel = new Button { Text = L.T("取消", "Cancel"), DialogResult = DialogResult.Cancel };
            buttons.Controls.Add(cancel);
            buttons.Controls.Add(ok);
            form.Controls.Add(buttons);
            form.AcceptButton = ok;
            form.CancelButton = cancel;
            return form;
        }

        static string PackageAudioPath(string folder, string audio)
        {
            string prefix = Path.GetFullPath(folder).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string path = Path.GetFullPath(Path.Combine(prefix, audio));
            if (Path.IsPathRooted(audio) || !path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException(L.T("谱包音频必须使用谱面目录内的相对路径。", "Audio must use a path relative to the beatmap folder."));
            return path;
        }

        void ExportPackage()
        {
            var chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            var target = CurrentBeatmapDoc();
            if (target == null || chart == null || HasMappingEditor) return;
            try
            {
                string source = target.ChartPath;
                if (!File.Exists(source)) throw new IOException(L.T("找不到原谱目录，无法收集同谱集的难度和资源。", "Source folder missing. Other difficulties and assets could not be collected."));
                source = Path.GetFullPath(source);
                string folder = Path.GetDirectoryName(source);
                var files = OsuPackage.Resources(folder);
                string audio = chart.HasAudio ? PackageAudioPath(folder, chart.AudioFilename) : null;
                if (audio != null && !files.Exists(f => string.Equals(f, audio, StringComparison.OrdinalIgnoreCase)))
                    throw new IOException(L.T("找不到谱内引用的相对路径音频：", "Audio referenced by the beatmap was not found: ") + chart.AudioFilename);
                var project = Current;
                var layers = target.SvLayers;
                var filters = target.SvFilters;
                string previous = target.ChartText, chartPath = target.ChartPath;
                if (!string.IsNullOrEmpty(previous) && previous != chart.SourceText)
                    throw new InvalidOperationException(L.T("当前谱面快照尚未同步。", "The current beatmap and preview are out of sync."));
                CompositeResult result;
                string error, content;
                SvGreenLineExportResult green;
                if (!SvCompositeAdapter.TryCompose(project, target, chart, out result, out error) ||
                    !OsuBeatmapExport.TryBuild(chart, result, null, out content, out green, out error))
                    throw new InvalidDataException(error);
                using (var confirm = PackageListDialog(L.T("导出谱包 · 选择包含的文件（", "Export Beatmap Set · Select files (") + files.Count + L.T("）", ")")))
                {
                    var list = new CheckedListBox { Dock = DockStyle.Fill, IntegralHeight = false,
                        CheckOnClick = true, HorizontalScrollbar = true };
                    foreach (var path in files) list.Items.Add(path.Substring(folder.TrimEnd(Path.DirectorySeparatorChar).Length+1), true);
                    list.ItemCheck += delegate(object s, ItemCheckEventArgs e)
                    {
                        string path = files[e.Index];
                        if (string.Equals(path, source, StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(path, audio, StringComparison.OrdinalIgnoreCase)) e.NewValue = CheckState.Checked;
                    };
                    confirm.Controls.Add(list);
                    list.BringToFront();
                    confirm.Controls.Add(new Label { Text = ExportCounts(chart, green), Dock = DockStyle.Top, AutoSize = true });
                    Ui.Apply(confirm);
                    if (confirm.ShowDialog(this) != DialogResult.OK) return;
                    var selected = new List<string>();
                    foreach (int i in list.CheckedIndices) selected.Add(files[i]);
                    files = selected;
                }
                using (var save = new SaveFileDialog { Filter = L.T("osu! 谱包 (*.osz)|*.osz", "osu! beatmap sets (*.osz)|*.osz"), DefaultExt = "osz",
                    FileName = Path.GetFileNameWithoutExtension(source) + ".osz", RestoreDirectory = true })
                {
                    if (save.ShowDialog(this) != DialogResult.OK) return;
                    if (!MatchesBeatmapExport(project,target,chart,previous,chartPath,layers,filters))
                        throw new InvalidOperationException(L.T("当前谱面已切换或修改。", "The active beatmap has changed."));
                    OsuPackage.Export(save.FileName, source, content, files, File.Exists(save.FileName));
                    SetPatternEditStatus(L.T("已导出谱包：", "Beatmap set exported: ") + save.FileName, false);
                }
            }
            catch (Exception ex) { MessageBox.Show(this, ex.Message, L.T("导出谱包失败", "Beatmap Set Export Failed"), MessageBoxButtons.OK, MessageBoxIcon.Warning); }
        }
    }
}
