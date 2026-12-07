using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace StutterPro
{
    partial class MainForm
    {
        readonly string[] _dockNames = { L.T("谱面控件居左", "Beatmap Controls on Left"), L.T("谱面控件置底", "Beatmap Controls at Bottom") };
        Panel _dockSelector, _sidebarViewport;
        Button _layoutMenuButton, _restoreControls;
        ContextMenuStrip _workspaceMenu;
        WorkspaceGrip _sideGrip, _trayGrip;
        Control _workspaceCanvas;
        TableLayoutPanel _noteOutputPanel;
        bool _placingWorkspace, _temporaryTray, _placingPatternWorkspace;
        WorkspaceLayout LayoutPrefs { get { return GlobalSettings.Workspace; } }
        int SidebarMinimumWidth { get { return Ui.S(L.IsEnglish ? 220 : 170); } }

        void BuildPatternDividers(TableLayoutPanel content, TableLayoutPanel right)
        {
            _noteOutputPanel = right;
            content.ColumnCount = 3;
            content.ColumnStyles[1].SizeType = SizeType.Absolute;
            content.ColumnStyles[1].Width = 6;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            content.SetColumn(right, 2);
            right.RowCount = 3;
            right.RowStyles[1].SizeType = SizeType.Absolute;
            right.RowStyles[1].Height = 6;
            right.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            right.SetRow(right.GetControlFromPosition(0,1), 2);
            for (int row = 0; row < 3; row += 2)
            {
                var grip = new WorkspaceGrip(L.T("调整图案编辑表宽度", "Resize Pattern Editor"), true,
                    () => (int)content.ColumnStyles[0].Width, delegate(int size)
                {
                    LayoutPrefs.PatternWidth = Fraction(size, Math.Max(1, content.ClientSize.Width - content.Padding.Horizontal));
                    LayoutPatternWorkspace();
                }, GlobalSettings.Save) { Dock = DockStyle.Fill };
                content.Controls.Add(grip, 1, row);
            }
            var heightGrip = new WorkspaceGrip(L.T("调整 NOTE 与输出区分隔", "Resize Note Input and Output"), false,
                () => (int)right.RowStyles[0].Height, delegate(int size)
            {
                LayoutPrefs.NoteHeight = WorkspaceLayout.Clamp((int)Math.Round(size / (double)Ui.Scale),96,360);
                LayoutPatternWorkspace();
            }, GlobalSettings.Save) { Dock = DockStyle.Fill };
            right.Controls.Add(heightGrip, 0, 1);
            ((PatternWorkspacePanel)right).PrepareLayout = LayoutPatternWorkspace;
            ((PatternWorkspacePanel)content).PrepareLayout = LayoutPatternWorkspace;
            _afterUiApply.Add(LayoutPatternWorkspace);
        }

        void LayoutPatternWorkspace()
        {
            if (!_uiApplyDone || _placingPatternWorkspace || _charts == null || _noteOutputPanel == null || _charts.IsDisposed) return;
            _placingPatternWorkspace = true;
            try
            {
                int w = Math.Max(0, _charts.ClientSize.Width - _charts.Padding.Horizontal);
                int divider = (int)Math.Ceiling(_charts.ColumnStyles[1].Width);
                // Reserve the actual divider as well as a usable right column.
                // Clamping changes only this view, never the saved proportion.
                int left = Math.Max(PatternEditorMinimumWidth, Math.Min(w*LayoutPrefs.PatternWidth/10000, w-divider-Ui.S(300)));
                // Leave the output title and at least one readable text line
                // reachable even when a large NOTE height is clamped down.
                int note = WorkspaceLayout.Clamp(Ui.S(LayoutPrefs.NoteHeight), Ui.S(68), _noteOutputPanel.ClientSize.Height-Ui.S(96));
                if (_charts.ColumnStyles[0].Width != left) _charts.ColumnStyles[0].Width = left;
                if (_noteOutputPanel.RowStyles[0].Height != note) _noteOutputPanel.RowStyles[0].Height = note;
            }
            finally { _placingPatternWorkspace = false; }
        }

        void BuildDockSelector(Panel bar)
        {
            _dockSelector = new Panel { Margin = Padding.Empty, BackColor = Ui.Bg };
            bar.Controls.Add(_dockSelector);
            _layoutMenuButton = ViewButton(L.T("布局 ▾", "Layout ▾"), 0);
            _layoutMenuButton.TabStop = true;
            _layoutMenuButton.AccessibleName = L.T("工作区布局与复位", "Workspace Layout and Reset");
            _layoutMenuButton.Click += delegate { ShowWorkspaceMenu(); };
            _layoutMenuButton.Disposed += delegate
            {
                if (_workspaceMenu == null) return;
                _workspaceMenu.Dispose();
                _workspaceMenu = null;
            };
            _dockSelector.Controls.Add(_layoutMenuButton);
            _dockSelector.BringToFront();
        }

        void SwitchDock(WorkspaceDock mode)
        {
            if (_beatmapPreview != null) _beatmapPreview.CancelLayoutAdjustmentGesture();
            LayoutPrefs.Mode = mode; _temporaryTray = false;
            LayoutWorkspace(); GlobalSettings.Save();
        }

        void ShowWorkspaceMenu()
        {
            if (IsDisposed || Disposing || _layoutMenuButton == null || _layoutMenuButton.IsDisposed) return;
            if (_workspaceMenu == null)
            {
                var created = Ui.CreateContextMenu();
                for (int i = 0; i < _dockNames.Length; i++)
                {
                    var mode = (WorkspaceDock)i;
                    var item = new ToolStripMenuItem(_dockNames[i]);
                    item.Click += delegate { SwitchDock(mode); };
                    created.Items.Add(item);
                }
                created.Items.Add(new ToolStripSeparator());
                var panels = new ToolStripMenuItem(L.T("显示谱面控件", "Show Beatmap Controls")) { Name = "beatmapControls" };
                panels.Click += delegate { ToggleWorkspaceControls(); };
                created.Items.Add(panels);
                var sourcePlot = new ToolStripMenuItem(L.T("显示源图案单周期折线图", "Show Source Pattern Single-Cycle Plot")) { Name = "mappingSourcePlot" };
                sourcePlot.Click += delegate
                {
                    if (_combinedEditors) return;
                    GlobalSettings.ShowMappingSourcePlot = !GlobalSettings.ShowMappingSourcePlot;
                    ApplyMappingSourcePlotVisibility();
                    LayoutWorkspace();
                    GlobalSettings.Save();
                };
                created.Items.Add(sourcePlot);
                created.Items.Add(new ToolStripSeparator());
                created.Items.Add(L.T("恢复当前布局的默认尺寸", "Reset Sizes for Current Layout"), null, delegate
                {
                    var p = LayoutPrefs; var defaults = new WorkspaceLayout(); int i = p.Index;
                    if (_view == EditorView.Beatmap)
                    {
                        p.Side[i] = defaults.Side[i]; p.Tray[i] = defaults.Tray[i]; p.Manager[i] = defaults.Manager[i];
                        p.HideControls[i] = false; _temporaryTray = false;
                        LayoutWorkspace();
                    }
                    else { p.NoteHeight = defaults.NoteHeight; p.PatternWidth = defaults.PatternWidth; LayoutPatternWorkspace(); }
                    GlobalSettings.Save();
                });
                // Closed is raised inside ToolStripDropDown.SetVisibleCore(false).
                // WinForms still reparents/accesses its handle after that callback;
                // keep one menu alive until its owning button is disposed instead.
                created.Closing += delegate(object sender, ToolStripDropDownClosingEventArgs e)
                {
                    if (e.CloseReason != ToolStripDropDownCloseReason.AppClicked) return;
                    int packed = WorkspaceMenuGetMessagePos();
                    var point = new Point((short)(packed & 0xffff), (short)(packed >> 16));
                    KeepWorkspaceMenuForButtonClick(e, WorkspaceMenuWindowFromPoint(point), Control.MouseButtons);
                };
                _workspaceMenu = created;
            }
            var menu = _workspaceMenu;
            if (menu.Visible) { menu.Close(); return; }
            bool beatmap = _combinedEditors || _view == EditorView.Beatmap;
            for (int i = 0; i < menu.Items.Count - 1; i++) menu.Items[i].Available = beatmap;
            for (int i = 0; i < _dockNames.Length; i++)
                ((ToolStripMenuItem)menu.Items[i]).Checked = LayoutPrefs.Index == i;
            ((ToolStripMenuItem)menu.Items["beatmapControls"]).Checked = !LayoutPrefs.HideControls[LayoutPrefs.Index];
            var plot = (ToolStripMenuItem)menu.Items["mappingSourcePlot"];
            plot.Checked = _mappingManager.ShowSourcePlot;
            plot.Enabled = !_combinedEditors;
            menu.Show(_layoutMenuButton, new Point(0, _layoutMenuButton.Height));
        }

        void KeepWorkspaceMenuForButtonClick(ToolStripDropDownClosingEventArgs e, IntPtr target, MouseButtons buttons)
        {
            // ModalMenuFilter runs before the button receives its mouse-down.
            // Keep this menu open for that one click, so the existing button
            // Click sees Visible=true and closes it instead of reopening it.
            // GetMessagePos identifies the queued gesture, unlike Cursor.Position.
            Button button = _layoutMenuButton;
            if (e.CloseReason == ToolStripDropDownCloseReason.AppClicked && (buttons & MouseButtons.Left) != 0 &&
                button != null && !button.IsDisposed && button.IsHandleCreated && target == button.Handle)
                e.Cancel = true;
        }

        [DllImport("user32.dll", EntryPoint = "GetMessagePos")] static extern int WorkspaceMenuGetMessagePos();
        [DllImport("user32.dll", EntryPoint = "WindowFromPoint")] static extern IntPtr WorkspaceMenuWindowFromPoint(Point point);

        int PlaceDockSelector(int left, int right)
        {
            if (_layoutMenuButton == null) return right;
            int width = ViewButtonWidth(_layoutMenuButton, 61), h = Ui.S(24), gap = Ui.S(3);
            _dockSelector.SetBounds(Math.Max(left, right-width), Math.Max(0, (_topBar.Height-h)/2), width, h);
            _layoutMenuButton.SetBounds(0, 0, width, h);
            return _dockSelector.Left - gap;
        }

        void SetupWorkspaceControls()
        {
            _sidebarViewport = new Panel { Margin = Padding.Empty, BackColor = Ui.Bg };
            _sidebarViewport.Controls.Add(_chartSidebar);
            _chartSidebar.Dock = DockStyle.Fill;
            _sideGrip = new WorkspaceGrip(L.T("调整谱面控件宽度", "Resize Beatmap Controls"), true, () => _sidebarViewport.Width, delegate(int value)
            {
                LayoutPrefs.Side[LayoutPrefs.Index] = Fraction(WorkspaceLayout.Clamp(value, SidebarMinimumWidth, Ui.S(380)), ChartWorkspaceWidth);
                LayoutWorkspace();
            }, GlobalSettings.Save);
            _trayGrip = new WorkspaceGrip(L.T("调整底栏高度", "Resize Bottom Tray"), false, () => -_sidebarViewport.Height, delegate(int value)
            {
                LayoutPrefs.Tray[LayoutPrefs.Index] = Fraction(WorkspaceLayout.Clamp(-value, Ui.S(120), Ui.S(360)), _beatmapBody.Height);
                LayoutWorkspace();
            }, GlobalSettings.Save);
            _restoreControls = SidebarButton(L.T("展开谱面控件", "Expand Beatmap Controls"));
            _restoreControls.Click += delegate
            {
                LayoutPrefs.HideControls[LayoutPrefs.Index] = false; _temporaryTray = true;
                LayoutWorkspace(); GlobalSettings.Save();
            };
        }

        static int Fraction(int pixels, int extent)
        { return WorkspaceLayout.Clamp((int)Math.Round(10000.0 * pixels / Math.Max(1, extent)), 1, 9999); }

        void ToggleWorkspaceControls()
        {
            int i = LayoutPrefs.Index;
            LayoutPrefs.HideControls[i] = !LayoutPrefs.HideControls[i];
            _temporaryTray = false; LayoutWorkspace(); GlobalSettings.Save();
        }

        void AttachWorkspace(Control preview)
        {
            _workspaceCanvas = preview;
            if (_sidebarViewport == null) return;
            foreach (Control c in new Control[] { _sidebarViewport, _sideGrip, _trayGrip, _restoreControls,
                _mappingPane, _mappingDivider, _mappingTools, _combinedViewport })
                if (c != null && c.Parent != _beatmapBody) _beatmapBody.Controls.Add(c);
            preview.Enter -= CombinedBeatmapEntered;
            preview.Enter += CombinedBeatmapEntered;
            LayoutWorkspace();
        }

        void LayoutWorkspace()
        {
            if (!_uiApplyDone || _placingWorkspace || _mappingPane == null || _sidebarViewport == null ||
                _workspaceCanvas == null || _beatmapBody == null || _beatmapBody.IsDisposed) return;
            _placingWorkspace = true;
            _beatmapBody.SuspendLayout();
            try
            {
                WorkspaceLayout p = LayoutPrefs; int i = p.Index;
                int w = _beatmapBody.ClientSize.Width, h = _beatmapBody.ClientSize.Height, gap = Ui.S(6);
                if (w < 1 || h < 1) return;
                int available = PlaceCombinedPatternArea(w, h);
                bool bottom = p.Mode != WorkspaceDock.Sides;
                if (h >= Ui.S(430)) _temporaryTray = false;
                bool trayHidden = bottom && (p.HideControls[i] || h < Ui.S(430) && !_temporaryTray);
                int trayH = !bottom ? 0 : trayHidden ? Ui.S(26) : WorkspaceLayout.Clamp(h*p.Tray[i]/10000,
                    Ui.S(120), Math.Min(Ui.S(360), Math.Max(Ui.S(96), h-Ui.S(170))));
                int stageH = Math.Max(1, h - (bottom ? trayH+gap : 0));
                // Keep the tree docked even in a narrow detached window. Give up
                // preferred panel widths before letting the preview disappear.
                int sidebarFloor = bottom || p.HideControls[i] ? 0 : SidebarMinimumWidth + gap;
                int previewFloor = Math.Max(Ui.S(425), _beatmapPreview == null ? 0 : _beatmapPreview.PreferredPatternHostWidth + Ui.S(12));
                int preferredMax = available - sidebarFloor - MappingToolBar.RecommendedWidth - previewFloor - 2*gap;
                int treeMax = Math.Max(1, Math.Min(available - Ui.S(150) - gap,
                    Math.Min(Ui.S(640), Math.Max(MappingManagerPanel.MinimumExpandedWidth, preferredMax))));
                int treeW = WorkspaceLayout.Clamp(available*p.Manager[i]/10000, MappingManagerPanel.MinimumExpandedWidth, treeMax);
                int stageRight = Math.Max(1, available-treeW-gap);
                int toolW = Math.Min(MappingToolBar.RecommendedWidth, Math.Max(1, stageRight/3));
                int sideMax = Math.Min(Ui.S(380), Math.Max(0, stageRight-toolW-Ui.S(160)-2*gap));
                int side = bottom || p.HideControls[i] ? 0 : WorkspaceLayout.Clamp(available*p.Side[i]/10000, SidebarMinimumWidth, sideMax);
                int stageX = side > 0 ? side+gap : 0;
                if (_beatmapPreview != null && _beatmapPreview.FitCombinedPatternTracks != _combinedEditors)
                {
                    _beatmapPreview.FitCombinedPatternTracks = _combinedEditors;
                    _beatmapPreview.RecalcLayout();
                }
                _workspaceCanvas.SetBounds(stageX, 0, Math.Max(1, stageRight-stageX-toolW-gap), stageH);
                _mappingTools.SetBounds(stageRight-toolW, 0, toolW, stageH);
                _mappingPane.SetBounds(available-treeW, 0, treeW, h);
                _mappingDivider.SetBounds(stageRight, 0, gap, h);
                _chartSidebar.UseHorizontalLayout(bottom);
                _sidebarViewport.Visible = bottom ? !trayHidden : side > 0;
                _sideGrip.Visible = side > 0;
                _trayGrip.Visible = bottom && !trayHidden;
                _restoreControls.Visible = trayHidden;
                if (bottom)
                {
                    int trayW = stageRight;
                    _sidebarViewport.SetBounds(0, stageH+gap, trayW, trayH);
                    _trayGrip.SetBounds(0, stageH, stageRight, gap);
                    _restoreControls.SetBounds(0, stageH+gap, Math.Min(stageRight, Ui.S(170)), trayH);
                }
                else
                {
                    _sidebarViewport.SetBounds(0, 0, side, h); _sideGrip.SetBounds(side, 0, gap, h);
                }
                LayoutTopBar();
            }
            finally { _beatmapBody.ResumeLayout(false); _placingWorkspace = false; }
        }
    }
}
