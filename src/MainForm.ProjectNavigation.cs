using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        TableLayoutPanel _projectNavigation;
        Label _navigationListTitle, _navigationEmpty;
        NavigationProjectGrid _navigationProjects;
        Button _navigationOpen, _navigationRecent, _navigationRecover;
        string _navigationFolder;
        Dictionary<string, string> _pendingEmergencyDraft;
        string[] _legacyRecentProjects = new string[0];

        bool InProjectNavigation { get { return _projectNavigation != null && _docs.Count == 0; } }

        void BuildProjectNavigation()
        {
            _projectNavigation = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, Visible = false, BackColor = Ui.Bg,
                Padding = new Padding(28, 16, 28, 18), Margin = Padding.Empty,
                ColumnCount = 1, RowCount = 5
            };
            _projectNavigation.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            _projectNavigation.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
            _projectNavigation.RowStyles.Add(new RowStyle(SizeType.Absolute, 44));
            _projectNavigation.RowStyles.Add(new RowStyle(SizeType.Absolute, 36));
            _projectNavigation.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            _projectNavigation.RowStyles.Add(new RowStyle(SizeType.Absolute, 43));

            var titleFont = new Font(Ui.UiFont.FontFamily, 18f);
            var title = new Label
            {
                Text = L.T("项目导航", "Project Browser"), Dock = DockStyle.Fill, Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft, ForeColor = Ui.Text, Font = titleFont
            };
            title.Disposed += delegate { titleFont.Dispose(); };
            var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            header.Controls.Add(title);
            var languages = Ui.CreateContextMenu();
            AddLanguages(languages.Items);
            var languageButton = NavigationButton("语言 / Language ▾", delegate(object sender, EventArgs e)
            {
                var button = (Button)sender;
                languages.Show(button, new Point(0, button.Height));
            });
            languageButton.Name = "navigationLanguage";
            languageButton.Dock = DockStyle.Right;
            languageButton.ContextMenuStrip = languages;
            languageButton.Disposed += delegate { languages.Dispose(); };
            header.Controls.Add(languageButton);
            _projectNavigation.Controls.Add(header, 0, 0);

            var actions = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 6, 0, 0),
                WrapContents = false
            };
            Button create = NavigationButton(L.T("新建项目", "New Project"), delegate { NewDoc(); });
            create.BackColor = Ui.SelectedBg;
            actions.Controls.Add(create);
            actions.Controls.Add(NavigationButton(L.T("打开项目…", "Open Project…"), delegate { OpenDoc(); }));
            actions.Controls.Add(NavigationButton(L.T("导入谱包…", "Import .osz…"), delegate { ChoosePackage(); }));
            actions.Controls.Add(NavigationButton(L.T("选择文件目录…", "Browse Folder…"), delegate { ChooseProjectDirectory(); }));
            _navigationRecent = NavigationButton(L.T("返回最近项目", "Back to Recent Projects"), delegate { ShowRecentProjects(); });
            _navigationRecover = NavigationButton(L.T("恢复未保存草稿", "Recover Drafts"), delegate { RecoverPendingProject(); });
            actions.Controls.Add(_navigationRecent);
            actions.Controls.Add(_navigationRecover);
            _projectNavigation.Controls.Add(actions, 0, 1);

            _navigationListTitle = new Label
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, ForeColor = Ui.Text,
                AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft
            };
            _projectNavigation.Controls.Add(_navigationListTitle, 0, 2);

            _navigationProjects = new NavigationProjectGrid
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, Font = Ui.UiFont,
                ReadOnly = true, MultiSelect = false, RowHeadersVisible = false,
                AllowUserToAddRows = false, AllowUserToDeleteRows = false,
                AllowUserToResizeRows = false, AllowUserToResizeColumns = false,
                SelectionMode = DataGridViewSelectionMode.FullRowSelect,
                AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
                ScrollBars = ScrollBars.Vertical, ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable,
                CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal,
                ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing,
                ColumnHeadersHeight = 29, AccessibleName = L.T("项目文件", "Project files")
            };
            _navigationProjects.RowTemplate.Height = 27;
            _navigationProjects.DefaultCellStyle.Padding = new Padding(Ui.S(5), 0, Ui.S(5), 0);
            _navigationProjects.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = L.T("项目", "Project"), FillWeight = 32, SortMode = DataGridViewColumnSortMode.NotSortable
            });
            _navigationProjects.Columns.Add(new DataGridViewTextBoxColumn
            {
                HeaderText = L.T("文件路径", "File path"), FillWeight = 68, SortMode = DataGridViewColumnSortMode.NotSortable
            });
            _navigationProjects.OpenRequested += OpenNavigationSelection;
            _navigationProjects.CellDoubleClick += delegate(object sender, DataGridViewCellEventArgs args)
            {
                if (args.RowIndex >= 0) OpenNavigationSelection();
            };
            _navigationProjects.SelectionChanged += delegate
            {
                if (_navigationOpen != null) _navigationOpen.Enabled = _navigationProjects.SelectedRows.Count > 0;
            };
            var listHost = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            listHost.Controls.Add(_navigationProjects);
            _navigationEmpty = new Label
            {
                Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = Ui.FieldBg,
                ForeColor = Ui.Subtle, TextAlign = ContentAlignment.MiddleCenter
            };
            listHost.Controls.Add(_navigationEmpty);
            _projectNavigation.Controls.Add(listHost, 0, 3);

            _navigationOpen = NavigationButton(L.T("打开选中项目", "Open Selected Project"), delegate { OpenNavigationSelection(); });
            _navigationOpen.Anchor = AnchorStyles.Right | AnchorStyles.Bottom;
            _navigationOpen.Margin = Padding.Empty;
            _projectNavigation.Controls.Add(_navigationOpen, 0, 4);
            _rootPanel.Controls.Add(_projectNavigation, 0, 2);
        }

        static Button NavigationButton(string text, EventHandler action)
        {
            var button = new Button
            {
                Text = text, AutoSize = true, Height = 30, Font = Ui.UiFont,
                Padding = new Padding(12, 0, 12, 0), Margin = new Padding(0, 0, 8, 0)
            };
            button.Click += action;
            return button;
        }

        void RestoreProjectNavigation()
        {
            Dictionary<string, string> state = ReadSessionState();
            string bounds, docs, pattern, notes;
            if (state.TryGetValue("bounds", out bounds)) ApplyBounds(bounds);
            if (state.TryGetValue("docs", out docs)) _legacyRecentProjects = docs.Split('|');
            if (TryReadEmergencyPattern(state, out pattern, out notes)) _pendingEmergencyDraft = state;
            _docIndex = -1;
            ShowProjectNavigation();
        }

        void ShowProjectNavigation()
        {
            Text = L.T("Stutter Pro 2.0  ·  项目导航", "Stutter Pro 2.0  ·  Project Browser");
            ShowRecentProjects();
            ApplyView();
        }

        void ShowRecentProjects()
        {
            var recent = RecentProjectPaths.Load();
            foreach (string path in _legacyRecentProjects) RecentProjectPaths.AddDistinct(recent, path);
            _navigationRecent.Visible = false;
            _navigationRecover.Visible = _pendingEmergencyDraft != null || ProjectRecovery.FindAvailable().Count > 0;
            SetNavigationList(L.T("最近打开的项目", "Recent Projects"), L.T("暂无最近打开的项目", "No recent projects"), recent);
        }

        void ChooseProjectDirectory()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = L.T("选择存放变速工具项目的目录", "Choose a folder containing Stutter Pro projects");
                dialog.ShowNewFolderButton = false;
                if (_navigationFolder != null) dialog.SelectedPath = _navigationFolder;
                if (dialog.ShowDialog(this) == DialogResult.OK) ShowProjectDirectory(dialog.SelectedPath);
            }
        }

        bool ShowProjectDirectory(string directory)
        {
            try
            {
                directory = Path.GetFullPath(directory);
                string[] projects = Directory.GetFiles(directory, "*" + ProjectFile.Ext)
                    .Where(path => string.Equals(Path.GetExtension(path), ProjectFile.Ext, StringComparison.OrdinalIgnoreCase))
                    .OrderBy(path => Path.GetFileName(path), StringComparer.CurrentCultureIgnoreCase).ToArray();
                _navigationFolder = directory;
                _navigationRecent.Visible = true;
                SetNavigationList(L.T("目录中的项目  ·  ", "Projects in folder  ·  ") + directory, L.T("这个目录没有项目文件", "No projects in this folder"), projects);
                return true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, L.T("无法读取项目目录：\n", "Could not read the project folder:\n") + ex.Message, L.T("选择文件目录", "Browse Folder"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }
        }

        void SetNavigationList(string title, string empty, IEnumerable<string> paths)
        {
            SetNavigationRows(title, empty, false, delegate
            {
                foreach (string path in paths)
                    AddNavigationRow(Path.GetFileNameWithoutExtension(path), path, path);
            });
        }

        void SetNavigationRows(string title, string empty, bool recovery, Action populate)
        {
            _navigationListTitle.Text = title;
            _navigationOpen.Text = recovery ? L.T("恢复选中的项目", "Recover Selected Projects") : L.T("打开选中项目", "Open Selected Project");
            _navigationProjects.MultiSelect = recovery;
            _navigationProjects.Columns[1].HeaderText = recovery ? L.T("副本时间和原项目", "Snapshot time and original project") : L.T("文件路径", "File path");
            _navigationProjects.SuspendLayout();
            try
            {
                _navigationProjects.Rows.Clear();
                populate();
            }
            finally { _navigationProjects.ResumeLayout(); }
            _navigationEmpty.Text = empty;
            _navigationEmpty.Visible = _navigationProjects.Rows.Count == 0;
            _navigationProjects.Visible = _navigationProjects.Rows.Count != 0;
            _navigationProjects.ClearSelection();
            _navigationOpen.Enabled = false;
        }

        void AddNavigationRow(string name, string detail, object target)
        {
            int index = _navigationProjects.Rows.Add(name, detail);
            var row = _navigationProjects.Rows[index];
            row.Tag = target;
            row.Cells[0].ToolTipText = name;
            row.Cells[1].ToolTipText = detail;
        }

        void OpenNavigationSelection()
        {
            if (!InProjectNavigation || _navigationProjects.SelectedRows.Count == 0) return;
            if (!_navigationProjects.MultiSelect)
            {
                OpenProjectPaths(new[] { (string)_navigationProjects.SelectedRows[0].Tag });
                return;
            }

            object[] selected = _navigationProjects.SelectedRows.Cast<DataGridViewRow>()
                .OrderBy(row => row.Index).Select(row => row.Tag).ToArray();
            if (selected.Contains(_pendingEmergencyDraft)) RecoverLegacyDraft();
            foreach (ProjectRecoveryEntry entry in selected.OfType<ProjectRecoveryEntry>()) OpenRecoveryProject(entry);
            if (_docs.Count > 0) ActivateProject(true);
            else ShowRecentProjects();
        }

        void RecoverPendingProject()
        {
            if (!InProjectNavigation) return;
            List<ProjectRecoveryEntry> available = ProjectRecovery.FindAvailable();
            if (available.Count == 0)
            {
                if (_pendingEmergencyDraft != null)
                {
                    RecoverLegacyDraft();
                    ActivateProject(true);
                }
                else ShowRecentProjects();
                return;
            }

            _navigationRecent.Visible = true;
            SetNavigationRows(L.T("未保存的项目草稿", "Unsaved Projects"), L.T("没有可恢复的项目草稿", "No drafts to recover"), true, delegate
            {
                foreach (ProjectRecoveryEntry entry in available)
                {
                    string origin = entry.OriginalPath ?? L.T("未命名项目 · ", "Untitled project · ") + entry.Id.ToString("N").Substring(0, 8);
                    AddNavigationRow(entry.Title, entry.SavedUtc.ToLocalTime().ToString("G") + "  ·  " + origin, entry);
                }
                if (_pendingEmergencyDraft != null)
                    AddNavigationRow(L.T("未命名 · 旧版草稿", "Untitled · Legacy draft"), L.T("上次紧急退出保留的草稿", "Draft kept after an unexpected exit"), _pendingEmergencyDraft);
            });
        }

        void RecoverLegacyDraft()
        {
            Doc recovered = MakeDoc();
            _docs.Add(recovered);
            _docIndex = _docs.Count - 1;
            RestoreEmergencyPattern(_pendingEmergencyDraft);
            CaptureUi();
            _pendingEmergencyDraft = null;
            recovered.Dirty = true;
        }

        void RememberRecentProject(string path)
        {
            if (_projectNavigation != null) RecentProjectPaths.Remember(path, _legacyRecentProjects);
        }

        sealed class NavigationProjectGrid : DataGridView
        {
            internal event Action OpenRequested;

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData != Keys.Enter) return base.ProcessCmdKey(ref msg, keyData);
                if (OpenRequested != null) OpenRequested();
                return true;
            }
        }
    }
}
