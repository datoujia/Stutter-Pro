using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// ======================================================================
// Stutter Pro 2.0 —— 菜单栏里的“项目页签”条（阶段 4 起项目页签上移到菜单栏）。
//
// 本文件只有一个类型：
//   ProjectTabs   顶级项目页签：一个打开的项目 = 一个页签，页签内右侧自带关闭键（×）。
//
// 约定：
//   · 只负责画页签 + 命中/悬停/点击，不碰 Doc：切换走 SwitchTab、关闭走 CloseTab，
//     由 MainForm 接到 SwitchDoc / CloseDocAt（关闭语义和菜单「关闭当前项目」完全一致）。
//   · 位置/宽度由 MainForm.LayoutTopBar 算好后设置 Bounds；名字/未保存标记由
//     MainForm.RefreshDocTabs 用 SetDocs 传入（未保存的标题后面带 " *"）。
//   · 样式跟图案/数据表页签（SheetTabs）保持一致：当前项白底 + 强调色边框，其余灰底。
//   · 放不下时按比例压缩页签宽度（同 SheetTabs），不换行、不加滚动条。
// ======================================================================

namespace StutterPro
{
    class ProjectTabs : Control
    {
        public List<string> Names = new List<string>();   // 显示文本（含未保存的 " *"）
        public int Active;

        public event Action<int> SwitchTab;               // 点页签主体：切到第 i 个项目
        public event Action<int> CloseTab;                // 点页签右侧关闭键（或中键）：关闭第 i 个项目

        int[] _w = new int[0];
        int _hoverTab = -1;
        bool _hoverClose;
        int _downTab = -1;
        bool _downClose;

        public ProjectTabs()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Bg;
            Height = Ui.S(22);
            TabStop = false;
        }

        /// <summary>页签之间的间距（设计像素）。</summary>
        int Gap { get { return Ui.S(4); } }

        /// <summary>页签右侧给关闭键预留的宽度，同时也是关闭键的命中区宽。</summary>
        int CloseW { get { return Ui.S(20); } }

        /// <summary>文字左右内边距：左 8 + 右 6（设计像素）。</summary>
        int Pad { get { return Ui.S(14); } }

        /// <summary>
        /// 按标题长度算页签宽度：约 6~18 个半角字符宽 + 文字内边 + 关闭键；
        /// 一排放不下时整体压缩（最低到 4 个半角字符），保证页签不会被挤成负宽度。
        /// 宽度用 TextRenderer 量，随字体/DPI 变化自动适配，不写死像素。
        /// </summary>
        void MeasureWidths()
        {
            int n = Names.Count;
            _w = new int[n];
            if (n == 0) return;

            float unit = TextRenderer.MeasureText("0000000000", Ui.SmallFont).Width / 10f;
            if (unit < 1f) unit = Ui.S(5);
            int pad = Pad, close = CloseW;
            int minW = (int)Math.Round(unit * 6) + pad + close;
            int maxW = (int)Math.Round(unit * 18) + pad + close;

            int total = 0;
            for (int i = 0; i < n; i++)
            {
                int tw = TextRenderer.MeasureText(Names[i], Ui.SmallFont).Width + pad + close;
                _w[i] = Math.Max(minW, Math.Min(maxW, tw));
                total += _w[i] + Gap;
            }

            int avail = Width;
            if (avail > 0 && total > avail)
            {
                float k = (float)avail / total;
                int floorW = (int)Math.Round(unit * 4) + Ui.S(8) + close;
                for (int i = 0; i < n; i++)
                    _w[i] = Math.Max(floorW, (int)(_w[i] * k));
            }
        }

        int TabW(int tab)
        {
            if (_w == null || tab < 0 || tab >= _w.Length) return Ui.S(80);
            return _w[tab];
        }

        /// <summary>第 tab 个页签的左边距（设计像素按 Ui.S 换算，这里已是实际像素）。</summary>
        int TabX(int tab)
        {
            int x = 0;
            for (int i = 0; i < tab && i < _w.Length; i++) x += _w[i] + Gap;
            return x;
        }

        /// <summary>第 tab 个页签的整块矩形（含右侧关闭键区）。</summary>
        internal Rectangle TabRect(int tab)
        {
            return new Rectangle(TabX(tab), 0, TabW(tab), Height);
        }

        /// <summary>第 tab 个页签右侧关闭键的命中区（整块靠右的竖条）。</summary>
        internal Rectangle CloseRect(int tab)
        {
            Rectangle r = TabRect(tab);
            return new Rectangle(r.Right - CloseW, r.Top, CloseW, r.Height);
        }

