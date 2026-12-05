using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void CheckLayerGroups()
        {
            string fixture = T299CreateFixture();
            T297Ctx c = fixture == null ? null : T298CreateContext(fixture);
            if (c == null) { Check("layer groups fixture", false, ""); return; }
            try
            {
                const string a = "t299-layer-a", b = "t299-layer-b", empty = "t299-layer-empty";
                string[] ids = { a, b };
                T303Refresh(c, 300);
                GroupPointer(c, PreviewPatternPointerKind.Down, T299FindTrack(c, a).HeaderTitleRect);
                GroupPointer(c, PreviewPatternPointerKind.Down, T299FindTrack(c, b).HeaderTitleRect, true);
                Check("Ctrl adds a second selected track", c.Prod.TrackSelectionFor(a).Count == 2, "");
                GroupPointer(c, PreviewPatternPointerKind.Down, T299FindTrack(c, b).HeaderDragHandleRect);
                Check("dragging the second handle starts a two-track drag", c.Prod.HeaderDragActiveForTest, "");
                GroupPointer(c, PreviewPatternPointerKind.Move, T299FindTrack(c, empty).HeaderDragHandleRect);
                GroupPointer(c, PreviewPatternPointerKind.Up, T299FindTrack(c, empty).HeaderDragHandleRect);
                Check("adjacent layers move in one block, keep order, and undo in one step",
                    string.Join(",", T299LayerIds(c)) == empty + "," + a + "," + b
                    && c.Mf.TryUndoBeatmapEdit() && string.Join(",", T299LayerIds(c)) == a + "," + b + "," + empty, "");

                string error, groupId, merged;
                var overlap = new SvBarEditSession(c.Project, c.Doc.Id, c.Mf.CreateSvTrackEditProvider());
                Check("layer group overlap fixture", overlap.ChangeBarTimes("t299-bar-b", 150, 350, out error)
                    && overlap.SetLayerVisible(b, false, out error) && overlap.TryCommit(out error), error);
                var rejected = new SvBarEditSession(c.Project, c.Doc.Id, c.Mf.CreateSvTrackEditProvider());
                Check("overlapping spans reject merge even when a layer is hidden", !rejected.MergeLayers(ids, out merged, out error)
                    && error.Contains("重叠") && !rejected.HasChanges, error);
                string baseline = T307Sig(T307RuntimeBuild(c, "before layer group"));
                T303Refresh(c, 300);
                GroupPointer(c, PreviewPatternPointerKind.Down, T299FindTrack(c, a).HeaderTitleRect);
                GroupPointer(c, PreviewPatternPointerKind.Down, T299FindTrack(c, b).HeaderTitleRect, true);
                bool selected;
                ContextMenuStrip menu = T299OpenLayerMenu(c, a, out selected);
                ToolStripMenuItem collapse = T299FindMenu(menu, "收起为一组");
                Check("adjacent title selection offers both group actions", selected && collapse != null && collapse.Enabled
                    && T299FindMenu(menu, "合并为一层").Enabled, "");
                T299ClickMenu(menu, collapse);
                groupId = c.Doc.SvLayers[0].TrackGroupId;
                var tracks = SvLayerTrack.Collect(c.Doc.SvLayers);
                T303Refresh(c, 300);
                PatternTrack group = T299FindTrack(c, groupId);
                Check("collapse shows a read-only mixed-eye track with a projected range", tracks.Count == 2 && tracks[0].Count == 2
                    && group != null && group.FullTitle == "图层组1" && !group.EditableBody && group.MixedVisibility
                    && T304Label(c, groupId) != null && T299FindTrack(c, b) == null, "");
                Check("collapse does not alter final composition", T307Sig(T307RuntimeBuild(c, "collapsed")) == baseline, "");

                string path = Path.Combine(Path.GetTempPath(), "layer-group-roundtrip.svproj");
                ProjectFile.Save(c.Project, path);
                BeatmapDoc reopened = ProjectFile.Load(path).Beatmaps[0];
                Check("saved group preserves ordered child identities, ranges and eyes",
                    reopened.SvLayers[0].TrackGroupId == groupId && reopened.SvLayers[1].TrackGroupId == groupId
                    && reopened.SvLayers[1].Id == b && reopened.SvLayers[1].Bars[0].StartMs == 150
                    && reopened.SvLayers[0].Visible && !reopened.SvLayers[1].Visible, "");

                int prompts = 0;
                c.Prod.ConfirmMixedGroupEyeForTest = delegate { prompts++; return DialogResult.Cancel; };
                T313ClickHeader(c, groupId, PatternHeaderButtonKind.Visible);
                Check("mixed eye cancel preserves child flags", prompts == 1 && !c.Doc.SvLayers[1].Visible, "");
                c.Prod.ConfirmMixedGroupEyeForTest = delegate { prompts++; return DialogResult.Yes; };
                T313ClickHeader(c, groupId, PatternHeaderButtonKind.Visible);
                T303Refresh(c, 300);
                CompositeResult local;
                bool hasUpper = false;
                if (SvCompositeAdapter.TryComposeLayerGroup(c.Project, c.Doc, c.Pv.Chart, SvLayerTrack.Collect(c.Doc.SvLayers)[0],
                    out local, out error))
                    foreach (CompositeEvent item in local.EffectiveEvents)
                        if (item.LayerId == b && item.TimeMs == 150) hasUpper = true;
                Check("mixed eye applies to all children and local composition includes the upper layer",
                    prompts == 2 && c.Doc.SvLayers[1].Visible && !T299FindTrack(c, groupId).MixedVisibility && hasUpper, error);
                c.Prod.ConfirmMixedGroupEyeForTest = null;

                GroupPointer(c, PreviewPatternPointerKind.Down, T299FindTrack(c, groupId).HeaderDragHandleRect);
                GroupPointer(c, PreviewPatternPointerKind.Move, T299FindTrack(c, empty).HeaderDragHandleRect);
                GroupPointer(c, PreviewPatternPointerKind.Up, T299FindTrack(c, empty).HeaderDragHandleRect);
                Check("collapsed group moves as one visible track", string.Join(",", T299LayerIds(c)) == empty + "," + a + "," + b, "");
                T303Refresh(c, 300);
                menu = T299OpenLayerMenu(c, groupId, out selected);
                Check("expand menu restores the original child tracks at the moved position",
                    T299ClickMenu(menu, T299FindMenu(menu, "展开图层组"))
                    && c.Doc.SvLayers[1].Id == a && c.Doc.SvLayers[2].Id == b
                    && c.Doc.SvLayers[1].TrackGroupId.Length == 0 && c.Doc.SvLayers[2].TrackGroupId.Length == 0, "");

                var touching = new SvBarEditSession(c.Project, c.Doc.Id, c.Mf.CreateSvTrackEditProvider());
                Check("touching merge fixture", touching.ChangeBarTimes("t299-bar-b", 200, 350, out error)
                    && touching.TryCommit(out error), error);
                var accepted = new SvBarEditSession(c.Project, c.Doc.Id, c.Mf.CreateSvTrackEditProvider());
                Check("touching bars merge without losing their identities or source rules", accepted.MergeLayers(ids, out merged, out error)
                    && accepted.TryCommit(out error) && merged == a && c.Doc.SvLayers.Count == 2
                    && c.Doc.SvLayers[1].Bars[1].Id == "t299-bar-b" && c.Doc.SvLayers[1].Bars[1].LayerId == a
                    && c.Doc.SvLayers[1].Bars[1].RuleOverride == SvRuleKind.Restore && c.Mf.TryUndoBeatmapEdit()
                    && c.Doc.SvLayers.Count == 3, error);
            }
            finally { T298Cleanup(c, fixture); }
        }

        static void GroupPointer(T297Ctx c, PreviewPatternPointerKind kind, Rectangle bounds, bool control = false)
        {
            Point point = T313HeaderCenter(bounds);
            point.Offset(-c.Prod.ScrollOffset, 0);
            c.Prod.TryHandlePointer(new PreviewPatternPointerEvent { Kind = kind, Buttons = MouseButtons.Left,
                Location = point, PatternHit = true, Control = control });
        }
    }
}
