using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class SvTrackHost
    {
        // S1.1-05/CR-013/050/051/067：脱离图案菜单。打开时绑定原 project/target/bar/session；
        // 子项捕获局部 session/barId，真实菜单 Closed 后仍可提交。
        SvBarEditSession _detachSession;
        Doc _detachProject;
        BeatmapDoc _detachTarget;
        string _detachBarId = "";
        SvBarData _reverseBar;

        void ClearDetachSession()
        {
            _detachSession = null;
            _detachProject = null;
            _detachTarget = null;
            _detachBarId = "";
            _reverseBar = null;
        }

        void PrepareDetachSession()
        {
            ClearDetachSession();
            if (_owner == null) return;
            MainFormPatternPainter painter = _owner.PatternPainterForHost;
            if (painter == null || string.IsNullOrEmpty(painter.SelectedBarId)) return;
            Doc project = _owner.SvTrackProject;
            BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            SvBarData bar = MainForm.FindSvBarById(target, painter.SelectedBarId);
            if (bar == null) return;
            // 所属层必须存在且可见；base/空白无入口。
            bool layerVisible = false;
            if (target.SvLayers != null)
            {
                for (int i = 0; i < target.SvLayers.Count; i++)
                {
                    SvLayerData layer = target.SvLayers[i];
                    if (layer == null || layer.Bars == null) continue;
                    for (int j = 0; j < layer.Bars.Count; j++)
                    {
                        if (layer.Bars[j] != null && string.Equals(layer.Bars[j].Id, bar.Id, StringComparison.Ordinal))
                        {
                            layerVisible = layer.Visible;
                            break;
                        }
                    }
                    if (layerVisible) break;
                }
            }
            if (!layerVisible) return;
            if (bar.Detached)
            {
                _detachProject = project;
                _detachTarget = target;
                _reverseBar = bar;
                return;
            }
            SourcePatternOption source = SourcePatternCatalog.Find(project, target, bar.SourceSheetId);
            if (source == null || source.State != SourcePatternState.Ok) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) return;
            _detachSession = new SvBarEditSession(project, target.Id, provider);
            _detachProject = project;
            _detachTarget = target;
            _detachBarId = bar.Id;
        }

        void AddDetachMenu()
        {
            if (_reverseBar != null)
            {
                Doc project = _detachProject;
                BeatmapDoc target = _detachTarget;
                SvBarData bar = _reverseBar;
                var reverse = new ToolStripMenuItem(L.T("逆向并关联新图案", "Generate and Link a New Pattern"));
                reverse.Click += delegate { _owner.TryReverseDetachedBar(project, target, bar); };
                _sourceMenu.Items.Add(reverse);
                return;
            }
            if (_detachSession == null) return;
            SvBarEditSession menuSession = _detachSession;
            string menuBarId = _detachBarId;
            ToolStripMenuItem item = new ToolStripMenuItem(L.T("脱离图案，保留当前结果", "Detach Pattern and Keep Current SV"));
            item.ToolTipText = L.T("把当前联动结果保存为自身快照；不改条时间/规则/层", "Saves the current SV as a snapshot and preserves the mapping's timing, rule, and layer.");
            item.Click += delegate { DetachPreserving(menuSession, menuBarId); };
            _sourceMenu.Items.Add(item);
        }

        void DetachPreserving(SvBarEditSession session, string barId)
        {
            ClearDetachSession();
            if (session == null || string.IsNullOrEmpty(barId)) return;
            string error;
            if (!session.DetachPreservingCurrentResult(barId, out error) || !session.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("脱离图案失败：", "Could not detach the pattern: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(L.T("已脱离图案，保留当前结果", "Pattern detached and current SV preserved"), false);
        }
    }
}
