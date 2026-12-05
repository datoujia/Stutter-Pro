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
    class SheetTabs : Control
    {
        public List<string> Names = new List<string>();
        public int Active;

        // ==================================================================
        // “主数据表槽位”设计（用户拍板 2026-10-20，见 截图\截图5.png，勿擅自改）
        // ------------------------------------------------------------------
        // 想要的效果：表格左上角有一块淡黄色的梯形**槽位**，第一张数据表页签
        // 看上去是“嵌”在这个槽位里的（像插在卡槽里的一张卡）。
        //
        // 做法是四个数值配合出来的，动一个就会破坏嵌入感：
        //   ① 槽位高 26 设计像素（控件高度，MainForm.BuildPatternCard 里设）；
        //   ② 页签高 22（TabRect 里的 Ui.S(22)）——**不要**改成 26 去“对齐”；
        //      槽位比页签高 4，页签上下各露出 2px 的黄边，这就是“卡槽”的边；
        //   ③ 页签起点 = 文字右边 + 4 设计像素（LeftPad）——页签要压住槽位右侧，
        //      **不要**为了“不重叠/好看”把它推出去；
        //   ④ 槽位底边 = 文字 + 10 + 45° 横向长 + 20（TagWidth）——比页签起点
        //      再宽 20，黄边才会顺着页签上沿延伸一小段，嵌入感才完整。
        // 页签盖住槽位右侧、槽位的 45° 角被遮住，都是**故意的**，不是 bug。
        // ==================================================================
        public bool AllowDrag = true;                  // 页签是否可拖动排序（图案页签 / 数据表页签都支持）
        public bool ShowMainTag;                       // 画最左边的“主数据表”槽位
        public string MainTagText = L.T("主数据表", "Main Table");
        public string MainTip = "";
        Rectangle _mainMarkRect;
        Timer _markTimer;
        ToolTip _markTip;
        bool _markShown;

        static readonly Color TagFill = Ui.WarningCellBg;          // 淡黄
        static readonly Color TagText = Ui.Gold;

        public event Action<int> SwitchTab;
        public event Action<int> RenameTab;
        public event Action<int, int> ReorderTab;     // (原位置, 新位置)
        public event Action<int, Point> ContextTab;   // (索引, 屏幕坐标)
        public event Action AddTab;

        /// <summary>点“+”时丢出屏幕坐标，由主窗体弹“添加数据表 / 添加映射数据表”菜单。</summary>
        public event Action<Point> AddMenu;

        bool[] _dashed;    // 映射数据表的页签画虚线框

        const int AnimMs = 100;

        List<int> _order = new List<int>();
        int _hover = -1;
        int _down = -1;
        Point _downPt;
        bool _dragging;
        int _dragFrom = -1;
        float _ghostX, _ghostY;
        int _lastClick = -1;
        DateTime _lastClickAt = DateTime.MinValue;

        Timer _timer;
        DateTime _animStart;
        Dictionary<int, float> _from = new Dictionary<int, float>();
        Dictionary<int, float> _to = new Dictionary<int, float>();
        float[] _cur;

        public SheetTabs()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
            Height = Ui.S(22);

            _timer = new Timer();
            _timer.Interval = 15;
            _timer.Tick += delegate { Tick(); };

            _markTimer = new Timer();
            _markTimer.Interval = 500;
            _markTimer.Tick += delegate { ShowMarkTip(); };

            Disposed += delegate
            {
                if (_timer != null) _timer.Dispose();
                if (_markTimer != null) _markTimer.Dispose();
                if (_markTip != null) _markTip.Dispose();
            };
        }

        /// <summary>悬停 0.5s：在光标右下角弹出“主数据表”的说明。</summary>
        void ShowMarkTip()
        {
            _markTimer.Stop();
            if (_markShown || MainTip.Length == 0) return;
            if (_markTip == null)
            {
                _markTip = new ToolTip();
                _markTip.ShowAlways = true;
                _markTip.AutoPopDelay = 12000;
                _markTip.InitialDelay = 0;
                _markTip.ReshowDelay = 0;
            }
            Point p = PointToClient(Cursor.Position);
            _markTip.Show(MainTip, this, p.X + Ui.S(14), p.Y + Ui.S(20), 10000);
            _markShown = true;
        }

        void HideMarkTip()
        {
            if (_markTimer != null) _markTimer.Stop();
            if (!_markShown) return;
            _markShown = false;
            if (_markTip != null) _markTip.Hide(this);
        }

        int[] _w = new int[0];

        /// <summary>按名字长度算宽度：6~18 个半角字符宽；一排放不下时整体压缩（最低到 4 个半角字符）。</summary>
        void MeasureWidths()
        {
            int n = Names.Count;
            _w = new int[n];
            if (n == 0) return;

            // 一个半角字符的宽度
            float unit = TextRenderer.MeasureText("0000000000", Ui.SmallFont).Width / 10f;
            if (unit < 1f) unit = Ui.S(5);
            int pad = Ui.S(16);
            int minW = (int)Math.Round(unit * 6) + pad;
            int maxW = (int)Math.Round(unit * 18) + pad;

            int total = 0;
            for (int i = 0; i < n; i++)
            {
                int tw = TextRenderer.MeasureText(Names[i], Ui.SmallFont).Width + pad;
                _w[i] = Math.Max(minW, Math.Min(maxW, tw));
                total += _w[i] + Ui.S(4);
            }

            // 一排放不下时整体压缩（最低到 4 个半角字符）
            int avail = Width - LeftPad() - Ui.S(34);
            if (avail > 0 && total > avail)
            {
                float k = (float)avail / total;
                int floorW = (int)Math.Round(unit * 4) + Ui.S(8);
                for (int i = 0; i < n; i++) _w[i] = Math.Max(floorW, (int)(_w[i] * k));
            }
        }

        int TabW(int tab)
        {
            if (_w == null || tab < 0 || tab >= _w.Length) return Ui.S(80);
            return _w[tab];
        }

        public void SetSheets(List<string> names, int active)
        {
            SetSheets(names, active, null);
        }

        /// <summary>dashed[i] = true：该页签画点断线框（映射数据表）。</summary>
        public void SetSheets(List<string> names, int active, List<bool> dashed)
        {
            InlineNameEditor.Cancel(this);
            Names = new List<string>(names);
            Active = active;
            _dashed = new bool[Names.Count];
            if (dashed != null)
                for (int i = 0; i < Names.Count && i < dashed.Count; i++) _dashed[i] = dashed[i];
            _order.Clear();
            for (int i = 0; i < Names.Count; i++) _order.Add(i);
            MeasureWidths();

            _cur = new float[Names.Count];
            float x = LeftPad();
            for (int i = 0; i < _order.Count; i++)
            {
                _cur[_order[i]] = x;
                x += TabW(_order[i]) + Ui.S(4);
            }
            _dragging = false;
            _dragFrom = -1;
            Invalidate();
        }

        internal InlineNameEditor BeginRename(int index, string initial, string label, Func<string, bool> commit)
        {
            if (index < 0 || index >= Names.Count) return null;
            return InlineNameEditor.Begin(this, delegate
            {
                int slot = _order.IndexOf(index);
                if (slot < 0) return Rectangle.Empty;
                Rectangle bounds = TabRect(slot);
                bounds.Inflate(-Ui.S(2), 0);
                return Rectangle.Intersect(bounds, ClientRectangle);
            }, initial, label, commit);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (Names.Count > 0)
            {
                MeasureWidths();
                for (int i = 0; i < _order.Count; i++) _cur[_order[i]] = SlotX(i);
                Animate();
            }
        }

        /// <summary>
        /// 槽位（或左边距）占掉的宽度，页签从这里开始。
        /// 4 设计像素是“嵌入槽位”的关键：页签要压进槽位右侧，不能推出去（见字段区的设计说明）。
        /// </summary>
        int LeftPad()
        {
            if (!ShowMainTag) return Ui.S(2);
            int tw = TextRenderer.MeasureText(MainTagText, Ui.MarkFontBig).Width;
            return Ui.S(4) + tw + Ui.S(4);
        }

        /// <summary>
        /// 槽位底边长度 = 左内边 6 + 文字 + 10 + 45° 角的横向长度（= 控件高度）+ 20。
        /// 末尾那个 20 比页签起点更靠右，页签压上来以后黄色细边还能顺着页签上沿露一截 ——
        /// 这是“页签嵌在槽位里”的观感来源之一，不要删。
        /// </summary>
        int TagWidth()
        {
            int tw = TextRenderer.MeasureText(MainTagText, Ui.MarkFontBig).Width;
            return Ui.S(6) + tw + Ui.S(10) + Height + Ui.S(20);
        }

        /// <summary>
        /// 画“主数据表”槽位：左边直角、右下 45° 的淡黄梯形，底边压在表格顶边上、
        /// 左边和表格左边框对齐，文字距左 4 设计像素（带下划线、比页签字体大 ~15%）。
        /// 画在页签之前：后面画的页签会盖住它右半边，这是设计的一部分（嵌入感），
        /// 不要为了“露出完整的 45° 角”去调顺序或加宽。
        /// </summary>
        void DrawMainTag(Graphics g)
        {
            int h = Height;
            int w = TagWidth();
            Point[] pts = new Point[]
            {
                new Point(0, 0),
                new Point(w - h, 0),
                new Point(w, h),
                new Point(0, h),
            };
            using (SolidBrush b = new SolidBrush(TagFill))
                g.FillPolygon(b, pts);
            using (Pen p = new Pen(Ui.Border))
                g.DrawPolygon(p, pts);

            int tw = TextRenderer.MeasureText(MainTagText, Ui.MarkFontBig).Width;
            _mainMarkRect = new Rectangle(Ui.S(4), 0, tw, h);
            TextRenderer.DrawText(g, MainTagText, Ui.MarkFontBig,
                new Rectangle(Ui.S(4), 0, tw + 4, h), TagText,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        float SlotX(int slot)
        {
            float x = LeftPad();
            for (int k = 0; k < slot && k < _order.Count; k++) x += TabW(_order[k]) + Ui.S(4);
            return x;
        }

        int SlotOf(int tab)
        {
            return _order.IndexOf(tab);
        }

        Rectangle TabRect(int slot)
        {
            int tab = _order[slot];
            // 22：页签高度固定 22，槽位是 26 —— 差出来的 2px 就是露在页签上下的黄边。
            // 不要把它改成 Height（那样页签和槽位等高，“嵌进槽位”的效果就没了）。
            int top = Math.Max(0, (Height - Ui.S(22)) / 2);
            return new Rectangle((int)Math.Round((double)SlotX(slot)), top, TabW(tab), Ui.S(22));
        }

        Rectangle AddRect()
        {
            int x = (int)Math.Round((double)SlotX(_order.Count));
            int top = Math.Max(0, (Height - Ui.S(22)) / 2);
            return new Rectangle(x, top, Ui.S(30), Ui.S(22));
        }

        int HitTab(Point p)
        {
            for (int k = 0; k < _order.Count; k++)
                if (TabRect(k).Contains(p)) return _order[k];
            return -1;
        }

        // ---------------- 动画 ----------------
        void Animate()
        {
            _animStart = DateTime.Now;
            _from.Clear();
            _to.Clear();
            for (int i = 0; i < Names.Count; i++)
            {
                _from[i] = _cur != null && i < _cur.Length ? _cur[i] : SlotX(SlotOf(i));
                _to[i] = SlotX(SlotOf(i));
            }
            _timer.Start();
        }

        void Tick()
        {
            float t = (float)(DateTime.Now - _animStart).TotalMilliseconds / AnimMs;
            if (t > 1f) t = 1f;
            float e = 1f - (1f - t) * (1f - t);          // ease-out

            for (int i = 0; i < _cur.Length && i < Names.Count; i++)
            {
                float a, b;
                if (_from.TryGetValue(i, out a) && _to.TryGetValue(i, out b)) _cur[i] = a + (b - a) * e;
            }

            if (_dragging)
            {
                Point mp = PointToClient(Cursor.Position);
                _ghostX += (mp.X - _ghostX) * 0.5f;
                _ghostY += (mp.Y - _ghostY) * 0.5f;
            }

            if (t >= 1f && !_dragging) _timer.Stop();
            Invalidate();
        }

        // ---------------- 鼠标 ----------------
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right)
            {
                int t = HitTab(e.Location);
                if (t >= 0 && ContextTab != null) ContextTab(t, PointToScreen(e.Location));
                return;
            }
            if (e.Button != MouseButtons.Left) return;

            if (AddRect().Contains(e.Location))
            {
                if (AddMenu != null) AddMenu(PointToScreen(e.Location));
                else if (AddTab != null) AddTab();
                return;
            }

            int tab = HitTab(e.Location);
            if (tab < 0) return;

            _down = tab;
            _downPt = e.Location;
            _dragging = false;
            Capture = true;
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int h = HitTab(e.Location);
            if (h != _hover) { _hover = h; Invalidate(); }

            // “主数据表”这四个字悬停 0.5s 出说明
            bool onMark = _mainMarkRect.Width > 0 && _mainMarkRect.Contains(e.Location);
            if (onMark)
            {
                if (!_markShown && _markTimer != null && !_markTimer.Enabled) _markTimer.Start();
            }
            else HideMarkTip();

            if (_down >= 0 && (e.Button & MouseButtons.Left) != 0 && AllowDrag)
            {
                if (!_dragging)
                {
                    if (Math.Abs(e.X - _downPt.X) < Ui.S(6) && Math.Abs(e.Y - _downPt.Y) < Ui.S(6)) return;
                    _dragging = true;
                    _dragFrom = _down;
                    Point mp = e.Location;
                    _ghostX = mp.X - TabW(_dragFrom) / 2;
                    _ghostY = mp.Y - Ui.S(11);
                    Animate();
                }

                int over = -1;
                for (int k = 0; k < _order.Count; k++)
                    if (TabRect(k).Contains(e.Location)) { over = k; break; }

                int cur = SlotOf(_dragFrom);
                if (over >= 0 && over != cur)
                {
                    _order.Remove(_dragFrom);
                    _order.Insert(over, _dragFrom);
                    Animate();
                }
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (_down >= 0)
            {
                int tab = _down;
                bool dragged = _dragging;
                _down = -1;
                _dragging = false;
                Capture = false;

                if (dragged)
                {
                    if (ReorderTab != null) ReorderTab(_dragFrom, SlotOf(_dragFrom));
                    _dragFrom = -1;
                    Animate();
                    base.OnMouseUp(e);
                    return;
                }

                bool dbl = _lastClick == tab && (DateTime.Now - _lastClickAt).TotalMilliseconds < 500;
                _lastClick = tab;
                _lastClickAt = DateTime.Now;
                if (dbl)
                {
                    _lastClick = -1;
                    if (RenameTab != null) RenameTab(tab);
                }
                else if (SwitchTab != null) SwitchTab(tab);
            }
            base.OnMouseUp(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = -1;
            HideMarkTip();
            Invalidate();
            base.OnMouseLeave(e);
        }

        // ---------------- 绘制 ----------------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            if (ShowMainTag) DrawMainTag(g);

            for (int k = 0; k < _order.Count; k++)
            {
                int idx = _order[k];
                if (_dragging && idx == _dragFrom) continue;    // 被拖的那个让位给占位虚线

                float x = _cur != null && idx < _cur.Length ? _cur[idx] : SlotX(k);
                int w = TabW(idx);
                int top = Math.Max(0, (Height - Ui.S(22)) / 2);
                Rectangle r = new Rectangle((int)Math.Round((double)x), top, w, Ui.S(22));

                bool act = idx == Active;
                bool hot = idx == _hover && !_dragging;
                using (SolidBrush b = new SolidBrush(act ? Ui.SelectedBg
                                               : hot ? Ui.HoverBg
                                                     : Ui.ButtonBg))
                    g.FillRectangle(b, r);
                using (Pen p = new Pen(act ? Ui.Accent : Ui.Border))
                {
                    if (_dashed != null && idx < _dashed.Length && _dashed[idx])
                        p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;   // 映射表：点断线框
                    g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
                }

                TextRenderer.DrawText(g, Names[idx], Ui.SmallFont, r, Ui.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis);
            }

            if (_dragging)
            {
                // 占位槽
                int slot = SlotOf(_dragFrom);
                Rectangle ph = TabRect(slot);
                using (Pen p = new Pen(Ui.Accent))
                {
                    p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    g.DrawRectangle(p, ph.X, ph.Y, ph.Width - 1, ph.Height - 1);
                }
            }

            // “+” 按钮
            Rectangle add = AddRect();
            using (SolidBrush b = new SolidBrush(Ui.ButtonBg))
                g.FillRectangle(b, add);
            using (Pen p = new Pen(Ui.Border))
                g.DrawRectangle(p, add.X, add.Y, add.Width - 1, add.Height - 1);
            TextRenderer.DrawText(g, "+", Ui.SmallFont, add, Ui.Text,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);

            // 跟手幽灵
            if (_dragging && _dragFrom >= 0)
            {
                int w = TabW(_dragFrom);
                Rectangle gh = new Rectangle((int)_ghostX, (int)_ghostY, w, Ui.S(22));
                using (SolidBrush b = new SolidBrush(Ui.SelectedBg))
                    g.FillRectangle(b, gh);
                using (Pen p = new Pen(Ui.Accent, Math.Max(1.4f, Ui.Sf(1.5f))))
                    g.DrawRectangle(p, gh.X, gh.Y, gh.Width - 1, gh.Height - 1);
                TextRenderer.DrawText(g, Names[_dragFrom], Ui.SmallFont, gh, Ui.Text,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis);
            }
        }
    }
}
