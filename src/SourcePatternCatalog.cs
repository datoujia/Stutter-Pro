using System;
using System.Collections.Generic;

namespace StutterPro
{
    /// <summary>来源目录中的一个图案的可编辑/空/缺陷状态；Missing 是合成状态，不来自 Doc.Sheets。</summary>
    internal enum SourcePatternState
    {
        Ok,
        Empty,
        Invalid,
        MapCycle,
        Missing
    }

    /// <summary>
    /// 只读源图案选项。SheetId 是唯一键；Name/MainTableName 只用于显示；
    /// Fragment 是主表片段（不依赖 NOTE；Empty/Invalid/MapCycle 时仍带诊断）。
    /// 不持有可变的 Sheet/PatternTable 引用，调用方不能通过本对象改模型。
    /// </summary>
    internal sealed class SourcePatternOption
    {
        public readonly string SheetId;
        public readonly string Name;
        public readonly int MainTableIndex;   // 固定 0：主表 = Tables[0]
        public readonly string MainTableName;
        public readonly double BaseSpeed;     // 主表 PatternTable.Base
        public readonly SourcePatternState State;
        public readonly string Diagnostic;
        public readonly PatternFragmentSnapshot Fragment; // Missing 时为 null

        internal SourcePatternOption(string sheetId, string name, int mainTableIndex,
            string mainTableName, double baseSpeed, SourcePatternState state,
            string diagnostic, PatternFragmentSnapshot fragment)
        {
            SheetId = sheetId ?? "";
            Name = name ?? "";
            MainTableIndex = mainTableIndex;
            MainTableName = mainTableName ?? "";
            BaseSpeed = baseSpeed;
            State = state;
            Diagnostic = diagnostic ?? "";
            Fragment = fragment;
        }

        public bool IsMissing { get { return State == SourcePatternState.Missing; } }

        /// <summary>菜单/状态栏显示名；唯一键仍是 SheetId。</summary>
        public string DisplayName
        {
            get
            {
                if (State == SourcePatternState.Missing) return L.T("源已删除", "Source Deleted");
                if (string.IsNullOrEmpty(Name)) return L.T("(未命名图案)", "(Unnamed pattern)");
                return Name;
            }
        }
    }

    /// <summary>
    /// S1.1-04A：只读来源目录。数据源只有 Doc.Sheets + 各 Sheet 的 Tables[0]；
    /// 不读 ActiveTable/UI/NOTE。Missing 由已有 bar 的 SourceSheetId 合成（不来自 Sheets 列表），
    /// 供“源已删除”尸体/更换源菜单使用。本类不写任何模型，不 Dirty、不入 Undo。
    /// </summary>
    internal static class SourcePatternCatalog
    {
        /// <summary>列出现有图案 + 项目内已有 bar 引用的缺失源（如果有）。</summary>
        public static IList<SourcePatternOption> List(Doc project)
        {
            return BuildList(project, null, true);
        }

        /// <summary>列出现有图案 + 当前 target 文档已有 bar 引用的缺失源。</summary>
        public static IList<SourcePatternOption> List(Doc project, BeatmapDoc target)
        {
            return BuildList(project, target, false);
        }

        /// <summary>按 Id 查找；先找 Doc.Sheets，找不到再合成 Missing（项目内任何 bar 引用）。</summary>
        public static SourcePatternOption Find(Doc project, string sheetId)
        {
            return FindCore(project, null, sheetId, true);
        }

        /// <summary>按 Id 查找；Missing 只从 target 文档的已有 bar 引用合成。</summary>
        public static SourcePatternOption Find(Doc project, BeatmapDoc target, string sheetId)
        {
            return FindCore(project, target, sheetId, false);
        }

        static IList<SourcePatternOption> BuildList(Doc project, BeatmapDoc target, bool scanAllBeatmaps)
        {
            List<SourcePatternOption> list = new List<SourcePatternOption>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            if (project == null) return list.AsReadOnly();

            if (project.Sheets != null)
            {
                foreach (Sheet sheet in project.Sheets)
                {
                    if (sheet == null) continue;
                    string id = sheet.Id == null ? "" : sheet.Id;
                    if (string.IsNullOrEmpty(id) || seen.Contains(id)) continue;
                    seen.Add(id);
                    list.Add(FromSheet(sheet));
                }
            }

            AppendMissing(list, seen, project, target, scanAllBeatmaps);
            return list.AsReadOnly();
        }

