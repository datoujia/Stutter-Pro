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

namespace StutterPro
{
    class ChartSplitter : Control
    {
        public const float MinRatio = 0.18f;
        public const float MaxRatio = 0.82f;

        float _ratio = 0.46f;
        bool _hot;
        bool _drag;
        int _dragScreenY;
        float _dragRatio;

        /// <summary>拖出了新占比（0..1，已经夹过范围）。</summary>
        public event Action<float> RatioChanged;

        /// <summary>当前占比：上面那块折线图占两图总高的比例。</summary>
        public float Ratio
        {
            get { return _ratio; }
            set
            {
                float r = Math.Max(MinRatio, Math.Min(MaxRatio, value));
                if (Math.Abs(r - _ratio) < 0.0001f) return;
                _ratio = r;
                Invalidate();
            }
        }

        public ChartSplitter()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
            Cursor = Cursors.SizeNS;
        }

        /// <summary>
        /// 拖动的换算：dy 是光标在屏幕上的位移，avail 是两图可用的总高度。
        /// 用屏幕坐标而不是控件坐标——拖动时控件本身会跟着边界移动，用 e.Y 会“追不上”。
        /// </summary>
        public static float RatioAfterDrag(float start, int dy, int avail)
        {
            if (avail <= 0) return Math.Max(MinRatio, Math.Min(MaxRatio, start));
            float r = start + dy / (float)avail;
            return Math.Max(MinRatio, Math.Min(MaxRatio, r));
        }

