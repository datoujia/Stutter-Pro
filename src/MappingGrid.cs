using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace StutterPro
{
    // ======================================================================
    // 映射数据表的一条逻辑行（2026-10-22）
    //
    // 一条源数据 = 坐标（源数据表名 + 源行号）+ 数据（长度占比 / SV）。
    // 数据部分不存，每次刷新时从源表解出来；变换规则决定一行源数据输出几行。
    // ======================================================================
    class MapRow
    {
        public string SourceTable = "";
        public string SourceRow = "";
        public string RuleId = "keep";
        public string Params = "";         // 规则参数（掉帧 / 一次函数 / 指数拆分用；一行一份）

        // ---- 以下由 MainForm 每次刷新时填 ----
        public bool Blank;                 // 源数据为空/不存在 → 输出统一为空（优先于规则）
        public bool Fallback;              // 规则在这行无解、按兜底方式输出（界面标红）
        public string SrcLen = "";         // 源长度占比（显示用文本）
        public string SrcSv = "";          // 源 SV（显示用文本）
        public List<double[]> Outs = new List<double[]>();   // 规则输出：每项 {长度, SV}
        public List<int> RedOuts = new List<int>();          // 需要单独标红的输出行（指数拆分的小段）

        public int Start;                  // 在表格里的视觉起始行
        public int Count = 1;              // 视觉行数（= 输出行数，最少 1）

        public bool HasData { get { return SourceTable.Length > 0 || SourceRow.Trim().Length > 0; } }
    }

    // ======================================================================
    // 映射数据表控件
    //
    // 列：把手 / 源数据表 / 源行序 / 源长度占比 / 源SV值 / 变换规则 / 长度占比 / SV值 / 行序
    //   · 源数据表、变换规则：再点一次（或双击）同一格弹下拉菜单
    //   · 源行序：再点一次 / 双击 / 直接输入数字，都会打开自绘输入框
    //   · 源长度/SV、长度/SV：只读（由 MainForm 刷新）
    //   · 一条映射行输出多行时：前 6 列（把手 + 5 个信息列）画成合并单元格并居中（OnPaint 里整块盖），
    //     后面 2 个输出列按输出逐行显示，行序列只给有输出的行递增
    // ======================================================================
    class MappingGrid : DataGridView
    {
        public const int ColGrip = 0;
        public const int ColSource = 1;
        public const int ColRow = 2;
        public const int ColSrcLen = 3;
        public const int ColSrcSv = 4;
        public const int ColRule = 5;
        public const int ColLen = 6;
        public const int ColSv = 7;
        public const int ColOrdinal = 8;      // 行序（输出行 1..n，和映射行数无关）

        /// <summary>逻辑行（最后一条如果填了东西，Rebuild 会自动补一条空行）。</summary>
        public List<MapRow> Model = new List<MapRow>();

        /// <summary>“源数据表”下拉里列什么，由主窗体给（普通表 + 映射表的名字）。</summary>
        public Func<List<string>> SourceNames;

        /// <summary>换源表前问主窗体：会形成循环引用就返回 false（由主窗体报错）。</summary>
        public Func<MapRow, string, bool> CanUseSource;

        /// <summary>用户改了源表/行号/规则（改完由主窗体解析并 Rebuild）。</summary>
        public event Action Changed;

        /// <summary>选了带参数的规则（掉帧 / 一次函数 / 指数拆分）：由主窗体弹参数对话框。</summary>
        public event Action<MapRow, string> EditRuleRequested;

        /// <summary>改动前拍撤销快照。</summary>
        public event Action EditStarting;

        /// <summary>多选后“设置变换规则”：带参数的规则由主窗体弹一次对话框再应用到全部选中行。</summary>
        public event Action<string> ApplyRuleToRows;

        /// <summary>操作结果提示（主窗体显示到状态栏）。</summary>
        public event Action<string> Status;

        internal static readonly Color FallbackBack = Ui.ErrorRowBg;

        bool _busy;
        MapRow _menuRow;
        ContextMenuStrip _openMenu;      // 当前弹出的格子菜单（防止双击时重复弹）

        // 拖动把手（一次拖一整个变换；多行输出的块作为整体）
        MapRow _dragRow;
        int _dropAt = -1;
        bool _dragging;
        bool _dragMoved;
        int _dragStartY;

        // 自绘的“源行序”输入框（大小/字号和基本参数输入框一致）
        TextBox _inline;
        MapRow _inlineRow;
        List<MapRow> _inlineSelection;

        // 这一次按下的是不是“已经选中的那一格”（第二次点击才弹菜单/开输入框）
        bool _wasCurrentCell;

        // 程序化改选择时挡住“整条映射一起选中/取消”的归一化，避免递归
        bool _selecting;

        public MappingGrid()
        {
            DoubleBuffered = true;
            AllowUserToAddRows = false;
            AllowUserToDeleteRows = false;
            AllowUserToResizeRows = false;
            RowHeadersVisible = false;
            MultiSelect = true;
            SelectionMode = DataGridViewSelectionMode.CellSelect;
            BackgroundColor = Ui.FieldBg;
            DefaultCellStyle.BackColor = Ui.FieldBg;
            DefaultCellStyle.ForeColor = Ui.Text;
            DefaultCellStyle.Font = InputStyle.BoxFont;
            BorderStyle = BorderStyle.None;
            GridColor = Ui.Border;
            EnableHeadersVisualStyles = false;
            ColumnHeadersDefaultCellStyle.BackColor = Ui.PanelBg;
            ColumnHeadersDefaultCellStyle.ForeColor = Ui.Text;
            ColumnHeadersDefaultCellStyle.SelectionBackColor = Ui.HoverBg;
            ColumnHeadersDefaultCellStyle.Font = InputStyle.BoxFont;
            ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            ColumnHeadersHeight = 26;
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;   // 表头高度不能拖
            RowTemplate.Height = 24;
            DefaultCellStyle.SelectionBackColor = Ui.SelectedBg;
            DefaultCellStyle.SelectionForeColor = Ui.Text;
            EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
            ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable;

            AddCol("", 32, true);                    // 拖动把手（列头留空）
            AddCol(L.T("源数据表", "Source Table"), 70, true);
            AddCol(L.T("源行序", "Source Row"), HeaderFit(L.T("源行序", "Source Row")) - 6, true);       // 只读：双击/再点用自绘输入框
            AddCol(L.T("源长度占比", "Source Length"), HeaderFit(L.T("源长度占比", "Source Length")) - 6, true);
            AddCol(L.T("源SV值", "Source SV"), 50, true);
            int ruleWidth = 66;
            if (L.IsEnglish)
                foreach (MapRule rule in MapRules.All) ruleWidth = Math.Max(ruleWidth, HeaderFit(rule.Name));
            AddCol(L.T("变换规则", "Rule"), ruleWidth, true);
            AddCol(L.T("长度占比", "Length"), 58, true);
            AddCol(L.T("SV值", "SV"), 56, true);                // 放得下四位小数（如 0.0571）
            AddCol(L.T("行序", "Row"), 36, true);                // 输出行的序号（1..n）

            // 单行输出时前五列也居中（多行输出时是自绘的合并块，本来就居中）
            for (int c = ColSource; c <= ColRule; c++)
            {
                Columns[c].DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
                Columns[c].HeaderCell.Style.Alignment = DataGridViewContentAlignment.MiddleCenter;
            }
        }

        /// <summary>刚好放得下列头文字的宽度（设计像素，含左右内边距）。</summary>
        static int HeaderFit(string text)
        {
            Size sz = TextRenderer.MeasureText(text, Ui.UiFont);
            float f = Ui.Scale <= 0 ? 1f : Ui.Scale;
            return (int)Math.Ceiling(sz.Width / f) + 12;
        }

        void AddCol(string header, int width, bool readOnly)
        {
            DataGridViewTextBoxColumn c = new DataGridViewTextBoxColumn();
            c.HeaderText = header;
            c.Width = L.IsEnglish && header.Length > 0 ? Math.Max(width, HeaderFit(header)) : width;
            c.ReadOnly = readOnly;
            c.SortMode = DataGridViewColumnSortMode.NotSortable;
            Columns.Add(c);
        }

        // ------------------------------------------------------------------
        // 数据 <-> 界面
        // ------------------------------------------------------------------
        public void LoadRows(List<TableRow> rows)
        {
            Model = new List<MapRow>();
            if (rows != null)
            {
                foreach (TableRow tr in rows)
                {
                    MappingRow r = tr as MappingRow;
                    if (r == null) continue;
                    MapRow m = new MapRow();
                    m.SourceTable = r.SourceTable ?? "";
                    m.SourceRow = r.SourceRow ?? "";
                    if (!string.IsNullOrEmpty(r.RuleId)) m.RuleId = r.RuleId;
                    m.Params = r.Params ?? "";
                    Model.Add(m);
                }
            }
            if (Model.Count == 0) Model.Add(new MapRow());
            Rebuild();
        }

        /// <summary>把逻辑行收成存档格式；末尾没填内容的空行丢掉。</summary>
        public List<TableRow> CaptureRows()
        {
            List<TableRow> list = new List<TableRow>();
            foreach (MapRow m in Model)
            {
                if (!m.HasData) continue;
                list.Add(new MappingRow(m.SourceTable, m.SourceRow, m.RuleId, m.Params));
            }
            if (list.Count == 0) list.Add(new MappingRow("", "", "keep", ""));
            return list;
        }

        /// <summary>按 Model 重排视觉行（输出几行就占几行）。</summary>
        public void Rebuild()
        {
            HideInlineQuiet();
            if (Model.Count == 0) Model.Add(new MapRow());
            MapRow last = Model[Model.Count - 1];
            if (last.HasData) Model.Add(new MapRow());

            _busy = true;
            try
            {
                Rows.Clear();
                int v = 0;
                int ord = 0;                       // 行序：只数有输出的行
                foreach (MapRow m in Model)
                {
                    m.Start = v;
                    m.Count = Math.Max(1, m.Outs.Count);
                    for (int k = 0; k < m.Count; k++)
                    {
                        int idx = Rows.Add();
                        DataGridViewRow row = Rows[idx];
                        if (k == 0)
                        {
                            row.Cells[ColSource].Value = m.SourceTable;
                            row.Cells[ColRow].Value = m.SourceRow;
                            row.Cells[ColRule].Value = m.HasData ? MapRules.NameOf(m.RuleId) : "";
                            row.Cells[ColSrcLen].Value = m.SrcLen;
                            row.Cells[ColSrcSv].Value = m.SrcSv;
                        }
                        if (k < m.Outs.Count)
                        {
                            row.Cells[ColLen].Value = SvEngine.NumLen(m.Outs[k][0]);
                            row.Cells[ColSv].Value = m.Outs[k][1].ToString("0.####", CultureInfo.InvariantCulture);
                            row.Cells[ColOrdinal].Value = (++ord).ToString(CultureInfo.InvariantCulture);
                        }
                    }
                    if (m.Fallback)
                    {
                        // 兜底结果（参数无解）：规则格 + 两行输出都标红
                        for (int k = 0; k < m.Count; k++)
                        {
                            Rows[m.Start + k].Cells[ColLen].Style.BackColor = FallbackBack;
                            Rows[m.Start + k].Cells[ColSv].Style.BackColor = FallbackBack;
                        }
                        Rows[m.Start].Cells[ColRule].Style.BackColor = FallbackBack;
                    }
                    // 指数拆分里特别小的段：只标这一行的两格
                    foreach (int k in m.RedOuts)
                    {
                        if (k < 0 || k >= m.Count) continue;
                        Rows[m.Start + k].Cells[ColLen].Style.BackColor = FallbackBack;
                        Rows[m.Start + k].Cells[ColSv].Style.BackColor = FallbackBack;
                    }
                    v += m.Count;
                }
            }
            finally { _busy = false; }
            _truncYellow = -1;
            _truncRedFrom = -1;
            Invalidate();
        }

        // 长度占比 > 1 被截断时的高亮（视觉行号；-1 = 没有）
        internal int _truncYellow = -1;   // 被截断的那一行（两格浅黄）
        internal int _truncRedFrom = -1;  // 从这里开始整行不参与（浅红）

        /// <summary>给“被截断的行”和“完全不参与的行”上底色（重建后调用）。</summary>
        internal void MarkTruncation(int yellowRow, int redFrom)
        {
            _truncYellow = yellowRow;
            _truncRedFrom = redFrom;
            if (yellowRow >= 0 && yellowRow < Rows.Count)
            {
                Rows[yellowRow].Cells[ColLen].Style.BackColor = TruncYellowBack;
                Rows[yellowRow].Cells[ColSv].Style.BackColor = TruncYellowBack;
            }
            for (int r = Math.Max(0, redFrom); redFrom >= 0 && r >= 0 && r < Rows.Count; r++)
            {
                MapRow rm = RowOf(r);
                if (rm != null && !rm.HasData) continue;   // 末尾的空行不算“后面的格子”
                for (int c = 0; c < Columns.Count; c++)
                    Rows[r].Cells[c].Style.BackColor = TruncRedBack;
            }
            Invalidate();
        }

        internal static readonly Color TruncYellowBack = Ui.WarningCellBg;
        internal static readonly Color TruncRedBack = Ui.ErrorCellBg;

        MapRow RowOf(int visualRow)
        {
            foreach (MapRow m in Model)
                if (visualRow >= m.Start && visualRow < m.Start + m.Count) return m;
            return null;
        }

        Rectangle VisibleArea()
        {
            return new Rectangle(0, ColumnHeadersHeight,
                                 ClientSize.Width,
                                 Math.Max(0, ClientSize.Height - ColumnHeadersHeight));
        }

        /// <summary>合并块（或单行）在指定列上的完整矩形；块只露出一部分时用行高反推。</summary>
        Rectangle BlockCellRect(int col, MapRow m)
        {
            if (m == null) return Rectangle.Empty;
            Rectangle anchor = Rectangle.Empty;
            int anchorIndex = -1;
            for (int k = 0; k < m.Count; k++)
            {
                Rectangle rk = GetCellDisplayRectangle(col, m.Start + k, false);
                if (rk.Width > 0 && rk.Height > 0) { anchor = rk; anchorIndex = k; break; }
            }
            if (anchorIndex < 0) return Rectangle.Empty;

            int top = anchor.Top;
            for (int k = 0; k < anchorIndex; k++) top -= Rows[m.Start + k].Height;
            int height = 0;
            for (int k = 0; k < m.Count; k++) height += Rows[m.Start + k].Height;
            return new Rectangle(anchor.Left, top, anchor.Width, height);
        }

        /// <summary>块里任意一行选中 + 当前格在块里，都算“这一列被选中”。</summary>
        internal bool IsBlockSelected(MapRow m, int col)
        {
            if (m == null) return false;
            for (int k = 0; k < m.Count; k++)
            {
                int r = m.Start + k;
                if (r < 0 || r >= Rows.Count) break;
                DataGridViewCell cell = Rows[r].Cells[col];
                if (cell.Selected) return true;
                if (CurrentCell != null &&
                    CurrentCell.RowIndex == r && CurrentCell.ColumnIndex == col) return true;
            }
            return false;
        }

        /// <summary>合并块（左边五列）整体是否被选中：点其中任何一格都算选中整块。</summary>
        internal bool BlockSelected(MapRow m)
        {
            if (m == null) return false;
            for (int c = ColSource; c <= ColRule; c++)
                if (IsBlockSelected(m, c)) return true;
            return false;
        }

        // ------------------------------------------------------------------
        // 整条映射选中（含后面两列）+ Ctrl 加选 / Shift 刷选
        // ------------------------------------------------------------------
        /// <summary>整条映射 = 这条逻辑行的所有视觉行、所有列（含把手和两根输出列）。</summary>
        void SelectWholeBlock(MapRow m, bool select)
        {
            if (m == null) return;
            for (int k = 0; k < m.Count; k++)
            {
                int r = m.Start + k;
                if (r < 0 || r >= Rows.Count) continue;
                for (int c = ColGrip; c <= ColOrdinal; c++)
                    Rows[r].Cells[c].Selected = select;
            }
        }

        bool AllBlockSelected(MapRow m)
        {
            bool any = false;
            for (int k = 0; k < m.Count; k++)
            {
                int r = m.Start + k;
                if (r < 0 || r >= Rows.Count) continue;
                for (int c = ColGrip; c <= ColOrdinal; c++)
                {
                    any = true;
                    if (!Rows[r].Cells[c].Selected) return false;
                }
            }
            return any;
        }

        /// <summary>Ctrl/Shift 点格子：整条映射加选或取消；Shift 从当前行刷到这一行。</summary>
        internal void SelectBlockForClick(MapRow m, bool extend)
        {
            if (m == null) return;
            _selecting = true;
            try
            {
                if (extend)
                {
                    MapRow anchor = CurrentCell == null ? null : RowOf(CurrentCell.RowIndex);
                    if (anchor == null) anchor = m;
                    int a = Math.Min(anchor.Start, m.Start);
                    int b = Math.Max(anchor.Start, m.Start);
                    ClearSelection();
                    foreach (MapRow x in Model)
                        if (x.HasData && x.Start >= a && x.Start <= b) SelectWholeBlock(x, true);
                }
                else
                {
                    // Ctrl：选中就整条取消，没选中就整条加进来（不清别的行）
                    bool wasAll = AllBlockSelected(m);
                    SelectWholeBlock(m, !wasAll);
                    if (wasAll && CurrentCell != null && ReferenceEquals(RowOf(CurrentCell.RowIndex), m))
                    {
                        // 当前格正好在被取消的这条上：挪到别的已选行，否则网格会把它又选回来
                        int col = CurrentCell.ColumnIndex;
                        CurrentCell = null;
                        foreach (MapRow x in Model)
                        {
                            if (x == m || !x.HasData || !AllBlockSelected(x)) continue;
                            if (col < 0 || col >= Rows[x.Start].Cells.Count) col = ColRow;
                            CurrentCell = Rows[x.Start].Cells[col];
                            break;
                        }
                    }
                }
            }
            finally { _selecting = false; }
            Invalidate();
        }

        /// <summary>任何一格被选中都补齐成整条映射（拖动框选、程序化选中都走这里）。</summary>
        internal void NormalizeBlockSelection()
        {
            if (_selecting || _busy) return;
            if (SelectedCells.Count == 0) return;

            // 先收集“有选中格”的行，只对命中的逻辑块做 any/all 判定；
            // 不再每次选择变化都把全表所有行×列扫一遍。
            HashSet<int> hitRows = new HashSet<int>();
            foreach (DataGridViewCell c in SelectedCells)
                if (c.RowIndex >= 0) hitRows.Add(c.RowIndex);
            if (hitRows.Count == 0) return;

            List<MapRow> need = null;
            foreach (MapRow m in Model)
            {
                bool touched = false;
                for (int r = m.Start; r < m.Start + m.Count; r++)
                    if (hitRows.Contains(r)) { touched = true; break; }
                if (!touched) continue;

                bool any = false, all = true;
                for (int k = 0; k < m.Count; k++)
                {
                    int r = m.Start + k;
                    if (r < 0 || r >= Rows.Count) { all = false; continue; }
                    for (int c = ColGrip; c <= ColOrdinal; c++)
                    {
                        if (Rows[r].Cells[c].Selected) any = true;
                        else all = false;
                    }
                }
                if (any && !all)
                {
                    if (need == null) need = new List<MapRow>();
                    need.Add(m);
                }
            }
            if (need == null) return;

            _selecting = true;
            try { foreach (MapRow m in need) SelectWholeBlock(m, true); }
            finally { _selecting = false; }
        }

        // ------------------------------------------------------------------
        // “源行序”自绘输入框（大小 / 字号与基本参数输入框一致）
        // ------------------------------------------------------------------
        void EnsureInline()
        {
            if (_inline != null) return;
            TextBox t = InlineEditor.Create(CommitInline, CancelInline);
            t.TextAlign = HorizontalAlignment.Left;   // 源行序保留文本编辑方式
            t.LostFocus += delegate { if (_inlineRow != null) CommitInline(); };
            Controls.Add(t);
            _inline = t;
        }

        public void OpenInline(int row)
        {
            if (row < 0 || row >= Rows.Count) return;
            MapRow m = RowOf(row);
            if (m == null) return;
            if (_inlineRow != null && _inlineRow != m) CommitInline();   // 先提交上一条
            if (_inline != null && _inline.Visible && _inlineRow == m) return;

            EnsureInline();
            Rectangle full = BlockCellRect(ColRow, m);
            Rectangle view = VisibleArea();
            Rectangle vis = Rectangle.Intersect(full, view);
            if (vis.Width <= 0 || vis.Height <= 0) return;

            int pad = Ui.S(2);
            int h = InputStyle.BoxHeight;
            if (h > vis.Height - pad * 2) h = Math.Max(12, vis.Height - pad * 2);
            int w = Math.Max(Ui.S(20), full.Width - pad * 2);
            int x = full.Left + (full.Width - w) / 2;
            int y = vis.Top + (vis.Height - h) / 2;
            if (y < view.Top + pad) y = view.Top + pad;
            if (y + h > view.Bottom - pad) y = Math.Max(view.Top + pad, view.Bottom - pad - h);

            _inline.Font = InputStyle.BoxFont;
            _inline.SetBounds(x, y, w, h);
            _inline.Text = m.SourceRow ?? "";
            _inlineRow = m;
            _inlineSelection = null;
            _inline.Visible = true;
            _inline.BringToFront();
            _inline.Focus();
            _inline.SelectAll();
        }

        public void CommitInline()
        {
            if (_inline == null || _inlineRow == null) return;
            MapRow m = _inlineRow;
            string txt = _inline.Text ?? "";
            List<MapRow> targets = _inlineSelection ?? new List<MapRow> { m };
            _inlineRow = null;
            _inlineSelection = null;
            _inline.Visible = false;

            string digits = "";
            foreach (char ch in txt) if (ch >= '0' && ch <= '9') digits += ch;
            bool changed = targets.Exists(row => Model.Contains(row) && digits != (row.SourceRow ?? ""));
            if (!changed) return;
            if (EditStarting != null) EditStarting();
            foreach (MapRow row in targets) if (Model.Contains(row)) row.SourceRow = digits;
            if (Changed != null)
            {
                // 提交多半发生在“点到别的格子”引起的失焦里：把重建推到消息循环，
                // 别在 DataGridView 处理这次点击的中途清空 Rows
                try
                {
                    BeginInvoke((MethodInvoker)delegate { if (!IsDisposed) Changed(); });
                }
                catch { Changed(); }
            }
        }

        public void CancelInline()
        {
            _inlineRow = null;
            _inlineSelection = null;
            if (_inline != null) _inline.Visible = false;
        }

        void HideInlineQuiet()
        {
            _inlineRow = null;
            _inlineSelection = null;
            if (_inline != null) _inline.Visible = false;
        }

        // ------------------------------------------------------------------
        // 交互：点格子弹菜单 / 改行号
        // ------------------------------------------------------------------
        /// <summary>记下这次按下前该格（按逻辑行算）是不是已经选中：第二次点击才弹选项。</summary>
        protected override void OnMouseDown(MouseEventArgs e)
        {
            _wasCurrentCell = false;
            DataGridView.HitTestInfo hit = HitTest(e.X, e.Y);
            bool onCell = e.Button == MouseButtons.Left &&
                          hit.Type == DataGridViewHitTestType.Cell &&
                          hit.RowIndex >= 0 && hit.ColumnIndex >= 0;
            MapRow hitRow = onCell ? RowOf(hit.RowIndex) : null;

            if (onCell && hitRow != null && hit.ColumnIndex != ColGrip)
            {
                MapRow curRow = CurrentCell == null ? null : RowOf(CurrentCell.RowIndex);
                bool sameBlock = curRow != null && ReferenceEquals(hitRow, curRow);
                // 整条映射是一格：这条已经选中时，点它的哪一列都算“再点一次”
                _wasCurrentCell = sameBlock && BlockSelected(hitRow);

                Keys mods = Control.ModifierKeys;
                if ((mods & (Keys.Control | Keys.Shift)) != 0)
                {
                    // Ctrl = 整条映射加选/取消；Shift = 从当前行整条刷选
                    if (_inlineRow != null) CommitInline();
                    SelectBlockForClick(hitRow, (mods & Keys.Shift) != 0);
                    Focus();
                    return;
                }
            }

            if (_inlineRow != null) CommitInline();   // 点别处 = 提交
            base.OnMouseDown(e);
        }

        protected override void OnCellClick(DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) { base.OnCellClick(e); return; }
            MapRow m = RowOf(e.RowIndex);
            if (m == null) { base.OnCellClick(e); return; }

            bool again = _wasCurrentCell;      // 第一次点击只选中，再点一次才弹菜单/开输入框
            _wasCurrentCell = false;

            if (again)
            {
                if (e.ColumnIndex == ColSource) { ShowSourceMenu(m); return; }
                if (e.ColumnIndex == ColRule) { ShowRuleMenu(m); return; }
                if (e.ColumnIndex == ColRow) { OpenInline(e.RowIndex); return; }
            }
            base.OnCellClick(e);
        }

        void ShowSourceMenu(MapRow m)
        {
            ContextMenuStrip menu = Ui.CreateContextMenu();
            menu.Font = Ui.SmallFont;
            List<string> names = SourceNames == null ? new List<string>() : SourceNames();
            foreach (string n in names)
            {
                string name = n;
                ToolStripMenuItem it = new ToolStripMenuItem(name);
                it.Checked = m.SourceTable == name;
                it.Click += delegate { ApplySource(m, name); };
                menu.Items.Add(it);
            }
            if (menu.Items.Count > 0) menu.Items.Add(new ToolStripSeparator());
            ToolStripMenuItem empty = new ToolStripMenuItem(L.T("（空）", "(None)"));
            empty.Click += delegate { ApplySource(m, ""); };
            menu.Items.Add(empty);
            ShowMenu(menu);
        }

        /// <summary>弹出格子的选项菜单；同一次双击里 Click 和 DoubleClick 都触发时只弹一次。</summary>
        void ShowMenu(ContextMenuStrip menu)
        {
            if (_openMenu != null && !_openMenu.IsDisposed && _openMenu.Visible) return;
            _openMenu = menu;
            menu.Closed += delegate { if (ReferenceEquals(_openMenu, menu)) _openMenu = null; };
            menu.Show(Cursor.Position);
        }

        void ApplySource(MapRow m, string name)
        {
            if (m.SourceTable == name) return;
            if (CanUseSource != null && !CanUseSource(m, name)) return;
            if (EditStarting != null) EditStarting();
            m.SourceTable = name;
            if (Changed != null) Changed();
        }

        void ShowRuleMenu(MapRow m)
        {
            ContextMenuStrip menu = Ui.CreateContextMenu();
            menu.Font = Ui.SmallFont;
            foreach (MapRule r in MapRules.All)
            {
                string id = r.Id;
                ToolStripMenuItem it = new ToolStripMenuItem(r.Name);
                it.Checked = m.RuleId == id;
                it.Click += delegate { ApplyRule(m, id); };
                menu.Items.Add(it);
            }
            ShowMenu(menu);
        }

        void ApplyRule(MapRow m, string id)
        {
            MapRule rule = MapRules.ById(id);
            if (rule.NeedsParams)
            {
                // 掉帧这类带参数的规则：交给主窗体弹参数框（取消了就什么都不改）
                if (EditRuleRequested != null) EditRuleRequested(m, id);
                return;
            }
            if (m.RuleId == id && m.Params.Length == 0) return;
            if (EditStarting != null) EditStarting();
            m.RuleId = id;
            m.Params = "";
            m.Fallback = false;
            if (Changed != null) Changed();
        }

        void Say(string msg)
        {
            if (Status != null) Status(msg);
        }

        // ------------------------------------------------------------------
        // 右键菜单 + 复制 / 粘贴（映射行 / 源坐标 / 变换规则）
        // ------------------------------------------------------------------
        internal List<MapRow> SelectedMapRows()
        {
            List<MapRow> list = new List<MapRow>();
            foreach (MapRow m in Model)
                if (BlockSelected(m)) list.Add(m);
            return list;
        }

        List<MapRow> TargetRows()
        {
            List<MapRow> list = SelectedMapRows();
            if (list.Count == 0 && CurrentCell != null)
            {
                MapRow m = RowOf(CurrentCell.RowIndex);
                if (m != null) list.Add(m);
            }
            return list;
        }

        internal ContextMenuStrip BuildMapMenu()
        {
            ContextMenuStrip menu = Ui.CreateContextMenu();
            menu.Font = Ui.SmallFont;

            List<MapRow> sel = SelectedMapRows();
            bool single = sel.Count == 1;

            ToolStripMenuItem copyRow = new ToolStripMenuItem(L.T("复制映射行", "Copy Mapping Rows"), null,
                delegate { CopyMapRows(); });
            copyRow.Enabled = sel.Count > 0;
            menu.Items.Add(copyRow);
            if (single)
            {
                menu.Items.Add(new ToolStripMenuItem(L.T("复制源坐标", "Copy Source Reference"), null,
                    delegate { CopySourceRef(); }));
                menu.Items.Add(new ToolStripMenuItem(L.T("复制变换规则", "Copy Rule"), null,
                    delegate { CopyRule(); }));
            }

            // 多选：一次给所有选中的映射行设源表 / 源行序 / 规则
            if (sel.Count > 1)
            {
                menu.Items.Add(new ToolStripSeparator());

                ToolStripMenuItem setSrc = new ToolStripMenuItem(L.T("设置源数据表", "Set Source Table"));
                List<string> names = SourceNames == null ? new List<string>() : SourceNames();
                foreach (string n in names)
                {
                    string nm = n;
                    ToolStripMenuItem it = new ToolStripMenuItem(nm);
                    it.Click += delegate { ApplySourceToSelected(nm); };
                    setSrc.DropDownItems.Add(it);
                }
                if (names.Count > 0) setSrc.DropDownItems.Add(new ToolStripSeparator());
                ToolStripMenuItem emptySrc = new ToolStripMenuItem(L.T("（空）", "(None)"));
                emptySrc.Click += delegate { ApplySourceToSelected(""); };
                setSrc.DropDownItems.Add(emptySrc);
                menu.Items.Add(setSrc);

                menu.Items.Add(new ToolStripMenuItem(L.T("设置源行序…", "Set Source Row…"), null,
                    delegate { AskSourceRowForSelected(); }));

                ToolStripMenuItem setRule = new ToolStripMenuItem(L.T("设置变换规则", "Set Rule"));
                foreach (MapRule r in MapRules.All)
                {
                    string rid = r.Id;
                    ToolStripMenuItem it = new ToolStripMenuItem(r.Name);
                    it.Click += delegate { RequestRuleForSelected(rid); };
                    setRule.DropDownItems.Add(it);
                }
                menu.Items.Add(setRule);
            }

            ClipFormats.Kind kind = ClipFormats.Detect();
            if (kind == ClipFormats.Kind.MapRow)
            {
                menu.Items.Add(new ToolStripMenuItem(L.T("在下方插入复制的映射行", "Insert Copied Mapping Rows Below"), null,
                    delegate { InsertCopiedRows(); }));
            }
            if (kind == ClipFormats.Kind.SourceRef)
            {
                ToolStripMenuItem it = new ToolStripMenuItem(L.T("粘贴源坐标", "Paste Source Reference"), null,
                    delegate { PasteSourceRef(); });
                it.Enabled = sel.Count > 0;
                menu.Items.Add(it);
            }
            if (kind == ClipFormats.Kind.MapRule)
            {
                ToolStripMenuItem it = new ToolStripMenuItem(L.T("粘贴变换规则", "Paste Rule"), null,
                    delegate { PasteRule(); });
                it.Enabled = sel.Count > 0;
                menu.Items.Add(it);
            }

            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem(L.T("删除该行", "Delete Row"), null, delegate { DeleteRow(_menuRow); }));
            menu.Items.Add(new ToolStripMenuItem(L.T("在下方插入空行", "Insert Blank Row Below"), null, delegate { InsertRowBelow(_menuRow); }));
            return menu;
        }

        internal void ApplySourceToSelected(string name)
        {
            List<MapRow> rows = SelectedMapRows();
            if (rows.Count == 0) return;
            if (CanUseSource != null)
                foreach (MapRow m in rows)
                    if (!CanUseSource(m, name)) return;   // 主窗体已经报错
            if (!rows.Exists(m => m.SourceTable != name)) return;
            if (EditStarting != null) EditStarting();
            foreach (MapRow m in rows) m.SourceTable = name;
            if (Changed != null) Changed();
        }

        void AskSourceRowForSelected()
        {
            List<MapRow> rows = SelectedMapRows();
            if (rows.Count == 0) return;
            OpenInline(rows[0].Start);
            if (_inlineRow == rows[0]) _inlineSelection = new List<MapRow>(rows);
        }

        internal void SetSelectedSourceRow(string text)
        {
            string digits = "";
            foreach (char ch in (text ?? "")) if (ch >= '0' && ch <= '9') digits += ch;
            List<MapRow> rows = SelectedMapRows();
            if (!rows.Exists(m => (m.SourceRow ?? "") != digits)) return;
            if (EditStarting != null) EditStarting();
            foreach (MapRow m in rows) m.SourceRow = digits;
            if (Changed != null) Changed();
        }

        void RequestRuleForSelected(string id)
        {
            List<MapRow> rows = SelectedMapRows();
            if (rows.Count == 0) return;
            if (MapRules.ById(id).NeedsParams)
            {
                if (ApplyRuleToRows != null) ApplyRuleToRows(id);
                return;
            }
            if (!rows.Exists(m => m.RuleId != id || !string.IsNullOrEmpty(m.Params))) return;
            if (EditStarting != null) EditStarting();
            foreach (MapRow m in rows)
            {
                m.RuleId = id;
                m.Params = "";
                m.Fallback = false;
                m.RedOuts.Clear();
            }
            if (Changed != null) Changed();
        }

        internal void CopyMapRows()
        {
            List<MapRow> rows = TargetRows();
            if (rows.Count == 0) return;

            StringBuilder text = new StringBuilder();
            StringBuilder payload = new StringBuilder();
            foreach (MapRow m in rows)
            {
                if (text.Length > 0) { text.AppendLine(); payload.AppendLine(); }
                text.Append(m.SourceTable).Append('\t').Append(m.SourceRow).Append('\t')
                    .Append(MapRules.NameOf(m.RuleId));
                payload.Append(ClipFormats.EncodeMapRow(m.SourceTable, m.SourceRow, m.RuleId, m.Params));
            }
            if (ClipFormats.Set(ClipFormats.MapRow, payload.ToString(), text.ToString()))
                Say(string.Format(L.T("已复制 {0} 条映射行", "Copied {0} mapping rows."), rows.Count));
            else
                Say(L.T("复制失败：剪贴板被别的程序占用，请重试", "The clipboard is in use by another app. Try copying again."));
        }

        internal void CopySourceRef()
        {
            List<MapRow> rows = TargetRows();
            if (rows.Count != 1) return;
            MapRow m = rows[0];
            string text = m.SourceTable + "\t" + m.SourceRow;
            if (ClipFormats.Set(ClipFormats.SourceRef,
                    ClipFormats.EncodeSource(m.SourceTable, m.SourceRow), text))
                Say(L.T("已复制源坐标", "Source reference copied."));
            else
                Say(L.T("复制失败：剪贴板被别的程序占用，请重试", "The clipboard is in use by another app. Try copying again."));
        }

        internal void CopyRule()
        {
            List<MapRow> rows = TargetRows();
            if (rows.Count != 1) return;
            MapRow m = rows[0];
            string text = MapRules.NameOf(m.RuleId) + (m.Params.Length == 0 ? "" : " " + m.Params);
            if (ClipFormats.Set(ClipFormats.MapRule,
                    ClipFormats.EncodeRule(m.RuleId, m.Params), text))
                Say(L.T("已复制变换规则", "Rule copied."));
            else
                Say(L.T("复制失败：剪贴板被别的程序占用，请重试", "The clipboard is in use by another app. Try copying again."));
        }

        internal void InsertCopiedRows()
        {
            string payload = ClipFormats.Get(ClipFormats.MapRow);
            if (payload == null) return;

            List<string[]> rows = new List<string[]>();
            string[] lines = payload.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
            foreach (string line in lines)
            {
                if (line.Length == 0) continue;
                string table, row, id, prm;
                if (!ClipFormats.DecodeMapRow(line, out table, out row, out id, out prm)) continue;
                rows.Add(new string[] { table, row, id, prm });
            }
            if (rows.Count == 0) { Say(L.T("剪贴板里没有可插入的映射行", "The clipboard contains no mapping rows to insert.")); return; }

            // 复制进来的行如果形成循环引用，整次插入都拒绝
            if (CanUseSource != null)
            {
                foreach (string[] r in rows)
                {
                    MapRow probe = new MapRow();
                    probe.SourceTable = r[0];
                    if (!CanUseSource(probe, r[0])) return;
                }
            }

            List<MapRow> sel = TargetRows();
            MapRow anchor = sel.Count > 0 ? sel[sel.Count - 1] : null;
            int at;
            if (anchor != null)
            {
                int idx = Model.IndexOf(anchor);
                at = anchor.HasData ? idx + 1 : idx;   // 末尾空行：插在它前面
            }
            else
            {
                at = Model.Count - 1;                  // 没有选中：插在末尾空行之前
            }
            if (at < 0) at = 0;

            if (EditStarting != null) EditStarting();
            foreach (string[] r in rows)
            {
                MapRow m = new MapRow();
                m.SourceTable = r[0];
                m.SourceRow = r[1];
                m.RuleId = r[2];
                m.Params = r[3];
                Model.Insert(at++, m);
            }
            if (Changed != null) Changed(); else Rebuild();
            Say(string.Format(L.T("已在下方插入 {0} 条映射行", "Inserted {0} mapping rows below."), rows.Count));
        }

        internal void PasteSourceRef()
        {
            string payload = ClipFormats.Get(ClipFormats.SourceRef);
            string table, row;
            if (!ClipFormats.DecodeSource(payload, out table, out row)) return;
            List<MapRow> rows = TargetRows();
            if (rows.Count == 0) return;
            if (CanUseSource != null && rows.Exists(m => !CanUseSource(m, table))) return;
            if (!rows.Exists(m => m.SourceTable != table || m.SourceRow != row)) return;

            if (EditStarting != null) EditStarting();
            foreach (MapRow m in rows)
            {
                m.SourceTable = table;
                m.SourceRow = row;
            }
            if (Changed != null) Changed(); else Rebuild();
            Say(string.Format(L.T("已把源坐标粘贴到 {0} 条映射行", "Pasted the source reference into {0} mapping rows."), rows.Count));
        }

        internal void PasteRule()
        {
            string payload = ClipFormats.Get(ClipFormats.MapRule);
            string id, prm;
            if (!ClipFormats.DecodeRule(payload, out id, out prm)) return;
            if (!MapRules.Exists(id)) { Say(L.T("剪贴板里的变换规则不认识", "The clipboard contains an unknown transformation rule.")); return; }
            List<MapRow> rows = TargetRows();
            if (!rows.Exists(m => m.RuleId != id || m.Params != prm)) return;

            if (EditStarting != null) EditStarting();
            foreach (MapRow m in rows)
            {
                m.RuleId = id;
                m.Params = prm;
                m.Fallback = false;
            }
            if (Changed != null) Changed(); else Rebuild();
            Say(string.Format(L.T("已把变换规则粘贴到 {0} 条映射行", "Pasted the rule into {0} mapping rows."), rows.Count));
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (_inlineRow == null)
            {
                if (keyData == (Keys.Control | Keys.V))
                {
                    if (ClipFormats.Detect() == ClipFormats.Kind.MapRow)
                    {
                        InsertCopiedRows();
                        return true;
                    }
                }
                else if (keyData == (Keys.Control | Keys.C))
                {
                    if (SelectedMapRows().Count > 0)
                    {
                        CopyMapRows();
                        return true;
                    }
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnCellDoubleClick(DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0)
            {
                MapRow m = RowOf(e.RowIndex);
                if (m != null)
                {
                    if (e.ColumnIndex == ColRow)
                    {
                        OpenInline(e.RowIndex);
                        return;
                    }
                    if (e.ColumnIndex == ColSource)
                    {
                        ShowSourceMenu(m);
                        return;
                    }
                    if (e.ColumnIndex == ColRule)
                    {
                        ShowRuleMenu(m);
                        return;
                    }
                }
            }
            base.OnCellDoubleClick(e);
        }

        protected override void OnCellBeginEdit(DataGridViewCellCancelEventArgs e)
        {
            if (!_busy && e.ColumnIndex == ColRow)
            {
                // 源行序只走自绘输入框（大小/字号和基本参数一致），不用 DataGridView 内建的编辑器
                e.Cancel = true;
                return;
            }
            base.OnCellBeginEdit(e);
        }

        protected override void OnCellEndEdit(DataGridViewCellEventArgs e)
        {
            base.OnCellEndEdit(e);
            if (_busy || e.ColumnIndex != ColRow) return;
            MapRow m = RowOf(e.RowIndex);
            if (m == null) return;
            string v = Convert.ToString(Rows[e.RowIndex].Cells[ColRow].Value, CultureInfo.InvariantCulture);
            m.SourceRow = (v ?? "").Trim();
            if (Changed != null) Changed();
        }

        /// <summary>源行序只收数字；选中后直接敲数字也会打开自绘输入框。</summary>
        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            if (CurrentCell != null && CurrentCell.ColumnIndex == ColRow)
            {
                if (char.IsControl(e.KeyChar)) { base.OnKeyPress(e); return; }
                if (char.IsDigit(e.KeyChar))
                {
                    OpenInline(CurrentCell.RowIndex);
                    if (_inline != null && _inline.Visible)
                    {
                        _inline.Text = e.KeyChar.ToString();
                        _inline.SelectionStart = _inline.TextLength;
                    }
                    e.Handled = true;
                    return;
                }
                e.Handled = true;
                return;
            }
            base.OnKeyPress(e);
        }

        // 右键：删除该行 / 在下方插入空行；左键按把手：拖动整个变换
        protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && e.ColumnIndex == ColGrip && e.RowIndex >= 0)
            {
                MapRow m = RowOf(e.RowIndex);
                if (m != null && m.HasData)
                {
                    if (_inlineRow != null) CommitInline();   // 正在改源行序：先提交再拖
                    ClearSelection();                          // 拖动时不保留整行高亮
                    _dragRow = m;
                    _dragging = true;
                    _dragMoved = false;
                    _dragStartY = e.Y;
                    _dropAt = -1;
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                    Focus();                     // 按下就拿到焦点，避免拖完第一次点击被吞
                    Invalidate();
                    return;
                }
            }
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0)
            {
                MapRow m = RowOf(e.RowIndex);
                if (m != null)
                {
                    if (!BlockSelected(m))
                    {
                        // 右键点在选区外：先把这一条整条选中，菜单里的复制/粘贴才有对象
                        _selecting = true;
                        try { ClearSelection(); SelectWholeBlock(m, true); }
                        finally { _selecting = false; }
                        try { CurrentCell = Rows[e.RowIndex].Cells[e.ColumnIndex]; } catch { }
                    }
                    _menuRow = m;
                    ContextMenuStrip menu = BuildMapMenu();
                    menu.Show(Cursor.Position);
                }
                return;
            }
            base.OnCellMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_dragging)
            {
                if (!_dragMoved && Math.Abs(e.Y - _dragStartY) < Ui.S(3)) return;
                _dragMoved = true;
                _dropAt = DropIndexFromY(e.Y);
                if (e.Y < ColumnHeadersHeight + Ui.S(6)) ScrollBy(-1);
                else if (e.Y > ClientSize.Height - Ui.S(6)) ScrollBy(1);
                Invalidate();
                return;
            }
            base.OnMouseMove(e);
            DataGridView.HitTestInfo hit = HitTest(e.X, e.Y);
            Cursor = (hit.Type == DataGridViewHitTestType.Cell && hit.ColumnIndex == ColGrip && hit.RowIndex >= 0)
                     ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_dragging)
            {
                _dragging = false;
                Capture = false;
                Cursor = Cursors.Default;
                MapRow m = _dragRow;
                _dragRow = null;
                int to = _dropAt;
                _dropAt = -1;
                bool moved = m != null && _dragMoved && to >= 0;
                _dragMoved = false;
                if (moved)
                {
                    int from = DataIndexOf(m);
                    moved = from >= 0 && to != from && to != from + 1;
                    if (moved) MoveLogicalRow(from, to, false);
                }

                // 必须先把 mouse-up 交回基类收尾：否则 DataGridView 的内部鼠标状态没清，
                // 下一次按把手时它会把这一下当成上一次交互的延续，事件不派发（表现为要再点一次）
                base.OnMouseUp(e);

                if (moved)
                {
                    if (Changed != null) Changed(); else Rebuild();
                    // 拖完自动选中这一条（整条）
                    _selecting = true;
                    try
                    {
                        ClearSelection();
                        if (m != null) SelectWholeBlock(m, true);
                    }
                    finally { _selecting = false; }
                    if (m != null && m.Start >= 0 && m.Start < Rows.Count)
                    {
                        try { CurrentCell = Rows[m.Start].Cells[ColRow]; } catch { }
                    }
                    if (!IsDisposed && CanFocus) Focus();
                }
                Invalidate();
                return;
            }
            base.OnMouseUp(e);
        }

        void ScrollBy(int dir)
        {
            try
            {
                int first = FirstDisplayedScrollingRowIndex;
                if (first < 0) return;
                int target = first + dir;
                if (target < 0 || target >= Rows.Count) return;
                FirstDisplayedScrollingRowIndex = target;
            }
            catch { }
        }

        /// <summary>把第 from 条数据行（逻辑行）移到第 to 个数据行位置；多行输出的块整体移动。</summary>
        public void MoveLogicalRow(int from, int to)
        {
            MoveLogicalRow(from, to, true);
        }

        void MoveLogicalRow(int from, int to, bool rebuild)
        {
            List<MapRow> data = new List<MapRow>();
            foreach (MapRow x in Model) if (x.HasData) data.Add(x);
            if (from < 0 || from >= data.Count) return;
            MapRow m = data[from];
            data.RemoveAt(from);
            int at = to;
            if (at > from) at--;
            if (at < 0) at = 0;
            if (at > data.Count) at = data.Count;
            if (at == from) return;
            if (EditStarting != null) EditStarting();
            data.Insert(at, m);

            List<MapRow> blanks = new List<MapRow>();
            foreach (MapRow x in Model) if (!x.HasData) blanks.Add(x);
            Model.Clear();
            Model.AddRange(data);
            Model.AddRange(blanks);
            if (rebuild) Rebuild();
        }

        int DataIndexOf(MapRow m)
        {
            int i = 0;
            foreach (MapRow x in Model)
            {
                if (!x.HasData) continue;
                if (x == m) return i;
                i++;
            }
            return -1;
        }

        int DropIndexFromY(int y)
        {
            int idx = 0;
            foreach (MapRow m in Model)
            {
                if (!m.HasData) continue;
                Rectangle a = GetCellDisplayRectangle(ColGrip, m.Start, false);
                Rectangle b = GetCellDisplayRectangle(ColGrip, m.Start + m.Count - 1, false);
                if (y < (a.Top + b.Bottom) / 2) return idx;
                idx++;
            }
            return idx;
        }

        int DropLineY(int idx)
        {
            int i = 0;
            int lastBottom = ColumnHeadersHeight;
            foreach (MapRow m in Model)
            {
                if (!m.HasData) continue;
                Rectangle a = GetCellDisplayRectangle(ColGrip, m.Start, false);
                Rectangle b = GetCellDisplayRectangle(ColGrip, m.Start + m.Count - 1, false);
                if (i == idx) return a.Top;
                lastBottom = b.Bottom;
                i++;
            }
            return lastBottom;
        }

        void DeleteRow(MapRow m)
        {
            if (m == null) return;
            if (EditStarting != null) EditStarting();
            Model.Remove(m);
            if (Model.Count == 0) Model.Add(new MapRow());
            if (Changed != null) Changed();
        }

        void InsertRowBelow(MapRow m)
        {
            if (m == null) return;
            if (EditStarting != null) EditStarting();
            int at = Model.IndexOf(m);
            if (at < 0) at = Model.Count - 1;
            Model.Insert(at + 1, new MapRow());
            if (Changed != null) Changed();
        }

        // 滚动是位块搬运 + 局部重绘，合并块的自绘容易留下残影：干脆整块重画
        protected override void OnScroll(ScrollEventArgs e)
        {
            if (_inlineRow != null) CommitInline();   // 输入框不跟着滚，先提交
            base.OnScroll(e);
            Invalidate();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if (_inlineRow != null) CommitInline();
            base.OnMouseWheel(e);
            Invalidate();
        }

        // 选中态是自绘的：点一下只会让 DataGridView 失效被点的那一格，
        // 合并块的其他部分不重画就会“只亮一半”，所以选中/当前格一变就整表重画。
        protected override void OnCurrentCellChanged(EventArgs e)
        {
            base.OnCurrentCellChanged(e);
            Invalidate();
        }

        protected override void OnSelectionChanged(EventArgs e)
        {
            base.OnSelectionChanged(e);
            Invalidate();
            if (!_selecting && !_busy) NormalizeBlockSelection();
        }

        // ------------------------------------------------------------------
        // 绘制：多行输出时把手 + 前 5 个信息列（共 6 列）合并居中
        // ------------------------------------------------------------------
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            DrawMergedBlocks(e.Graphics);
            if (_dragging && _dropAt >= 0) DrawDropLine(e.Graphics);
        }

        void DrawMergedBlocks(Graphics g)
        {
            // 合并块可能被表头或表格下边界“切掉一半”：整块的位置用行高反推，
            // 绘制统一裁到可视区，边框只画真正落在可视区里的那几条边。
            Rectangle view = VisibleArea();
            if (view.Height <= 0) return;

            foreach (MapRow m in Model)
            {
                if (m.Count <= 1) continue;
                for (int c = ColGrip; c <= ColRule; c++)
                {
                    Rectangle full = BlockCellRect(c, m);
                    if (full.Width <= 0 || full.Height <= 0) continue;

                    Rectangle vis = Rectangle.Intersect(full, view);
                    if (vis.Width <= 0 || vis.Height <= 0) continue;

                    bool sel = BlockSelected(m);
                    Color back = m.Fallback ? FallbackBack
                                            : (sel ? DefaultCellStyle.SelectionBackColor : Ui.FieldBg);
                    Color fore = (sel && !m.Fallback) ? DefaultCellStyle.SelectionForeColor : Ui.Text;
                    using (SolidBrush bg = new SolidBrush(back))
                        g.FillRectangle(bg, vis);

                    using (Pen p = new Pen(GridColor))
                    {
                        if (full.Top >= view.Top)
                            g.DrawLine(p, vis.Left, vis.Top, vis.Right - 1, vis.Top);
                        if (full.Bottom <= view.Bottom)
                            g.DrawLine(p, vis.Left, vis.Bottom - 1, vis.Right - 1, vis.Bottom - 1);
                        g.DrawLine(p, vis.Left, vis.Top, vis.Left, vis.Bottom - 1);
                        g.DrawLine(p, vis.Right - 1, vis.Top, vis.Right - 1, vis.Bottom - 1);
                    }

                    GraphicsState st = g.Save();
                    try
                    {
                        g.SetClip(vis, CombineMode.Intersect);
                        if (c == ColGrip)
                        {
                            if (vis.Height >= Ui.S(16)) DrawGrip(g, vis);
                        }
                        else if (vis.Height >= Ui.UiFont.Height)
                        {
                            // 块被表头/下边界切掉一半时，文字改画在“看得见的那部分”中间，
                            // 否则会只剩半个字贴在边界上
                            string txt = Convert.ToString(Rows[m.Start].Cells[c].Value, CultureInfo.InvariantCulture);
                            TextRenderer.DrawText(g, txt, Ui.UiFont, vis, fore,
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        }
                    }
                    finally { g.Restore(st); }
                }
            }
        }

        static void DrawGrip(Graphics g, Rectangle r)
        {
            int cx = r.Left + r.Width / 2;
            int cy = r.Top + r.Height / 2;
            using (Pen p = new Pen(Color.FromArgb(150, 158, 170), Math.Max(1f, Ui.Sf(1.2f))))
                for (int i = -1; i <= 1; i++)
                    g.DrawLine(p, cx - Ui.S(5), cy + i * Ui.S(5),
                                  cx + Ui.S(5), cy + i * Ui.S(5));
        }

        void DrawDropLine(Graphics g)
        {
            int y = DropLineY(_dropAt);
            if (y <= 0) return;
            using (Pen p = new Pen(Ui.Accent, Math.Max(2f, Ui.Sf(2f))))
                g.DrawLine(p, 0, y, ClientSize.Width, y);
        }

        protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 && e.ColumnIndex >= 0)
            {
                PatternTableVisuals.DrawHeader(e.Graphics,
                    GetCellDisplayRectangle(e.ColumnIndex, -1, false), Columns[e.ColumnIndex].HeaderText);
                e.Handled = true;
                return;
            }
            if (e.RowIndex >= 0 && e.ColumnIndex == ColGrip)
            {
                e.PaintBackground(e.CellBounds, true);
                MapRow m = RowOf(e.RowIndex);
                if (!_dragging && m != null && m.HasData) DrawGrip(e.Graphics, e.CellBounds);
                e.Handled = true;
                return;
            }
            base.OnCellPainting(e);
        }
    }
}
