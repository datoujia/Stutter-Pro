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
    static class Ui
    {
        // T111：显式静态构造函数关闭 beforefieldinit，确保字体在 Program.Main 调用
        // SetProcessDPIAware 之后才创建；否则 175% DPI 下 GDI+ 标签/按钮按物理 DPI
        // 放大，而 TextBox/ListView 原生控件仍用 96dpi 字体句柄，出现“UI大、数字小”。
        static Ui() { }

        public static readonly Color Bg = Color.FromArgb(21, 24, 28);
        public static readonly Color CardBg = Color.FromArgb(32, 38, 43);
        public static readonly Color PanelBg = Color.FromArgb(29, 33, 38);
        public static readonly Color FieldBg = Color.FromArgb(24, 28, 32);
        public static readonly Color Border = Color.FromArgb(52, 59, 67);
        public static readonly Color Text = Color.FromArgb(220, 226, 231);
        public static readonly Color Subtle = Color.FromArgb(140, 150, 159);
        public static readonly Color DisabledText = Color.FromArgb(89, 99, 109);
        public static readonly Color Accent = Color.FromArgb(91, 212, 196);
        public static readonly Color AccentBorder = Color.FromArgb(71, 139, 130);
        public static readonly Color HoverBg = Color.FromArgb(45, 59, 62);
        public static readonly Color SelectedBg = Color.FromArgb(37, 75, 71);
        public static readonly Color ButtonBg = Color.FromArgb(34, 39, 45);
        public static readonly Color Danger = Color.FromArgb(222, 115, 124);
        public static readonly Color AutoRowBg = Color.FromArgb(68, 56, 45);
        public static readonly Color AutoRowSelectedBg = Color.FromArgb(89, 69, 47);
        public static readonly Color ErrorRowBg = Color.FromArgb(84, 47, 56);
        public static readonly Color ErrorCellBg = Color.FromArgb(65, 47, 54);
        public static readonly Color WarningCellBg = Color.FromArgb(69, 64, 43);
        public static readonly Color Warn = Color.FromArgb(221, 165, 93);
        public static readonly Color Good = Color.FromArgb(112, 201, 150);
        /// <summary>“统计标黄”用的金黄色（截断/延长时）。</summary>
        public static readonly Color Gold = Color.FromArgb(221, 165, 93);

        public static readonly Font UiFont = new Font("Microsoft YaHei UI", 9f);
        /// <summary>T111：所有表单/对话框正文统一回既有 9pt UiFont（唯一入口）。
        /// 保留 InputFont 名称作为 UiFont 别名，避免再出现两套字号；12pt 仅保留历史。</summary>
        public static readonly Font InputFont = UiFont;
        public static readonly Font SmallFont = new Font("Microsoft YaHei UI", 8.25f);
        public static readonly Font BoldFont = new Font("Microsoft YaHei UI", 8.5f, FontStyle.Bold);
        public static readonly Font MarkFont = new Font("Microsoft YaHei UI", 8.25f, FontStyle.Underline);
        public static readonly Font MarkFontBig = new Font("Microsoft YaHei UI", 9.5f, FontStyle.Underline);   // 比页签大约 15%
        public static readonly Font MonoFont = new Font("Consolas", 9f);

        public static readonly Font TinyMono = new Font("Consolas", 7.5f);

        // 字体已经由系统 DPI 放大，所以布局坐标要按同一比例放大
        public static float Scale = 1f;

        public static int S(int v)
        {
            if (Scale == 1f) return v;
            return (int)Math.Round(v * Scale);
        }

        public static float Sf(float v)
        {
            return v * Scale;
        }

        static Padding SPad(Padding p, float f)
        {
            return new Padding((int)Math.Round(p.Left * f), (int)Math.Round(p.Top * f),
                               (int)Math.Round(p.Right * f), (int)Math.Round(p.Bottom * f));
        }

        /// <summary>
        /// 把整棵控件树里的绝对坐标/尺寸/Padding/Absolute 行高列宽按 Scale 放大。
        /// 在 Ui.Apply 之前按设计像素给尺寸即可；Apply 之后再加的控件要自己用 Ui.S(...)。
        /// 字体已经由系统 DPI 放大，不要再乘字体。
        /// </summary>
        public static void Apply(Control root)
        {
            float f = Scale;
            if (Math.Abs(f - 1f) >= 0.001f) ApplyCore(root, f);
            ApplyTheme(root);
        }

        public static void ApplyTheme(Control root) { UiTheme.Apply(root); }
        public static void StyleMenu(ToolStrip menu) { UiTheme.StyleMenu(menu); }
        public static ContextMenuStrip CreateContextMenu() { return new ThemedContextMenuStrip(); }
        public static MenuStrip CreateMenu() { return new ThemedMenuStrip(); }

        static void ApplyCore(Control root, float f)
        {
            foreach (Control c in root.Controls)
            {
                Rectangle b = c.Bounds;
                c.Bounds = new Rectangle(Ui.S(b.X), Ui.S(b.Y), Ui.S(b.Width), Ui.S(b.Height));
                c.Padding = SPad(c.Padding, f);
                c.Margin = SPad(c.Margin, f);

                TableLayoutPanel t = c as TableLayoutPanel;
                if (t != null)
                {
                    foreach (ColumnStyle cs in t.ColumnStyles)
                        if (cs.SizeType == SizeType.Absolute) cs.Width = cs.Width * f;
                    foreach (RowStyle rs in t.RowStyles)
                        if (rs.SizeType == SizeType.Absolute) rs.Height = rs.Height * f;
                }

                SplitContainer sc = c as SplitContainer;
                if (sc != null) sc.SplitterWidth = Ui.S(sc.SplitterWidth);

                DataGridView gv = c as DataGridView;
                if (gv != null)
                {
                    gv.RowTemplate.Height = Ui.S(gv.RowTemplate.Height);
                    gv.ColumnHeadersHeight = Ui.S(gv.ColumnHeadersHeight);
                    foreach (DataGridViewColumn col in gv.Columns) col.Width = Ui.S(col.Width);
                    continue;
                }

                ApplyCore(c, f);
            }
        }
    }

    /// <summary>
    /// 程序状态目录：优先用环境变量 SP_DATA（测试/绿色版把状态放到临时目录），
    /// 否则 %AppData%\StutterPro；state.ini 用来恢复上次的文档/界面状态。
    /// </summary>
    static class Store
    {
        public static string Dir()
        {
            string d = Environment.GetEnvironmentVariable("SP_DATA");
            if (string.IsNullOrEmpty(d))
                d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "StutterPro");
            try { if (!Directory.Exists(d)) Directory.CreateDirectory(d); }
            catch { }
            return d;
        }

        public static string StatePath() { return Path.Combine(Dir(), "state.ini"); }
    }

    static class InputStyle
    {
        /// <summary>输入框高度：表格行高的 90%。</summary>
        public static int BoxHeight
        {
            get { return Math.Max(14, (int)Math.Round(Ui.S(24) * 0.9)); }
        }

        /// <summary>T114：输入框统一用 Ui 的 9pt 唯一字体入口。
        /// 不再按 BoxHeight 反算字号——反算在 DPI aware 后首次读取会得到约 14.7pt
        /// 的大字号（T111 后图案编辑器 NOTE/输出/表格/子对话框输入框异常变大）。</summary>
        public static Font BoxFont
        {
            get { return Ui.UiFont; }
        }

        /// <summary>
        /// 把“标准输入框”的字体/高度/边框套到一个输入框上。
        /// **以后新加的输入栏都用这个**（和基本参数里的数字框一致），不要再单独挑字号。
        /// T121：强制 AutoSize=false + FixedSingle，避免 TextBox 默认 AutoSize 顶掉 BoxHeight、默认 3D 边框不统一。
        /// </summary>
        public static void Apply(TextBox box)
        {
            if (box == null) return;
            box.AutoSize = false;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Font = BoxFont;      // 先设字体，否则设高度会被字体高度顶回去
            box.Height = BoxHeight;  // 高度最后设
            Ui.ApplyTheme(box);
        }

        public static void ApplySpinner(NumericUpDown box, Panel frame)
        {
            box.AutoSize = false;
            box.BorderStyle = BorderStyle.None;
            box.Font = BoxFont;
            // UpDownBase fixes its native height. Use the surrounding border for the standard field height.
            frame.BorderStyle = BorderStyle.FixedSingle;
            frame.Height = BoxHeight;
            Ui.ApplyTheme(frame);
            EventHandler layout = delegate
            {
                box.Width = frame.ClientSize.Width;
                box.Top = Math.Max(0, (frame.ClientSize.Height - box.Height) / 2);
            };
            frame.ClientSizeChanged += layout;
            layout(frame, EventArgs.Empty);
        }

        // ---- T107：侧栏输入变体（E/T106 方案；关闭 T104 的 G1 InputStyle 例外）----
        /// <summary>T111：侧栏输入字体统一 UiFont（9pt 既有阶梯）。</summary>
        public static Font SidebarFont { get { return Ui.UiFont; } }
        /// <summary>T111：侧栏输入高度（设计 22 → Ui.S，175% 为 38px）。</summary>
        public static int SidebarHeight { get { return Ui.S(22); } }
        /// <summary>T107：把侧栏输入标准套到 TextBox（字体→高度顺序，避免高度被字体顶回）。</summary>
        public static void ApplySidebar(TextBox box, int height)
        {
            if (box == null) return;
            box.AutoSize = false;
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Font = SidebarFont;   // 先字体
            box.Height = height > 0 ? height : SidebarHeight;   // 高度最后设
            Ui.ApplyTheme(box);
        }
    }

    /// <summary>
    /// 统一的单行数字输入框：`AutoSize=false` + `FixedSingle` + `InputStyle.BoxFont`，
    /// Enter 提交、Esc 取消。格内编辑框 / 表头批量框都从这里创建，避免各自设置漏项
    /// （历史上就因漏了 AutoSize=false 导致“输入框太小、点不进去”）。
    /// 尺寸由调用方按所在单元格/表头的高度设置。
    /// </summary>
    static class InlineEditor
    {
        public static TextBox Create(Action commit, Action cancel)
        {
            TextBox box = new TextBox();
            box.AutoSize = false;                       // 单行 TextBox 默认按字体高度定高，必须关掉
            box.BorderStyle = BorderStyle.FixedSingle;
            box.Font = InputStyle.BoxFont;              // 和基本参数 / NOTE 输入框同字号
            box.TextAlign = HorizontalAlignment.Center;
            box.ImeMode = ImeMode.Disable;              // 数字输入不要输入法
            box.Visible = false;
            Ui.ApplyTheme(box);
            box.KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.KeyCode == Keys.Enter)
                {
                    if (commit != null) commit();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
                else if (e.KeyCode == Keys.Escape)
                {
                    if (cancel != null) cancel();
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                }
            };
            return box;
        }
    }

    class Card : Panel
    {
        string _title;

        public Card(string title)
        {
            _title = title;
            BackColor = Ui.CardBg;
            SetStyle(ControlStyles.ResizeRedraw, true);
        }

        /// <summary>卡片左上角的标题（普通表 / 映射表切换时换文案）。</summary>
        public string Title
        {
            get { return _title; }
            set
            {
                if (_title == value) return;
                _title = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(Ui.Border))
                e.Graphics.DrawRectangle(p, 0, 0, Width - 1, Height - 1);
            TextRenderer.DrawText(e.Graphics, _title, Ui.BoldFont, new Point(Ui.S(12), Ui.S(9)),
                Ui.Subtle);
        }
    }

    class HelpMark : Control
    {
        bool _hot;

        public HelpMark()
        {
            Size = new Size(16, 16);       // 设计像素，Ui.Apply 会统一乘 Scale
            BackColor = Ui.CardBg;
            TabStop = false;
            Cursor = Cursors.Help;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            Color c = _hot ? Ui.Accent : Color.FromArgb(150, 158, 170);
            float pen = Math.Max(1f, Ui.Sf(1.2f));
            using (Pen p = new Pen(c, pen))
                g.DrawEllipse(p, pen / 2f, pen / 2f, Width - pen - 1f, Height - pen - 1f);

            TextRenderer.DrawText(g, "?", Ui.SmallFont, new Rectangle(0, 0, Width, Height), c,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    /// <summary>
    /// 音量设置对话框（T24）：0%–100% 拖动条，精度 1%，默认 100%。
    /// 拖动即时写全局设置（GlobalSettings.VolumePercent，修改即写）并触发 VolumeChanged，
    /// B 的音频播放层据此实时应用；没有“取消”语义，关掉面板即保留当前值。
    /// </summary>
    class VolumeForm : Form
    {
        internal TrackBar Bar;
        Label _val;

        public VolumeForm(int current)
        {
            Text = L.T("音量", "Volume");
            ClientSize = new Size(Ui.S(360), Ui.S(150));
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            BackColor = Ui.CardBg;
            Font = Ui.UiFont;
            AutoScaleMode = AutoScaleMode.None;

            Label cap = new Label();
            cap.Text = L.T("播放音量（0%–100%）", "Playback volume (0%–100%)");
            cap.Location = new Point(16, 14);
            cap.Size = new Size(300, 20);
            cap.ForeColor = Ui.Text;
            Controls.Add(cap);

            Bar = new ThemedTrackBar();
            Bar.Minimum = GlobalSettings.VolumeMin;
            Bar.Maximum = GlobalSettings.VolumeMax;
            Bar.TickFrequency = 10;
            Bar.SmallChange = 1;
            Bar.LargeChange = 10;
            Bar.Value = Math.Max(GlobalSettings.VolumeMin, Math.Min(GlobalSettings.VolumeMax, current));
            Bar.Location = new Point(12, 38);
            Bar.Size = new Size(330, 45);
            Bar.BackColor = Ui.CardBg;
            Controls.Add(Bar);

            _val = new Label();
            _val.Text = Bar.Value + "%";
            _val.Location = new Point(16, 88);
            _val.Size = new Size(120, 20);
            _val.ForeColor = Ui.Text;
            Controls.Add(_val);

            // 拖动即时生效：写全局设置（内部 Save + VolumeChanged），B 的音频实时应用
            Bar.ValueChanged += delegate
            {
                _val.Text = Bar.Value + "%";
                GlobalSettings.VolumePercent = Bar.Value;
            };

            Button close = new Button();
            close.Text = L.T("关闭", "Close");
            close.Location = new Point(256, 112);
            close.Size = new Size(78, 28);
            close.FlatStyle = FlatStyle.Flat;
            close.BackColor = Ui.Accent;
            close.ForeColor = Ui.Accent;
            close.FlatAppearance.BorderColor = Ui.Accent;
            close.UseVisualStyleBackColor = false;
            close.DialogResult = DialogResult.OK;
            Controls.Add(close);

            AcceptButton = close;
            CancelButton = close;
            Ui.Apply(this);
        }
    }

    /// <summary>
    /// T77：UI 活动标志。左侧栏拖动/展开/折叠/拖高/补位动画进行中为 true。
    /// T81 起 B 在 Busy 期间按约 60fps 限频重绘（不再完全暂停），交互结束后恢复目标帧率。
    /// **跨模块冻结契约**：B 通过反射读取 `StutterPro.UiActivity.Busy`；本类名/字段名不得随意
    /// 重命名或挪动（改名须通知 B/Lead，否则 B 静默退化回旧行为）。
    /// </summary>
    static class UiActivity
    {
        public static volatile bool Busy;
    }

    /// <summary>
    /// 谱面控件容器。左栏共享高度，底栏按组分列。标题把手调整顺序，
    /// 左栏分界线调整两侧展开区的高度。MainForm 将分配、顺序和折叠状态存入软件设置。
    /// </summary>
    partial class SidebarHost : Panel
    {
        /// <summary>子控件集合（顺序 = 显示顺序，也是持久化顺序）。</summary>
        public readonly List<SidebarChild> Items = new List<SidebarChild>();
        /// <summary>用户提交分界、折叠或排序时通知宿主保存偏好。</summary>
        public event EventHandler LayoutChanged;

        SidebarChild _drag;
        bool _dragging;
        int _dragGrab;          // 拖动起点：鼠标相对被拖控件顶部的偏移
        int _targetIndex;       // 松手后插入到 Items 的下标
        // T73/T77：独立的 UI 动画时钟。播放时按 60fps 目标（16ms/170ms smoothstep）；
        // 暂停时不人为限 60fps——用更高帧率（8ms）与更快的原节奏（120ms）。
        // 注：WinForms Timer 实际下限约 15.6ms，8ms 仅为名义值；暂停的真实收益是更短的 120ms 时长。
        internal const int AnimIntervalMs = 16;          // 播放中（60fps 上限）
        internal const int AnimDurationMs = 170;
        internal const int AnimPausedIntervalMs = 8;     // 暂停时不限 60fps
        internal const int AnimPausedDurationMs = 120;
        /// <summary>播放状态来源（MainForm 注入 BeatmapPreview.IsPlaying）；null 视为暂停。</summary>
        internal Func<bool> IsPlayingProvider;
        bool _playingAnim;
        int _animDurationMs = AnimDurationMs;
        readonly Timer _anim = new Timer();
        readonly System.Diagnostics.Stopwatch _animClock = new System.Diagnostics.Stopwatch();
        readonly Dictionary<SidebarChild, Rectangle> _animFrom = new Dictionary<SidebarChild, Rectangle>();
        bool _animActive;
        SidebarWheelFilter _wheelFilter;   // T135：滚轮滚动子控件内容（焦点不在行上也能滚）
        internal int AnimTickCount { get; private set; }

        public SidebarHost()
        {
            BackColor = Ui.CardBg;
            DoubleBuffered = true;
            _anim.Interval = AnimIntervalMs;
            _anim.Tick += delegate { AnimTick(); };
            _wheelFilter = new SidebarWheelFilter(this);
            Application.AddMessageFilter(_wheelFilter);
        }

        public void Add(SidebarChild child)
        {
            if (child == null || Items.Contains(child)) return;
            Items.Add(child);
            Controls.Add(child);
            child.StateChanged += delegate
            {
                if (!_dragging)
                {
                    // T135：拖动底边调高时相邻控件**实时**跟随（不等松开）；折叠/程序化改高仍走平滑动画
                    if (child.IsResizing) LayoutItemsImmediate();
                    else BeginAnim();
                    Invalidate(true);   // T77：状态变化立即重绘，不等下一帧（避免被播放刷新饿死）
                    Update();
                    child.Invalidate();
                    child.Update();
                }
                FireChanged();
            };
            child.HandleMouseDown += delegate (object s, MouseEventArgs e) { OnDragStart(child, e); };
            child.HandleMouseMove += delegate (object s, MouseEventArgs e) { OnDragMove(child, e); };
            child.HandleMouseUp += delegate { OnDragEnd(child); };
            child.HandleDragCanceled += delegate { CancelDrag(child); };
            LayoutItems();
        }

        public SidebarChild Find(string key)
        {
            foreach (SidebarChild c in Items)
                if (string.Equals(c.Key, key, StringComparison.Ordinal)) return c;
            return null;
        }

        public string[] OrderKeys
        {
            get
            {
                string[] keys = new string[Items.Count];
                for (int i = 0; i < Items.Count; i++) keys[i] = Items[i].Key;
                return keys;
            }
        }

        int GapPx { get { return Ui.S(2); } }

        internal bool HorizontalLayout { get; private set; }

        internal void UseHorizontalLayout(bool horizontal)
        {
            if (HorizontalLayout == horizontal) return;
            if (_dragging && _drag != null) CancelDrag(_drag);
            foreach (SidebarChild child in Items) child.EndResize();
            _anim.Stop(); _animActive = false; UiActivity.Busy = false;
            HorizontalLayout = horizontal;
            if (!horizontal) EnsureExpandedSection();
            foreach (SidebarChild child in Items)
                child.HandleLabel.Cursor = horizontal ? Cursors.SizeWE : Cursors.SizeNS;
            LayoutItems();
        }

        void LayoutHorizontalItems()
        {
            foreach (var pair in HorizontalItemBounds(Items))
            {
                pair.Key.Bounds = pair.Value;
                pair.Key.LayoutChild();
            }
        }

        /// <summary>按 key 顺序重排（未知 key 忽略；缺失的子控件排到末尾）。</summary>
        public void SetOrder(string[] keys)
        {
            if (keys == null || keys.Length == 0) return;
            CancelActiveDrag();
            _animActive = false;
            _anim.Stop();
            UiActivity.Busy = false;
            _drag = null;
            _dragging = false;
            List<SidebarChild> ordered = new List<SidebarChild>();
            for (int i = 0; i < keys.Length; i++)
            {
                SidebarChild c = Find(keys[i]);
                if (c != null && !ordered.Contains(c)) ordered.Add(c);
            }
            foreach (SidebarChild c in Items) if (!ordered.Contains(c)) ordered.Add(c);
            Items.Clear();
            Items.AddRange(ordered);
            LayoutItems();
        }

        /// <summary>子控件显示/隐藏/排序/高度变化后重排（头部固定高，内容吃剩余）。
        /// 拖动/补位动画期间不直接抢位置，由 AnimTick 平滑过渡。</summary>
        public void LayoutItems()
        {
            if (_dragging || _animActive || _anim.Enabled) return;
            if (HorizontalLayout) { LayoutHorizontalItems(); return; }
            AllocateVerticalHeights();
            int y = 0;
            for (int i = 0; i < Items.Count; i++)
            {
                SidebarChild c = Items[i];
                if (c == null) continue;
                c.Bounds = new Rectangle(0, y, ClientSize.Width, c.VisibleHeight);
                c.LayoutChild();
                y += c.VisibleHeight + GapPx;
            }
        }

        /// <summary>T135：拖动调高期间立即重排（停止补位动画，相邻控件无延迟跟随）。</summary>
        void LayoutItemsImmediate()
        {
            _animActive = false;
            _anim.Stop();
            UiActivity.Busy = false;
            LayoutItems();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_dragging && _drag != null) CancelDrag(_drag);
            if (!_dragging && _animActive) LayoutItemsImmediate();
            else LayoutItems();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                DetachDragOwner();
                _anim.Stop();
                _anim.Dispose();
                if (_wheelFilter != null)
                {
                    Application.RemoveMessageFilter(_wheelFilter);
                    _wheelFilter = null;
                }
                UiActivity.Busy = false;
            }
            base.Dispose(disposing);
        }

        void OnDragStart(SidebarChild child, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { CancelActiveDrag(); return; }
            if (e.Button != MouseButtons.Left) return;
            _drag = child;
            _dragging = true;
            _targetIndex = Items.IndexOf(child);
            Point pointer = PointToClient(child.HandleLabel.PointToScreen(e.Location));
            _dragGrab = HorizontalLayout ? pointer.X - child.Left : pointer.Y - child.Top;
            if (_dragGrab < 0) _dragGrab = 0;
            child.BringToFront();                       // 浮到最上层，跟随光标
            child.BackColor = Ui.HoverBg;
            child.HandleLabel.Capture = true;
            AttachDragOwner();
            BeginAnim();
        }

        void OnDragMove(SidebarChild child, MouseEventArgs e)
        {
            if (!_dragging || _drag != child) return;
            if (HorizontalLayout)
            {
                int x = PointToClient(child.HandleLabel.PointToScreen(e.Location)).X;
                MoveHorizontalDrag(x);
                return;
            }
            int y = PointToClient(Cursor.Position).Y;
            int top = y - _dragGrab;
            int maxTop = Math.Max(0, ClientSize.Height - child.VisibleHeight);
            child.Top = top < 0 ? 0 : (top > maxTop ? maxTop : top);
            int target = ComputeTargetIndex(child, y);
            if (target != _targetIndex)
            {
                _targetIndex = target;
                BeginAnim();   // 目标槽位变化 → 重启 170ms 让位过渡（按 elapsed 推进）
            }
        }

        void OnDragEnd(SidebarChild child)
        {
            if (!_dragging) return;
            _dragging = false;
            DetachDragOwner();
            child.HandleLabel.Capture = false;
            child.BackColor = Ui.CardBg;
            CommitOrder(child, _targetIndex, false);
            _drag = child;
            BeginAnim();        // 松手后短收尾动画（固定 170ms，与播放帧率无关）
            FireChanged();
        }

        /// <summary>测试/程序化排序：按 hostY 找插入位置并立即生效（不带动画）。</summary>
        internal void ReorderByMouse(SidebarChild child, int hostY)
        {
            int target = ComputeTargetIndex(child, hostY);
            CommitOrder(child, target, true);
        }

        /// <summary>T77 兜底：拖动被异常打断（捕获丢失/窗口失焦）时取消本次拖动，
        /// 清掉 _dragging 与 UiActivity.Busy，避免预览一直处于 Busy 限频状态（T81：约 60fps 重绘）。</summary>
        void CancelDrag(SidebarChild child)
        {
            if (!_dragging || _drag != child) return;
            _dragging = false;
            DetachDragOwner();
            _drag = null;
            _animActive = false;
            _anim.Stop();
            UiActivity.Busy = false;
            child.BackColor = Ui.CardBg;
            if (child.HandleLabel.Capture) child.HandleLabel.Capture = false;
            LayoutItems();
        }

        /// <summary>测试用：模拟拖动中捕获丢失（Alt+Tab/失焦）。</summary>
        internal void DebugCancelDragByCaptureLoss()
        {
            if (_drag != null) _drag.NotifyDragCanceled();
        }

        /// <summary>测试用：以给定抓取偏移开始一次拖动（不依赖真实光标位置）。</summary>
        internal void DebugDragStart(SidebarChild child, int grabOffset)
        {
            _drag = child;
            _dragging = true;
            _targetIndex = Items.IndexOf(child);
            _dragGrab = Math.Max(0, grabOffset);
            if (_drag != null) _drag.BringToFront();
            AttachDragOwner();
            BeginAnim();
        }

        /// <summary>测试用：移到当前排列轴的 host 坐标（同时更新目标插入位置）。</summary>
        internal void DebugDragMoveTo(int hostY)
        {
            if (!_dragging || _drag == null) return;
            if (HorizontalLayout) { MoveHorizontalDrag(hostY); return; }
            int top = hostY - _dragGrab;
            int maxTop = Math.Max(0, ClientSize.Height - _drag.VisibleHeight);
            _drag.Top = top < 0 ? 0 : (top > maxTop ? maxTop : top);
            int target = ComputeTargetIndex(_drag, hostY);
            if (target != _targetIndex)
            {
                _targetIndex = target;
                BeginAnim();
            }
        }

        /// <summary>测试用：结束拖动（提交排序并启动回位动画）。</summary>
        internal void DebugDragEnd()
        {
            if (_drag == null) return;
            OnDragEnd(_drag);
        }

        internal bool IsDragging { get { return _dragging; } }

        /// <summary>测试/诊断：动画时钟是否仍在运行（落定后应为 false）。</summary>
        internal bool AnimRunning { get { return _animActive || _anim.Enabled; } }

        void CommitOrder(SidebarChild child, int target, bool immediate)
        {
            int cur = Items.IndexOf(child);
            if (cur < 0) return;
            if (target < 0) target = 0;
            if (target > Items.Count - 1) target = Items.Count - 1;
            if (target != cur)
            {
                Items.RemoveAt(cur);
                if (target > Items.Count) target = Items.Count;
                Items.Insert(target, child);
            }
            if (immediate)
            {
                LayoutItems();
                FireChanged();
            }
        }

        /// <summary>把 child 视作已移除/插到 _targetIndex 时，其它控件应该让到哪个槽位。</summary>
        int ComputeTargetIndex(SidebarChild child, int hostY)
        {
            List<SidebarChild> others = new List<SidebarChild>();
            foreach (SidebarChild c in Items) if (c != child) others.Add(c);
            int y = 0;
            for (int i = 0; i < others.Count; i++)
            {
                int h = others[i].VisibleHeight;
                if (hostY < y + h / 2) return i;
                y += h + GapPx;
            }
            return others.Count;
        }

        /// <summary>T73/T77：开始/重启一段动画——记录当前各子控件位置与起始时刻。
        /// 动画按“经过时间 / 固定时长”推进（smoothstep 缓动），与播放帧率解耦；
        /// **播放中**才启用 60fps 节流（16ms/170ms），**暂停时**用 8ms/120ms 的不限速原节奏。</summary>
        void BeginAnim()
        {
            bool playing = IsPlayingProvider != null && IsPlayingProvider();
            _playingAnim = playing;
            _anim.Interval = playing ? AnimIntervalMs : AnimPausedIntervalMs;
            _animDurationMs = playing ? AnimDurationMs : AnimPausedDurationMs;
            UiActivity.Busy = true;   // 通知 B 进入 Busy 限频重绘（约 60fps，T81）
            _animFrom.Clear();
            if (!HorizontalLayout) AllocateVerticalHeights();
            foreach (SidebarChild c in Items) if (c != null) _animFrom[c] = c.Bounds;
            _animClock.Reset();
            _animClock.Start();
            AnimTickCount = 0;
            _animActive = true;
            if (!_anim.Enabled) _anim.Start();
        }

        internal bool PlayingAnimMode { get { return _playingAnim; } }
        internal int CurrentAnimIntervalMs { get { return _anim.Interval; } }
        internal int CurrentAnimDurationMs { get { return _animDurationMs; } }

        /// <summary>当前动画目标槽位表（拖动中把被拖控件按 _targetIndex 插入计算）。</summary>
        Dictionary<SidebarChild, Rectangle> ComputeAnimTargets()
        {
            Dictionary<SidebarChild, Rectangle> targets = new Dictionary<SidebarChild, Rectangle>();
            List<SidebarChild> order = new List<SidebarChild>();
            if (_dragging && _drag != null)
            {
                foreach (SidebarChild c in Items) if (c != _drag) order.Add(c);
                int insert = Math.Max(0, Math.Min(_targetIndex, order.Count));
                order.Insert(insert, _drag);
            }
            else foreach (SidebarChild c in Items) order.Add(c);
            if (HorizontalLayout) return HorizontalItemBounds(order);
            int y = 0;
            for (int i = 0; i < order.Count; i++)
            {
                targets[order[i]] = new Rectangle(0, y, ClientSize.Width, order[i].VisibleHeight);
                y += order[i].VisibleHeight + GapPx;
            }
            return targets;
        }

        void AnimTick()
        {
            if (!_animActive) { _anim.Stop(); return; }
            AnimTickCount++;
            double p = _animClock.Elapsed.TotalMilliseconds / _animDurationMs;
            if (p > 1.0) p = 1.0;
            double ease = p * p * (3.0 - 2.0 * p);   // smoothstep
            Dictionary<SidebarChild, Rectangle> targets = ComputeAnimTargets();
            foreach (KeyValuePair<SidebarChild, Rectangle> kv in targets)
            {
                SidebarChild c = kv.Key;
                if (_dragging && c == _drag) continue;   // 被拖控件跟手，不做补位
                Rectangle from;
                if (!_animFrom.TryGetValue(c, out from)) from = c.Bounds;
                int left = (int)Math.Round(from.Left + (kv.Value.Left - from.Left) * ease);
                int right = (int)Math.Round(from.Right + (kv.Value.Right - from.Right) * ease);
                int top = (int)Math.Round(from.Top + (kv.Value.Top - from.Top) * ease);
                int targetBottom = kv.Value.Bottom;
                int bottom = (int)Math.Round(from.Bottom + (targetBottom - from.Bottom) * ease);
                c.SetBounds(left, top, Math.Max(0, right-left), Math.Max(0, bottom - top));
                c.LayoutChild();
            }
            if (p >= 1.0)
            {
                foreach (KeyValuePair<SidebarChild, Rectangle> kv in targets)
                {
                    if (_dragging && kv.Key == _drag) continue;
                    kv.Key.Bounds = kv.Value;
                }
                _animActive = false;
                _anim.Stop();
                if (!_dragging)
                {
                    _drag = null;
                    LayoutItems();   // 最终精确摆放（宽度/内部布局）
                    UiActivity.Busy = false;   // 动画结束，B 恢复目标帧率（T81）
                    if (LayoutItemsDone != null) LayoutItemsDone(this, EventArgs.Empty);
                }
            }
        }

        /// <summary>测试/诊断：落定后触发一次（动画 Timer 已停、位置已精确）。</summary>
        internal event EventHandler LayoutItemsDone;

        void FireChanged()
        {
            if (LayoutChanged != null) LayoutChanged(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// T135：侧栏子控件滚轮路由。鼠标在某个子控件内容区上滚轮时滚动其内容
    /// （不依赖焦点；焦点常在子控件里的 CheckBox/TrackBar 上，默认消息到不了 Panel）。
    /// </summary>
    internal sealed class SidebarWheelFilter : IMessageFilter
    {
        const int WM_MOUSEWHEEL = 0x020A;
        readonly SidebarHost _host;

        public SidebarWheelFilter(SidebarHost host) { _host = host; }

        public bool PreFilterMessage(ref Message m)
        {
            if (m.Msg == 0x0100 && (Keys)m.WParam.ToInt32() == Keys.Escape && _host != null && _host.IsDragging)
            {
                _host.CancelActiveDrag();
                return true;
            }
            if (m.Msg != WM_MOUSEWHEEL || _host == null || _host.IsDisposed) return false;
            try
            {
                Point p = Cursor.Position;
                var viewport = _host.Parent as ScrollableControl;
                if (!_host.Visible || (viewport != null && !viewport.RectangleToScreen(viewport.ClientRectangle).Contains(p)))
                    return false;
                int delta = (short)((m.WParam.ToInt64() >> 16) & 0xFFFF);
                foreach (SidebarChild c in _host.Items)
                {
                    if (c == null || c.IsDisposed || !c.Visible || c.Collapsed) continue;
                    if (!c.RectangleToScreen(c.ClientRectangle).Contains(p)) continue;
                    int previous = c.ScrollBar.Value;
                    c.ScrollByWheel(delta);
                    if (c.ScrollBar.Value != previous) return true;
                    break;
                }
            }
            catch { }
            return false;
        }
    }

    /// <summary>
    /// T57：左侧栏的一个子控件。标题行 = 展开箭头(∨/&gt;) + 标题 + 右侧拖动把手；
    /// 内容区右侧常驻竖直滚动条；底边 5 像素可拖动调高；标题行点击折叠/展开。
    /// 内容行由外部放进 <see cref="Rows"/>（左主右附由调用方自行摆位）。
    /// </summary>
    class SidebarChild : Panel
    {
        public const int DesignHeaderHeight = 22;
        public const int DesignGripHeight = 6;

        public readonly string Key;
        public readonly Label ArrowLabel;
        public readonly Label TitleLabel;
        public readonly Label HandleLabel;
        public readonly Panel Viewport;      // 内容视口（滚动条左侧）
        public readonly Panel Rows;          // 行容器（随滚动整体上下移动）
        public readonly VScrollBar ScrollBar;
        readonly Panel _grip;
        string _rawTitle;
        bool _collapsed;
        internal double PreferredHeight = 150;
        internal int AllocatedHeight;
        int _contentHeight;
        bool _resizing;
        int _resizeStartScreenY;
        int _resizeStartHeight;
        public event EventHandler StateChanged;
        public event MouseEventHandler HandleMouseDown;
        public event MouseEventHandler HandleMouseMove;
        public event MouseEventHandler HandleMouseUp;
        /// <summary>T77 兜底：拖动中鼠标捕获丢失（Alt+Tab/窗口失焦/被抢捕获）时通知宿主取消拖动，
        /// 避免 _dragging/UiActivity.Busy 永久为 true 导致预览一直被限频（T81：约 60fps 而非冻结）。</summary>
        public event EventHandler HandleDragCanceled;

        /// <summary>测试/内部：触发拖动取消事件（捕获丢失兜底）。</summary>
        internal void NotifyDragCanceled()
        {
            if (HandleDragCanceled != null) HandleDragCanceled(this, EventArgs.Empty);
        }

        public SidebarChild(string key, string title)
        {
            Key = key ?? "";
            _rawTitle = title ?? "";
            BackColor = Ui.CardBg;
            DoubleBuffered = true;

            ArrowLabel = new Label();
            ArrowLabel.Text = "∨";
            ArrowLabel.AutoSize = false;
            ArrowLabel.TextAlign = ContentAlignment.MiddleCenter;
            ArrowLabel.Font = Ui.SmallFont;
            ArrowLabel.ForeColor = Ui.Subtle;
            ArrowLabel.Cursor = Cursors.Hand;
            ArrowLabel.BackColor = Ui.CardBg;
            Controls.Add(ArrowLabel);
            ArrowLabel.Click += delegate { ToggleCollapsed(); };

            TitleLabel = new Label();
            TitleLabel.Text = _rawTitle;
            TitleLabel.AutoSize = false;
            TitleLabel.AutoEllipsis = true;
            TitleLabel.TextAlign = ContentAlignment.MiddleLeft;
            TitleLabel.Font = Ui.SmallFont;
            TitleLabel.ForeColor = Ui.Text;
            TitleLabel.BackColor = Ui.CardBg;
            TitleLabel.Cursor = Cursors.Hand;
            Controls.Add(TitleLabel);
            TitleLabel.Click += delegate { ToggleCollapsed(); };

            HandleLabel = new Label();
            HandleLabel.Text = "≡";
            HandleLabel.AutoSize = false;
            HandleLabel.TextAlign = ContentAlignment.MiddleCenter;
            HandleLabel.Font = Ui.SmallFont;
            HandleLabel.ForeColor = Ui.Subtle;
            HandleLabel.BackColor = Ui.CardBg;
            HandleLabel.Cursor = Cursors.SizeNS;
            HandleLabel.MouseDown += delegate (object s, MouseEventArgs e)
            {
                if (HandleMouseDown != null) HandleMouseDown(s, e);
            };
            HandleLabel.MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (HandleMouseMove != null) HandleMouseMove(s, e);
            };
            HandleLabel.MouseUp += delegate (object s, MouseEventArgs e)
            {
                if (HandleMouseUp != null) HandleMouseUp(s, e);
            };
            HandleLabel.MouseCaptureChanged += delegate
            {
                if (!HandleLabel.Capture && HandleDragCanceled != null)
                    HandleDragCanceled(this, EventArgs.Empty);
            };
            Controls.Add(HandleLabel);

            Viewport = new Panel();
            Viewport.BackColor = Ui.CardBg;
            Controls.Add(Viewport);

            Rows = new Panel();
            Rows.BackColor = Ui.CardBg;
            Viewport.Controls.Add(Rows);

            ScrollBar = new VScrollBar();
            ScrollBar.Minimum = 0;
            ScrollBar.Visible = true;          // 常驻滚动条
            ScrollBar.ValueChanged += delegate { Rows.Top = -ScrollBar.Value; };
            Controls.Add(ScrollBar);

            _grip = new Panel();
            _grip.BackColor = Ui.Border;
            _grip.Cursor = Cursors.SizeNS;
            Controls.Add(_grip);
            _grip.MouseDown += delegate (object s, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                BeginBoundaryAt(_grip.PointToScreen(e.Location).Y);
                if (_resizing) _grip.Capture = true;
            };
            _grip.MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (!_resizing) return;
                int delta = _grip.PointToScreen(e.Location).Y - _resizeStartScreenY;
                ResizeBy(delta);
            };
            _grip.MouseUp += delegate
            {
                if (!_resizing) return;
                EndResize();
            };
            _grip.MouseCaptureChanged += delegate { if (!_grip.Capture) EndResize(); };

            LayoutChild();
        }

        /// <summary>开始拖动分界线，记录指针位置和已分配高度。</summary>
        internal void BeginResize()
        {
            BeginBoundaryAt(Cursor.Position.Y);
        }

        void BeginBoundaryAt(int screenY)
        {
            var host = Parent as SidebarHost;
            if (host == null || host.NextExpanded(this) == null || _collapsed || host.HorizontalLayout) return;
            host.SettleHeights();
            _resizing = true;
            _resizeStartScreenY = screenY;
            _resizeStartHeight = Height;
        }

        /// <summary>按相对起点的位移实时分配相邻两块区域。</summary>
        internal void ResizeBy(int delta)
        {
            var host = Parent as SidebarHost;
            if (_resizing && host != null) host.MoveBoundary(this, _resizeStartHeight + delta);
        }

        /// <summary>提交一次完整拖动，包括捕获被中断的情况。</summary>
        internal void EndResize()
        {
            if (!_resizing) return;
            try
            {
                if (StateChanged != null) StateChanged(this, EventArgs.Empty);
            }
            finally
            {
                _resizing = false;
                if (_grip.Capture) _grip.Capture = false;
            }
        }

        /// <summary>标题原始文字（文件选项会用文件名/“文件选项”切换）。</summary>
        public string RawTitle
        {
            get { return _rawTitle; }
        }

        /// <summary>设置标题（自动做中间省略，保留头尾）。</summary>
        public void SetTitle(string text)
        {
            _rawTitle = text ?? "";
            TitleLabel.Text = _rawTitle;
            LayoutChild();
        }

        public string ArrowText { get { return _collapsed ? ">" : "∨"; } }

        public bool Collapsed
        {
            get { return _collapsed; }
            set
            {
                if (_collapsed == value) return;
                _collapsed = value;
                LayoutChild();
                if (StateChanged != null) StateChanged(this, EventArgs.Empty);
            }
        }

        public void ToggleCollapsed()
        {
            var host = Parent as SidebarHost;
            if (host != null && !host.HorizontalLayout && !_collapsed && host.ExpandedCount == 1) return;
            Collapsed = !Collapsed;
        }

        public int ExpandedHeight
        {
            get { return (int)Math.Round(PreferredHeight); }
            set { SetExpandedHeight(value); }
        }

        public void SetExpandedHeight(int h)
        {
            int min = Ui.S(DesignHeaderHeight + 26);
            int max = Math.Max(min, Parent == null ? Ui.S(600) : Parent.ClientSize.Height);
            SetExpandedHeightCore(h, min, max);
        }

        // Hidden views can temporarily have a 100px parent. Restoring a saved
        // software layout must retain its configured height until the view opens.
        internal void RestoreExpandedHeight(double h)
        {
            int min = Ui.S(DesignHeaderHeight + 26);
            SetExpandedHeightCore(h, min, Math.Max(min, Ui.S(8192)));
        }

        void SetExpandedHeightCore(double h, int min, int max)
        {
            double v = Math.Max(min, Math.Min(h, max));
            if (v == PreferredHeight) return;
            PreferredHeight = v;
            // T135：拖动/程序化改变高度时立即通知宿主重排相邻控件（拖动中实时跟随，不等松开）
            if (StateChanged != null) StateChanged(this, EventArgs.Empty);
        }

        /// <summary>T135：是否正在拖动底边调整高度（宿主据此走“即时重排”而非补位动画）。</summary>
        internal bool IsResizing { get { return _resizing; } }

        /// <summary>T135：鼠标滚轮/测试用——按当前滚动范围滚动内容（向上为负）。</summary>
        internal void ScrollByWheel(int delta)
        {
            if (!ScrollBar.Enabled) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines <= 0) lines = 3;
            int step = Math.Max(1, ScrollBar.SmallChange) * Math.Max(1, lines);
            int max = ScrollBar.Maximum - ScrollBar.LargeChange + 1;
            if (max < 0) max = 0;
            int v = ScrollBar.Value + (delta > 0 ? -step : step);
            if (v < 0) v = 0;
            if (v > max) v = max;
            if (v != ScrollBar.Value) ScrollBar.Value = v;
        }

        /// <summary>左栏使用共用空间中的分配高度，底栏展开项使用整行高度。</summary>
        public int VisibleHeight
        {
            get
            {
                var host = Parent as SidebarHost;
                if (host != null && !host.HorizontalLayout) return AllocatedHeight;
                if (_collapsed) return Ui.S(DesignHeaderHeight);
                return host == null ? ExpandedHeight : host.ClientSize.Height;
            }
        }

        /// <summary>内容区可用宽度（摆行时用）。</summary>
        public int ContentWidth
        {
            get { return Viewport.ClientSize.Width; }
        }

        /// <summary>外部往内容区加一行（宽度自动铺满视口）。</summary>
        public void AddRow(Control c)
        {
            if (c == null) return;
            Rows.Controls.Add(c);
            c.Width = Math.Max(Ui.S(20), Viewport.ClientSize.Width);
        }

        /// <summary>设置内容总高并刷新滚动条（内容溢出时滚动可用；滚动条本身常驻）。</summary>
        public void SetContentHeight(int height)
        {
            _contentHeight = height;
            int vh = Viewport.ClientSize.Height;
            Rows.Height = Math.Max(height, vh);
            Rows.Width = Math.Max(1, Viewport.ClientSize.Width);
            int max = Math.Max(0, Rows.Height - vh);
            ScrollBar.Maximum = max + Math.Max(1, vh) - 1;
            ScrollBar.LargeChange = Math.Max(1, vh);
            ScrollBar.SmallChange = Math.Max(1, Ui.S(24));
            if (ScrollBar.Value > max) ScrollBar.Value = max;
            ScrollBar.Enabled = max > 0;
            Rows.Top = -ScrollBar.Value;
        }

        /// <summary>按当前尺寸/折叠状态摆内部控件（Ui.Scale 后用实际像素计算）。</summary>
        public void LayoutChild()
        {
            int w = ClientSize.Width;
            int header = Ui.S(DesignHeaderHeight);
            var host = Parent as SidebarHost;
            bool hasDivider = !_collapsed && host != null && !host.HorizontalLayout && host.NextExpanded(this) != null;
            int grip = hasDivider ? Ui.S(DesignGripHeight) : 0;
            int arrowW = Ui.S(16);
            int handleW = Ui.S(18);
            int scrollW = Ui.S(14);
            ArrowLabel.Text = ArrowText;
            ArrowLabel.SetBounds(Ui.S(2), 0, arrowW, header);
            int titleW = Math.Max(Ui.S(20), w - arrowW - handleW - Ui.S(4));
            TitleLabel.SetBounds(arrowW + Ui.S(2), 0, titleW, header);
            TitleLabel.Text = UiText.EllipsisMiddle(_rawTitle, TitleLabel.Font, titleW - Ui.S(2));
            HandleLabel.SetBounds(w - handleW, 0, handleW, header);

            int contentH = Math.Max(0, Height - header - grip);
            int vpW = Math.Max(Ui.S(20), w - scrollW);
            Viewport.SetBounds(0, header, vpW, contentH);
            ScrollBar.SetBounds(w - scrollW, header, scrollW, contentH);
            ScrollBar.Visible = !_collapsed;
            _grip.Visible = hasDivider;
            _grip.SetBounds(0, Height - grip, w, grip);
            Viewport.Visible = !_collapsed;
            if (!_collapsed)
            {
                Rows.Width = Math.Max(1, vpW);
                SetContentHeight(_contentHeight);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            using (Pen p = new Pen(Ui.Border))
                e.Graphics.DrawLine(p, 0, Ui.S(DesignHeaderHeight) - 1, Width, Ui.S(DesignHeaderHeight) - 1);
        }
    }

    /// <summary>单行文字溢出时省略中间段、保留头尾（用于左侧栏标题/文件行）。</summary>
    static class UiText
    {
        public static string EllipsisMiddle(string text, Font font, int maxWidth)
        {
            if (string.IsNullOrEmpty(text) || maxWidth <= 0) return text ?? "";
            if (TextRenderer.MeasureText(text, font).Width <= maxWidth) return text;
            string ell = "…";
            for (int keep = text.Length - 1; keep >= 1; keep--)
            {
                int head = (keep + 1) / 2;
                int tail = keep - head;
                string cand = text.Substring(0, head) + ell + (tail > 0 ? text.Substring(text.Length - tail) : "");
                if (TextRenderer.MeasureText(cand, font).Width <= maxWidth) return cand;
            }
            return text.Substring(0, 1) + ell;
        }
    }

    /// <summary>T94：「选取红线」对话框——三列 时间 / 毫秒数 / BPM，按毫秒数升序；确定返回选中行 BPM。</summary>
    internal class RedLinePickerForm : Form
    {
        public double SelectedBpm;
        readonly List<OsuTimingPoint> _points = new List<OsuTimingPoint>();
        readonly ListView _list;
        readonly Button _ok;

        public RedLinePickerForm(IList<OsuTimingPoint> redLines)
        {
            Text = L.T("选取红线", "Pick Red Line");
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterParent;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(Ui.S(460), Ui.S(400));
            Font = Ui.UiFont;
            BackColor = Ui.CardBg;
            ForeColor = Ui.Text;

            if (redLines != null)
            {
                foreach (OsuTimingPoint tp in redLines) if (tp != null) _points.Add(tp);
                _points.Sort(delegate (OsuTimingPoint a, OsuTimingPoint b)
                {
                    int c = a.Time.CompareTo(b.Time);
                    return c != 0 ? c : a.TimeExact.CompareTo(b.TimeExact);
                });
            }

            Panel bottom = new Panel();
            bottom.Dock = DockStyle.Bottom;
            bottom.Height = Ui.S(44);
            bottom.BackColor = Ui.CardBg;

            _list = new ListView();
            _list.Dock = DockStyle.Fill;
            _list.View = View.Details;
            _list.Font = Ui.UiFont;
            _list.FullRowSelect = true;
            _list.HideSelection = false;
            _list.GridLines = true;
            _list.MultiSelect = false;
            _list.Columns.Add(L.T("时间", "Time"), Ui.S(180), HorizontalAlignment.Left);
            _list.Columns.Add(L.T("毫秒数", "Milliseconds"), Ui.S(100), HorizontalAlignment.Right);
            _list.Columns.Add("BPM", Ui.S(100), HorizontalAlignment.Right);
            foreach (OsuTimingPoint tp in _points)
            {
                ListViewItem it = new ListViewItem(FormatTime(tp.Time));
                it.SubItems.Add(tp.Time.ToString(CultureInfo.InvariantCulture));
                it.SubItems.Add(tp.Bpm.ToString("0.###", CultureInfo.InvariantCulture));
                it.Tag = tp;
                _list.Items.Add(it);
            }
            if (_list.Items.Count > 0)
            {
                _list.Items[0].Selected = true;
                _list.Items[0].Focused = true;
            }
            _list.SelectedIndexChanged += delegate { UpdateOk(); };
            _list.DoubleClick += delegate { Accept(); };
            Controls.Add(_list);
            Controls.Add(bottom);   // T107：列表先 Fill、底栏后 Bottom，避免大字布局下列表盖住按钮

            _ok = new Button();
            _ok.Text = L.T("确定", "OK");
            _ok.Font = Ui.UiFont;
            _ok.FlatStyle = FlatStyle.Flat;
            _ok.BackColor = Ui.CardBg;
            _ok.ForeColor = Ui.Text;
            _ok.Click += delegate { Accept(); };
            _ok.SetBounds(Ui.S(240), Ui.S(7), Ui.S(100), Ui.S(30));
            bottom.Controls.Add(_ok);

            Button cancel = new Button();
            cancel.Text = L.T("取消", "Cancel");
            cancel.Font = Ui.UiFont;
            cancel.FlatStyle = FlatStyle.Flat;
            cancel.BackColor = Ui.CardBg;
            cancel.ForeColor = Ui.Text;
            cancel.DialogResult = DialogResult.Cancel;
            cancel.SetBounds(Ui.S(350), Ui.S(7), Ui.S(100), Ui.S(30));
            bottom.Controls.Add(cancel);

            AcceptButton = _ok;
            CancelButton = cancel;
            UpdateOk();
            Ui.ApplyTheme(this); // Native ListView keeps its registered geometry exception.
        }

        void UpdateOk()
        {
            if (_ok != null) _ok.Enabled = _list != null && _list.SelectedIndices.Count > 0;
        }

        void Accept()
        {
            int idx = -1;
            if (_list.SelectedIndices.Count > 0) idx = _list.SelectedIndices[0];
            else
            {
                // 无消息循环/未显示窗体时 SelectedIndices 可能不同步：按 Item.Selected 兜底
                for (int i = 0; i < _list.Items.Count; i++)
                    if (_list.Items[i].Selected) { idx = i; break; }
                if (idx < 0 && _list.FocusedItem != null) idx = _list.FocusedItem.Index;
            }
            if (idx < 0) return;
            OsuTimingPoint tp = _list.Items[idx].Tag as OsuTimingPoint;
            if (tp == null) return;
            SelectedBpm = tp.Bpm;
            DialogResult = DialogResult.OK;
            Close();
        }

        internal int RowCount { get { return _list.Items.Count; } }

        // T107：字体/尺寸验收用只读入口（不改变交互语义）
        internal ListView ListViewForTest { get { return _list; } }
        internal Button OkButtonForTest { get { return _ok; } }
        internal int ColumnWidthForTest(int index)
        {
            return index >= 0 && index < _list.Columns.Count ? _list.Columns[index].Width : 0;
        }

        internal void SelectRow(int index)
        {
            if (index < 0 || index >= _list.Items.Count) return;
            if (!_list.IsHandleCreated) _list.CreateControl();
            _list.Items[index].Selected = true;
            _list.Items[index].Focused = true;
            _list.FocusedItem = _list.Items[index];
            _list.Select();
            UpdateOk();
        }

        internal long RowTimeAt(int index)
        {
            OsuTimingPoint tp = index >= 0 && index < _list.Items.Count ? _list.Items[index].Tag as OsuTimingPoint : null;
            return tp == null ? long.MinValue : tp.Time;
        }

        internal double RowBpmAt(int index)
        {
            OsuTimingPoint tp = index >= 0 && index < _list.Items.Count ? _list.Items[index].Tag as OsuTimingPoint : null;
            return tp == null ? 0 : tp.Bpm;
        }

        internal string CellText(int row, int col)
        {
            if (row < 0 || row >= _list.Items.Count || col < 0) return "";
            ListViewItem it = _list.Items[row];
            return col == 0 ? it.Text : (col < it.SubItems.Count ? it.SubItems[col].Text : "");
        }

        static string FormatTime(int ms)
        {
            bool neg = ms < 0;
            long v = Math.Abs((long)ms);
            long m = v / 60000;
            long s = (v % 60000) / 1000;
            long r = v % 1000;
            return (neg ? "-" : "") + m.ToString(CultureInfo.InvariantCulture) + ":" +
                   s.ToString("00", CultureInfo.InvariantCulture) + "." +
                   r.ToString("000", CultureInfo.InvariantCulture);
        }
    }
}
