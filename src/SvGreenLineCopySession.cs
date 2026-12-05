using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace StutterPro
{
    /// <summary>
    /// S1.4 绿线复制纯事务（不接真实 UI/菜单/按钮/输入框，不调用系统 Clipboard）。
    /// Prepare 用显式 options 调一次 SvGreenLineExport.TryBuild，冻结同一 plan 文本与全部诊断字段，
    /// 并绑定 project/target/chart/result 引用身份；Confirm 必须传入同身份上下文，取消/已提交/
    /// 上下文变化/写入异常均不产生第二次写入。空候选仅供 UI 状态说明“无绿线可复制”，
    /// TryConfirm 明确拒绝，绝不 writer("")/清空剪贴板/清旧绿线。
    /// </summary>
    internal sealed class SvGreenLineCopySession
    {
        readonly Doc _project;
        readonly BeatmapDoc _target;
        readonly OsuChart _chart;
        readonly CompositeResult _result;
        readonly string _planText;
        readonly string _skipSummary;
        readonly int _skippedCount;
        readonly int _greenLineCount;
        readonly int _collisionCount;
        readonly int _droppedByLastWins;
        readonly int _anchorCount;
        readonly int _crossingRedCount;
        readonly int _metadataAnchorCount;
        readonly int _metadataBoundaryAnchorCount;
        readonly int _redStateAnchorCount;
        readonly int _anchorCollisionCount;
        readonly int _redLineCount;
        readonly bool _isEmptyReplacement;
        readonly bool _requiresGreenAfterRedLines;
        readonly IList<string> _warnings;
        bool _cancelled;
        bool _committed;

        SvGreenLineCopySession(Doc project, BeatmapDoc target, OsuChart chart, CompositeResult result,
            SvGreenLineExportResult export)
        {
            _project = project;
            _target = target;
            _chart = chart;
            _result = result;
            _planText = export.Text ?? "";
            _skipSummary = export.SkipSummary ?? "";
            _skippedCount = export.SkippedCount;
            _greenLineCount = export.GreenLineCount;
            _collisionCount = export.CollisionCount;
            _droppedByLastWins = export.DroppedByLastWins;
            _anchorCount = export.AnchorCount;
            _crossingRedCount = export.CrossingRedCount;
            _metadataAnchorCount = export.MetadataAnchorCount;
            _metadataBoundaryAnchorCount = export.MetadataBoundaryAnchorCount;
            _redStateAnchorCount = export.RedStateAnchorCount;
            _anchorCollisionCount = export.AnchorCollisionCount;
            _redLineCount = export.RedLineCount;
            _isEmptyReplacement = export.IsEmptyReplacement
                || (export.GreenLineCount == 0 && _planText.Length == 0);
            _requiresGreenAfterRedLines = export.RequiresGreenAfterRedLines;
            _warnings = new ReadOnlyCollection<string>(
                export.Warnings == null ? new List<string>() : new List<string>(export.Warnings));
        }

        // ---- 同一计划字段（B/C 消费；仅为 prepare 时冻结值的只读访问） ----
        public string PlanText { get { return _planText; } }
        public string SkipSummary { get { return _skipSummary; } }
        public int SkippedCount { get { return _skippedCount; } }
        public int GreenLineCount { get { return _greenLineCount; } }
        public int CollisionCount { get { return _collisionCount; } }
        public int DroppedByLastWins { get { return _droppedByLastWins; } }
        public int AnchorCount { get { return _anchorCount; } }
        public int CrossingRedCount { get { return _crossingRedCount; } }
        public int MetadataAnchorCount { get { return _metadataAnchorCount; } }
        public int MetadataBoundaryAnchorCount { get { return _metadataBoundaryAnchorCount; } }
        public int RedStateAnchorCount { get { return _redStateAnchorCount; } }
        public int AnchorCollisionCount { get { return _anchorCollisionCount; } }
        public int RedLineCount { get { return _redLineCount; } }
        public IList<string> Warnings { get { return _warnings; } }
        public bool IsEmptyReplacement { get { return _isEmptyReplacement; } }
        public bool RequiresGreenAfterRedLines { get { return _requiresGreenAfterRedLines; } }
        public bool FullGreenReplacement { get { return true; } }
        public bool IsCancelled { get { return _cancelled; } }
        public bool IsCommitted { get { return _committed; } }
        public bool HasPlan { get { return _planText.Length > 0; } }

        /// <summary>
        /// 生产入口：只调用一次 A export；options 必须由调用方显式构造，不设默认。
        /// 成功即冻结同一 Text/计数/skip/warnings，后续 Confirm 不再重算。
        /// </summary>
        public static bool TryPrepare(Doc project, BeatmapDoc target, OsuChart chart,
            CompositeResult result, SvGreenLineExportOptions options,
            out SvGreenLineCopySession session, out string error)
        {
            session = null;
            error = "";
            if (options == null) { error = L.T("导出 options 必填（量化/冲突/锚点策略）", "Specify export options for quantization, collisions, and anchors."); return false; }
            if (project == null) { error = L.T("project 为空", "No project is open."); return false; }
            if (target == null) { error = L.T("target 为空", "The target beatmap is missing."); return false; }
            if (chart == null) { error = L.T("chart 为空", "No beatmap is loaded."); return false; }
            if (result == null) { error = L.T("合成结果为空", "The composition result is missing."); return false; }

            SvGreenLineExportResult export;
            if (!SvGreenLineExport.TryBuild(result, chart, options, out export, out error))
                return false;
            return BindPrepared(project, target, chart, result, export, out session, out error);
        }

        /// <summary>测试/未来供应链：绑定已构建 export；不重新导出。</summary>
        public static bool TryPrepare(Doc project, BeatmapDoc target, OsuChart chart,
            CompositeResult result, SvGreenLineExportResult export,
            out SvGreenLineCopySession session, out string error)
        {
            return BindPrepared(project, target, chart, result, export, out session, out error);
        }

        static bool BindPrepared(Doc project, BeatmapDoc target, OsuChart chart,
            CompositeResult result, SvGreenLineExportResult export,
            out SvGreenLineCopySession session, out string error)
        {
            session = null;
            error = "";
            if (project == null) { error = L.T("project 为空", "No project is open."); return false; }
            if (target == null) { error = L.T("target 为空", "The target beatmap is missing."); return false; }
            if (chart == null) { error = L.T("chart 为空", "No beatmap is loaded."); return false; }
            if (result == null) { error = L.T("合成结果为空", "The composition result is missing."); return false; }
            if (export == null) { error = L.T("导出结果为空", "The export result is missing."); return false; }
            if (!export.FullGreenReplacement)
            {
                error = L.T("导出结果不是全绿线替换候选，复制事务拒绝", "Copy requires a complete green line replacement.");
                return false;
            }
            session = new SvGreenLineCopySession(project, target, chart, result, export);
            return true;
        }

        /// <summary>
        /// 确认写入。current* 必须与 Prepare 时同一 project/target/chart/result 引用；
        /// 取消/已提交/上下文变化/writer 空均 false 且零 writer。
        /// 空候选（IsEmptyReplacement）也返回 false 并明确说明“无绿线可复制”，
        /// 不 writer("")、不清空剪贴板、不清旧绿线；候选仅供 UI 状态展示。
        /// writer 只收到 Prepare 冻结的同一 plan；异常不写旧文本、不重新导出。
        /// </summary>
        public bool TryConfirm(Doc currentProject, BeatmapDoc currentTarget, OsuChart currentChart,
            CompositeResult currentResult, Action<string> writer, out string error)
        {
            error = "";
            if (_cancelled) { error = L.T("复制事务已取消", "The copy was canceled."); return false; }
            if (_committed) { error = L.T("复制事务已提交，不能重复写入", "The green lines were already copied."); return false; }
            if (writer == null) { error = L.T("写入回调为空", "The clipboard writer is unavailable."); return false; }
            if (!MatchesContext(currentProject, currentTarget, currentChart, currentResult))
            { error = L.T("目标已变化，复制事务失效", "The active beatmap changed. Prepare the green lines again."); return false; }
            if (_isEmptyReplacement)
            {
                error = L.T("当前无绿线可复制（空候选不写入、不清空剪贴板、不清旧绿线）", "There are no green lines to copy.");
                return false;
            }

            // 先置已提交，保证重入/重复 Confirm 不会二次 writer；异常后也不重复尝试。
            _committed = true;
            try
            {
                writer(_planText);
                return true;
            }
            catch (Exception ex)
            {
                error = L.T("写入失败：", "Could not copy green lines:") + ex.Message;
                return false;
            }
        }

        public bool MatchesContext(Doc currentProject, BeatmapDoc currentTarget,
            OsuChart currentChart, CompositeResult currentResult)
        {
            return object.ReferenceEquals(_project, currentProject)
                && object.ReferenceEquals(_target, currentTarget)
                && object.ReferenceEquals(_chart, currentChart)
                && object.ReferenceEquals(_result, currentResult);
        }

        /// <summary>取消后 Confirm 永久拒绝；不触碰 writer/plan。</summary>
        public void Cancel()
        {
            _cancelled = true;
        }
    }
}
