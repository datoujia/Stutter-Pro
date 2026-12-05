using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace StutterPro
{
    internal sealed partial class SvTrackHost
    {
        // S1.1-05：图层管理组。菜单打开时绑定原 project/target/layer 与唯一 session；
        // 子项用局部捕获，避免真实菜单 Closed 清空字段后操作失效。
        SvBarEditSession _layerSession;
        BeatmapDoc _layerTarget;
        string _layerId = "";

        void ClearLayerSession()
        {
            _layerSession = null;
            _layerTarget = null;
            _layerId = "";
        }

        void PrepareLayerSession(string contextLayerId = null)
        {
            ClearLayerSession();
            if (_owner == null) return;
            MainFormPatternPainter painter = _owner.PatternPainterForHost;
            if (painter == null) return;
            string trackId = contextLayerId ?? painter.SelectedTrackId;
            if (string.IsNullOrEmpty(trackId)) return;
            if (string.Equals(trackId, "base", StringComparison.OrdinalIgnoreCase)) return;
            Doc project = _owner.SvTrackProject;
            BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            if (!SvLayerTrack.Collect(target.SvLayers).Exists(track => track.Id == trackId)) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null) return;
            _layerSession = new SvBarEditSession(project, target.Id, provider);
            _layerTarget = target;
            _layerId = trackId;
        }

        void AddLayerManageMenu()
        {
            if (_layerSession == null || _layerTarget == null) return;
            var tracks = SvLayerTrack.Collect(_layerTarget.SvLayers);
            int index = tracks.FindIndex(item => item.Id == _layerId);
            if (index < 0) return;
            SvLayerTrack track = tracks[index];
            int count = tracks.Count;
            bool canLeft = index > 0;
            bool canRight = index + 1 < count;
            bool canDelete = !track.IsGroup && _layerTarget.SvLayers[track.Start].MappingItemCount == 0;
            SvBarEditSession menuSession = _layerSession;
            string menuLayerId = _layerId;

            _sourceMenu.Items.Add(new ToolStripSeparator());
            ICollection<string> selection = _owner.PatternPainterForHost.TrackSelectionFor(menuLayerId);
            if (selection.Count > 1)
            {
                int start;
                bool contiguous = SvLayerTrack.TryFindSelection(tracks, selection, true, out start);
                var merge = new ToolStripMenuItem(L.T("合并为一层", "Merge into One Layer")) { Enabled = contiguous };
                merge.Click += delegate { ApplyLayerGroupAction(menuSession, menuLayerId, selection, 0); };
                _sourceMenu.Items.Add(merge);
                var collapse = new ToolStripMenuItem(L.T("收起为一组", "Collapse into a Group")) { Enabled = contiguous };
                collapse.Click += delegate { ApplyLayerGroupAction(menuSession, menuLayerId, selection, 1); };
                _sourceMenu.Items.Add(collapse);
            }
            if (track.IsGroup)
            {
                var expand = new ToolStripMenuItem(L.T("展开图层组", "Expand Layer Group"));
                expand.Click += delegate { ApplyLayerGroupAction(menuSession, menuLayerId, selection, 2); };
                _sourceMenu.Items.Add(expand);
            }
            ToolStripMenuItem left = new ToolStripMenuItem(L.T("图层左移一位", "Move Layer Left"));
            left.Enabled = canLeft;
            if (canLeft) left.Click += delegate { ApplyLayerAction(menuSession, menuLayerId, -1, L.T("已左移图层", "Layer moved left")); };
            _sourceMenu.Items.Add(left);

            ToolStripMenuItem right = new ToolStripMenuItem(L.T("图层右移一位", "Move Layer Right"));
            right.Enabled = canRight;
            if (canRight) right.Click += delegate { ApplyLayerAction(menuSession, menuLayerId, 1, L.T("已右移图层", "Layer moved right")); };
            _sourceMenu.Items.Add(right);

            ToolStripMenuItem del = new ToolStripMenuItem(L.T("删除空图层", "Delete Empty Layer"));
            del.Enabled = canDelete;
            if (canDelete) del.Click += delegate { ApplyLayerAction(menuSession, menuLayerId, 0, L.T("已删除空图层", "Empty layer deleted")); };
            _sourceMenu.Items.Add(del);
        }

        void ApplyLayerGroupAction(SvBarEditSession session, string trackId, ICollection<string> selection, int action)
        {
            string error, result = "";
            bool ok = action == 0 ? session.MergeLayers(selection, out result, out error)
                : action == 1 ? session.CollapseLayers(selection, out result, out error)
                : session.ExpandLayerGroup(trackId, out error);
            if (!ok || !session.TryCommit(out error))
            {
                if (action == 0)
                    MessageBox.Show(_owner, error, L.T("无法合并图层", "Could Not Merge Layers"), MessageBoxButtons.OK, MessageBoxIcon.Error);
                else _owner.SetPatternEditStatus(error, true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.PatternPainterForHost.SelectTrackAfterGroupAction(result);
            _owner.SetPatternEditStatus(action == 0 ? L.T("已合并图层", "Layers merged") : action == 1 ? L.T("已收起图层组", "Layer group collapsed") : L.T("已展开图层组", "Layer group expanded"), false);
        }

        void ApplyLayerAction(SvBarEditSession session, string layerId, int action, string successText)
        {
            ClearLayerSession();
            if (session == null || string.IsNullOrEmpty(layerId)) return;
            string error = "";
            bool changed;
            if (action == -1 || action == 1)
                changed = session.MoveLayerOne(layerId, action, out error);
            else
                changed = session.DeleteEmptyLayer(layerId, out error);
            if (!changed || !session.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("图层操作失败：", "Could not update the layer: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(successText, false);
        }
    }

    internal sealed partial class MainFormPatternPainter
    {
        internal void SelectTrackAfterGroupAction(string id) { SelectTrack(id); }

        internal Func<DialogResult> ConfirmMixedGroupEyeForTest { get; set; }

        void ToggleLayerGroupFromHeader(PatternTrack track)
        {
            Doc project = _owner.SvTrackProject;
            BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (project == null || target == null || provider == null) return;
            var session = new SvBarEditSession(project, target.Id, provider);
            bool desired = !track.Visible;
            if (track.MixedVisibility)
            {
                DialogResult answer = ConfirmMixedGroupEyeForTest == null
                    ? ParticipationDialog.Show(_owner,L.T("统一图层组可见状态", "Layer Group Visibility"),L.T("组内图层的可见状态不同。", "Some layers in this group are visible and others are hidden."),L.T("全部显示", "Show All"),L.T("全部隐藏", "Hide All"))
                    : ConfirmMixedGroupEyeForTest();
                if (answer != DialogResult.Yes && answer != DialogResult.No) return;
                desired = answer == DialogResult.Yes;
            }
            string error;
            if (!session.SetLayerGroupVisible(track.TrackId, desired, out error) || !session.TryCommit(out error))
            { _owner.SetPatternEditStatus(error, true); return; }
            _owner.RefreshSvTrackHost();
            _owner.SetPatternEditStatus(desired ? L.T("组内图层已全部显示", "All layers in the group are visible") : L.T("组内图层已全部隐藏", "All layers in the group are hidden"), false);
        }
        void ToggleLayerVisibleFromHeader(PatternTrack track)
        {
            if (track == null || track.Kind != PatternTrackKind.Layer) return;
            Doc project = _owner.SvTrackProject;
            BeatmapDoc target = _owner.SvTrackCurrentBeatmap;
            if (project == null || target == null || target.SvUnsupported) return;
            SvLayerData layer = null;
            if (target.SvLayers != null)
            {
                for (int i = 0; i < target.SvLayers.Count; i++)
                {
                    SvLayerData candidate = target.SvLayers[i];
                    if (candidate != null && string.Equals(candidate.Id, track.TrackId, StringComparison.Ordinal))
                    { layer = candidate; break; }
                }
            }
            if (layer == null) return;
            ISvBarEditProvider provider = _owner.CreateSvTrackEditProvider();
            if (provider == null)
            {
                _owner.SetPatternEditStatus(L.T("编辑目标已失效", "The edit target is no longer available."), true);
                return;
            }
            SvBarEditSession session = new SvBarEditSession(project, target.Id, provider);
            bool desired = !layer.Visible;
            string error = "";
            if (!session.SetLayerVisible(layer.Id, desired, out error) || !session.TryCommit(out error))
            {
                _owner.SetPatternEditStatus(L.T("图层开关失败：", "Could not change layer visibility: ") + (string.IsNullOrEmpty(error) ? L.T("未知错误", "Unknown error") : error), true);
                return;
            }
            if (!desired && (_draggingBar || _creatingBar)) ReleaseDraftAndCapture();
            _hoverBarId = "";
            HideTip();
            _owner.SetPatternEditStatus(desired ? L.T("图层已纳入合成", "Layer included in output") : L.T("图层已退出合成", "Layer excluded from output"), false);
            InvalidatePattern();
        }

        // 当前 project/target 下解析 bar 所属层；bar 不存在/目标失效返回 false。
        bool FindBarLayerNow(string barId, out string layerId, out string error)
        {
            layerId = "";
            error = "";
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            if (target == null) { error = L.T("编辑目标已失效", "The edit target is no longer available."); return false; }
            if (target.SvUnsupported) { error = L.T("未知 SV 数据版本，只读", "Unsupported SV data version (read-only)"); return false; }
            if (target.SvLayers != null)
            {
                for (int i = 0; i < target.SvLayers.Count; i++)
                {
                    SvLayerData layer = target.SvLayers[i];
                    if (layer == null || layer.Bars == null) continue;
                    for (int j = 0; j < layer.Bars.Count; j++)
                    {
                        SvBarData bar = layer.Bars[j];
                        if (bar != null && string.Equals(bar.Id, barId, StringComparison.Ordinal))
                        {
                            layerId = layer.Id ?? "";
                            return true;
                        }
                    }
                }
            }
            error = L.T("长条已不存在或目标已变化", "The mapping was removed or its edit target has changed.");
            return false;
        }

        bool IsLayerVisibleNow(string layerId, out string error)
        {
            error = "";
            BeatmapDoc target = _owner == null ? null : _owner.SvTrackCurrentBeatmap;
            if (target == null) { error = L.T("编辑目标已失效", "The edit target is no longer available."); return false; }
            if (target.SvUnsupported) { error = L.T("未知 SV 数据版本，只读", "Unsupported SV data version (read-only)"); return false; }
            if (target.SvLayers != null)
            {
                for (int i = 0; i < target.SvLayers.Count; i++)
                {
                    SvLayerData layer = target.SvLayers[i];
                    if (layer != null && string.Equals(layer.Id, layerId, StringComparison.Ordinal))
                    {
                        if (!layer.Visible) { error = L.T("图层已隐藏，不能写入", "Show the layer before editing it."); return false; }
                        return true;
                    }
                }
            }
            error = L.T("图层已不存在或目标已变化", "The layer was removed or its edit target has changed.");
            return false;
        }

        bool CanWriteBarNow(string barId, out string layerId, out string error)
        {
            layerId = "";
            if (!FindBarLayerNow(barId, out layerId, out error)) return false;
            return IsLayerVisibleNow(layerId, out error);
        }
    }
}
