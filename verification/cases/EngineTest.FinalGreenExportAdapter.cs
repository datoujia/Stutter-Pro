using System;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class MainForm
    {
        // Test-only adapter for the retained composition/export API. The shipping file menu is checked in section 101.
        internal Action<string> SvFinalGreenCopyWriterForTest { get; set; }
        internal Func<string, bool> SvFinalGreenCopyConfirmForTest { get; set; }
        internal string LastSvFinalGreenCopyStatus { get; private set; }
        internal bool LastSvFinalGreenCopyWrote { get; private set; }

        internal void CopyFinalGreenLines()
        {
            LastSvFinalGreenCopyStatus = "";
            LastSvFinalGreenCopyWrote = false;
            if (_beatmapPreview == null || !_beatmapPreview.HasBeatmap)
            {
                SetCopyFinalGreenStatus("尚未打开谱面", true);
                return;
            }
            Doc project = SvTrackProject;
            BeatmapDoc target = SvTrackCurrentBeatmap;
            OsuChart chart = _beatmapPreview.Chart;
            CompositeResult result = _beatmapPreview.LastSvFinalResult;
            if (project == null || target == null || chart == null)
            {
                SetCopyFinalGreenStatus("当前谱面不可用", true);
                return;
            }
            if (result == null)
            {
                SetCopyFinalGreenStatus("暂无最终合成结果，不能复制最终绿线", true);
                return;
            }

            SvGreenLineExportOptions options = new SvGreenLineExportOptions(
                SvGreenLineQuantization.ThreeDecimalHalfUp,
                SvGreenLineConflictPolicy.LastWinsWarn,
                true,
                SvGreenLineAnchorPolicy.ExactAnchor);
            SvGreenLineCopySession session;
            string error;
            if (!SvGreenLineCopySession.TryPrepare(project, target, chart, result, options,
                out session, out error))
            {
                SetCopyFinalGreenStatus("复制最终绿线失败：" +
                    (string.IsNullOrEmpty(error) ? "未知错误" : error), true);
                return;
            }

            if (session.IsEmptyReplacement)
            {
                // 空候选是有效的完整替换候选，但此会话应保留原有内容。
                SetCopyFinalGreenStatus("无绿线可复制，完整替换时仅保留红线", false);
                return;
            }

            bool needsPrompt = session.SkippedCount > 0;
            if (needsPrompt)
            {
                string prompt = BuildCopyFinalGreenPrompt(session);
                bool confirmed;
                Func<string, bool> hook = SvFinalGreenCopyConfirmForTest;
                if (hook != null)
                {
                    confirmed = hook(prompt);
                }
                else
                {
                    throw new InvalidOperationException("Confirmation callback required by the verification adapter");
                }
                if (!confirmed)
                {
                    SetCopyFinalGreenStatus("已取消复制最终绿线", false);
                    return;
                }
            }

            // 确认后再次核对：身份必须是 Prepare 时同一 project/target/chart/result。
            if (!object.ReferenceEquals(project, SvTrackProject)
                || !object.ReferenceEquals(target, SvTrackCurrentBeatmap)
                || !object.ReferenceEquals(chart, _beatmapPreview.Chart)
                || !object.ReferenceEquals(result, _beatmapPreview.LastSvFinalResult))
            {
                SetCopyFinalGreenStatus("目标已变化，未复制最终绿线", true);
                return;
            }

            bool wrote = false;
            Action<string> writer = delegate(string text)
            {
                Action<string> injected = SvFinalGreenCopyWriterForTest;
                if (injected != null)
                {
                    injected(text);
                    wrote = true;
                    return;
                }
                throw new InvalidOperationException("Writer callback required by the verification adapter");
            };
            if (!session.TryConfirm(project, target, chart, result, writer, out error))
            {
                SetCopyFinalGreenStatus("复制最终绿线失败：" +
                    (string.IsNullOrEmpty(error) ? "未知错误" : error), true);
                return;
            }
            if (!wrote)
            {
                SetCopyFinalGreenStatus("复制失败：剪贴板被别的程序占用，请重试", true);
                return;
            }
            LastSvFinalGreenCopyWrote = true;
            string status = "已复制 " + session.GreenLineCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + " 条最终绿线到剪贴板（用于完整替换旧绿线；红线保留；绿线在红线后）";
            if (session.DroppedByLastWins > 0)
                status += "；普通同刻 " + session.CollisionCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                    + " 处，保留最后一条，丢弃 " + session.DroppedByLastWins.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 条";
            else if (session.CollisionCount > 0)
                status += "；普通同刻 " + session.CollisionCount.ToString(System.Globalization.CultureInfo.InvariantCulture) + " 处";
            SetCopyFinalGreenStatus(status, false);
        }

        string BuildCopyFinalGreenPrompt(SvGreenLineCopySession session)
        {
            StringBuilder sb = new StringBuilder();
            sb.Append("将复制 ")
              .Append(session.GreenLineCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
              .AppendLine(" 条最终绿线到剪贴板。");
            sb.AppendLine("用于完整替换旧绿线，保留原红线；同刻绿线放在红线后。");
            if (!string.IsNullOrEmpty(session.SkipSummary))
                sb.AppendLine(session.SkipSummary);
            if (session.DroppedByLastWins > 0)
            {
                sb.Append("普通同刻 ")
                  .Append(session.CollisionCount.ToString(System.Globalization.CultureInfo.InvariantCulture))
                  .Append(" 处，保留最后一条，丢弃 ")
                  .Append(session.DroppedByLastWins.ToString(System.Globalization.CultureInfo.InvariantCulture))
                  .AppendLine(" 条。");
            }
            return sb.ToString();
        }

        void SetCopyFinalGreenStatus(string text, bool warn)
        {
            LastSvFinalGreenCopyStatus = text ?? "";
            if (_status == null) return;
            _status.ForeColor = warn ? Ui.Warn : Ui.Subtle;
            _status.Text = text ?? "";
        }
    }
}
