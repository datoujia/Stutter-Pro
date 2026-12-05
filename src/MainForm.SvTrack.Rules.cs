using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class SvTrackHost
    {
        // S1.2-02/CR-077：单条规则菜单。菜单打开绑定 project/target/bar/session；
        // 子项捕获局部对象，真实菜单 Closed 后仍能按打开时上下文提交/拒绝。
        SvBarEditSession _ruleSession;
        Doc _ruleProject;
        BeatmapDoc _ruleTarget;
        string _ruleBarId = "";

        void ClearRuleSession()
        {
            _ruleSession = null;
            _ruleProject = null;
            _ruleTarget = null;
            _ruleBarId = "";
        }

        void PrepareRuleSession()
        {
            ClearRuleSession();
            if (_owner == null) return;
            MainFormPatternPainter painter = _owner.PatternPainterForHost;
            if (painter == null || string.IsNullOrEmpty(painter.SelectedBarId)) return;
            Doc project = _owner.SvTrackProject;
            BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            // base/无条/隐藏轨/目标失效不得写。
            SvBarData bar;
            SvLayerData owningLayer;
            if (!FindRuleBar(target, painter.SelectedBarId, out bar, out owningLayer)) return;
            if (bar == null || owningLayer == null || !owningLayer.Visible) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) return;
            _ruleSession = new SvBarEditSession(project, target.Id, provider);
            _ruleProject = project;
            _ruleTarget = target;
            _ruleBarId = bar.Id ?? "";
        }

        static bool FindRuleBar(BeatmapDoc target, string barId, out SvBarData bar, out SvLayerData layer)
        {
            bar = null;
            layer = null;
            if (target == null || target.SvLayers == null || string.IsNullOrEmpty(barId)) return false;
            for (int i = 0; i < target.SvLayers.Count; i++)
            {
                SvLayerData candidateLayer = target.SvLayers[i];
                if (candidateLayer == null || candidateLayer.Bars == null) continue;
                for (int j = 0; j < candidateLayer.Bars.Count; j++)
                {
                    SvBarData candidateBar = candidateLayer.Bars[j];
                    if (candidateBar == null || !string.Equals(candidateBar.Id, barId, StringComparison.Ordinal)) continue;
                    bar = candidateBar;
                    layer = candidateLayer;
                    return true;
                }
            }
            return false;
        }

        bool TryCurrentRule(string barId, out SvRuleKind rule)
        {
            rule = SvRuleKind.Restore;
            BeatmapDoc target = _ruleTarget;
            if (target == null || string.IsNullOrEmpty(barId)) return false;
            if (target.SvLayers != null)
            {
                for (int i = 0; i < target.SvLayers.Count; i++)
                {
                    SvLayerData layer = target.SvLayers[i];
                    if (layer == null || layer.Bars == null) continue;
                    for (int j = 0; j < layer.Bars.Count; j++)
                    {
                        SvBarData bar = layer.Bars[j];
                        if (bar == null || !string.Equals(bar.Id, barId, StringComparison.Ordinal)) continue;
                        rule = bar.RuleOverride.HasValue ? bar.RuleOverride.Value : layer.DefaultRule;
                        return true;
                    }
                }
            }
            return false;
        }

        void AddRuleMenu()
        {
            if (_ruleSession == null) return;
            SvRuleKind current;
            if (!TryCurrentRule(_ruleBarId, out current)) return;
            SvBarEditSession menuSession = _ruleSession;
            Doc menuProject = _ruleProject;
            BeatmapDoc menuTarget = _ruleTarget;
            string menuBarId = _ruleBarId;
            ToolStripMenuItem root = new ToolStripMenuItem(L.T("规则", "Rule"));
            root.DropDownItems.Add(CreateRuleItem(L.T("① 恢复底层当前状态", "① Restore Lower Layer SV"), SvRuleKind.Restore, current,
                menuSession, menuProject, menuTarget, menuBarId));
            root.DropDownItems.Add(CreateRuleItem(L.T("② 保留上层基准速度", "② Keep Upper Layer Base Speed"), SvRuleKind.KeepBase, current,
                menuSession, menuProject, menuTarget, menuBarId));
            root.DropDownItems.Add(CreateRuleItem(L.T("③ 合并绿线", "③ Merge Green Lines"), SvRuleKind.Merge, current,
                menuSession, menuProject, menuTarget, menuBarId));
            _sourceMenu.Items.Add(root);
        }

        ToolStripMenuItem CreateRuleItem(string text, SvRuleKind rule, SvRuleKind current,
            SvBarEditSession menuSession, Doc menuProject, BeatmapDoc menuTarget, string menuBarId)
        {
            ToolStripMenuItem item = new ToolStripMenuItem(text);
            item.Checked = current == rule;
            item.Click += delegate { ApplyRule(menuSession, menuProject, menuTarget, menuBarId, rule); };
            return item;
        }

        void ApplyRule(SvBarEditSession menuSession, Doc menuProject, BeatmapDoc menuTarget,
            string barId, SvRuleKind rule)
        {
            ClearRuleSession();
            if (menuSession == null || string.IsNullOrEmpty(barId)) return;
            if (_owner == null) return;
            if (!object.ReferenceEquals(_owner.SvTrackProject, menuProject)
                || !object.ReferenceEquals(_owner.SvTrackCurrentBeatmap, menuTarget))
            {
                _owner.SetPatternEditStatus(L.T("编辑目标已变化，未修改规则", "The edit target changed. The rule is unchanged."), true);
                return;
            }
            bool changed;
            string error;
            if (!menuSession.TryChangeBarRule(barId, rule, out changed, out error))
            {
                _owner.SetPatternEditStatus(L.T("修改规则失败：", "Could not update the rule: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            if (!changed)
            {
                _owner.SetPatternEditStatus(L.T("规则未变化", "Rule unchanged"), false);
                return;
            }
            if (!menuSession.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("修改规则失败：", "Could not update the rule: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(L.T("已修改长条规则", "Mapping rule updated"), false);
        }
    }
}
