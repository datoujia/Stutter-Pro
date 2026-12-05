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
    partial class PreviewCanvas : Control
    {
        Result _res;
        Config _cfg;

        float _zoomX = 1f, _zoomY = 1f;
        float _zoomY2 = 1f;               // 新折线自己的纵轴缩放
        HScrollBar _hs;
        VScrollBar _vs;
        bool _sync;

        Rectangle _view = new Rectangle(0, 0, 1, 1);
        Rectangle _plot = new Rectangle(0, 0, 1, 1);
        int _contentW = 1, _contentH = 1;
        int _offX, _offY;

        double _x0 = 0, _x1 = 1, _lo = 0, _hi = 1;
        double _baseHi = 0;          // 不扩展时的 SV 量程上限（缩放比例以它为基准）
        double _hiExpand;            // 选中行的可行范围超过量程时，把上限扩到这里
        int _hoverX = -1;
        int _hoverBtn = -1;
        int _hoverMode = -1;

        internal static readonly Color CGrid = Color.FromArgb(38, 43, 51);
        static readonly Color CGridText = Color.FromArgb(104, 113, 127);
        internal static readonly Color CBase = Color.FromArgb(86, 96, 112);
        internal static readonly Color CManual = Color.FromArgb(88, 166, 255);
        internal static readonly Color CAuto = Color.FromArgb(240, 136, 62);
        static readonly Color CReturn = Color.FromArgb(126, 231, 135);
        internal static readonly Color CNew = Color.FromArgb(255, 209, 102);   // x-t 折线：金色

        static readonly Color[] ColColors = new Color[]
        {
            Color.FromArgb(88, 166, 255),
            Color.FromArgb(255, 111, 165),
            Color.FromArgb(255, 209, 102),
            Color.FromArgb(126, 231, 135),
            Color.FromArgb(200, 160, 255),
            Color.FromArgb(120, 220, 220),
        };

        static readonly Brush[] ColBrushes = MakeBrushes();

        static Brush[] MakeBrushes()
        {
            Brush[] b = new Brush[ColColors.Length];
            for (int i = 0; i < b.Length; i++) b[i] = new SolidBrush(ColColors[i]);
            return b;
        }

        static readonly string[] BtnText = new string[] { "X-", "X+", "Y-", "Y+" };

        /// <summary>单周期模式：横轴是长度比例 0..1，不画 note。</summary>
        public bool CycleMode;

        /// <summary>单周期模式下两条折线各自是否显示（两个按钮独立开关）。</summary>
        public bool ShowSv = true;
        public bool ShowDist = true;

        // ---- 单周期图里直接拖 SV（只有普通数据表可用）-------------------
        /// <summary>当前表是普通表时才允许在单周期图里选中/拖动横线。</summary>
        public bool Editable;
        /// <summary>行号 → { 可行下限, 可行上限 }；返回 null 表示这一行不能拖（只选中，如只读的自动行）。</summary>
        public Func<int, double[]> RangeProvider;
        /// <summary>当前选择可以整体平移的增量范围 { lo, hi }（同时考虑所有选中行和自动行）。</summary>
        public Func<double[]> BatchRangeProvider;
        /// <summary>竖线（两段之间的分界）可拖的“长度增量”范围 { lo, hi }；参数是左右两段在 _res.Rows 里的下标。</summary>
        public Func<int, int, double[]> VLineRangeProvider;
        /// <summary>竖线拖到某个长度增量时，左右两段预览长度 { left, right }。</summary>
        public Func<int, int, double, double[]> VLineLengthsProvider;
        /// <summary>单击选中了某一行（_res.Rows 下标）；只在这一下把选择换成单行时触发。取消/多选请看 SelectionChanged。</summary>
        public event Action<int> RowPicked;
        /// <summary>拖动中：当前平移量（不写数据，只给主窗体同步表头滑条/动画）。</summary>
        public event Action<double> DragPreview;
        /// <summary>松手提交：所有选中行整体平移这么多（主窗体写回并重算）。</summary>
        public event Action<double> DragCommitted;
        /// <summary>竖线拖动松手：左右两段下标 + 左段长度增量（主窗体写回并重算）。</summary>
        public event Action<int, int, double> VLineCommitted;
        /// <summary>图内选择变了（单击 / 刷选 / Ctrl 多选 / 取消）：参数是选中的行下标。</summary>
        public event Action<List<int>> SelectionChanged;

        readonly List<int> _selRows = new List<int>();          // 单周期图当前选中的行下标（_res.Rows 下标）
        bool _dragSvOn;
        readonly List<int> _dragRows = new List<int>();          // 拖动开始时锁定的行（= 当时的 _selRows）
        double _dragAnchorSv;               // 按下时光标对应的 SV（增量 = 当前光标 SV − 它）
        double _dragDelta;                  // 当前整体平移量
        double _deltaLo = -10, _deltaHi = 10;   // 本次拖动允许的增量范围（BatchRangeProvider 给，已含自动行约束）
        Point _dragPt;                      // 拖动时最近一次光标位置（画光标线/数值框）
        bool _extPreview;                   // 表头滑条/输入框的预览（不在图上拖）
        double _extDelta;
        internal bool CtrlOverride = false;  // 测试用：模拟按住 Ctrl

        // 单选竖线（两段长度分界）：不支持多选；选中后再次按住才拖
        int _vLineLeft = -1, _vLineRight = -1;   // 左右两段在 _res.Rows 里的下标
        bool _dragVLineOn;
        int _vDragStartX;
        double _vDragDelta;                 // 左段长度的增量
        double _vDeltaLo = -1, _vDeltaHi = 1;
        double _vLeft0, _vRight0;           // 拖动开始时的左右长度
        Point _vDragPt;

        // 图内框选（刷选）
        bool _brushOn;
        Point _brushStart, _brushNow;
        bool _brushAdd;
        readonly List<int> _brushBase = new List<int>();    // Ctrl 追加框选时，框选前的选择

        public float ZoomY2 { get { return _zoomY2; } }

        /// <summary>第一行按钮是否显示：Y- / Y+ 跟着 sv 折线（位置始终保留）。</summary>
        public bool Row1Visible(int i)
        {
            return !(CycleMode && !ShowSv && (i == 2 || i == 3));
        }

        /// <summary>第二行按钮是否显示：Y2- / Y2+ 跟着距离折线（位置始终保留）。</summary>
        public bool Row2Visible(int i)
        {
            return !(i >= 3 && !ShowDist);
        }

        public void SetShow(bool sv, bool distance)
        {
            ShowSv = sv;
            ShowDist = distance;
            Invalidate();
        }

        public void ToggleSv() { ShowSv = !ShowSv; Invalidate(); }
        public void ToggleDist() { ShowDist = !ShowDist; Invalidate(); }

        /// <summary>新折线的纵轴放大/缩小（和原折线互不影响）。</summary>
        public void ZoomNewIn() { _zoomY2 = Math.Min(24f, _zoomY2 * 1.25f); Invalidate(); }
        public void ZoomNewOut() { _zoomY2 = Math.Max(1f, _zoomY2 / 1.25f); Invalidate(); }

        /// <summary>左上角标题。</summary>
        public string Title = L.T("输出折线图", "Output Plot");

        public PreviewCanvas()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            BackColor = Ui.FieldBg;
            TabStop = true;

            _hs = new HScrollBar();
            _hs.Visible = false;
            _hs.Scroll += delegate
            {
                if (_sync) return;
                _offX = _hs.Value;
                Invalidate();
            };
            Controls.Add(_hs);

            _vs = new VScrollBar();
            _vs.Visible = false;
            _vs.Scroll += delegate
            {
                if (_sync) return;
                _offY = _vs.Value;
                Invalidate();
            };
            Controls.Add(_vs);
        }

        public float ZoomX { get { return _zoomX; } }
        public float ZoomY { get { return _zoomY; } }

        public void SetData(Result r, Config c)
        {
            _res = r;
            _cfg = c;
            if (_res == null || _vLineLeft < 0 || _vLineLeft >= _res.Rows.Count ||
                _vLineRight < 0 || _vLineRight >= _res.Rows.Count)
            {
                _vLineLeft = -1;
                _vLineRight = -1;
                _dragVLineOn = false;
                _vDragDelta = 0;
            }
            if (CycleMode) ComputeCycleScale();
            UpdateLayout();
            Invalidate();
        }

        void UpdateLayout()
        {
            int sb = Math.Max(14, Ui.S(16));
            bool showH = _zoomX > 1.001f;
            // 选中行的范围超出量程时，内容按“量程扩展倍数”变高：每格数值高度保持不变，
            // 多出来的部分靠右侧滚动条看
            double rangeK = CycleMode && _baseHi > 1e-9 ? Math.Max(1.0, _hi / _baseHi) : 1.0;
            double zoomTotalY = _zoomY * rangeK;
            // Only reserve a vertical bar when zoom/range actually overflows.
            bool showV = zoomTotalY > 1.001f;

            _sync = true;
            try
            {
                _hs.Visible = showH;
                _vs.Visible = showV;

                int w = Math.Max(1, Width - (showV ? sb : 0));
                int h = Math.Max(1, Height - (showH ? sb : 0));
                _view = new Rectangle(0, 0, w, h);

                // 输出折线图底部要留 note 标记和刻度，单周期折线图不需要那么宽；
                // 两条线同时显示时右边给距离线的刻度留位置
                int left = Ui.S(52), top = Ui.S(CycleMode ? 58 : 32);
                int right = Ui.S(CycleMode && ShowSv && ShowDist ? (L.IsEnglish ? 72 : 64) : 14);
                int bottom = Ui.S(CycleMode ? 40 : 84);
                _plot = new Rectangle(left, top,
                                      Math.Max(20, w - left - right),
                                      Math.Max(20, h - top - bottom));

                _contentW = Math.Max(_plot.Width, (int)Math.Round(_plot.Width * _zoomX));
                _contentH = Math.Max(_plot.Height, (int)Math.Round(_plot.Height * zoomTotalY));

                if (showH)
                {
                    _hs.SetBounds(0, h, Math.Max(1, w), sb);
                    _hs.Minimum = 0;
                    _hs.LargeChange = Math.Max(1, _plot.Width);
                    _hs.SmallChange = Math.Max(1, _plot.Width / 20);
                    _hs.Maximum = Math.Max(_hs.LargeChange, _contentW - 1);
                    int max = Math.Max(0, _contentW - _plot.Width);
                    _offX = Math.Max(0, Math.Min(max, _hs.Value));
                    _hs.Value = _offX;
                }
                else _offX = 0;

                if (showV)
                {
                    _vs.SetBounds(Math.Max(0, w), 0, sb, Math.Max(1, h));
                    _vs.Minimum = 0;
                    _vs.LargeChange = Math.Max(1, _plot.Height);
                    _vs.SmallChange = Math.Max(1, _plot.Height / 20);
                    _vs.Maximum = Math.Max(_vs.LargeChange, _contentH - 1);
                    int max = Math.Max(0, _contentH - _plot.Height);
                    _offY = Math.Max(0, Math.Min(max, _vs.Value));
                    _vs.Value = _offY;
                }
                else _offY = 0;
            }
            finally { _sync = false; }
        }

        /// <summary>
        /// 控件大小变了必须重排：【_plot / _contentW / _contentH 是缓存值】，
        /// 只靠 SetData 更新的话，窗口放大后两张图都会按旧尺寸画、留出一大片空白。
        /// </summary>
        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_hs == null || _vs == null) return;

            // 缩放比例不变（1× 就是整段铺满），只把视口中心尽量留在原来的内容位置上
            double cx = _plot.Width > 0 ? (_offX + _plot.Width / 2.0) / Math.Max(1, _contentW) : 0.5;
            double cy = _plot.Height > 0 ? (_offY + _plot.Height / 2.0) / Math.Max(1, _contentH) : 0.5;

            UpdateLayout();

            if (_hs.Visible && _contentW > _plot.Width)
            {
                int want = (int)Math.Round(cx * _contentW - _plot.Width / 2.0);
                _offX = Math.Max(0, Math.Min(_contentW - _plot.Width, want));
                _hs.Value = _offX;
            }
            if (_vs.Visible && _contentH > _plot.Height)
            {
                int want = (int)Math.Round(cy * _contentH - _plot.Height / 2.0);
                _offY = Math.Max(0, Math.Min(_contentH - _plot.Height, want));
                _vs.Value = _offY;
            }

            Invalidate();
        }

        internal float XOf(double t)
        {
            double f = (t - _x0) / (_x1 - _x0);
            return (float)(_plot.Left + f * _contentW - _offX);
        }

        internal float YOf(double v)
        {
            double f = (v - _lo) / (_hi - _lo);
            return (float)(_plot.Bottom - (f * _contentH - _offY));
        }

        /// <summary>新折线的纵坐标：0..top 映射到绘图区底..顶，再乘它自己的缩放（以底边为基准）。</summary>
        float YOfNew(double v, double top)
        {
            double f = top <= 0 ? 0 : v / top;
            return (float)(_plot.Bottom - f * _plot.Height * _zoomY2);
        }

        void Zoom(float fx, float fy, Point anchor)
        {
            float nzX = Math.Max(1f, Math.Min(24f, _zoomX * fx));
            float nzY = Math.Max(1f, Math.Min(24f, _zoomY * fy));
            if (Math.Abs(nzX - _zoomX) < 0.001f && Math.Abs(nzY - _zoomY) < 0.001f) return;

            double oldCW = Math.Max(1, _contentW), oldCH = Math.Max(1, _contentH);
            int ax = Math.Max(_plot.Left, Math.Min(_plot.Right - 1, anchor.X)) - _plot.Left;
            int ay = _plot.Bottom - Math.Max(_plot.Top, Math.Min(_plot.Bottom - 1, anchor.Y));

            double fx2 = (_offX + ax) / oldCW;
            double fy2 = (_offY + ay) / oldCH;

            _zoomX = nzX;
            _zoomY = nzY;
            UpdateLayout();

            _sync = true;
            try
            {
                int wantX = (int)Math.Round(fx2 * _contentW - ax);
                int wantY = (int)Math.Round(fy2 * _contentH - ay);
                wantX = Math.Max(0, Math.Min(Math.Max(0, _contentW - _plot.Width), wantX));
                wantY = Math.Max(0, Math.Min(Math.Max(0, _contentH - _plot.Height), wantY));
                _offX = wantX;
                _offY = wantY;
                if (_hs.Visible) _hs.Value = _offX;
                if (_vs.Visible) _vs.Value = _offY;
            }
            finally { _sync = false; }

            Invalidate();
        }

        Point Center() { return new Point(_plot.Left + _plot.Width / 2, _plot.Top + _plot.Height / 2); }

        public void ZoomInX() { Zoom(1.25f, 1f, Center()); }
        public void ZoomOutX() { Zoom(1f / 1.25f, 1f, Center()); }
        public void ZoomInY()
        {
            if (CycleMode && !ShowSv && ShowDist) { ZoomNewIn(); return; }
            Zoom(1f, 1.25f, Center());
        }
        public void ZoomOutY()
        {
            if (CycleMode && !ShowSv && ShowDist) { ZoomNewOut(); return; }
            Zoom(1f, 1f / 1.25f, Center());
        }
        public void ResetZoom() { ResetView(); }

        void ResetView()
        {
            _zoomX = 1f;
            _zoomY = 1f;
            _zoomY2 = 1f;
            _offX = 0;
            _offY = 0;
            UpdateLayout();
            Invalidate();
        }

        static double PickStep(double span, double[] cand, int target)
        {
            foreach (double s in cand)
                if (span / s <= target) return s;
            double last = cand[cand.Length - 1];
            return last * Math.Max(1, Math.Ceiling(span / (last * target)));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(BackColor);

            using (Pen bp = new Pen(Color.FromArgb(46, 52, 62)))
                g.DrawRectangle(bp, 0, 0, Width - 1, Height - 1);

            if (CycleMode)
            {
                PaintCycle(g);
                return;
            }

            if (_res == null || !_res.Ok)
            {
                DrawTitle(g);
                TextRenderer.DrawText(g, L.T("粘贴 note 串后，这里显示每个 note 间隔里的 SV 曲线", "Paste notes to view the SV curve between note times."),
                    Ui.SmallFont, _plot, Ui.Subtle,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                DrawButtons(g);
                return;
            }

            List<SvPoint> pts = _res.Points;

            _x0 = pts[0].Time;
            _x1 = pts[pts.Count - 1].Time;
            if (_x1 - _x0 < 1) _x1 = _x0 + 1;

            // 竖轴永远从 0 起，只在顶部留一点白
            _lo = 0;
            _hi = double.MinValue;
            foreach (SvPoint p in pts) if (p.Sv > _hi) _hi = p.Sv;
            if (_cfg.BaseSpeed > _hi) _hi = _cfg.BaseSpeed;
            if (_hi < 0.1) _hi = 0.1;
            _hi *= 1.08;

            if (_plot.Width < 20 || _plot.Height < 20) return;

            // 当前可见范围
            double vx0 = _x0 + (_offX / (double)_contentW) * (_x1 - _x0);
            double vx1 = _x0 + ((_offX + _plot.Width) / (double)_contentW) * (_x1 - _x0);
            double vy0 = _lo + (_offY / (double)_contentH) * (_hi - _lo);
            double vy1 = _lo + ((_offY + _plot.Height) / (double)_contentH) * (_hi - _lo);

            // ---- 网格 ----------------------------------------------------
            double xStep = PickStep(vx1 - vx0,
                new double[] { 1, 2, 5, 10, 20, 25, 50, 100, 200, 250, 500, 1000, 2000, 2500, 5000, 10000, 20000, 30000, 60000, 120000 }, 10);
            double svStep = PickStep(vy1 - vy0,
                new double[] { 0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2, 2.5, 5, 10 }, 5);

            using (Pen gp = new Pen(CGrid))            {
                double t = Math.Ceiling(vx0 / xStep) * xStep;
                for (; t <= vx1 + 1e-9; t += xStep)
                {
                    float x = XOf(t);
                    if (x < _plot.Left - 1 || x > _plot.Right + 1) continue;
                    g.DrawLine(gp, x, _plot.Top, x, _plot.Bottom);
                    string lab = xStep >= 1000 ? ((long)Math.Round(t)).ToString(CultureInfo.InvariantCulture)
                                               : Math.Round(t, 1).ToString(CultureInfo.InvariantCulture);
                    TextRenderer.DrawText(g, lab, Ui.TinyMono,
                        new Point((int)x - Ui.S(18), (int)_plot.Bottom + Ui.S(6)), CGridText);
                }

                double v = Math.Ceiling(vy0 / svStep) * svStep;
                for (; v <= vy1 + 1e-9; v += svStep)
                {
                    float y = YOf(v);
                    if (y < _plot.Top - 1 || y > _plot.Bottom + 1) continue;
                    g.DrawLine(gp, _plot.Left, y, _plot.Right, y);
                    TextRenderer.DrawText(g, AxisLabel(v, svStep), Ui.TinyMono,
                        new Point(Ui.S(4), (int)y - Ui.S(7)), CGridText);
                }
            }

            // ---- 基准线 --------------------------------------------------
            float yBase = YOf(_cfg.BaseSpeed);
            if (yBase >= _plot.Top && yBase <= _plot.Bottom)
            {
                using (Pen dash = new Pen(CBase))
                {
                    dash.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    g.DrawLine(dash, _plot.Left, yBase, _plot.Right, yBase);
                }
                TextRenderer.DrawText(g, "base " + SvEngine.Num(_cfg.BaseSpeed), Ui.TinyMono,
                    new Point((int)_plot.Right - Ui.S(62), (int)yBase - Ui.S(15)), CBase);
            }

            // ---- note ----------------------------------------------------
            float ny = _plot.Bottom + Ui.S(20);
            foreach (NoteInfo nt in _res.Notes)
            {
                float nx = XOf(nt.Time);
                if (nx < _plot.Left - 1 || nx > _plot.Right + 1) continue;
                Brush b = ColBrushes[Math.Abs(nt.Column) % ColBrushes.Length];
                g.FillRectangle(b, nx - 1f, ny, Math.Max(2f, Ui.Sf(2f)), Ui.S(13));
            }

            // ---- 曲线 ----------------------------------------------------
            Region saved = g.Clip;
            g.SetClip(_plot);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
            using (Pen pm = new Pen(CManual, Math.Max(1.2f, Ui.Sf(1.7f))))
            using (Pen pa = new Pen(CAuto, Math.Max(1.2f, Ui.Sf(1.7f))))
            {
                for (int i = 0; i < pts.Count - 1; i++)
                {
                    Pen pen = pts[i].IsAuto ? pa : pm;
                    float xa = XOf(pts[i].Time);
                    float ya = YOf(pts[i].Sv);
                    float xb = XOf(pts[i + 1].Time);
                    float yb = YOf(pts[i + 1].Sv);
                    if (Math.Max(xa, xb) < _plot.Left - 2 || Math.Min(xa, xb) > _plot.Right + 2) continue;
                    g.DrawLine(pen, xa, ya, xb, ya);
                    // 竖直连接线一律默认色：橙色只表示“自动段的那段水平线”，
                    // 不能顺着竖直段延伸出去（用户反馈：自动段后面那根竖线被刷成了橙色）。
                    g.DrawLine(pm, xb, ya, xb, yb);
                }
            }
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            if (pts.Count <= 2000)
            {
                using (SolidBrush bm = new SolidBrush(CManual))
                using (SolidBrush ba = new SolidBrush(CAuto))
                using (SolidBrush br = new SolidBrush(CReturn))
                {
                    for (int i = 0; i < pts.Count; i++)
                    {
                        float x = XOf(pts[i].Time);
                        float y = YOf(pts[i].Sv);
                        if (x < _plot.Left - 3 || x > _plot.Right + 3) continue;
                        Brush b = pts[i].IsReturn ? br : (pts[i].IsAuto ? ba : bm);
                        g.FillEllipse(b, x - 2.4f, y - 2.4f, 4.8f, 4.8f);
                    }
                }
            }
            g.Clip = saved;

            // ---- 悬停 ----------------------------------------------------
            if (_hoverX >= _plot.Left && _hoverX <= _plot.Right && _hoverBtn < 0)
            {
                double ht = vx0 + (_hoverX - _plot.Left) / (double)_plot.Width * (vx1 - vx0);
                SvPoint hp = pts[0];
                for (int i = 0; i < pts.Count; i++)
                {
                    if (pts[i].Time <= ht + 1e-9) hp = pts[i];
                    else break;
                }
                using (Pen hp2 = new Pen(Color.FromArgb(120, 140, 165)))
                    g.DrawLine(hp2, _hoverX, _plot.Top, _hoverX, _plot.Bottom);
                float hx = XOf(hp.Time);
                float hy = YOf(hp.Sv);
                g.DrawEllipse(Pens.White, hx - 3.5f, hy - 3.5f, 7f, 7f);

                string txt = SvEngine.Num(hp.Time) + " ms    SV " + SvEngine.Num(hp.Sv)
                    + (hp.IsAuto ? L.T("   (自动)", "   (auto)") : (hp.IsReturn ? L.T("   (回归)", "   (return)") : ""));
                int boxH = Ui.S(20);
                Rectangle box = new Rectangle(_plot.Left + Ui.S(4), _plot.Bottom - boxH - Ui.S(6), Ui.S(300), boxH);
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(34, 39, 47)))
                    g.FillRectangle(bb, box);
                TextRenderer.DrawText(g, txt, Ui.SmallFont,
                    new Point(box.X + Ui.S(6), box.Y + Ui.S(3)), Color.FromArgb(220, 226, 235));
            }

            // ---- 标题 ----------------------------------------------------
            DrawTitle(g);
            TextRenderer.DrawText(g, "SV", Ui.TinyMono, new Point(Ui.S(10), Ui.S(30)), CGridText);

            DrawButtons(g);
        }

        /// <summary>左上角标题（放大时接上倍数）；右边给缩放按钮让位，标题超长就省略号。</summary>
        void DrawTitle(Graphics g)
        {
            string title = Title;
            if (_zoomX > 1.001f || _zoomY > 1.001f)
                title += "   " + _zoomX.ToString("0.##", CultureInfo.InvariantCulture) + "×"
                       + _zoomY.ToString("0.##", CultureInfo.InvariantCulture) + "×";

            int left = Ui.S(12), top = Ui.S(8);
            int right = ButtonRects()[0].X - Ui.S(10);
            int w = Math.Max(Ui.S(40), right - left);
            TextRenderer.DrawText(g, title, Ui.SmallFont, new Rectangle(left, top, w, Ui.S(18)),
                Color.FromArgb(190, 198, 210),
                TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        static string FmtSv(double v)
        {
            return v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        void DrawButtons(Graphics g)
        {
            if (CycleMode) DrawModeButtons(g);

            Rectangle[] rs = ButtonRects();
            for (int i = 0; i < rs.Length; i++)
            {
                if (!Row1Visible(i)) continue;          // Y- / Y+ 跟着 sv 折线显隐，位置保留
                bool hot = i == _hoverBtn;
                using (SolidBrush b = new SolidBrush(hot ? Ui.HoverBg : Ui.ButtonBg))
                    g.FillRectangle(b, rs[i]);
                using (Pen p = new Pen(hot ? Ui.Accent : Ui.Border))
                    g.DrawRectangle(p, rs[i].X, rs[i].Y, rs[i].Width - 1, rs[i].Height - 1);
                TextRenderer.DrawText(g, BtnText[i], Ui.SmallFont, rs[i],
                    Color.FromArgb(176, 184, 196),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
        }

        /// <summary>单周期第二行：sv / 距离（各自独立开关，亮 = 显示）+ 距离折线纵轴缩放 + 图例。</summary>
        void DrawModeButtons(Graphics g)
        {
            Rectangle[] rs = ModeRects();
            string[] txt = new string[] { "sv", L.T("距离", "Distance"), L.T("适应", "Fit"), "Y2-", "Y2+" };
            for (int i = 0; i < rs.Length; i++)
            {
                if (!Row2Visible(i)) continue;          // Y2- / Y2+ 跟着距离折线显隐，位置保留
                bool on = (i == 0 && ShowSv) || (i == 1 && ShowDist);
                bool hot = i == _hoverMode;
                Color back = on ? Ui.SelectedBg
                                : (hot ? Ui.HoverBg : Ui.ButtonBg);
                using (SolidBrush b = new SolidBrush(back))
                    g.FillRectangle(b, rs[i]);
                using (Pen p = new Pen(on ? Ui.AccentBorder
                                          : (hot ? Ui.Accent : Ui.Border)))
                    g.DrawRectangle(p, rs[i].X, rs[i].Y, rs[i].Width - 1, rs[i].Height - 1);
                TextRenderer.DrawText(g, txt[i], Ui.SmallFont, rs[i],
                    on ? Color.FromArgb(220, 230, 245) : Color.FromArgb(176, 184, 196),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }

            // 图例：跟在两个开关后面；空间不够（会撞到右边的“适应”）就不画
            int lx = rs[1].Right + Ui.S(14);
            int ly = rs[0].Top + rs[0].Height / 2;
            bool room = lx + Ui.S(L.IsEnglish ? 145 : 110) < rs[2].Left - Ui.S(8);
            if (room && ShowSv)
            {
                using (Pen p = new Pen(CManual, Math.Max(1.2f, Ui.Sf(1.6f))))
                    g.DrawLine(p, lx, ly, lx + Ui.S(16), ly);
                TextRenderer.DrawText(g, "SV", Ui.SmallFont,
                    new Point(lx + Ui.S(20), ly - Ui.S(9)), CManual);
                lx += Ui.S(56);
            }
            if (room && ShowDist)
            {
                using (Pen p = new Pen(CNew, Math.Max(1.2f, Ui.Sf(1.6f))))
                    g.DrawLine(p, lx, ly, lx + Ui.S(16), ly);
                TextRenderer.DrawText(g, L.T("距离", "Distance"), Ui.SmallFont,
                    new Point(lx + Ui.S(20), ly - Ui.S(9)), CNew);
            }
        }

        static readonly double[] ValueSteps = new double[]
        {
            0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1, 2, 2.5, 5, 10
        };

        /// <summary>按可见范围挑一个“好看”的刻度步长（放大后步长跟着变小）。</summary>
        public static double NiceStep(double span, int target)
        {
            if (span <= 0) return 1;
            return PickStep(span, ValueSteps, target);
        }

        /// <summary>按步长决定刻度显示几位小数（0.25 → 2 位、0.5 → 1 位、1 → 0 位）。</summary>
        public static int StepDecimals(double step)
        {
            double s = Math.Abs(step);
            int d = 0;
            while (d < 6 && Math.Abs(s - Math.Round(s)) > 1e-9) { s *= 10; d++; }
            return d;
        }

        /// <summary>纵轴刻度文字：小数位跟着步长走，放大后不会所有刻度都显示成同一个值。</summary>
        public static string AxisLabel(double v, double step)
        {
            int d = StepDecimals(step);
            if (d == 0) return Math.Round(v).ToString(CultureInfo.InvariantCulture);
            return v.ToString("0." + new string('0', d), CultureInfo.InvariantCulture);
        }
    }
}
