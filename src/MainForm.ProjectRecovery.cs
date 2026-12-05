using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        readonly Dictionary<Doc, ProjectRecovery> _projectRecoveries = new Dictionary<Doc, ProjectRecovery>();
        HashSet<Doc> _failedProjectRecoveries = new HashSet<Doc>();
        Label _projectRecoveryStatus;
        Timer _projectRecoveryTimer;
        Task _projectRecoveryWrite;
        long _projectRecoverySequence, _projectRecoveryStatusSequence;

        void StartProjectRecovery()
        {
            _projectRecoveryStatus = new Label
            {
                Text = L.T("恢复副本写入失败 · 请手动保存，系统将重试", "Recovery copy failed · Save manually; Stutter Pro will retry"),
                Font = Ui.SmallFont,
                ForeColor = Ui.Warn,
                Dock = DockStyle.Right,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                Padding = new Padding(Ui.S(8), 0, Ui.S(4), 0),
                Visible = false
            };
            _status.Parent.Controls.Add(_projectRecoveryStatus);
            _projectRecoveryTimer = new Timer { Interval = 60000 };
            _projectRecoveryTimer.Tick += delegate { CaptureRecoveryProjects(false); };
            _projectRecoveryTimer.Start();
        }

        void CaptureRecoveryProjects(bool immediate)
        {
            if (IsDisposed || Disposing || _busy || _docs.Count == 0) return;
            if (!immediate && _projectRecoveryWrite != null && !_projectRecoveryWrite.IsCompleted) return;

            var failures = new HashSet<Doc>();
            var snapshots = new List<Action>();
            long sequence = ++_projectRecoverySequence;
            foreach (Doc project in _docs)
            {
                if (!project.Dirty) continue;
                try
                {
                    if (ReferenceEquals(project, Current) && ReferenceEquals(project, _beatmapTabsOwner))
                    {
                        // 只收取已生效的数据。定时器无需提交行内输入或改变焦点。
                        CaptureUi();
                        if (_baseBpmBox == null || !_baseBpmBox.Focused) CaptureActiveBeatmapStateToDoc();
                        SyncBeatmapTabsToDoc();
                    }
                    ProjectRecovery recovery;
                    if (!_projectRecoveries.TryGetValue(project, out recovery))
                    {
                        recovery = ProjectRecovery.Create(project.Path);
                        _projectRecoveries.Add(project, recovery);
                    }
                    BeatmapDoc page = project.CurrentBeatmap;
                    string description = project.Current.Name;
                    if (page != null) description += " · " + page.Name;
                    string snapshot = ProjectFile.Serialize(project);
                    snapshots.Add(delegate
                    {
                        try { recovery.Write(sequence, description, snapshot); }
                        catch (IOException) { failures.Add(project); }
                        catch (UnauthorizedAccessException) { failures.Add(project); }
                    });
                }
                catch (InvalidDataException) { failures.Add(project); }
                catch (IOException) { failures.Add(project); }
                catch (UnauthorizedAccessException) { failures.Add(project); }
            }

            // 项目模型只在界面线程读取，后台写入从这里取得的完整快照。
            Action report = delegate { UpdateProjectRecoveryStatus(sequence, failures); };
            Action publish = delegate
            {
                foreach (Action snapshot in snapshots) snapshot();
                if (immediate) report();
                else if (IsHandleCreated)
                {
                    try { BeginInvoke(report); }
                    catch (InvalidOperationException) { }   // 写入期间主窗已经关闭。
                }
            };
            if (immediate) publish();
            else if (snapshots.Count == 0) report();
            else _projectRecoveryWrite = Task.Run(publish);
        }

        void UpdateProjectRecoveryStatus(long sequence, HashSet<Doc> failures)
        {
            if (IsDisposed || Disposing || sequence < _projectRecoveryStatusSequence) return;
            _projectRecoveryStatusSequence = sequence;
            failures.RemoveWhere(project => !project.Dirty || !_docs.Contains(project));
            _failedProjectRecoveries = failures;
            RefreshProjectRecoveryStatus();
        }

        void RefreshProjectRecoveryStatus()
        {
            if (_projectRecoveryStatus != null) _projectRecoveryStatus.Visible = _failedProjectRecoveries.Count > 0;
        }

        bool OpenRecoveryProject(ProjectRecoveryEntry entry)
        {
            ProjectRecovery recovery = null;
            Doc project;
            try
            {
                recovery = ProjectRecovery.Claim(entry);
                project = recovery.LoadCopy();
            }
            catch (Exception ex)
            {
                if (recovery != null) recovery.Dispose();
                if (!(ex is IOException || ex is UnauthorizedAccessException ||
                    ex is FormatException || ex is InvalidDataException)) throw;
                MessageBox.Show(this, L.T("无法打开恢复草稿：\n", "Could not open the recovery copy:\n") + ex.Message, L.T("恢复项目", "Recover Project"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
            _projectRecoveries.Add(project, recovery);
            _docs.Add(project);
            _docIndex = _docs.Count - 1;
            return true;
        }

        string RecoverySaveName(Doc doc)
        {
            ProjectRecovery recovery;
            if (!_projectRecoveries.TryGetValue(doc, out recovery) || string.IsNullOrEmpty(recovery.OriginalPath))
                return L.T("未命名", "Untitled") + ProjectFile.Ext;
            return Path.GetFileNameWithoutExtension(recovery.OriginalPath) + L.T(" - 恢复", " - Recovered") + ProjectFile.Ext;
        }

        void ClearProjectRecovery(Doc doc)
        {
            if (_failedProjectRecoveries.Remove(doc)) RefreshProjectRecoveryStatus();
            ProjectRecovery recovery;
            if (!_projectRecoveries.TryGetValue(doc, out recovery)) return;
            recovery.Discard();
            _projectRecoveries.Remove(doc);
        }

        void DisposeProjectRecovery()
        {
            if (_projectRecoveryTimer != null)
            {
                _projectRecoveryTimer.Dispose();
                _projectRecoveryTimer = null;
            }
            foreach (ProjectRecovery recovery in _projectRecoveries.Values) recovery.Dispose();
            _projectRecoveries.Clear();
        }
    }
}
