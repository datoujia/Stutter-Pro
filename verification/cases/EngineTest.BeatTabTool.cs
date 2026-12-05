using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void TestPerTabTool()
        {
            TestNewPageDefaultLayer();
            string path = Path.Combine(Path.GetTempPath(), "editing-tools.svproj");
            using (var form = new MainForm())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-20000, -20000);
                form.ShowInTaskbar = false;
                form.Show();
                form.SwitchView(MainForm.EditorView.Beatmap);
                OaCall(form, "NewBeatmapTab");
                var bar = (MappingToolBar)Field(form, "_mappingTools", OaPrivate);
                var preview = (BeatmapPreview)Field(form, "_beatmapPreview", OaPrivate);
                var project = form.SvTrackProject;
                int first = project.ActiveBeatmapTab;
                string firstId = project.BeatmapTabs[first].BeatmapId;
                Check("tool: new blank page uses the selection pointer",
                    form.MappingTool == SvMappingTool.SelectEdit && bar.Mode == MappingToolMode.SelectEdit, "");
                project.Dirty = false;
                ((Button)bar.Controls.Cast<Control>().Single(c => c.Text == "Note")).PerformClick();
                Check("tool: toolbar click marks its page and project",
                    project.Dirty && project.FindBeatmapById(firstId).EditorTool == SvMappingTool.Note, "");
                string chart = Path.GetFullPath(SampleChartPath);
                Check("tool: importing a chart into that page retains the selected tool",
                    (bool)OaCall(form, "LoadBeatmapFile", chart) && preview.HasBeatmap &&
                    form.MappingTool == SvMappingTool.Note && project.FindBeatmapById(firstId).EditorTool == SvMappingTool.Note, "");
                OaCall(form, "NewBeatmapTab");
                int second = project.ActiveBeatmapTab;
                string secondId = project.BeatmapTabs[second].BeatmapId;
                Check("tool: adding a page after Note starts with the pointer",
                    form.MappingTool == SvMappingTool.SelectEdit && bar.Mode == MappingToolMode.SelectEdit, "");
                form.SetMappingTool(SvMappingTool.LayoutAdjustment);
                OaCall(form, "SwitchBeatmapTab", first);
                Check("tool: switching restores the page, toolbar and preview pointer",
                    form.MappingTool == SvMappingTool.Note && bar.Mode == MappingToolMode.Note &&
                    !preview.LayoutAdjustmentActive && (SvMappingTool)Field(preview,"_noteTool",OaPrivate) == SvMappingTool.Note, "");
                OaCall(form, "DuplicateBeatmapTab", first);
                Check("tool: a newly copied page starts independently with the pointer",
                    form.MappingTool == SvMappingTool.SelectEdit && project.FindBeatmapById(firstId).EditorTool == SvMappingTool.Note, "");
                int restore = project.BeatmapTabs.FindIndex(t => t.BeatmapId == secondId);
                OaCall(form, "SwitchBeatmapTab", restore);
                Check("tool: layout adjustment resumes only on its own page",
                    preview.LayoutAdjustmentActive && bar.Mode == MappingToolMode.LayoutAdjustment, "");
                OaCall(form, "ReorderBeatmapTab", restore, 0);
                Check("tool: reordering retains the original active page and its pointer",
                    project.BeatmapTabs[project.ActiveBeatmapTab].BeatmapId == secondId &&
                    preview.LayoutAdjustmentActive && project.FindBeatmapById(firstId).EditorTool == SvMappingTool.Note, "");
                project.Path = path;
                Check("tool: save project through its normal command", (bool)OaCall(form, "SaveDoc", false), "");
                OaCall(form, "NewDoc");
                Check("tool: a different project opens with its own pointer", form.MappingTool == SvMappingTool.SelectEdit, "");
                OaCall(form, "SwitchDoc", ((System.Collections.Generic.List<Doc>)Field(form, "_docs", OaPrivate)).IndexOf(project));
                Check("tool: returning from another project retains the active tool", preview.LayoutAdjustmentActive, "");
                var saved = ProjectFile.Load(path);
                Check("tool: each saved page retains its own tool",
                    saved.FindBeatmapById(firstId).EditorTool == SvMappingTool.Note &&
                    saved.FindBeatmapById(secondId).EditorTool == SvMappingTool.LayoutAdjustment, "");
                // Open the saved model in a fresh form so restoration cannot reuse the old controls.
                using (var reopened = new MainForm())
                {
                    OaCall(reopened, "OpenPath", path);
                    OaCall(reopened, "ApplyUi");
                    reopened.SwitchView(MainForm.EditorView.Beatmap);
                    Check("tool: reopening binds the active saved tool without marking the project dirty",
                        reopened.MappingTool == SvMappingTool.LayoutAdjustment && !reopened.SvTrackProject.Dirty, "");
                }
                string contents = File.ReadAllText(path);
                File.WriteAllText(path, contents.Replace(";edittool=Note", ";edittool=unknown"));
                Check("tool: an unrecognized stored tool falls back to the pointer",
                    ProjectFile.Load(path).FindBeatmapById(firstId).EditorTool == SvMappingTool.SelectEdit, "");
                File.WriteAllText(path, contents.Replace(";edittool=Note", "").Replace(";edittool=LayoutAdjustment", ""));
                Check("tool: older project pages without a stored tool use the pointer",
                    ProjectFile.Load(path).Beatmaps.All(page => page.EditorTool == SvMappingTool.SelectEdit), "");
            }
        }

        static void TestNewPageDefaultLayer()
        {
            string path = Path.Combine(Path.GetTempPath(), "empty-layer-pages.svproj");
            string pageId;
            using (var form = new MainForm())
            {
                Doc project = form.SvTrackProject;
                BeatmapDoc first = project.CurrentBeatmap;
                Check("layer: a new project starts with one visible empty user layer",
                    first != null && first.SvLayers.Count == 1 && first.SvLayers[0].Name == "图层1"
                    && first.SvLayers[0].Visible && first.SvLayers[0].Order == 0
                    && first.SvLayers[0].MappingItemCount == 0 && !project.Dirty, "");
                string originalLayer = first.SvLayers[0].Id;
                form.SwitchView(MainForm.EditorView.Beatmap);
                OaCall(form, "NewBeatmapTab");
                BeatmapDoc page = project.FindBeatmapById(project.BeatmapTabs[project.ActiveBeatmapTab].BeatmapId);
                pageId = page.Id;
                Check("layer: the plus command creates an independent default layer",
                    page.SvLayers.Count == 1 && page.SvLayers[0].Name == "图层1"
                    && page.SvLayers[0].Id != originalLayer && page.SvLayers[0].MappingItemCount == 0, "");
                string layerId = page.SvLayers[0].Id;
                string chart = Path.GetFullPath(SampleChartPath);
                Check("layer: import keeps the newly created layer without adding another",
                    (bool)OaCall(form, "LoadBeatmapFile", chart) && page.SvLayers.Count == 1
                    && page.SvLayers[0].Id == layerId, "");
                string error;
                var edit = new SvBarEditSession(project, page.Id, form.CreateSvTrackEditProvider());
                Check("layer: the default layer can be removed through the normal transaction",
                    edit.DeleteEmptyLayer(layerId, out error) && edit.TryCommit(out error) && page.SvLayers.Count == 0, error);
                Check("layer: undo restores the default layer as the prior user state",
                    form.TryUndoBeatmapEdit() && page.SvLayers.Count == 1 && page.SvLayers[0].Id == layerId, "");
                edit = new SvBarEditSession(project, page.Id, form.CreateSvTrackEditProvider());
                Check("layer: the last layer may be removed again",
                    edit.DeleteEmptyLayer(layerId, out error) && edit.TryCommit(out error), error);
                OaCall(form, "SwitchBeatmapTab", 0);
                OaCall(form, "SwitchBeatmapTab", 1);
                Check("layer: switching pages preserves an intentionally empty layer collection", page.SvLayers.Count == 0, "");
                OaCall(form, "DuplicateBeatmapTab", 1);
                Check("layer: copying an existing empty page preserves its empty layer collection",
                    project.CurrentBeatmap.SvLayers.Count == 0, "");
                ProjectFile.Save(project, path);
            }
            using (var reopened = new MainForm())
            {
                OaCall(reopened, "OpenPath", path);
                OaCall(reopened, "ApplyUi");
                reopened.SwitchView(MainForm.EditorView.Beatmap);
                Check("layer: reopening an existing empty page does not seed another layer",
                    reopened.SvTrackProject.FindBeatmapById(pageId).SvLayers.Count == 0
                    && reopened.SvTrackProject.CurrentBeatmap.SvLayers.Count == 0 && !reopened.SvTrackProject.Dirty, "");
            }
            Doc legacy = new Doc(); legacy.Sheets.Add(new Sheet("legacy"));
            ProjectFile.Save(legacy, path);
            using (var reopened = new MainForm())
            {
                OaCall(reopened, "OpenPath", path);
                OaCall(reopened, "ApplyUi");
                Check("layer: opening an older project without page records preserves its empty state",
                    reopened.SvTrackProject.CurrentBeatmap.SvLayers.Count == 0 && !reopened.SvTrackProject.Dirty, "");
            }
        }
    }
}
