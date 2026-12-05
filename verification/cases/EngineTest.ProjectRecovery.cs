using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StutterPro
{
    static partial class EngineTest
    {
        static void VerifyProjectRecovery(string directory)
        {
            string original = Path.Combine(directory, "恢复测试原件.svproj");
            string chartPath = Path.Combine(directory, "恢复测试.osu");
            string chartText = OaChart("0,500,4,1,0,80,1,0", "64,192,531,1,0,0:0:0:0:");
            File.WriteAllText(chartPath, chartText);
            ProjectFile.Save(new Doc(), original);
            byte[] originalBytes = File.ReadAllBytes(original);

            // Dispose releases the session lock without sending a normal close/discard confirmation.
            using (var editor = new MainForm(true))
            {
                editor.Show();
                editor.OpenProjectPaths(new[] { original });
                Check("recovery: production input loads the chart fixture", editor.LoadBeatmapFile(chartPath), "");
                Doc project = editor.SvTrackProject;
                ((TextBox)Field(editor, "_notes", OaPrivate)).Text = "named dirty project";
                BeatmapDoc chart = project.CurrentBeatmap;
                var layer = new SvLayerData("recovery-layer", "恢复验证", chart.SvLayers.Count, true, SvRuleKind.Restore);
                chart.SvLayers.Add(layer);
                var group = new SvMappingGroupData("recovery-group", project.Current.Id, "验证组");
                chart.SvMappingGroups.Add(group);
                layer.Bars.Add(new SvBarData("recovery-mapping", layer.Id, project.Current.Id, 531, 1031)
                    { MappingGroupId = group.Id });

                OaCall(editor, "NewDoc");
                editor.SvTrackProject.Current.Name = "草稿甲";
                ((TextBox)Field(editor, "_notes", OaPrivate)).Text = "unnamed one";
                OaCall(editor, "NewDoc");
                editor.SvTrackProject.Current.Name = "草稿乙";
                ((TextBox)Field(editor, "_notes", OaPrivate)).Text = "unnamed two";
                OaCall(editor, "NewDoc");
                bool completed = RunRecoveryInterval(editor);
                Check("recovery: periodic capture writes only dirty projects and keeps live drafts exclusive",
                    completed && Directory.GetFiles(ProjectRecovery.DirectoryPath, "*.draft").Length == 3 &&
                    ProjectRecovery.FindAvailable().Count == 0, "");
                Check("recovery: periodic capture leaves the original file and document save state intact",
                    originalBytes.SequenceEqual(File.ReadAllBytes(original)) && project.Path == original && project.Dirty, "");

                var records = (Dictionary<Doc, ProjectRecovery>)Field(editor, "_projectRecoveries", OaPrivate);
                string draftPath = (string)Field(records[project], "_path", OaPrivate);
                string blocker = draftPath + ".tmp";
                byte[] lastDraft = File.ReadAllBytes(draftPath);
                OaCall(editor, "SwitchDoc", 0);
                ((TextBox)Field(editor, "_notes", OaPrivate)).Text = "named project after recovery retry";
                var warning = (Label)Field(editor, "_projectRecoveryStatus", OaPrivate);
                Directory.CreateDirectory(blocker);
                bool failedInterval;
                try { failedInterval = RunRecoveryInterval(editor); }
                finally { Directory.Delete(blocker); }
                Check("recovery: an unwritable draft shows a nonmodal warning and preserves the last good copy",
                    failedInterval && warning.Visible && warning.Bounds.Left >= ((Label)Field(editor, "_status", OaPrivate)).Bounds.Right &&
                    lastDraft.SequenceEqual(File.ReadAllBytes(draftPath)) && project.Dirty, warning.Bounds.ToString());
                bool nextInterval = RunRecoveryInterval(editor);
                Check("recovery: the next interval retries the write and clears the warning on success",
                    nextInterval && !warning.Visible && !lastDraft.SequenceEqual(File.ReadAllBytes(draftPath)), "");
            }
            File.Delete(chartPath);

            Guid namedKey;
            using (var reopened = new MainForm(true))
            {
                DataGridView candidates = ShowRecoveryList(reopened);
                var entries = candidates.Rows.Cast<DataGridViewRow>().Select(row => (ProjectRecoveryEntry)row.Tag).ToArray();
                var named = entries.Single(item => item.OriginalPath == original);
                namedKey = named.Id;
                Check("recovery: the list identifies multiple distinct unnamed projects",
                    entries.Length == 3 && entries.Count(item => item.OriginalPath == null) == 2 &&
                    entries.Any(item => item.Description.Contains("草稿甲")) && entries.Any(item => item.Description.Contains("草稿乙")), "");
                OpenRecoveryRows(reopened, candidates, entry => entry.Id == namedKey || entry.Description.Contains("草稿乙"));
                var docs = (List<Doc>)Field(reopened, "_docs", OaPrivate);
                Doc recovered = docs.Single(doc => doc.Current.Notes == "named project after recovery retry");
                BeatmapDoc chart = recovered.CurrentBeatmap;
                Check("recovery: multiple selected projects open as separate dirty copies, leaving others available",
                    docs.Count == 2 && docs.All(doc => doc.Dirty && doc.Path == null) &&
                    docs.Any(doc => doc.Current.Notes == "unnamed two") && ProjectRecovery.FindAvailable().Count == 1, "");
                Check("recovery: the embedded chart, mapping and stable source survive a missing .osu file",
                    chart != null && chart.ChartText.Contains("64,192,531") && chart.ChartPath == chartPath &&
                    chart.SvMappingGroups.Single().SourceSheetId == recovered.Current.Id &&
                    chart.SvLayers.SelectMany(layer => layer.Bars).Single().MappingGroupId == "recovery-group", "");

                OaCall(reopened, "SwitchDoc", docs.IndexOf(recovered));
                ((TextBox)Field(reopened, "_notes", OaPrivate)).Text = "recovered project edited again";
                bool shutdown = (bool)OaCall(reopened, "ConfirmExit", new FormClosingEventArgs(CloseReason.WindowsShutDown, false));
                Check("recovery: production shutdown publishes the newest edit without overwriting the original",
                    shutdown && originalBytes.SequenceEqual(File.ReadAllBytes(original)), "");
            }

            using (var reopened = new MainForm(true))
            {
                DataGridView candidates = ShowRecoveryList(reopened);
                Check("recovery: a second interruption keeps the same three project identities", candidates.Rows.Count == 3, "");
                OpenRecoveryRows(reopened, candidates, entry => entry.Id == namedKey || entry.Description.Contains("草稿乙"));
                var docs = (List<Doc>)Field(reopened, "_docs", OaPrivate);
                Doc recovered = docs.Single(doc => doc.Current.Notes == "recovered project edited again");
                string detail;
                bool canceled = T295CloseWithOwnMessageBox(reopened, T295IDCANCEL, 3500, out detail);
                Check("recovery: canceling exit keeps both drafts and the editor open", canceled && !reopened.IsDisposed &&
                    Directory.GetFiles(ProjectRecovery.DirectoryPath, "*.draft").Length == 3, detail);

                OaCall(reopened, "SwitchDoc", docs.IndexOf(recovered));
                string copyPath = Path.Combine(directory, "恢复副本.svproj");
                recovered.Path = copyPath; // Isolated destination standing in for Save As dialog selection.
                bool saved = (bool)OaCall(reopened, "SaveDoc", false);
                Check("recovery: saving a copy removes its draft and leaves the original unchanged",
                    saved && ProjectFile.Load(copyPath).Current.Notes == "recovered project edited again" &&
                    originalBytes.SequenceEqual(File.ReadAllBytes(original)) &&
                    Directory.GetFiles(ProjectRecovery.DirectoryPath, "*.draft").Length == 2, "");

                bool discarded = T295CloseWithOwnMessageBox(reopened, T295IDNO, 3500, out detail);
                Check("recovery: confirmed discard removes only loaded unsaved drafts", discarded && reopened.IsDisposed &&
                    ProjectRecovery.FindAvailable().Single().Description.Contains("草稿甲"), detail);
            }

            try { throw new InvalidOperationException("project recovery crash log probe"); }
            catch (InvalidOperationException ex) { CrashLog.Write("RecoveryTest", ex, true); }
            string log = File.ReadAllText(Directory.GetFiles(Path.Combine(Store.Dir(), "crashes"), "*.log").Single());
            Check("recovery: fatal logging records time, process, exception and stack under the isolated application data",
                log.Contains("UTC:") && log.Contains("PID:") && log.Contains("Terminating: True") &&
                log.Contains("InvalidOperationException: project recovery crash log probe") && log.Contains("VerifyProjectRecovery"), "");
        }

        static bool RunRecoveryInterval(MainForm form)
        {
            OaCall(form, "CaptureRecoveryProjects", false);
            var publish = (Task)Field(form, "_projectRecoveryWrite", OaPrivate);
            bool completed = publish != null && publish.Wait(5000);
            Application.DoEvents();
            return completed;
        }

        static DataGridView ShowRecoveryList(MainForm form)
        {
            form.Show();
            Application.DoEvents();
            var navigator = (Control)Field(form, "_projectNavigation", OaPrivate);
            NavigationButtonFor(navigator, "恢复未保存草稿").PerformClick();
            return (DataGridView)Field(form, "_navigationProjects", OaPrivate);
        }

        static void OpenRecoveryRows(MainForm form, DataGridView candidates, Predicate<ProjectRecoveryEntry> choose)
        {
            foreach (DataGridViewRow row in candidates.Rows) row.Selected = choose((ProjectRecoveryEntry)row.Tag);
            ((Button)Field(form, "_navigationOpen", OaPrivate)).PerformClick();
        }
    }
}
