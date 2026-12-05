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
    partial class PreviewCanvas
    {
        public void RefreshRange()
        {
            if (!CycleMode || !Editable || _selRows.Count == 0 || RangeProvider == null)
            {
                SetRangeTop(0);
                return;
            }
            double top = 0;
            foreach (int idx in _selRows)
            {
                double[] rng = RangeProvider(idx);
                if (rng != null && rng.Length >= 2 && rng[1] > top) top = rng[1];
            }
            SetRangeTop(top);
        }

        void SetRangeTop(double top)
        {
            double baseHi = _baseHi > 1e-9 ? _baseHi : 0.1;
            double want = top > baseHi ? top : 0;
            if (Math.Abs(want - _hiExpand) < 1e-9) return;
            _hiExpand = want;
            ComputeCycleScale();
            UpdateLayout();
            Invalidate();
        }

        void ScrollBy(int dy)
        {
            if (_contentH <= _plot.Height + 1) return;
            int max = _contentH - _plot.Height;
            int v = Math.Max(0, Math.Min(max, _offY + dy));
            if (v == _offY) return;
            _offY = v;
            _sync = true;
            try { if (_vs.Visible) _vs.Value = _offY; }
            finally { _sync = false; }
            Invalidate();
        }

        void ComputeCycleScale()
        {
            _lo = 0;
            _hi = 0.1;
            if (_res != null)
                foreach (PatternRow r in _res.Rows) if (r.Sv > _hi) _hi = r.Sv;
            if (_cfg != null && _cfg.BaseSpeed > _hi) _hi = _cfg.BaseSpeed;
            _baseHi = _hi * 1.08;
            _hi = Math.Max(_baseHi, _hiExpand);
        }

        double SvAtY(float y)
        {
            double f = ((_plot.Bottom - y) + _offY) / (double)_contentH;
            return _lo + f * (_hi - _lo);
        }

        public int HitRow(Point p)
        {
            if (_res == null || _res.Rows.Count == 0 || !_plot.Contains(p)) return -1;
            double t = _x0 + ((p.X - _plot.Left + _offX) / (double)_contentW) * (_x1 - _x0);
            double total = 0;
            foreach (PatternRow r in _res.Rows) total += r.Length;
            if (total <= 0) total = 1;
            double cum = 0;
            for (int i = 0; i < _res.Rows.Count; i++)
            {
                cum += _res.Rows[i].Length;
                if (t <= cum / total + 1e-9)
                {
                    float y = YOf(_res.Rows[i].Sv);
                    return Math.Abs(p.Y - y) <= Ui.S(8) ? i : -1;
                }
            }
            return -1;
        }

        public static List<double[]> DistanceCurve(Result res)
        {
            List<double[]> pts = new List<double[]>();
            pts.Add(new double[] { 0, 0 });
            if (res == null || res.Rows.Count == 0) return pts;
            double total = 0, cum = 0, x = 0;
            foreach (PatternRow r in res.Rows) total += r.Length;
            if (total <= 0) total = 1;
            foreach (PatternRow r in res.Rows)
            {
                cum += r.Length;
                x += r.Length * r.Sv;
                pts.Add(new double[] { cum / total, x });
            }
            return pts;
        }

        double VLineCumulative(int left)
        {
            double cum = 0;
            if (_res == null) return cum;
            for (int i = 0; i < left && i < _res.Rows.Count; i++) cum += _res.Rows[i].Length;
            return cum;
        }

        double[] VLinePreview(int left, int right, double delta)
        {
            if (VLineLengthsProvider != null)
            {
                double[] p = VLineLengthsProvider(left, right, delta);
                if (p != null && p.Length >= 2) return p;
            }
            double l = _res.Rows[left].Length + delta;
            double r = _res.Rows[right].Length - delta;
            return new double[] { l, r };
        }

        static string FmtLen(double v)
        {
            return v.ToString("0.######", CultureInfo.InvariantCulture);
        }

        void PaintVLine(Graphics g, double total)
        {
            if (_res == null || _vLineLeft < 0 || _vLineRight < 0 ||
                _vLineLeft >= _res.Rows.Count || _vLineRight >= _res.Rows.Count) return;

            double cum = VLineCumulative(_vLineLeft);
            using (Pen gp = new Pen(CReturn, Math.Max(2.2f, Ui.Sf(3f))))
            {
                if (!_dragVLineOn)
                {
                    float selX = XOf((cum + _res.Rows[_vLineLeft].Length) / total);
                    g.DrawLine(gp, selX, _plot.Top, selX, _plot.Bottom);
                    return;
                }

                // 拖动中：当前分界 + 可拖范围虚线
                using (Pen rp = new Pen(Color.FromArgb(170, 170, 170)))
                {
                    rp.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    double[] lo = VLinePreview(_vLineLeft, _vLineRight, _vDeltaLo);
                    double[] hi = VLinePreview(_vLineLeft, _vLineRight, _vDeltaHi);
                    float xlo = XOf((cum + lo[0]) / total);
                    float xhi = XOf((cum + hi[0]) / total);
                    g.DrawLine(rp, xlo, _plot.Top, xlo, _plot.Bottom);
                    g.DrawLine(rp, xhi, _plot.Top, xhi, _plot.Bottom);
                }

                double[] cur = VLinePreview(_vLineLeft, _vLineRight, _vDragDelta);
                float lineX = XOf((cum + cur[0]) / total);
                g.DrawLine(gp, lineX, _plot.Top, lineX, _plot.Bottom);

                // 光标左侧/右侧显示两段长度，上方显示 Δ 和方向
                string leftTxt = "L " + FmtLen(cur[0]);
                string rightTxt = "R " + FmtLen(cur[1]);
                Size ls = TextRenderer.MeasureText(leftTxt, Ui.TinyMono);
                Size rs = TextRenderer.MeasureText(rightTxt, Ui.TinyMono);
                int ly = Math.Max(_plot.Top + 2, Math.Min(_plot.Bottom - ls.Height - 2, _vDragPt.Y - ls.Height / 2));
                TextRenderer.DrawText(g, leftTxt, Ui.TinyMono,
                    new Point((int)lineX - ls.Width - Ui.S(6), ly), Color.FromArgb(230, 236, 246));
                TextRenderer.DrawText(g, rightTxt, Ui.TinyMono,
                    new Point((int)lineX + Ui.S(6), ly), Color.FromArgb(230, 236, 246));

                string dTxt = (_vDragDelta >= 0 ? "→ " : "← ") + FmtLen(Math.Abs(_vDragDelta));
                Size ds = TextRenderer.MeasureText(dTxt, Ui.SmallFont);
                int dx = Math.Max(_plot.Left + 2, Math.Min(_plot.Right - ds.Width - 2, (int)lineX - ds.Width / 2));
                int dy = Math.Max(_plot.Top + 2, _plot.Top + Ui.S(4));
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(30, 36, 46)))
                    g.FillRectangle(bb, new Rectangle(dx - Ui.S(3), dy - 1, ds.Width + Ui.S(8), ds.Height + Ui.S(5)));
                TextRenderer.DrawText(g, dTxt, Ui.SmallFont,
                    new Point(dx, dy + Ui.S(2)), Color.FromArgb(230, 236, 246));
            }
        }

        void PaintCycle(Graphics g)
        {
            _x0 = 0;
            _x1 = 1;
            ComputeCycleScale();

            // 没有 note 时也要画：只要图案行算出来了（含自动补齐段）就画
            if (_res == null || _res.Rows.Count == 0 || _cfg == null)
            {
                DrawTitle(g);
                TextRenderer.DrawText(g, L.T("单周期折线图（横轴 = 长度比例）", "Single-Cycle Plot (x = length fraction)"), Ui.SmallFont, _plot,
                    Color.FromArgb(110, 118, 130),
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                DrawButtons(g);
                return;
            }

            if (_plot.Width < 20 || _plot.Height < 20) return;

            List<double[]> dist = DistanceCurve(_res);
            double xTop = dist.Count > 0 ? dist[dist.Count - 1][1] : 0;
            if (xTop <= 0) xTop = 1;
            double nHi = xTop * 1.08;                 // 新折线自己的满量程（底部为 0）

            bool newAxis = !ShowSv && ShowDist;     // 只显示距离折线时，刻度按 x 走
            double gLo = 0, gHi = newAxis ? nHi : _hi;

            // 当前可见范围（放大/滚动后）
            double vx0 = _x0 + (_offX / (double)_contentW) * (_x1 - _x0);
            double vx1 = _x0 + ((_offX + _plot.Width) / (double)_contentW) * (_x1 - _x0);
            double vy0 = newAxis ? 0 : _lo + (_offY / (double)_contentH) * (_hi - _lo);
            double vy1 = newAxis ? nHi : _lo + ((_offY + _plot.Height) / (double)_contentH) * (_hi - _lo);

            double xStep = PickStep(vx1 - vx0,
                new double[] { 0.001, 0.002, 0.005, 0.01, 0.02, 0.05, 0.1, 0.2, 0.25, 0.5, 1 }, 8);
            // 刻度步长按“当前可见范围”算：放大后每格的数值差也要跟着变小
            double visSpan = newAxis ? nHi / Math.Max(1.0, _zoomY2) : (vy1 - vy0);
            double svStep = NiceStep(visSpan, 5);

            // 网格
            using (Pen gp = new Pen(CGrid))
            {
                double t = Math.Ceiling(vx0 / xStep) * xStep;
                for (; t <= vx1 + 1e-9; t += xStep)
                {
                    float x = XOf(t);
                    if (x < _plot.Left - 1 || x > _plot.Right + 1) continue;
                    g.DrawLine(gp, x, _plot.Top, x, _plot.Bottom);
                    string lab = t.ToString(xStep >= 0.1 ? "0.0" : "0.00", CultureInfo.InvariantCulture);
                    TextRenderer.DrawText(g, lab, Ui.TinyMono,
                        new Rectangle((int)x - Ui.S(22), (int)_plot.Bottom + Ui.S(6), Ui.S(44), Ui.S(14)),
                        CGridText, TextFormatFlags.HorizontalCenter);
                }

                double v = Math.Ceiling(gLo / svStep) * svStep;
                for (; v <= gHi + 1e-9; v += svStep)
                {
                    float y = newAxis ? YOfNew(v, nHi) : YOf(v);
                    if (y < _plot.Top - 1 || y > _plot.Bottom + 1) continue;
                    g.DrawLine(gp, _plot.Left, y, _plot.Right, y);
                    TextRenderer.DrawText(g, AxisLabel(v, svStep), Ui.TinyMono,
                        new Point(Ui.S(4), (int)y - Ui.S(7)), CGridText);
                }
            }

            // 两条线一起显示时：右边给距离线一条自己的刻度（跟着 Y2 缩放走）
            if (ShowSv && ShowDist)
            {
                double xSpan = nHi / Math.Max(1.0, _zoomY2);
                double xLabStep = NiceStep(xSpan, 4);
                float topLabelY = float.MaxValue;
                using (Pen tp = new Pen(Color.FromArgb(96, 82, 44)))
                {
                    double vx = 0;
                    for (; vx <= xSpan + 1e-9; vx += xLabStep)
                    {
                        float y = YOfNew(vx, nHi);
                        if (y < _plot.Top - 1 || y > _plot.Bottom + 1) continue;
                        g.DrawLine(tp, _plot.Right, y, _plot.Right + Ui.S(3), y);
                        TextRenderer.DrawText(g, AxisLabel(vx, xLabStep), Ui.TinyMono,
                            new Rectangle(_plot.Right + Ui.S(6), (int)y - Ui.S(7), Ui.S(50), Ui.S(14)),
                            CNew, TextFormatFlags.Left);
                        if (y < topLabelY) topLabelY = y;
                    }
                }

                // 轴名“距离”：优先放在最上面那个刻度上方，放不下就放到它下面（绝不压住刻度）
                int hy;
                if (topLabelY == float.MaxValue) hy = _plot.Top + Ui.S(2);
                else
                {
                    hy = (int)(topLabelY - Ui.S(16));
                    if (hy < _plot.Top) hy = (int)(topLabelY + Ui.S(11));
                }
                hy = Math.Min(hy, _plot.Bottom - Ui.S(14));
                TextRenderer.DrawText(g, L.T("距离", "Distance"), Ui.SmallFont,
                    new Point(_plot.Right + Ui.S(6), hy), CNew);
            }

            // 基准线（只在 SV 轴上）
            if (!newAxis)
            {
                float yBase = YOf(_cfg.BaseSpeed);
                if (yBase >= _plot.Top && yBase <= _plot.Bottom)
                {
                    using (Pen dash = new Pen(CBase))
                    {
                        dash.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                        g.DrawLine(dash, _plot.Left, yBase, _plot.Right, yBase);
                    }
                }
            }

            double total = 0;
            foreach (PatternRow r in _res.Rows) total += r.Length;
            if (total <= 0) total = 1;

            Region saved = g.Clip;
            g.SetClip(_plot);

            // ---- 原折线：SV 阶梯 ----
            if (ShowSv)
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                using (Pen pm = new Pen(CManual, Math.Max(1.4f, Ui.Sf(2f))))
                using (Pen pa = new Pen(CAuto, Math.Max(1.4f, Ui.Sf(2f))))
                using (Pen ps = new Pen(CReturn, Math.Max(2.2f, Ui.Sf(3f))))
                using (Pen po = new Pen(CReturn, Math.Max(1.2f, Ui.Sf(1.6f))))
                {
                    po.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    double cum = 0;
                    bool first = true;
                    float prevY = 0;

                    for (int i = 0; i < _res.Rows.Count; i++)
                    {
                        PatternRow r = _res.Rows[i];
                        float xa = XOf(cum / total);
                        cum += r.Length;
                        float xb = XOf(cum / total);

                        bool selected = _selRows.Contains(i);
                        double shift = 0;
                        bool moving = false;
                        if (_dragSvOn && _dragRows.Contains(i)) { shift = _dragDelta; moving = true; }
                        else if (_extPreview && selected) { shift = _extDelta; moving = true; }

                        float y = YOf(r.Sv + shift);
                        // 第二补齐段的长度也是自动生成的：横线跟自动段同色
                        Pen pen = (r.Kind == RowKind.Auto || r.Kind == RowKind.Second) ? pa : pm;
                        if (selected) pen = ps;          // 选中/正在平移的横线：绿色加粗

                        // 被平移的行：原位置留一条绿色虚线
                        if (moving) g.DrawLine(po, xa, YOf(r.Sv), xb, YOf(r.Sv));

                        // 竖直连接线一律蓝色（不跟着段变色）
                        if (!first) g.DrawLine(pm, xa, prevY, xa, y);
                        g.DrawLine(pen, xa, y, xb, y);

                        prevY = y;
                        first = false;
                    }
                }
            }

            // ---- 新折线：x = 累计 Σ(长度×SV) ----
            if (ShowDist && dist.Count > 1)
            {
                using (Pen pn = new Pen(CNew, Math.Max(1.4f, Ui.Sf(2f))))
                {
                    PointF prev = new PointF(XOf(dist[0][0]), YOfNew(dist[0][1], nHi));
                    for (int i = 1; i < dist.Count; i++)
                    {
                        PointF cur = new PointF(XOf(dist[i][0]), YOfNew(dist[i][1], nHi));
                        g.DrawLine(pn, prev, cur);
                        prev = cur;
                    }
                }
                // 终点标一下总量
                PointF end = new PointF(XOf(dist[dist.Count - 1][0]), YOfNew(dist[dist.Count - 1][1], nHi));
                if (end.X >= _plot.Left - 2 && end.X <= _plot.Right + 2 &&
                    end.Y >= _plot.Top - 2 && end.Y <= _plot.Bottom + 2)
                {
                    TextRenderer.DrawText(g, "x=" + Trim(xTop), Ui.TinyMono,
                        new Point((int)end.X - Ui.S(70), (int)end.Y + Ui.S(2)), CNew,
                        TextFormatFlags.Right);
                }
            }

            // 竖线选中/拖动（只画在当前裁剪区里，超出绘图区不显示）
            PaintVLine(g, total);

            g.Clip = saved;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;

            // ---- 框选（刷选）的橡皮筋 + 实时行数 ----
            if (_brushOn)
            {
                Rectangle br = BrushRect();
                Rectangle inPlot = Rectangle.Intersect(br, _plot);
                if (inPlot.Width > 0 && inPlot.Height > 0)
                {
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(36, 88, 166, 255)))
                        g.FillRectangle(b, inPlot);
                }
                using (Pen p = new Pen(Color.FromArgb(150, 195, 235), Math.Max(1f, Ui.Sf(1.4f))))
                {
                    p.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    g.DrawRectangle(p, br);
                }
                int n = BrushSelection(br).Count;   // 和 EndBrush 用同一套合并/去重，避免 Ctrl 追加时重复计数
                string tip = string.Format(L.T("选中 {0} 行", "{0} selected"), n);
                Point tp = new Point(Math.Min(br.Left, _plot.Right - Ui.S(60)),
                                     Math.Max(_plot.Top + 2, br.Top - Ui.S(18)));
                using (SolidBrush tb = new SolidBrush(Color.FromArgb(30, 36, 46)))
                    g.FillRectangle(tb, new Rectangle(tp.X - Ui.S(2), tp.Y - 1, Ui.S(62), Ui.S(16)));
                TextRenderer.DrawText(g, tip, Ui.TinyMono, new Point(tp.X, tp.Y), Color.FromArgb(220, 228, 240));
            }

            // ---- 拖动中的临时提示：原位置（绿色虚线，已在曲线循环里画）+ 光标有效范围 + 拖动量 ----
            if (_dragSvOn)
            {
                using (Pen bp = new Pen(Color.FromArgb(170, 170, 170)))
                {
                    bp.DashStyle = System.Drawing.Drawing2D.DashStyle.Dash;
                    float yl = YOf(_dragAnchorSv + _deltaLo);
                    float yh = YOf(_dragAnchorSv + _deltaHi);
                    if (yl >= _plot.Top && yl <= _plot.Bottom)
                    {
                        g.DrawLine(bp, _plot.Left, yl, _plot.Right, yl);
                        TextRenderer.DrawText(g, FmtDelta(_deltaLo), Ui.TinyMono,
                            new Point(_plot.Left + Ui.S(4), (int)yl - Ui.S(15)), Color.FromArgb(200, 200, 200));
                    }
                    if (yh >= _plot.Top && yh <= _plot.Bottom)
                    {
                        g.DrawLine(bp, _plot.Left, yh, _plot.Right, yh);
                        TextRenderer.DrawText(g, FmtDelta(_deltaHi), Ui.TinyMono,
                            new Point(_plot.Left + Ui.S(4), (int)yh + Ui.S(2)), Color.FromArgb(200, 200, 200));
                    }
                }

                int cx = Math.Max(_plot.Left + 1, Math.Min(_plot.Right - 1, _dragPt.X));
                using (Pen cp = new Pen(Color.FromArgb(120, 140, 165)))
                {
                    cp.DashStyle = System.Drawing.Drawing2D.DashStyle.Dot;
                    g.DrawLine(cp, cx, _plot.Top, cx, _plot.Bottom);
                }

                string txt = "ΔSV " + FmtDelta(_dragDelta);
                Size ts = TextRenderer.MeasureText(txt, Ui.SmallFont);
                int bx = Math.Min(_view.Right - ts.Width - Ui.S(12), cx + Ui.S(12));
                int by = Math.Max(_plot.Top + 2, Math.Min(_plot.Bottom - ts.Height - 2, _dragPt.Y - ts.Height / 2));
                using (SolidBrush bb = new SolidBrush(Color.FromArgb(30, 36, 46)))
                    g.FillRectangle(bb, new Rectangle(bx, by, ts.Width + Ui.S(10), ts.Height + Ui.S(6)));
                using (Pen bd = new Pen(Color.FromArgb(90, 160, 230)))
                    g.DrawRectangle(bd, bx, by, ts.Width + Ui.S(10), ts.Height + Ui.S(6));
                TextRenderer.DrawText(g, txt, Ui.SmallFont,
                    new Point(bx + Ui.S(5), by + Ui.S(3)), Color.FromArgb(230, 236, 246));

                // 光标行的当前 SV（起点 + 增量）
                string now = "SV " + FmtSv(_dragAnchorSv + _dragDelta);
                TextRenderer.DrawText(g, now, Ui.TinyMono,
                    new Point(bx, by + ts.Height + Ui.S(6)), Color.FromArgb(176, 184, 196));
            }

            DrawTitle(g);
            DrawButtons(g);
        }

        static string FmtDelta(double v)
        {
            string s = Math.Abs(v).ToString("0.####", CultureInfo.InvariantCulture);
            return (v >= 0 ? "+" : "−") + s;
        }

        static string Trim(double v)
        {
            if (Math.Abs(v) >= 1) return v.ToString("0.##", CultureInfo.InvariantCulture);
            return v.ToString("0.###", CultureInfo.InvariantCulture);
        }

    }
}
