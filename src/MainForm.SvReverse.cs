using System;

namespace StutterPro
{
    partial class MainForm
    {
        bool TryGenerateReversePattern(bool fromOutputTrack, double startMs, double endMs)
        {
            BeatmapDoc target = CurrentBeatmapDoc();
            if (_view != EditorView.Beatmap || HasMappingEditor || target == null || target.SvUnsupported
                || _beatmapPreview == null || !_beatmapPreview.HasBeatmap)
                return ReverseFailed(L.T("请先完成当前编辑，并打开可编辑谱面", "Finish the current edit and open an editable beatmap."));

            PatternTable table;
            string error;
            if (fromOutputTrack)
            {
                SvFinalVisibleProjection projection;
                if (!_beatmapPreview.TryProjectOutputForReverse(startMs, endMs, out projection, out error)
                    || !SvReversePattern.TryFromOutput(projection, MaxRows, out table, out error))
                    return ReverseFailed(error);
            }
            else if (!SvReversePattern.TryFromOsu(_beatmapPreview.Chart, startMs, endMs, MaxRows, out table, out error))
                return ReverseFailed(error);

            Doc project = Current;
            Sheet sheet = CreateReverseSheet(project, table);
            bool wasDirty = project.Dirty;
            try
            {
                project.Sheets.Add(sheet);
                MarkDirty();
                RefreshSheetTabs();
                RefreshMappingManager();
            }
            catch (Exception ex)
            {
                project.Sheets.Remove(sheet);
                RestoreBeatmapEditDirtyUi(project, wasDirty);
                try { RefreshSheetTabs(); RefreshMappingManager(); } catch { }
                return ReverseFailed(ex.Message);
            }
            SetPatternEditStatus(L.T("已生成图案：", "Pattern generated: ") + sheet.Name, false);
            return true;
        }

        internal bool TryReverseDetachedBar(Doc project, BeatmapDoc target, SvBarData bar)
        {
            if (_view != EditorView.Beatmap || HasMappingEditor || target == null || target.SvUnsupported
                || !ReferenceEquals(project, Current) || !ReferenceEquals(target, CurrentBeatmapDoc()))
                return ReverseFailed(L.T("当前谱面已切换或正在编辑", "The active beatmap changed or an edit is in progress."));
            if (bar == null || !ReferenceEquals(FindSvBarById(target, bar.Id), bar))
                return ReverseFailed(L.T("长条已变更，请重新选择", "The mapping has changed. Select it again."));

            PatternTable table;
            string error;
            if (!SvReversePattern.TryFromDetached(bar, MaxRows, out table, out error))
                return ReverseFailed(error);

            var session = new SvBarEditSession(project, target.Id, CreateSvTrackEditProvider());
            Sheet sheet = CreateReverseSheet(project, table);
            bool committed = false;
            try
            {
                // 来源校验读取项目目录。同步提交失败时撤回这个尚未公布的图案。
                project.Sheets.Add(sheet);
                committed = session.RelinkDetachedToPattern(bar.Id, sheet.Id, out error) && session.TryCommit(out error);
            }
            catch (Exception ex)
            {
                // 已写入的映射和历史应与图案一起保留，即使提交后的界面刷新异常。
                SvBarData linked = FindSvBarById(target, bar.Id);
                committed = linked != null && !linked.Detached && linked.SourceSheetId == sheet.Id;
                error = ex.Message;
            }
            finally
            {
                if (!committed) project.Sheets.Remove(sheet);
            }
            if (!committed) return ReverseFailed(error);

            RefreshSheetTabs();
            SetPatternEditStatus(L.T("已生成并关联图案：", "Pattern generated and linked: ") + sheet.Name, false);
            return true;
        }

        Sheet CreateReverseSheet(Doc project, PatternTable table)
        {
            var sheet = new Sheet(UniqueSheetName(project, L.T("逆向图案", "Generated Pattern")));
            sheet.Tables.Add(table);
            return sheet;
        }

        bool ReverseFailed(string error)
        {
            SetPatternEditStatus(L.T("逆向失败：", "Could not generate a pattern: ") + error, true);
            return false;
        }
    }

    internal partial class BeatmapPreview
    {
        internal bool TryProjectOutputForReverse(double startMs, double endMs,
            out SvFinalVisibleProjection projection, out string error)
        {
            if (_svFinalPreview == null)
            {
                projection = null;
                error = string.IsNullOrEmpty(_svFinalError) ? L.T("当前谱面没有输出 SV", "This beatmap has no output SV.") : _svFinalError;
                return false;
            }
            return _svFinalRuntime.TryBuildCachedVisible(_svFinalPreview, startMs, endMs, out projection, out error);
        }
    }
}
