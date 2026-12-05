using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class SvTrackHost
    {
        // T298/CR-060/065/066：缺源长条恢复。菜单打开时绑定原 project/target/bar，
        // 创建唯一 session；子项只对该 session ChangeSource+TryCommit 一次。
        SvBarEditSession _recoverSession;
        Doc _recoverProject;
        BeatmapDoc _recoverTarget;
        string _recoverBarId = "";

        static SvBarData FindRecoverBar(BeatmapDoc target, string barId)
        {
            if (target == null || target.SvLayers == null || string.IsNullOrEmpty(barId)) return null;
            for (int i = 0; i < target.SvLayers.Count; i++)
            {
                SvLayerData layer = target.SvLayers[i];
                if (layer == null || layer.Bars == null) continue;
                for (int j = 0; j < layer.Bars.Count; j++)
                {
                    SvBarData bar = layer.Bars[j];
                    if (bar != null && string.Equals(bar.Id, barId, StringComparison.Ordinal)) return bar;
                }
            }
            return null;
        }

        void ClearRecoverSession()
        {
            _recoverSession = null;
            _recoverProject = null;
            _recoverTarget = null;
            _recoverBarId = "";
        }

        void PrepareRecoverSession()
        {
            ClearRecoverSession();
            if (_owner == null) return;
            MainFormPatternPainter painter = _owner.PatternPainterForHost;
            if (painter == null || string.IsNullOrEmpty(painter.SelectedBarId)) return;
            Doc project = _owner.SvTrackProject;
            BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            SvBarData bar = FindRecoverBar(target, painter.SelectedBarId);
            if (bar == null || bar.Detached) return;
            SourcePatternOption current = SourcePatternCatalog.Find(project, target, bar.SourceSheetId);
            if (current != null && current.State != SourcePatternState.Missing) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) return;
            _recoverSession = new SvBarEditSession(project, target.Id, provider);
            _recoverProject = project;
            _recoverTarget = target;
            _recoverBarId = bar.Id;
        }

        static Dictionary<string, string> BuildSourceOptionLabels(IList<SourcePatternOption> options)
        {
            Dictionary<string, string> labels = new Dictionary<string, string>(StringComparer.Ordinal);
            if (options == null) return labels;
            Dictionary<string, int> names = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < options.Count; i++)
            {
                SourcePatternOption option = options[i];
                if (option == null) continue;
                string name = option.DisplayName;
                int count;
                names.TryGetValue(name, out count);
                names[name] = count + 1;
            }
            for (int i = 0; i < options.Count; i++)
            {
                SourcePatternOption option = options[i];
                if (option == null) continue;
                int duplicateCount;
                names.TryGetValue(option.DisplayName, out duplicateCount);
                string text = option.DisplayName;
                if (duplicateCount > 1) text += " · " + ShortId(option.SheetId);
                if (option.State == SourcePatternState.Missing) text = L.T("源已删除｜已跳过", "Source deleted (skipped)");
                switch (option.State)
                {
                    case SourcePatternState.Empty: text += L.T("（源图案为空）", " (empty source pattern)"); break;
                    case SourcePatternState.Invalid: text += L.T("（计算缺陷，不可用）", " (calculation error, unavailable)"); break;
                    case SourcePatternState.MapCycle: text += L.T("（映射循环，不可用）", " (circular mapping, unavailable)"); break;
                }
                labels[option.SheetId ?? ""] = text;
            }
            return labels;
        }

        void AddRecoverSourceMenu()
        {
            if (_recoverSession == null || _recoverProject == null || _recoverTarget == null) return;
            IList<SourcePatternOption> options = SourcePatternCatalog.List(_recoverProject, _recoverTarget);
            Dictionary<string, string> labels = BuildSourceOptionLabels(options);
            List<SourcePatternOption> candidates = new List<SourcePatternOption>();
            for (int i = 0; i < options.Count; i++)
            {
                SourcePatternOption option = options[i];
                if (option == null) continue;
                if (option.State == SourcePatternState.Ok || option.State == SourcePatternState.Empty)
                    candidates.Add(option);
            }
            ToolStripMenuItem parent = new ToolStripMenuItem(L.T("更换源图案", "Change Source Pattern"));
            parent.Enabled = candidates.Count > 0;
            parent.ToolTipText = candidates.Count > 0
                ? L.T("列出可用源及空源。换用其他图案后，映射归入新图案的根组。", "Lists usable and empty patterns. Choosing a different pattern moves the mapping to that pattern's root group.")
                : L.T("没有可用于恢复的源图案（Ok/空源）", "No usable or empty source pattern is available.");
            // 真实菜单点击时父 ContextMenu 会先触发 Closed，清空 _recoverSession；
            // 子项必须捕获打开时的 session/barId，不能依赖 Closed 后的字段。
            SvBarEditSession menuSession = _recoverSession;
            string menuBarId = _recoverBarId;
            for (int i = 0; i < candidates.Count; i++)
            {
                SourcePatternOption option = candidates[i];
                string text;
                if (!labels.TryGetValue(option.SheetId ?? "", out text) || string.IsNullOrEmpty(text))
                    text = option.DisplayName;
                ToolStripMenuItem item = new ToolStripMenuItem(text);
                item.Tag = option.SheetId;
                item.ToolTipText = SourceTooltip(option);
                string sheetId = option.SheetId;
                item.Click += delegate { RecoverSourceTo(menuSession, menuBarId, sheetId); };
                parent.DropDownItems.Add(item);
            }
            _sourceMenu.Items.Add(parent);
        }

        void RecoverSourceTo(SvBarEditSession session, string barId, string sheetId)
        {
            ClearRecoverSession();
            if (session == null || string.IsNullOrEmpty(barId)) return;
            string error;
            if (!session.ChangeSource(barId, sheetId, out error) || !session.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("更换源图案失败：", "Could not change the source pattern: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(L.T("已更换源图案", "Source pattern changed"), false);
        }
    }
}
