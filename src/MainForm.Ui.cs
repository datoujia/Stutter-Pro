using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

// ======================================================================
// Stutter Pro 2.0 —— MainForm 区域 partial：界面搭建 / 布局 / 视图切换
//
// 本文件是 partial class MainForm 的“界面”区域：
//   · BuildUi 与各卡片：基本参数 / 数据表 / NOTE / 输出；顶部项目页签 +「图案」「谱面」视图切换
//     （LayoutTopBar / SwitchView / ApplyView）
//   · 谱面编辑器卡片：工具条「打开谱面…」、嵌入 B 的 BeatmapPreview、状态栏联动
//   · 数据表页签与映射表：ApplyTable / ShowTableParams、改名/复制/删除、生成映射表/数据表、
//     规则参数入口（AskRuleParams / EditMappingRule / ApplyRuleToSelected）
//   · 数值框与公式：StyleNumberBoxes / CommitFormula；会话存档：SaveState / RestoreSession
//   · 布局与单周期图行映射：ApplyChartSplit / MapChartRows / ChartSvRange；演示入口（--zoom 等）
//
// MainForm 是 partial class：其余区域见 MainForm.Project.cs / MainForm.Table.cs / MainForm.Logic.cs，
// 模块地图与关键约定见 Program.cs 顶部注释（本文件不再重复整张表）。
// ======================================================================