        static SourcePatternOption FindCore(Doc project, BeatmapDoc target, string sheetId,
            bool scanAllBeatmaps)
        {
            if (project == null || string.IsNullOrEmpty(sheetId)) return null;
            if (project.Sheets != null)
            {
                foreach (Sheet sheet in project.Sheets)
                {
                    if (sheet != null && string.Equals(sheet.Id, sheetId, StringComparison.Ordinal))
                        return FromSheet(sheet);
                }
            }

            List<SourcePatternOption> missing = new List<SourcePatternOption>();
            HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
            AppendMissing(missing, seen, project, target, scanAllBeatmaps);
            for (int i = 0; i < missing.Count; i++)
                if (string.Equals(missing[i].SheetId, sheetId, StringComparison.Ordinal))
                    return missing[i];
            return null;
        }

        static SourcePatternOption FromSheet(Sheet sheet)
        {
            PatternTable main = null;
            if (sheet.Tables != null && sheet.Tables.Count > 0) main = sheet.Tables[0];
            PatternFragmentSnapshot fragment;
            try { fragment = PatternSnapshot.Capture(sheet); }
            catch (Exception ex)
            {
                return new SourcePatternOption(sheet.Id, sheet.Name, 0,
                    main == null ? "" : main.Name, main == null ? 0 : main.Base,
                    SourcePatternState.Invalid,
                    L.T("主表片段求值异常：", "Could not evaluate the main table fragment: ") + ex.GetType().Name + ": " + ex.Message, null);
            }

            SourcePatternState state = MapState(fragment == null ? PatternFragmentStatus.Invalid : fragment.Status);
            return new SourcePatternOption(sheet.Id, sheet.Name, 0,
                main == null ? "" : main.Name,
                main == null ? 0 : main.Base,
                state,
                fragment == null ? "" : fragment.Diagnostic,
                fragment);
        }

        static SourcePatternState MapState(PatternFragmentStatus status)
        {
            switch (status)
            {
                case PatternFragmentStatus.Ok: return SourcePatternState.Ok;
                case PatternFragmentStatus.Empty: return SourcePatternState.Empty;
                case PatternFragmentStatus.Invalid: return SourcePatternState.Invalid;
                case PatternFragmentStatus.MapCycle: return SourcePatternState.MapCycle;
                case PatternFragmentStatus.Missing: return SourcePatternState.Missing;
                default: return SourcePatternState.Invalid;
            }
        }

        static void AppendMissing(List<SourcePatternOption> list, HashSet<string> seen,
            Doc project, BeatmapDoc target, bool scanAllBeatmaps)
        {
            if (project == null) return;
            if (target != null)
            {
                AppendMissingFromBeatmap(list, seen, target);
                return;
            }
            if (!scanAllBeatmaps || project.Beatmaps == null) return;
            foreach (BeatmapDoc bm in project.Beatmaps)
                AppendMissingFromBeatmap(list, seen, bm);
        }

        static void AppendMissingFromBeatmap(List<SourcePatternOption> list, HashSet<string> seen,
            BeatmapDoc bm)
        {
            if (bm == null || bm.SvLayers == null) return;
            foreach (SvLayerData layer in bm.SvLayers)
            {
                if (layer == null || layer.Bars == null) continue;
                foreach (SvBarData bar in layer.Bars)
                {
                    if (bar != null) AppendMissingSource(list, seen, bar.SourceSheetId);
                }
                foreach (SvBatchMappingData batch in layer.Batches)
                {
                    if (batch == null) continue;
                    if (batch.IsCompound)
                        foreach (SvGradientKey key in batch.Gradient.Keys) AppendMissingSource(list, seen, key.SourceSheetId);
                    else AppendMissingSource(list, seen, batch.SourceSheetId);
                }
            }
        }

        static void AppendMissingSource(List<SourcePatternOption> list, HashSet<string> seen, string sourceId)
        {
            if (string.IsNullOrEmpty(sourceId) || !seen.Add(sourceId)) return;
            list.Add(new SourcePatternOption(sourceId, "", 0, "", 0, SourcePatternState.Missing,
                L.T("已有长条引用的源图案不存在（保留缺失引用，不自动脱离）", "The mapping's source pattern is missing. The original link is preserved."), null));
        }
    }
}
