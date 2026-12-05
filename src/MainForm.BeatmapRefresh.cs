using System;
using System.IO;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainForm
    {
        void RefreshBeatmapSection(bool notes)
        {
            string error;
            if (TryRefreshBeatmapSection(notes, out error, delegate(string summary)
                {
                    string question = notes ? L.T("用原谱文件替换当前页的音符？", "Replace this tab's notes with notes from the source file?") : L.T("用原谱文件替换当前页的时间点？", "Replace this tab's timing points with those from the source file?");
                    return ConfirmBeatmapReplacement(notes ? L.T("刷新note", "Reload Notes") : L.T("刷新sv", "Reload SV"), question + "\n\n" + summary);
                }))
                BeatmapStatusWithPrefix(notes ? L.T("已刷新note", "Notes reloaded") : L.T("已刷新sv", "SV reloaded"));
        }

        bool ConfirmBeatmapReplacement(string title, string message)
        {
            BeatmapDoc page = CurrentBeatmapDoc();
            if (page == null || _beatmapPreview == null || !_beatmapPreview.HasBeatmap || HasMappingEditor)
                return false;
            OsuChart original = _beatmapPreview.Chart;
            Form owner = _fileOptionsChild.FindForm() ?? this;
            return MessageBox.Show(owner, message, title, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.OK
                && ReferenceEquals(page, CurrentBeatmapDoc()) && ReferenceEquals(original, _beatmapPreview.Chart)
                && !HasMappingEditor;
        }

        internal bool TryRefreshBeatmapSection(bool notes, out string error, Func<string, bool> confirm = null)
        {
            error = "";
            string action = notes ? L.T("刷新note", "Reload Notes") : L.T("刷新sv", "Reload SV");
            try
            {
                BeatmapDoc target = CurrentBeatmapDoc();
                Doc project = Current;
                OsuChart expected = _beatmapPreview == null ? null : _beatmapPreview.Chart;
                if (target == null || expected == null || !_beatmapPreview.HasBeatmap || HasMappingEditor)
                { error = L.T("当前没有可刷新的谱面，或映射设置仍在编辑", "No beatmap is available to reload, or a mapping is still being edited"); return false; }
                if (!string.IsNullOrEmpty(target.ChartText) && target.ChartText != expected.SourceText)
                { error = L.T("当前谱面快照与预览不同步", "The current beatmap and preview are out of sync"); return false; }

                string sourcePath = target.ChartPath;
                if (string.IsNullOrEmpty(sourcePath)) { error = L.T("当前谱面没有原始文件地址", "The source file path is missing"); return false; }
                OsuChart donor = OsuChart.Load(sourcePath);
                if (donor.FormatVersion <= 0 || donor.Mode != 3)
                { error = L.T("原始文件不是有效的 osu!mania 谱面", "The source is not a valid osu!mania beatmap"); return false; }
                if (notes && donor.Keys != expected.Keys)
                { error = L.T("原谱轨道数已改变，请在空白谱面页重新导入该文件", "The source beatmap's key count has changed. Import it into an empty beatmap tab."); return false; }

                string section = notes ? "HitObjects" : "TimingPoints";
                string merged;
                if (!OsuChartSections.TryReplace(expected.SourceText, donor.SourceText, section, out merged, out error))
                    return false;
                OsuChart updated = OsuChart.Parse(merged, expected.Path);
                // Confirm the exact disk snapshot that will be applied, even if the donor
                // is edited again while the confirmation dialog is open.
                if (confirm != null && !confirm(BeatmapChangeSummary.Describe(expected, updated, notes)))
                    return false;
                if (!ReferenceEquals(project, Current) || !ReferenceEquals(target, CurrentBeatmapDoc())
                    || !ReferenceEquals(expected, _beatmapPreview.Chart) || target.ChartPath != sourcePath)
                { error = L.T("当前谱面已切换", "The active beatmap has changed"); return false; }

                if (merged != expected.SourceText)
                {
                    string oldText = target.ChartText;
                    bool dirty = project.Dirty;
                    try
                    {
                        if (!ApplyRefreshedBeatmap(updated, notes))
                            throw new InvalidOperationException(L.T("预览无法应用当前刷新", "The preview could not apply this update"));
                        target.ChartText = merged;
                        MarkDirty();
                        _beatmapEditUndo.RebaseChartEdits(project, target.Id, delegate(string text)
                            {
                                string rebased, rewriteError;
                                if (!OsuChartSections.TryReplace(text, donor.SourceText, section, out rebased, out rewriteError))
                                    throw new InvalidDataException(rewriteError);
                                return rebased;
                            }, !notes);
                    }
                    catch
                    {
                        target.ChartText = oldText;
                        if (!ReferenceEquals(expected, _beatmapPreview.Chart)) ApplyRefreshedBeatmap(expected, notes);
                        RestoreBeatmapEditDirtyUi(project, dirty);
                        throw;
                    }
                }
                _beatmapLoadError = null;
                UpdateBeatmapStatus();
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
            finally
            {
                RefreshFileOptions();
                if (error.Length > 0)
                {
                    _beatmapLoadError = error + L.T("（继续使用当前快照）", " (current version retained)");
                    _beatmapLoadErrorTitle = action + L.T("失败", " failed");
                    UpdateBeatmapStatus();
                }
            }
        }

        bool ApplyRefreshedBeatmap(OsuChart chart, bool notes)
        {
            if (notes) return ApplyNoteChart(chart);
            if (_beatmapPreview == null
                || !_beatmapPreview.ApplyRefreshedTimingChart(chart, EffectiveBaseBpm(CurrentBeatmapDoc(), chart)))
                return false;
            SyncTempoPanel();
            RefreshSvTrackHost();
            return true;
        }
    }
}