        /// <summary>关闭键“×”的绘制方框（在 CloseRect 里居中）。</summary>
        Rectangle CloseGlyph(int tab)
        {
            Rectangle c = CloseRect(tab);
            int size = Math.Min(c.Width, c.Height) - Ui.S(6);
            if (size < Ui.S(6)) size = Ui.S(6);
            return new Rectangle(c.X + (c.Width - size) / 2, c.Y + (c.Height - size) / 2, size, size);
        }

        /// <summary>鼠标点在哪个页签上（-1 = 空白）。</summary>
        int HitTab(Point p)
        {
            for (int i = 0; i < Names.Count; i++)
                if (TabRect(i).Contains(p)) return i;
            return -1;
        }

        /// <summary>重新铺项目页签（RefreshDocTabs 调用）。标题里未保存的 " *" 由调用方拼好。</summary>
        public void SetDocs(List<string> names, int active)
        {
            Names = names == null ? new List<string>() : new List<string>(names);
            Active = active;
            _hoverTab = -1;
            _hoverClose = false;
            _downTab = -1;
            _downClose = false;
            MeasureWidths();
            Invalidate();
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            MeasureWidths();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int t = HitTab(e.Location);
            bool close = t >= 0 && CloseRect(t).Contains(e.Location);
            if (t != _hoverTab || close != _hoverClose)
            {
                _hoverTab = t;
                _hoverClose = close;
                Cursor = close ? Cursors.Hand : Cursors.Default;
                Invalidate();
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (_hoverTab >= 0 || _hoverClose)
            {
                _hoverTab = -1;
                _hoverClose = false;
                Cursor = Cursors.Default;
                Invalidate();
            }
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                int t = HitTab(e.Location);
                if (t >= 0)
                {
                    _downTab = t;
                    _downClose = CloseRect(t).Contains(e.Location);
                    Capture = true;
                }
                return;
            }
            if (e.Button == MouseButtons.Middle)
            {
                // 中键关闭：和以前那排项目按钮的习惯保持一致
                int t = HitTab(e.Location);
                if (t >= 0 && CloseTab != null) CloseTab(t);
                return;
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left && _downTab >= 0)
            {
                int tab = _downTab;
                bool wasClose = _downClose;
                _downTab = -1;
                _downClose = false;
                Capture = false;

                if (HitTab(e.Location) == tab)
                {
                    bool onClose = CloseRect(tab).Contains(e.Location);
                    if (wasClose && onClose)
                    {
                        if (CloseTab != null) CloseTab(tab);
                    }
                    else if (!wasClose && !onClose)
                    {
                        if (SwitchTab != null) SwitchTab(tab);
                    }
                }
                base.OnMouseUp(e);
                return;
            }
            base.OnMouseUp(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            for (int i = 0; i < Names.Count; i++)
            {
                Rectangle r = TabRect(i);
                bool act = i == Active;
                bool hot = i == _hoverTab;

                Color fill = act ? Ui.SelectedBg
                           : hot ? Ui.HoverBg
                                 : Ui.ButtonBg;
                using (SolidBrush b = new SolidBrush(fill))
                    g.FillRectangle(b, r);
                using (Pen p = new Pen(act ? Ui.Accent : Ui.Border))
                    g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);

                // 文字：让开右侧关闭键区，放不下时省略号（项目标题可能很长）
                Rectangle tr = new Rectangle(r.X + Ui.S(8), r.Y,
                                             Math.Max(0, r.Width - CloseW - Ui.S(8)), r.Height);
                TextRenderer.DrawText(g, Names[i], Ui.SmallFont, tr, Ui.Text,
                    TextFormatFlags.Left | TextFormatFlags.VerticalCenter |
                    TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                    TextFormatFlags.SingleLine);

                // 关闭键“×”：平时淡，悬停到它上面变强调色（当前页签略深一点，方便看清）
                Rectangle cb = CloseGlyph(i);
                bool cbHot = hot && _hoverClose;
                Color cc = cbHot ? Ui.Accent
                         : act ? Ui.Text
                               : Ui.Subtle;
                if (cbHot)
                {
                    using (SolidBrush hb = new SolidBrush(Ui.HoverBg))
                        g.FillRectangle(hb, cb);
                }
                float pw = Math.Max(1.2f, Ui.Sf(1.2f));
                int inset = Math.Max(2, cb.Width / 4);
                using (Pen p2 = new Pen(cc, pw))
                {
                    g.DrawLine(p2, cb.Left + inset, cb.Top + inset, cb.Right - inset, cb.Bottom - inset);
                    g.DrawLine(p2, cb.Right - inset, cb.Top + inset, cb.Left + inset, cb.Bottom - inset);
                }
            }
        }
    }
}