namespace StutterPro
{
    partial class MainForm
    {
        void BuildUi()
        {
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 5;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));   // 菜单、视图、项目页签和布局共用一行
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100));   // 主内容（图案编辑器 / 谱面编辑器）
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 28));   // 图案标签（图案视图才显示）
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26));   // 状态栏
            root.Padding = new Padding(8, 6, 8, 4);
            Controls.Add(root);
            _rootPanel = root;
            _sheetTabsRow = root.RowStyles[3];

            // ---- 第 0 行：菜单栏 + 项目页签 --------------------------------
            // 项目页签是 MenuStrip 的**同级控件**、z 序在菜单之上：它只盖住菜单条里
            // 「设置」右侧到最右边「剪贴板：xxx」之间的空白区，看起来就像页签长在菜单栏里。
            // 位置由 LayoutTopBar() 算（菜单项实际宽度要排版后才知道），不能写死坐标。
            Panel topBar = new Panel();
            topBar.Dock = DockStyle.Fill;
            topBar.Margin = new Padding(0);
            topBar.BackColor = Ui.Bg;
            root.Controls.Add(topBar, 0, 0);
            _topBar = topBar;

            _menu = BuildMenu();
            _menu.Dock = DockStyle.Fill;
            topBar.Controls.Add(_menu);

            _docTabs = new ProjectTabs();
            _docTabs.SwitchTab += delegate (int i) { SwitchDoc(i); };
            _docTabs.CloseTab += delegate (int i) { CloseDocAt(i); };
            topBar.Controls.Add(_docTabs);
            _docTabs.BringToFront();   // 必须盖在菜单条上面（只盖空白区，不挡菜单项）
            topBar.Resize += delegate { LayoutTopBar(); };
            _menu.Layout += delegate { LayoutTopBar(); };
            Shown += delegate { LayoutTopBar(); };
            // 从最小化还原 / 改窗口大小时重新对一次页签位置（最小化中 LayoutTopBar 会直接返回，
            // 页面布局只在外部事件里做，不能自排——见 LayoutTopBar 注释里的 P0 根因）。
            Resize += delegate
            {
                if (WindowState != FormWindowState.Minimized) LayoutTopBar();
            };
            _afterUiApply.Add(LayoutTopBar);

            // ---- 第 1 行：「图案」「谱面」两个单选状态按钮 -----------------
            // 原项目页签的位置。本轮只支持单选：选「图案」显示现有图案编辑器，
            // 选「谱面」显示谱面编辑器容器；以后可能开放两个同时显示，到时再改这里。
            _viewPatternBtn = ViewButton(L.T("图案", "Pattern"), 0);
            _viewBeatmapBtn = ViewButton(L.T("谱面", "Beatmap"), 50);
            topBar.Controls.Add(_viewPatternBtn);
            topBar.Controls.Add(_viewBeatmapBtn);
            _viewPatternBtn.BringToFront();
            _viewBeatmapBtn.BringToFront();
            BuildDockSelector(topBar);
            AttachEditorMenu(_viewPatternBtn, EditorView.Pattern);
            AttachEditorMenu(_viewBeatmapBtn, EditorView.Beatmap);
            _viewPatternBtn.Click += delegate { ShowEditor(EditorView.Pattern); };
            _viewBeatmapBtn.Click += delegate { ShowEditor(EditorView.Beatmap); };
            UpdateViewButtons();

            // ---- 主内容：两列 × 三行（上半区 / 可拖分隔条 / 下半区） ----
            TableLayoutPanel content = new PatternWorkspacePanel();
            content.Dock = DockStyle.Fill;
            content.ColumnCount = 2;
            content.RowCount = 3;
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 556));
            content.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, _chartRatio * 100f));
            content.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
            content.RowStyles.Add(new RowStyle(SizeType.Percent, (1f - _chartRatio) * 100f));
            content.Margin = new Padding(0);
            content.Padding = new Padding(0, 0, 10, 0);
            root.Controls.Add(content, 0, 2);
            _charts = content;

            // 谱面编辑器的内容容器：和图案编辑器占同一格，二选一显示。
            // B 的谱面预览控件完成后调 EmbedBeatmapView(control) 嵌进它的卡片正文区。
            BuildBeatmapHost();
            root.Controls.Add(_beatmapHost, 0, 2);

            // 左上：基本参数（默认收起）+ 数据表
            TableLayoutPanel left = new TableLayoutPanel();
            left.Dock = DockStyle.Fill;
            left.ColumnCount = 1;
            left.RowCount = 2;
            left.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            left.RowStyles.Add(new RowStyle(SizeType.Absolute, CollapsedParamsHeight));   // 基本参数卡（可收起）
            left.RowStyles.Add(new RowStyle(SizeType.Percent, 100));                      // 数据表
            left.Padding = new Padding(0, 0, 12, 0);
            left.Margin = new Padding(0);
            content.Controls.Add(left, 0, 0);

            _leftPanel = left;
            _paramsRowStyle = left.RowStyles[0];

            left.Controls.Add(BuildParamsCard(), 0, 0);
            left.Controls.Add(BuildPatternCard(), 0, 1);

            // 右上：note 输入（固定 150 高）+ 输出绿线卡
            TableLayoutPanel right = new PatternWorkspacePanel();
            right.Dock = DockStyle.Fill;
            right.ColumnCount = 1;
            right.RowCount = 2;
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute, 150));   // note 区：固定
            right.RowStyles.Add(new RowStyle(SizeType.Percent, 100));    // 输出绿线
            right.Margin = new Padding(0);
            right.BackColor = Ui.Bg;
            content.Controls.Add(right, 1, 0);

            right.Controls.Add(BuildNotesCard(), 0, 0);
            right.Controls.Add(BuildOutputCard(), 0, 1);
            BuildPatternDividers(content, right);

            // 分隔条：横跨两列，拖动改“上半区 / 下半区”的高度
            _chartSplit = new ChartSplitter();
            _chartSplit.Dock = DockStyle.Fill;
            _chartSplit.Margin = new Padding(0);
            _chartSplit.Ratio = _chartRatio;
            _chartSplit.RatioChanged += delegate (float r) { ApplyChartSplit(r); MarkDirty(); };
            content.Controls.Add(_chartSplit, 0, 1);
            content.SetColumnSpan(_chartSplit, 3);

            // 左下：单周期折线图
            _cycle = new PreviewCanvas();
            _cycle.CycleMode = true;
            _cycle.Title = L.T("单周期折线图（横轴 = 长度比例）", "Single-Cycle Plot (x = length fraction)");
            _cycle.Dock = DockStyle.Fill;
            _cycle.Margin = new Padding(0, 0, 12, 0);
            content.Controls.Add(_cycle, 0, 2);

            // 右下：输出折线图
            _canvas = new PreviewCanvas();
            _canvas.Title = L.T("输出折线图", "Output Plot");
            _canvas.Dock = DockStyle.Fill;
            _canvas.Margin = new Padding(0);
            content.Controls.Add(_canvas, 2, 2);

            _sheetTabs = new SheetTabs();
            _sheetTabs.Dock = DockStyle.Fill;
            _sheetTabs.Margin = new Padding(0, 4, 0, 0);
            _sheetTabs.SwitchTab += delegate (int i) { SwitchSheet(i); };
            _sheetTabs.RenameTab += delegate (int i) { RenameSheet(i); };
            _sheetTabs.AddTab += delegate { NewSheet(); };
            _sheetTabs.ReorderTab += delegate (int from, int to) { ReorderSheet(from, to); };
            _sheetTabs.ContextTab += delegate (int i, Point screen)
            {
                _ctxSheet = i;
                SheetMenu().Show(screen);
            };
            root.Controls.Add(_sheetTabs, 0, 3);

            // 谱面编辑器底部页签（T14）：和图案页签同一行、同一格，按视图二选一显示；
            // 全部行为复用 SheetTabs（样式/切换/拖动排序/双击重命名/“+”新建/右键菜单一致）。
            _beatmapTabs = new SheetTabs();
            _beatmapTabs.Dock = DockStyle.Fill;
            _beatmapTabs.Margin = new Padding(0, 4, 0, 0);
            _beatmapTabs.AllowDrag = true;
            _beatmapTabs.ShowMainTag = false;
            _beatmapTabs.SwitchTab += delegate (int i) { SwitchBeatmapTab(i); };
            _beatmapTabs.RenameTab += delegate (int i) { RenameBeatmapTab(i); };
            _beatmapTabs.AddTab += delegate { NewBeatmapTab(); };
            _beatmapTabs.ReorderTab += delegate (int from, int to) { ReorderBeatmapTab(from, to); };
            _beatmapTabs.ContextTab += delegate (int i, Point screen)
            {
                _ctxBeatmapTab = i;
                BeatmapTabMenu().Show(screen);
            };
            _beatmapTabs.Visible = false;   // 默认图案视图
            root.Controls.Add(_beatmapTabs, 0, 3);

            // Bind the initial tab to the page MakeDoc already seeded before the controls were built.
            _beatmapTabNames.Add(L.T("谱面 1", "Beatmap 1"));
            _beatmapTabPaths.Add(null);
            if (_docs.Count > 0 && Current.CurrentBeatmap != null)
                _beatmapTabIds.Add(Current.CurrentBeatmap.Id);
            _beatmapTabActive = 0;
            RefreshBeatmapTabs();


            // ---- 状态栏 --------------------------------------------------
            Panel statusPanel = new Panel();
            statusPanel.Dock = DockStyle.Fill;
            statusPanel.BackColor = Ui.Bg;
            root.Controls.Add(statusPanel, 0, 4);

            _status = new Label();
            _status.Dock = DockStyle.Fill;
            _status.TextAlign = ContentAlignment.MiddleLeft;
            _status.Padding = new Padding(4, 0, 0, 0);
            _status.Font = Ui.SmallFont;
            _status.ForeColor = Ui.Subtle;
            _status.Text = L.T("就绪", "Ready");
            statusPanel.Controls.Add(_status);

            SetParamsCollapsed(true);   // 默认收起（ApplySheet 会按图案恢复各自的收起状态）

            // 单周期图：选中横线 ↔ 数据表同一行（支持多选）；普通表还能整体平移 SV（松手才生效）
            _cycle.Editable = false;
            // 只订阅 SelectionChanged：单击、Ctrl 点选、刷选都会走它（RowPicked 只留给测试用）
            _cycle.SelectionChanged += delegate (List<int> rows) { OnChartSelectionChanged(rows); };
            _cycle.DragPreview += delegate (double d) { OnChartDragPreview(d); };
            _cycle.DragCommitted += delegate (double d) { ApplyBatchDelta(d); };
            _cycle.RangeProvider = delegate (int idx) { return ChartSvRange(idx); };
            _cycle.BatchRangeProvider = delegate { return ChartBatchRange(); };
            _cycle.VLineRangeProvider = delegate (int l, int r) { return VLineRange(l, r); };
            _cycle.VLineLengthsProvider = delegate (int l, int r, double d) { return VLineLengths(l, r, d); };
            _cycle.VLineCommitted += delegate (int l, int r, double d) { CommitVLine(l, r, d); };
            _grid.SelectionChanged += delegate { SyncChartSelectionFromGrid(); };
            _grid.BatchPreview += delegate (double d) { if (_cycle != null) _cycle.SetExternalDelta(d); };
            _grid.BatchCommit += delegate (double d) { ApplyBatchDelta(d); };
        }

        // ==================================================================
        // 菜单栏里的项目页签 + “图案 / 谱面”视图切换（阶段 4）
        // ==================================================================

        /// <summary>
        /// 把项目页签摆进菜单栏：「设置」项右边、最右「剪贴板：xxx」提示左边之间的空白区。
        /// 菜单项/ToolStripLabel 的位置要等 ToolStrip 排完版才准（有时是 0），所以：
        ///   · 能用实际 Bounds 就取实际值；
        ///   · 拿不到时用“首选宽度 + DisplayRectangle”估算（偏保守，足够定位，不会盖住提示）。
        ///
        /// **不要在这里用 BeginInvoke 给自己排“下一轮再校正”**（P0 根因）：最小化后 ToolStrip
        /// 的 item.Bounds 会变成 0，自排的校正会一遍遍重新进本函数、永远排不空 →
        /// 消息循环自激（CPU 满核 + 内存线性涨）。布局只由外部事件触发：
        /// topBar.Resize / menu.Layout / Ui.Apply 之后 / 窗体 Shown / 还原（Resize）。
        /// </summary>
        void LayoutTopBar()
        {
            if (_layoutBusy || _topBar == null || _menu == null || _docTabs == null) return;
            if (_topBar.IsDisposed || _menu.IsDisposed || _docTabs.IsDisposed) return;
            if (WindowState == FormWindowState.Minimized) return;   // 最小化不排版；还原时 Resize 会再来
            if (_topBar.Width <= 0) return;

            _layoutBusy = true;
            try
            {
                _topBar.PerformLayout();
                _menu.PerformLayout();   // 没显示时也先排一次版，尽量拿到菜单项的实际位置

                // 左边界 = 「设置」菜单项右边缘 + 间距；拿不到实际位置就按菜单项首选宽度累加
                int left = 0;
                ToolStripItem setItem = null;
                foreach (ToolStripItem it in _menu.Items)
                    if (it.Name == "globalSettingsMenu") { setItem = it; break; }
                if (setItem != null && setItem.Bounds.Width > 0)
                {
                    left = setItem.Bounds.Right + Ui.S(10);
                }
                else
                {
                    left = 0;
                    foreach (ToolStripItem it in _menu.Items)
                    {
                        Size p = it.GetPreferredSize(Size.Empty);
                        left += p.Width + it.Margin.Horizontal;
                        if (it == setItem) break;
                    }
                    left += Ui.S(10);
                }

                // 右边界 = 剪贴板提示左边缘 - 间距；提示是右对齐的 ToolStripLabel。
                // 实际 Bounds / DisplayRectangle 估算两条路都取，再取更小的那个（更保守）。
                int menuLeft = _menu.Left;
                int right = menuLeft + _menu.Width - Ui.S(8);
                if (_clipLabel != null)
                {
                    if (_clipLabel.Bounds.Width > 0 && _clipLabel.Bounds.Left > 0)
                        right = Math.Min(right, menuLeft + _clipLabel.Bounds.Left - Ui.S(8));

                    Size pref = _clipLabel.GetPreferredSize(Size.Empty);
                    int est = menuLeft + _menu.DisplayRectangle.Right - pref.Width -
                              _clipLabel.Margin.Horizontal - Ui.S(10);
                    right = Math.Min(right, est);
                }
                else
                {
                    right = Math.Min(right, _topBar.Width - Ui.S(120));
                }

                if (_viewPatternBtn != null && _viewBeatmapBtn != null)
                {
                    int buttonY = Math.Max(0, (_topBar.Height-Ui.S(24))/2);
                    int patternWidth = ViewButtonWidth(_viewPatternBtn, 48);
                    int beatmapWidth = ViewButtonWidth(_viewBeatmapBtn, 48);
                    _viewPatternBtn.SetBounds(left, buttonY, patternWidth, Ui.S(24));
                    _viewBeatmapBtn.SetBounds(left + patternWidth + Ui.S(2), buttonY, beatmapWidth, Ui.S(24));
                    left += patternWidth + beatmapWidth + Ui.S(12);
                }
                right = PlaceDockSelector(left, right);
                int h = Ui.S(24);
                int y = Math.Max(0, (_topBar.Height - h) / 2);
                int w = right > left ? right - left : 0;
                Rectangle b = new Rectangle(left, y, w, h);
                if (_docTabs.Bounds != b) _docTabs.Bounds = b;
            }
            finally { _layoutBusy = false; }
        }

        static int ViewButtonWidth(Button button, int minimum)
        {
            return Math.Max(Ui.S(minimum), TextRenderer.MeasureText(button.Text, button.Font).Width + Ui.S(8));
        }

        /// <summary>「图案」「谱面」状态按钮的外观（x 是设计像素；y=3 让 22 高的按钮在 28 高的行里居中）。</summary>
        Button ViewButton(string text, int x)
        {
            Button b = new Button();
            b.Location = new Point(x, 3);
            b.Size = new Size(48, 22);
            b.Text = text;
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Ui.Border;
            b.FlatAppearance.MouseOverBackColor = Ui.HoverBg;
            b.BackColor = Ui.ButtonBg;
            b.ForeColor = Ui.Text;
            b.Font = Ui.SmallFont;
            b.TextAlign = ContentAlignment.MiddleCenter;
            b.TabStop = false;
            b.Cursor = Cursors.Hand;
            return b;
        }

        /// <summary>把两个状态按钮刷成当前视图：选中的白底 + 强调色边框，没选中的灰底。</summary>
        void UpdateViewButtons()
        {
            ApplyViewButton(_viewPatternBtn, _view == EditorView.Pattern);
            ApplyViewButton(_viewBeatmapBtn, _view == EditorView.Beatmap);
        }

        void ApplyViewButton(Button b, bool active)
        {
            if (b == null) return;
            b.ForeColor = active ? Ui.Accent : Ui.Text;
            b.BackColor = active ? Ui.SelectedBg : Ui.ButtonBg;
            b.FlatAppearance.BorderColor = active ? Ui.AccentBorder : Ui.Border;
            b.FlatAppearance.MouseOverBackColor = Ui.HoverBg;
            b.Invalidate();
        }

        /// <summary>
        /// 切换主内容：图案编辑器 / 谱面编辑器（本轮单选；以后可能开放两个同时显示）。
        /// 切走前先把表格里没提交的编辑收尾，避免隐藏后输入框还挂在界面上。
        /// </summary>
        internal void SwitchView(EditorView view)
        {
            if (_view == view)
            {
                UpdateViewButtons();   // 已经在这个视图：只保证按钮状态正确
                return;
            }
            if (_view == EditorView.Pattern)
            {
                // Save the active cell and table before the beatmap host projects its source patterns.
                if (_grid != null) _grid.CommitInline();
                if (_mapGrid != null) _mapGrid.CommitInline();
                if ((_grid != null && !_grid.EndEdit()) || (_mapGrid != null && !_mapGrid.EndEdit())) return;
                if (_debounce != null && _debounce.Enabled)
                {
                    _debounce.Stop();
                    Recompute();
                }
                CaptureUi();
            }
            _view = view;
            // 独立窗使两个编辑器同时可见，焦点切换仍在同一谱面的选源上下文。
            ResetSvTrackTransientState(_patternWindow != null || _beatmapWindow != null);
            ApplyView();
        }

        /// <summary>
        /// 按 _view 显示/隐藏两块内容：图案视图 = 图案编辑器（_charts + 底部图案页签），
        /// 谱面视图 = 谱面编辑器（_beatmapHost + 底部谱面页签）。底部那一行两边都占满 28，
        /// 只是图案视图显示图案页签、谱面视图显示谱面页签（T14）。
        /// 状态栏也跟着切：谱面视图显示谱面预览状态，切回图案视图时用 Recompute 恢复图案信息。
        /// </summary>
        void ApplyView()
        {
            bool pattern = _view == EditorView.Pattern;
            bool navigation = InProjectNavigation;

            if (_grid != null && _grid.IsCurrentCellInEditMode) _grid.EndEdit();

            bool split = _patternWindow != null || _beatmapWindow != null;
            if (_charts != null) _charts.Visible = !navigation && (pattern || split);
            if (_sheetTabs != null) _sheetTabs.Visible = !navigation && (pattern || split);
            if (_beatmapTabs != null)
            {
                _beatmapTabs.Visible = !navigation && (!pattern || split);
                if (!navigation && !pattern) _beatmapTabs.BringToFront();
            }
            if (_sheetTabsRow != null) _sheetTabsRow.Height = navigation ? 0 : Ui.S(28);
            if (_beatmapHost != null) _beatmapHost.Visible = !navigation && (!pattern || split);
            if (_projectNavigation != null)
            {
                _rootPanel.RowStyles[4].Height = navigation ? 0 : Ui.S(26);
                _viewPatternBtn.Visible = _viewBeatmapBtn.Visible = _dockSelector.Visible = _docTabs.Visible = !navigation;
                _clipLabel.Visible = !navigation;
                _projectNavigation.Visible = navigation;
                if (navigation) _projectNavigation.BringToFront();
                UpdateProjectCommands();
                if (navigation)
                {
                    _rootPanel.PerformLayout();
                    return;
                }
            }

            UpdateViewButtons();
            LayoutTopBar();
            LayoutWorkspace();
            if (_rootPanel != null) _rootPanel.PerformLayout();

            // 隐藏期间收不到 Resize/Paint，切回来主动重画一次（数据本身没动）
            if (pattern)
            {
                if (_grid != null) _grid.Invalidate();
                if (_cycle != null) _cycle.Invalidate();
                if (_canvas != null) _canvas.Invalidate();
                Recompute();   // 状态栏恢复图案编辑器的信息（切去谱面时被预览状态占用了）
            }
            else
            {
                // 谱面预览在隐藏时收不到 Resize：切过来先排一次版、重画，再刷状态栏
                if (_beatmapPreview != null)
                {
                    _beatmapPreview.PerformLayout();
                    _beatmapPreview.Invalidate();
                }
                UpdateSvTrackWidth();       // 04A：切回谱面时重排右轨宿主/折叠按钮
                RefreshSvTrackHost();
                UpdateBeatmapStatus();
            }
        }

        /// <summary>
        /// 谱面编辑器的内容容器（阶段 4 T6）：和图案编辑器同一格、二选一显示。
        /// 卡片标题下面是工具条（「打开谱面…」+ 当前谱面信息），工具条下面嵌 B 的 BeatmapPreview。
        /// </summary>
        void BuildBeatmapHost()
        {
            _beatmapHost = new Panel();
            _beatmapHost.Dock = DockStyle.Fill;
            _beatmapHost.Margin = new Padding(0);
            _beatmapHost.BackColor = Ui.Bg;
            _beatmapHost.Visible = false;   // 默认显示图案编辑器
            // T123：窗口/宿主尺寸变化时自适应侧栏宽度（低分辨率修复）；Ui.Apply 完成前不写实际像素
            _beatmapHost.Resize += delegate
            {
                if (!_uiApplyDone) return;
                UpdateChartSidebarWidth();
                LayoutMappingPane();
                UpdateSvTrackWidth();   // 04A：右轨宽度随宿主变；不改侧栏/BP 语义
            };

            // T57：删除原顶部「谱面编辑器」标题 / 打开谱面按钮 / 当前文件名工具条，
            // 预览区直接铺满；打开/刷新/切换谱面改由左侧「文件选项」子控件负责。
            _beatmapBody = new Panel();
            _beatmapBody.Dock = DockStyle.Fill;
            _beatmapBody.Margin = new Padding(0);
            _beatmapHost.Controls.Add(_beatmapBody);
            _beatmapBody.ClientSizeChanged += delegate { LayoutWorkspace(); };

            // 左侧「谱面控件」栏（T57：子控件框架；预览效果/文件选项都是它的子控件）
            BuildChartSidebar();
            SetupWorkspaceControls();

            // B 的谱面预览控件（只读渲染；自带右上角缩放/细分控件、底部时间轴、滚轮）
            _beatmapPreview = new BeatmapPreview();
            _beatmapPreview.AverageSpeedSettingsChanged += delegate
            {
                SyncAverageSpeedStyleButtons();
                CaptureChartSidebarToDoc(true);
            };
            _beatmapPreview.ViewChanged += delegate { OnBeatmapViewChanged(); };
            // 缩放区间变化（用户点 +/−）：写回当前项目里的谱面级存储（T15/T18）
            _beatmapPreview.PreviewSpanChanged += delegate { OnBeatmapPreviewSpanChanged(); };
            // T35：细分/倍速/缩放/seek 等视角状态变化 → 写回 BeatmapDoc（切页签不丢，v6 §4.2）
            _beatmapPreview.ViewStateChanged += delegate { OnBeatmapViewStateChanged(); };
            _beatmapPreview.PreviewLayersChanged += delegate
            {
                if (_previewEffectsSync) return;
                bool visible = _beatmapPreview.NoteAlignmentVisible;
                int opacity = (int)Math.Round(_beatmapPreview.NoteAlignmentOpacity * 100);
                bool background = _beatmapPreview.BackgroundImageVisible;
                int brightness = (int)Math.Round(_beatmapPreview.BackgroundBrightness * 100);
                if (_svEffectVisible[NoteAlignmentEffect] == visible && _svEffectOpacity[NoteAlignmentEffect] == opacity
                    && _svEffectVisible[BackgroundImageEffect] == background && _svEffectOpacity[BackgroundImageEffect] == brightness) return;
                _svEffectVisible[NoteAlignmentEffect] = visible;
                _svEffectOpacity[NoteAlignmentEffect] = opacity;
                _svEffectVisible[BackgroundImageEffect] = background;
                _svEffectOpacity[BackgroundImageEffect] = brightness;
                SyncPreviewEffectsPanel();
                CaptureChartSidebarToDoc(true);
            };
            _beatmapPreview.BookmarksChanged += delegate
            {
                BeatmapDoc target = CurrentBeatmapDoc();
                if (target == null) return;
                target.Bookmarks = _beatmapPreview.Bookmarks;
                MarkDirty();
            };
            EmbedBeatmapView(_beatmapPreview);
            ApplyPreviewEffectsToControl();   // T57：预览效果现在按谱面 doc 恢复，默认 4 组全显 100%
            BuildSvTrackHost();               // 04A：右侧独立 SV 轨道宿主（sibling；不改 BP 原绘制）
            BuildMappingPane();
        }

        /// <summary>T57：构建「谱面控件」左侧栏（默认顺序：文件选项 → 预览效果）。</summary>
        void BuildChartSidebar()
        {
            _chartSidebar = new SidebarHost();
            _chartSidebar.Dock = DockStyle.Left;
            // T77：动画节流只在播放时启用（暂停不限 60fps）；只读 B 的 IsPlaying，不改其状态
            _chartSidebar.IsPlayingProvider = delegate
            {
                return _beatmapPreview != null && _beatmapPreview.IsPlaying;
            };
            // 宽度沿用 T49 用户确认的“原 60%”：设计像素先给 144，Ui.Apply 缩放一次；
            // T123：随后 UpdateChartSidebarWidth 按窗口宽度做自适应（可读最小宽 + 20% 比例 + 上下限），
            // 修复 1080p/1440p + DPI100–175 下侧栏异常收窄，同时保证 4K 不回退。
            _chartSidebar.Width = 144;
            _chartSidebar.Margin = new Padding(0);
            _chartSidebar.LayoutChanged += delegate { OnChartSidebarChanged(); };

            _fileOptionsChild = new SidebarChild("file", L.T("文件选项", "File Options"));
            _previewEffectsChild = new SidebarChild("effects", L.T("预览效果", "Preview Effects"));
            _tempoChild = new SidebarChild("tempo", L.T("变速设置", "SV Settings"));
            _chartSidebar.Add(_fileOptionsChild);
            _chartSidebar.Add(_previewEffectsChild);
            _chartSidebar.Add(_tempoChild);

            for (int i = 0; i < GlobalSettings.PreviewLayerCount; i++)
            {
                _previewLayerVisible[i] = true;
                _previewLayerOpacity[i] = GlobalSettings.PreviewOpacityDefault;
            }
            BuildFileOptionsContent();
            BuildPreviewEffectsContent();
            BuildTempoContent();

            // Ui.Apply 之后按实际 DPI 再铺一次默认高度/行位置
            _afterUiApply.Add(delegate
            {
                // T135：先读软件级布局（默认高度写入会触发 LayoutChanged→settings 回写，读后写会丢失保存值）
                string savedSidebarLayout = GlobalSettings.ChartSidebarLayout;
                _applyingSidebarLayout = true;
                try
                {
                    _fileOptionsChild.RestoreExpandedHeight(Ui.S(180));
                    // 新默认为旧186的2.5倍；已存软件高度仍按原值恢复。
                    // 用户可再随意拖低，内容超出用右侧滚动条/滚轮翻看（不再强制最小高度）。
                    _previewEffectsChild.RestoreExpandedHeight(Ui.S(465));
                    _tempoChild.RestoreExpandedHeight(Ui.S(96));
                }
                finally { _applyingSidebarLayout = false; }
                if (!string.IsNullOrEmpty(savedSidebarLayout))
                {
                    ApplyChartSidebarSettings(savedSidebarLayout);
                    // 恢复软件级设置原值（默认高度写入阶段可能已回写覆盖）
                    string after = SerializeChartSidebarLayoutOnly();
                    if (after.Length > 0 && !string.Equals(after, GlobalSettings.ChartSidebarLayout, StringComparison.Ordinal))
                        GlobalSettings.ChartSidebarLayout = after;
                }
                UpdateChartSidebarWidth();   // T123：先按实际窗口宽算自适应宽度，再铺行
                _chartSidebar.LayoutItems();
                LayoutFileOptionsRows();
                LayoutPreviewEffectsRows();
                LayoutTempoRows();
            });
        }

        /// <summary>
        /// T123：低分辨率侧栏自适应宽度。根因：旧代码在 Ui.Apply 前把 Width 设为 Ui.S(144)，
        /// Ui.Apply 又乘一次 Scale → 实际宽 = 144×Scale²（175%=441，100%=144）；
        /// 低 DPI/低分辨率下绝对宽度过小、内容被压到不可读，高 DPI 下又偏宽且比例失衡。
        /// 新规则：实际像素 = clamp(窗口内容宽×20%, 可读最小 Ui.S(170), 上限 Ui.S(260))，
        /// 且不超过内容宽×28%（保证 note 预览区不被挤到不可用）；高分辨率上限不回退。
        /// </summary>
        internal static int ComputeChartSidebarWidth(int clientWidth)
        {
            return WorkspaceLayout.Clamp((int)Math.Round(clientWidth * 0.13), Ui.S(170), Ui.S(380));
        }

        internal void UpdateChartSidebarWidth() { LayoutWorkspace(); }

        /// <summary>T57：左侧栏小按钮样式（与全局小按钮同一观感）。</summary>
        Button SidebarButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = false;
            b.FlatStyle = FlatStyle.Flat;
            b.Font = Ui.SmallFont;
            b.BackColor = Ui.CardBg;
            b.ForeColor = Ui.Text;
            b.FlatAppearance.BorderColor = Ui.Border;
            b.UseVisualStyleBackColor = false;
            b.Cursor = Cursors.Hand;
            return b;
        }

        /// <summary>空白页可导入首份谱面；已有谱面可刷新、打开文本或双击同目录的另一谱面。</summary>
        void BuildFileOptionsContent()
        {
            _fileNoChartButton = SidebarButton(L.T("打开谱面...", "Open Beatmap…"));
            _fileNoChartButton.Click += delegate { OpenBeatmapIntoCurrentTab(); };
            _fileOptionsChild.AddRow(_fileNoChartButton);

            _fileButtons = new[] { SidebarButton(L.T("刷新note", "Reload Notes")), SidebarButton(L.T("刷新sv", "Reload SV")), SidebarButton("TXT") };
            _fileButtons[0].Click += delegate { RefreshBeatmapSection(true); };
            _fileButtons[1].Click += delegate { RefreshBeatmapSection(false); };
            _fileButtons[2].Click += delegate { OpenCurrentChartInNotepad(); };
            for (int i = 0; i < _fileButtons.Length; i++) _fileOptionsChild.AddRow(_fileButtons[i]);

            _fileListHeader = new Label();
            _fileListHeader.AutoSize = false;
            _fileListHeader.Font = Ui.SmallFont;
            _fileListHeader.ForeColor = Ui.Subtle;
            _fileListHeader.BackColor = Ui.CardBg;
            _fileListHeader.TextAlign = ContentAlignment.MiddleLeft;
            _fileListHeader.AutoEllipsis = true;
            _fileListHeader.Cursor = Cursors.Hand;
            _fileListHeader.Click += delegate
            {
                _fileListExpanded = !_fileListExpanded;
                LayoutFileOptionsRows();
            };
            _fileOptionsChild.AddRow(_fileListHeader);
            _fileOptionsChild.Rows.Resize += delegate { LayoutFileOptionsRows(); };
            _fileOptionsChild.StateChanged += delegate { LayoutFileOptionsRows(); };
            RefreshFileOptions();
        }

        /// <summary>T57：按当前谱面刷新「文件选项」两态（不新建页签）。</summary>
        void RefreshFileOptions()
        {
            if (_fileOptionsChild == null) return;
            bool hasChart = _beatmapPreview != null && _beatmapPreview.HasBeatmap &&
                            !string.IsNullOrEmpty(_beatmapPath);
            _fileOptionsChild.SetTitle(hasChart
                ? Path.GetFileNameWithoutExtension(_beatmapPath)
                : L.T("文件选项", "File Options"));

            _fileNoChartButton.Visible = !hasChart;
            for (int i = 0; i < _fileButtons.Length; i++) _fileButtons[i].Visible = hasChart;
            _fileListHeader.Visible = hasChart;

            // 重建目录列表行（其它 .osu，去扩展名）
            for (int i = _fileOptionsChild.Rows.Controls.Count - 1; i >= 0; i--)
            {
                Control c = _fileOptionsChild.Rows.Controls[i];
                if (c != null && Equals(c.Tag, "filelist"))
                    c.Dispose();
            }
            _fileLabels = new List<Label>();
            _fileRowPaths = new List<string>();
            if (_fileSelectedPath != null && !File.Exists(_fileSelectedPath)) _fileSelectedPath = null;
            if (hasChart)
            {
                try
                {
                    string dir = Path.GetDirectoryName(_beatmapPath);
                    string cur = Path.GetFullPath(_beatmapPath);
                    if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir))
                    {
                        List<string> names = new List<string>(Directory.GetFiles(dir, "*.osu"));
                        names.Sort(StringComparer.OrdinalIgnoreCase);   // 列表按文件名稳定排序
                        foreach (string f in names)
                        {
                            if (string.Equals(Path.GetFullPath(f), cur, StringComparison.OrdinalIgnoreCase)) continue;
                            string full = f;
                            Label lab = new Label();
                            lab.AutoSize = false;
                            lab.AutoEllipsis = false;                       // 中间省略由布局计算
                            lab.Font = Ui.SmallFont;
                            lab.ForeColor = Ui.Text;
                            lab.BackColor = Ui.CardBg;
                            lab.TextAlign = ContentAlignment.MiddleLeft;
                            lab.Text = Path.GetFileNameWithoutExtension(f);
                            lab.Tag = "filelist";
                            lab.Cursor = Cursors.Hand;
                            lab.Click += delegate
                            {
                                _fileSelectedPath = full;
                                UpdateFileListSelection();
                            };
                            lab.DoubleClick += delegate { OpenSiblingBeatmapFile(full); };
                            var menu = new ThemedContextMenuStrip();
                            menu.Items.Add(L.T("在新标签页中打开", "Open in New Tab"), null, delegate { OpenSiblingInNewTab(full); });
                            menu.Opening += delegate(object sender, System.ComponentModel.CancelEventArgs e)
                            {
                                if (HasMappingEditor) { e.Cancel = true; return; }
                                _fileSelectedPath = full;
                                UpdateFileListSelection();
                            };
                            lab.ContextMenuStrip = menu;
                            lab.Disposed += delegate { menu.Dispose(); };
                            _fileOptionsChild.AddRow(lab);
                            _fileLabels.Add(lab);
                            _fileRowPaths.Add(full);
                        }
                    }
                }
                catch { }
            }
            UpdateFileListSelection();
            LayoutFileOptionsRows();
        }

        /// <summary>T57/T62：文件列表选中高亮（子标题下方缩进一个全角字符）。</summary>
        void UpdateFileListSelection()
        {
            if (_fileLabels == null) return;
            for (int i = 0; i < _fileLabels.Count; i++)
            {
                Label lab = _fileLabels[i];
                string full = _fileRowPaths != null && i < _fileRowPaths.Count ? _fileRowPaths[i] : null;
                bool sel = _fileSelectedPath != null && full != null &&
                           string.Equals(full, _fileSelectedPath, StringComparison.OrdinalIgnoreCase);
                lab.BackColor = sel ? Ui.SelectedBg : Ui.CardBg;
                lab.ForeColor = sel ? Ui.Accent : Ui.Text;
            }
        }

        /// <summary>T57：文件选项行布局（首行按钮 / 三按钮 / 子标题 + 缩进一个全角字符的文件行）。</summary>
        void LayoutFileOptionsRows()
        {
            if (_fileOptionsChild == null || _fileButtons == null || _fileNoChartButton == null) return;
            int cw = Math.Max(Ui.S(40), _fileOptionsChild.ContentWidth);
            int rowH = Ui.S(22);
            int gap = Ui.S(2);
            int x = Ui.S(2);
            int y = 0;
            bool hasChart = _beatmapPreview != null && _beatmapPreview.HasBeatmap &&
                !string.IsNullOrEmpty(_beatmapPath);

            _fileNoChartButton.Visible = !hasChart;
            if (!hasChart)
            {
                _fileNoChartButton.SetBounds(x, y, Math.Max(Ui.S(40), cw - x - Ui.S(2)), rowH);
                y += rowH + gap;
                _fileOptionsChild.SetContentHeight(y);
                _fileListHeader.Visible = false;
                return;
            }

            int available = Math.Max(1, cw - x * 2);
            int totalWidth = gap * (_fileButtons.Length - 1), widest = 0;
            int[] widths = new int[_fileButtons.Length];
            for (int i = 0; i < widths.Length; i++)
            {
                widths[i] = TextRenderer.MeasureText(_fileButtons[i].Text, _fileButtons[i].Font).Width + Ui.S(8);
                totalWidth += widths[i];
                widest = Math.Max(widest, widths[i]);
            }
            int columns = totalWidth <= available ? widths.Length : widest * 2 + gap <= available ? 2 : 1;
            int left = x;
            for (int i = 0; i < _fileButtons.Length; i++)
            {
                int width = columns == widths.Length ? widths[i] + (available - totalWidth) / columns
                    : Math.Max(1, (available - (columns - 1) * gap) / columns);
                _fileButtons[i].SetBounds(left, y, width, rowH);
                left += width + gap;
                if ((i + 1) % columns == 0) { left = x; y += rowH + gap; }
            }
            if (widths.Length % columns != 0) y += rowH + gap;

            _fileListHeader.Text = (_fileListExpanded ? "∨ " : "> ") + L.T("本目录其他谱面", "Other Beatmaps");
            _fileListHeader.Visible = true;
            _fileListHeader.SetBounds(x, y, Math.Max(Ui.S(40), cw - x * 2), rowH);
            y += rowH;

            int indent = Ui.S(13);   // 一个全角字符
            if (_fileLabels != null)
            {
                for (int i = 0; i < _fileLabels.Count; i++)
                {
                    Label lab = _fileLabels[i];
                    lab.Visible = _fileListExpanded;
                    if (lab.Visible)
                    {
                        int rowW = Math.Max(Ui.S(30), cw - x - indent - Ui.S(2));
                        lab.SetBounds(x + indent, y, rowW, rowH);
                        // T62：文件行省略规则与标题一致——省略中间、保留首尾
                        string full = _fileRowPaths != null && i < _fileRowPaths.Count
                            ? Path.GetFileNameWithoutExtension(_fileRowPaths[i])
                            : lab.Text;
                        lab.Text = UiText.EllipsisMiddle(full, lab.Font, Math.Max(Ui.S(20), rowW - Ui.S(4)));
                        y += rowH;
                    }
                }
            }
            _fileOptionsChild.SetContentHeight(y);
        }

        void OpenSiblingBeatmapFile(string target)
        {
            if (HasMappingEditor || _fileRowPaths == null || !_fileRowPaths.Contains(target)) return;
            if (ConfirmBeatmapReplacement(L.T("打开其他谱面", "Open Another Beatmap"),
                    string.Format(L.T("用「{0}」替换当前页的谱面内容（含 Note、红线和绿线）？",
                        "Replace the current tab's notes, red lines and green lines with those from \"{0}\"?"),
                        Path.GetFileNameWithoutExtension(target))))
                LoadBeatmapFileIntoCurrentTab(target);
        }

        void OpenSiblingInNewTab(string path)
        {
            if (HasMappingEditor || _fileRowPaths == null || !_fileRowPaths.Contains(path)) return;
            OsuChart chart;
            try
            {
                chart = OsuChart.Load(path);
                if (chart.FormatVersion <= 0 || chart.Mode != 3 ||
                    (chart.HitObjects.Count == 0 && !BeatmapPreview.CanDisplayEmptyManiaChart(chart)))
                    throw new InvalidDataException(L.T("文件不是可显示的 osu!mania 谱面", "This file is not a supported osu!mania beatmap."));
            }
            catch (Exception ex)
            {
                SetPatternEditStatus(string.Format(L.T("打开新标签页失败：{0}", "Could not open a new tab: {0}"), ex.Message), true);
                return;
            }
            var page = CreateBlankBeatmapPage(UniqueBeatmapTabName(Path.GetFileNameWithoutExtension(path)));
            page.ChartPath = path;
            CaptureImportedChart(page, chart);
            AppendBeatmapPage(page);
        }

        /// <summary>T94：用记事本打开当前预览的 .osu（TXT 按钮）。无谱面时按钮隐藏；文件缺失给友好提示。</summary>
        void OpenCurrentChartInNotepad()
        {
            string path = _beatmapPath;
            if (string.IsNullOrEmpty(path))
            {
                MessageBox.Show(this, L.T("当前没有打开谱面。", "No beatmap is open."), "TXT", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            if (!File.Exists(path))
            {
                MessageBox.Show(this, string.Format(L.T("谱面文件不存在或已被移动：\n{0}", "The beatmap file is missing or has moved:\n{0}"), path), "TXT",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                RefreshFileOptions();
                return;
            }
            try
            {
                System.Diagnostics.Process.Start("notepad.exe", "\"" + path + "\"");
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, string.Format(L.T("无法用记事本打开：\n{0}", "Could not open in Notepad:\n{0}"), ex.Message), "TXT",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        /// <summary>T57：无谱面时的首行按钮——选择并读入当前页签（不新建页签）。</summary>
        void OpenBeatmapIntoCurrentTab()
        {
            using (OpenFileDialog f = new OpenFileDialog())
            {
                f.Title = L.T("打开 osu!mania 谱面", "Open osu!mania Beatmap");
                f.Filter = L.T("osu! 谱面 (*.osu)|*.osu|所有文件|*.*", "osu! Beatmaps (*.osu)|*.osu|All Files|*.*");
                if (f.ShowDialog(this) != DialogResult.OK) return;
                LoadBeatmapFileIntoCurrentTab(f.FileName);
            }
        }

        /// <summary>T57：把文件读进当前页签（复用页签，不新建）。</summary>
        internal bool LoadBeatmapFileIntoCurrentTab(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return false;
            _fileSelectedPath = null;
            return LoadBeatmapFile(path);
        }

        /// <summary>T57：「预览效果」子控件内容（4 行勾选 + 不透明度滑块；状态为谱面级）。</summary>
        void BuildPreviewEffectsContent()
        {
            string[] labels = { L.T("note和面头", "Notes / LN Heads"), L.T("面身", "LN Bodies"), L.T("面尾", "LN Tails"), L.T("节拍细分格线", "Beat Snap Grid") };
            _previewChecks = new CheckBox[GlobalSettings.PreviewLayerCount];
            _previewSliders = new TrackBar[GlobalSettings.PreviewLayerCount];
            _previewEffectsSync = true;
            try
            {
                for (int i = 0; i < GlobalSettings.PreviewLayerCount; i++)
                {
                    int layer = i;
                    CheckBox cb = new CheckBox();
                    cb.Text = labels[i];
                    cb.AutoSize = false;
                    cb.Font = Ui.SmallFont;
                    cb.ForeColor = Ui.Text;
                    cb.BackColor = Ui.CardBg;
                    cb.Checked = _previewLayerVisible[layer];
                    cb.CheckedChanged += delegate
                    {
                        if (_previewEffectsSync) return;
                        _previewLayerVisible[layer] = cb.Checked;
                        UpdatePreviewSliderVisibility(layer);
                        if (layer == GlobalSettings.PreviewLayerNotesAndHeads) UpdatePreviewEffectEnabledState();
                        OnPreviewLayerChanged();
                    };
                    _previewEffectsChild.AddRow(cb);
                    _previewChecks[i] = cb;

                    TrackBar bar = new ThemedTrackBar();
                    bar.Minimum = GlobalSettings.PreviewOpacityMin;
                    bar.Maximum = GlobalSettings.PreviewOpacityMax;
                    bar.TickStyle = TickStyle.None;
                    bar.SmallChange = 1;
                    bar.LargeChange = 10;
                    bar.AutoSize = false;
                    bar.BackColor = Ui.CardBg;
                    bar.Value = _previewLayerOpacity[layer];
                    bar.ValueChanged += delegate
                    {
                        if (_previewEffectsSync) return;
                        _previewLayerOpacity[layer] = bar.Value;
                        OnPreviewLayerChanged();
                    };
                    _previewEffectsChild.AddRow(bar);
                    _previewSliders[i] = bar;
                }

                // T129/R-0270：第5行「note线」= checkbox + opacity 滑块（默认不勾选/透明度100）
                _noteLinesCheck = PreviewEffectCheck(L.T("note线", "Note Lines"), _noteLinesVisible);
                _noteLinesCheck.CheckedChanged += delegate
                {
                    if (_previewEffectsSync) return;
                    _noteLinesVisible = _noteLinesCheck.Checked;
                    UpdatePreviewSliderVisibility(GlobalSettings.PreviewLayerNoteLines);
                    UpdatePreviewEffectEnabledState();
                    ApplyPreviewEffectsToControl();
                    CaptureChartSidebarToDoc(true);
                };
                _previewEffectsChild.AddRow(_noteLinesCheck);
                _noteLinesOpacitySlider = PreviewEffectSlider(_noteLinesOpacity);
                _noteLinesOpacitySlider.ValueChanged += delegate
                {
                    if (_previewEffectsSync) return;
                    _noteLinesOpacity = _noteLinesOpacitySlider.Value;
                    ApplyPreviewEffectsToControl();
                    CaptureChartSidebarToDoc(true);
                };
                _previewEffectsChild.AddRow(_noteLinesOpacitySlider);

                // T129/R-0270：第6行「面尾线」= note线附属项（checkbox+opacity，默认不勾选；
                // note线未勾选时整行灰化不可改、预览不渲染；子项状态保留，父项恢复后原样生效）
                _noteTailLinesCheck = PreviewEffectCheck(L.T("面尾线", "LN Tail Lines"), _noteTailLinesVisible);
                _noteTailLinesCheck.CheckedChanged += delegate
                {
                    if (_previewEffectsSync) return;
                    _noteTailLinesVisible = _noteTailLinesCheck.Checked;
                    UpdatePreviewSliderVisibility(GlobalSettings.PreviewLayerNoteTailLines);
                    ApplyPreviewEffectsToControl();
                    CaptureChartSidebarToDoc(true);
                };
                _previewEffectsChild.AddRow(_noteTailLinesCheck);
                _noteTailLinesOpacitySlider = PreviewEffectSlider(_noteTailLinesOpacity);
                _noteTailLinesOpacitySlider.ValueChanged += delegate
                {
                    if (_previewEffectsSync) return;
                    _noteTailLinesOpacity = _noteTailLinesOpacitySlider.Value;
                    ApplyPreviewEffectsToControl();
                    CaptureChartSidebarToDoc(true);
                };
                _previewEffectsChild.AddRow(_noteTailLinesOpacitySlider);
                // Independent chart display rows; never change SV participation or data.
                string[] svEffectLabels = { L.T("左侧SV轨", "Left SV Tracks"), L.T("右侧SV轨", "Right SV Tracks"), L.T("平均速度偏差", "Avg. Speed Deviation"), L.T("全谱轨", "Beatmap Overview"), L.T("底部挡板", "Bottom Cover"), L.T("书签线", "Bookmark Lines"), L.T("对齐提示", "Snap Alignment"), L.T("背景图片", "Background Image"), L.T("投机取巧", "Shorten LNs") };
                for (int i = 0; i < _svEffectChecks.Length; i++)
                {
                    int side = i;
                    CheckBox cb = PreviewEffectCheck(svEffectLabels[i], _svEffectVisible[i]);
                    TrackBar bar = PreviewEffectSlider(_svEffectOpacity[i]);
                    _svEffectChecks[i] = cb; _svEffectSliders[i] = bar;
                    cb.CheckedChanged += delegate {
                        if (_previewEffectsSync) return;
                        _svEffectVisible[side] = cb.Checked;
                        UpdatePreviewSliderVisibility(-1);
                        ApplyPreviewEffectsToControl(); CaptureChartSidebarToDoc(true);
                    };
                    bar.ValueChanged += delegate {
                        if (_previewEffectsSync) return;
                        _svEffectOpacity[side] = bar.Value;
                        ApplyPreviewEffectsToControl(); CaptureChartSidebarToDoc(true);
                    };
                    _previewEffectsChild.AddRow(cb); _previewEffectsChild.AddRow(bar);
                }
                _afterUiApply.Add(delegate {
                    if (_tip == null) return;
                    string message = L.T("背景图片亮度：最左为全黑，最右为原图；不改变谱面元素的不透明度。", "Adjusts background brightness from black to the original image. Beatmap elements keep their opacity.");
                    _tip.SetToolTip(_svEffectChecks[BackgroundImageEffect], message);
                    _tip.SetToolTip(_svEffectSliders[BackgroundImageEffect], message);
                    string shortening = L.T("缩短预览中的面身与面尾，最大缩短两个 Note 高度。", "Shortens LN bodies and tails in the preview by up to two note heights.");
                    _tip.SetToolTip(_svEffectChecks[HoldShorteningEffect], shortening);
                    _tip.SetToolTip(_svEffectSliders[HoldShorteningEffect], shortening);
                });
            }
            finally { _previewEffectsSync = false; }
            _previewEffectsChild.StateChanged += delegate { LayoutPreviewEffectsRows(); };
            _previewEffectsChild.Rows.Resize += delegate { LayoutPreviewEffectsRows(); };
            _previewEffectsChild.Rows.Paint += PaintPreviewEffectColumnDividers;
            UpdatePreviewSliderVisibility(-1);
            UpdatePreviewEffectEnabledState();
        }

        /// <summary>T129：预览效果行的统一 checkbox 样式（与基础4层一致：Ui.SmallFont/卡片底色/无自动尺寸）。</summary>
        CheckBox PreviewEffectCheck(string text, bool isChecked)
        {
            CheckBox cb = new CheckBox();
            cb.Text = text;
            cb.AutoSize = false;
            cb.Font = Ui.SmallFont;
            cb.ForeColor = Ui.Text;
            cb.BackColor = Ui.CardBg;
            cb.Checked = isChecked;
            return cb;
        }

        /// <summary>T129：预览效果行的统一 TrackBar 样式（0–100，步进1，无 Tick）。</summary>
        TrackBar PreviewEffectSlider(int value)
        {
            TrackBar bar = new ThemedTrackBar();
            bar.Minimum = GlobalSettings.PreviewOpacityMin;
            bar.Maximum = GlobalSettings.PreviewOpacityMax;
            bar.TickStyle = TickStyle.None;
            bar.SmallChange = 1;
            bar.LargeChange = 10;
            bar.AutoSize = false;
            bar.BackColor = Ui.CardBg;
            bar.Value = value;
            return bar;
        }

        /// <summary>
        /// T62/T129：预览效果联动灰化——父项关闭时子项/附属项灰化冻结但状态保留：
        /// 「note和面头」→面身/面尾；「note线」→面尾线；无谱面时整组禁用（T129 空态）。
        /// 渲染抑制由 B 负责（这里只做 UI 联动/状态保持）。
        /// </summary>
        void UpdatePreviewEffectEnabledState()
        {
            if (_previewChecks == null || _previewSliders == null || _previewChecks.Length < 4) return;
            bool hasChart = _beatmapPreview != null && _beatmapPreview.HasBeatmap;
            bool notesOn = hasChart && _previewChecks[GlobalSettings.PreviewLayerNotesAndHeads].Checked;
            SetPreviewRowEnabled(_previewChecks[GlobalSettings.PreviewLayerNotesAndHeads],
                                 _previewSliders[GlobalSettings.PreviewLayerNotesAndHeads], hasChart);
            for (int i = 1; i <= 2; i++)
                SetPreviewRowEnabled(_previewChecks[i], _previewSliders[i], notesOn);
            SetPreviewRowEnabled(_previewChecks[GlobalSettings.PreviewLayerBeatGrid],
                                 _previewSliders[GlobalSettings.PreviewLayerBeatGrid], hasChart);
            bool noteLinesOn = hasChart && _noteLinesVisible;
            // T132/T134 P0：父项 note线自身只受“有无谱面”门控（默认未勾选也必须可点击，
            // 否则把父项 Enabled 绑到自身 Checked 会造成默认禁用死锁）；子项面尾线才绑定父项可见性。
            SetPreviewRowEnabled(_noteLinesCheck, _noteLinesOpacitySlider, hasChart);
            SetPreviewRowEnabled(_noteTailLinesCheck, _noteTailLinesOpacitySlider, noteLinesOn);
            for (int i = 0; i < _svEffectChecks.Length; i++)
                SetPreviewRowEnabled(_svEffectChecks[i], _svEffectSliders[i],
                    IsNoteChildEffect(i + GlobalSettings.PreviewLayerLeftSv) ? notesOn : hasChart);
        }

        /// <summary>T129：单行启用/灰化（checkbox + slider；禁用时文字灰、滑块不可拖）。</summary>
        void SetPreviewRowEnabled(CheckBox cb, TrackBar bar, bool on)
        {
            if (cb != null)
            {
                cb.Enabled = on;
                cb.ForeColor = on ? Ui.Text : Ui.Subtle;
            }
            if (bar != null) bar.Enabled = on;
        }

        /// <summary>预览效果行随子控件宽度自适应，滑块右对齐，子项缩进。</summary>
        static readonly int[] EffectDisplayOrder = { 0, 1, 2, GlobalSettings.PreviewLayerHoldShortening, 10, 12, 3, 11, 4, 5, 6, 7, 8, 9, 13 };

        static bool IsNoteChildEffect(int id)
        {
            return id == GlobalSettings.PreviewLayerHoldBodies || id == GlobalSettings.PreviewLayerHoldTails
                || id == GlobalSettings.PreviewLayerBottomCover || id == GlobalSettings.PreviewLayerNoteAlignment
                || id == GlobalSettings.PreviewLayerHoldShortening;
        }

        void LayoutPreviewEffectsRows()
        {
            if (_previewEffectsChild == null || _previewChecks == null || _previewSliders == null) return;
            int w = Math.Max(Ui.S(40), _previewEffectsChild.ContentWidth);
            int minimumColumn = Ui.S(L.IsEnglish ? 216 : 175);
            int columns = _chartSidebar.HorizontalLayout ? Math.Min(3, Math.Max(1, w / minimumColumn)) : 1;
            int gap = Ui.S(8), rowH = Ui.S(26), high = 0;
            int cellW = Math.Max(1,(w - (columns-1)*gap)/columns);
            SetPreviewEffectColumnDividers(columns, cellW, gap);
            // Keep each parent and its children together: 6/5/4 or 8/7 rows.
            int column = 0, columnStart = 0;
            int nextColumn = columns == 3 ? 6 : columns == 2 ? 8 : EffectDisplayOrder.Length;
            for (int n = 0; n < EffectDisplayOrder.Length; n++)
            {
                if (n == nextColumn && column + 1 < columns)
                {
                    column++;
                    columnStart = n;
                    nextColumn += 5;
                }
                int id = EffectDisplayOrder[n];
                CheckBox check = id < 4 ? _previewChecks[id] : id == 4 ? _noteLinesCheck :
                    id == 5 ? _noteTailLinesCheck : _svEffectChecks[id-6];
                TrackBar slider = id < 4 ? _previewSliders[id] : id == 4 ? _noteLinesOpacitySlider :
                    id == 5 ? _noteTailLinesOpacitySlider : _svEffectSliders[id-6];
                if (check == null || slider == null) continue;
                bool child = IsNoteChildEffect(id) || id == GlobalSettings.PreviewLayerNoteTailLines;
                int x = column*(cellW+gap), y = (n-columnStart)*rowH, indent = child ? Ui.S(16) : 0;
                int labelW, sliderW;
                string label = L.IsEnglish ? check.Text : "平均速度偏差";
                int measured = TextRenderer.MeasureText(label, check.Font).Width + (L.IsEnglish ? indent : 0);
                ComputePreviewEffectsRowMetrics(cellW, measured, out labelW, out sliderW);
                check.SetBounds(x+Ui.S(2)+indent, y+Ui.S(2), Math.Max(Ui.S(40),labelW-indent), Ui.S(20));
                int sliderY = ((ThemedTrackBar)slider).ThumbAlignedTop(check, y);
                slider.SetBounds(x+cellW-Ui.S(2)-sliderW, sliderY, sliderW, Ui.S(22));
                high = Math.Max(high, y+rowH);
            }
            _previewEffectsChild.SetContentHeight(high+Ui.S(2));
        }

        /// <summary>把当前谱面的预览效果铺到预览控件。</summary>
        internal void ApplyPreviewEffectsToControl()
        {
            if (_beatmapPreview == null) return;
            bool syncing = _previewEffectsSync;
            _previewEffectsSync = true;
            try
            {
            _beatmapPreview.NotesAndHeadsVisible = _previewLayerVisible[GlobalSettings.PreviewLayerNotesAndHeads];
            _beatmapPreview.NotesAndHeadsOpacity = _previewLayerOpacity[GlobalSettings.PreviewLayerNotesAndHeads] / 100.0;
            _beatmapPreview.HoldBodiesVisible = _previewLayerVisible[GlobalSettings.PreviewLayerHoldBodies];
            _beatmapPreview.HoldBodiesOpacity = _previewLayerOpacity[GlobalSettings.PreviewLayerHoldBodies] / 100.0;
            _beatmapPreview.HoldTailsVisible = _previewLayerVisible[GlobalSettings.PreviewLayerHoldTails];
            _beatmapPreview.HoldTailsOpacity = _previewLayerOpacity[GlobalSettings.PreviewLayerHoldTails] / 100.0;
            _beatmapPreview.BeatGridVisible = _previewLayerVisible[GlobalSettings.PreviewLayerBeatGrid];
            _beatmapPreview.BeatGridOpacity = _previewLayerOpacity[GlobalSettings.PreviewLayerBeatGrid] / 100.0;
            _beatmapPreview.NoteLinesVisible = _noteLinesVisible;
            _beatmapPreview.NoteLinesOpacity = _noteLinesOpacity / 100.0;
            _beatmapPreview.NoteTailLinesVisible = _noteTailLinesVisible;
            _beatmapPreview.NoteTailLinesOpacity = _noteTailLinesOpacity / 100.0;
            _beatmapPreview.LeftSvVisible = _svEffectVisible[0];
            _beatmapPreview.LeftSvOpacity = _svEffectOpacity[0] / 100.0;
            _beatmapPreview.RightSvVisible = _svEffectVisible[1];
            _beatmapPreview.RightSvOpacity = _svEffectOpacity[1] / 100.0;
            int average = GlobalSettings.PreviewLayerAverageSpeed - GlobalSettings.PreviewLayerLeftSv;
            _beatmapPreview.SetAverageSpeedEffect(_svEffectVisible[average], _svEffectOpacity[average] / 100.0);
            int overview = GlobalSettings.PreviewLayerOverview - GlobalSettings.PreviewLayerLeftSv;
            _beatmapPreview.SetOverviewEffect(_svEffectVisible[overview], _svEffectOpacity[overview] / 100.0);
            _beatmapPreview.SetBottomCoverEffect(_svEffectVisible[BottomCoverEffect], _svEffectOpacity[BottomCoverEffect] / 100.0);
            _beatmapPreview.SetBookmarkLineEffect(_svEffectVisible[BookmarkEffect], _svEffectOpacity[BookmarkEffect] / 100.0);
            _beatmapPreview.SetNoteAlignmentEffect(_svEffectVisible[NoteAlignmentEffect], _svEffectOpacity[NoteAlignmentEffect] / 100.0);
            _beatmapPreview.SetBackgroundImageEffect(_svEffectVisible[BackgroundImageEffect], _svEffectOpacity[BackgroundImageEffect] / 100.0);
            _beatmapPreview.SetHoldShorteningEffect(_svEffectVisible[HoldShorteningEffect], _svEffectOpacity[HoldShorteningEffect]);
            }
            finally { _previewEffectsSync = syncing; }
        }

        /// <summary>把效果状态回铺到面板控件并抑制事件。</summary>
        void SyncPreviewEffectsPanel()
        {
            if (_previewChecks == null || _previewSliders == null) return;
            _previewEffectsSync = true;
            try
            {
                for (int i = 0; i < GlobalSettings.PreviewLayerCount; i++)
                {
                    if (_previewChecks[i] != null) _previewChecks[i].Checked = _previewLayerVisible[i];
                    if (_previewSliders[i] != null) _previewSliders[i].Value = _previewLayerOpacity[i];
                }
                if (_noteLinesCheck != null) _noteLinesCheck.Checked = _noteLinesVisible;
                if (_noteLinesOpacitySlider != null) _noteLinesOpacitySlider.Value = _noteLinesOpacity;
                if (_noteTailLinesCheck != null) _noteTailLinesCheck.Checked = _noteTailLinesVisible;
                if (_noteTailLinesOpacitySlider != null) _noteTailLinesOpacitySlider.Value = _noteTailLinesOpacity;
                for (int i = 0; i < _svEffectChecks.Length; i++) {
                    if (_svEffectChecks[i] != null) _svEffectChecks[i].Checked = _svEffectVisible[i];
                    if (_svEffectSliders[i] != null) _svEffectSliders[i].Value = _svEffectOpacity[i];
                }
            }
            finally { _previewEffectsSync = false; }
            UpdatePreviewSliderVisibility(-1);
            UpdatePreviewEffectEnabledState();
        }

        // ================= T94：变速设置子控件（基准BPM + 选取红线，谱面级 BaseBpm） =================

        /// <summary>T94/T102：构造「变速设置」内容（基准BPM 标签 + 数字输入框 + 选取红线，
        /// 三者同一行；按用户 R-0240 删除控件内说明/状态注释文字）。</summary>
        void BuildTempoContent()
        {
            _tempoSync = true;
            try
            {
                _baseBpmLabel = TempoLabel(L.T("基准BPM", "Base BPM"), false);
                _tempoChild.AddRow(_baseBpmLabel);
                _baseBpmBox = new TextBox();
                InputStyle.ApplySidebar(_baseBpmBox, Ui.S(22));
                _baseBpmBox.BackColor = Ui.CardBg;
                _baseBpmBox.ForeColor = Ui.Text;
                _baseBpmBox.TextAlign = HorizontalAlignment.Left;
                _baseBpmBox.TextChanged += delegate { OnBaseBpmTextChanged(); };
                _baseBpmBox.Leave += delegate { CommitTempoInputToDoc(); };
                _baseBpmBox.KeyDown += delegate (object s, KeyEventArgs e)
                {
                    if (e.KeyCode == Keys.Enter)
                    {
                        CommitTempoInputToDoc();
                        e.SuppressKeyPress = true;
                    }
                };
                _tempoChild.AddRow(_baseBpmBox);

                _pickRedLineButton = SidebarButton(L.T("选取红线", "Pick Red Line"));
                _pickRedLineButton.Font = Ui.SmallFont;   // T115：与文件按钮/预览效果等控制栏 8.25pt 一致
                _pickRedLineButton.Click += delegate { PickRedLineForBaseBpm(); };
                _tempoChild.AddRow(_pickRedLineButton);
                _editRedLinesButton = SidebarButton(L.T("红线设置", "Edit Red Lines"));
                _editRedLinesButton.Click += delegate { EditRedLines(); };
                _previewTimingButton = SidebarButton(L.T("预览Timing列表", "Preview Timing"));
                _previewTimingButton.Click += delegate { PreviewFinalTiming(); };
                _shiftBeatmapButton = SidebarButton(L.T("整体平移", "Shift Beatmap"));
                _shiftBeatmapButton.Click += delegate { OpenBeatmapShift(); };
                _tempoActions = new[] { _editRedLinesButton, _previewTimingButton, _shiftBeatmapButton };
                foreach (var action in _tempoActions) _tempoChild.AddRow(action);
                BuildAverageSpeedStyleRows();

                _tempoChild.StateChanged += delegate { LayoutTempoRows(); };
                _tempoChild.Rows.Resize += delegate { LayoutTempoRows(); };
            }
            finally { _tempoSync = false; }
            LayoutTempoRows();
            SyncTempoPanel();
        }

        Label TempoLabel(string text, bool subtle)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = false;
            l.Font = Ui.SmallFont;   // T115：与文件按钮/预览效果等控制栏 8.25pt 一致
            l.ForeColor = subtle ? Ui.Subtle : Ui.Text;
            l.BackColor = Ui.CardBg;
            l.TextAlign = ContentAlignment.MiddleLeft;
            l.AutoEllipsis = true;
            return l;
        }

        /// <summary>T102：变速设置行布局——一行三段 [基准BPM 标签][数字输入框][选取红线 按钮]，
        /// 宽度按 Ui 间距/字号自适应：窄时标签缩为“BPM”，输入框保底、按钮文字不裁切。</summary>
        void LayoutTempoRows()
        {
            if (_tempoChild == null || _baseBpmBox == null || _pickRedLineButton == null) return;
            int w = Math.Max(Ui.S(40), _tempoChild.ContentWidth);
            int x = Ui.S(2);
            int right = Ui.S(2);
            int rowH = Ui.S(22);   // T111：9pt 行高（175% 38px）
            int labelFull = TextRenderer.MeasureText(L.T("基准BPM", "Base BPM"), _baseBpmLabel.Font).Width;
            int labelShort = TextRenderer.MeasureText("BPM", _baseBpmLabel.Font).Width;
            // Flat buttons need border/interior space beyond the measured glyphs.
            // Do not feed GetPreferredSize back into this row: GrowOnly may use
            // the last assigned bounds and grow again on every layout callback.
            int buttonText = TextRenderer.MeasureText(_pickRedLineButton.Text, _pickRedLineButton.Font).Width + Ui.S(6);
            int labelW, boxW, buttonW;
            bool shortLabel;
            ComputeTempoRowMetrics(w - x - right, labelFull, labelShort, buttonText,
                out labelW, out boxW, out buttonW, out shortLabel);
            _baseBpmLabel.Visible = labelW > 0;
            _baseBpmLabel.Text = shortLabel ? "BPM" : L.T("基准BPM", "Base BPM");
            _baseBpmLabel.SetBounds(x, 0, labelW, rowH);
            int boxX = x + (labelW > 0 ? labelW + Ui.S(2) : 0);
            _baseBpmBox.SetBounds(boxX, 0, boxW, rowH);
            _pickRedLineButton.SetBounds(boxX + boxW + Ui.S(2), 0, buttonW, rowH);
            int next = rowH + Ui.S(4);
            if (_tempoActions != null) next = LayoutTempoActions(x, next, w - x - right, rowH);
            _tempoChild.SetContentHeight(LayoutAverageSpeedStyleRows(x, next, w - x - right));
        }

        /// <summary>T102：一行布局纯计算（可单测，不依赖窗体）。
        /// 保证：三段总宽 ≤ 内容宽、按钮文字不裁切、输入框保底；窄时标签先缩为 “BPM”，
        /// 再窄时隐藏标签，保证输入框与按钮仍完整可读。</summary>
        internal static void ComputeTempoRowMetrics(int contentWidth, int labelFullWidth, int labelShortWidth,
            int buttonTextWidth, out int labelW, out int boxW, out int buttonW, out bool shortLabel)
        {
            int gap = Ui.S(2);
            int minBox = Ui.S(24);   // T107：12pt 下最低输入宽
            int buttonPad = Ui.S(6);
            buttonW = Math.Max(Ui.S(40), buttonTextWidth + buttonPad);
            labelW = Math.Max(Ui.S(16), labelFullWidth + Ui.S(2));
            shortLabel = false;
            int avail = Math.Max(Ui.S(40), contentWidth);
            if (labelW + gap + minBox + gap + buttonW > avail)
            {
                shortLabel = true;
                labelW = Math.Max(Ui.S(14), labelShortWidth + Ui.S(2));
            }
            if (labelW + gap + minBox + gap + buttonW > avail)
            {
                buttonW = Math.Max(buttonTextWidth + Ui.S(10), Ui.S(28));   // 收按钮内边距但保文字完整
                minBox = Ui.S(16);
            }
            if (labelW + gap + minBox + gap + buttonW > avail)
                labelW = 0;   // 再窄：隐藏标签，保输入框与按钮完整
            boxW = Math.Max(minBox, avail - (labelW > 0 ? labelW + gap : 0) - buttonW - gap);
            int total = (labelW > 0 ? labelW + gap : 0) + boxW + gap + buttonW;
            if (total > avail)
                boxW = Math.Max(1, avail - (labelW > 0 ? labelW + gap : 0) - buttonW - gap);
        }

        /// <summary>T94：当前页签的谱面 doc（无谱面/空页签 = null）。</summary>
        internal BeatmapDoc CurrentBeatmapDoc()
        {
            string path = CurrentBeatmapTabPath;
            if (string.IsNullOrEmpty(path)) return null;
            return BeatmapDocFor(path, false);
        }

        /// <summary>T94：effective 基准BPM = 显式 BaseBpm（&gt;0）否则最长红线区间 BPM（C 的 ComputeDefaultBaseBpm）。</summary>
        internal double EffectiveBaseBpm(BeatmapDoc bm, OsuChart chart)
        {
            if (bm != null && bm.BaseBpm > 0) return bm.BaseBpm;
            return chart == null ? 0 : chart.ComputeDefaultBaseBpm();
        }

        internal static string FormatBaseBpm(double bpm)
        {
            if (bpm <= 0) return "";
            return bpm.ToString("0.###", CultureInfo.InvariantCulture);
        }

        internal static bool TryParseBaseBpm(string text, out double bpm)
        {
            bpm = 0;
            if (string.IsNullOrEmpty(text)) return false;
            string t = text.Trim();
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out bpm) &&
                !double.TryParse(t, NumberStyles.Float, CultureInfo.CurrentCulture, out bpm))
                return false;
            if (double.IsNaN(bpm) || double.IsInfinity(bpm)) return false;
            return true;
        }

        /// <summary>T94：把 doc 的 BaseBpm 回铺到变速设置（无谱面禁用/空态；自动时显示计算默认值）。</summary>
        internal void SyncTempoPanel()
        {
            if (_tempoChild == null || _baseBpmBox == null) return;
            _tempoDirty = false;
            BeatmapDoc bm = CurrentBeatmapDoc();
            OsuChart chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            bool hasChart = _beatmapPreview != null && _beatmapPreview.HasBeatmap && bm != null && chart != null;
            _tempoSync = true;
            try
            {
                if (!hasChart)
                {
                    _baseBpmBox.Text = "";
                }
                else
                {
                    double effective = EffectiveBaseBpm(bm, chart);
                    _baseBpmBox.Text = FormatBaseBpm(effective);
                }
            }
            finally { _tempoSync = false; }
            _baseBpmBox.Enabled = hasChart;
            if (_tempoActions != null)
                foreach (var action in _tempoActions) action.Enabled = hasChart && !bm.SvUnsupported;
            if (_pickRedLineButton != null)
                _pickRedLineButton.Enabled = hasChart && bm != null && chart != null &&
                                            chart.UninheritedPoints.Count > 0;
            SyncAverageSpeedStyleButtons();
        }

        /// <summary>T94：输入框文字变化（合法小数即写入 doc.BaseBpm 并通知 B；不合法等 Enter/Leave 处理）。</summary>
        void OnBaseBpmTextChanged()
        {
            if (_tempoSync || _busy) return;
            _tempoDirty = true;
            BeatmapDoc bm = CurrentBeatmapDoc();
            if (bm == null) return;
            double v;
            if (!TryParseBaseBpm(_baseBpmBox.Text, out v) || v <= 0) return;
            double clamped = BeatmapDoc.ClampBaseBpm(v);
            if (Math.Abs(bm.BaseBpm - clamped) < 1e-9) return;
            bm.SetBaseBpm(clamped);
            MarkDirty();
            NotifyPreviewBaseBpm();
        }

        /// <summary>T94：提交输入框（Enter/Leave/切页签/保存前）：**仅用户改过才写 doc**（否则只回显自动值）；
        /// 合法→写 doc+同步+通知；非法→回显有效值。</summary>
        internal void CommitTempoInputToDoc()
        {
            if (_tempoSync || _baseBpmBox == null) return;
            if (!_tempoDirty) { SyncTempoPanel(); return; }
            BeatmapDoc bm = CurrentBeatmapDoc();
            OsuChart chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            if (bm == null || chart == null) return;
            double v;
            if (!TryParseBaseBpm(_baseBpmBox.Text, out v) || v <= 0)
            {
                SyncTempoPanel();
                return;
            }
            double clamped = BeatmapDoc.ClampBaseBpm(v);
            if (Math.Abs(bm.BaseBpm - clamped) > 1e-9)
            {
                bm.SetBaseBpm(clamped);
                MarkDirty();
            }
            SyncTempoPanel();
            NotifyPreviewBaseBpm();
        }

        /// <summary>T94：「选取红线」对话框（三列 时间/毫秒数/BPM，按毫秒排序）；确定后写 doc.BaseBpm 并通知 B。</summary>
        void PickRedLineForBaseBpm()
        {
            BeatmapDoc bm = CurrentBeatmapDoc();
            OsuChart chart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            if (bm == null || chart == null || chart.UninheritedPoints.Count == 0) return;
            using (RedLinePickerForm d = new RedLinePickerForm(chart.UninheritedPoints))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                double bpm = BeatmapDoc.ClampBaseBpm(d.SelectedBpm);
                if (bpm <= 0) return;
                bm.SetBaseBpm(bpm);
                MarkDirty();
                SyncTempoPanel();
                NotifyPreviewBaseBpm();
            }
        }

        /// <summary>T94：把 effective 基准BPM 传给 B（T97 红线轨立即重绘；0=自动，B 自行按最长红线区间处理）。</summary>
        internal void NotifyPreviewBaseBpm()
        {
            if (_beatmapPreview == null || !_beatmapPreview.HasBeatmap) return;
            OsuChart chart = _beatmapPreview.Chart;
            if (chart == null) return;
            double effective = EffectiveBaseBpm(CurrentBeatmapDoc(), chart);
            _beatmapPreview.SetBaseBpm(effective);
        }

        /// <summary>T57：用户改了预览效果 → 实时重绘 + 写回当前谱面 doc（谱面级状态）。</summary>
        void OnPreviewLayerChanged()
        {
            ApplyPreviewEffectsToControl();
            CaptureChartSidebarToDoc(markDirty: true);
        }

        /// <summary>T135：左侧栏布局（顺序/高度/折叠）是软件级信息，存 settings.ini 并即时写入；
        /// 项目文件只存预览效果 layers（谱面级）。</summary>
        void OnChartSidebarChanged()
        {
            if (_busy || _applyingSidebarLayout) return;
            string settingsLayout = SerializeChartSidebarLayoutOnly();
            if (settingsLayout.Length > 0)
                GlobalSettings.ChartSidebarLayout = settingsLayout;   // setter 内部立即 Save()
            CaptureChartSidebarToDoc(markDirty: true);
        }

        /// <summary>T135：把预览效果层状态序列化进当前谱面 doc（layout 已改存 settings.ini）。</summary>
        void CaptureChartSidebarToDoc(bool markDirty)
        {
            if (_beatmapPreview == null || !_beatmapPreview.HasBeatmap) return;
            string path = CurrentBeatmapTabPath;
            if (string.IsNullOrEmpty(path)) return;
            BeatmapDoc bm = BeatmapDocFor(path, true);
            if (bm == null) return;
            string layout = SerializeChartSidebarForDoc();
            if (!string.Equals(bm.ControlLayout, layout, StringComparison.Ordinal))
            {
                bm.ControlLayout = layout;
                if (markDirty) MarkDirty();
            }
        }

        /// <summary>T135：软件级侧栏布局（顺序/高度/折叠）——写 settings.ini，不含预览 layers。</summary>
        internal string SerializeChartSidebarLayoutOnly()
        {
            if (_chartSidebar == null) return "";
            string[] order = _chartSidebar.OrderKeys;
            StringBuilder hs = new StringBuilder();
            StringBuilder cs = new StringBuilder();
            float sc = Math.Max(0.01f, Ui.Scale);
            for (int i = 0; i < order.Length; i++)
            {
                SidebarChild c = _chartSidebar.Find(order[i]);
                if (i > 0) { hs.Append(','); cs.Append(','); }
                double designH = c == null ? 150 : c.PreferredHeight / sc;
                hs.Append(designH.ToString("0.####", CultureInfo.InvariantCulture));
                cs.Append(c != null && c.Collapsed ? "1" : "0");
            }
            return "A1;order=" + string.Join(",", order) + ";h=" + hs + ";c=" + cs;
        }

        /// <summary>T135：谱面项目文件里只存预览效果 layers（谱面级）；布局属软件级 settings.ini。</summary>
        internal string SerializeChartSidebarForDoc()
        {
            return "A1;layers=" + SerializePreviewLayers() +
                (_beatmapPreview == null ? "" : _beatmapPreview.SerializeAverageSpeedSettings());
        }

        /// <summary>按效果索引序列化可见性和滑块值。</summary>
        string SerializePreviewLayers()
        {
            StringBuilder layers = new StringBuilder();
            for (int i = 0; i < GlobalSettings.PreviewLayerCount; i++)
            {
                if (i > 0) layers.Append(',');
                layers.Append(_previewLayerVisible[i] ? "1" : "0");
                layers.Append(':');
                layers.Append(_previewLayerOpacity[i].ToString(CultureInfo.InvariantCulture));
            }
            layers.Append(',');
            layers.Append(_noteLinesVisible ? "1" : "0");
            layers.Append(':');
            layers.Append(_noteLinesOpacity.ToString(CultureInfo.InvariantCulture));
            layers.Append(',');
            layers.Append(_noteTailLinesVisible ? "1" : "0");
            layers.Append(':');
            layers.Append(_noteTailLinesOpacity.ToString(CultureInfo.InvariantCulture));
            for (int i = 0; i < _svEffectVisible.Length; i++)
                layers.Append(',').Append(_svEffectVisible[i] ? "1" : "0").Append(':').Append(_svEffectOpacity[i].ToString(CultureInfo.InvariantCulture));
            return layers.ToString();
        }

        internal static int DefaultChartSidebarHeight(string key)
        { return key == "effects" ? 465 : key == "file" ? 180 : 96; }
        static double[] DefaultChartSidebarHeights(string[] order)
        {
            var heights = new double[order.Length];
            for (int i = 0; i < order.Length; i++) heights[i] = DefaultChartSidebarHeight(order[i]);
            return heights;
        }

        /// <summary>应用谱面级预览效果和平均速度偏差设置。</summary>
        internal void ApplyChartSidebarLayout(string layout)
        {
            bool[] visible = { true, true, true, true, false, false, true, true, false, true, false, true, false, false, false };
            int[] opacity = new int[GlobalSettings.PreviewEffectCount];
            for (int i = 0; i < opacity.Length; i++) opacity[i] = GlobalSettings.PreviewOpacityDefault;
            opacity[GlobalSettings.PreviewLayerHoldShortening] = 0;

            Dictionary<string, string> fields = ParseSidebarFields(layout);
            string layers;
            if (fields.TryGetValue("layers", out layers))
            {
                string[] parts = layers.Split(',');
                for (int i = 0; i < Math.Min(parts.Length, visible.Length); i++)
                {
                    string[] pair = parts[i].Split(':');
                    if (pair.Length != 2) continue;
                    string flag = pair[0].Trim();
                    if (flag == "0" || flag == "1") visible[i] = flag == "1";
                    int value;
                    if (int.TryParse(pair[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
                        opacity[i] = Math.Max(GlobalSettings.PreviewOpacityMin, Math.Min(GlobalSettings.PreviewOpacityMax, value));
                }
            }

            Array.Copy(visible, _previewLayerVisible, GlobalSettings.PreviewLayerCount);
            Array.Copy(opacity, _previewLayerOpacity, GlobalSettings.PreviewLayerCount);
            _noteLinesVisible = visible[GlobalSettings.PreviewLayerNoteLines];
            _noteLinesOpacity = opacity[GlobalSettings.PreviewLayerNoteLines];
            _noteTailLinesVisible = visible[GlobalSettings.PreviewLayerNoteTailLines];
            _noteTailLinesOpacity = opacity[GlobalSettings.PreviewLayerNoteTailLines];
            Array.Copy(visible, GlobalSettings.PreviewLayerLeftSv, _svEffectVisible, 0, _svEffectVisible.Length);
            Array.Copy(opacity, GlobalSettings.PreviewLayerLeftSv, _svEffectOpacity, 0, _svEffectOpacity.Length);

            string averageSpeed, tails;
            fields.TryGetValue("speeddev", out averageSpeed);
            if (_beatmapPreview != null)
                _beatmapPreview.ApplyAverageSpeedSettings(averageSpeed, !fields.TryGetValue("speeddevtails", out tails) || tails != "0");
            SyncPreviewEffectsPanel();
            ApplyPreviewEffectsToControl();
            if (_chartSidebar != null) _chartSidebar.LayoutItems();
            LayoutFileOptionsRows();
            LayoutPreviewEffectsRows();
            LayoutTempoRows();
            SyncTempoPanel();
        }

        static Dictionary<string, string> ParseSidebarFields(string layout)
        {
            var fields = new Dictionary<string, string>();
            if (string.IsNullOrEmpty(layout) || !layout.StartsWith("A1;", StringComparison.Ordinal))
                return fields;

            foreach (string part in layout.Split(';'))
            {
                int eq = part.IndexOf('=');
                if (eq > 0) fields[part.Substring(0, eq)] = part.Substring(eq + 1);
            }
            return fields;
        }

        /// <summary>从软件设置应用侧栏顺序、高度与折叠状态。</summary>
        internal void ApplyChartSidebarSettings(string layout)
        {
            if (_chartSidebar == null || string.IsNullOrEmpty(layout) ||
                !layout.StartsWith("A1;", StringComparison.Ordinal)) return;
            string[] order = { "file", "effects", "tempo" };
            double[] heights = { 180, 465, 96 };
            bool[] collapsed = { false, false, false };
            try
            {
                Dictionary<string, string> kv = ParseSidebarFields(layout);
                string v;
                if (kv.TryGetValue("order", out v))
                {
                    List<string> list = new List<string>();
                    foreach (string k in v.Split(','))
                    {
                        string key = k.Trim();
                        if ((key == "file" || key == "effects" || key == "tempo") && !list.Contains(key)) list.Add(key);
                    }
                    if (list.Count > 0)
                    {
                        foreach (string k in order) if (!list.Contains(k)) list.Add(k);
                        order = list.ToArray();
                        heights = DefaultChartSidebarHeights(order);
                    }
                }
                if (kv.TryGetValue("h", out v))
                {
                    string[] parts = v.Split(',');
                    heights = new double[order.Length];
                    for (int i = 0; i < heights.Length; i++)
                    {
                        double n = DefaultChartSidebarHeight(order[i]), parsed;
                        if (i < parts.Length && double.TryParse(parts[i], NumberStyles.Float,
                            CultureInfo.InvariantCulture, out parsed) && !double.IsNaN(parsed) && !double.IsInfinity(parsed))
                            n = parsed;
                        heights[i] = Math.Max(SidebarChild.DesignHeaderHeight + 26, Math.Min(8192, n));
                    }
                }
                if (kv.TryGetValue("c", out v))
                {
                    string[] parts = v.Split(',');
                    collapsed = new bool[order.Length];
                    for (int i = 0; i < collapsed.Length; i++)
                        collapsed[i] = i < parts.Length && parts[i].Trim() == "1";
                }
            }
            catch { }

            _applyingSidebarLayout = true;
            try
            {
                _chartSidebar.SetOrder(order);
                for (int i = 0; i < order.Length; i++)
                {
                    SidebarChild c = _chartSidebar.Find(order[i]);
                    if (c == null) continue;
                    c.RestoreExpandedHeight(heights[i] * Ui.Scale);
                    c.Collapsed = collapsed[i];
                }
                if (LayoutPrefs.Mode == WorkspaceDock.Sides) _chartSidebar.EnsureExpandedSection();
            }
            finally { _applyingSidebarLayout = false; }
        }

        /// <summary>T42/T129：取消勾选时隐藏该行拖动条；layer&ndash;1 表示刷新全部行；4=note线、5=面尾线。</summary>
        void UpdatePreviewSliderVisibility(int layer)
        {
            for (int i = 0; i < _svEffectChecks.Length; i++)
                if (_svEffectSliders[i] != null && _svEffectChecks[i] != null)
                    _svEffectSliders[i].Visible = _svEffectChecks[i].Checked;
            if (_previewSliders != null && _previewChecks != null)
            {
                for (int i = 0; i < _previewSliders.Length; i++)
                {
                    if (layer >= 0 && i != layer) continue;
                    if (_previewSliders[i] == null) continue;
                    _previewSliders[i].Visible = _previewChecks[i].Checked;
                }
            }
            if ((layer < 0 || layer == GlobalSettings.PreviewLayerNoteLines) &&
                _noteLinesOpacitySlider != null && _noteLinesCheck != null)
                _noteLinesOpacitySlider.Visible = _noteLinesCheck.Checked;
            if ((layer < 0 || layer == GlobalSettings.PreviewLayerNoteTailLines) &&
                _noteTailLinesOpacitySlider != null && _noteTailLinesCheck != null)
                _noteTailLinesOpacitySlider.Visible = _noteTailLinesCheck.Checked;
        }

        /// <summary>T49：给「预览效果」行算宽度（像素）。先保文字列（文案 + 勾选框图标），
        /// 剩余给不透明度滑块；空间不足时滑块收到最小值，保证文字不裁切、滑块仍右对齐。</summary>
        internal static void ComputePreviewEffectsRowMetrics(int panelWidth, int measuredTextWidth,
            out int checkWidth, out int sliderWidth)
        {
            int left = Ui.S(8);
            int right = Ui.S(8);
            int gap = Ui.S(4);
            int sliderMin = Ui.S(24);
            int sliderMax = Ui.S(84);
            int labelW = measuredTextWidth + Ui.S(20);   // + 勾选框图标占位
            sliderWidth = Math.Max(sliderMin, Math.Min(sliderMax,
                panelWidth - left - right - gap - labelW));
            checkWidth = Math.Max(Ui.S(40), panelWidth - left - right - gap - sliderWidth);
        }

        /// <summary>
        /// 把谱面编辑器的实际控件嵌进谱面视图（T6 起嵌 B 的 BeatmapPreview）。
        /// T57：预览控件 Fill 先加、左侧「谱面控件」栏 Dock Left 后加（与卡片/工具条同一停靠顺序）。
        /// </summary>
        internal void EmbedBeatmapView(Control view)
        {
            if (_beatmapBody == null || _beatmapBody.IsDisposed || view == null) return;
            BeatmapPreview oldPreview = _beatmapPreview;
            if (oldPreview != null)
            {
                oldPreview.DetachPatternPainter();
                if (_svTrackHost != null) _svTrackHost.DetachPreview();
            }
            _beatmapBody.Controls.Clear();
            if (oldPreview != null && !object.ReferenceEquals(oldPreview, view))
            {
                try { oldPreview.Dispose(); } catch { }
            }
            view.Dock = DockStyle.None;
            _beatmapBody.Controls.Add(view);
            BeatmapPreview newPreview = view as BeatmapPreview;
            if (newPreview != null) _beatmapPreview = newPreview;
            AttachWorkspace(view);
            if (_svTrackHost != null && !_svTrackHost.IsDisposed && !_beatmapBody.Controls.Contains(_svTrackHost))
            {
                _svTrackHost.Dock = DockStyle.None;
                _svTrackHost.Visible = false;
                _beatmapBody.Controls.Add(_svTrackHost);
            }
            if (_svTrackCollapseButton != null && !_svTrackCollapseButton.IsDisposed
                && !_beatmapBody.Controls.Contains(_svTrackCollapseButton))
            {
                _svTrackCollapseButton.Visible = false;
                _beatmapBody.Controls.Add(_svTrackCollapseButton);
            }
            AttachMappingPane(view);
            if (_patternPainter != null && _beatmapPreview != null)
            {
                _patternPainter.Rebind(_beatmapPreview);
                _beatmapPreview.AttachPatternPainter(_patternPainter);
                if (_svTrackHost != null) _svTrackHost.AttachPreview(_beatmapPreview);
                RefreshPatternHostData();
                UpdateSvTrackWidth();
                _beatmapPreview.Invalidate();
            }
        }

        /// <summary>
        /// 读入一张 .osu 并刷到谱面预览（「打开谱面…」和命令行演示都走它）。
        /// 成功时把当前谱面页签对齐到这张谱面（空白页签改名为文件名），随后刷新页签条。
        /// 失败只用状态栏红字提示（原因在 B 的 LastError 里），不弹模态框，避免打断输入。
        /// </summary>
        internal bool LoadBeatmapFile(string path)
        {
            if (_beatmapPreview == null || string.IsNullOrEmpty(path)) return false;

            BeatmapDoc previous = CurrentBeatmapDoc();
            string oldPath = previous == null ? null : previous.ChartPath;
            string oldText = previous == null ? null : previous.ChartText;
            _beatmapLoadError = null;
            _beatmapLoadErrorTitle = L.T("打开谱面失败", "Could Not Open Beatmap");
            OsuChart replacement = null;
            if (!string.IsNullOrEmpty(oldText) && _beatmapPreview.HasBeatmap)
            {
                try
                {
                    replacement = OsuChart.Load(path);
                    if (replacement.HitObjects.Count == 0 && !BeatmapPreview.CanDisplayEmptyManiaChart(replacement))
                        throw new InvalidDataException(L.T("谱面里没有可显示的 note", "There are no notes to display in this beatmap."));
                }
                catch (Exception ex)
                {
                    RefreshFileOptions();
                    _beatmapLoadError = string.Format(L.T("{0}（继续使用当前快照）", "{0} The current snapshot is still in use."), ex.Message);
                    _status.ForeColor = Ui.Warn;
                    _status.Text = string.Format(L.T("打开谱面失败：{0}", "Could not open the beatmap: {0}"), _beatmapLoadError);
                    return false;
                }
            }
            ResetSvTrackTransientState();   // 04A：换谱面/新目标，取消临时源选择
            bool ok = replacement == null ? _beatmapPreview.LoadBeatmap(path) : _beatmapPreview.SetChart(replacement, true);
            _beatmapPath = path;
            if (ok)
            {
                AssignBeatmapTab(path);
                BeatmapDoc target = CurrentBeatmapDoc();
                if (target != null)
                {
                    OsuChart imported = _beatmapPreview.Chart;
                    if (ReferenceEquals(previous, target) && (!string.Equals(oldPath, path, StringComparison.OrdinalIgnoreCase)
                        || !string.Equals(oldText, imported.SourceText, StringComparison.Ordinal)))
                    {
                        _beatmapPreview.ForgetSvRangesForHost(target);
                        _beatmapEditUndo.ClearChartEdits(Current, target.Id);
                    }
                    CaptureImportedChart(target, imported);
                }
                // 项目里存过这张谱面的谱面级状态（细分/位置/倍速/缩放 + T57 左侧栏布局）→ 铺回预览/侧栏
                ApplyBeatmapStateFromDoc(path);
            }
            RefreshFileOptions();
            if (!ok)
            {
                // B 的 LoadBeatmap 约定：解析失败在 LastError 里给原因；
                // 解析成功但没有 note（空谱面 / 非 mania）返回 false 但 LastError 为空——
                // 这里补一句明确提示，不要再显示“未知原因”。
                string why = _beatmapPreview.LastError;
                if (string.IsNullOrEmpty(why))
                    why = L.T("谱面里没有 note（空谱面，或不是 osu!mania 谱面）", "No notes were found. The beatmap is empty or is not an osu!mania beatmap.");
                _beatmapLoadError = why;
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("打开谱面失败：{0}", "Could not open the beatmap: {0}"), why);
                RefreshSvTrackHost(); // target/tabs are stable; finish the earlier transient reset
                return false;
            }

            _status.ForeColor = Ui.Subtle;
            _status.Text = BeatmapAudioStatusPrefix() + string.Format(
                           L.T("已打开谱面：{0}（{1}K，{2} notes）；滚轮上下翻动谱面，右侧按钮缩放 / 调节拍细分",
                               "Opened {0} ({1}K, {2} notes). Scroll to browse. Use the right-side controls to zoom or change the beat snap divisor."),
                           Path.GetFileName(path), _beatmapPreview.Keys, _beatmapPreview.NoteCount);
            RefreshSvTrackHost();
            return true;
        }

        static void CaptureImportedChart(BeatmapDoc target, OsuChart chart)
        {
            if (target == null || chart == null || string.IsNullOrEmpty(chart.SourceText)) return;
            target.ChartText = chart.SourceText;
            target.AudioFilename = chart.AudioFilename;
        }

        // ==================================================================
        // 谱面编辑器底部页签（阶段 4 第二步 T14）
        // 复用图案页签的 SheetTabs 控件与交互，数据独立：每个页签 = 一个谱面档位
        // （名字 + 对应 .osu 路径；null = 空白档位），切换页签即把该谱面载入预览。
        // ==================================================================

        void EnsureBeatmapTabIds()
        {
            while (_beatmapTabIds.Count < _beatmapTabNames.Count) _beatmapTabIds.Add(null);
            while (_beatmapTabIds.Count > _beatmapTabNames.Count) _beatmapTabIds.RemoveAt(_beatmapTabIds.Count - 1);
            Doc d = Current;
            for (int i = 0; i < _beatmapTabNames.Count; i++)
            {
                BeatmapDoc bm = d.FindBeatmapById(_beatmapTabIds[i]);
                if (bm == null)
                {
                    bm = new BeatmapDoc(_beatmapTabNames[i]);
                    bm.ChartPath = _beatmapTabPaths[i];
                    d.Beatmaps.Add(bm);
                    _beatmapTabIds[i] = bm.Id;
                }
            }
        }

        BeatmapDoc BeatmapDocForTab(int i, bool create)
        {
            if (i < 0 || i >= _beatmapTabNames.Count) return null;
            EnsureBeatmapTabIds();
            Doc d = Current;
            BeatmapDoc bm = d.FindBeatmapById(_beatmapTabIds[i]);
            if (bm == null && create)
            {
                bm = new BeatmapDoc(_beatmapTabNames[i]);
                bm.ChartPath = _beatmapTabPaths[i];
                d.Beatmaps.Add(bm);
                _beatmapTabIds[i] = bm.Id;
            }
            if (bm != null) d.ActiveBeatmap = d.Beatmaps.IndexOf(bm);
            return bm;
        }

        internal void SyncBeatmapTabsToDoc()
        {
            EnsureBeatmapTabIds();
            Doc d = Current;
            d.BeatmapTabs.Clear();
            for (int i = 0; i < _beatmapTabNames.Count; i++)
                d.BeatmapTabs.Add(new BeatmapTabRef(_beatmapTabIds[i], _beatmapTabNames[i], _beatmapTabPaths[i]));
            d.ActiveBeatmapTab = _beatmapTabActive;
            _beatmapTabsOwner = d;
        }

        /// <summary>页签数据变更立即同步并标脏，使退出/切项目走 DirtyDocs 也能保存 order/active。</summary>
        void MarkBeatmapTabsDirty()
        {
            SyncBeatmapTabsToDoc();
            MarkDirty();
        }

        void LoadBeatmapTabsFromDoc()
        {
            Doc d = Current;
            if (d.BeatmapTabs == null || d.BeatmapTabs.Count == 0)
            {
                BeatmapDoc existing = d.CurrentBeatmap;
                string path = existing == null ? null : existing.ChartPath;
                _beatmapTabNames.Clear();
                _beatmapTabPaths.Clear();
                _beatmapTabIds.Clear();
                _beatmapTabNames.Add(existing == null || string.IsNullOrEmpty(existing.Name)
                    ? (string.IsNullOrEmpty(path) ? L.T("谱面 1", "Beatmap 1") : Path.GetFileNameWithoutExtension(path))
                    : existing.Name);
                _beatmapTabPaths.Add(path);
                _beatmapTabIds.Add(existing == null ? null : existing.Id);
                _beatmapTabActive = 0;
                EnsureBeatmapTabIds();
                _beatmapTabsOwner = d;
                return;
            }
            _beatmapTabNames.Clear();
            _beatmapTabPaths.Clear();
            _beatmapTabIds.Clear();
            foreach (BeatmapTabRef t in d.BeatmapTabs)
            {
                if (t == null || string.IsNullOrEmpty(t.BeatmapId)) continue;
                BeatmapDoc bm = d.FindBeatmapById(t.BeatmapId);
                if (bm == null)
                {
                    bm = new BeatmapDoc(t.Name);
                    bm.Id = t.BeatmapId;
                    bm.ChartPath = t.Path;
                    d.Beatmaps.Add(bm);
                }
                _beatmapTabNames.Add(t.Name);
                _beatmapTabPaths.Add(t.Path);
                _beatmapTabIds.Add(t.BeatmapId);
            }
            if (_beatmapTabNames.Count == 0) return;
            _beatmapTabActive = Math.Max(0, Math.Min(_beatmapTabNames.Count - 1, d.ActiveBeatmapTab));
            _beatmapTabsOwner = d;
        }

        /// <summary>把页签数据铺到页签控件上（顺序 = 列表顺序，当前下标 = 高亮）。</summary>
        void RefreshBeatmapTabs()
        {
            if (_beatmapTabs == null) return;
            if (_beatmapTabNames.Count == 0)
            {
                _beatmapTabNames.Add(L.T("谱面 1", "Beatmap 1"));
                _beatmapTabPaths.Add(null);
            }
            if (_beatmapTabActive < 0) _beatmapTabActive = 0;
            if (_beatmapTabActive >= _beatmapTabNames.Count) _beatmapTabActive = _beatmapTabNames.Count - 1;
            EnsureBeatmapTabIds();
            _beatmapTabs.SetSheets(new List<string>(_beatmapTabNames), _beatmapTabActive);
        }

        /// <summary>当前谱面页签对应的 .osu 路径（null/空 = 空白页签）。</summary>
        string CurrentBeatmapTabPath
        {
            get
            {
                if (_beatmapTabActive < 0 || _beatmapTabActive >= _beatmapTabPaths.Count) return null;
                return _beatmapTabPaths[_beatmapTabActive];
            }
        }

        /// <summary>把当前页签对齐到刚载入的谱面：空白页签改名为文件名；已有文件的页签保留名字。</summary>
        void AssignBeatmapTab(string path)
        {
            if (_beatmapTabActive < 0 || _beatmapTabActive >= _beatmapTabPaths.Count) return;
            bool wasBlank = string.IsNullOrEmpty(_beatmapTabPaths[_beatmapTabActive]);
            if (wasBlank)
            {
                string baseName;
                try { baseName = Path.GetFileNameWithoutExtension(path); }
                catch { baseName = L.T("谱面", "Beatmap"); }
                if (string.IsNullOrEmpty(baseName)) baseName = L.T("谱面", "Beatmap");
                _beatmapTabNames[_beatmapTabActive] = UniqueBeatmapTabName(baseName);
            }
            _beatmapTabPaths[_beatmapTabActive] = path;
            BeatmapDoc bm = BeatmapDocForTab(_beatmapTabActive, true);
            if (bm != null)
            {
                bm.ChartPath = path;
                if (string.IsNullOrEmpty(bm.Name) || bm.Name == "谱面")
                    bm.Name = _beatmapTabNames[_beatmapTabActive];
            }
            MarkBeatmapTabsDirty();
            RefreshBeatmapTabs();
        }

        /// <summary>名字不能重复（重复时加 (2)/(3)…）。</summary>
        string UniqueBeatmapTabName(string want, int self = -1)
        {
            string name = (want ?? "").Trim();
            if (name.Length == 0) name = L.T("谱面", "Beatmap");
            for (int n = 1; n < 999; n++)
            {
                string cand = n == 1 ? name : name + " (" + n + ")";
                bool clash = false;
                for (int i = 0; i < _beatmapTabNames.Count; i++)
                {
                    if (i == self) continue;
                    if (_beatmapTabNames[i] == cand) { clash = true; break; }
                }
                if (!clash) return cand;
            }
            return name + " (" + DateTime.Now.Ticks + ")";
        }

        // Only explicit new-page commands seed this layer; restoring an existing empty
        // page or copying one must retain the stored layer collection unchanged.
        static BeatmapDoc CreateBlankBeatmapPage(string name)
        {
            BeatmapDoc page = new BeatmapDoc(name);
            page.SvLayers.Add(new SvLayerData(Guid.NewGuid().ToString("N"), L.T("图层1", "Layer 1"), 0, true, SvRuleKind.KeepBase));
            return page;
        }

        /// <summary>“+”新建一个空白谱面页签及一个空白 SV 图层。</summary>
        void NewBeatmapTab()
        {
            AppendBeatmapPage(CreateBlankBeatmapPage(UniqueBeatmapTabName(L.T("谱面 ", "Beatmap ") + (_beatmapTabNames.Count + 1))));
        }

        void AppendBeatmapPage(BeatmapDoc page)
        {
            _beatmapTabNames.Add(page.Name);
            _beatmapTabPaths.Add(string.IsNullOrEmpty(page.ChartPath) ? null : page.ChartPath);
            Current.Beatmaps.Add(page);
            _beatmapTabIds.Add(page.Id);
            SwitchBeatmapTab(_beatmapTabNames.Count - 1);
        }

        /// <summary>切换页签：有 .osu 的页签载入预览；空白页签清空预览并回到空状态。</summary>
        void SwitchBeatmapTab(int i)
        {
            if (i < 0 || i >= _beatmapTabNames.Count) return;
            if (i != _beatmapTabActive)
            {
                CaptureActiveBeatmapStateToDoc();   // T35：切走前收旧页签的谱面级状态
                ResetSvTrackTransientState();       // 04A：换页签取消临时源选择
            }
            _beatmapTabActive = i;
            RefreshBeatmapTabs();
            LoadBeatmapPreviewForCurrentTab();
            RefreshSvTrackHost();
            MarkBeatmapTabsDirty();
        }

        /// <summary>清空谱面预览（空白页签用）：B 的控件显示空状态，不算加载失败。</summary>
        void ClearBeatmapPreview()
        {
            if (_beatmapPreview == null) return;
            _beatmapLoadError = null;
            _beatmapLoadErrorTitle = L.T("打开谱面失败", "Could Not Open Beatmap");
            ResetSvTrackTransientState();   // 空白页签：不保留临时源选择
            _beatmapPreview.LoadBeatmapText("");   // 空文本 = 空谱面：HasBeatmap=false，预览回到空状态
            // 空白页签没有项目记录：显示区间回到默认 2000ms（抑制回写事件）
            _beatmapSpanSync = true;
            try { _beatmapPreview.PreviewSpanMs = BeatmapZoom.DefaultSpanMs; }
            finally { _beatmapSpanSync = false; }
            // T57：空白页签的左侧栏回到默认布局（文件选项第一行“打开谱面...”）
            ApplyChartSidebarLayout("");
            SyncTempoPanel();
            RefreshFileOptions();
            RefreshSvTrackHost();
        }

        /// <summary>双击页签，在原名称位置改名。</summary>
        void RenameBeatmapTab(int i)
        {
            if (i < 0 || i >= _beatmapTabNames.Count) return;
            Doc project = Current;
            string initial = _beatmapTabNames[i];
            _beatmapTabs.BeginRename(i, initial, L.T("谱面页签名称", "Beatmap Tab Name"), delegate(string name)
            {
                if (!ReferenceEquals(project, Current) || i >= _beatmapTabNames.Count || _beatmapTabNames[i] != initial) return false;
                if (name.Length == 0) { SetPatternEditStatus(L.T("谱面页签名称不能为空", "Enter a name for the beatmap tab."), true); return false; }
                RenameBeatmapTabTo(i, name);
                return true;
            });
        }

        /// <summary>改名（对话框之外的部分，测试直接调它）。</summary>
        internal void RenameBeatmapTabTo(int i, string newName)
        {
            if (i < 0 || i >= _beatmapTabNames.Count) return;
            newName = (newName ?? "").Trim();
            if (newName.Length == 0 || newName == _beatmapTabNames[i]) return;
            _beatmapTabNames[i] = UniqueBeatmapTabName(newName, i);
            BeatmapDoc bm = BeatmapDocForTab(i, false);
            if (bm != null) bm.Name = _beatmapTabNames[i];
            MarkBeatmapTabsDirty();
            RefreshBeatmapTabs();
        }

        /// <summary>“创建副本”：复制名字+路径（文件页签副本指向同一 .osu），插到当前页签后面。</summary>
        void DuplicateBeatmapTab(int i)
        {
            if (i < 0 || i >= _beatmapTabNames.Count) return;
            CaptureActiveBeatmapStateToDoc();   // T35：切走前先收当前页签状态
            ResetSvTrackTransientState();       // 04A：复制到新页签，取消临时源选择
            EnsureBeatmapTabIds();
            BeatmapDoc source = BeatmapDocForTab(i, true);
            BeatmapDoc copy = source == null ? new BeatmapDoc(L.T("谱面", "Beatmap")) : source.CloneForTabCopy(_beatmapTabNames[i] + L.T(" 副本", " Copy"));
            string newId = copy.Id;
            Current.Beatmaps.Add(copy);
            _beatmapTabNames.Insert(i + 1, UniqueBeatmapTabName(_beatmapTabNames[i] + L.T(" 副本", " Copy")));
            _beatmapTabPaths.Insert(i + 1, _beatmapTabPaths[i]);
            _beatmapTabIds.Insert(i + 1, newId);
            copy.Name = _beatmapTabNames[i + 1];
            _beatmapTabActive = i + 1;
            MarkBeatmapTabsDirty();
            RefreshBeatmapTabs();
            SwitchBeatmapTab(_beatmapTabActive);
        }

        /// <summary>删除页签（至少保留一个；删的是当前页签时切到相邻页签）。</summary>
        void DeleteBeatmapTabAt(int i)
        {
            if (i < 0 || i >= _beatmapTabNames.Count) return;
            if (_beatmapTabNames.Count <= 1) return;
            bool wasActive = i == _beatmapTabActive;
            if (wasActive) CaptureActiveBeatmapStateToDoc();   // T35：删当前页签前先收状态
            ResetSvTrackTransientState();                      // 04A：页签集合变化，取消临时源选择
            string removedId = i < _beatmapTabIds.Count ? _beatmapTabIds[i] : null;
            _beatmapTabNames.RemoveAt(i);
            _beatmapTabPaths.RemoveAt(i);
            if (i < _beatmapTabIds.Count) _beatmapTabIds.RemoveAt(i);
            if (!string.IsNullOrEmpty(removedId) && !_beatmapTabIds.Contains(removedId))
            {
                BeatmapDoc removed = Current.FindBeatmapById(removedId);
                if (_beatmapPreview != null) _beatmapPreview.ForgetSvRangesForHost(removed);
                if (removed != null) Current.Beatmaps.Remove(removed);
                _beatmapEditUndo.ClearDoc(Current, removedId);
            }
            if (_beatmapTabActive > i) _beatmapTabActive--;
            if (_beatmapTabActive >= _beatmapTabNames.Count) _beatmapTabActive = _beatmapTabNames.Count - 1;
            MarkBeatmapTabsDirty();
            RefreshBeatmapTabs();
            if (wasActive) SwitchBeatmapTab(_beatmapTabActive);
            RefreshSvTrackHost(); // noncurrent deletion also finishes the transient reset/layout
        }

        /// <summary>拖动页签排序：名字与路径一起移动，当前高亮跟着原页签走。</summary>
        void ReorderBeatmapTab(int from, int to)
        {
            if (from < 0 || from >= _beatmapTabNames.Count) return;
            if (to < 0) to = 0;
            if (to >= _beatmapTabNames.Count) to = _beatmapTabNames.Count - 1;
            if (to == from) { RefreshBeatmapTabs(); return; }
            string name = _beatmapTabNames[from];
            string path = _beatmapTabPaths[from];
            string id = from < _beatmapTabIds.Count ? _beatmapTabIds[from] : null;
            _beatmapTabNames.RemoveAt(from);
            _beatmapTabPaths.RemoveAt(from);
            if (from < _beatmapTabIds.Count) _beatmapTabIds.RemoveAt(from);
            _beatmapTabNames.Insert(to, name);
            _beatmapTabPaths.Insert(to, path);
            _beatmapTabIds.Insert(to, id);
            if (_beatmapTabActive == from) _beatmapTabActive = to;
            else if (from < _beatmapTabActive && to >= _beatmapTabActive) _beatmapTabActive--;
            else if (from > _beatmapTabActive && to <= _beatmapTabActive) _beatmapTabActive++;
            MarkBeatmapTabsDirty();
            RefreshBeatmapTabs();
        }

        /// <summary>页签右键菜单：重命名 / 创建副本 / 删除（T14 明确不做导入导出）。</summary>
        ContextMenuStrip BeatmapTabMenu()
        {
            if (_beatmapTabMenu != null) return _beatmapTabMenu;
            _beatmapTabMenu = Ui.CreateContextMenu();
            _beatmapTabMenu.Font = Ui.SmallFont;
            _beatmapTabMenu.Items.Add(CtxItem(L.T("重命名…", "Rename…"), delegate { RenameBeatmapTab(_ctxBeatmapTab); }));
            _beatmapTabMenu.Items.Add(CtxItem(L.T("创建副本", "Duplicate"), delegate { DuplicateBeatmapTab(_ctxBeatmapTab); }));
            _beatmapTabMenu.Items.Add(CtxItem(L.T("删除", "Delete"), delegate { DeleteBeatmapTabAt(_ctxBeatmapTab); }));
            return _beatmapTabMenu;
        }

        /// <summary>谱面预览的视角变了（加载完成 / 滚轮 / 缩放 / 细分）：谱面视图下同步状态栏。</summary>
        void OnBeatmapViewChanged()
        {
            if (_beatmapPreview == null || _view != EditorView.Beatmap) return;
            if (_svTrackHost != null) _svTrackHost.Invalidate();
            UpdateBeatmapStatus();
        }

        // 当前预览的临时加载诊断，不写项目；成功加载或主动清空时重置。
        string _beatmapLoadError;
        string _beatmapLoadErrorTitle = L.T("打开谱面失败", "Could Not Open Beatmap");

        string BeatmapAudioStatusPrefix()
        {
            if (_beatmapPreview == null || !_beatmapPreview.HasBeatmap) return "";
            return _beatmapPreview.AudioPath.Length == 0 || _beatmapPreview.AudioError.Length > 0
                ? _beatmapPreview.AudioStatusText + "  ·  " : "";
        }

        /// <summary>谱面视图下把状态栏刷成预览状态；失败诊断保留到下一次加载/清空。</summary>
        void UpdateBeatmapStatus()
        {
            if (_status == null || _beatmapPreview == null) return;
            if (_view == EditorView.Beatmap && !string.IsNullOrEmpty(_beatmapLoadError))
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = _beatmapLoadErrorTitle + "：" + _beatmapLoadError;
                return;
            }
            if (!_beatmapPreview.HasBeatmap)
            {
                _status.ForeColor = Ui.Subtle;
                _status.Text = _view == EditorView.Beatmap
                    ? L.T("谱面预览：未打开谱面（空白页签）", "Beatmap preview: no beatmap open (blank tab)")
                    : L.T("在左侧「文件选项」中打开谱面 .osu", "Open an .osu beatmap in File Options on the left.");
                return;
            }

            if (_beatmapPreview.PatternBoundaryReasonForHost == PatternBoundaryReason.TooNarrowForOperableScroll)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = BeatmapAudioStatusPrefix() + L.T("图案区过窄，无法操作横向滚动", "The SV track area is too narrow for horizontal scrolling.");
                return;
            }
            if (_beatmapPreview.PatternBoundaryReasonForHost == PatternBoundaryReason.NoPhysicalSpace)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = BeatmapAudioStatusPrefix() + L.T("图案区无可用空间，无法操作横向滚动", "There is no room for SV tracks or the horizontal scrollbar.");
                return;
            }

            _status.ForeColor = Ui.Subtle;
            string span = _beatmapPreview.DistanceMode
                ? (_beatmapPreview.TimeAtY(_beatmapPreview.StageRect.Top) -
                    _beatmapPreview.TimeAtY(_beatmapPreview.StageRect.Bottom)).ToString("0", CultureInfo.InvariantCulture) + L.T(" ms（距离）", " ms (distance)")
                : ((int)Math.Round(_beatmapPreview.PreviewSpanMs)).ToString(CultureInfo.InvariantCulture) + " ms";
            _status.Text = BeatmapAudioStatusPrefix() + string.Format(
                           L.T("谱面预览：判定线 {0} ms  ·  细分 {1}  ·  显示 {2}",
                               "Beatmap preview: judgment line {0} ms  ·  Beat snap {1}  ·  View {2}"),
                           _beatmapPreview.TimeAtJudgeLine, _beatmapPreview.DivisorLabelText, span) +
                           (string.IsNullOrEmpty(_beatmapPath) ? "" : "  ·  " + Path.GetFileName(_beatmapPath));
        }

        /// <summary>
        /// 生产提交入口：完整校验后一次写入当前 project 的 BeatmapDoc 编辑数据，入独立 Undo。
        /// 一次应用图层、条、映射子组及原谱眼睛。
        /// </summary>
        internal bool TryCommitBeatmapEdit(BeatmapDoc candidate, out string error)
        {
            return TryCommitBeatmapEdit(candidate, null, out error);
        }

        /// <summary>带测试注入点的提交：构造新层列表后原子替换；失败恢复旧列表并弹出刚压入的 Undo。</summary>
        internal bool TryCommitBeatmapEdit(BeatmapDoc candidate, Action afterPushForTest, out string error)
        {
            return TryCommitBeatmapEdit(candidate, afterPushForTest, null, out error);
        }

        internal bool TryCommitBeatmapEdit(BeatmapDoc candidate, Action afterPushForTest,
            Action afterDirtyForTest, out string error)
        {
            error = "";
            if (HasMappingEditor && !_applyingMappingEditor)
            { error = L.T("请先完成当前映射设置", "Finish editing the current mapping first."); return false; }
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null || candidate == null) { error = L.T("当前谱面文档不存在", "There is no active beatmap document."); return false; }
            BeatmapDoc applied;
            bool valid = _mappingPasteIds == null
                ? BeatmapEditCommit.TryCommitForEdit(project, target, candidate, out applied, out error)
                : BeatmapEditCommit.TryCommitForPaste(project, target, candidate, _mappingPasteIds, out applied, out error);
            if (!valid)
                return false;

            List<SvLayerData> newLayers = new List<SvLayerData>();
            List<SvMappingGroupData> newMappingGroups;
            List<SvFilterData> newFilters;
            try
            {
                foreach (SvLayerData layer in applied.SvLayers)
                    newLayers.Add(layer == null ? null : layer.Clone());
                newMappingGroups = SvMappingGroupData.CloneList(applied.SvMappingGroups);
                newFilters = new List<SvFilterData>(applied.SvFilters);
            }
            catch (Exception ex)
            {
                error = string.Format(L.T("构造编辑数据失败：{0}", "Could not prepare the edit: {0}"), ex.Message);
                return false;
            }

            List<SvLayerData> oldLayers = target.SvLayers;
            List<SvMappingGroupData> oldMappingGroups = target.SvMappingGroups;
            List<SvFilterData> oldFilters = target.SvFilters;
            bool oldBaseVisible = target.SvBaseVisible;
            bool oldDirty = project.Dirty;
            _beatmapEditUndo.Limit = _undoLimit;
            _beatmapEditUndo.PushPending(project, target);
            try
            {
                if (afterPushForTest != null) afterPushForTest();
                target.SvLayers = newLayers;
                target.SvMappingGroups = newMappingGroups;
                target.SvFilters = newFilters;
                target.SvBaseVisible = applied.SvBaseVisible;
                MarkDirty();
                if (afterDirtyForTest != null) afterDirtyForTest();
            }
            catch (Exception ex)
            {
                target.SvLayers = oldLayers;
                target.SvMappingGroups = oldMappingGroups;
                target.SvFilters = oldFilters;
                target.SvBaseVisible = oldBaseVisible;
                RestoreBeatmapEditDirtyUi(project, oldDirty);
                BeatmapEditSnapshot rolled;
                _beatmapEditUndo.TryPop(project, target.Id, out rolled);
                error = string.Format(L.T("提交编辑失败：{0}", "Could not apply the edit: {0}"), ex.Message);
                return false;
            }
            _beatmapEditUndo.CompletePush(project, target.Id);
            RefreshSvTrackHost();
            if (_beatmapPreview != null) _beatmapPreview.InvalidatePatternForHost();
            BeatmapStatusWithPrefix(L.T("谱面编辑已提交", "Beatmap edit applied."));
            return true;
        }

        /// <summary>在谱面预览状态前加临时提示，避免 Undo/提交提示覆盖判定线/细分/文件名等信息。</summary>
        void BeatmapStatusWithPrefix(string prefix)
        {
            UpdateBeatmapStatus();
            if (!string.IsNullOrEmpty(prefix) && string.IsNullOrEmpty(_beatmapLoadError))
                _status.Text = prefix + (string.IsNullOrEmpty(_status.Text) ? "" : " · " + _status.Text);
        }

        // Refresh only the dirty indicators; recovery failures must not hide the original error.
        void RestoreBeatmapEditDirtyUi(Doc project, bool dirty)
        {
            project.Dirty = dirty;
            try { RefreshDocTabs(); } catch { }
            try { UpdateTitle(); } catch { }
        }

        /// <summary>谱面视图 Ctrl+Z 的生产撤销路由：只弹当前 project+BeatmapDoc 的编辑快照。</summary>
        internal bool TryUndoBeatmapEdit()
        {
            return TryUndoBeatmapEdit(null);
        }

        internal bool TryUndoBeatmapEdit(Action afterDirtyForTest)
        {
            return TransferBeatmapHistory(false, afterDirtyForTest);
        }

        internal bool TransferBeatmapHistory(bool redo, Action afterDirtyForTest)
        {
            if (HasMappingEditor) return false;
            Doc project = Current;
            BeatmapDoc target = CurrentBeatmapDoc();
            if (target == null) return false;
            _beatmapEditUndo.Limit = _undoLimit;
            // 先校验目标再 Pop，避免“取到快照后才发现目标不唯一”导致白丢一步。
            if (project.FindBeatmapById(target.Id) != target
                || CountBeatmapDocs(project, target.Id) != 1)
            {
                BeatmapStatusWithPrefix(L.T("撤销目标不存在或不唯一，已放弃", "The edit history target is missing or ambiguous. No changes were made."));
                _status.ForeColor = Ui.Warn;
                return false;
            }
            BeatmapEditSnapshot snap;
            if (!_beatmapEditUndo.TryPeek(project, target.Id, out snap, redo))
            {
                BeatmapStatusWithPrefix(redo ? L.T("没有可重做的谱面编辑", "No beatmap edits to redo.")
                    : L.T("没有可撤销的谱面编辑", "No beatmap edits to undo."));
                return false;
            }
            List<SvLayerData> oldLayers = target.SvLayers;
            List<SvMappingGroupData> oldMappingGroups = target.SvMappingGroups;
            List<SvFilterData> oldFilters = target.SvFilters;
            bool oldBaseVisible = target.SvBaseVisible;
            bool oldDirty = project.Dirty;
            string oldChartText = target.ChartText;
            OsuChart oldChart = _beatmapPreview == null ? null : _beatmapPreview.Chart;
            var inverse = BeatmapEditSnapshot.Capture(target, snap.Parts, oldChart == null ? null : oldChart.SourceText);
            try
            {
                // Clone before replacement; keep the snapshot until all writes succeed.
                snap.RestoreTo(target);
                if (snap.HasChartEdit)
                {
                    OsuChart restored = OsuChart.Parse(snap.PriorChartText, target.ChartPath);
                    if (!ApplyChartParts(restored, snap.Parts))
                        throw new InvalidOperationException(L.T("无法恢复谱面编辑", "Could not restore the beatmap edit."));
                }
                MarkDirty();
                if (afterDirtyForTest != null) afterDirtyForTest();
            }
            catch
            {
                target.SvLayers = oldLayers;
                target.SvMappingGroups = oldMappingGroups;
                target.SvFilters = oldFilters;
                target.SvBaseVisible = oldBaseVisible;
                target.ChartText = oldChartText;
                if (snap.HasChartEdit && oldChart != null && _beatmapPreview != null
                    && !ReferenceEquals(oldChart, _beatmapPreview.Chart))
                    ApplyChartParts(oldChart, snap.Parts);
                RestoreBeatmapEditDirtyUi(project, oldDirty);
                return false;
            }
            _beatmapEditUndo.Transfer(project, target.Id, redo, inverse);
            if (_patternPainter != null && _patternPainter.HasPendingMappingGesture) _patternPainter.ReleaseDraftAndCapture();
            RefreshSvTrackHost();
            if (_beatmapPreview != null) _beatmapPreview.InvalidatePatternForHost();
            BeatmapStatusWithPrefix(string.Format(redo
                ? L.T("已重做谱面编辑（还可重做 {0} 步）", "Beatmap edit redone ({0} redo steps remaining).")
                : L.T("已撤销谱面编辑（还可撤销 {0} 步）", "Beatmap edit undone ({0} undo steps remaining)."),
                _beatmapEditUndo.Count(project, target.Id, redo)));
            return true;
        }

        static int CountBeatmapDocs(Doc project, string id)
        {
            int n = 0;
            foreach (BeatmapDoc b in project.Beatmaps)
                if (b != null && string.Equals(b.Id, id, StringComparison.Ordinal)) n++;
            return n;
        }

        /// <summary>
        /// 取当前页签对应的 BeatmapDoc：优先按页签 BeatmapDoc.Id 身份；仅非当前/旧路径调用
        /// 才按 ChartPath 兜底。路径只用于加载资源，不是持久化文档唯一键。
        /// </summary>
        BeatmapDoc BeatmapDocFor(string path, bool create)
        {
            if (string.IsNullOrEmpty(path)) return null;
            if (_beatmapTabActive >= 0 && _beatmapTabActive < _beatmapTabPaths.Count
                && string.Equals(_beatmapTabPaths[_beatmapTabActive], path, StringComparison.OrdinalIgnoreCase))
                return BeatmapDocForTab(_beatmapTabActive, create);

            Doc d = Current;
            for (int i = 0; i < d.Beatmaps.Count; i++)
            {
                if (string.Equals(d.Beatmaps[i].ChartPath, path, StringComparison.OrdinalIgnoreCase))
                {
                    d.ActiveBeatmap = i;
                    return d.Beatmaps[i];
                }
            }
            if (!create) return null;
            BeatmapDoc bm = new BeatmapDoc();
            bm.ChartPath = path;
            try { bm.Name = Path.GetFileNameWithoutExtension(path); }
            catch { bm.Name = L.T("谱面", "Beatmap"); }
            d.Beatmaps.Add(bm);
            d.ActiveBeatmap = d.Beatmaps.Count - 1;
            return bm;
        }

        /// <summary>
        /// 把当前项目里这张谱面的**谱面级状态**铺到预览控件（T35：细分/播放位置/倍速/缩放；
        /// C 的 BeatmapDoc，默认 1/4、0ms、1.0、2000ms）。设置期间置 _beatmapStateSync，
        /// 避免 ApplyState 触发的 ViewStateChanged 立刻又写回（回声）。
        /// </summary>
        void ApplyBeatmapStateFromDoc(string path)
        {
            if (_beatmapPreview == null) return;
            BeatmapDoc bm = BeatmapDocFor(path, true);
            BeatmapPreviewState st = new BeatmapPreviewState();
            st.PositionMs = bm == null ? BeatmapDoc.DefaultPositionMs : bm.PositionMs;
            st.BeatDivisor = bm == null ? BeatmapDoc.DefaultBeatDivisor : bm.BeatDivisor;
            st.PlaybackSpeed = bm == null ? BeatmapDoc.DefaultPlaybackSpeed : bm.PlaybackSpeed;
            st.ZoomSpanMs = bm == null ? BeatmapZoom.DefaultSpanMs : bm.ZoomSpanMs;
            st.DistanceMode = bm != null && bm.DistanceMode;
            _beatmapStateSync = true;
            try { _beatmapPreview.ApplyState(st); }
            finally { _beatmapStateSync = false; }
            // T57：左侧栏（谱面控件）的顺序/高度/折叠 + 预览效果层状态也是谱面级信息
            _beatmapPreview.SetBookmarks(bm == null ? null : bm.Bookmarks);
            ApplyChartSidebarLayout(bm == null ? "" : bm.ControlLayout);
            // T94：切页签/切项目后把该谱面的基准BPM 铺回「变速设置」并重新通知 B（T97 红线轨）
            SyncTempoPanel();
            NotifyPreviewBaseBpm();
        }

        /// <summary>
        /// 把预览控件当前的谱面级状态收进当前 doc（T35）：保存项目、切页签/切项目前调用。
        /// 只在谱面视图且当前页签已载入谱面时写；图案视图/空白页签不误写。
        /// </summary>
        internal void CaptureActiveBeatmapStateToDoc()
        {
            if (_view == EditorView.Beatmap) CaptureLoadedBeatmapStateToDoc();
        }

        void CaptureLoadedBeatmapStateToDoc()
        {
            if (_beatmapPreview == null || !_beatmapPreview.HasBeatmap) return;
            // T94：先把输入框里未提交的基准BPM 落到 doc，再收其它谱面级状态
            CommitTempoInputToDoc();
            string path = CurrentBeatmapTabPath;
            if (string.IsNullOrEmpty(path)) return;
            BeatmapDoc bm = BeatmapDocFor(path, true);
            if (bm == null) return;
            BeatmapPreviewState st = _beatmapPreview.CaptureState();
            if (st == null) return;
            bm.SetBeatDivisor(st.BeatDivisor);
            bm.SetPositionMs(st.PositionMs);
            bm.SetPlaybackSpeed(st.PlaybackSpeed);
            bm.SetZoomSpan(st.ZoomSpanMs);
            bm.DistanceMode = st.DistanceMode;
            // T57/T135：预览效果层状态进 doc；左侧栏布局（order/h/c）已改为软件级 settings.ini
            bm.ControlLayout = SerializeChartSidebarForDoc();
        }

        /// <summary>
        /// 切项目/切页签后：把当前页签对应的谱面级状态从新 doc 铺回预览（T35，保持暂停）。
        /// 空白页签没有谱面，交给 ClearBeatmapPreview 处理。
        /// </summary>
        void RefreshBeatmapStateForCurrentTab()
        {
            if (_beatmapPreview == null) return;
            string path = CurrentBeatmapTabPath;
            if (string.IsNullOrEmpty(path) || !_beatmapPreview.HasBeatmap) return;
            ApplyBeatmapStateFromDoc(path);
        }

        /// <summary>切到空白页签/新项目时复位文档级状态，但不清掉预览谱面本身。</summary>
        void ApplyDefaultBeatmapState()
        {
            if (_beatmapPreview == null) return;
            _beatmapPreview.SetBookmarks(null);
            BeatmapPreviewState st = new BeatmapPreviewState();
            st.PositionMs = BeatmapDoc.DefaultPositionMs;
            st.BeatDivisor = BeatmapDoc.DefaultBeatDivisor;
            st.PlaybackSpeed = BeatmapDoc.DefaultPlaybackSpeed;
            st.ZoomSpanMs = BeatmapZoom.DefaultSpanMs;
            _beatmapStateSync = true;
            try { _beatmapPreview.ApplyState(st); }
            finally { _beatmapStateSync = false; }
        }

        /// <summary>
        /// 项目切换时载入目标页签的内嵌谱面，再恢复其预览状态。
        /// 期间同时抑制 state/span 回声，避免把旧项目控件状态写进新项目。
        /// </summary>
        void LoadBeatmapPreviewForCurrentTab()
        {
            if (_beatmapPreview == null) return;
            string path = CurrentBeatmapTabPath;
            string loadError = null;
            _beatmapLoadError = null;
            _beatmapLoadErrorTitle = L.T("打开谱面失败", "Could Not Open Beatmap");
            _beatmapStateSync = true;
            _beatmapSpanSync = true;
            try
            {
                if (string.IsNullOrEmpty(path))
                {
                    _beatmapPreview.LoadBeatmapText("");
                    _beatmapPath = null;
                    ApplyDefaultBeatmapState();
                    ClearBeatmapPreview();
                }
                else
                {
                    _beatmapPath = path;
                    BeatmapDoc target = CurrentBeatmapDoc();
                    if (target == null || string.IsNullOrEmpty(target.ChartText))
                    {
                        loadError = L.T("此页签没有内嵌原谱，请用「打开谱面…」重新导入 .osu 文件。", "This tab has no embedded source beatmap. Use Open Beatmap… to import the .osu file again.");
                        ClearBeatmapPreview();
                    }
                    else if (_beatmapPreview.SetChart(OsuChart.Parse(target.ChartText, path), true))
                    {
                        ApplyBeatmapStateFromDoc(path);
                    }
                    else
                    {
                        // 清空旧预览会重置 LastError，先保留真正的加载失败原因。
                        loadError = _beatmapPreview.LastError;
                        if (string.IsNullOrEmpty(loadError)) loadError = L.T("谱面里没有可显示的 note", "There are no notes to display in this beatmap.");
                        ClearBeatmapPreview();
                    }
                }
            }
            finally
            {
                _beatmapStateSync = false;
                _beatmapSpanSync = false;
            }
            RefreshFileOptions();
            BeatmapDoc toolPage = ToolPage();
            ApplyMappingTool(toolPage == null ? SvMappingTool.SelectEdit : toolPage.EditorTool, false);
            _beatmapLoadError = loadError;
            UpdateBeatmapStatus();
        }

        /// <summary>
        /// 预览的视角状态变了（T35：细分/倍速/缩放/seek；B 的 ViewStateChanged，连续播放 tick 不触发）：
        /// 即时写回当前 doc；细分/倍速/缩放这类“设置”变化标脏，纯播放位置变化不标脏（避免一播放就脏）。
        /// </summary>
        void OnBeatmapViewStateChanged()
        {
            if (_beatmapStateSync || _beatmapSpanSync || _busy || _beatmapPreview == null || _view != EditorView.Beatmap) return;
            string path = CurrentBeatmapTabPath;
            if (string.IsNullOrEmpty(path)) return;
            BeatmapDoc bm = BeatmapDocFor(path, true);
            if (bm == null || !_beatmapPreview.HasBeatmap) return;
            BeatmapPreviewState st = _beatmapPreview.CaptureState();
            if (st == null) return;
            bool settingsChanged = bm.BeatDivisor != st.BeatDivisor ||
                                   bm.DistanceMode != st.DistanceMode ||
                                   Math.Abs(bm.PlaybackSpeed - st.PlaybackSpeed) > 1e-6 ||
                                   Math.Abs(bm.ZoomSpanMs - st.ZoomSpanMs) > 0.5;
            bm.SetBeatDivisor(st.BeatDivisor);
            bm.SetPositionMs(st.PositionMs);
            bm.SetPlaybackSpeed(st.PlaybackSpeed);
            bm.SetZoomSpan(st.ZoomSpanMs);
            bm.DistanceMode = st.DistanceMode;
            if (settingsChanged) MarkDirty();
            if (_svTrackHost != null) _svTrackHost.Invalidate();
        }

        /// <summary>
        /// 窗体级空格键：谱面视图下播放/暂停（T26）。只有“用户在谱面视图、窗体是活动窗口、
        /// 焦点不在输入框/表格编辑、没有模态或菜单下拉、且谱面已载入”时才交给控件；
        /// 其余情况返回 false，不拦截空格（控件内部也有 ProcessCmdKey 兜底）。
        /// </summary>
        internal bool HandleBeatmapSpaceKey()
        { return HandleBeatmapSpaceKeyDown(false); }

        internal bool HandleBeatmapSpaceKeyDown(bool autoRepeat)
        {
            if (_view != EditorView.Beatmap || _beatmapPreview == null || !_beatmapPreview.HasBeatmap) return false;
            Form host = (Form)_beatmapWindow ?? this;
            if (!host.Visible || host.WindowState == FormWindowState.Minimized) return false;
            if (!IsEditorWindow(Form.ActiveForm)) return false;
            if (FocusedEditorControl is TextBoxBase || FocusedEditorControl is DataGridView) return false;
            if (_grid != null && (_grid.IsInlineEditing || _grid.IsCurrentCellInEditMode)) return false;
            if (AnyTopMenuOpen()) return false;
            return _beatmapPreview.HandleSpaceKeyDown(autoRepeat);
        }

        /// <summary>菜单（含下拉/子菜单展开）是否打开——空格键不应在菜单导航时触发播放。</summary>
        bool AnyTopMenuOpen()
        {
            if (_menu == null) return false;
            foreach (ToolStripItem it in _menu.Items)
            {
                ToolStripMenuItem mi = it as ToolStripMenuItem;
                if (mi != null && mi.DropDown.Visible) return true;
            }
            return false;
        }

        /// <summary>当前页签/项目上下文变了：把缩放重新从项目里铺一次（空白谱面回默认 2000ms）。</summary>
        void RefreshBeatmapSpanForCurrentTab()
        {
            if (_beatmapPreview == null) return;
            string path = CurrentBeatmapTabPath;
            BeatmapDoc bm = string.IsNullOrEmpty(path) ? null : BeatmapDocFor(path, false);
            double span = bm == null ? BeatmapZoom.DefaultSpanMs : bm.ZoomSpanMs;
            _beatmapSpanSync = true;
            try { _beatmapPreview.PreviewSpanMs = span; }
            finally { _beatmapSpanSync = false; }
        }

        /// <summary>
        /// 用户点缩放 +/−（PreviewSpanChanged）：写回当前项目的谱面级存储并标脏（T15 验收：缩放存项目文件）。
        /// </summary>
        void OnBeatmapPreviewSpanChanged()
        {
            if (_beatmapSpanSync || _beatmapStateSync || _busy || _beatmapPreview == null) return;
            string path = CurrentBeatmapTabPath;
            if (string.IsNullOrEmpty(path)) return;
            BeatmapDoc bm = BeatmapDocFor(path, true);
            if (bm == null) return;
            double span = _beatmapPreview.PreviewSpanMs;
            if (Math.Abs(bm.ZoomSpanMs - span) < 0.5) return;
            bm.SetZoomSpan(span);
            MarkDirty();
            if (_svTrackHost != null) _svTrackHost.Invalidate();
        }

        /// <summary>
        /// 图案路径刷新（Recompute / ApplyUi / 撤销 / 图案菜单）会把状态栏写成图案统计或提示；
        /// **谱面视图下**要把状态栏恢复成谱面预览文案，否则会出现“看到的是谱面、状态栏却写图案”
        /// 的视图不一致（T5 P2-1）。图案视图下什么都不做。
        /// </summary>
        void RestoreStatusForView()
        {
            if (_view == EditorView.Beatmap) UpdateBeatmapStatus();
        }

        bool _patternBoundaryStatusActive;
        internal string StatusTextForTest { get { return _status == null ? "" : _status.Text; } }
        internal void RefreshStatusForHost() { UpdateBeatmapStatus(); }

        Control BuildParamsCard()
        {
            Card card = new Card(L.T("基本参数", "Pattern Settings"));
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 0, 0, 10);

            // 左边两列：标题列（6 个汉字宽，标题由 Card 画在 12,9）+ 收起按钮列（3 个汉字宽）；
            // 参数区从 LX 开始，再往右让开 3 个汉字（和标题列之间留白）。
            int LX = L.IsEnglish ? 183 : 150;          // 左列标签的 x
            const int RX = 374;          // 右列标签的 x
            int BOX = LX + 84;     // 左列数字框的 x

            // 第一行抬到和标题同一行（标题在 y≈9）
            _base = NumBox(card, BOX, 6, 40, "1");
            _base.Enter += delegate { CaptureParamPreEdit(); };
            _base.Leave += delegate { CommitFormula(_base, true); CommitParamPreEdit(); };

            _keepAvg = new CheckBox();
            _keepAvg.Text = L.T("维持平均速度", "Keep Avg. Speed");
            _keepAvg.Location = new Point(RX, 6);
            _keepAvg.Size = new Size(132, 24);
            _keepAvg.ForeColor = Ui.Text;
            _keepAvg.Checked = true;
            _keepAvg.MouseDown += delegate { CaptureParamPreEdit(); };
            _keepAvg.CheckedChanged += delegate { OnKeepAvgChanged(); CommitParamPreEdit(); };
            card.Controls.Add(_keepAvg);

            _meter = NumBox(card, BOX, 38, 40, "4");
            DigitsOnly(_meter);
            _meter.Enter += delegate { CaptureParamPreEdit(); };
            _meter.Leave += delegate { CommitParamPreEdit(); };

            // kiai：勾选框在前、文字紧贴其后（和“维持平均速度”里文字的位置一致）
            _kiai = new CheckBox();
            _kiai.AutoSize = false;
            _kiai.Location = new Point(RX, 38);
            _kiai.Size = new Size(20, 24);
            _kiai.Text = "";
            _kiai.MouseDown += delegate { CaptureParamPreEdit(); };
            _kiai.CheckedChanged += delegate { Schedule(); CommitParamPreEdit(); };
            card.Controls.Add(_kiai);

            _offset = NumBox(card, BOX, 70, 40, "0");
            _offset.Enter += delegate { CaptureParamPreEdit(); };
            _offset.Leave += delegate { CommitFormula(_offset, false); CommitParamPreEdit(); };

            _hide = NumBox(card, RX + 116, 70, 40, "0");
            DigitsOnly(_hide);
            _hide.Enter += delegate { CaptureParamPreEdit(); };
            _hide.Leave += delegate { CommitParamPreEdit(); };

            LabelBox(card, L.T("基准速度", "Base Speed"), LX, 8, L.IsEnglish ? 64 : 56);

            // 第二、三行的控件：收起时整组隐藏
            _paramExtra.Clear();
            _paramExtra.Add(LabelBox(card, "meter", LX, 40, 56));
            _paramExtra.Add(_meter);
            _paramExtra.Add(LabelBox(card, "kiai", RX + 20, 40, 36));
            _paramExtra.Add(_kiai);
            _paramExtra.Add(LabelBox(card, L.T("偏移 ms", "Offset (ms)"), LX, 72, 64));
            _paramExtra.Add(_offset);
            _paramExtra.Add(LabelBox(card, L.T("删除尾段SV段数", "Trim End Segments"), RX, 72, 108));
            _paramExtra.Add(_hide);

            _tip = new ToolTip();
            _tip.InitialDelay = 500;      // 悬停 0.5s 才弹
            _tip.ReshowDelay = 100;
            _tip.AutoPopDelay = 15000;
            _tip.ShowAlways = true;

            AddMark(card, LX + (L.IsEnglish ? 68 : 62), 11, L.T("整段结束时回归的速度，同时也是自动生成sv值时的目标平均速度，通常为1", "Return speed at the end of the pattern and target average speed for automatic fill. Usually 1."));
            AddMark(card, RX + 140, 11, L.T("总长度<1时自动补齐所缺时段，若勾选此选项，则在该时段自动求出SV值，使区间平均速度=基准速度", "When the total length is below 1, the remaining length is filled automatically. This option calculates the fill SV so the average speed equals the base speed."));

            // 用 Label 当按钮：36 宽正好放下“收起”，标准 Button 的文本区会被裁掉一个字
            _collapseBtn = new Label();
            _collapseBtn.Text = L.T("收起", "Collapse");
            _collapseBtn.Location = new Point(L.IsEnglish ? 116 : 78, 4);
            _collapseBtn.Size = new Size(L.IsEnglish ? 54 : 36, 24);
            _collapseBtn.TextAlign = ContentAlignment.MiddleCenter;
            _collapseBtn.BorderStyle = BorderStyle.FixedSingle;
            _collapseBtn.BackColor = Ui.PanelBg;
            _collapseBtn.ForeColor = Ui.Text;
            _collapseBtn.Font = Ui.SmallFont;
            _collapseBtn.Cursor = Cursors.Hand;
            _collapseBtn.Click += delegate { SetParamsCollapsed(!_paramsCollapsed); MarkDirty(); };
            _collapseBtn.MouseEnter += delegate { _collapseBtn.BackColor = Ui.HoverBg; };
            _collapseBtn.MouseLeave += delegate { _collapseBtn.BackColor = Ui.PanelBg; };
            card.Controls.Add(_collapseBtn);

            return card;
        }

        /// <summary>
        /// 收起/展开基本参数的第二、三行：收起来时数据表那一行是 Percent，
        /// 会自动往上扩，把让出来的高度吃掉。
        /// </summary>
        void SetParamsCollapsed(bool collapsed)
        {
            _paramsCollapsed = collapsed;

            foreach (Control c in _paramExtra)
                if (c != null) c.Visible = !collapsed;

            if (_collapseBtn != null)
            {
                _collapseBtn.Text = collapsed ? L.T("展开", "Expand") : L.T("收起", "Collapse");
                _collapseBtn.Invalidate();
            }

            if (_paramsRowStyle != null)
                _paramsRowStyle.Height = Ui.S(collapsed ? CollapsedParamsHeight : ExpandedParamsHeight);

            if (_leftPanel != null) _leftPanel.PerformLayout();
        }

        /// <summary>在参数旁加一个“?”标记，悬停 0.5s 由 ToolTip 在光标右下角弹说明。</summary>
        HelpMark AddMark(Control parent, int x, int y, string text)
        {
            HelpMark m = new HelpMark();
            m.Location = new Point(x, y);
            parent.Controls.Add(m);
            _tip.SetToolTip(m, text);
            return m;
        }

        /// <summary>只收数字：挡掉符号/空格键；粘贴或输入法带进来的非数字字符也清掉。</summary>
        void DigitsOnly(TextBox box)
        {
            box.KeyPress += delegate (object s, KeyPressEventArgs e)
            {
                if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar)) e.Handled = true;
            };
            box.TextChanged += delegate
            {
                if (_sanitizing) return;
                string t = box.Text;
                StringBuilder ok = new StringBuilder(t.Length);
                foreach (char c in t) if (c >= '0' && c <= '9') ok.Append(c);
                if (ok.Length == t.Length) return;

                _sanitizing = true;
                try
                {
                    int pos = Math.Min(box.SelectionStart, ok.Length);
                    box.Text = ok.ToString();
                    box.SelectionStart = pos;
                }
                finally { _sanitizing = false; }
            };
        }

        TextBox NumBox(Control parent, int x, int y, int w, string text)
        {
            TextBox t = new TextBox();
            t.Location = new Point(x, y);
            t.Size = new Size(w, 23);
            t.Text = text;
            t.TextAlign = HorizontalAlignment.Left;
            t.BorderStyle = BorderStyle.FixedSingle;
            t.TextChanged += delegate { Schedule(); };
            parent.Controls.Add(t);
            return t;
        }

        Label LabelBox(Control parent, string text, int x, int y, int w)
        {
            Label l = new Label();
            l.Text = text;
            l.Location = new Point(x, y);
            l.Size = new Size(w, 20);
            l.ForeColor = Ui.Text;
            parent.Controls.Add(l);
            return l;
        }

        /// <summary>数据表下方的一段统计（分开做是为了单独标红）。</summary>
        Label StatLabel(Control parent, int x, int y, int w)
        {
            Label l = new Label();
            l.Location = new Point(x, y);
            l.Size = new Size(w, 20);
            l.Font = Ui.SmallFont;
            l.ForeColor = Ui.Subtle;
            parent.Controls.Add(l);
            return l;
        }

        Control BuildPatternCard()
        {
            Card card = new Card(L.T("数据表（从上到下 = 时间顺序；按住左侧把手拖动排序）", "Data Table (top to bottom is time order; drag the handles to reorder)"));
            _patternCard = card;
            card.Dock = DockStyle.Fill;
            card.Margin = new Padding(0, 0, 0, 10);

            // ---- 数据表页签条 --------------------------------------------
            // 位置：卡片标题下面、表格表头上面，底边和表格顶边对齐（y=30，高 26 → 底边 56）。
            // 最左边是“主数据表槽位”：高 26 的淡黄梯形，第一张页签（高 22）从文字右边
            // 4px 处压进来，上下各露出 2px 黄边 —— 页签看起来是“嵌”在槽位里的
            // （截图\截图5.png，就是这么设计的）。四个相关数值别单独改，
            // 详见 SheetTabs 字段区那段“主数据表槽位设计”注释。
            _tableTabs = new SheetTabs();
            _tableTabs.Location = new Point(12, 30);
            _tableTabs.Size = new Size(520, 26);   // 26 = 槽位高度（页签自己在里面只占 22）
            _tableTabs.BackColor = Ui.CardBg;      // 和卡片同色，不要灰条
            _tableTabs.AllowDrag = true;           // 页签可拖动：拖进最左边的槽位就成为主数据表
            _tableTabs.ShowMainTag = true;
            _tableTabs.MainTagText = L.T("主数据表", "Main Table");
            _tableTabs.MainTip = L.T("主数据表：输出绿线和输出折线图只根据它生成；单周期折线图跟随当前选中的数据表。", "The main table determines the output green lines and output plot. The single-cycle plot follows the selected table.");
            _tableTabs.SwitchTab += delegate (int i) { SwitchTable(i); };
            _tableTabs.RenameTab += delegate (int i) { RenameTable(i); };
            _tableTabs.AddTab += delegate { NewTable(); };
            _tableTabs.AddMenu += delegate (Point screen) { TableAddMenu().Show(screen); };
            _tableTabs.ReorderTab += delegate (int from, int to) { ReorderTable(from, to); };
            _tableTabs.ContextTab += delegate (int i, Point screen)
            {
                _ctxTable = i;
                TableMenu().Show(screen);
            };
            card.Controls.Add(_tableTabs);

            _grid = new PatternGrid();
            _grid.Location = new Point(12, 56);
            _grid.Size = new Size(520, 170);
            _grid.ScrollBars = ScrollBars.Vertical;
            _grid.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
            _grid.AllowUserToAddRows = false;
            _grid.AllowUserToDeleteRows = false;
            _grid.AllowUserToResizeRows = false;
            _grid.RowHeadersVisible = false;
            _grid.MultiSelect = true;
            _grid.SelectionMode = DataGridViewSelectionMode.CellSelect;
            _grid.BackgroundColor = Ui.FieldBg;
            _grid.DefaultCellStyle.BackColor = Ui.FieldBg;
            _grid.DefaultCellStyle.ForeColor = Ui.Text;
            _grid.BorderStyle = BorderStyle.None;
            _grid.GridColor = Ui.Border;
            _grid.EnableHeadersVisualStyles = false;
            _grid.ColumnHeadersDefaultCellStyle.BackColor = Ui.PanelBg;
            _grid.ColumnHeadersDefaultCellStyle.ForeColor = Ui.Text;
            _grid.ColumnHeadersDefaultCellStyle.SelectionBackColor = Ui.HoverBg;
            _grid.ColumnHeadersHeight = 26;
            _grid.RowTemplate.Height = 24;
            _grid.DefaultCellStyle.SelectionBackColor = Ui.SelectedBg;
            _grid.DefaultCellStyle.SelectionForeColor = Ui.Text;
            _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;

            DataGridViewTextBoxColumn c0 = new DataGridViewTextBoxColumn();
            c0.HeaderText = "";
            c0.Width = 40;
            c0.ReadOnly = true;
            c0.Resizable = DataGridViewTriState.False;
            c0.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            c0.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c0);

            DataGridViewTextBoxColumn c1 = new DataGridViewTextBoxColumn();
            c1.HeaderText = L.T("长度占比", "Length Fraction");
            c1.Width = 164;                // 让出位置给「时间」列
            c1.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c1);

            DataGridViewTextBoxColumn c2 = new DataGridViewTextBoxColumn();
            c2.HeaderText = L.T("SV 值", "SV");
            c2.Width = 164;
            c2.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c2);

            DataGridViewTextBoxColumn c3 = new DataGridViewTextBoxColumn();
            c3.HeaderText = "";
            c3.Width = 32;                 // 删除键：比原来窄 6px
            c3.ReadOnly = true;
            c3.Resizable = DataGridViewTriState.False;
            c3.SortMode = DataGridViewColumnSortMode.NotSortable;
            c3.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.Columns.Add(c3);

            DataGridViewTextBoxColumn c4 = new DataGridViewTextBoxColumn();
            c4.HeaderText = "";
            c4.Width = 22;                 // 添加行按钮：不画格线，按钮贴着删除键
            c4.ReadOnly = true;
            c4.Resizable = DataGridViewTriState.False;
            c4.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c4);

            // 行序列：集合里是最后一列（Index = PatternGrid.OrdColumn），
            // 但 DisplayIndex = 0 → 显示在表格最左边。Cells[1]/[2] 仍是长度/SV，
            // 所以别按“显示顺序 = 索引顺序”去数格子（详见 PatternGrid 里那段注释）。
            DataGridViewTextBoxColumn c5 = new DataGridViewTextBoxColumn();
            c5.HeaderText = L.T("行序", "Row");
            // 刚好放下 3 位数字（最大 999）：数字用 Ui.SmallFont 画，实测 “999” 的墨迹
            // 在设计像素下约 21px，留一点边距取 28；列宽和字号都按 DPI 同比缩放。
            c5.Width = 28;
            c5.ReadOnly = true;
            c5.Resizable = DataGridViewTriState.False;
            c5.SortMode = DataGridViewColumnSortMode.NotSortable;
            c5.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            c5.HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            _grid.Columns.Add(c5);
            c5.DisplayIndex = 0;

            // 时间列：显示在把手和「长度占比」之间（DisplayIndex = 2），
            // 值由 Recompute 末尾按“上面所有行长度之和”刷新（不是数据，不存档）。
            DataGridViewTextBoxColumn c6 = new DataGridViewTextBoxColumn();
            c6.HeaderText = L.T("时间", "Time");
            c6.Width = 56;                 // 放得下 “0.999999” 六位小数
            c6.ReadOnly = true;
            c6.Resizable = DataGridViewTriState.False;
            c6.SortMode = DataGridViewColumnSortMode.NotSortable;
            _grid.Columns.Add(c6);
            c6.DisplayIndex = 2;

            _grid.CellEndEdit += delegate (object s2, DataGridViewCellEventArgs e2)
            {
                _grid.ClampCell(e2.RowIndex, e2.ColumnIndex);
                Schedule();
            };
            _grid.Reordered += delegate { OnGridReordered(); };
            _grid.CellValueChanged += delegate (object s2, DataGridViewCellEventArgs e2)
            {
                if (e2.ColumnIndex == 2) RememberAutoSv(e2.RowIndex);
            };
            _grid.ValueChanged += delegate { Schedule(); };
            _grid.DeleteRequested += delegate (int row) { DeleteRowAt(row); };
            _grid.InsertRequested += delegate (int index) { InsertRowAt(index); };
            _grid.CopyRequested += delegate { CopyRows(); };
            _grid.PasteRequested += delegate { PasteRows(); };
            _grid.CommitStarting += delegate { PushUndo(); };
            _grid.PrepareRowMove = delegate
            {
                CaptureUi();
                PatternTable table = _displayedTable;
                PatternTable before = table.Clone(table.Name);
                return delegate
                {
                    if (ReferenceEquals(table, _displayedTable)) CurrentTableHistory.Record(before, _undoLimit);
                };
            };
            _grid.UndoRequested += delegate { DoUndo(); };
            _grid.RedoRequested += delegate { TransferPatternHistory(true); };

            ContextMenuStrip gridMenu = Ui.CreateContextMenu();
            gridMenu.Font = Ui.SmallFont;
            gridMenu.Items.Add(CtxItem(L.T("复制选中的行", "Copy Selected Rows"), delegate { CopyRows(); }));
            gridMenu.Items.Add(CtxItem(L.T("粘贴到下一行", "Paste Below"), delegate { PasteRows(); }));
            ToolStripMenuItem miSetAuto = CtxItem(L.T("将该行设为自动补齐行", "Set as Auto-Fill Row"),
                delegate { SetAutoRowTo(_grid.ContextRow); });
            ToolStripMenuItem miSetSecond = CtxItem(L.T("将该格设为第二补齐格", "Set as Second Fill Cell"),
                delegate
                {
                    int row = _grid.ContextRow;
                    if (row >= 0 && row < _grid.Rows.Count && PatternGrid.IsSecond(_grid.Rows[row]))
                        CancelSecondAuto(row);
                    else
                        SetSecondAuto(row);
                });
            ToolStripMenuItem miSplit = CtxItem(L.T("拆分", "Split"), delegate { SplitSelectedRows(2); });
            ToolStripMenuItem miSplitMulti = CtxItem(L.T("多级拆分", "Split into Multiple Rows"), delegate { SplitSelectedRowsMulti(); });
            ToolStripMenuItem miSplitLen = CtxItem(L.T("按长度拆分", "Split by Length"), delegate { SplitSelectedRowsByLength(); });
            ToolStripMenuItem miSmooth = CtxItem(L.T("一级平滑", "First-Level Smoothing"), delegate { SmoothSelectedRows(); });
            ToolStripMenuItem miSmooth2 = CtxItem(L.T("二级平滑", "Second-Level Smoothing"), delegate { SmoothSelectedRowsSecond(); });
            gridMenu.Items.Add(new ToolStripSeparator());
            gridMenu.Items.Add(miSetAuto);
            gridMenu.Items.Add(miSetSecond);
            gridMenu.Items.Add(miSplit);
            gridMenu.Items.Add(miSplitMulti);
            gridMenu.Items.Add(miSplitLen);
            gridMenu.Items.Add(miSmooth);
            gridMenu.Items.Add(miSmooth2);
            gridMenu.Opening += delegate
            {
                int row = _grid.ContextRow;
                int col = _grid.ContextCol;
                bool isSec = row >= 0 && row < _grid.Rows.Count && _grid.IsActiveSecond(_grid.Rows[row]);
                miSetAuto.Visible = CanSetAutoRow(row) && !isSec;
                // 第二补齐：只在“长度占比”格上出现；已经是第二补齐格的行显示“取消”
                miSetSecond.Visible = (isSec && col == 1) || CanSetSecondAuto(row, col);
                miSetSecond.Text = isSec ? L.T("取消第二补齐格", "Clear Second Fill Cell") : L.T("将该格设为第二补齐格", "Set as Second Fill Cell");
                // 拆分：单行或多选都可以，但选中的不能包含自动行 / 第二补齐行
                List<int> splitRows = RowsToSplit();
                bool canSplit = CanSplitRows(splitRows);
                miSplit.Visible = canSplit;
                miSplitMulti.Visible = canSplit;
                miSplitLen.Visible = canSplit;
                // 一级平滑：连续多行（不含自动行/第二补齐行）
                miSmooth.Visible = CanSmoothRows(RowsToSplit());
                miSmooth2.Visible = CanSmoothSecond(RowsToSplit());
            };
            _grid.ContextMenuStrip = gridMenu;

            card.Controls.Add(_grid);

            // 映射数据表：和普通表共用同一块位置，按当前表类型切换显示（2026-10-22）
            _mapGrid = new MappingGrid();
            _mapGrid.Location = _grid.Location;
            _mapGrid.Size = _grid.Size;
            _mapGrid.Anchor = _grid.Anchor;
            _mapGrid.Visible = false;
            _mapGrid.SourceNames = delegate { return SourceTableNames(); };
            _mapGrid.CanUseSource = delegate (MapRow m, string name) { return CanUseSource(m, name); };
            _mapGrid.Changed += delegate { OnMappingEdited(); };
            _mapGrid.EditRuleRequested += delegate (MapRow m, string id) { EditMappingRule(m, id); };
            _mapGrid.ApplyRuleToRows += delegate (string id) { ApplyRuleToSelected(id); };
            _mapGrid.EditStarting += delegate { if (!_busy) PushUndo(); };
            _mapGrid.Status += delegate (string s)
            {
                if (_status == null) return;
                _status.ForeColor = Ui.Subtle;
                _status.Text = s;
            };
            card.Controls.Add(_mapGrid);

            // 统计：长度那段拆成 前缀 / 参与量 / “ + 溢出 = 总和” 三块（溢出时只有参与量不标红），
            // 后面两段跟着往右让，具体位置由 LayoutStats() 按文字宽度重排。
            _statsLenPrefix = StatLabel(card, 12, 208, 92);
            _statsLenPrefix.Text = L.T("Σ长度(手动) =", "Σ manual lengths =");
            _statsLenUsed = StatLabel(card, 104, 208, 60);
            _statsLenUsed.Text = "0";
            _statsLenRest = StatLabel(card, 164, 208, 8);
            _statsSv = StatLabel(card, 186, 208, 186);
            _statsAvg = StatLabel(card, 378, 208, 150);

            Action fill = delegate
            {
                int h = card.Height - Ui.S(56) - Ui.S(54);
                _grid.Height = Math.Max(Ui.S(90), h);
                int w = Math.Max(Ui.S(200), card.Width - _grid.Left - Ui.S(12));
                _grid.Width = w;
                _mapGrid.Bounds = _grid.Bounds;
                _tableTabs.Width = w;
                int top = _grid.Bottom + Ui.S(6);
                _statsLenPrefix.Top = top;
                _statsLenUsed.Top = top;
                _statsLenRest.Top = top;
                _statsSv.Top = top;
                _statsAvg.Top = top;
            };
            card.Resize += delegate { fill(); };
            _afterUiApply.Add(fill);
            fill();

            return card;
        }

        void RefreshTableTabs()
        {
            if (_tableTabs == null) return;
            Sheet sh = Current.Current;
            List<string> names = new List<string>();
            List<bool> dashed = new List<bool>();
            foreach (PatternTable t in sh.Tables)
            {
                names.Add(t.Name);
                dashed.Add(t.Kind == TableKind.Mapping);   // 映射表：页签画虚线框
            }
            if (names.Count == 0) { names.Add(sh.Current.Name); dashed.Add(false); }
            int active = Math.Max(0, Math.Min(sh.ActiveTable, names.Count - 1));
            _tableTabs.SetSheets(names, active, dashed);
        }

        static string UniqueTableName(Sheet sh, string want)
        {
            string name = want;
            int n = 2;
            while (true)
            {
                bool used = false;
                foreach (PatternTable t in sh.Tables)
                    if (t.Name == name) { used = true; break; }
                if (!used) return name;
                name = want + " " + n.ToString(CultureInfo.InvariantCulture);
                n++;
            }
        }

        PatternTable _displayedTable;

        /// <summary>把某个数据表存着的行铺到表格里，并把它自己的基本参数显示到参数卡（不碰 note）。按类型选普通表还是映射表。</summary>
        void ApplyTable(PatternTable t)
        {
            // 项目、图案或数据表变化时，旧表的撤销快照不能套到当前表。
            if (!ReferenceEquals(_displayedTable, t)) CommitParamPreEdit();
            _displayedTable = t;
            // ApplyTable 可能被 ApplyUi/ApplySheet 的 busy 段嵌套调用；必须恢复进入前的 busy，
            // 不能无条件置 false，否则外层后续 _notes.Text 等事件会把切项目/新建/关闭误标脏。
            bool wasBusy = _busy;
            _busy = true;
            try
            {
                ShowTableParams(t);                 // 基本参数跟着表走
                bool mapping = t != null && t.Kind == TableKind.Mapping;
                _grid.Visible = !mapping;
                if (_mapGrid != null) _mapGrid.Visible = mapping;
                if (_patternCard != null)
                    _patternCard.Title = mapping
                        ? L.T("映射数据表（点「源数据表」「变换规则」格弹出菜单；「源行序」直接输入）", "Mapping Table (choose a source table and rule, then enter a source row)")
                        : L.T("数据表（从上到下 = 时间顺序；按住左侧把手拖动排序）", "Data Table (top to bottom is time order; drag the handles to reorder)");
                if (mapping)
                {
                    _autoRowIndex = -1;
                    _mapGrid.LoadRows(t.Rows);
                    // 切表时不要自动选中左上角那一格
                    try { _mapGrid.ClearSelection(); _mapGrid.CurrentCell = null; } catch { }
                    return;
                }

                _grid.Rows.Clear();      // 行是重建的：自动行 / 第二补齐行的只读与底色由 Recompute 再铺
                if (t != null)
                {
                    int loaded = 0;
                    foreach (TableRow tr in t.Rows)
                    {
                        NormalRow r = tr as NormalRow;
                        if (r == null) continue;
                        if (loaded++ >= MaxRows) break;         // 手动行上限（自动行另算）
                        _grid.Rows.Add("", r.Length, r.Sv, "", "");
                        if (r.Second)
                        {
                            DataGridViewRow row = _grid.Rows[_grid.Rows.Count - 1];
                            row.Tag = PatternGrid.SecondTag;
                            row.Cells[1].ReadOnly = t.KeepAvg;
                        }
                    }
                    _autoRowIndex = t.AutoPos;
                }
                else _autoRowIndex = -1;
                // 切表时不要自动选中左上角那一格
                try { _grid.ClearSelection(); _grid.CurrentCell = null; } catch { }
            }
            finally
            {
                _busy = wasBusy;
                if (t != null && _preEditSnap == null && (_base.Focused || _offset.Focused || _meter.Focused || _hide.Focused))
                    _preEditSnap = t.Clone(t.Name);
            }
        }

        /// <summary>把某张表的基本参数显示到“基本参数”卡片里。</summary>
        void ShowTableParams(PatternTable t)
        {
            if (t == null) return;
            _base.Text = t.PreserveLengthPrecision ? t.Base.ToString("R", CultureInfo.InvariantCulture) : NumText(t.Base);
            _offset.Text = NumText(t.Offset);
            _kiai.Checked = t.Effects != 0;
            _meter.Text = t.Meter.ToString(CultureInfo.InvariantCulture);
            _hide.Text = t.Hide.ToString(CultureInfo.InvariantCulture);
            _keepAvg.Checked = t.KeepAvg;
            if (_grid != null) _grid.SliderMode = t.KeepAvg;
        }

        /// <summary>当前图案里可以当“源数据表”的表名（普通表 + 映射表，映射表可再次映射）。</summary>
        List<string> SourceTableNames()
        {
            List<string> names = new List<string>();
            PatternTable cur = Current.Current.Current;
            foreach (PatternTable t in Current.Current.Tables)
            {
                if (cur != null && t == cur) continue;   // 不能拿自己当源（必然循环）
                names.Add(t.Name);
            }
            return names;
        }

        /// <summary>改源表前检查映射依赖：会形成循环引用就拒绝并报错。</summary>
        bool CanUseSource(MapRow m, string name)
        {
            Sheet sh = Current.Current;
            PatternTable target = sh.Current;
            if (target == null || target.Kind != TableKind.Mapping) return true;
            if (string.IsNullOrEmpty(name)) return true;

            PatternTable src = FindTable(sh, name);
            if (src == null || src.Kind != TableKind.Mapping) return true;
            if (src == target || DependsOn(sh, src.Name, target))
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("不能把「{0}」设为源数据表：会形成循环引用（{1} → {0} → … → {1}）。",
                        "Using \"{0}\" as the source table would create a circular reference ({1} → {0} → … → {1})."),
                    name, target.Name);
                return false;
            }
            return true;
        }

        /// <summary>fromName 这张映射表是否（直接或间接）依赖 target。</summary>
        static bool DependsOn(Sheet sh, string fromName, PatternTable target)
        {
            HashSet<string> seen = new HashSet<string>();
            Stack<string> stack = new Stack<string>();
            stack.Push(fromName);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                if (cur == target.Name) return true;
                if (!seen.Add(cur)) continue;
                PatternTable t = FindTable(sh, cur);
                if (t == null || t.Kind != TableKind.Mapping) continue;
                foreach (TableRow tr in t.Rows)
                {
                    MappingRow r = tr as MappingRow;
                    if (r == null) continue;
                    string src = r.SourceTable ?? "";
                    if (src.Length > 0) stack.Push(src);
                }
            }
            return false;
        }

        static PatternTable FindTable(Sheet sh, string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            foreach (PatternTable t in sh.Tables)
                if (t.Name == name) return t;
            return null;
        }

        /// <summary>全表扫一遍循环引用，返回涉及的映射表名（给状态栏提示用）。</summary>
        static List<string> FindMappingCycles(Sheet sh)
        {
            List<string> bad = new List<string>();
            foreach (PatternTable t in sh.Tables)
            {
                if (t.Kind != TableKind.Mapping) continue;
                // 从它的每个源出发去查，不能拿自己当起点（否则每张映射表都会被判成循环）
                bool cyc = false;
                foreach (TableRow tr in t.Rows)
                {
                    MappingRow r = tr as MappingRow;
                    if (r == null) continue;
                    string src = r.SourceTable ?? "";
                    if (src.Length == 0) continue;
                    if (src == t.Name || DependsOn(sh, src, t)) { cyc = true; break; }
                }
                if (cyc && !bad.Contains(t.Name)) bad.Add(t.Name);
            }
            return bad;
        }

        /// <summary>映射表里改了源表/行号/规则：标脏并重新解析（撤销快照由 MappingGrid.EditStarting 提前拍）。</summary>
        void OnMappingEdited()
        {
            if (_busy) return;
            MarkDirty();
            Recompute();
        }

        ContextMenuStrip _tableAddMenu;

        ContextMenuStrip TableAddMenu()
        {
            if (_tableAddMenu != null) return _tableAddMenu;
            _tableAddMenu = Ui.CreateContextMenu();
            _tableAddMenu.Font = Ui.SmallFont;
            _tableAddMenu.Items.Add(CtxItem(L.T("添加数据表", "Add Data Table"), delegate { NewTableOfKind(false); }));
            _tableAddMenu.Items.Add(CtxItem(L.T("添加映射数据表", "Add Mapping Table"), delegate { NewTableOfKind(true); }));
            return _tableAddMenu;
        }

        /// <summary>
        /// 拖动页签后的重排：页签顺序 = 数据表顺序，第 0 张就是主数据表。
        /// 所以把别的表拖到最左 = 它变成主数据表；把主表拖走 = 下一张顺延成主表。
        /// </summary>
        void ReorderTable(int from, int to)
        {
            Sheet sh = Current.Current;
            if (from < 0 || from >= sh.Tables.Count) return;
            if (to < 0) to = 0;
            if (to >= sh.Tables.Count) to = sh.Tables.Count - 1;
            if (to == from) { RefreshTableTabs(); return; }

            CaptureUi();                                  // 先把表格里的内容写回当前数据表
            int ai = Math.Max(0, Math.Min(sh.ActiveTable, sh.Tables.Count - 1));
            PatternTable active = sh.Tables[ai];
            PatternTable moved = sh.Tables[from];
            sh.Tables.RemoveAt(from);
            sh.Tables.Insert(to, moved);
            int at = sh.Tables.IndexOf(active);
            sh.ActiveTable = at < 0 ? Math.Min(to, sh.Tables.Count - 1) : at;

            RefreshTableTabs();
            Current.Dirty = true;
            Recompute();                                  // 第 0 张可能换人了 → 输出要重算
            ClearTableSelection();
        }

        void SwitchTable(int index)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            if (index == sh.ActiveTable) { RefreshTableTabs(); return; }

            CaptureUi();                 // 先把表格里的内容写回当前数据表
            sh.ActiveTable = index;
            ApplyTable(sh.Current);
            RefreshTableTabs();
            Recompute();
            ClearTableSelection();       // 切表不自动选中左上角
        }

        /// <summary>两个表格都清掉选中/当前格（切表、加表之后用）。</summary>
        void ClearTableSelection()
        {
            try
            {
                if (_grid != null) { _grid.ClearSelection(); _grid.CurrentCell = null; }
            }
            catch { }
            try
            {
                if (_mapGrid != null) { _mapGrid.ClearSelection(); _mapGrid.CurrentCell = null; }
            }
            catch { }
        }

        void NewTable() { NewTableOfKind(false); }

        /// <summary>mapping = true 时建“映射数据表”。</summary>
        void NewTableOfKind(bool mapping)
        {
            Sheet sh = Current.Current;
            if (sh.Tables.Count >= Sheet.MaxTables)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("一个图案最多 {0} 个数据表。", "A pattern can have at most {0} data tables."), Sheet.MaxTables);
                return;
            }
            CaptureUi();
            PatternTable curTable = sh.Current;
            string want = mapping ? L.T("映射表 ", "Mapping Table ") : L.T("数据表 ", "Data Table ");
            PatternTable t = new PatternTable(UniqueTableName(sh, want + (sh.Tables.Count + 1)));
            t.Kind = mapping ? TableKind.Mapping : TableKind.Normal;
            t.CopyParams(curTable);                     // 新表默认继承当前表的基本参数
            if (mapping) t.Rows.Add(new MappingRow("", "", "keep", ""));
            sh.Tables.Add(t);
            sh.ActiveTable = sh.Tables.Count - 1;
            ApplyTable(t);
            RefreshTableTabs();
            Current.Dirty = true;
            Recompute();
            ClearTableSelection();
        }

        void RenameTable(int index)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            Doc project = Current;
            PatternTable table = sh.Tables[index];
            _tableTabs.BeginRename(index, table.Name, L.T("数据表名称", "Data Table Name"), delegate(string name)
            {
                if (!ReferenceEquals(project, Current) || !ReferenceEquals(sh, Current.Current)
                    || index >= sh.Tables.Count || !ReferenceEquals(table, sh.Tables[index])) return false;
                if (name.Length == 0) { SetPatternEditStatus(L.T("数据表名称不能为空", "Enter a name for the data table."), true); return false; }
                RenameTableTo(index, name);
                return table.Name == name;
            });
        }

        /// <summary>真正的改名动作（对话框之外的部分，测试也直接调它）。</summary>
        void RenameTableTo(int index, string newName)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            newName = (newName ?? "").Trim();
            string oldName = sh.Tables[index].Name;
            if (newName.Length == 0 || newName == oldName) return;

            CaptureUi();                       // 先把界面上的映射行收进来，才能改里面的引用
            if (FindTable(sh, newName) != null && FindTable(sh, newName) != sh.Tables[index])
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("已经有叫「{0}」的数据表了。", "A data table named \"{0}\" already exists."), newName);
                return;
            }
            sh.Tables[index].Name = newName;
            // 普通表 / 映射表改名：所有映射表里引用它的“源数据表”跟着改，别让映射断掉
            RenameSourceReferences(sh, oldName, newName);
            List<string> cyc = FindMappingCycles(sh);
            if (cyc.Count > 0)
            {
                sh.Tables[index].Name = oldName;
                RenameSourceReferences(sh, newName, oldName);
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("改名会形成循环引用（{0}），已取消。", "Renaming would create a circular reference ({0})."),
                    string.Join(L.T("、", ", "), cyc.ToArray()));
                return;
            }
            if (_preEditSnap != null) RenameTableRowSources(_preEditSnap, oldName, newName);
            foreach (var table in sh.Tables)
            {
                EditHistory<PatternTable> history;
                if (!_tableHistory.TryGetValue(table, out history)) continue;
                foreach (var snapshot in history.Undo) RenameTableRowSources(snapshot, oldName, newName);
                foreach (var snapshot in history.Redo) RenameTableRowSources(snapshot, oldName, newName);
            }
            Current.Dirty = true;
            ApplyTable(sh.Current);            // 当前是映射表时，把改好的引用铺回去
            RefreshTableTabs();
            Recompute();                       // ApplyTable 只装手动行，自动行要靠重算插回来
        }

        /// <summary>改名后，把各映射表里指向旧名字的“源数据表”改成新名字。</summary>
        static void RenameSourceReferences(Sheet sh, string oldName, string newName)
        {
            foreach (PatternTable t in sh.Tables) RenameTableRowSources(t, oldName, newName);
        }

        static void RenameTableRowSources(PatternTable table, string oldName, string newName)
        {
            if (table.Kind != TableKind.Mapping) return;
            foreach (TableRow row in table.Rows)
            {
                MappingRow mapped = row as MappingRow;
                if (mapped != null && mapped.SourceTable == oldName) mapped.SourceTable = newName;
            }
        }

        void DuplicateTable(int index)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            if (sh.Tables.Count >= Sheet.MaxTables)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("一个图案最多 {0} 个数据表。", "A pattern can have at most {0} data tables."), Sheet.MaxTables);
                return;
            }
            CaptureUi();
            PatternTable copy = sh.Tables[index].Clone(UniqueTableName(sh, sh.Tables[index].Name + L.T(" 副本", " Copy")));
            sh.Tables.Insert(index + 1, copy);
            sh.ActiveTable = index + 1;
            ApplyTable(copy);
            RefreshTableTabs();
            Current.Dirty = true;
            Recompute();
            ClearTableSelection();
        }

        void DeleteTable(int index)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            if (sh.Tables.Count <= 1)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = L.T("至少要保留一个数据表。", "Keep at least one data table.");
                return;
            }
            CaptureUi();
            sh.Tables.RemoveAt(index);
            if (index < sh.ActiveTable) sh.ActiveTable--;
            else if (index == sh.ActiveTable)
                sh.ActiveTable = Math.Max(0, Math.Min(index, sh.Tables.Count - 1));
            ApplyTable(sh.Current);
            RefreshTableTabs();
            Current.Dirty = true;
            Recompute();
        }

        ContextMenuStrip TableMenu()
        {
            if (_tableMenu != null) return _tableMenu;
            _tableMenu = Ui.CreateContextMenu();
            _tableMenu.Font = Ui.SmallFont;
            _tableMenu.Items.Add(CtxItem(L.T("重命名", "Rename"), delegate { RenameTable(_ctxTable); }));
            _tableMenu.Items.Add(CtxItem(L.T("创建副本", "Duplicate"), delegate { DuplicateTable(_ctxTable); }));
            _tableMenu.Items.Add(CtxItem(L.T("删除", "Delete"), delegate { DeleteTable(_ctxTable); }));
            _tableMenu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem gen = CtxItem(L.T("生成映射表…", "Generate Mapping Table…"), delegate { GenerateMappingTable(_ctxTable); });
            ToolStripMenuItem genData = CtxItem(L.T("生成数据表…", "Generate Data Table…"), delegate { GenerateDataTable(_ctxTable); });
            _tableMenu.Items.Add(gen);
            _tableMenu.Items.Add(genData);
            _tableMenu.Opening += delegate
            {
                Sheet sh = Current.Current;
                bool normal = _ctxTable >= 0 && _ctxTable < sh.Tables.Count &&
                              sh.Tables[_ctxTable].Kind == TableKind.Normal;
                bool mapping = _ctxTable >= 0 && _ctxTable < sh.Tables.Count &&
                               sh.Tables[_ctxTable].Kind == TableKind.Mapping;
                gen.Enabled = normal || mapping;   // 映射表也能当源（用它的输出行：长度 / SV）
                genData.Visible = mapping;         // 只有映射表能“生成数据表”
                genData.Enabled = mapping;
            };
            return _tableMenu;
        }

        /// <summary>
        /// 由某张表批量生成映射表：普通表用它的显示行（含自动行；当前显示的表直接读格子，别的表由引擎还原），
        /// 映射表用它的输出行（长度 / SV）；规则和参数整表共用一套。
        /// </summary>
        void GenerateMappingTable(int index)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            PatternTable src = sh.Tables[index];
            CaptureUi();   // 被右键选中的表也可能间接引用当前编辑的表。

            Config cfg;
            if (!ReadConfig(out cfg)) { _status.ForeColor = Ui.Warn; _status.Text = L.T("参数格式不对", "Invalid parameter format."); return; }

            List<string[]> disp = GenerationSourceRows(src, cfg);
            if (disp.Count == 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("「{0}」里没有可用的行。", "\"{0}\" has no usable rows."), src.Name);
                return;
            }

            // 参数对话框的范围只按“有效源行”算；但生成时每一行都建映射行，
            // 无效行只是输出为空（源数据恢复后会自动恢复计算）。
            List<double[]> vals = EffectiveSources(disp);

            string ruleId;
            string prm = "";
            using (RulePickForm pick = new RulePickForm())
            {
                if (pick.ShowDialog(this) != DialogResult.OK) return;
                ruleId = pick.SelectedId;
            }
            if (!AskRuleParams(ruleId, vals, "", out prm)) return;

            if (sh.Tables.Count >= Sheet.MaxTables)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("一个图案最多 {0} 个数据表。", "A pattern can have at most {0} data tables."), Sheet.MaxTables);
                return;
            }
            PatternTable mt = new PatternTable(UniqueTableName(sh, L.T("映射表 ", "Mapping Table ") + (sh.Tables.Count + 1)));
            mt.Kind = TableKind.Mapping;
            mt.CopyParams(sh.Current);                  // 继承当前表的基本参数
            for (int i = 0; i < disp.Count; i++)
                mt.Rows.Add(new MappingRow(src.Name, (i + 1).ToString(CultureInfo.InvariantCulture), ruleId, prm));
            sh.Tables.Add(mt);
            sh.ActiveTable = sh.Tables.Count - 1;
            ApplyTable(mt);
            RefreshTableTabs();
            Current.Dirty = true;
            Recompute();

            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已生成「{0}」：{1} 行（有效源数据 {2} 行，规则 {3}）",
                    "Generated \"{0}\" with {1} rows ({2} valid source rows, rule: {3})."),
                mt.Name, disp.Count, vals.Count, MapRules.NameOf(ruleId));
        }

        /// <summary>
        /// 由映射表生成普通数据表：把它的输出行（长度占比 / SV）当手动行抄过去，
        /// 自动生成行放在末行（AutoPos = 行数），边界情况交给普通数据表的逻辑。
        /// </summary>
        void GenerateDataTable(int index)
        {
            Sheet sh = Current.Current;
            if (index < 0 || index >= sh.Tables.Count) return;
            PatternTable src = sh.Tables[index];
            if (src.Kind != TableKind.Mapping) return;

            if (src == sh.Current) CaptureUi();
            Config cfg;
            if (!ReadConfig(out cfg)) { _status.ForeColor = Ui.Warn; _status.Text = L.T("参数格式不对", "Invalid parameter format."); return; }

            List<string[]> disp = GenerationSourceRows(src, cfg);
            if (disp.Count == 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("「{0}」里没有可用的输出行。", "\"{0}\" has no usable output rows."), src.Name);
                return;
            }
            if (sh.Tables.Count >= Sheet.MaxTables)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("一个图案最多 {0} 个数据表。", "A pattern can have at most {0} data tables."), Sheet.MaxTables);
                return;
            }

            CaptureUi();
            PatternTable nt = new PatternTable(UniqueTableName(sh, L.T("数据表 ", "Data Table ") + (sh.Tables.Count + 1)));
            nt.CopyParams(sh.Current);                  // 继承当前表的基本参数
            foreach (string[] r in disp)
            {
                double len, sv;
                if (!NumUtil.TryParse(r[0], out len) || !NumUtil.TryParse(r[1], out sv)) continue;
                if (len <= 0 && sv <= 0) continue;
                nt.Rows.Add(new NormalRow(r[0] ?? "", r[1] ?? ""));
            }
            if (nt.Rows.Count == 0)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("「{0}」里没有可用的输出行。", "\"{0}\" has no usable output rows."), src.Name);
                return;
            }
            nt.AutoPos = nt.Rows.Count;          // 自动生成行放在末行
            sh.Tables.Add(nt);
            sh.ActiveTable = sh.Tables.Count - 1;
            ApplyTable(nt);
            RefreshTableTabs();
            Current.Dirty = true;
            Recompute();

            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已生成「{0}」：{1} 行（自动生成行在末行）",
                    "Generated \"{0}\" with {1} rows (auto-fill row at the end)."), nt.Name, nt.Rows.Count);
        }

        /// <summary>批量生成用的源行：普通表读显示行；映射表用它的输出行（长度 / SV）。</summary>
        List<string[]> GenerationSourceRows(PatternTable t, Config cfg)
        {
            if (t == null) return new List<string[]>();
            if (t.Kind == TableKind.Normal) return DisplayRowsOf(t, cfg);
            Dictionary<PatternTable, List<string[]>> cache = new Dictionary<PatternTable, List<string[]>>();
            HashSet<PatternTable> visiting = new HashSet<PatternTable>();
            return MappingOutputRows(t, cfg, cache, visiting);
        }

        /// <summary>提取用于确定规则参数范围的有效长度和 SV。</summary>
        internal static List<double[]> EffectiveSources(List<string[]> disp)
        {
            List<double[]> vals = new List<double[]>();
            foreach (string[] row in disp)
            {
                double len, sv;
                if (!TryReadMappingSource(row[0], row[1], out len, out sv)) continue;
                vals.Add(new double[] { len, sv });
            }
            return vals;
        }

        /// <summary>
        /// 带参数的规则统一走这里弹对话框；pairs 是所有相关源行的 (长度, SV)，
        /// 多个源行时对话框里取交集。
        /// </summary>
        bool AskRuleParams(string id, List<double[]> pairs, string initial, out string prm)
        {
            prm = "";
            if (!MapRules.ById(id).NeedsParams) return true;

            if (id == DropFrameRule.Rid)
            {
                using (DropFrameForm f = new DropFrameForm(pairs, initial))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return false;
                    prm = f.Params;
                }
                return true;
            }
            if (id == LinearRule.Rid)
            {
                List<double> lens = new List<double>();
                List<double> svs = new List<double>();
                if (pairs != null)
                    foreach (double[] p in pairs) { lens.Add(p[0]); svs.Add(p[1]); }
                using (LinearForm f = new LinearForm(lens, svs, initial))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return false;
                    prm = f.Params;
                }
                return true;
            }
            if (id == ExpRule.Rid)
            {
                List<double> lens = new List<double>();
                if (pairs != null)
                    foreach (double[] p in pairs) lens.Add(p[0]);
                using (ExpForm f = new ExpForm(lens, initial))
                {
                    if (f.ShowDialog(this) != DialogResult.OK) return false;
                    prm = f.Params;
                }
                return true;
            }
            return true;
        }

        /// <summary>映射行里选了“掉帧”这类带参数的规则：弹参数对话框。</summary>
        void EditMappingRule(MapRow m, string id)
        {
            List<double[]> pairs = new List<double[]>();
            double l, v;
            if (NumUtil.TryParse(m.SrcLen, out l) && NumUtil.TryParse(m.SrcSv, out v) && l > 0 && v > 0)
                pairs.Add(new double[] { l, v });

            string prm;
            if (!AskRuleParams(id, pairs, m.Params, out prm) || (m.RuleId == id && m.Params == prm)) return;
            PushUndo();
            m.RuleId = id;
            m.Params = prm;
            m.Fallback = false;
            m.RedOuts.Clear();
            MarkDirty();
            Recompute();
        }

        /// <summary>多选后“设置变换规则”：对话框里的源数据是全部选中行的合集，规则一次套到所有行。</summary>
        void ApplyRuleToSelected(string id)
        {
            List<MapRow> rows = _mapGrid.SelectedMapRows();
            if (rows.Count == 0) return;

            List<double[]> pairs = new List<double[]>();
            foreach (MapRow m in rows)
            {
                double l, v;
                if (NumUtil.TryParse(m.SrcLen, out l) && NumUtil.TryParse(m.SrcSv, out v) && l > 0 && v > 0)
                    pairs.Add(new double[] { l, v });
            }
            string prm;
            if (!AskRuleParams(id, pairs, "", out prm) || !rows.Exists(m => m.RuleId != id || m.Params != prm)) return;

            PushUndo();
            foreach (MapRow m in rows)
            {
                m.RuleId = id;
                m.Params = prm;
                m.Fallback = false;
                m.RedOuts.Clear();
            }
            MarkDirty();
            Recompute();
            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已把「{0}」应用到 {1} 条映射行", "Applied \"{0}\" to {1} mapping rows."), MapRules.NameOf(id), rows.Count);
        }

        Button SmallButton(Control parent, string text, int x, int y, int w)
        {
            Button b = new Button();
            b.Text = text;
            b.Location = new Point(x, y);
            b.Size = new Size(w, 26);
            b.FlatStyle = FlatStyle.Flat;
            b.FlatAppearance.BorderColor = Ui.Border;
            b.BackColor = Ui.PanelBg;
            b.ForeColor = Ui.Text;
            b.UseVisualStyleBackColor = false;
            parent.Controls.Add(b);
            return b;
        }

        sealed class PatternNotesBox : TextBox
        {
            public Action<bool> TransferHistory;
            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (TransferHistory != null && (keyData == (Keys.Control | Keys.Z) || IsRedoKey(keyData)))
                {
                    TransferHistory(IsRedoKey(keyData));
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }
        }

        Control BuildNotesCard()
        {
            Card card = new Card(L.T("NOTE 输入（粘贴从 osu!editor 界面复制的 note）", "Note Input"));
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12, 40, 12, 10);

            // 用 Dock 排版，Ui.Apply 再怎么缩放也不会把边框挤出卡片
            Panel notesWrap = new Panel();
            notesWrap.Dock = DockStyle.Fill;
            notesWrap.BorderStyle = BorderStyle.FixedSingle;
            notesWrap.BackColor = Ui.FieldBg;
            card.Controls.Add(notesWrap);

            _notes = new PatternNotesBox { TransferHistory = TransferNotesHistory };
            _notes.Multiline = true;
            _notes.ScrollBars = ScrollBars.Vertical;
            _notes.Dock = DockStyle.Fill;
            _notes.Font = InputStyle.BoxFont;   // 和基本参数框同号
            _notes.BorderStyle = BorderStyle.None;
            _notes.AllowDrop = true;
            _notes.TextChanged += delegate { RecordNotesEdit(); Schedule(); };
            _notes.DragEnter += delegate (object s2, DragEventArgs e2)
            {
                if (e2.Data.GetDataPresent(DataFormats.FileDrop)) e2.Effect = DragDropEffects.Copy;
            };
            _notes.DragDrop += delegate (object s2, DragEventArgs e2)
            {
                string package = DroppedPackage(e2);
                if (package != null) { OpenPackage(package); return; }
                string[] files = e2.Data.GetData(DataFormats.FileDrop) as string[];
                if (files != null && files.Length > 0) ImportFile(files[0]);
            };
            notesWrap.Controls.Add(_notes);
            if (L.IsEnglish) _tip.SetToolTip(_notes, "Paste notes copied from the osu! editor.");

            // 粘贴 / 清空 放在标题同一行的右上角
            Button paste = SmallButton(card, L.T("粘贴", "Paste"), 0, 5, 60);
            paste.Click += delegate { PasteNotes(); };

            Button clear = SmallButton(card, L.T("清空", "Clear"), 0, 5, 60);
            clear.Click += delegate { ClearNotes(); };

            Action layout = delegate
            {
                int right = card.ClientSize.Width - Ui.S(12);
                clear.Left = Math.Max(Ui.S(12), right - clear.Width);
                paste.Left = Math.Max(Ui.S(12), clear.Left - paste.Width - Ui.S(6));
            };
            card.Resize += delegate { layout(); };
            _afterUiApply.Add(layout);
            layout();

            return card;
        }

        /// <summary>把剪贴板里的文本贴进 note 框（覆盖原内容）。</summary>
        void PasteNotes()
        {
            string text;
            try
            {
                if (!Clipboard.ContainsText())
                {
                    _status.ForeColor = Ui.Warn;
                    _status.Text = L.T("剪贴板里没有文本", "The clipboard contains no text.");
                    return;
                }
                text = Clipboard.GetText();
            }
            catch (Exception ex)
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("读取剪贴板失败：{0}", "Could not read the clipboard: {0}"), ex.Message);
                return;
            }

            _notes.Text = text;
            _notes.Focus();
            _notes.SelectionStart = _notes.TextLength;
            _status.ForeColor = Ui.Subtle;
            _status.Text = string.Format(L.T("已粘贴 {0} 个字符", "Pasted {0} characters."), text.Length);
        }

        void ClearNotes()
        {
            _notes.Text = "";
            _notes.Focus();
            _status.ForeColor = Ui.Subtle;
            _status.Text = L.T("note 已清空", "Notes cleared.");
        }

        Control BuildOutputCard()
        {
            Card card = new Card(L.T("输出绿线", "Output Green Lines"));
            card.Dock = DockStyle.Fill;
            card.Padding = new Padding(12, 40, 12, 12);

            // 输出框用 Dock 填满卡片：无论窗口/缩放怎么变，都跟卡片一致，
            // 不会再被 SetBounds 在缩放时机上撑出卡片外面（滚动条也就不会跑出屏幕）。
            _output = new TextBox();
            _output.Multiline = true;
            _output.ReadOnly = true;
            _output.WordWrap = false;
            // Keep the vertical navigation visible. Unwrapped long lines still
            // scroll with the caret (Home/End/arrows) without an empty bottom bar.
            _output.ScrollBars = ScrollBars.Vertical;
            _output.Dock = DockStyle.Fill;
            _output.Font = InputStyle.BoxFont;
            _output.BorderStyle = BorderStyle.FixedSingle;
            _output.BackColor = Ui.FieldBg;
            _output.TabStop = false;
            card.Controls.Add(_output);

            // 标题由 Card 自己画在左上角（y≈9），右上角只放「全选复制」；
            // 不要再往卡片顶上铺白色面板，否则会把标题盖住。
            _copy = new Button();
            _copy.Text = L.T("全选复制", "Copy All");
            _copy.Size = new Size(88, 26);
            _copy.FlatStyle = FlatStyle.Flat;
            _copy.BackColor = Ui.Accent;
            _copy.ForeColor = Ui.Bg;
            _copy.FlatAppearance.BorderColor = Ui.Accent;
            _copy.UseVisualStyleBackColor = false;
            _copy.Click += delegate { CopyOutput(); };
            card.Controls.Add(_copy);

            Action layout = delegate
            {
                _copy.Location = new Point(Math.Max(Ui.S(12), card.Width - _copy.Width - Ui.S(12)), Ui.S(5));
            };
            card.Resize += delegate { layout(); };
            _afterUiApply.Add(layout);
            layout();

            return card;
        }

        public void ZoomDemo()
        {
            _canvas.ZoomInX();
            _canvas.ZoomInX();
            _canvas.ZoomInY();
        }

        public void SheetMenuDemo()
        {
            _ctxSheet = 0;
            Point sp = _sheetTabs.PointToScreen(new Point(Ui.S(30), 0));
            SheetMenu().Show(this, PointToClient(sp));
        }

        public void ScrollTestDemo()
        {
            for (int i = 0; i < 12; i++) InsertRowAt(1);
            _grid.BeginDragDemo(0);

            // 让光标停在表格下方 3 行处，滚 400ms 后收住，方便截图看是不是“半行”
            _grid.SetScrollCursor(_grid.ClientSize.Height + 3 * _grid.RowTemplate.Height);

            Timer stop = new Timer();
            stop.Interval = 600;
            stop.Tick += delegate
            {
                stop.Stop();
                _grid.SetScrollCursor(_grid.ClientSize.Height / 2);   // 收回内部，停滚
            };
            stop.Start();
        }

        public void ManyRowsDemo()
        {
            for (int i = 0; i < 10; i++) InsertRowAt(1);
            _grid.CurrentCell = _grid.Rows[0].Cells[1];
        }

        public void BlankDemo()
        {
            InsertRowAt(1);
            if (_grid.Rows.Count > 1)
            {
                _grid.CurrentCell = _grid.Rows[1].Cells[2];
                _grid.Rows[1].Cells[2].Selected = true;
            }
        }

        public void NoKeepDemo()
        {
            _keepAvg.Checked = false;
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                if (PatternGrid.IsAuto(_grid.Rows[i])) continue;
                _grid.CurrentCell = _grid.Rows[i].Cells[1];
                return;
            }
        }

        public void SvEditDemo()
        {
            _keepAvg.Checked = false;
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                if (PatternGrid.IsAuto(_grid.Rows[i])) continue;
                _grid.CurrentCell = _grid.Rows[i].Cells[2];
                _grid.OpenInline(i, 2);
                return;
            }
        }

        public void DragDemo()
        {
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                if (PatternGrid.IsAuto(_grid.Rows[i])) continue;
                _grid.BeginDragDemo(i);
                _grid.UpdateDragDemo();
                return;
            }
        }

        public void OpenInlineDemo()
        {
            for (int i = 0; i < _grid.Rows.Count; i++)
            {
                if (PatternGrid.IsAuto(_grid.Rows[i])) continue;
                _grid.CurrentCell = _grid.Rows[i].Cells[2];
                _grid.OpenInline(i, 2);
                return;
            }
        }

        /// <summary>把左上角那些数字框统一成和格内输入框一样的高度/字号。</summary>
        void StyleNumberBoxes()
        {
            // 表格是 Anchor Right 的：Ui.Apply 之前布局还没定稿，
            // 缩放后宽度会被放大到卡片外面（滚动条也就跑到看不见的地方了），这里按卡片重算一次。
            if (_grid != null && _grid.Parent != null)
            {
                int want = _grid.Parent.ClientSize.Width - _grid.Left - Ui.S(10);
                if (want > Ui.S(120)) _grid.Width = want;
            }

            TextBox[] boxes = new TextBox[] { _base, _meter, _offset, _hide };
            foreach (TextBox t in boxes)
            {
                if (t == null) continue;
                t.AutoSize = false;
                t.ImeMode = ImeMode.Disable;
                t.Font = InputStyle.BoxFont;      // 先设字体，否则设高度会被字体高度顶回去
                t.Height = InputStyle.BoxHeight;  // 高度最后设
            }

        }

        /// <summary>
        /// `Ui.Apply` 会给所有控件乘一次 Scale；如果某个“手工布局”在 Apply 中途被 Resize 触发，
        /// 它会用已经放大过的父容器宽度算出位置，随后又被 Apply 放大一次 → 按钮被推到容器外面。
        /// 所以 Apply 结束后要按最终尺寸再跑一遍这些布局。
        /// </summary>
        void RunAfterUiApply()
        {
            _uiApplyDone = true;   // T123：之后 Resize 才能按实际像素重算侧栏宽（避免 Apply 中途二次缩放）
            foreach (Action a in _afterUiApply) a();
        }

        /// <summary>把“=1+2*3”这种公式算成数字盖回输入框。</summary>
        void CommitFormula(TextBox box, bool requirePositive)
        {
            string t = box.Text.Trim();
            if (t.Length == 0 || t[0] != '=') return;

            double v;
            bool ok = Formula.TryEval(t.Substring(1), out v) && (!requirePositive || v > 0);
            if (ok)
            {
                box.Text = v.ToString("0.#####", CultureInfo.InvariantCulture);
                Schedule();
            }
            else
            {
                _status.ForeColor = Ui.Warn;
                _status.Text = string.Format(L.T("公式算不出来：{0}", "Could not evaluate the formula: {0}"), t);
            }
        }

        /// <summary>读一个输入框的值：支持 = 开头的公式。</summary>
        static bool TryValue(TextBox box, bool requirePositive, out double v)
        {
            string t = box.Text.Trim();
            if (t.Length > 0 && t[0] == '=')
                return Formula.TryEval(t.Substring(1), out v) && (!requirePositive || v > 0);
            if (!TryNum(t, out v)) return false;
            return !requirePositive || v > 0;
        }

        bool TryGetBase(out double v) { return TryValue(_base, true, out v); }

        bool TryGetOffset(out double v) { return TryValue(_offset, false, out v); }

        void OnKeepAvgChanged()
        {
            if (_grid == null) return;
            _grid.SliderMode = _keepAvg.Checked;
            if (_busy) return;              // 切表/装表时参数框被重设，不要中途重算
            if (!_keepAvg.Checked)
                RememberAutoSv(_grid.AutoIndex(), _grid.SecondIndex() >= 0);
            MarkDirty();
            Recompute();
            _grid.Invalidate();
        }

        void RememberAutoSv(int row, bool preservePrecision = false)
        {
            if (_busy || _grid.IsDragging || row < 0 || row >= _grid.Rows.Count ||
                !PatternGrid.IsAuto(_grid.Rows[row]) || (_keepAvg.Checked && _grid.SecondIndex() < 0)) return;

            PatternTable table = Current.Current.Current;
            if (table.Kind != TableKind.Normal || !ReferenceEquals(table, _displayedTable)) return;

            double sv;
            if (TryNum(Str(_grid.Rows[row].Cells[2].Value), out sv) && sv > 0 && !double.IsInfinity(sv) &&
                (!preservePrecision || sv != Math.Round(table.LastAutoSv, 4)))
                table.LastAutoSv = sv;
        }

        void Schedule()
        {
            if (_busy || _debounce == null || IsDisposed || Disposing) return;
            MarkDirty();
            _debounce.Stop();
            _debounce.Start();
        }

        /// <summary>撤销次数上限（3~50）：真实值在全局设置 settings.ini（GlobalSettings.UndoLimit），
        /// 赋值即写回（T24）。这里保留 `_undoLimit` 名字，主窗体原有使用处不用改。</summary>
        int _undoLimit
        {
            get { return GlobalSettings.UndoLimit; }
            set { GlobalSettings.UndoLimit = value; }
        }

        /// <summary>「全局设置」→「音量…」：打开 0%–100% 音量对话框（拖动实时生效、修改即写）。</summary>
        void ShowVolume()
        {
            using (VolumeForm f = new VolumeForm(GlobalSettings.VolumePercent))
                f.ShowDialog(this);
        }

        /// <summary>T56：把「目标播放帧率」4 个单选项刷成当前值。</summary>
        void SyncTargetFrameRateChecks()
        {
            if (_fpsItems == null) return;
            int cur = GlobalSettings.TargetFrameRate;
            for (int i = 0; i < _fpsItems.Length; i++)
            {
                if (_fpsItems[i] == null) continue;
                object tag = _fpsItems[i].Tag;
                _fpsItems[i].Checked = tag is int && (int)tag == cur;
            }
        }

        /// <summary>记录窗口位置和打开的项目，紧急退出时另存当前未命名普通表草稿。</summary>
        void SaveState(bool emergency = false)
        {
            try
            {
                StringBuilder state = new StringBuilder();
                StringBuilder paths = new StringBuilder();
                int active = 0;
                int savedCount = 0;
                for (int i = 0; i < _docs.Count; i++)
                {
                    Doc doc = _docs[i];
                    if (string.IsNullOrEmpty(doc.Path)) continue;
                    if (i <= _docIndex) active = savedCount;
                    if (savedCount++ > 0) paths.Append('|');
                    paths.Append(doc.Path);
                }
                if (paths.Length > 0)
                {
                    state.AppendLine("docs=" + paths);
                    state.AppendLine("docactive=" + active.ToString(CultureInfo.InvariantCulture));
                }

                Rectangle b = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                state.AppendLine("bounds=" + b.Left + "," + b.Top + "," + b.Width + "," + b.Height);
                bool wroteDraft = false;
                if (emergency)
                {
                    if (_grid != null && _grid.IsCurrentCellInEditMode) _grid.EndEdit();
                    if (_docs.Count > 0 && string.IsNullOrEmpty(Current.Path) &&
                        Current.Dirty && Current.Current.Current.Kind == TableKind.Normal)
                    {
                        AppendEmergencyPattern(state);
                        wroteDraft = true;
                    }
                }

                if (_pendingEmergencyDraft != null && !wroteDraft)
                {
                    foreach (string key in EmergencyPatternKeys)
                    {
                        string value;
                        if (_pendingEmergencyDraft.TryGetValue(key, out value)) state.AppendLine(key + "=" + value);
                    }
                }
                if (_legacyRecentProjects.Length > 0)
                    RecentProjectPaths.Remember(null, _legacyRecentProjects);
                File.WriteAllText(Store.StatePath(), state.ToString(), Encoding.UTF8);
            }
            catch { }
        }

        void AppendEmergencyPattern(StringBuilder state)
        {
            state.AppendLine("draft=1");
            state.AppendLine("base=" + _base.Text.Trim());
            state.AppendLine("kiai=" + (_kiai.Checked ? "1" : "0"));
            state.AppendLine("meter=" + _meter.Text.Trim());
            state.AppendLine("offset=" + _offset.Text.Trim());
            state.AppendLine("hide=" + _hide.Text.Trim());
            state.AppendLine("keepavg=" + (_keepAvg.Checked ? "1" : "0"));
            double autoSv = Current.Current.Current.LastAutoSv;
            if (autoSv > 0) state.AppendLine("autosv=" + autoSv.ToString("R", CultureInfo.InvariantCulture));

            StringBuilder pattern = new StringBuilder();
            int autoRow = _autoRowIndex;
            foreach (DataGridViewRow row in _grid.Rows)
            {
                if (row.IsNewRow) continue;
                if (PatternGrid.IsAuto(row))
                {
                    autoRow = row.Index;
                    continue;
                }
                if (pattern.Length > 0) pattern.Append(';');
                pattern.Append(Convert.ToString(row.Cells[1].Value, CultureInfo.InvariantCulture)).Append(':')
                       .Append(Convert.ToString(row.Cells[2].Value, CultureInfo.InvariantCulture));
                if (PatternGrid.IsSecond(row)) pattern.Append(":2");
            }
            state.AppendLine("pattern=" + pattern);
            state.AppendLine("autopos=" + autoRow.ToString(CultureInfo.InvariantCulture));
            state.AppendLine("notes=" + Convert.ToBase64String(Encoding.UTF8.GetBytes(_notes.Text)));
        }

        static readonly string[] EmergencyPatternKeys =
            { "draft", "base", "kiai", "meter", "offset", "hide", "keepavg", "autosv", "pattern", "autopos", "notes" };

        static Dictionary<string, string> ReadSessionState()
        {
            var state = new Dictionary<string, string>();
            try
            {
                string path = Store.StatePath();
                if (File.Exists(path))
                {
                    foreach (string line in File.ReadAllLines(path, Encoding.UTF8))
                    {
                        int eq = line.IndexOf('=');
                        if (eq > 0) state[line.Substring(0, eq).Trim()] = line.Substring(eq + 1);
                    }
                }
            }
            catch { }
            return state;
        }

        bool RestoreSession()
        {
            Dictionary<string, string> state = ReadSessionState();
            string bounds;
            if (state.TryGetValue("bounds", out bounds)) ApplyBounds(bounds);
            if (TryRestoreDocs(state)) return false;

            bool recovered = RestoreEmergencyPattern(state);
            if (recovered) CaptureUi();
            ApplyUi();
            return recovered;
        }

        static void SetBoxText(Dictionary<string, string> state, string key, TextBox box)
        {
            string value;
            if (state.TryGetValue(key, out value)) box.Text = value;
        }

        static bool TryReadEmergencyPattern(Dictionary<string, string> state, out string pattern, out string notes)
        {
            string draft, notesBase64;
            pattern = notes = null;
            if (!state.TryGetValue("draft", out draft) || draft != "1" ||
                !state.TryGetValue("pattern", out pattern) || !state.TryGetValue("notes", out notesBase64))
                return false;

            try { notes = Encoding.UTF8.GetString(Convert.FromBase64String(notesBase64)); }
            catch (FormatException) { return false; }
            return true;
        }

        bool RestoreEmergencyPattern(Dictionary<string, string> state)
        {
            string pattern, notes;
            if (!TryReadEmergencyPattern(state, out pattern, out notes)) return false;

            _busy = true;
            try
            {
                SetBoxText(state, "base", _base);
                SetBoxText(state, "meter", _meter);
                SetBoxText(state, "offset", _offset);
                SetBoxText(state, "hide", _hide);

                string flag;
                if (state.TryGetValue("kiai", out flag)) _kiai.Checked = flag == "1";
                if (state.TryGetValue("keepavg", out flag)) _keepAvg.Checked = flag == "1";

                _grid.Rows.Clear();
                foreach (string segment in pattern.Split(';'))
                {
                    string[] pair = segment.Split(':');
                    if (pair.Length == 2 || (pair.Length == 3 && pair[2] == "2"))
                    {
                        int row = _grid.Rows.Add("", pair[0], pair[1]);
                        if (pair.Length == 3) _grid.Rows[row].Tag = PatternGrid.SecondTag;
                    }
                }

                string autoPos;
                int index;
                if (state.TryGetValue("autopos", out autoPos) && int.TryParse(autoPos, out index)) _autoRowIndex = index;
                string autoSv;
                double fixedSv;
                if (state.TryGetValue("autosv", out autoSv) &&
                    double.TryParse(autoSv, NumberStyles.Float, CultureInfo.InvariantCulture, out fixedSv) &&
                    fixedSv > 0 && !double.IsInfinity(fixedSv))
                    Current.Current.Current.LastAutoSv = fixedSv;
                _notes.Text = notes;
                return true;
            }
            finally { _busy = false; }
        }

        void ApplyBounds(string s)
        {
            string[] f = s.Split(',');
            if (f.Length != 4) return;
            int x, y, w, h;
            if (!int.TryParse(f[0], out x) || !int.TryParse(f[1], out y) ||
                !int.TryParse(f[2], out w) || !int.TryParse(f[3], out h)) return;
            if (w < MinimumSize.Width || h < MinimumSize.Height) return;

            Rectangle rect = new Rectangle(x, y, w, h);
            Rectangle screen = Screen.FromRectangle(rect).WorkingArea;
            if (!screen.IntersectsWith(rect)) return;

            // 记录下来的尺寸可能比当前屏幕还大（换过分辨率/缩放），这里夹回工作区内
            if (w > screen.Width - Ui.S(10)) w = screen.Width - Ui.S(10);
            if (h > screen.Height - Ui.S(52)) h = screen.Height - Ui.S(52);
            if (x + w > screen.Right) x = screen.Right - w;
            if (y + h > screen.Bottom) y = screen.Bottom - h;
            if (x < screen.Left) x = screen.Left;
            if (y < screen.Top) y = screen.Top;
            if (w < MinimumSize.Width) w = MinimumSize.Width;
            rect = new Rectangle(x, y, w, h);

            StartPosition = FormStartPosition.Manual;
            Bounds = rect;
        }

        /// <summary>ratio = 上面那块占两图总高的比例（拖动分隔条或读存档时调用）。</summary>
        void ApplyChartSplit(float ratio)
        {
            if (ratio < ChartSplitter.MinRatio) ratio = ChartSplitter.MinRatio;
            if (ratio > ChartSplitter.MaxRatio) ratio = ChartSplitter.MaxRatio;
            _chartRatio = ratio;

            if (_chartSplit != null) _chartSplit.Ratio = ratio;   // 静默，不再回调
            if (_charts == null || _charts.RowStyles.Count < 3) return;

            _charts.RowStyles[0] = new RowStyle(SizeType.Percent, ratio * 100f);
            _charts.RowStyles[2] = new RowStyle(SizeType.Percent, (1f - ratio) * 100f);
        }

        /// <summary>
        /// 这一物理行会不会成为一条手动 <see cref="PatternRow"/>：不是新行/自动行/第二补齐行，
        /// 且长度、SV 都能解析、不是 NaN、都 &gt; 0。
        /// 过滤条件必须和 <see cref="SvEngine.Generate"/> 里的 rows.Add 完全一致；
        /// 否则空白/非法/0 行会被 _chartRows 当成手动行，导致图上选中/拖动映射到错误的表格行。
        /// </summary>
        bool IsChartManualRow(DataGridViewRow row)
        {
            if (row == null || row.IsNewRow) return false;
            if (PatternGrid.IsAuto(row) || _grid.IsActiveSecond(row)) return false;

            double len, sv;
            if (!TryNum(Str(row.Cells[1].Value), out len)) return false;
            if (!TryNum(Str(row.Cells[2].Value), out sv)) return false;
            if (double.IsNaN(len) || double.IsNaN(sv)) return false;
            return len > 0 && sv > 0;
        }

        /// <summary>
        /// 单周期图的行（引擎 Result.Rows：普通行按表格顺序，自动行 / 第二补齐行排在它们的槽位）
        /// → 数据表物理行号，供“图表选中 ↔ 表格选中”和图上拖 SV 用。
        /// 普通行依次占用表格里非自动 / 非第二补齐的行；自动行、第二补齐行分别映射到
        /// AutoIndex() / SecondIndex()；表格行数不够时补 -1（上层直接跳过）。只有普通表才建这张表。
        /// **边界**：引擎保证最多一个自动行、一个第二补齐行（见 SvEngine.Generate），正常不会出现 -1；
        /// 一旦出现 -1，说明表格行与引擎结果不同步（例如自动行还没刷新），计入 `_chartMapMissing`，
        /// 上层会在状态栏提示，图表对这几行只画不响应，避免静默映射到错误的手动行。
        /// </summary>
        List<int> MapChartRows(Result res)
        {
            List<int> map = new List<int>();
            _chartMapMissing = 0;
            if (res == null || _grid == null) return map;
            int autoRow = _grid.AutoIndex();
            int secRow = _grid.SecondIndex();
            int g = 0;
            foreach (PatternRow r in res.Rows)
            {
                if (r.Kind == RowKind.Auto)
                {
                    if (autoRow < 0) _chartMapMissing++;
                    map.Add(autoRow);
                    continue;
                }
                if (r.Kind == RowKind.Second)
                {
                    if (secRow < 0) _chartMapMissing++;
                    map.Add(secRow);
                    continue;
                }
                // 手动行：跳过所有“不会进引擎”的行（空白/非法/0/NaN），不能只看自动/第二/新行
                while (g < _grid.Rows.Count && !IsChartManualRow(_grid.Rows[g]))
                    g++;
                if (g >= _grid.Rows.Count) { _chartMapMissing++; map.Add(-1); continue; }
                map.Add(g);
                g++;
            }

            // 防御：手动结果行数应等于表格里“可用手动行”数；不等说明过滤条件又漂了，亮黄提示而不是静默错位
            int usable = 0;
            for (int i = 0; i < _grid.Rows.Count; i++)
                if (IsChartManualRow(_grid.Rows[i])) usable++;
            int manual = 0;
            foreach (PatternRow r in res.Rows)
                if (r.Kind == RowKind.Manual) manual++;
            if (usable != manual) _chartMapMissing += Math.Abs(usable - manual);

            return map;
        }

        /// <summary>
        /// 这一行的 SV 可行范围（来自 PatternGrid.CellRange：维持平均速度时就是表内 SV 拖动条的范围，
        /// 不维持时是自然范围 0.01~10）；只读行 / 找不到映射行返回 null（只选中不能拖）。
        /// </summary>
        double[] ChartSvRange(int idx)
        {
            if (_cycle == null || !_cycle.Editable || idx < 0 || idx >= _chartRows.Count) return null;
            int row = _chartRows[idx];
            if (row < 0 || row >= _grid.Rows.Count) return null;
            DataGridViewRow r = _grid.Rows[row];
            if (r.IsNewRow || r.Cells[2].ReadOnly) return null;
            double lo, hi;
            _grid.CellRange(row, 2, out lo, out hi);
            if (hi <= lo + 1e-9) return null;
            return new double[] { lo, hi };
        }

    }
}