        /// <summary>把占比挪 delta（拖动和测试都走这里）。</summary>
        public void Nudge(float delta)
        {
            float r = Math.Max(MinRatio, Math.Min(MaxRatio, _ratio + delta));
            if (Math.Abs(r - _ratio) < 0.0001f) return;
            _ratio = r;
            if (RatioChanged != null) RatioChanged(r);
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            _hot = true;
            Invalidate();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hot = false;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                _drag = true;
                _dragScreenY = Control.MousePosition.Y;
                _dragRatio = _ratio;
                try { Capture = true; } catch { }
                Invalidate();
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_drag)
            {
                Control p = Parent;
                int total = p == null ? Height : p.ClientSize.Height - Height;
                if (total > 0)
                {
                    float want = RatioAfterDrag(_dragRatio, Control.MousePosition.Y - _dragScreenY, total);
                    Nudge(want - _ratio);
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_drag)
            {
                _drag = false;
                try { Capture = false; } catch { }
                Invalidate();
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);

            int y = Height / 2;
            Color line = _drag ? Ui.Accent
                       : (_hot ? Color.FromArgb(140, 152, 168) : Ui.Border);
            using (Pen p = new Pen(line))
                g.DrawLine(p, 0, y, Width, y);

        }
    }

    class PatternGrid : DataGridView
    {
        public const string AutoTag = "AUTO";
        public const string SecondTag = "AUTO2";   // 记住第二补齐行的位置；仅维持平均速度时参与求解。
        // 第二补齐解出的长度必须 > 0.000001；多留一点余量，保证 6 位小数取整后仍满足
        const double MinFillLen = 2e-6;

        // ------------------------------------------------------------------
        // 行序列（2026-10-22 加）：显示在表格最左边的“行号”，为后面的映射功能
        // 提供“行号 → 行”的入口。
        //   · 行号 = 物理行号 + 1，永远 1..n 连续；拖动排序/插入/删除后自动重排，
        //     不存进数据、不进撤销、不写进 .svproj；
        //   · 它只是“按当前顺序的第几行”，号码指向的内容会随拖动变化（用户选的口径）；
        //   · 自动补齐行也占一个号（它就是表格里的一行）。
        //
        // 实现上故意把它加在列集合的**最后**（Index = 5），再把 DisplayIndex 设成 0
        // 显示到最左：这样 Cells[1] 仍然是长度、Cells[2] 仍然是 SV，几百处既有索引
        // 不用动。**再次强调：这个表格里 Index 和显示顺序不是一回事，取单元格一律用
        // ColumnIndex / Cells[索引]，算坐标一律用 CellRect / ColumnLeft。**
        // ------------------------------------------------------------------
        public const int OrdColumn = 5;

        /// <summary>
        /// “时间”列（Index = 6，显示在把手和长度占比之间）：显示该行 SV 在整段里的起点位置，
        /// 等于它上面所有行长度占比之和（第一行固定 0），由 MainForm 每次 Recompute 后刷新。
        /// </summary>
        public const int TimeColumn = 6;

        /// <summary>行号（1 起）= 物理行号 + 1。</summary>
        public static int OrdinalOf(int rowIndex) { return rowIndex + 1; }

        /// <summary>按行号（1 起）取行；越界返回 null。</summary>
        public DataGridViewRow RowByOrdinal(int ordinal)
        {
            int i = ordinal - 1;
            if (i < 0 || i >= Rows.Count) return null;
            return Rows[i];
        }

        int _dragRow = -1;
        public Func<Action> PrepareRowMove;
        Action _recordRowMove;

        // 拖动时的“浮起”效果（跟手：位置直接取光标，不做插值）
        bool _ghostActive;
        float _ghostY;
        bool _ghostAuto;
        string[] _ghostText;
        int _ghostH;

        // 实时让位：原行被抽走，留下的空槽跟着光标走
        bool _dragging;
        int _phRow = -1;
        object[] _dragVals;
        string _dragTag;
        int _lastY;
        Timer _scrollTimer;
        int _scrollDir;
        double _scrollAcc;
        double _scrollRowsPerSec = 3.0;
        long _lastTickAt;

        // 让位动画（0.1s）：塌缩旧空槽 + 张开新空槽，总高不变
        Timer _rowAnim;
        bool _rowAnimOn;
        int _animCollapse;
        int _animGrow;
        int _animH;
        DateTime _animStart;

        public bool IsDragging { get { return _dragging; } }

        // 单元格内数值拖动条
        public bool SliderMode;

        /// <summary>点了右侧的删除按钮：参数是行号。</summary>
        public event Action<int> DeleteRequested;

        /// <summary>点了行与行之间的添加按钮：参数是插入位置（行号，插到它前面）。</summary>
        public event Action<int> InsertRequested;

        int _hoverDel = -1;
        int _hoverIns = -1;

        // 多行选中（Ctrl / Shift 选行）：这时不画范围条，只显示数值
        bool _multiRow;
        bool _expanding;

        public bool MultiRowSelected { get { return _multiRow; } }

        /// <summary>Ctrl+C / 右键“复制”：由 MainForm 处理剪贴板。</summary>
        public event Action CopyRequested;

        /// <summary>Ctrl+V / 右键“粘贴”：由 MainForm 处理插入。</summary>
        public event Action PasteRequested;
        public event Action CommitStarting;   // 格内编辑提交前（用来拍撤销快照）
        public event Action UndoRequested;     // Ctrl+Z
        public event Action RedoRequested;

        /// <summary>这一列是否显示范围条：长度列永远有（总和 ≤ 1），SV 列只在维持平均速度时才有。</summary>
        public bool IsSliderCol(int col)
        {
            if (col == 1) return true;
            if (col == 2) return SliderMode;
            return false;
        }
        public double BaseSpeed = 1;
        public event EventHandler ValueChanged;

        int _slRow = -1;
        int _slCol = -1;
        bool _slDown;
        bool _slMoving;
        bool _slWasBlank;
        bool _sliderRecorded;
        int _slStartX;

        // 格内输入框（盖在数值区上，范围条照常可见）
        TextBox _inline;
        int _inRow = -1;
        int _inCol = -1;
        string _inlineOriginalText = "";

        // 多选时 SV 表头里的批量增减（拖动条 + 输入框）
        public bool BatchMode;
        public double BatchLo = -10, BatchHi = 10, BatchDelta;
        public event Action<double> BatchPreview;   // 拖动中（不写数据）
        public event Action<double> BatchCommit;    // 松手/回车：正式应用
        bool _batchDrag;                            // 正在拖表头滑条（松手才提交）
        TextBox _batchBox;                          // 表头里的批量增量输入框（FixedSingle + InputStyle.BoxFont）
        Rectangle _batchBar;                        // 滑条区域（控件坐标）
        Rectangle _batchValueRect;                  // 数值输入框区域（控件坐标）
        Rectangle _batchUnion;                      // SV+删除列的表头并集
        bool _batchLayoutDirty = true;              // 表头几何脏标记（Resize/Scroll/列宽/模式变化时置位）
        bool _fittingTimeColumn;

        // 表头批量控件的比例（按表头实际像素算，不乘 Ui.S；表头本身只有 20 多像素高）
        const int BatchLabelDiv = 14;               // 左侧 “SV” 标签宽 = 表头宽 / 14
        const int BatchValueNum = 2;                // 数值框宽 ≈ 剩余宽度 × 2/5
        const int BatchValueDen = 5;
        const int BatchMinInner = 60;               // 剩余宽度不足就不显示批量控件
        const int BatchBarGap = 6;                  // 数值框与轨道之间的间距
        const int BatchBarRight = 8;                // 轨道右侧留白
        const int BatchBarMin = 16;                 // 轨道最短长度
        const int BatchTrackH = 4;                  // 轨道粗细
        const int BatchKnobD = 12;                  // 圆钮直径

        public event EventHandler Reordered;

        public PatternGrid()
        {
            DoubleBuffered = true;
            DefaultCellStyle.Font = InputStyle.BoxFont;
            ColumnHeadersDefaultCellStyle.Font = InputStyle.BoxFont;
            ColumnHeadersDefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleCenter;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            ClipboardCopyMode = DataGridViewClipboardCopyMode.Disable;   // 复制行走我们自己的格式
            ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.DisableResizing;   // 表头高度不能拖

            _rowAnim = new Timer();
            _rowAnim.Interval = 15;
            _rowAnim.Tick += delegate { RowAnimTick(); };

            Disposed += delegate { if (_rowAnim != null) _rowAnim.Dispose(); };
        }

        public static bool IsAuto(DataGridViewRow r)
        {
            return r != null && (r.Tag as string) == AutoTag;
        }

        public static bool IsSecond(DataGridViewRow r)
        {
            return r != null && (r.Tag as string) == SecondTag;
        }

        public bool IsActiveSecond(DataGridViewRow row)
        {
            return SliderMode && IsSecond(row);
        }

        public int AutoIndex()
        {
            for (int i = 0; i < Rows.Count; i++)
                if (IsAuto(Rows[i])) return i;
            return -1;
        }

        /// <summary>第二补齐行（长度自动解、SV 手动）的行号；没有则 -1。</summary>
        public int SecondIndex()
        {
            for (int i = 0; i < Rows.Count; i++)
                if (IsSecond(Rows[i])) return i;
            return -1;
        }

        /// <summary>右键时鼠标下的列号（-1 = 表头/空白）。</summary>
        public int ContextCol = -1;

        /// <summary>当前选中的行号（升序、去重）。</summary>
        public List<int> SelectedRowIndices()
        {
            bool[] seen = new bool[Rows.Count];
            List<int> list = new List<int>();
            foreach (DataGridViewCell c in SelectedCells)
            {
                if (c.RowIndex < 0 || c.RowIndex >= Rows.Count || seen[c.RowIndex]) continue;
                seen[c.RowIndex] = true;
                list.Add(c.RowIndex);
            }
            list.Sort();
            return list;
        }


        void SelectWholeRow(int r, bool select)
        {
            if (r < 0 || r >= Rows.Count) return;
            DataGridViewRow row = Rows[r];
            for (int c = 0; c < row.Cells.Count; c++) row.Cells[c].Selected = select;
        }

        /// <summary>选到多行时把涉及到的行整行选中，并切换“多行模式”（关掉范围条）。</summary>
        void NormalizeRowSelection()
        {
            bool[] rows = new bool[Rows.Count];
            int n = 0;
            foreach (DataGridViewCell c in SelectedCells)
            {
                if (c.RowIndex < 0 || c.RowIndex >= rows.Length || rows[c.RowIndex]) continue;
                rows[c.RowIndex] = true;
                n++;
            }

            if (n > 1)
            {
                _expanding = true;
                try
                {
                    for (int r = 0; r < rows.Length; r++)
                        if (rows[r]) SelectWholeRow(r, true);
                }
                finally { _expanding = false; }
            }

            if ((n > 1) != _multiRow)
            {
                _multiRow = n > 1;
                Invalidate();
            }
        }

        /// <summary>Ctrl/Shift 点行：Ctrl 把整行加入/移出选择；Shift 从当前格所在行刷选到这一行。</summary>
        void SelectRowForClick(int row, bool extend)
        {
            _expanding = true;
            try
            {
                if (extend)
                {
                    int anchor = CurrentCell == null ? row : CurrentCell.RowIndex;
                    int a = Math.Min(anchor, row), b = Math.Max(anchor, row);
                    ClearSelection();
                    for (int r = a; r <= b; r++) SelectWholeRow(r, true);
                }
                else
                {
                    bool already = Rows[row].Selected;
                    SelectWholeRow(row, !already);
                    if (already)
                    {
                        // 取消选中时要把当前格挪到别的已选行，否则网格会把它又选回来
                        int target = -1;
                        for (int r = 0; r < Rows.Count; r++)
                            if (r != row && Rows[r].Selected) { target = r; break; }
                        if (target >= 0)
                        {
                            int col = CurrentCell == null ? 1 : CurrentCell.ColumnIndex;
                            if (col < 0 || col >= Rows[target].Cells.Count) col = 1;
                            CurrentCell = Rows[target].Cells[col];
                        }
                    }
                }
            }
            finally { _expanding = false; }

            NormalizeRowSelection();
            Invalidate();
        }

        protected override void OnSelectionChanged(EventArgs e)
        {
            base.OnSelectionChanged(e);
            if (_expanding) return;
            NormalizeRowSelection();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            bool editing = _inline != null && _inRow >= 0;
            bool plainInput = (keyData & (Keys.Control | Keys.Alt)) == 0 &&
                (keyData & Keys.KeyCode) != Keys.Tab;
            if (editing && (plainInput || InlineTextKey(keyData))) return false;
            if (!editing && MainForm.IsRedoKey(keyData))
            {
                if (RedoRequested != null) RedoRequested();
                return true;
            }
            if (!editing && keyData == (Keys.Control | Keys.Z))
            {
                if (UndoRequested != null) UndoRequested();
                return true;
            }
            // 格内输入框开着的时候，Ctrl+C/V 归输入框
            if (!editing && keyData == (Keys.Control | Keys.C))
            {
                if (CopyRequested != null) CopyRequested();
                return true;
            }
            if (!editing && keyData == (Keys.Control | Keys.V))
            {
                if (PasteRequested != null) PasteRequested();
                return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        static bool InlineTextKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (code == Keys.Left || code == Keys.Right || code == Keys.Up || code == Keys.Down ||
                code == Keys.Home || code == Keys.End || code == Keys.Back || code == Keys.Delete) return true;
            return (keyData & Keys.Control) != 0 && (code == Keys.A || code == Keys.C || code == Keys.X ||
                code == Keys.V || code == Keys.Z || code == Keys.Y);
        }

        protected override bool ProcessKeyPreview(ref Message message)
        {
            // This overlay is not DataGridView's built-in EditingControl. Its native
            // caret, selection and deletion keys must reach EDIT before grid navigation.
            if (_inRow >= 0 && _inline != null && _inline.ContainsFocus) return false;
            return base.ProcessKeyPreview(ref message);
        }

        /// <summary>右键时鼠标下的行号（-1 = 表头/空白），右键菜单用它决定作用行。</summary>
        public int ContextRow = -1;

        protected override void OnCellMouseDown(DataGridViewCellMouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { ContextRow = e.RowIndex; ContextCol = e.ColumnIndex; }

            // 右键点在选区外：先把这一格选上，右键菜单的“复制”才有对象
            if (e.Button == MouseButtons.Right && e.RowIndex >= 0 && e.ColumnIndex >= 0)
            {
                bool inSel = false;
                foreach (DataGridViewCell c in SelectedCells)
                    if (c.RowIndex == e.RowIndex) { inSel = true; break; }
                if (!inSel)
                {
                    try { CurrentCell = Rows[e.RowIndex].Cells[e.ColumnIndex]; }
                    catch { }
                }
            }
            base.OnCellMouseDown(e);
        }

        bool OnGrip(MouseEventArgs e, out int rowIndex)
        {
            rowIndex = -1;
            DataGridView.HitTestInfo hit = HitTest(e.X, e.Y);
            if (hit.Type == DataGridViewHitTestType.Cell && hit.ColumnIndex == 0 && hit.RowIndex >= 0)
            {
                rowIndex = hit.RowIndex;
                return true;
            }
            return false;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            // 多选时：点 SV 表头里的数值区 → 聚焦输入框
            if (e.Button == MouseButtons.Left && BatchMode && _batchBox != null &&
                _batchValueRect.Contains(e.Location))
            {
                _batchBox.Focus();
                _batchBox.SelectAll();
                return;
            }

            // 多选时：SV 表头里的批量拖动条
            if (e.Button == MouseButtons.Left && BatchMode && _batchBar.Contains(e.Location))
            {
                _batchDrag = true;
                Capture = true;
                ApplyBatchX(e.X);
                return;
            }

            if (_inline != null && _inRow >= 0) CommitInline();   // 点别处 = 确定

            // Ctrl / Shift 点格子 = 整行多选（不进拖动手柄 / 范围条那一套）
            if (e.Button == MouseButtons.Left &&
                (Control.ModifierKeys & (Keys.Control | Keys.Shift)) != 0)
            {
                DataGridView.HitTestInfo mh = HitTest(e.X, e.Y);
                if (mh.Type == DataGridViewHitTestType.Cell && mh.RowIndex >= 0 && mh.ColumnIndex >= 0)
                {
                    SelectRowForClick(mh.RowIndex, (Control.ModifierKeys & Keys.Shift) != 0);
                    return;
                }
            }

            if (e.Button == MouseButtons.Left)
            {
                Rectangle[] ins = InsertRects();
                for (int i = 0; i < ins.Length; i++)
                {
                    Rectangle r = ins[i];
                    r.Inflate(Ui.S(3), Ui.S(3));
                    if (!r.Contains(e.Location)) continue;
                    if (InsertRequested != null) InsertRequested(i);
                    return;
                }

                DataGridView.HitTestInfo del = HitTest(e.X, e.Y);
                if (del.Type == DataGridViewHitTestType.Cell && del.ColumnIndex == 3 && del.RowIndex >= 0 &&
                    !IsAuto(Rows[del.RowIndex]) && !IsSlotRow(del.RowIndex))
                {
                    if (DeleteRequested != null) DeleteRequested(del.RowIndex);
                    return;
                }
            }

            if (e.Button == MouseButtons.Left)
            {
                int r;
                if (OnGrip(e, out r))
                {
                    // 按住把手：完全自己处理，不交给基类（否则会触发框选/编辑）
                    _dragRow = r;
                    _ghostActive = false;
                    _dragging = false;
                    _phRow = -1;
                    _ghostY = e.Y;
                    Capture = true;
                    Cursor = Cursors.SizeAll;
                    Focus();
                    return;
                }

                if (e.Button == MouseButtons.Left)
                {
                    DataGridView.HitTestInfo hit = HitTest(e.X, e.Y);
                    if (hit.Type == DataGridViewHitTestType.Cell && hit.RowIndex >= 0 &&
                        (hit.ColumnIndex == 1 || hit.ColumnIndex == 2) &&
                        !Rows[hit.RowIndex].Cells[hit.ColumnIndex].ReadOnly)
                    {
                        bool wasCurrent = CurrentCell != null &&
                                          CurrentCell.RowIndex == hit.RowIndex &&
                                          CurrentCell.ColumnIndex == hit.ColumnIndex;

                        CurrentCell = Rows[hit.RowIndex].Cells[hit.ColumnIndex];

                        // 第一次点：只选中，让“数字 + 范围条”显示出来
                        if (!wasCurrent) return;

                        Rectangle cb = CellRect(hit.ColumnIndex, hit.RowIndex);
                        Rectangle value, bar;
                        SliderRects(cb, out value, out bar);

                        if (e.X >= bar.Left)
                        {
                            // 再点可见轨道区：拖动（这一列没有范围条时改为进入输入）
                            if (!IsSliderCol(hit.ColumnIndex))
                            {
                                OpenInline(hit.RowIndex, hit.ColumnIndex);
                                return;
                            }
                            _slRow = hit.RowIndex;
                            _slCol = hit.ColumnIndex;
                            _sliderRecorded = false;
                            _slDown = true;
                            _slMoving = false;
                            _slStartX = e.X;
                            _slWasBlank = !HasVal(ParseVal(Rows[hit.RowIndex].Cells[hit.ColumnIndex].Value));
                            Capture = true;
                            return;
                        }

                        // 再点数值区：进入输入（范围条保持显示）
                        OpenInline(hit.RowIndex, hit.ColumnIndex);
                        return;
                    }
                }
            }
            base.OnMouseDown(e);
        }

        public void UpdateDragDemo()
        {
            if (_phRow < 0 || _phRow + 1 >= Rows.Count) return;
            Rectangle r = CellRect(0, _phRow + 1);
            UpdateDrag(r.Top + Math.Max(1, r.Height / 4));
        }

        public void BeginDragDemo(int row)
        {
            if (row < 0 || row >= Rows.Count) return;
            Rectangle r = CellRect(0, row);
            int y = r.Top + r.Height / 2;
            _dragRow = row;
            BeginDrag(y);
            _ghostY = y;
            Invalidate();
        }

        void BeginDrag(int y)
        {
            _recordRowMove = PrepareRowMove == null ? null : PrepareRowMove();
            _ghostActive = true;
            DataGridViewRow row = Rows[_dragRow];
            _ghostAuto = IsAuto(row);
            _ghostH = row.Height;                 // 固定住：动画期间行高会变，卡片不能跟着变
            _ghostText = new string[]
            {
                Convert.ToString(row.Cells[1].Value, CultureInfo.InvariantCulture),
                Convert.ToString(row.Cells[2].Value, CultureInfo.InvariantCulture),
            };

            _dragVals = new object[3];
            for (int i = 0; i < 3; i++) _dragVals[i] = row.Cells[i].Value;
            _dragTag = row.Tag as string;

            _ghostY = y;

            ClearSelection();
            try { CurrentCell = null; } catch { }

            // 把原行抽走，原位留一个空槽
            int at = _dragRow;
            Rows.RemoveAt(at);
            Rows.Insert(at);
            _phRow = at;
            StylePlaceholder(at);
            _dragging = true;
        }

        void StylePlaceholder(int index)
        {
            if (index < 0 || index >= Rows.Count) return;
            DataGridViewRow row = Rows[index];
            row.ReadOnly = true;
            row.DefaultCellStyle.BackColor = Ui.PanelBg;
            row.DefaultCellStyle.SelectionBackColor = Ui.PanelBg;
        }

        int FirstShown()
        {
            for (int i = 0; i < Rows.Count; i++)
                if (GetRowDisplayRectangle(i, false).Height > 0) return i;
            return -1;
        }

        int LastShown()
        {
            for (int i = Rows.Count - 1; i >= 0; i--)
                if (GetRowDisplayRectangle(i, false).Height > 0) return i;
            return -1;
        }

        /// <summary>
        /// 拖动时的自动滚动：
        /// · 上边界 = 表头与内容的分界线，下边界 = 表格底边
        /// · 光标越过边界开始滚，速度 3 行/秒；越界 5 行到 6 行/秒（线性）
        /// · 按时间累积成整行后逐行滚动（FirstDisplayedScrollingRowIndex），看起来是连续的
        /// </summary>
        public void SetScrollCursor(int y)
        {
            _lastY = y;
            UpdateAutoScroll(y);
        }

        void UpdateAutoScroll(int y)
        {
            if (_scrollTimer == null)
            {
                _scrollTimer = new Timer();
                _scrollTimer.Interval = 16;
                _scrollTimer.Tick += delegate { ScrollTick(); };
            }

            int rowH = Math.Max(1, RowTemplate.Height);
            int topEdge = ColumnHeadersHeight;          // 表头下沿
            int bottomEdge = ClientSize.Height;

            double beyond = 0;
            int dir = 0;
            if (y < topEdge) { dir = -1; beyond = topEdge - y; }
            else if (y > bottomEdge) { dir = 1; beyond = y - bottomEdge; }

            if (dir == 0)
            {
                _scrollDir = 0;
                _scrollAcc = 0;
                _scrollTimer.Stop();
                return;
            }

            double rows = beyond / rowH;
            double t = Math.Min(1.0, rows / 5.0);
            _scrollRowsPerSec = 3.0 + 3.0 * t;

            if (dir != _scrollDir) { _scrollAcc = 0; _lastTickAt = Environment.TickCount; }
            _scrollDir = dir;
            if (!_scrollTimer.Enabled) _scrollTimer.Start();
        }

        void ScrollTick()
        {
            if (!_dragging || _scrollDir == 0)
            {
                _scrollDir = 0;
                _scrollAcc = 0;
                if (_scrollTimer != null) _scrollTimer.Stop();
                return;
            }

            // 注意：DataGridView 只能按整行滚动（FirstDisplayedScrollingRowIndex），
            // 所以这里按“行”累积，保证速度就是 3~6 行/秒。
            // 用真实时间差累积，避免定时器抖动让实际速度偏慢。
            long now = Environment.TickCount;
            double dt = (now - _lastTickAt) / 1000.0;
            _lastTickAt = now;
            if (dt <= 0 || dt > 0.5) dt = _scrollTimer.Interval / 1000.0;

            _scrollAcc += _scrollRowsPerSec * dt;
            if (_scrollAcc < 1.0) return;

            bool moved = false;
            while (_scrollAcc >= 1.0)
            {
                _scrollAcc -= 1.0;
                if (!ScrollOneRow(_scrollDir)) { moved = false; break; }
                moved = true;
            }
            if (!moved)
            {
                _scrollDir = 0;
                _scrollAcc = 0;
                _scrollTimer.Stop();
                return;
            }

            UpdateDrag(_lastY);
            Invalidate();
        }

        bool ScrollOneRow(int dir)
        {
            int first = -1;
            try { first = FirstDisplayedScrollingRowIndex; }
            catch { }
            if (first < 0) first = FirstShown();
            if (first < 0) return false;

            int target = dir > 0 ? first + 1 : first - 1;
            if (target < 0 || target >= Rows.Count) return false;
            try
            {
                if (FirstDisplayedScrollingRowIndex == target) return false;
                FirstDisplayedScrollingRowIndex = target;
                return true;
            }
            catch { return false; }
        }

        void UpdateDrag(int y)
        {
            if (_rowAnimOn) return;   // 让位动画进行中，先别重算（结束后会带着最新光标再判一次）

            int first = FirstShown();
            int last = LastShown();
            if (first < 0 || last < 0) return;

            // 光标越过相邻那一行的“边”，就说明浮动行已经盖过它一半 → 让位。
            // 但只在显示出来的行之间跳：跑到可视区外就贴住首/末行，剩下的靠自动滚动。
            int q = _phRow;
            int steps = 0;
            int probe = q;

            while (probe + 1 < Rows.Count && probe + 1 <= last &&
                   y > GetRowDisplayRectangle(probe + 1, false).Top)
            {
                probe++;
                steps++;
            }
            if (steps == 0)
            {
                probe = q;
                while (probe - 1 >= 0 && probe - 1 >= first &&
                       y < GetRowDisplayRectangle(probe - 1, false).Bottom)
                {
                    probe--;
                    steps--;
                }
            }

            if (steps == 0) return;

            StartMoveAnim(probe);      // 一步、多步共用同一种动画：中间的行一起让位
        }

        // ---------------- 让位动画（0.1s） ----------------
        /// <summary>
        /// 把空槽从当前位置 q 挪到 p。做法：在 p 的目标位置插入一个新的空槽（3px），
        /// 同时把旧空槽从整行高塌到 3px、新空槽涨回整行高——两者高度之和恒等于一整行，
        /// 所以夹在中间的行会随旧槽塌缩“一起”上移/下移，不会一格一格地跳。
        /// 动画结束后删掉旧槽，新槽正好落在 p。
        /// </summary>
        void StartMoveAnim(int p)
        {
            if (_rowAnimOn) FinishRowAnim();          // 保险：正常流程不会走到
            int q = _phRow;
            if (q < 0 || q >= Rows.Count) return;
            if (p < 0) p = 0;
            if (p >= Rows.Count) p = Rows.Count - 1;
            if (p == q) return;

            int h = Rows[q].Height;
            int x = p > q ? p + 1 : p;                 // 新槽插在哪
            if (x < 0) x = 0;
            if (x > Rows.Count) x = Rows.Count;

            Rows.Insert(x);
            Rows[x].Height = 3;
            Rows[x].ReadOnly = true;
            StylePlaceholder(x);

            if (x <= q) q++;                           // 插在旧槽之前，旧槽索引后移

            Rows[q].Height = Math.Max(3, h - 3);       // 总量先补齐，避免第一帧跳 3px

            _animCollapse = q;
            _phRow = q;                                // 动画期间“当前空槽”= 正在塌缩的那个
            _animGrow = x;
            _animH = h;
            _animStart = DateTime.Now;
            _rowAnimOn = true;
            if (!_rowAnim.Enabled) _rowAnim.Start();
        }

        void RowAnimTick()
        {
            if (!_rowAnimOn)
            {
                _rowAnim.Stop();
                return;
            }

            double t = (DateTime.Now - _animStart).TotalMilliseconds / 100.0;
            if (t >= 1.0)
            {
                FinishRowAnim();
                if (_dragging) UpdateDrag(_lastY);
                return;
            }

            double e = 1 - (1 - t) * (1 - t);          // ease-out
            int a = 3 + (int)Math.Round((_animH - 6) * (1 - e));   // 塌缩：h-3 → 3
            if (a < 3) a = 3;
            int b = _animH - a;                        // 张开：3 → h-3（两者相加恒为 h）
            if (b < 3) b = 3;

            if (_animCollapse < Rows.Count) Rows[_animCollapse].Height = a;
            if (_animGrow < Rows.Count) Rows[_animGrow].Height = b;
        }

        void FinishRowAnim()
        {
            if (!_rowAnimOn) return;
            _rowAnimOn = false;
            _rowAnim.Stop();

            int collapse = _animCollapse;
            int grow = _animGrow;

            if (collapse >= 0 && collapse < Rows.Count) Rows.RemoveAt(collapse);
            if (grow > collapse) grow--;

            if (grow >= 0 && grow < Rows.Count)
            {
                Rows[grow].Height = _animH;
                _phRow = grow;
                StylePlaceholder(grow);
            }
            Invalidate();
        }

        void EndDrag()
        {
            FinishRowAnim();
            _scrollDir = 0;
            if (_scrollTimer != null) _scrollTimer.Stop();
            if (!_dragging)
            {
                _dragVals = null;
                return;
            }

            if (_phRow >= 0 && _phRow < Rows.Count)
            {
                DataGridViewRow row = Rows[_phRow];
                row.DefaultCellStyle = new DataGridViewCellStyle();
                row.ReadOnly = false;
                for (int i = 0; i < 3 && i < row.Cells.Count; i++) row.Cells[i].Value = _dragVals[i];
                row.Tag = _dragTag;
                if (_dragTag == AutoTag) ApplyAutoStyle(row);
                if (_phRow != _dragRow && _recordRowMove != null) _recordRowMove();
                _recordRowMove = null;
                // 放下后不要自动选中任何格：否则会立刻弹出那一格的范围条
                ClearSelection();
                CurrentCell = null;
            }

            _dragging = false;
            _phRow = -1;
            _dragVals = null;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (_batchDrag)
            {
                ApplyBatchX(e.X);
                return;
            }

            if (_slDown)
            {
                if (e.Button == MouseButtons.Left)
                {
                    if (!_slMoving && Math.Abs(e.X - _slStartX) >= 2) _slMoving = true;
                    if (_slMoving) ApplySliderX(e.X);
                }
                return;
            }

            if (_dragRow < 0)
            {
                int ins = -1;
                Rectangle[] irs = InsertRects();
                for (int i = 0; i < irs.Length; i++)
                {
                    Rectangle r = irs[i];
                    r.Inflate(Ui.S(3), Ui.S(3));
                    if (r.Contains(e.Location)) { ins = i; break; }
                }
                if (ins != _hoverIns) { _hoverIns = ins; Invalidate(); }

                DataGridView.HitTestInfo hh = HitTest(e.X, e.Y);
                int del = (hh.Type == DataGridViewHitTestType.Cell && hh.ColumnIndex == 3 &&
                           hh.RowIndex >= 0 && !IsAuto(Rows[hh.RowIndex])) ? hh.RowIndex : -1;
                if (del != _hoverDel) { _hoverDel = del; Invalidate(); }
            }

            if (_dragRow >= 0)
            {
                if (e.Button == MouseButtons.Left)
                {
                    _lastY = e.Y;
                    _ghostY = e.Y;                 // 跟手：卡片直接跟着光标，不做插值
                    if (!_dragging) BeginDrag(e.Y);
                    else { UpdateDrag(e.Y); UpdateAutoScroll(e.Y); }

                    Invalidate();
                }
                return;   // 拖动过程中不让基类去扩展选择
            }

            base.OnMouseMove(e);
            int rr;
            Cursor = OnGrip(e, out rr) ? Cursors.SizeAll : Cursors.Default;
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_batchDrag)
            {
                _batchDrag = false;
                try { Capture = false; } catch { }
                if (BatchCommit != null) BatchCommit(BatchDelta);
                Invalidate();
                return;
            }

            if (_dragRow >= 0)
            {
                bool moved = _dragging;
                _ghostActive = false;
                _ghostText = null;
                Cursor = Cursors.Default;
                Capture = false;

                EndDrag();
                _dragRow = -1;
                Invalidate();

                if (moved && Reordered != null) Reordered(this, EventArgs.Empty);
                return;
            }

            if (_slDown)
            {
                bool blankClick = _slWasBlank && !_slMoving && _slRow >= 0;
                int row = _slRow, col = _slCol;
                _slDown = false;
                _slMoving = false;
                _slWasBlank = false;
                _slRow = -1;
                _slCol = -1;
                Capture = false;
                Cursor = Cursors.Default;

                // 空格子上点一下也要按位置落值
                if (blankClick && row >= 0 && col >= 0 && row < Rows.Count)
                {
                    _slRow = row;
                    _slCol = col;
                    ApplySliderX(e.X);
                    _slRow = -1;
                    _slCol = -1;
                }
                return;
            }

            base.OnMouseUp(e);
        }

        // ---------------- 单元格内数值拖动条 ----------------
        public static double ColMin(int col) { return col == 1 ? 0.0 : 0.01; }
        public static double ColMax(int col) { return col == 1 ? 1.0 : 10.0; }

        /// <summary>空值（或非数字）返回 NaN：这一行会被视为“未填写”。</summary>
        static double ParseVal(object v)
        {
            double d;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (s == null || s.Trim().Length == 0) return double.NaN;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return double.NaN;
            return d;
        }

        static bool HasVal(double v) { return !double.IsNaN(v) && !double.IsInfinity(v); }

        public static double ParseValForTest(string s) { return ParseVal(s); }

        public static bool IsBlankCell(DataGridViewRow row, int col)
        {
            if (row == null || row.IsNewRow || col >= row.Cells.Count) return true;
            return !HasVal(ParseVal(row.Cells[col].Value));
        }

        static string FmtVal(double v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        /// <summary>上限：固定舍去，保证取到的值不超过真实边界。</summary>
        public static double SnapDown4(double v)
        {
            return Math.Floor(v * 10000.0 + 1e-7) / 10000.0;
        }

        /// <summary>下限：固定进位，保证取到的值不低于真实边界。</summary>
        public static double SnapUp4(double v)
        {
            return Math.Ceiling(v * 10000.0 - 1e-7) / 10000.0;
        }

        /// <summary>
        /// 某一列在**显示顺序**里的左边界（行序列 DisplayIndex=0 排在最左，
        /// 所以不能再用“前面几列的 Index 宽度之和”来算坐标）。
        /// </summary>
        int ColumnLeft(int col)
        {
            int x = 0;
            for (int d = 0; d < Columns.Count; d++)
            {
                int ci = -1;
                foreach (DataGridViewColumn c in Columns)
                    if (c.DisplayIndex == d) { ci = c.Index; break; }
                if (ci < 0) continue;
                if (ci == col) return x;
                x += Columns[ci].Width;
            }
            return x;
        }

        // 取格子矩形；未显示时 GetCellDisplayRectangle 会给空，退回自己算
        public Rectangle CellRect(int col, int row)
        {
            Rectangle r = GetCellDisplayRectangle(col, row, false);
            if (r.Width > 0 && r.Height > 0) return r;

            int x = ColumnLeft(col);
            int y = ColumnHeadersHeight;
            for (int i = 0; i < row && i < Rows.Count; i++) y += Rows[i].Height;
            int w = col < Columns.Count ? Columns[col].Width : 0;
            int h = row < Rows.Count ? Rows[row].Height : 0;
            return new Rectangle(x, y, w, h);
        }

        void SliderRects(Rectangle cb, out Rectangle valRect, out Rectangle barRect)
        {
            valRect = PatternTableVisuals.NumberArea(cb);
            barRect = Rectangle.FromLTRB(valRect.Right, cb.Top, cb.Right, cb.Bottom);
        }

        void TrackX(Rectangle cb, out int x0, out int x1)
        {
            Rectangle val, bar;
            SliderRects(cb, out val, out bar);
            x0 = bar.Left + Ui.S(8);
            x1 = bar.Right - Ui.S(12);
            if (x1 - x0 < Ui.S(24))
            {
                x0 = bar.Left + Ui.S(3);
                x1 = bar.Right - Ui.S(6);
            }
            if (x1 <= x0) x1 = x0 + 1;
        }

        /// <summary>
        /// 有第二补齐格时，某格取某个值时整体是否有解：
        /// 剩余长度 R 与剩余加权和 Q 要在“自动段 + 第二补齐段”之间分完，且两段长度都不能为负。
        /// </summary>
        /// <summary>
        /// 第二补齐模式下，拖动某项到候选值 v 时，解出的“第二补齐长度 / 自动段长度”是否都 &gt; <see cref="MinFillLen"/>。
        /// 支持选手动行的长度/SV、自动行的 SV、第二补齐行的 SV（后两者的长度是解出来的，不能当已知量）。
        /// </summary>
        bool FeasibleWithSecond(int row, int col, double v)
        {
            int secIdx = SecondIndex();
            int autoIdx = AutoIndex();
            if (secIdx < 0 || autoIdx < 0) return true;

            bool isAutoRow = row == autoIdx;
            bool isSecRow = row == secIdx;
            double A0 = 0, S0 = 0;
            for (int i = 0; i < Rows.Count; i++)
            {
                DataGridViewRow r = Rows[i];
                if (r.IsNewRow || IsAuto(r) || IsSlotRow(i) || i == secIdx) continue;
                // 选中的手动行用候选值，下面单独加；自动/第二补齐行不是“已知长度”
                if (i == row && !isAutoRow && !isSecRow) continue;
                double d = ParseVal(r.Cells[1].Value);
                double e = ParseVal(r.Cells[2].Value);
                if (!HasVal(d) || !HasVal(e)) continue;
                A0 += d * e;
                S0 += d;
            }

            if (!isAutoRow && !isSecRow)
            {
                double D = ParseVal(Rows[row].Cells[1].Value);
                double E = ParseVal(Rows[row].Cells[2].Value);
                if (col == 1) D = v; else E = v;
                if (!HasVal(D) || !HasVal(E)) return false;
                S0 += D;
                A0 += D * E;
            }

            double autoSv = isAutoRow && col == 2 ? v : ParseVal(Rows[autoIdx].Cells[2].Value);
            double secSv = isSecRow && col == 2 ? v : ParseVal(Rows[secIdx].Cells[2].Value);
            if (!HasVal(autoSv) || !HasVal(secSv)) return false;
            if (Math.Abs(secSv - autoSv) < 1e-12) return false;

            double R = 1 - S0;                       // 两段要分掉的剩余长度
            double Q = BaseSpeed - A0;               // 两段要分掉的剩余加权和
            if (R <= 2 * MinFillLen) return false;
            double lenSec = (Q - R * autoSv) / (secSv - autoSv);
            double lenAuto = R - lenSec;
            return lenSec > MinFillLen && lenAuto > MinFillLen;
        }

        /// <summary>把可行下界从 feasible 往 limit 方向推到最远（二分 24 次，约 1e-7 精度）。</summary>
        double TightenDown(int row, int col, double feasible, double step, double limit)
        {
            double bad = Math.Max(limit, feasible - step);
            if (!FeasibleWithSecond(row, col, bad)) { }
            else return bad;
            for (int i = 0; i < 24; i++)
            {
                double mid = (feasible + bad) * 0.5;
                if (FeasibleWithSecond(row, col, mid)) feasible = mid;
                else bad = mid;
            }
            return feasible;
        }

        /// <summary>把可行上界往上推到最远。</summary>
        double TightenUp(int row, int col, double feasible, double step, double limit)
        {
            double bad = Math.Min(limit, feasible + step);
            if (FeasibleWithSecond(row, col, bad)) return bad;
            for (int i = 0; i < 24; i++)
            {
                double mid = (feasible + bad) * 0.5;
                if (FeasibleWithSecond(row, col, mid)) feasible = mid;
                else bad = mid;
            }
            return feasible;
        }

        /// <summary>
        /// 第二补齐模式下，从当前值向两边扫出可行区间（含自动行/第二补齐行自己的 SV）。
        /// 可行性由 <see cref="FeasibleWithSecond"/> 判断，要求解出的两段长度都 &gt; MinFillLen。
        /// </summary>
        void ScanSecondRange(int row, int col, double cur, double naturalLo, double naturalHi,
                             out double lo, out double hi)
        {
            lo = cur;
            hi = cur;
            if (!FeasibleWithSecond(row, col, cur)) return;

            double step = (naturalHi - naturalLo) / 400.0;
            if (step <= 0) return;

            double l = cur, h = cur;
            for (int i = 0; i < 400 && l - step >= naturalLo - 1e-12; i++)
            {
                if (!FeasibleWithSecond(row, col, l - step)) break;
                l -= step;
            }
            for (int i = 0; i < 400 && h + step <= naturalHi + 1e-12; i++)
            {
                if (!FeasibleWithSecond(row, col, h + step)) break;
                h += step;
            }
            // 粗扫的边界偏保守，再各二分一次把边界推到 1e-6 以内
            l = TightenDown(row, col, l, step, naturalLo);
            h = TightenUp(row, col, h, step, naturalHi);
            lo = col == 1 ? SnapUp6(l) : SnapUp4(l);
            hi = col == 1 ? SnapDown6(h) : SnapDown4(h);
            // 4/6 位小数取整可能把边界推回不可行的一侧，宁可退回当前值
            if (lo > hi || !FeasibleWithSecond(row, col, lo) || !FeasibleWithSecond(row, col, hi))
            {
                lo = cur;
                hi = cur;
            }
        }

        /// <summary>
        /// 某一格的合法取值范围 = 自然范围 ∩「自动段 SV 仍落在 0.01~10」的解集。
        /// 做法：把自动段 SV 分别设成 0.01 和 10，反解这一格的两个临界值，取区间后再取交集；
        /// 有第二补齐格时改用数值扫描 + 二分圈定（要求解出的两段长度都 &gt; MinFillLen）。
        /// </summary>
        public void CellRange(int row, int col, out double lo, out double hi)
        {
            lo = ColMin(col);
            hi = ColMax(col);
            if (col != 1 && col != 2) return;
            if (col == 2 && !SliderMode) return;      // SV 自由时只有自然范围
            if (row < 0 || row >= Rows.Count) return;
            if (BaseSpeed <= 0) return;

            // 有第二补齐格时，自动段/第二补齐段的 SV 本身也是变量，用同一套扫描求区间
            int secAt = SliderMode ? SecondIndex() : -1;
            int autoAt2 = AutoIndex();
            if (secAt >= 0 && autoAt2 >= 0 && col == 2 && (row == secAt || row == autoAt2))
            {
                double cur = ParseVal(Rows[row].Cells[2].Value);
                if (!HasVal(cur)) { lo = cur; hi = cur; return; }
                double naturalLo = lo, naturalHi = hi;
                ScanSecondRange(row, 2, cur, naturalLo, naturalHi, out lo, out hi);
                return;
            }

            if (IsAuto(Rows[row]) || IsSlotRow(row)) return;

            // 有第二补齐格：两个补齐段一起分剩余量，用数值扫描圈出可行区间
            if (secAt >= 0)
            {
                if (row == secAt) return;                        // 第二补齐行本身不给范围条
                double cur = ParseVal(Rows[row].Cells[col].Value);
                double naturalLo = lo, naturalHi = hi;
                ScanSecondRange(row, col, cur, naturalLo, naturalHi, out lo, out hi);
                return;
            }

            double A = 0, S0 = 0, Dcell = 0, Ecell = 0;
            for (int i = 0; i < Rows.Count; i++)
            {
                DataGridViewRow r = Rows[i];
                if (r.IsNewRow) continue;
                if (IsAuto(r) || IsSlotRow(i)) continue;
                double d = ParseVal(r.Cells[1].Value);
                double e = ParseVal(r.Cells[2].Value);

                if (i == row)
                {
                    // 本行：长度空按 0 算（范围条照常给），SV 空则当作没有
                    Dcell = HasVal(d) ? d : 0;
                    Ecell = HasVal(e) ? e : 0;
                    continue;
                }

                // 其它行只要有一个空值，就完全不参与
                if (!HasVal(d) || !HasVal(e)) continue;

                A += d * e;
                S0 += d;
            }

            double B = BaseSpeed;

            if (col == 2)
            {
                // 解 E：Σ其他 + D·E + L·x = B，其中 L = 1-S0-D
                // E 对 x 是线性的（单调递减），所以可行集就是 [E(10), E(0.01)]
                if (Dcell <= 1e-9) return;
                double L = 1 - S0 - Dcell;
                if (L <= 1e-9) return;               // 没有自动段，不受等式约束

                double e1 = (B - A - L * SvEngine.SvLo) / Dcell;
                double e2 = (B - A - L * SvEngine.SvHi) / Dcell;

                lo = Math.Max(lo, Math.Min(e1, e2));
                hi = Math.Min(hi, Math.Max(e1, e2));

                lo = SnapUp4(lo);            // 下界往上取，保证自动段不超过 10
                hi = SnapDown4(hi);          // 上界往下取，保证自动段不低于 0.01
                if (lo > hi) { lo = ColMin(2); hi = ColMax(2); }
                return;
            }

            // 解 D：f(D) = (B - A - D·E) / (room - D) 必须落在 [0.01, 10]
            // 这是分式，不能直接取端点值——分母 (E - x) 的符号决定不等式方向
            double roomD = 1 - S0;
            if (roomD <= 1e-9) { lo = 0; hi = 0; return; }

            if (!SliderMode || Ecell <= 0)
            {
                // 不维持平均速度：SV 不再反解，长度只受“Σ长度 ≤ 1”约束
                lo = 0;
                hi = roomD;
                return;
            }

            double loD = 0, hiD = roomD;

            // 要求 f(D) >= 0.01  →  D·(E-0.01) <= B - A - 0.01·room
            double n1 = B - A - SvEngine.SvLo * roomD;
            double d1 = Ecell - SvEngine.SvLo;
            if (Math.Abs(d1) < 1e-12)
            {
                if (n1 < -1e-12) { lo = 0; hi = roomD; return; }   // 恒不成立：不加约束
            }
            else if (d1 > 0) hiD = Math.Min(hiD, n1 / d1);
            else loD = Math.Max(loD, n1 / d1);

            // 要求 f(D) <= 10   →  D·(E-10) >= B - A - 10·room
            double n2 = B - A - SvEngine.SvHi * roomD;
            double d2 = Ecell - SvEngine.SvHi;
            if (Math.Abs(d2) < 1e-12)
            {
                if (n2 > 1e-12) { lo = 0; hi = roomD; return; }
            }
            else if (d2 > 0) loD = Math.Max(loD, n2 / d2);
            else hiD = Math.Min(hiD, n2 / d2);

            loD = Math.Max(0, loD);
            hiD = Math.Min(roomD, hiD);

            if (loD > hiD) { lo = 0; hi = roomD; return; }   // 无解：退回长度可用区间

            lo = SnapUp4(loD);
            hi = SnapDown4(hiD);
            if (lo > hi) { lo = 0; hi = roomD; }
        }

        static double SnapUp6(double v) { return Math.Ceiling(v * 1e6) / 1e6; }
        static double SnapDown6(double v) { return Math.Floor(v * 1e6) / 1e6; }

        void DrawSliderCell(DataGridViewCellPaintingEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle cb = e.CellBounds;
            e.Paint(cb, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground |
                DataGridViewPaintParts.Border);

            double v = ParseVal(Rows[e.RowIndex].Cells[e.ColumnIndex].Value);
            double min, max;
            CellRange(e.RowIndex, e.ColumnIndex, out min, out max);
            if (max - min < 1e-9) max = min + 1e-9;

            double t = (v - min) / (max - min);
            if (t < 0) t = 0;
            if (t > 1) t = 1;

            Rectangle valRect, barRect;
            SliderRects(cb, out valRect, out barRect);

            bool blank = !HasVal(v);
            bool outOfRange = !blank && (v < min - 1e-9 || v > max + 1e-9);
            if (!blank)
            {
                string txt = Convert.ToString(e.FormattedValue, CultureInfo.InvariantCulture);
                PatternTableVisuals.DrawNumber(g, txt, valRect,
                    outOfRange ? Ui.Warn : e.CellStyle.SelectionForeColor);
            }

            int x0, x1;
            TrackX(cb, out x0, out x1);
            int midY = cb.Top + cb.Height / 2;
            int th = Math.Max(3, Ui.S(4));

            int kx = x0 + (int)Math.Round((x1 - x0) * t);

            // 整条轨道都用蓝色（原来右侧未填充部分是灰的）
            using (SolidBrush tb = new SolidBrush(Ui.Accent))
                FillRound(g, tb, new Rectangle(x0, midY - th / 2, x1 - x0, th), th / 2);

            if (!blank)
            {
                int d = Math.Max(8, Ui.S(12));
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (SolidBrush kb = new SolidBrush(Ui.Text))
                    g.FillEllipse(kb, kx - d / 2, midY - d / 2, d, d);
                using (Pen kp = new Pen(Ui.Accent, Math.Max(1f, Ui.Sf(1.6f))))
                    g.DrawEllipse(kp, kx - d / 2, midY - d / 2, d, d);
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
            }
        }

        void ApplySliderX(int x)
        {
            if (_slRow < 0 || _slCol < 0) return;
            if (_slRow >= Rows.Count) return;

            Rectangle cb = CellRect(_slCol, _slRow);
            int x0, x1;
            TrackX(cb, out x0, out x1);

            double t = (double)(x - x0) / (x1 - x0);
            if (t < 0) t = 0;
            if (t > 1) t = 1;

            double lo, hi;
            CellRange(_slRow, _slCol, out lo, out hi);
            if (hi - lo < 1e-9) hi = lo + 1e-9;

            double v = lo + t * (hi - lo);
            v = Math.Round(v, _slCol == 1 ? 6 : 4);
            if (v < lo) v = lo;
            if (v > hi) v = hi;

            string formatted = _slCol == 1 ? SvEngine.NumLen(v) : FmtVal(v);
            if (formatted == Convert.ToString(Rows[_slRow].Cells[_slCol].Value, CultureInfo.InvariantCulture)) return;
            if (!_sliderRecorded && CommitStarting != null) CommitStarting();
            _sliderRecorded = true;
            Rows[_slRow].Cells[_slCol].Value = formatted;
            InvalidateCell(_slCol, _slRow);
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        protected override void OnCellDoubleClick(DataGridViewCellEventArgs e)
        {
            if (e.RowIndex >= 0 && (e.ColumnIndex == 1 || e.ColumnIndex == 2) &&
                !Rows[e.RowIndex].Cells[e.ColumnIndex].ReadOnly)
            {
                OpenInline(e.RowIndex, e.ColumnIndex);
                return;
            }
            base.OnCellDoubleClick(e);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (_inRow >= 0 && InlineTextKey(keyData)) return false;
            if (_inRow >= 0 && code == Keys.Enter)
            {
                CommitInline();
                return true;
            }
            if (_inRow >= 0 && code == Keys.Escape)
            {
                CancelInline();
                return true;
            }
            if (_inRow >= 0 && (keyData & (Keys.Control | Keys.Alt)) == 0 && code != Keys.Tab)
                return false;
            return base.ProcessDialogKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.F2 && CurrentCell != null &&
                (CurrentCell.ColumnIndex == 1 || CurrentCell.ColumnIndex == 2) &&
                !CurrentCell.ReadOnly)
            {
                OpenInline(CurrentCell.RowIndex, CurrentCell.ColumnIndex);
                e.Handled = true;
                return;
            }
            base.OnKeyDown(e);
        }

        /// <summary>DataGridView 自带的编辑控件也用统一字号；双击/F2 走的是我们的 _inline（见 OpenInline）。</summary>
        protected override void OnEditingControlShowing(DataGridViewEditingControlShowingEventArgs e)
        {
            if (e.Control != null)
            {
                e.Control.AutoSize = false;
                e.Control.Font = InputStyle.BoxFont;
            }
            base.OnEditingControlShowing(e);
        }

        protected override void OnCellBeginEdit(DataGridViewCellCancelEventArgs e)
        {
            if (_inRow >= 0 && _inline != null && _inline.Visible)
            {
                e.Cancel = true;
                return;
            }
            base.OnCellBeginEdit(e);
        }

        /// <summary>输入框提交后把越界的数字夹回范围内。</summary>
        public void ClampCell(int row, int col)
        {
            if (row < 0 || row >= Rows.Count) return;
            if (col != 1 && col != 2) return;

            string s = Convert.ToString(Rows[row].Cells[col].Value, CultureInfo.InvariantCulture);
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return;

            double lo, hi;
            CellRange(row, col, out lo, out hi);
            if (hi < lo) { double tmp = lo; lo = hi; hi = tmp; }

            bool changed = false;
            if (v < lo) { v = lo; changed = true; }
            if (v > hi) { v = hi; changed = true; }

            if (changed) Rows[row].Cells[col].Value = FmtVal(v);
        }

        // ---------------- 格内输入框 ----------------
        public void OpenInline(int row, int col)
        {
            if (row < 0 || row >= Rows.Count) return;
            if (col != 1 && col != 2) return;

            if (_inline == null)
            {
                _inline = InlineEditor.Create(CommitInline, CancelInline);
                _inline.LostFocus += delegate
                {
                    // Numeric IME is disabled by InlineEditor. Commit before the next
                    // control's Click, without stealing focus or leaving a stale callback.
                    if (_inRow >= 0) CommitInline();
                };
                Controls.Add(_inline);
            }

            Rectangle cb = CellRect(col, row);
            Rectangle value, bar;
            SliderRects(cb, out value, out bar);

            if (_inline.Font != InputStyle.BoxFont) _inline.Font = InputStyle.BoxFont;
            _inline.BorderStyle = BorderStyle.None;
            _inline.BackColor = Rows[row].Cells[col].InheritedStyle.SelectionBackColor;
            _inline.ForeColor = Rows[row].Cells[col].InheritedStyle.SelectionForeColor;
            _inline.Bounds = PatternTableVisuals.EditorBounds(value);

            _inRow = row;
            _inCol = col;
            _inline.Text = Convert.ToString(Rows[row].Cells[col].Value, CultureInfo.InvariantCulture);
            _inlineOriginalText = _inline.Text;
            _inline.Visible = true;
            _inline.BringToFront();
            _inline.Focus();
            _inline.SelectAll();
        }

        public void CommitInline()
        {
            // 没有正在编辑的格子就直接返回：不要因此多拍一次撤销快照
            if (_inline == null || _inRow < 0) return;

            int r = _inRow, c = _inCol;
            string txt = _inline.Text;
            string original = _inlineOriginalText;
            _inRow = -1;
            _inCol = -1;
            _inline.Visible = false;

            if (r < 0 || r >= Rows.Count || (c != 1 && c != 2)) return;
            // Merely visiting a cell must not quantize its stored value or create undo.
            if (string.Equals(txt, original, StringComparison.Ordinal)) return;

            double v;
            if (!double.TryParse(txt.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) || !HasVal(v)) return;

            double lo, hi;
            CellRange(r, c, out lo, out hi);
            if (hi < lo) { double tmp = lo; lo = hi; hi = tmp; }   // 退化区间也按 [lo,hi] 夹，和 ClampCell 一致
            if (v < lo) v = lo;
            if (v > hi) v = hi;

            string formatted = c == 1 ? SvEngine.NumLen(v) : FmtVal(v);
            if (formatted == Convert.ToString(Rows[r].Cells[c].Value, CultureInfo.InvariantCulture)) return;
            if (CommitStarting != null) CommitStarting();
            Rows[r].Cells[c].Value = formatted;
            InvalidateCell(c, r);
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        public bool IsInlineEditing { get { return _inRow >= 0; } }

        public Rectangle InlineBounds
        {
            get { return _inline == null ? Rectangle.Empty : _inline.Bounds; }
        }

        public string InlineFontSize
        {
            get { return _inline == null ? "-" : _inline.Font.Size.ToString("0.0"); }
        }

        public void CancelInline()
        {
            if (_inline == null) return;
            _inRow = -1;
            _inCol = -1;
            _inline.Visible = false;
            Invalidate();
        }

        public void MoveRow(int from, int to)
        {
            int target = (to > from) ? to - 1 : to;
            if (target == from || target < 0 || target >= Rows.Count) return;

            if (CommitStarting != null) CommitStarting();
            DataGridViewRow src = Rows[from];
            object[] vals = new object[src.Cells.Count];
            for (int i = 0; i < vals.Length; i++) vals[i] = src.Cells[i].Value;
            object tag = src.Tag;

            Rows.RemoveAt(from);
            if (target > Rows.Count) target = Rows.Count;
            Rows.Insert(target);

            DataGridViewRow dst = Rows[target];
            for (int i = 0; i < vals.Length; i++) dst.Cells[i].Value = vals[i];
            dst.Tag = tag;
            if (IsAuto(dst)) ApplyAutoStyle(dst);

            CurrentCell = dst.Cells[1];
        }

        public static void ApplyAutoStyle(DataGridViewRow row)
        {
            row.DefaultCellStyle.BackColor = Ui.AutoRowBg;
            row.DefaultCellStyle.ForeColor = Ui.Warn;
            row.DefaultCellStyle.SelectionBackColor = Ui.AutoRowSelectedBg;
            row.DefaultCellStyle.SelectionForeColor = Ui.Warn;
        }

        bool IsSlotRow(int index)
        {
            if (!_dragging) return false;
            if (index == _phRow) return true;
            if (_rowAnimOn && (index == _animCollapse || index == _animGrow)) return true;
            return false;
        }

        Rectangle[] InsertRects()
        {
            if (Columns.Count < 5) return new Rectangle[0];
            int x0 = ColumnLeft(4);          // “+”列在显示顺序的最后
            int w = Math.Max(12, Ui.S(18));
            // 右框线夹在删除键和按钮中间：圆心从列首再让 1px，圆左边贴着框线
            int cx = x0 + w / 2 + Ui.S(1);

            int n = Rows.Count;
            int count = 0;
            for (int i = 0; i < n; i++) if (!Rows[i].IsNewRow) count++;
            Rectangle[] rs = new Rectangle[count + 1];
            int k = 0;
            int y = ColumnHeadersHeight;
            for (int i = 0; i < n; i++)
            {
                if (Rows[i].IsNewRow) continue;
                rs[k++] = new Rectangle(cx - w / 2, y - w / 2, w, w);
                y += Rows[i].Height;
            }
            rs[k] = new Rectangle(cx - w / 2, y - w / 2, w, w);
            return rs;
        }

        /// <summary>
        /// 最右一列（“+ 添加行”）整列刷成底色、不画任何格线；再补一条表格右框线
        /// （位置夹在删除键和 + 按钮中间：表头段用表头的深色，表体段用普通格线色）。
        /// 最后在 OnPaint 末尾画，避免被单元格自己的裁剪挡住。
        /// </summary>
        void FillAddStrip(Graphics g)
        {
            if (Columns.Count <= 4) return;
            int x = ColumnLeft(4);
            if (x <= 0 || x >= ClientSize.Width) return;

            // “+” 列和它右边的空白：只刷底色，不画格线
            Rectangle r = new Rectangle(x, 0, Columns[4].Width + 8, ClientSize.Height);
            r = Rectangle.Intersect(r, ClientRectangle);
            if (r.Width <= 0 || r.Height <= 0) return;
            using (SolidBrush b = new SolidBrush(BackgroundColor))
                g.FillRectangle(b, r);

            // 表格右框线：到最后一行为止（和左边框一样不长到空白区里）
            int hh = Math.Min(ColumnHeadersHeight, ClientSize.Height);
            int bottom = ColumnHeadersHeight;
            for (int i = 0; i < Rows.Count; i++) bottom += Rows[i].Height;
            if (bottom > ClientSize.Height) bottom = ClientSize.Height;
            if (bottom <= 0) return;

            if (hh > 0)
                using (SolidBrush hb = new SolidBrush(Ui.Border))   // 表头框线更深
                    g.FillRectangle(hb, x, 0, 1, hh);
            if (bottom > hh)
                using (SolidBrush bb = new SolidBrush(GridColor))
                    g.FillRectangle(bb, x, hh, 1, bottom - hh);
        }

        /// <summary>
        /// 「行序」表头和它右边把手列的表头合成一整块（DataGridView 没有真正的表头合并，
        /// 在 base.OnPaint 之后整块盖上去，顺带擦掉两格之间那条竖线）。
        /// </summary>
        void DrawMergedOrdHeader(Graphics g)
        {
            if (Columns.Count <= OrdColumn) return;

            Rectangle a = GetCellDisplayRectangle(OrdColumn, -1, false);
            Rectangle b = GetCellDisplayRectangle(0, -1, false);
            Rectangle r;
            if (a.Width > 0 && a.Height > 0 && b.Width > 0 && b.Height > 0)
                r = Rectangle.Union(a, b);
            else
                r = new Rectangle(0, 0, Columns[OrdColumn].Width + Columns[0].Width, ColumnHeadersHeight);

            r = Rectangle.Intersect(r, ClientRectangle);
            if (r.Width <= 1 || r.Height <= 1) return;

            PatternTableVisuals.DrawHeader(g, r, L.T("行序", "Row"));
        }

        // ------------------------------------------------------------------
        // 「SV 值」表头与右边删除列表头合并；多选时整块换成批量控件（小标签 + 输入框 + 拖动条）
        // ------------------------------------------------------------------
        public void SetBatchMode(bool on)
        {
            if (BatchMode == on)
            {
                if (on) UpdateBatchBoxText();
                return;
            }
            BatchMode = on;
            if (!on)
            {
                _batchDrag = false;
                BatchDelta = 0;
                if (_batchBox != null) { _batchBox.Visible = false; _batchBox.Text = ""; }
            }
            else
            {
                if (_batchBox == null)
                {
                    _batchBox = InlineEditor.Create(CommitBatchBox, UpdateBatchBoxText);
                    _batchBox.ForeColor = Ui.Text;
                    _batchBox.BackColor = Ui.FieldBg;
                    _batchBox.Leave += delegate { UpdateBatchBoxText(); };
                    Controls.Add(_batchBox);
                }
                _batchBox.Visible = true;
                UpdateBatchBoxText();
            }
            _batchLayoutDirty = true;
            LayoutMergedSvHeader();
            Invalidate();
        }

        /// <summary>批量增量的允许范围（主窗体按选中行 + 自动行算好后给）。</summary>
        public void SetBatchRange(double lo, double hi)
        {
            if (hi <= lo) hi = lo + 1e-6;
            BatchLo = lo;
            BatchHi = hi;
            if (BatchDelta < lo) BatchDelta = lo;
            if (BatchDelta > hi) BatchDelta = hi;
            _batchLayoutDirty = true;
            LayoutMergedSvHeader();
            Invalidate();
        }

        /// <summary>外部（折线图拖动）同步过来的预览量：只更新显示，不提交。</summary>
        public void SetBatchDelta(double d)
        {
            if (d < BatchLo) d = BatchLo;
            if (d > BatchHi) d = BatchHi;
            BatchDelta = d;
            UpdateBatchBoxText();
            Invalidate();
        }

        void UpdateBatchBoxText()
        {
            if (_batchBox == null) return;
            _batchBox.Text = BatchDelta.ToString("0.0000", CultureInfo.InvariantCulture);
        }

        void CommitBatchBox()
        {
            string s = (_batchBox.Text ?? "").Replace("−", "-").Trim();
            if (s.StartsWith("+")) s = s.Substring(1);
            double v;
            if (!double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v))
            {
                UpdateBatchBoxText();
                return;
            }
            if (v < BatchLo) v = BatchLo;
            if (v > BatchHi) v = BatchHi;
            BatchDelta = Math.Round(v, 4, MidpointRounding.AwayFromZero);
            UpdateBatchBoxText();
            Invalidate();
            if (BatchCommit != null) BatchCommit(BatchDelta);
        }

        // 表头滑条：x → 增量（夹在 BatchLo..BatchHi），只预览不提交
        void ApplyBatchX(int x)
        {
            if (_batchBar.Width <= 0) return;
            double t = (double)(x - _batchBar.Left) / _batchBar.Width;
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            double v = BatchLo + t * (BatchHi - BatchLo);
            v = Math.Round(v, 4, MidpointRounding.AwayFromZero);
            if (v < BatchLo) v = BatchLo;
            if (v > BatchHi) v = BatchHi;
            BatchDelta = v;
            UpdateBatchBoxText();
            Invalidate();
            if (BatchPreview != null) BatchPreview(v);
        }

        /// <summary>画合并后的 SV 表头；批量控件的几何由 <see cref="LayoutMergedSvHeader"/> 负责。</summary>
        void DrawMergedSvHeader(Graphics g)
        {
            if (_batchLayoutDirty) LayoutMergedSvHeader();
            Rectangle r = _batchUnion;
            if (r.Width <= 1 || r.Height <= 1) return;

            PatternTableVisuals.DrawHeader(g, r, BatchMode ? "" : L.T("SV 值", "SV"));

            // 平时就是原来的“SV 值”表头；多选时整块换成批量控件（只留一个小“SV”标签）
            if (!BatchMode)
            {
                return;
            }

            int labelW = Math.Max(Ui.S(24), r.Width / BatchLabelDiv);
            TextRenderer.DrawText(g, "SV", InputStyle.BoxFont,
                new Rectangle(r.Left, r.Top, labelW, r.Height), Ui.Text,
                PatternTableVisuals.CenteredText);

            if (_batchBar.Width <= 0) return;

            // 蓝色轨道 + 白色圆钮（和单元格里的 SV 拖动条同一套画法）
            int midY = _batchBar.Top + _batchBar.Height / 2;
            int th = BatchTrackH;
            double t = BatchHi > BatchLo ? (BatchDelta - BatchLo) / (BatchHi - BatchLo) : 0.5;
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            int kx = _batchBar.Left + (int)Math.Round(_batchBar.Width * t);
            if (kx < _batchBar.Left + BatchKnobD / 2) kx = _batchBar.Left + BatchKnobD / 2;
            if (kx > _batchBar.Right - BatchKnobD / 2) kx = _batchBar.Right - BatchKnobD / 2;

            using (SolidBrush tb = new SolidBrush(Ui.Accent))
                FillRound(g, tb, new Rectangle(_batchBar.Left, midY - th / 2, _batchBar.Width, th), th / 2);

            int d = BatchKnobD;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (SolidBrush kb = new SolidBrush(Ui.Text))
                g.FillEllipse(kb, kx - d / 2, midY - d / 2, d, d);
            using (Pen kp = new Pen(Ui.Accent, 1.4f))
                g.DrawEllipse(kp, kx - d / 2, midY - d / 2, d, d);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }

        /// <summary>SV+删除列的表头并集（显示坐标，已和客户区相交；没有就返回空）。</summary>
        Rectangle MergedSvHeaderRect()
        {
            if (Columns.Count <= 3) return Rectangle.Empty;
            Rectangle a = GetCellDisplayRectangle(2, -1, false);
            Rectangle b = GetCellDisplayRectangle(3, -1, false);
            Rectangle r;
            if (a.Width > 0 && a.Height > 0 && b.Width > 0 && b.Height > 0)
                r = Rectangle.Union(a, b);
            else
                r = new Rectangle(ColumnLeft(2), 0, Columns[2].Width + Columns[3].Width, ColumnHeadersHeight);
            r = Rectangle.Intersect(r, ClientRectangle);
            return r.Width > 1 && r.Height > 1 ? r : Rectangle.Empty;
        }

        /// <summary>
        /// 计算批量控件的几何：`_batchUnion`（合并表头）、`_batchValueRect`（数值区）、`_batchBar`（轨道），
        /// 并摆好 `_batchBox`。由 Resize/Scroll/列宽变化/SetBatchMode 调用；paint 只在脏标记为真时兜底调一次。
        /// 这样点击区域和输入框位置不再依赖“至少画过一次”。
        /// </summary>
        void LayoutMergedSvHeader()
        {
            _batchLayoutDirty = false;
            _batchUnion = MergedSvHeaderRect();
            _batchBar = Rectangle.Empty;
            _batchValueRect = Rectangle.Empty;
            if (_batchUnion.Width <= 1 || _batchUnion.Height <= 1 || !BatchMode)
            {
                if (_batchBox != null) _batchBox.Visible = false;
                return;
            }

            Rectangle r = _batchUnion;
            int labelW = Math.Max(Ui.S(24), r.Width / BatchLabelDiv);
            int innerLeft = r.Left + labelW;
            int innerW = r.Right - innerLeft - 4;
            if (innerW < BatchMinInner)
            {
                if (_batchBox != null) _batchBox.Visible = false;
                return;
            }

            int valW = Math.Max(52, innerW * BatchValueNum / BatchValueDen);
            int boxH = Math.Min(Math.Max(16, r.Height - 2), InputStyle.BoxHeight);
            int boxY = r.Top + (r.Height - boxH) / 2;
            _batchValueRect = new Rectangle(innerLeft, r.Top, valW + 2, r.Height);
            if (_batchBox != null)
            {
                _batchBox.Bounds = new Rectangle(innerLeft + 1, boxY, valW, boxH);
                _batchBox.Visible = true;
                // DPI 可能变了：每次布局都跟当前 InputStyle 对齐（只比字号，避免无谓重设）
                if (Math.Abs(_batchBox.Font.SizeInPoints - InputStyle.BoxFont.SizeInPoints) > 0.01f)
                    _batchBox.Font = InputStyle.BoxFont;
            }

            int bx0 = innerLeft + valW + BatchBarGap;
            int bx1 = r.Right - BatchBarRight;
            if (bx1 > bx0 + BatchBarMin) _batchBar = new Rectangle(bx0, r.Top, bx1 - bx0, r.Height);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            FitTimeColumn();
            _batchLayoutDirty = true;
            LayoutMergedSvHeader();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            FitTimeColumn();
        }

        internal int PreferredTimeColumnWidth
        {
            get
            {
                int measured = TextRenderer.MeasureText("0.000000", InputStyle.BoxFont,
                    new Size(int.MaxValue, int.MaxValue), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine).Width;
                return Math.Max(Ui.S(56), measured + Ui.S(8));
            }
        }

        void FitTimeColumn()
        {
            if (_fittingTimeColumn || !IsHandleCreated || Columns.Count <= TimeColumn) return;
            _fittingTimeColumn = true;
            try
            {
                int wanted = PreferredTimeColumnWidth;
                int other = 2;
                foreach (DataGridViewColumn column in Columns)
                    if (column.Visible && column.Index != TimeColumn) other += column.Width;
                if (VerticalScrollBar.Visible) other += SystemInformation.VerticalScrollBarWidth;
                int width = Math.Min(wanted, Math.Max(Ui.S(24), ClientSize.Width - other));
                if (Columns[TimeColumn].Width != width) Columns[TimeColumn].Width = width;
            }
            finally { _fittingTimeColumn = false; }
        }

        protected override void OnScroll(ScrollEventArgs e)
        {
            base.OnScroll(e);
            _batchLayoutDirty = true;
            LayoutMergedSvHeader();
        }

        protected override void OnColumnWidthChanged(DataGridViewColumnEventArgs e)
        {
            base.OnColumnWidthChanged(e);
            _batchLayoutDirty = true;
            LayoutMergedSvHeader();
        }

        void DrawInsertButtons(Graphics g)
        {
            Rectangle[] rs = InsertRects();
            for (int i = 0; i < rs.Length; i++)
            {
                bool hot = i == _hoverIns;
                Rectangle r = rs[i];
                if (r.Bottom < ColumnHeadersHeight || r.Top > Height) continue;

                using (SolidBrush b = new SolidBrush(hot ? Ui.Accent : Ui.ButtonBg))
                    g.FillEllipse(b, r);
                using (Pen p = new Pen(hot ? Ui.Accent : Ui.Border))
                    g.DrawEllipse(p, r);

                int k = Math.Max(3, r.Width / 4);
                using (Pen p = new Pen(hot ? Ui.Accent : Ui.Subtle, Math.Max(1.4f, Ui.Sf(1.6f))))
                {
                    g.DrawLine(p, r.Left + r.Width / 2 - k, r.Top + r.Height / 2, r.Left + r.Width / 2 + k, r.Top + r.Height / 2);
                    g.DrawLine(p, r.Left + r.Width / 2, r.Top + r.Height / 2 - k, r.Left + r.Width / 2, r.Top + r.Height / 2 + k);
                }
            }
        }

        protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e)
        {
            if (e.RowIndex < 0 && e.ColumnIndex >= 0)
            {
                bool mergedOrdinal = Columns.Count > OrdColumn &&
                    (e.ColumnIndex == OrdColumn || e.ColumnIndex == 0);
                bool mergedSv = Columns.Count > 3 && (e.ColumnIndex == 2 || e.ColumnIndex == 3);
                if (!mergedOrdinal && !mergedSv && e.ColumnIndex != 4)
                    PatternTableVisuals.DrawHeader(e.Graphics,
                        GetCellDisplayRectangle(e.ColumnIndex, -1, false), Columns[e.ColumnIndex].HeaderText);
                e.Handled = true;
                return;
            }

            // 添加列格线全部去掉，最后由 FillAddStrip 统一刷底色，只留 + 按钮。
            if (e.RowIndex >= 0 && e.ColumnIndex == 4)
            {
                e.Handled = true;
                return;
            }

            // 行序列：最左边那一列，只画“当前第几行”，值不进单元格（永远按位置算）
            if (e.RowIndex >= 0 && e.ColumnIndex == OrdColumn)
            {
                e.PaintBackground(e.CellBounds, true);
                if (!IsSlotRow(e.RowIndex))
                {
                    bool ordSel = (e.State & DataGridViewElementStates.Selected) != 0;
                    Color ordColor = ordSel ? Ui.Text : Ui.Subtle;
                    TextRenderer.DrawText(e.Graphics,
                        OrdinalOf(e.RowIndex).ToString(CultureInfo.InvariantCulture),
                        Ui.SmallFont, e.CellBounds, ordColor,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                        TextFormatFlags.NoPrefix);
                }
                e.Handled = true;
                return;
            }

            if (e.RowIndex >= 0 && IsSliderCol(e.ColumnIndex) && !_multiRow &&
                (e.State & DataGridViewElementStates.Selected) != 0 &&
                !Rows[e.RowIndex].Cells[e.ColumnIndex].ReadOnly)
            {
                DrawSliderCell(e);
                e.Handled = true;
                return;
            }

            if (e.RowIndex >= 0 && (e.ColumnIndex == 1 || e.ColumnIndex == 2 || e.ColumnIndex == TimeColumn))
            {
                e.Paint(e.CellBounds, DataGridViewPaintParts.Background | DataGridViewPaintParts.SelectionBackground |
                    DataGridViewPaintParts.Border);
                if (!IsSlotRow(e.RowIndex))
                {
                    bool selected = (e.State & DataGridViewElementStates.Selected) != 0;
                    Color ink = selected ? e.CellStyle.SelectionForeColor : e.CellStyle.ForeColor;
                    string text = Convert.ToString(e.FormattedValue, CultureInfo.InvariantCulture);
                    if (e.ColumnIndex == TimeColumn)
                        PatternTableVisuals.DrawTime(e.Graphics, text, e.CellBounds, ink);
                    else
                        PatternTableVisuals.DrawNumber(e.Graphics, text, PatternTableVisuals.NumberArea(e.CellBounds), ink);
                }
                e.Handled = true;
                return;
            }

            if (e.RowIndex >= 0 && e.ColumnIndex == 3)
            {
                e.PaintBackground(e.CellBounds, false);
                Graphics g = e.Graphics;
                if (!IsAuto(Rows[e.RowIndex]) && !IsSlotRow(e.RowIndex))
                {
                    bool hot = _hoverDel == e.RowIndex;
                    Rectangle r = e.CellBounds;
                    int d = Math.Max(8, Ui.S(9));
                    int cx = r.Left + r.Width / 2;
                    int cy = r.Top + r.Height / 2;
                    using (Pen p = new Pen(hot ? Ui.Danger : Ui.Subtle,
                                            Math.Max(1.6f, Ui.Sf(hot ? 2f : 1.6f))))
                    {
                        g.DrawLine(p, cx - d, cy - d, cx + d, cy + d);
                        g.DrawLine(p, cx - d, cy + d, cx + d, cy - d);
                    }
                }
                e.Handled = true;
                return;
            }

            if (e.RowIndex >= 0 && e.ColumnIndex == 0)
            {
                // 不画选中背景：拖动时 DataGridView 会把当前格自动设到第一行把手，
                // 画了选中色就会看起来“变深”
                e.PaintBackground(e.CellBounds, false);

                if (IsSlotRow(e.RowIndex))
                {
                    // 空槽没有把手：它只是占位，动画里还会被压扁/撑开
                    e.Handled = true;
                    return;
                }

                if (IsAuto(Rows[e.RowIndex]))
                {
                    TextRenderer.DrawText(e.Graphics, L.T("自动", "Auto"), Ui.SmallFont, e.CellBounds,
                        Ui.Warn,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
                else
                {
                    int cx = e.CellBounds.Left + e.CellBounds.Width / 2;
                    int cy = e.CellBounds.Top + e.CellBounds.Height / 2;
                    using (Pen p = new Pen(Ui.Subtle, Math.Max(1f, Ui.Sf(1.2f))))
                    {
                        for (int i = -1; i <= 1; i++)
                            e.Graphics.DrawLine(p, cx - Ui.S(5), cy + i * Ui.S(5),
                                                    cx + Ui.S(5), cy + i * Ui.S(5));
                    }
                }
                e.Handled = true;
                return;
            }
            base.OnCellPainting(e);
        }

        protected override void OnRowPostPaint(DataGridViewRowPostPaintEventArgs e)
        {
            base.OnRowPostPaint(e);

            if (!IsSlotRow(e.RowIndex)) return;

            // 空槽：浅色底 + 虚线边，表示“这一行会落在这里”
            int cw = 0;
            foreach (DataGridViewColumn c in Columns) cw += c.Width;
            if (cw <= 0 || cw > Width) cw = Width;
            Rectangle r = new Rectangle(0, e.RowBounds.Top, cw, e.RowBounds.Height);
            using (SolidBrush b = new SolidBrush(Ui.PanelBg))
                e.Graphics.FillRectangle(b, r);

            using (Pen p = new Pen(Color.FromArgb(150, Ui.Border)))
            {
                p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                e.Graphics.DrawRectangle(p, 1, r.Top + 1, r.Width - 3, r.Height - 3);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            DrawMergedOrdHeader(e.Graphics);
            DrawMergedSvHeader(e.Graphics);
            FillAddStrip(e.Graphics);
            DrawHeaderDividers(e.Graphics);
            DrawInsertButtons(e.Graphics);
            if (_ghostActive) DrawGhost(e.Graphics);
        }

        void DrawHeaderDividers(Graphics g)
        {
            if (Columns.Count <= TimeColumn) return;
            using (var pen = new Pen(Ui.Border))
            {
                // Use the body cells' exact right edge. Native header painting has a
                // different clip origin and can otherwise erase one boundary pixel.
                foreach (int column in new[] { 0, TimeColumn, 1 })
                {
                    Rectangle cell = GetCellDisplayRectangle(column, -1, false);
                    int x = cell.Right - 1;
                    if (cell.Width > 0 && x >= 0 && x < ClientSize.Width)
                        g.DrawLine(pen, x, 0, x, Math.Min(ColumnHeadersHeight, ClientSize.Height) - 1);
                }
            }
        }

        int GhostHeight()
        {
            int h = _ghostH;
            if (h <= 0) h = RowTemplate.Height;
            if (h <= 0) h = Ui.S(24);
            return h;
        }

        void DrawGhost(Graphics g)
        {
            if (_ghostText == null || _ghostText.Length < 2) return;

            int h = GhostHeight();

            int top = (int)Math.Round(_ghostY - h / 2.0);
            if (top < ColumnHeadersHeight) top = ColumnHeadersHeight;
            if (top > Height - h) top = Height - h;

            int gw = 0;
            foreach (DataGridViewColumn c in Columns) gw += c.Width;
            if (gw <= 0 || gw > Width) gw = Width;

            Rectangle r = new Rectangle(Ui.S(2), top, gw - Ui.S(4), h);

            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            using (SolidBrush sh = new SolidBrush(Color.FromArgb(36, 0, 0, 0)))
                FillRound(g, sh, new Rectangle(r.X + Ui.S(2), r.Y + Ui.S(4), r.Width, r.Height), Ui.S(6));

            Color body = _ghostAuto
                ? Color.FromArgb(248, Ui.AutoRowBg)
                : Color.FromArgb(250, Ui.SelectedBg);
            using (SolidBrush b = new SolidBrush(body))
                FillRound(g, b, r, Ui.S(6));
            using (Pen p = new Pen(Ui.Accent, Math.Max(1f, Ui.Sf(1.5f))))
            {
                GraphicsPath path = RoundPath(r, Ui.S(6));
                g.DrawPath(p, path);
                path.Dispose();
            }

            int gx = Ui.S(21);
            int gy = r.Y + r.Height / 2;
            using (Pen p = new Pen(Color.FromArgb(140, 150, 165), Math.Max(1f, Ui.Sf(1.2f))))
                for (int i = -1; i <= 1; i++)
                    g.DrawLine(p, gx - Ui.S(5), gy + i * Ui.S(5), gx + Ui.S(5), gy + i * Ui.S(5));

            int x1 = ColumnLeft(1);          // 长度列（显示顺序在把手后面）
            int x2 = ColumnLeft(2);          // SV 列
            Color tc = _ghostAuto ? Ui.Warn : Ui.Text;

            Rectangle rc1 = new Rectangle(x1, r.Y, Columns[1].Width, r.Height);
            Rectangle rc2 = new Rectangle(x2, r.Y, Columns[2].Width, r.Height);
            TextRenderer.DrawText(g, _ghostText[0], Ui.UiFont, rc1, tc,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);
            TextRenderer.DrawText(g, _ghostText[1], Ui.UiFont, rc2, tc,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.EndEllipsis);

            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.Default;
        }

        static GraphicsPath RoundPath(Rectangle r, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = Math.Max(2, Math.Min(radius * 2, Math.Min(r.Width, r.Height)));
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        static void FillRound(Graphics g, Brush b, Rectangle r, int radius)
        {
            using (GraphicsPath p = RoundPath(r, radius))
                g.FillPath(b, p);
        }
    }
}
